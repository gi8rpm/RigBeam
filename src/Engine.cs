using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;

namespace RigBeam
{
    /// <summary>What is known about the antenna at one moment. Never changed after it is published.</summary>
    public sealed class AntennaSnapshot
    {
        public bool Online, Moving;
        public string Message = "";
        public RcuStatus Status;
        public int Percent = -1;          // -1 = not known
        public FollowState Follow = FollowState.AntennaOffline;
        public int TargetKHz;
        public string TransmittingRadio = "";
        public string Notice = "";        // result of the last button press, shown for a few seconds
        public int DistanceMm;            // of the present movement
        public int[] LengthsMm;           // element lengths for the present band; null = not read
        public OriginalLengths Original;  // as they were before RigBeam changed them; null = not changed
        public int SavingSeconds;         // the controller must stay switched on for this long
    }

    /// <summary>Holds the radio connections and runs the antenna. All traffic to the RCU-06 is on one thread.</summary>
    public sealed class Engine : IDisposable
    {
        enum Result { Ok, Refused, NoAnswer, Transmitting }

        public readonly AppConfig Config;
        readonly object gate = new object();
        readonly Dictionary<string, IRadio> rigs = new Dictionary<string, IRadio>();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Queue<Action> commands = new Queue<Action>();
        readonly FollowLogic logic = new FollowLogic();
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly Thread thread;
        volatile AntennaSnapshot snapshot = new AntennaSnapshot();
        volatile bool reopen, forceFollow;

        /// <summary>Set while the Diagnostics tab is open, to read the element lengths as well.</summary>
        public volatile bool ReadLengths;

        IRcuTransport transport;
        RcuDecoder decoder = new RcuDecoder();
        int sequence;
        RcuStatus status;
        int percent = -1, distance;
        int[] lengths;
        long nextLengths, savingUntil;
        string notice = "", offline = "";
        long noticeUntil, directionSentAt = -10000;
        BeamDirection directionSent;

        public Engine(AppConfig config)
        {
            Config = config;
            foreach (RadioConfig r in config.Shown) rigs[r.Id] = Open(r);
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "RCU-06";
            thread.Start();
        }

        public AntennaSnapshot Antenna { get { return snapshot; } }

        public RigSnapshot Rig(string id)
        {
            lock (gate)
            {
                IRadio c;
                return id != null && rigs.TryGetValue(id, out c) ? c.Snapshot : null;
            }
        }

        // ---- Called by the window ----

        public void Activate(string id)
        {
            lock (gate) Config.ActiveId = id;
            Log.Write("Antenna now follows " + NameOf(id));
            Config.Save();
        }

        public void SetFollow(bool on)
        {
            Config.Follow = on;
            if (on) { Config.Retracted = false; forceFollow = true; }
            Config.Save();
        }

        public void TuneNow() { Post(DoTuneNow); }
        public void Retract() { Post(DoRetract); }
        public void SetDirection(BeamDirection d) { Post(delegate { DoDirection(d); }); }

        /// <summary>
        /// Moves the antenna to a frequency chosen by hand, as on the RCU-06 screen. Following is turned off, or the
        /// radio would pull the antenna back.
        /// </summary>
        public void TuneTo(int kHz) { Post(delegate { DoTuneTo(kHz); }); }

        /// <summary>
        /// Changes one element (0 to 5) for the present band and direction. The frequency and direction are the ones the
        /// user was looking at; if the antenna is elsewhere by now, nothing is changed.
        /// </summary>
        public void SetLength(int element, int mm, int kHz, BeamDirection d) { Post(delegate { DoSetLengths(new int[] { element }, new int[] { mm }, kHz, d); }); }

        /// <summary>Puts back the lengths from before RigBeam's first change on this band and direction.</summary>
        public void RestoreLengths(OriginalLengths o)
        {
            Post(delegate { DoSetLengths(new int[] { 0, 1, 2, 3, 4, 5 }, o.Millimetres, o.KHz, (BeamDirection)o.Direction); });
        }

        public void ReopenAntenna() { reopen = true; }

        /// <summary>Stops a radio and frees its port, for editing, testing or deleting it.</summary>
        public void StopRadio(string id)
        {
            IRadio c;
            lock (gate)
            {
                if (!rigs.TryGetValue(id, out c)) return;
                rigs.Remove(id);
            }
            c.Dispose();
        }

        public void StartRadio(RadioConfig r)
        {
            StopRadio(r.Id);
            lock (gate) rigs[r.Id] = Open(r);
        }

        static IRadio Open(RadioConfig r) { return r.OmniRig > 0 ? (IRadio)new OmniRigConnection(r) : new RigConnection(r); }

        /// <summary>Changes between Hamlib and OmniRig. All radios are released first, so the other one can open the ports.</summary>
        public void UseOmniRig(bool on)
        {
            CloseRadios();
            lock (gate)
            {
                Config.UseOmniRig = on;
                foreach (RadioConfig r in Config.Shown) rigs[r.Id] = Open(r);
            }
            Log.Write("Radios are now read through " + (on ? "OmniRig" : "Hamlib"));
            Config.Save();
        }

        void Post(Action a) { lock (commands) commands.Enqueue(a); }

        string NameOf(string id)
        {
            lock (gate)
            {
                IRadio c;
                return id != null && rigs.TryGetValue(id, out c) ? c.Config.Name : "no radio";
            }
        }

        /// <summary>Name of a radio whose transmission has to hold the antenna still, or "".</summary>
        string TransmittingRadio()
        {
            lock (gate)
            {
                foreach (KeyValuePair<string, IRadio> k in rigs)
                    if ((Config.HoldForAnyRadio || k.Key == Config.ActiveId) && k.Value.Snapshot.Fresh && k.Value.Snapshot.Transmitting)
                        return k.Value.Config.Name;
            }
            return "";
        }

        // ---- Antenna thread ----

        void Run()
        {
            long nextPoll = 0, nextOpen = 0, nextSend = 0;
            int misses = 0;
            while (!stop.WaitOne(60))
            {
                try
                {
                    long now = clock.ElapsedMilliseconds;
                    if (reopen) { reopen = false; CloseTransport(); offline = ""; nextOpen = 0; misses = 0; }

                    if (transport == null)
                    {
                        lock (commands) commands.Clear();
                        string port = Config.RcuPort;
                        if (port.Length == 0) offline = "Choose the RCU-06 port in Settings";
                        else if (now >= nextOpen)
                        {
                            nextOpen = now + 3000;
                            try
                            {
                                transport = port == SimulatorTransport.PortName ? (IRcuTransport)new SimulatorTransport() : new SerialTransport(port);
                                decoder = new RcuDecoder();
                                nextPoll = 0;
                                misses = 0;
                            }
                            catch (UnauthorizedAccessException) { SetOffline(port + " is in use by another program"); }
                            catch (Exception e) { SetOffline("Cannot open " + port + " (" + e.Message.Trim() + ")"); }
                        }
                    }
                    if (transport != null)
                    {
                        if (now >= nextPoll)
                        {
                            if (PollStatus()) misses = 0;
                            else if (++misses >= 3)
                            {
                                SetOffline("No answer from the RCU-06 on " + Config.RcuPort);
                                CloseTransport();
                                nextOpen = clock.ElapsedMilliseconds + 3000;
                            }
                            nextPoll = clock.ElapsedMilliseconds + (status != null && status.Moving ? 300 : 1000);
                        }
                        if (status != null) nextPoll = RunCommands() ? 0 : nextPoll;
                    }
                    FollowState state = Follow(ref nextSend, ref nextPoll);
                    Publish(state);
                }
                catch (Exception e)
                {
                    // Usually the USB cable was pulled out or the controller lost power.
                    SetOffline("Lost the RCU-06 (" + e.Message.Trim() + ")");
                    CloseTransport();
                    nextOpen = clock.ElapsedMilliseconds + 3000;
                    Publish(FollowState.AntennaOffline);
                }
            }
            CloseTransport();
        }

        bool RunCommands()
        {
            bool any = false;
            while (true)
            {
                Action a = null;
                lock (commands) if (commands.Count > 0) a = commands.Dequeue();
                if (a == null) return any;
                a();
                any = true;
            }
        }

        FollowState Follow(ref long nextSend, ref long nextPoll)
        {
            FollowInput i = new FollowInput();
            lock (gate) i.RadioId = Config.ActiveId;
            RigSnapshot r = Rig(i.RadioId);
            if (r == null) i.RadioId = "";
            i.Follow = Config.Follow && !Config.Retracted;
            i.AntennaOnline = status != null;
            i.RadioOnline = r != null && r.Fresh;
            i.FreqHz = r != null ? r.FreqHz : 0;
            i.Transmitting = TransmittingRadio().Length > 0;
            i.StepKHz = Config.StepKHz;
            i.SettleMs = Config.SettleMs;
            i.NowMs = clock.ElapsedMilliseconds;
            if (status != null) { i.AntennaKHz = status.KHz; i.MinMHz = status.MinMHz; i.MaxMHz = status.MaxMHz; }

            if (forceFollow) { forceFollow = false; logic.Force(); }
            FollowState state = logic.Step(i);
            if (state != FollowState.Send) return state;
            if (i.NowMs < nextSend) return FollowState.Settling;
            int kHz = logic.TargetKHz;
            Result result = SendFrequency(kHz, CurrentDirection(), "following " + NameOf(i.RadioId));
            if (result == Result.Ok) logic.Sent(kHz);
            else if (result == Result.Refused) logic.WasRefused(kHz);
            else nextSend = clock.ElapsedMilliseconds + 2000;
            nextPoll = 0;
            return result == Result.Ok ? FollowState.OnFrequency : result == Result.Refused ? FollowState.Refused : FollowState.Holding;
        }

        void DoTuneNow()
        {
            RigSnapshot r = Rig(Config.ActiveId);
            if (r == null || !r.Fresh || r.FreqHz <= 0) { Notice("The selected radio is not connected"); return; }
            int kHz = (int)Math.Round(r.FreqHz / 1000);
            if (kHz < 1 || kHz > 65535) { Notice("That frequency is outside the antenna's range"); return; }
            Result result = SendFrequency(kHz, CurrentDirection(), "Tune now");
            if (result == Result.Ok) { logic.Sent(kHz); Config.Retracted = false; Config.Save(); }
            Report(result, "Tuning to " + Format.MHz(kHz) + " MHz");
        }

        void DoTuneTo(int kHz)
        {
            if (kHz < Math.Max(1, status.MinMHz * 1000) || kHz > Math.Min(65535, status.MaxMHz * 1000 + 999))
            {
                Notice(Format.MHz(kHz) + " MHz is outside the antenna's range");
                return;
            }
            Config.Follow = false;
            Result result = SendFrequency(kHz, CurrentDirection(), "by hand");
            if (result == Result.Ok) Config.Retracted = false;
            Config.Save();
            Report(result, "Tuning to " + Format.MHz(kHz) + " MHz");
        }

        const int MaxChangeMm = 200; // at once; the controller has its own limit for the total

        void DoSetLengths(int[] elements, int[] wanted, int kHz, BeamDirection d)
        {
            if (!Retry(PollStatus)) { Notice("The RCU-06 did not answer"); return; }
            if (!status.CanSetLengths) { Notice("This needs RCU-06 firmware 4.42 or later"); return; }
            if (status.Mode != 0) { Notice("Close the menu on the control box first"); return; }
            if (status.Moving) { Notice("Wait until the elements have stopped"); return; }
            if (status.KHz == 0 || status.KHz != kHz || status.Direction != d) { Notice("The antenna has moved. No length was changed."); return; }
            if (!Retry(ReadElementLengths)) { Notice("The element lengths could not be read. Nothing was changed."); return; }

            int[] was = lengths;
            Config.Follow = false; // or the radio could change the band in the middle of it
            if (Original() == null)
            {
                OriginalLengths o = new OriginalLengths();
                o.Simulated = Simulated;
                o.Band = status.Band; o.Direction = (int)d; o.KHz = kHz; o.Millimetres = was;
                List<OriginalLengths> all = new List<OriginalLengths>(Config.Originals);
                all.Add(o);
                Config.Originals = all;
            }
            Config.Save();

            string done = "";
            for (int i = 0; i < elements.Length; i++)
            {
                int e = elements[i], mm = wanted[e < wanted.Length && elements.Length > 1 ? e : i];
                if (was[e] == mm || was[e] == 0 && elements.Length > 1) continue;
                if (was[e] == 0 || mm <= 0 || mm > 65535) { Notice("Element " + (e + 1) + " is not used on this band"); break; }
                if (Math.Abs(mm - was[e]) > MaxChangeMm) { Notice("Not sent: more than " + MaxChangeMm + " mm at once"); break; }
                string what = Format.Band(kHz) + " " + Format.Direction(d) + " at " + Format.MHz(kHz) + " MHz, element " + (e + 1) + ": " + was[e] + " -> " + mm + " mm";
                Result r = Send(RcuProtocol.CmdSetLength, new byte[] { (byte)e, 0, (byte)(mm & 0xFF), (byte)(mm >> 8) }, what);
                Log.Element(what + (Simulated ? " (simulator)" : "") + (r == Result.Ok ? "" : "  NOT DONE: " + r));
                if (r == Result.Ok)
                {
                    done = "Element " + (e + 1) + ": " + mm + " mm";
                    savingUntil = clock.ElapsedMilliseconds + 15000; // stored 12 seconds after the last change
                    continue;
                }
                if (r == Result.Refused) Notice("The RCU-06 refused " + mm + " mm: too short, too long or too far from standard");
                else Report(r, "");
                done = "";
                break;
            }
            if (done.Length > 0) Notice(elements.Length > 1 ? "Original lengths put back" : done);
            else if (elements.Length > 1 && clock.ElapsedMilliseconds >= noticeUntil) Notice("The lengths are the original ones already");
            // Only a fresh reading may decide that nothing is changed any more. If replies were lost, keep the original.
            lengths = null;
            bool fresh = Retry(ReadElementLengths);

            OriginalLengths first = Original();
            if (first != null && fresh && first.KHz == kHz && Same(first.Millimetres, lengths))
            {
                Config.Originals = Config.Originals.FindAll(delegate(OriginalLengths x) { return x != first; });
                Config.Save();
            }
        }

        static bool Retry(Func<bool> read) { return read() || read() || read(); }

        static bool Same(int[] a, int[] b)
        {
            for (int i = 0; i < 6; i++) if (a[i] != b[i]) return false;
            return true;
        }

        bool Simulated { get { return Config.RcuPort == SimulatorTransport.PortName; } }

        OriginalLengths Original()
        {
            if (status == null || status.KHz == 0) return null;
            bool simulated = Simulated;
            int band = status.Band, d = (int)status.Direction;
            return Config.Originals.Find(delegate(OriginalLengths o)
            {
                return o.Simulated == simulated && o.Band == band && o.Direction == d && o.Millimetres != null && o.Millimetres.Length == 6;
            });
        }

        bool ReadElementLengths()
        {
            nextLengths = clock.ElapsedMilliseconds + 2000;
            RcuPacket q = Query(RcuProtocol.CmdLengths);
            if (q == null || q.Com != RcuProtocol.Ok || q.Data.Length < 12) return false;
            int[] mm = new int[6];
            for (int k = 0; k < 6; k++) mm[k] = q.Data[2 * k] | (q.Data[2 * k + 1] << 8);
            lengths = mm;
            return true;
        }

        void DoDirection(BeamDirection d)
        {
            int kHz = status.KHz;
            if (kHz == 0 || Config.Retracted) { Notice("The elements are retracted. Choose a frequency first."); return; }
            Report(SendFrequency(kHz, d, "direction"), "Direction: " + Format.Direction(d));
        }

        void DoRetract()
        {
            Result result = Send(RcuProtocol.CmdRetract, new byte[0], "retract");
            if (result == Result.Ok)
            {
                Config.Retracted = true;   // otherwise following would extend the elements straight away
                Config.Save();
            }
            Report(result, "Retracting the elements");
        }

        void Report(Result r, string ok)
        {
            if (r == Result.Ok) Notice(ok);
            else if (r == Result.Refused) Notice("The RCU-06 refused the command");
            else if (r == Result.Transmitting) Notice("Not sent: " + TransmittingRadio() + " is transmitting");
            else Notice("The RCU-06 did not answer");
        }

        void Notice(string text) { notice = text; noticeUntil = clock.ElapsedMilliseconds + 4000; }

        Result SendFrequency(int kHz, BeamDirection d, string why)
        {
            Result result = Send(RcuProtocol.CmdFrequency, RcuProtocol.FrequencyData(kHz, d), Format.MHz(kHz) + " MHz " + Format.Direction(d) + ", " + why);
            if (result == Result.Ok) { directionSent = d; directionSentAt = clock.ElapsedMilliseconds; }
            return result;
        }

        /// <summary>The direction to keep when only the frequency changes. The status can lag just after a change.</summary>
        BeamDirection CurrentDirection()
        {
            return clock.ElapsedMilliseconds - directionSentAt < 3000 ? directionSent : status.Direction;
        }

        /// <summary>
        /// Sends a command that moves the elements. Sequence numbers of 128 and up tell the controller not to run a
        /// repeated command twice, so it is safe to retry. The transmit check is made again before every try.
        /// </summary>
        Result Send(byte com, byte[] data, string log)
        {
            sequence = (sequence + 1) & 0x7F;
            byte seq = (byte)(sequence | 0x80);
            int[] waits = { 1500, 1500, 1500, 6000, 6000 }; // the controller can be busy for a while writing its memory
            foreach (int wait in waits)
            {
                if (TransmittingRadio().Length > 0) return Result.Transmitting;
                RcuPacket p = Exchange(seq, com, data, wait);
                if (stop.WaitOne(0) || reopen) return Result.NoAnswer;
                if (p == null) continue;
                Log.Write("RCU-06: " + log + " -> " + (p.Com == RcuProtocol.Ok ? "OK" : "refused, code " + p.Com));
                return p.Com == RcuProtocol.Ok ? Result.Ok : Result.Refused;
            }
            Log.Write("RCU-06: " + log + " -> no answer");
            return Result.NoAnswer;
        }

        RcuPacket Query(byte com)
        {
            sequence = (sequence + 1) & 0x7F;
            return Exchange((byte)sequence, com, new byte[0], 1000);
        }

        RcuPacket Exchange(byte seq, byte com, byte[] data, int waitMs)
        {
            byte[] buffer = new byte[256];
            transport.DiscardInput();
            transport.Write(RcuProtocol.Encode(seq, com, data));
            long end = clock.ElapsedMilliseconds + waitMs;
            while (clock.ElapsedMilliseconds < end && !stop.WaitOne(0))
            {
                int n = transport.Read(buffer);
                RcuPacket found = null;
                for (int k = 0; k < n; k++)
                {
                    RcuPacket p = decoder.Feed(buffer[k]);
                    if (p != null && p.Seq == seq) found = p;
                }
                if (found != null) return found;
                if (n == 0) Thread.Sleep(5);
            }
            return null;
        }

        bool PollStatus()
        {
            RcuPacket p = Query(RcuProtocol.CmdStatus);
            RcuStatus s = p != null && p.Com == RcuProtocol.Ok ? RcuStatus.Parse(p.Data) : null;
            if (s == null) return false;
            if (status == null)
                Log.Write("RCU-06 connected on " + Config.RcuPort + ", firmware " + s.FirmwareMajor + "." + s.FirmwareMinor.ToString("00")
                    + ", " + s.MinMHz + "-" + s.MaxMHz + " MHz, now " + s.KHz + " kHz");
            if (s.KHz == 0 && !Config.Retracted && (status == null || status.KHz != 0))
            {
                // Retracted at the RCU-06 itself. Leave the antenna in until the user asks for it again.
                Log.Write("RCU-06 reports the elements retracted");
                Config.Retracted = true;
                Config.Save();
            }
            bool changed = status == null || status.KHz != s.KHz || status.Direction != s.Direction;
            status = s;
            percent = -1;
            distance = 0;
            if (s.Moving)
            {
                RcuPacket q = Query(RcuProtocol.CmdProgress);
                if (q != null && q.Com == RcuProtocol.Ok && q.Data.Length >= 4 && (q.Data[0] | q.Data[1]) != 0)
                {
                    percent = Math.Min(100, (q.Data[2] | (q.Data[3] << 8)) * 100 / 60);
                    distance = q.Data[0] | (q.Data[1] << 8);
                }
            }
            if (!ReadLengths) lengths = null;
            else if (changed || lengths == null || clock.ElapsedMilliseconds >= nextLengths)
            {
                if (changed) lengths = null; // never show the lengths of another band
                ReadElementLengths();
            }
            offline = "";
            return true;
        }

        void SetOffline(string message)
        {
            if (offline != message) Log.Write(message);
            offline = message;
        }

        void CloseTransport()
        {
            if (transport != null) transport.Dispose();
            transport = null;
            status = null;
            lengths = null;
        }

        void Publish(FollowState state)
        {
            AntennaSnapshot a = new AntennaSnapshot();
            a.Status = status;
            a.Online = status != null;
            a.Moving = status != null && status.Moving;
            a.Message = a.Online ? "" : offline.Length > 0 ? offline : "Connecting to the RCU-06";
            a.Percent = percent;
            a.DistanceMm = distance;
            a.LengthsMm = lengths;
            a.Original = Original();
            a.SavingSeconds = (int)Math.Max(0, (savingUntil - clock.ElapsedMilliseconds + 999) / 1000);
            a.Follow = state;
            a.TargetKHz = logic.TargetKHz;
            a.TransmittingRadio = TransmittingRadio();
            a.Notice = clock.ElapsedMilliseconds < noticeUntil ? notice : "";
            snapshot = a;
        }

        public void Dispose()
        {
            stop.Set();
            thread.Join(4000);
            CloseRadios();
        }

        void CloseRadios()
        {
            List<IRadio> all;
            lock (gate) { all = new List<IRadio>(rigs.Values); rigs.Clear(); }
            List<Thread> closing = new List<Thread>();
            foreach (IRadio c in all)
            {
                Thread t = new Thread(c.Dispose);
                t.Start();
                closing.Add(t);
            }
            foreach (Thread t in closing) t.Join(6000);
        }
    }

    public static class Format
    {
        public static string MHz(int kHz)
        {
            return (kHz / 1000.0).ToString("0.000", System.Globalization.CultureInfo.InvariantCulture);
        }

        /// <summary>14.074.000 style, as radios show it.</summary>
        public static string Dial(double hz)
        {
            long v = (long)Math.Round(hz);
            return (v / 1000000) + "." + ((v / 1000) % 1000).ToString("000") + "." + (v % 1000).ToString("000");
        }

        public static string Direction(BeamDirection d)
        {
            return d == BeamDirection.Reverse ? "180\u00B0" : d == BeamDirection.Bidirectional ? "Bi-directional" : "Normal";
        }

        public static string Band(int kHz)
        {
            int[] lo = { 1800, 3500, 5250, 7000, 10100, 14000, 18068, 21000, 24890, 28000, 50000 };
            int[] hi = { 2000, 4000, 5450, 7300, 10150, 14350, 18168, 21450, 24990, 29700, 54000 };
            string[] name = { "160 m", "80 m", "60 m", "40 m", "30 m", "20 m", "17 m", "15 m", "12 m", "10 m", "6 m" };
            for (int i = 0; i < lo.Length; i++) if (kHz >= lo[i] && kHz <= hi[i]) return name[i];
            return "";
        }
    }
}
