using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Windows.Forms;

namespace RigBeam
{
    sealed class RadioDialog : FormBase
    {
        public RadioConfig Result;
        public bool DeleteRequested;

        readonly RadioConfig source;
        readonly AppConfig all;
        readonly TextBox name, search, civ, extra, tcp;
        readonly ListBox list;
        readonly ComboBox port, baud, rts, dtr;
        readonly Label testResult;
        readonly Button test;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        List<RigModel> models = new List<RigModel>();
        RigConnection testing;
        int testStarted;
        bool nameTyped;

        public RadioDialog(RadioConfig radio, AppConfig config, bool isNew) : base(isNew ? "Add radio" : "Edit radio", 620, 546)
        {
            source = radio;
            all = config;
            int y = 18;
            Caption("Name", y);
            name = Input(radio.Name, y, 430, "Name");
            nameTyped = radio.Name.Length > 0;
            name.KeyPress += delegate { nameTyped = true; };
            y += 40;
            Caption("Radio model", y);
            search = Input("", y, 430, "Search for a radio model");
            search.TextChanged += delegate { Filter(); };
            y += 28;
            list = new ListBox();
            list.BorderStyle = BorderStyle.FixedSingle;
            list.BackColor = Theme.Panel;
            list.ForeColor = Theme.Text;
            list.IntegralHeight = false;
            list.AccessibleName = "Radio model";
            Put(list, FieldX, y, 430, 128);
            list.SelectedIndexChanged += delegate { ModelPicked(); };
            y += 132;
            Hint("Type part of the name above, such as 7300 or K4.", FieldX, y, 430, 20);
            y += 30;
            Caption("Port", y);
            port = Combo(y, 430, true, "Port");
            port.DropDown += delegate { FillPorts(); };
            FillPorts();
            SelectPort(port, radio.Port);
            y += 30;
            Hint("For a network radio, type its address and port, such as 192.168.1.20:4992.", FieldX, y, 430, 20);
            y += 30;
            Caption("Speed", y);
            baud = Combo(y, 150, false, "Speed", "Default", "1200", "2400", "4800", "9600", "19200", "38400", "57600", "115200");
            baud.SelectedItem = radio.Baud > 0 ? radio.Baud.ToString() : "Default";
            if (baud.SelectedIndex < 0) baud.SelectedIndex = 0;
            Label c = Put(Theme.Label("CI-V address", Theme.Text, 9.75f), 345, y, 95, 26);
            c.TextAlign = ContentAlignment.MiddleLeft;
            civ = Input(radio.CivAddress > 0 ? radio.CivAddress.ToString("X2") : "", y, 60, "CI-V address in hex");
            civ.Left = Theme.S(440);
            Hint("hex, Icom only", 508, y + 5, 100, 20);
            y += 40;
            Caption("RTS line", y);
            rts = Combo(y, 150, false, "RTS line", "Default", "On", "Off");
            Label d = Put(Theme.Label("DTR line", Theme.Text, 9.75f), 345, y, 95, 26);
            d.TextAlign = ContentAlignment.MiddleLeft;
            dtr = Combo(y, 160, false, "DTR line", "Default", "On", "Off");
            dtr.Left = Theme.S(440);
            rts.SelectedIndex = radio.Rts == "ON" ? 1 : radio.Rts == "OFF" ? 2 : 0;
            dtr.SelectedIndex = radio.Dtr == "ON" ? 1 : radio.Dtr == "OFF" ? 2 : 0;
            y += 30;
            Hint("If the radio transmits when it connects, set both to Off.", FieldX, y, 430, 20);
            y += 30;
            Caption("Hamlib options", y);
            extra = Input(radio.ExtraOptions, y, 430, "Extra Hamlib options");
            y += 40;
            Caption("Sharing port", y);
            tcp = Input(radio.TcpPort.ToString(), y, 80, "Sharing port");
            Hint("Other programs can use this radio as \"Hamlib NET rigctl\"\nat 127.0.0.1 and this port.", 262, y - 4, 345, 36);
            y += 46;

            test = Theme.Button("Test", 80, delegate { ToggleTest(); });
            test.Location = new Point(Theme.S(LabelX), Theme.S(y));
            Controls.Add(test);
            testResult = Put(Theme.Label("", Theme.Muted, 9f), 110, y, 230, 36);
            testResult.TextAlign = ContentAlignment.MiddleLeft;
            Button save = Theme.Button("Save", 80, delegate { Save(); });
            Theme.Paint(save, Theme.Accent, Theme.Ink);
            save.Location = new Point(Theme.S(520), Theme.S(y));
            Button cancel = Theme.Button("Cancel", 80, null);
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(Theme.S(432), Theme.S(y));
            if (!isNew)
            {
                Button delete = Theme.Button("Delete", 80, delegate
                {
                    if (MessageBox.Show(this, "Delete " + source.Name + " from RigBeam?", "RigBeam", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                    DeleteRequested = true;
                    DialogResult = DialogResult.OK;
                });
                delete.Location = new Point(Theme.S(344), Theme.S(y));
                Controls.Add(delete);
            }
            Controls.Add(cancel);
            Controls.Add(save);
            AcceptButton = save;
            CancelButton = cancel;
            timer.Interval = 250;
            timer.Tick += delegate { ShowTest(); };
            Shown += delegate { LoadModels(); };
        }

        void FillPorts()
        {
            string now = PortFrom(port);
            port.Items.Clear();
            foreach (PortItem i in SerialPorts.List()) port.Items.Add(i);
            SelectPort(port, now);
        }

        void LoadModels()
        {
            list.Items.Add("Loading the Hamlib radio list...");
            ThreadPool.QueueUserWorkItem(delegate
            {
                List<RigModel> found = null;
                string error = "";
                try { found = Hamlib.Models(); } catch (Exception e) { error = e.Message; }
                try
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        if (found == null)
                        {
                            list.Items.Clear();
                            list.Items.Add("Hamlib could not start: " + error);
                            return;
                        }
                        models = found;
                        Filter();
                        search.Focus();
                    });
                }
                catch (InvalidOperationException) { } // the dialog was closed
            });
        }

        static string Plain(string s) { return s.Replace("-", "").Replace(" ", "").ToLowerInvariant(); }

        void Filter()
        {
            RigModel selected = list.SelectedItem as RigModel;
            int id = selected != null ? selected.Id : source.ModelId;
            string[] words = search.Text.ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            list.BeginUpdate();
            list.Items.Clear();
            foreach (RigModel m in models)
            {
                string hay = m.ToString().ToLowerInvariant(), plain = Plain(hay);
                bool ok = true;
                foreach (string w in words) if (!hay.Contains(w) && !plain.Contains(Plain(w))) { ok = false; break; }
                if (ok) list.Items.Add(m);
            }
            foreach (object o in list.Items) if (((RigModel)o).Id == id) { list.SelectedItem = o; break; }
            if (list.SelectedIndex < 0 && words.Length > 0 && list.Items.Count == 1) list.SelectedIndex = 0;
            list.EndUpdate();
        }

        void ModelPicked()
        {
            RigModel m = list.SelectedItem as RigModel;
            if (m == null) return;
            civ.Enabled = m.Maker == "Icom" || civ.Text.Length > 0;
            if (!nameTyped) name.Text = m.Model;
        }

        RadioConfig Read(bool testOnly)
        {
            RigModel m = list.SelectedItem as RigModel;
            if (m == null) return Complain(list, "Choose the radio model from the list.");
            RadioConfig r = source.Clone();
            r.Name = name.Text.Trim();
            r.ModelId = m.Id;
            r.ModelName = m.Maker + " " + m.Model;
            r.Port = PortFrom(port);
            r.Baud = baud.SelectedIndex <= 0 ? 0 : int.Parse((string)baud.SelectedItem);
            r.Rts = rts.SelectedIndex == 1 ? "ON" : rts.SelectedIndex == 2 ? "OFF" : "";
            r.Dtr = dtr.SelectedIndex == 1 ? "ON" : dtr.SelectedIndex == 2 ? "OFF" : "";
            r.ExtraOptions = extra.Text.Trim();
            string hex = civ.Text.Trim().TrimEnd('h', 'H');
            if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex.Substring(2);
            r.CivAddress = 0;
            if (hex.Length > 0 && (!int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out r.CivAddress) || r.CivAddress > 255))
                return Complain(civ, "The CI-V address is a hex number such as 94.");
            if (!int.TryParse(tcp.Text.Trim(), out r.TcpPort) || r.TcpPort < 1024 || r.TcpPort > 65535)
                return Complain(tcp, "The sharing port must be a number from 1024 to 65535.");
            if (r.Port.Length == 0 && m.Maker != "Hamlib") return Complain(port, "Choose the port the radio is connected to.");
            if (r.Port.Length > 0 && string.Equals(r.Port, all.RcuPort, StringComparison.OrdinalIgnoreCase))
                return Complain(port, r.Port + " is set as the RCU-06 port.");
            foreach (RadioConfig o in all.Radios)
            {
                if (o.Id == r.Id) continue;
                if (r.Port.Length > 0 && string.Equals(o.Port, r.Port, StringComparison.OrdinalIgnoreCase))
                    return Complain(port, r.Port + " is already used by " + o.Name + ".");
                if (o.TcpPort == r.TcpPort) return Complain(tcp, "Sharing port " + r.TcpPort + " is already used by " + o.Name + ".");
            }
            if (!testOnly && r.Name.Length == 0) return Complain(name, "Give the radio a name.");
            return r;
        }

        RadioConfig Complain(Control c, string message)
        {
            MessageBox.Show(this, message, "RigBeam", MessageBoxButtons.OK, MessageBoxIcon.Information);
            c.Focus();
            return null;
        }

        void Save()
        {
            RadioConfig r = Read(false);
            if (r == null) return;
            StopTest();
            Result = r;
            DialogResult = DialogResult.OK;
        }

        void ToggleTest()
        {
            if (testing != null) { StopTest(); testResult.Text = ""; return; }
            RadioConfig r = Read(true);
            if (r == null) return;
            TcpListener l = new TcpListener(IPAddress.Loopback, 0);
            l.Start();
            r.TcpPort = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            if (r.Name.Length == 0) r.Name = "Test";
            testing = new RigConnection(r);
            testStarted = Environment.TickCount;
            test.Text = "Stop";
            timer.Start();
            ShowTest();
        }

        void ShowTest()
        {
            if (testing == null) return;
            RigSnapshot s = testing.Snapshot;
            if (s.Online)
            {
                testResult.ForeColor = Theme.Good;
                testResult.Text = "Working: " + Format.Dial(s.FreqHz) + " " + s.Mode;
            }
            else
            {
                bool starting = s.Message == "Starting";
                testResult.ForeColor = starting ? Theme.Muted : Theme.Warn;
                testResult.Text = starting ? "Connecting... " + unchecked(Environment.TickCount - testStarted) / 1000 + " s" : s.Message;
            }
        }

        void StopTest()
        {
            timer.Stop();
            if (testing != null) { Cursor = Cursors.WaitCursor; testing.Dispose(); Cursor = Cursors.Default; }
            testing = null;
            test.Text = "Test";
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            StopTest();
            base.OnFormClosing(e);
        }
    }
}
