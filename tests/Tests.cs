// Console tests for the parts that decide what the antenna does. Build and run with tests/run.sh.
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using RigBeam;

static class Tests
{
    static int failed, passed;
    static void Is(object want, object got, string what)
    {
        if (Equals(want, got)) { passed++; return; }
        failed++;
        Console.WriteLine("FAIL " + what + ": expected " + want + ", got " + got);
    }
    static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", " "); }
    static RcuPacket Decode(byte[] b) { RcuDecoder d = new RcuDecoder(); RcuPacket r = null; foreach (byte x in b) r = d.Feed(x) ?? r; return r; }

    static void Protocol()
    {
        Is("F5 00 01 58 FA", Hex(RcuProtocol.Encode(0, 1)), "status frame");
        Is("F5 00 03 B0 36 00 D3 FA", Hex(RcuProtocol.Encode(0, 3, RcuProtocol.FrequencyData(14000, BeamDirection.Normal))), "14000 kHz frame");
        int quoted = 0;
        for (int seq = 0; seq < 256; seq++)
            for (int v = 0; v < 256; v++)
            {
                byte[] f = RcuProtocol.Encode((byte)seq, 3, (byte)v, 0x36, 1);
                for (int k = 1; k < f.Length - 1; k++) if (f[k] == 0xF5 || f[k] == 0xFA) Is("quoted", "raw", "special byte inside a frame");
                if (f.Length > 8) quoted++;
                RcuPacket p = Decode(f);
                if (p == null || p.Seq != seq || p.Com != 3 || p.Data[0] != v) Is("round trip", "failed", seq + "/" + v);
            }
        Is(true, quoted > 700, "quoting was exercised");
        byte[] bad = RcuProtocol.Encode(5, 1); bad[2] ^= 4;
        Is(null, Decode(bad), "damaged frame dropped");
        RcuDecoder d2 = new RcuDecoder();
        foreach (byte b in new byte[] { 1, 2, 0xF5, 9, 9 }) d2.Feed(b);
        RcuPacket got = null;
        foreach (byte b in RcuProtocol.Encode(7, 0)) got = d2.Feed(b) ?? got;
        Is(7, got == null ? -1 : (int)got.Seq, "recovers after a cut-off frame");
        RcuStatus s = RcuStatus.Parse(new byte[] { 41, 4, 0, 0xB0, 0x36, 3, 0x72, 2, 0, 5, 6, 54 });
        Is("4.41 14000 Bidirectional True True 6-54", s.FirmwareMajor + "." + s.FirmwareMinor + " " + s.KHz + " " + s.Direction + " " + s.DisplayOff + " " + s.Moving + " " + s.MinMHz + "-" + s.MaxMHz, "status fields");
        Is(null, RcuStatus.Parse(new byte[11]), "short status rejected");
        Is(false, s.CanSetLengths, "firmware 4.41 cannot change lengths");
        s.FirmwareMinor = 42;
        Is(true, s.CanSetLengths, "firmware 4.42 can");
    }

    static FollowInput In(string radio, double kHz, int ant, long now)
    {
        FollowInput i = new FollowInput();
        i.Follow = i.AntennaOnline = i.RadioOnline = true;
        i.RadioId = radio; i.FreqHz = kHz * 1000; i.AntennaKHz = ant; i.NowMs = now;
        i.MinMHz = 6; i.MaxMHz = 54; i.StepKHz = 25; i.SettleMs = 1000;
        return i;
    }

    static void Follow()
    {
        FollowLogic f = new FollowLogic();
        Is(FollowState.OnFrequency, f.Step(In("a", 14160, 14150, 0)), "start: close enough, no move");
        Is(FollowState.OnFrequency, f.Step(In("a", 14174, 14150, 100)), "24 kHz is under the step");
        Is(FollowState.Settling, f.Step(In("a", 14175, 14150, 200)), "25 kHz starts settling");
        Is(FollowState.Settling, f.Step(In("a", 14190, 14150, 1100)), "still tuning");
        Is(FollowState.Settling, f.Step(In("a", 14190, 14150, 2000)), "rest not long enough");
        Is(FollowState.Send, f.Step(In("a", 14190, 14150, 2100)), "rested, send");
        f.Sent(14190);
        Is(FollowState.OnFrequency, f.Step(In("a", 14190, 14150, 2200)), "not sent twice while the status lags");
        Is(FollowState.OnFrequency, f.Step(In("a", 14190, 14300, 2300)), "change made on the panel is left alone");
        Is(FollowState.Send, f.Step(In("b", 7100, 14190, 2400)), "switching radio moves at once");
        FollowInput i = In("b", 7100, 14190, 2500); i.Transmitting = true;
        Is(FollowState.Holding, f.Step(i), "held during transmit");
        Is(FollowState.Holding, f.Step(In("b", 7100, 14190, 3400)), "held just after transmit");
        Is(FollowState.Send, f.Step(In("b", 7100, 14190, 3600)), "sent once transmit is over");
        f.Sent(7100);
        Is(FollowState.OutOfRange, f.Step(In("b", 3700, 7100, 3700)), "80 m is out of range");
        Is(FollowState.OutOfRange, f.Step(In("b", 145500, 7100, 3800)), "2 m is out of range");
        Is(FollowState.OnFrequency, f.Step(In("b", 7105, 7100, 3900)), "back in range");
        i = In("b", 21000, 7100, 4000); i.RadioOnline = false;
        Is(FollowState.RadioOffline, f.Step(i), "radio lost: stay");
        i = In("b", 21000, 7100, 4100); i.Follow = false;
        Is(FollowState.Off, f.Step(i), "follow off");
        f.Step(In("b", 21000, 7100, 6000));
        Is(FollowState.Send, f.Step(In("b", 21000, 7100, 7000)), "21 MHz");
        f.WasRefused(21000);
        Is(FollowState.Refused, f.Step(In("b", 21000, 7100, 9000)), "refusal is not repeated");
        f.Step(In("b", 21100, 7100, 9100));
        Is(FollowState.Send, f.Step(In("b", 21100, 7100, 10200)), "tries again after tuning on");
        f.Sent(21100);
        f.Force();
        Is(FollowState.Send, f.Step(In("b", 21100, 21100, 10300)), "force after retract sends the same frequency");
        i = In("b", 21100, 0, 10400); i.AntennaOnline = false;
        f.Sent(21100); f.Step(i);
        Is(FollowState.OnFrequency, f.Step(In("b", 21110, 21100, 10500)), "reconnect does not move needlessly");
    }

    static void Models(string file)
    {
        List<RigModel> m = Hamlib.ParseModels(File.ReadAllText(file));
        Is(true, m.Count > 300, "model count " + m.Count);
        RigModel r = m.Find(delegate(RigModel x) { return x.Id == 3073; });
        Is("Icom IC-7300", r == null ? "" : r.ToString(), "IC-7300");
        r = m.Find(delegate(RigModel x) { return x.Id == 5; });
        Is("TRXManager TRXManager 5.7.630+", r == null ? "" : r.ToString(), "long model name");
        foreach (RigModel x in m) if (x.Maker == "" || x.Model == "" || x.Status.Contains(" ")) Is("clean", x.Maker + "|" + x.Model + "|" + x.Status, "model row " + x.Id);
        RadioConfig c = new RadioConfig(); c.ModelId = 3073; c.Port = "COM12"; c.Baud = 19200; c.CivAddress = 0x94; c.Rts = "OFF"; c.ExtraOptions = "retry=2, timeout=300";
        Is("-m 3073 -r \"\\\\.\\COM12\" -s 19200 -c 148 -C \"cache_timeout=250,rts_state=OFF,retry=2,timeout=300\" -T 127.0.0.1 -t 4532", Hamlib.Arguments(c), "rigctld arguments");
    }

    static void Updates()
    {
        Version v; string h; string good = new string('a', 64);
        Is(true, Updater.ParseLatest("1.1.12 " + good.ToUpper() + "\r\n", out v, out h) && v > new Version(1, 1, 9) && h == good, "latest.txt");
        foreach (string bad in new string[] { "", "1.1 " + good, "1.1.1 abc", "1.1.1 " + good + " x", "<html>", "1.1.1/../x " + good })
            Is(false, Updater.ParseLatest(bad, out v, out h), "bad latest.txt refused: " + bad);
    }

    static bool Wait(Func<bool> f, int ms) { int t = Environment.TickCount; while (Environment.TickCount - t < ms) { if (f()) return true; Thread.Sleep(50); } return f(); }

    /// <summary>The whole engine against real rigctld processes with Hamlib's dummy radio, and an RCU-06 port or the simulator.</summary>
    static void EndToEnd(string rcuPort)
    {
        AppConfig c = new AppConfig();
        c.RcuPort = rcuPort; c.SettleMs = 500;
        for (int k = 0; k < 2; k++)
        {
            RadioConfig r = new RadioConfig();
            r.Name = "Dummy " + (k + 1); r.ModelId = 1; r.ModelName = "Hamlib Dummy"; r.TcpPort = 14532 + 2 * k;
            c.Radios.Add(r);
        }
        string a = c.Radios[0].Id, b = c.Radios[1].Id;
        c.ActiveRadioId = "";
        Engine e = new Engine(c);
        try
        {
            Is(true, Wait(delegate { return e.Antenna.Online && e.Rig(a).Online && e.Rig(b).Online; }, 20000), "everything connects: " + e.Antenna.Message + " / " + e.Rig(a).Message);
            Is(true, e.Rig(a).PttKnown, "transmit state readable");
            Is(true, Client(14532, "F 14200000"), "logger sets radio 1 through the shared port");
            Is(true, Client(14534, "F 28500000"), "logger sets radio 2");
            Is(true, Wait(delegate { return e.Rig(a).FreqHz == 14200000 && e.Rig(b).FreqHz == 28500000; }, 5000), "frequencies are read");
            Is(FollowState.NoRadio, e.Antenna.Follow, "no radio chosen: antenna stays");
            e.Activate(a);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 14200; }, 4000), "radio 1 gets the antenna, at " + e.Antenna.Status.KHz);
            Is(true, e.Antenna.Moving || Wait(delegate { return e.Antenna.Moving; }, 1500), "movement is reported");
            Is(true, Wait(delegate { return !e.Antenna.Moving; }, 12000), "movement ends");
            e.SetDirection(BeamDirection.Reverse);
            Is(true, Wait(delegate { return e.Antenna.Status.Direction == BeamDirection.Reverse; }, 4000), "180 degrees");
            e.Activate(b);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 28500; }, 4000), "radio 2 gets the antenna");
            Is(BeamDirection.Reverse, e.Antenna.Status.Direction, "direction is kept when switching");
            Client(14534, "T 1");
            Is(true, Wait(delegate { return e.Rig(b).Transmitting; }, 3000), "transmit is seen");
            Client(14534, "F 21200000");
            Thread.Sleep(3000);
            Is(28500, e.Antenna.Status.KHz, "antenna holds while transmitting");
            e.SetDirection(BeamDirection.Normal); Thread.Sleep(700);
            Is(BeamDirection.Reverse, e.Antenna.Status.Direction, "direction holds while transmitting");
            e.Retract(); Thread.Sleep(700);
            Is(28500, e.Antenna.Status.KHz, "retract holds while transmitting");
            e.Activate(a); Thread.Sleep(2500);
            Is(28500, e.Antenna.Status.KHz, "switching away still waits for the transmitting radio");
            e.Activate(b);
            Client(14534, "T 0");
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 21200; }, 6000), "moves when transmit ends");
            e.Retract();
            Is(true, Wait(delegate { return c.Retracted; }, 3000), "retracts");
            Client(14534, "F 18100000"); Thread.Sleep(3000);
            Is(true, e.Antenna.Status.KHz != 18100, "stays retracted when the radio is tuned");
            e.SetFollow(true);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 18100; }, 4000), "following again extends the elements");

            // The Diagnostics tab
            e.TuneTo(10125);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 10125; }, 4000), "a frequency chosen by hand");
            Is(false, c.Follow, "that turns following off");
            Client(14534, "F 24900000"); Thread.Sleep(2500);
            Is(10125, e.Antenna.Status.KHz, "the radio no longer moves the antenna");
            Is(null, e.Antenna.LengthsMm, "element lengths are read only when asked for");
            e.ReadLengths = true;
            Is(true, Wait(delegate { return e.Antenna.LengthsMm != null && e.Antenna.LengthsMm[0] > 1000 && e.Antenna.LengthsMm[5] == 0; }, 4000), "element lengths");
            e.TuneTo(3700); Thread.Sleep(1000);
            Is(10125, e.Antenna.Status.KHz, "out of range by hand is not sent");
            Client(14534, "T 1"); Wait(delegate { return e.Rig(b).Transmitting; }, 3000);
            e.TuneTo(14200); Thread.Sleep(1500);
            Is(10125, e.Antenna.Status.KHz, "by hand also holds while transmitting");
            Client(14534, "T 0"); Wait(delegate { return !e.Rig(b).Transmitting; }, 3000);
            e.Retract(); Wait(delegate { return c.Retracted; }, 3000);
            e.TuneTo(14200);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 14200 && !c.Retracted; }, 4000), "a frequency by hand extends retracted elements");

            // Element lengths
            Func<int, int> mm = delegate(int k) { return e.Antenna.LengthsMm == null ? 0 : e.Antenna.LengthsMm[k]; };
            Action still = delegate { Wait(delegate { return e.Antenna.Status.KHz == 14200 && !e.Antenna.Moving && mm(0) > 0; }, 15000); Thread.Sleep(1200); };
            BeamDirection way = e.Antenna.Status.Direction;
            still();
            int len = mm(0), len2 = mm(1);
            e.SetLength(0, len + 10, 14200, way);
            Is(true, Wait(delegate { return mm(0) == len + 10; }, 4000), "element 1 is 10 mm longer");
            Is(len2, mm(1), "element 2 is unchanged");
            Is(true, e.Antenna.SavingSeconds > 5, "storing is announced");
            Is(len, e.Antenna.Original == null ? 0 : e.Antenna.Original.Millimetres[0], "the original is kept");
            still();
            e.SetLength(0, len + 25, 14200, way); Wait(delegate { return mm(0) == len + 25; }, 4000);
            Is(len, e.Antenna.Original.Millimetres[0], "still the first original after a second change");
            still();
            e.SetLength(0, len + 500, 14200, way); Thread.Sleep(1500);
            Is(len + 25, mm(0), "a big jump is not sent");
            e.SetLength(0, len, 14100, way); Thread.Sleep(1500);
            Is(len + 25, mm(0), "not changed for another frequency than the one on the screen");
            e.SetLength(5, 1000, 14200, way); Thread.Sleep(1500);
            Is(0, mm(5), "an unused element is not changed");
            Client(14534, "T 1"); Wait(delegate { return e.Rig(b).Transmitting; }, 3000);
            e.SetLength(0, len + 30, 14200, way); Thread.Sleep(1500);
            Is(len + 25, mm(0), "lengths hold while transmitting");
            Client(14534, "T 0"); Wait(delegate { return !e.Rig(b).Transmitting; }, 3000);
            e.TuneTo(21200); Wait(delegate { return e.Antenna.Status.KHz == 21200; }, 4000);
            Is(null, e.Antenna.Original, "another band has no changes");
            e.TuneTo(14200); still();
            Is(len + 25, mm(0), "the change is still there on the first band");
            e.RestoreLengths(e.Antenna.Original);
            Is(true, Wait(delegate { return mm(0) == len && e.Antenna.Original == null; }, 5000), "undo puts the original back");

            e.SetFollow(true);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 24900; }, 4000), "following the radio again");
        }
        finally { e.Dispose(); }
        Is(false, Client(14532, "F 14000000"), "Hamlib is stopped on exit");

        RadioConfig lost = new RadioConfig();
        lost.Name = "Unplugged"; lost.ModelId = 3073; lost.Port = "COM77"; lost.TcpPort = 14540;
        using (RigConnection x = new RigConnection(lost))
            Is(true, Wait(delegate { return x.Snapshot.Message.StartsWith("COM77 was not found"); }, 25000), "missing port is explained: " + x.Snapshot.Message);
    }

    static object Com(object o, string name, System.Reflection.BindingFlags how, params object[] a) { return o.GetType().InvokeMember(name, how, null, o, a); }

    /// <summary>The engine with radios from OmniRig. A second client changes them, as JTDX would.</summary>
    static void OmniRig()
    {
        const System.Reflection.BindingFlags Get = System.Reflection.BindingFlags.GetProperty, Set = System.Reflection.BindingFlags.SetProperty, Run = System.Reflection.BindingFlags.InvokeMethod;
        Is(true, OmniRigConnection.Installed, "OmniRig is found");
        object app = Activator.CreateInstance(Type.GetTypeFromProgID("OmniRig.OmniRigX"));
        object one = Com(app, "Rig1", Get), two = Com(app, "Rig2", Get);
        AppConfig c = new AppConfig().Checked();
        c.UseOmniRig = true; c.RcuPort = "SIMULATOR"; c.SettleMs = 500;
        string a = "omnirig1", b = "omnirig2";
        Engine e = new Engine(c);
        try
        {
            Is(true, Wait(delegate { return e.Antenna.Online && e.Rig(a).Online && e.Rig(b).Online; }, 15000), "OmniRig radios connect: " + e.Rig(a).Message + " / " + e.Rig(b).Message);
            Is("IC-7300 DIG-U 14074000 True", e.Rig(a).Model + " " + e.Rig(a).Mode + " " + e.Rig(a).FreqHz + " " + e.Rig(a).PttKnown, "rig 1 is read");
            Is(false, e.Rig(b).PttKnown, "rig 2 cannot report transmit, and says so");
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 14074; }, 4000), "antenna follows rig 1");
            Com(one, "Freq", Set, 21074000);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 21074; }, 6000), "antenna follows a change made by another program");
            Com(one, "Tx", Set, 0x00400000);
            Is(true, Wait(delegate { return e.Rig(a).Transmitting; }, 3000), "transmit is seen");
            Com(one, "Freq", Set, 28074000); Thread.Sleep(3000);
            Is(21074, e.Antenna.Status.KHz, "antenna holds while transmitting");
            Com(one, "Tx", Set, 0x00200000);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 28074; }, 6000), "moves when transmit ends");
            e.Activate(b);
            Is(true, Wait(delegate { return e.Antenna.Status.KHz == 7074; }, 4000), "switching to rig 2");
            Com(two, "SendCustomCommand", Run, 2);
            Is(true, Wait(delegate { return e.Rig(b).Message.StartsWith("OmniRig cannot open the port"); }, 3000), "busy port is explained: " + e.Rig(b).Message);
            Com(two, "SendCustomCommand", Run, 4);
            Is(true, Wait(delegate { return e.Rig(b).Online; }, 3000), "rig 2 comes back");
            e.UseOmniRig(false);
            Is(null, e.Rig(a), "changing to Hamlib lets go of OmniRig");
            e.UseOmniRig(true);
            Is(true, Wait(delegate { return e.Rig(a) != null && e.Rig(a).Online; }, 10000), "and back again");
        }
        finally { e.Dispose(); }
    }

    static bool Client(int port, string command)
    {
        try
        {
            using (System.Net.Sockets.TcpClient t = new System.Net.Sockets.TcpClient())
            {
                t.Connect(System.Net.IPAddress.Loopback, port);
                byte[] q = System.Text.Encoding.ASCII.GetBytes(command + "\n"), r = new byte[200];
                t.GetStream().ReadTimeout = 3000;
                t.GetStream().Write(q, 0, q.Length);
                return System.Text.Encoding.ASCII.GetString(r, 0, t.GetStream().Read(r, 0, 200)).StartsWith("RPRT 0");
            }
        }
        catch (Exception) { return false; }
    }

    static int Main(string[] args)
    {
        AppConfig.Folder = Path.Combine(Path.GetTempPath(), "RigBeamTest" + System.Diagnostics.Process.GetCurrentProcess().Id);
        Protocol();
        Follow();
        Updates();
        Models(args[0]);
        for (int k = 1; k < args.Length; k++) { Console.WriteLine("End to end on " + args[k]); if (args[k] == "OMNIRIG") OmniRig(); else EndToEnd(args[k]); }
        if (failed > 0 && File.Exists(Log.FilePath)) Console.WriteLine(File.ReadAllText(Log.FilePath));
        Console.WriteLine(passed + " passed, " + failed + " failed");
        return failed == 0 ? 0 : 1;
    }
}
