using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

namespace RigBeam
{
    sealed class SettingsDialog : FormBase
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        static readonly int[] Steps = { 10, 25, 50, 100 };
        static readonly int[] Settles = { 500, 1000, 2000, 3000, 5000 };
        static readonly PortItem Simulator = new PortItem { Name = SimulatorTransport.PortName, Text = "Simulator (no antenna connected)" };

        readonly AppConfig config;
        public bool OmniRigChosen { get { return source.SelectedIndex == 1; } }

        readonly ComboBox source, port, step, settle;
        readonly CheckBox hold, top, autostart, autoupdate;
        readonly Timer timer = new Timer();

        public SettingsDialog(AppConfig c, Updater updater, Engine engine) : base("Settings", 600, 560)
        {
            config = c;
            const int bottom = 510;
            Panel general = Put(new Panel(), 0, 50, 600, bottom - 50);
            DiagnosticsPanel diagnostics = new DiagnosticsPanel(engine);
            Put(diagnostics, 0, 50, 600, bottom - 50);
            diagnostics.Visible = false;
            Button first = Theme.Button("General", 110, null), second = Theme.Button("Diagnostics", 110, null);
            EventHandler pick = delegate(object o, EventArgs e)
            {
                bool d = o == second;
                general.Visible = !d;
                diagnostics.Visible = d;
                engine.ReadLengths = d;
                Theme.Paint(first, d ? Theme.Raised : Theme.Accent, d ? Theme.Text : Theme.Ink);
                Theme.Paint(second, d ? Theme.Accent : Theme.Raised, d ? Theme.Ink : Theme.Text);
            };
            first.Click += pick;
            second.Click += pick;
            Put(first, LabelX, 12, 110, 32);
            Put(second, LabelX + 116, 12, 110, 32);
            pick(first, EventArgs.Empty);
            FormClosed += delegate { engine.ReadLengths = false; };
            Page = general;
            int y = 8;
            Caption("Read radios with", y);
            source = Combo(y, 410, false, "Read radios with", "Hamlib (built in)", "OmniRig");
            source.SelectedIndex = c.UseOmniRig ? 1 : 0;
            y += 30;
            Hint("Choose OmniRig if JTDX or your logger already uses it. Each choice keeps its own radios.", FieldX, y, 410, 34);
            y += 44;
            Caption("RCU-06 USB port", y);
            port = Combo(y, 410, true, "RCU-06 USB port");
            port.DropDown += delegate { FillPorts(PortFrom(port)); };
            FillPorts(c.RcuPort);
            y += 30;
            Hint("Not sure which one? Unplug the RCU-06, open the list, plug it in and open the list again.", FieldX, y, 410, 34);
            y += 44;
            Caption("Retune after", y);
            step = Combo(y, 150, false, "Retune after");
            foreach (int s in Steps) step.Items.Add(s + " kHz");
            step.SelectedIndex = Math.Max(0, Array.IndexOf(Steps, c.StepKHz));
            Hint("How far you tune before the antenna moves.", 334, y + 5, 256, 20);
            y += 36;
            Caption("Wait for dial", y);
            settle = Combo(y, 150, false, "Wait for dial");
            foreach (int s in Settles) settle.Items.Add((s / 1000.0).ToString("0.#") + (s == 1000 ? " second" : " seconds"));
            settle.SelectedIndex = Math.Max(0, Array.IndexOf(Settles, c.SettleMs));
            Hint("How long the dial must rest first.", 334, y + 5, 256, 20);
            y += 42;
            hold = Check("Hold the antenna while any connected radio transmits", c.HoldForAnyRadio, y, 410);
            y += 28;
            Hint("If off, only the radio that has the antenna is checked.", FieldX + 18, y, 392, 20);
            y += 28;
            top = Check("Keep the window on top", c.AlwaysOnTop, y, 410);
            y += 28;
            autostart = Check("Start RigBeam with Windows", GetAutostart(), y, 410);
            y += 28;
            autoupdate = Check("Update RigBeam automatically", c.AutoUpdate, y, 410);
            y = bottom - 50 - 26;
            Label about = Hint("", LabelX, y, 418, 20);
            MethodInvoker show = delegate
            {
                string t = "RigBeam " + Updater.Current + ", with Hamlib 4.7.2" + (updater.Status.Length > 0 ? "  -  " + updater.Status : "");
                if (about.Text != t) about.Text = t;
            };
            show();
            timer.Interval = 300;
            timer.Tick += delegate { show(); };
            timer.Start();
            Disposed += delegate { timer.Dispose(); };
            Label credit = Put(Theme.Label("Made by GI8RPM", Theme.Accent, 9.75f), 440, y, 140, 20);
            credit.TextAlign = ContentAlignment.MiddleRight;
            Page = this;
            y = bottom + 2;
            Button check = Theme.Button("Check for updates", 140, delegate { updater.CheckNow(); show(); });
            check.Location = new Point(Theme.S(158), Theme.S(y));
            Controls.Add(check);
            Button log = Theme.Button("Open log folder", 130, delegate
            {
                try { Directory.CreateDirectory(AppConfig.Folder); Process.Start("explorer.exe", "\"" + AppConfig.Folder + "\""); } catch (Exception) { }
            });
            log.Location = new Point(Theme.S(LabelX), Theme.S(y));
            Button save = Theme.Button("Save", 80, delegate { Save(); });
            Theme.Paint(save, Theme.Accent, Theme.Ink);
            save.Location = new Point(Theme.S(500), Theme.S(y));
            Button cancel = Theme.Button("Cancel", 80, null);
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(Theme.S(412), Theme.S(y));
            Controls.Add(log); Controls.Add(cancel); Controls.Add(save);
            AcceptButton = save;
            CancelButton = cancel;
            diagnostics.EnterKey = delegate(Button b) { AcceptButton = b ?? save; };
        }

        void FillPorts(string select)
        {
            port.Items.Clear();
            foreach (PortItem i in SerialPorts.List()) port.Items.Add(i);
            port.Items.Add(Simulator);
            SelectPort(port, select);
        }

        void Save()
        {
            string p = PortFrom(port);
            if (OmniRigChosen && !OmniRigConnection.Installed)
            {
                MessageBox.Show(this, "OmniRig is not installed on this PC. Install it from dxatlas.com/omnirig and set up your radios in it, then choose it here.",
                    "RigBeam", MessageBoxButtons.OK, MessageBoxIcon.Information);
                source.Focus();
                return;
            }
            if (!OmniRigChosen) foreach (RadioConfig r in config.Radios)
                if (p.Length > 0 && string.Equals(r.Port, p, StringComparison.OrdinalIgnoreCase))
                {
                    MessageBox.Show(this, p + " is already used by " + r.Name + ".", "RigBeam", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    port.Focus();
                    return;
                }
            if (p != config.RcuPort) config.Retracted = false;
            config.RcuPort = p;
            config.StepKHz = Steps[step.SelectedIndex];
            config.SettleMs = Settles[settle.SelectedIndex];
            config.HoldForAnyRadio = hold.Checked;
            config.AlwaysOnTop = top.Checked;
            config.AutoUpdate = autoupdate.Checked;
            SetAutostart(autostart.Checked);
            config.Save();
            DialogResult = DialogResult.OK;
        }

        static bool GetAutostart()
        {
            try { using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey)) return k != null && k.GetValue("RigBeam") != null; }
            catch (Exception) { return false; }
        }

        static void SetAutostart(bool on)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (on) k.SetValue("RigBeam", "\"" + Application.ExecutablePath + "\"");
                    else k.DeleteValue("RigBeam", false);
                }
            }
            catch (Exception e) { Log.Write("Start with Windows could not be changed: " + e.Message); }
        }
    }
}
