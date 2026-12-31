using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RigBeam
{
    public sealed class RigModel
    {
        public int Id;
        public string Maker, Model, Status;
        public override string ToString()
        {
            return Maker + " " + Model + (Status == "Stable" ? "" : "  (" + Status.ToLowerInvariant() + ")");
        }
    }

    public static class Hamlib
    {
        static List<RigModel> models;
        static readonly object gate = new object();

        public static string RigctldPath
        {
            get
            {
                string custom = Environment.GetEnvironmentVariable("RIGBEAM_RIGCTLD");
                if (!string.IsNullOrEmpty(custom)) return custom;
                return Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "hamlib"), "rigctld.exe");
            }
        }

        public static ProcessStartInfo StartInfo(string arguments)
        {
            ProcessStartInfo i = new ProcessStartInfo(RigctldPath, arguments);
            i.UseShellExecute = false;
            i.CreateNoWindow = true;
            i.RedirectStandardOutput = true;
            i.RedirectStandardError = true;
            i.WorkingDirectory = Path.GetDirectoryName(RigctldPath);
            return i;
        }

        /// <summary>Every radio this copy of Hamlib supports.</summary>
        public static List<RigModel> Models()
        {
            lock (gate)
            {
                if (models != null) return models;
                using (Process p = Process.Start(StartInfo("-l")))
                {
                    p.ErrorDataReceived += delegate { };
                    p.BeginErrorReadLine();
                    List<RigModel> found = ParseModels(p.StandardOutput.ReadToEnd());
                    p.WaitForExit(5000);
                    if (found.Count == 0) throw new InvalidOperationException("Hamlib returned no radio models.");
                    models = found;
                }
                return models;
            }
        }

        public static List<RigModel> ParseModels(string text)
        {
            List<RigModel> list = new List<RigModel>();
            int mfg = -1, model = 0, version = 0, status = 0, macro = 0;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.TrimEnd();
                if (mfg < 0)
                {
                    if (!line.Contains("Mfg") || !line.Contains("Status")) continue;
                    mfg = line.IndexOf("Mfg"); model = line.IndexOf("Model");
                    version = line.IndexOf("Version"); status = line.IndexOf("Status");
                    macro = line.IndexOf("Macro");
                    continue;
                }
                int id;
                if (line.Length <= status || !int.TryParse(line.Substring(0, mfg).Trim(), out id)) continue;
                RigModel m = new RigModel();
                m.Id = id;
                m.Maker = line.Substring(mfg, model - mfg).Trim();
                m.Model = line.Substring(model, version - model).Trim();
                m.Status = (macro > status && line.Length > macro ? line.Substring(status, macro - status) : line.Substring(status)).Trim();
                list.Add(m);
            }
            list.Sort(delegate(RigModel a, RigModel b)
            {
                int c = string.Compare(a.Maker, b.Maker, StringComparison.OrdinalIgnoreCase);
                return c != 0 ? c : string.Compare(a.Model, b.Model, StringComparison.OrdinalIgnoreCase);
            });
            return list;
        }

        static string Quote(string s) { return "\"" + s.Replace("\"", "") + "\""; }

        public static string Arguments(RadioConfig r)
        {
            StringBuilder a = new StringBuilder();
            a.Append("-m ").Append(r.ModelId.ToString(CultureInfo.InvariantCulture));
            if (r.Port.Trim().Length > 0) a.Append(" -r ").Append(Quote(DevicePath(r.Port.Trim())));
            if (r.Baud > 0) a.Append(" -s ").Append(r.Baud.ToString(CultureInfo.InvariantCulture));
            if (r.CivAddress > 0) a.Append(" -c ").Append(r.CivAddress.ToString(CultureInfo.InvariantCulture));
            string conf = "cache_timeout=250";
            if (r.Rts.Length > 0) conf += ",rts_state=" + r.Rts;
            if (r.Dtr.Length > 0) conf += ",dtr_state=" + r.Dtr;
            if (r.ExtraOptions.Trim().Length > 0) conf += "," + r.ExtraOptions.Trim().Trim(',').Replace(" ", "");
            a.Append(" -C ").Append(Quote(conf));
            a.Append(" -T 127.0.0.1 -t ").Append(r.TcpPort.ToString(CultureInfo.InvariantCulture));
            return a.ToString();
        }

        /// <summary>Windows needs the \\.\ form for COM10 and above.</summary>
        static string DevicePath(string port)
        {
            return Regex.IsMatch(port, @"^COM\d{2,}$", RegexOptions.IgnoreCase) ? @"\\.\" + port : port;
        }

        public static string Explain(int code)
        {
            switch (-Math.Abs(code))
            {
                case -2: return "Hamlib does not accept these settings";
                case -5: return "No answer from the radio";
                case -6: return "The port cannot be used";
                case -8: return "The radio sent an unexpected answer (check the model and speed)";
                case -9: return "The radio rejected the request";
                case -13: case -14: return "CI-V bus error";
                case -20: return "The radio is switched off";
                default: return "Hamlib error " + code;
            }
        }
    }

    /// <summary>Ends the Hamlib processes with RigBeam, even if RigBeam crashes, so no COM port stays locked.</summary>
    static class ChildJob
    {
        [StructLayout(LayoutKind.Sequential)]
        struct Basic
        {
            public long PerProcessUserTimeLimit, PerJobUserTimeLimit;
            public uint LimitFlags;
            public UIntPtr MinimumWorkingSetSize, MaximumWorkingSetSize;
            public uint ActiveProcessLimit;
            public UIntPtr Affinity;
            public uint PriorityClass, SchedulingClass;
        }
        [StructLayout(LayoutKind.Sequential)]
        struct Extended
        {
            public Basic BasicLimits;
            public ulong Io1, Io2, Io3, Io4, Io5, Io6;
            public UIntPtr ProcessMemoryLimit, JobMemoryLimit, PeakProcessMemoryUsed, PeakJobMemoryUsed;
        }
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr CreateJobObjectW(IntPtr attributes, string name);
        [DllImport("kernel32.dll")] static extern bool SetInformationJobObject(IntPtr job, int infoClass, ref Extended info, int length);
        [DllImport("kernel32.dll")] static extern bool AssignProcessToJobObject(IntPtr job, IntPtr process);

        static IntPtr job;
        static bool tried;
        static readonly object gate = new object();

        public static void Add(Process p)
        {
            lock (gate)
            {
                try
                {
                    if (!tried)
                    {
                        tried = true;
                        job = CreateJobObjectW(IntPtr.Zero, null);
                        Extended e = new Extended();
                        e.BasicLimits.LimitFlags = 0x2000; // kill on job close
                        SetInformationJobObject(job, 9, ref e, Marshal.SizeOf(typeof(Extended)));
                    }
                    if (job != IntPtr.Zero) AssignProcessToJobObject(job, p.Handle);
                }
                catch (Exception) { }
            }
        }
    }

    /// <summary>Explains in plain words why a COM port cannot be used. Returns "" if nothing is wrong with it.</summary>
    static class ComPort
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern uint QueryDosDeviceW(string name, StringBuilder target, uint length);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr CreateFileW(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr handle);

        static bool IsCom(string port) { return Regex.IsMatch(port, @"^COM\d+$", RegexOptions.IgnoreCase); }

        /// <summary>Only looks the port up. It does not open it.</summary>
        public static string Missing(string port)
        {
            if (!IsCom(port) || Path.DirectorySeparatorChar != '\\') return "";
            if (QueryDosDeviceW(port, new StringBuilder(1024), 1024) != 0 || Marshal.GetLastWin32Error() != 2) return "";
            return port + " was not found. Is the radio plugged in and switched on?";
        }

        /// <summary>Also opens the port for a moment, so use it only after Hamlib has failed.</summary>
        public static string Problem(string port)
        {
            string missing = Missing(port);
            if (missing.Length > 0 || !IsCom(port) || Path.DirectorySeparatorChar != '\\') return missing;
            IntPtr h = CreateFileW(@"\\.\" + port, 0xC0000000, 0, IntPtr.Zero, 3, 0, IntPtr.Zero);
            int error = Marshal.GetLastWin32Error();
            if (h != new IntPtr(-1)) { CloseHandle(h); return ""; }
            return error == 5 || error == 32 ? port + " is in use by another program" : port + " cannot be opened (Windows error " + error + ")";
        }
    }

    /// <summary>What is known about a radio at one moment. Never changed after it is published.</summary>
    public sealed class RigSnapshot
    {
        public bool Online, PttKnown, Transmitting;
        public double FreqHz;
        public string Mode = "", Message = "Starting", Model = "";
        public int Tick = Environment.TickCount;
        public bool Fresh { get { return Online && unchecked(Environment.TickCount - Tick) < 4000; } }
    }

    /// <summary>A radio that is read through Hamlib or OmniRig.</summary>
    public interface IRadio : IDisposable
    {
        RadioConfig Config { get; }
        RigSnapshot Snapshot { get; }
    }

    /// <summary>Runs one Hamlib rigctld for one radio and polls it. Other programs can use the same rigctld.</summary>
    public sealed class RigConnection : IRadio
    {
        const int PollMs = 300;
        public RadioConfig Config { get; private set; }
        volatile RigSnapshot snapshot = new RigSnapshot();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        readonly Thread thread;
        Process process;
        TcpClient client;
        NetworkStream stream;
        readonly byte[] buffer = new byte[4096];
        string pending = "";
        readonly Queue<string> output = new Queue<string>(); // the last lines Hamlib printed

        public RigSnapshot Snapshot { get { return snapshot; } }

        public RigConnection(RadioConfig config)
        {
            Config = config.Clone();
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "Radio " + config.Name;
            thread.Start();
        }

        void Fail(string message)
        {
            if (snapshot.Message != message)
            {
                Log.Write(Config.Name + ": " + message);
                lock (output) foreach (string l in output) Log.Write("    hamlib: " + l);
            }
            RigSnapshot s = new RigSnapshot();
            s.Message = message;
            snapshot = s;
        }

        void Run()
        {
            while (!stop.WaitOne(0))
            {
                try
                {
                    Open();
                    Poll();
                }
                catch (Exception e)
                {
                    if (!stop.WaitOne(0))
                    {
                        bool dropped = e is IOException || e is SocketException;
                        Close(); // frees the port, so that it can be checked
                        Fail(dropped ? Reason() : e.Message);
                    }
                }
                Close();
                if (stop.WaitOne(4000)) break;
            }
            Close();
        }

        void Open()
        {
            try
            {
                TcpListener l = new TcpListener(IPAddress.Loopback, Config.TcpPort);
                l.ExclusiveAddressUse = true;
                l.Start();
                l.Stop();
            }
            catch (SocketException)
            {
                throw new InvalidOperationException("Sharing port " + Config.TcpPort + " is used by another program");
            }
            if (!File.Exists(Hamlib.RigctldPath)) throw new InvalidOperationException("Hamlib is missing. Reinstall RigBeam.");

            string missing = ComPort.Missing(Config.Port.Trim());
            if (missing.Length > 0) throw new InvalidOperationException(missing);

            lock (output) output.Clear();
            string arguments = Hamlib.Arguments(Config);
            if (snapshot.Message == "Starting") Log.Write(Config.Name + ": rigctld " + arguments);
            process = new Process();
            process.StartInfo = Hamlib.StartInfo(arguments);
            DataReceivedEventHandler keep = delegate(object o, DataReceivedEventArgs e)
            {
                if (string.IsNullOrEmpty(e.Data)) return;
                string line = e.Data.Trim();
                if (line.Length == 0) return;
                lock (output)
                {
                    if (output.Contains(line)) return; // Hamlib repeats itself while a radio is off
                    output.Enqueue(line);
                    if (output.Count > 8) output.Dequeue();
                }
            };
            process.OutputDataReceived += keep;
            process.ErrorDataReceived += keep;
            process.Start();
            ChildJob.Add(process);
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            int started = Environment.TickCount;
            while (true)
            {
                if (stop.WaitOne(150)) throw new OperationCanceledException();
                if (process.HasExited) throw new InvalidOperationException(ExitReason());
                TcpClient c = new TcpClient();
                try
                {
                    c.Connect(IPAddress.Loopback, Config.TcpPort);
                    c.NoDelay = true;
                    client = c;
                    stream = c.GetStream();
                    stream.ReadTimeout = 15000;
                    stream.WriteTimeout = 3000;
                    pending = "";
                    return;
                }
                catch (SocketException)
                {
                    c.Close();
                    if (unchecked(Environment.TickCount - started) > 20000) throw new InvalidOperationException("Hamlib did not start");
                }
            }
        }

        /// <summary>
        /// Why Hamlib dropped the connection, which is what rigctld does when it cannot open the radio. Its own
        /// explanation cannot be used: on Windows that text stays in rigctld's buffer when it is stopped.
        /// </summary>
        string Reason()
        {
            string port = Config.Port.Trim();
            if (port.Length == 0) return "Hamlib stopped";
            string problem = ComPort.Problem(port);
            return problem.Length > 0 ? problem : Hamlib.Explain(-5);
        }

        string ExitReason()
        {
            Thread.Sleep(150);
            string last = "";
            lock (output) foreach (string l in output) last = l;
            return last.Length == 0 ? "Hamlib stopped" : "Hamlib stopped: " + last;
        }

        /// <summary>Sends one command in extended form and returns its lines. "code" gets the RPRT value.</summary>
        List<string> Ask(string command, out int code)
        {
            byte[] b = Encoding.ASCII.GetBytes("+\\" + command + "\n");
            stream.Write(b, 0, b.Length);
            List<string> lines = new List<string>();
            while (true)
            {
                int nl;
                while ((nl = pending.IndexOf('\n')) >= 0)
                {
                    string line = pending.Substring(0, nl).Trim();
                    pending = pending.Substring(nl + 1);
                    if (line.StartsWith("RPRT"))
                    {
                        if (!int.TryParse(line.Substring(4).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out code)) code = -8;
                        return lines;
                    }
                    if (line.Length > 0) lines.Add(line);
                }
                int n = stream.Read(buffer, 0, buffer.Length);
                if (n <= 0) throw new IOException("closed");
                pending += Encoding.ASCII.GetString(buffer, 0, n);
            }
        }

        static string Value(List<string> lines, string name)
        {
            foreach (string l in lines)
                if (l.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) return l.Substring(name.Length + 1).Trim();
            return "";
        }

        void Poll()
        {
            int errors = 0, round = 0, code;
            // Without this check Hamlib answers "not transmitting" for radios whose transmit state it cannot read.
            bool pttSupported = !Value(Ask("dump_caps", out code), "Can get PTT").StartsWith("N");
            if (!pttSupported) Log.Write(Config.Name + ": Hamlib cannot read the transmit state of this radio");
            string mode = "";
            while (!stop.WaitOne(PollMs))
            {
                if (process.HasExited) throw new InvalidOperationException(ExitReason());
                RigSnapshot s = new RigSnapshot();
                s.Tick = Environment.TickCount;

                bool ptt = false;
                if (pttSupported)
                {
                    List<string> r = Ask("get_ptt", out code);
                    if (code == 0) ptt = Value(r, "PTT") != "0";
                    else if (code == -11 || code == -4) pttSupported = false;
                    else { Failed(code, ref errors); continue; }
                }
                double hz = 0;
                List<string> f = Ask("get_freq", out code);
                if (code != 0 || !double.TryParse(Value(f, "Frequency"), NumberStyles.Float, CultureInfo.InvariantCulture, out hz))
                {
                    Failed(code == 0 ? -8 : code, ref errors);
                    continue;
                }
                if (round++ % 4 == 0)
                {
                    List<string> m = Ask("get_mode", out code);
                    if (code == 0) mode = Value(m, "Mode");
                }
                errors = 0;
                if (!snapshot.Online) Log.Write(Config.Name + ": connected");
                s.Online = true;
                s.Message = "";
                s.PttKnown = pttSupported;
                s.Transmitting = ptt;
                s.FreqHz = hz;
                s.Mode = mode;
                snapshot = s;
            }
        }

        /// <summary>Counts a failed poll. After three the radio is shown as offline; after ten Hamlib is restarted.</summary>
        void Failed(int code, ref int errors)
        {
            errors++;
            if (errors >= 3 || !snapshot.Online) Fail(Hamlib.Explain(code));
            if (errors >= 10) throw new InvalidOperationException(Hamlib.Explain(code));
        }

        void Close()
        {
            try { if (client != null) client.Close(); } catch (Exception) { }
            client = null;
            Process p = process;
            process = null;
            if (p == null) return;
            try { if (!p.HasExited) { p.Kill(); p.WaitForExit(2000); } } catch (Exception) { }
            p.Dispose();
        }

        public void Dispose()
        {
            stop.Set();
            try { TcpClient c = client; if (c != null) c.Close(); } catch (Exception) { }
            thread.Join(5000);
        }
    }
}
