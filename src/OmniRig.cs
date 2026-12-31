using System;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace RigBeam
{
    /// <summary>
    /// Reads a radio through OmniRig (by VE3NEA), for people whose other programs already share their radios that way.
    /// OmniRig owns the COM port and does the CAT work; this only asks it for frequency, mode and transmit state.
    /// It is called by name (late binding), so OmniRig is not needed to build or run RigBeam.
    /// </summary>
    public sealed class OmniRigConnection : IRadio
    {
        const int PollMs = 300;
        const int PM_TX = 0x00400000;
        const int ST_ONLINE = 4;

        readonly RadioConfig config;
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        volatile RigSnapshot snapshot = new RigSnapshot();
        readonly Thread thread;

        public RadioConfig Config { get { return config; } }
        public RigSnapshot Snapshot { get { return snapshot; } }

        public OmniRigConnection(RadioConfig c)
        {
            config = c.Clone();
            thread = new Thread(Run);
            thread.IsBackground = true;
            thread.Name = "OmniRig " + c.OmniRig;
            thread.Start();
        }

        public static bool Installed
        {
            get { try { return Type.GetTypeFromProgID("OmniRig.OmniRigX") != null; } catch (Exception) { return false; } }
        }

        static object Create()
        {
            Type t = Type.GetTypeFromProgID("OmniRig.OmniRigX");
            if (t == null) throw new InvalidOperationException("OmniRig is not installed");
            try { return Activator.CreateInstance(t); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        static object Get(object o, string name)
        {
            try { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, null); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        static object Call(object o, string name, params object[] a)
        {
            try { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
        }

        static int Number(object o) { return Convert.ToInt32(o, System.Globalization.CultureInfo.InvariantCulture); }

        static void Release(object o)
        {
            try { if (o != null && Marshal.IsComObject(o)) Marshal.FinalReleaseComObject(o); } catch (Exception) { }
        }

        /// <summary>Opens OmniRig's own settings window, where its radios and ports are chosen.</summary>
        public static void ShowSettings()
        {
            object app = Create();
            try { app.GetType().InvokeMember("DialogVisible", BindingFlags.SetProperty, null, app, new object[] { true }); }
            catch (TargetInvocationException e) { throw e.InnerException ?? e; }
            finally { Release(app); }
        }

        void Fail(string message, string model)
        {
            if (snapshot.Message != message) Log.Write(config.Name + " (OmniRig " + config.OmniRig + "): " + message);
            RigSnapshot s = new RigSnapshot();
            s.Message = message;
            s.Model = model;
            snapshot = s;
        }

        void Run()
        {
            while (!stop.WaitOne(0))
            {
                object app = null, rig = null;
                try
                {
                    app = Create();
                    rig = Get(app, "Rig" + config.OmniRig);
                    while (!stop.WaitOne(PollMs)) Poll(rig);
                }
                catch (Exception e)
                {
                    COMException c = e as COMException;
                    Fail(c != null ? "OmniRig is not responding (" + c.ErrorCode.ToString("X8") + ")" : e.Message, "");
                }
                finally { Release(rig); Release(app); }
                if (stop.WaitOne(4000)) break;
            }
        }

        void Poll(object rig)
        {
            int tick = Environment.TickCount;
            string model = Convert.ToString(Get(rig, "RigType"));
            if (model == "NONE") model = "";
            int status = Number(Get(rig, "Status"));
            if (status != ST_ONLINE) { Fail(Explain(status), model); return; }

            RigSnapshot old = snapshot, s = new RigSnapshot();
            s.Tick = tick;
            s.Model = model;
            // Not every radio file can read the transmit state. OmniRig would then always answer "receiving".
            s.PttKnown = (Number(Get(rig, "ReadableParams")) & PM_TX) != 0;
            s.Transmitting = s.PttKnown && Number(Get(rig, "Tx")) == PM_TX;
            s.FreqHz = Number(Call(rig, "GetRxFrequency"));
            // During a split transmission some radios do not give the receive frequency.
            if (s.FreqHz <= 0 && s.Transmitting && old.Online) s.FreqHz = old.FreqHz;
            s.Mode = Mode(Number(Get(rig, "Mode")));
            s.Online = true;
            s.Message = "";
            if (!old.Online) Log.Write(config.Name + " (OmniRig " + config.OmniRig + "): connected, " + model + (s.PttKnown ? "" : ", transmit state not available"));
            snapshot = s;
        }

        static string Explain(int status)
        {
            switch (status)
            {
                case 0: return "Not set up in OmniRig";
                case 1: return "Switched off in OmniRig";
                case 2: return "OmniRig cannot open the port. Is another program using it?";
                case 3: return Hamlib.Explain(-5);
                default: return "OmniRig status " + status;
            }
        }

        static string Mode(int m)
        {
            switch (m)
            {
                case 0x00800000: case 0x01000000: return "CW";
                case 0x02000000: return "USB";
                case 0x04000000: return "LSB";
                case 0x08000000: return "DIG-U";
                case 0x10000000: return "DIG-L";
                case 0x20000000: return "AM";
                case 0x40000000: return "FM";
                default: return "";
            }
        }

        public void Dispose()
        {
            stop.Set();
            thread.Join(5000);
        }
    }
}
