using System;
using System.Collections.Generic;
using System.IO;
using System.Xml.Serialization;

namespace RigBeam
{
    public class RadioConfig
    {
        public string Id = Guid.NewGuid().ToString("N");
        public string Name = "";
        public int ModelId;
        public string ModelName = "";
        /// <summary>COM port, or host:port for a network radio.</summary>
        public string Port = "";
        public int Baud;                 // 0 = Hamlib's default for the model
        public int CivAddress;           // 0 = Hamlib's default for the model
        public string Rts = "";          // "", "ON" or "OFF"
        public string Dtr = "";
        public string ExtraOptions = ""; // more Hamlib settings: name=value,name=value
        public int TcpPort = 4532;       // where other programs can share this radio
        public int OmniRig;              // 0 = Hamlib, 1 or 2 = that radio in OmniRig

        public RadioConfig Clone() { return (RadioConfig)MemberwiseClone(); }
    }

    /// <summary>Element lengths as they were before RigBeam first changed them, for one band and direction.</summary>
    public class OriginalLengths
    {
        public bool Simulated;
        public int Band, Direction, KHz;   // Band is the controller's own number
        public int[] Millimetres = new int[6];
    }

    public class AppConfig
    {
        public string RcuPort = "";
        public int StepKHz = 25;
        public int SettleMs = 1000;
        public bool HoldForAnyRadio = true;
        public bool Follow = true;
        public bool Retracted;
        public bool AlwaysOnTop;
        public bool AutoUpdate = true;
        public string ActiveRadioId = "";
        /// <summary>Read the radios through OmniRig, not through the Hamlib that comes with RigBeam.</summary>
        public bool UseOmniRig;
        public string ActiveOmniRigId = "omnirig1";
        public int WindowWidth, WindowHeight;
        public List<RadioConfig> Radios = new List<RadioConfig>();
        public List<RadioConfig> OmniRigRadios = new List<RadioConfig>();
        /// <summary>Never changed in place, only replaced, because two threads use it.</summary>
        public List<OriginalLengths> Originals = new List<OriginalLengths>();

        /// <summary>The radios of the chosen kind. Each kind keeps its own list and its own selected radio.</summary>
        [XmlIgnore] public List<RadioConfig> Shown { get { return UseOmniRig ? OmniRigRadios : Radios; } }
        [XmlIgnore] public string ActiveId
        {
            get { return UseOmniRig ? ActiveOmniRigId : ActiveRadioId; }
            set { if (UseOmniRig) ActiveOmniRigId = value; else ActiveRadioId = value; }
        }

        [XmlIgnore] public static string Folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RigBeam");
        static string FilePath { get { return Path.Combine(Folder, "settings.xml"); } }

        public static AppConfig Load()
        {
            if (!File.Exists(FilePath)) return new AppConfig().Checked();
            try
            {
                using (FileStream f = File.OpenRead(FilePath))
                    return ((AppConfig)new XmlSerializer(typeof(AppConfig)).Deserialize(f)).Checked();
            }
            catch (Exception e)
            {
                Log.Write("Settings could not be read, starting with new ones: " + e.Message);
                try { File.Copy(FilePath, FilePath + ".damaged", true); } catch (Exception) { }
                return new AppConfig().Checked();
            }
        }

        public AppConfig Checked()
        {
            for (int n = 1; n <= 2; n++)
            {
                if (OmniRigRadios.Exists(delegate(RadioConfig r) { return r.OmniRig == n; })) continue;
                RadioConfig rig = new RadioConfig();
                rig.Id = "omnirig" + n;
                rig.Name = "Rig " + n;
                rig.OmniRig = n;
                OmniRigRadios.Add(rig);
            }
            StepKHz = Math.Max(5, Math.Min(500, StepKHz));
            SettleMs = Math.Max(200, Math.Min(10000, SettleMs));
            return this;
        }

        static readonly object saveGate = new object();

        public void Save()
        {
            lock (saveGate)
            try
            {
                Directory.CreateDirectory(Folder);
                string tmp = FilePath + ".tmp";
                using (FileStream f = File.Create(tmp)) new XmlSerializer(typeof(AppConfig)).Serialize(f, this);
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null);
                else File.Move(tmp, FilePath);
            }
            catch (Exception e) { Log.Write("Settings could not be saved: " + e.Message); }
        }

        /// <summary>First free sharing port. Skips odd numbers because rotctld normally uses 4533.</summary>
        public int NextTcpPort()
        {
            int p = 4532;
            while (Radios.Exists(delegate(RadioConfig r) { return r.TcpPort == p; })) p += 2;
            return p;
        }
    }

    public static class Log
    {
        static readonly object gate = new object();
        public static string FilePath { get { return Path.Combine(AppConfig.Folder, "log.txt"); } }

        /// <summary>A permanent list of element length changes. Unlike the log, it is never shortened.</summary>
        public static void Element(string text)
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(AppConfig.Folder);
                    File.AppendAllText(Path.Combine(AppConfig.Folder, "element-changes.txt"), DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + text + Environment.NewLine);
                }
                catch (Exception) { }
            }
        }

        public static void Write(string text)
        {
            lock (gate)
            {
                try
                {
                    Directory.CreateDirectory(AppConfig.Folder);
                    FileInfo f = new FileInfo(FilePath);
                    if (f.Exists && f.Length > 1000000)
                    {
                        File.Delete(FilePath + ".old");
                        f.MoveTo(FilePath + ".old");
                    }
                    File.AppendAllText(FilePath, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + "  " + text + Environment.NewLine);
                }
                catch (Exception) { }
            }
        }
    }
}
