using System;
using System.Collections.Generic;
using System.Drawing;
using System.Media;
using System.Windows.Forms;

namespace RigBeam
{
    sealed class MainForm : Form
    {
        readonly AppConfig config;
        readonly Engine engine;
        readonly Updater updater;
        readonly Button update, add;
        readonly AntennaPanel antenna;
        readonly Panel radios;
        readonly Label empty;
        readonly List<RadioCard> cards = new List<RadioCard>();
        readonly Timer timer = new Timer();

        public MainForm()
        {
            config = AppConfig.Load();
            engine = new Engine(config);
            updater = new Updater(config);
            Text = "RigBeam - Made by GI8RPM";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.75f, false);
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(Theme.S(700), Theme.S(480));
            ClientSize = new Size(Math.Max(Theme.S(700), config.WindowWidth), config.WindowHeight > 0 ? config.WindowHeight : Theme.S(560));
            TopMost = config.AlwaysOnTop;
            KeyPreview = true;

            antenna = new AntennaPanel(engine);
            antenna.SettingsClicked += delegate { OpenSettings(); };
            antenna.Dock = DockStyle.Top;

            Panel head = new Panel();
            head.Height = Theme.S(52);
            head.Dock = DockStyle.Top;
            Label title = Theme.Label("Radios", Theme.Text, 12.5f);
            title.TextAlign = ContentAlignment.MiddleLeft;
            title.SetBounds(Theme.S(20), Theme.S(8), Theme.S(300), Theme.S(36));
            add = Theme.Button("Add radio", 140, delegate { if (config.UseOmniRig) OmniRigDialog.ShowOmniRig(this); else AddRadio(); });
            head.Controls.Add(title);
            head.Controls.Add(add);
            update = Theme.Button("Restart to update", 150, delegate { if (Updater.Install(false)) Close(); });
            Theme.Paint(update, Theme.Good, Theme.Ink);
            update.Visible = false;
            head.Controls.Add(update);
            head.Layout += delegate { add.Location = new Point(head.Width - add.Width - Theme.S(20), Theme.S(9)); update.Location = new Point(add.Left - update.Width - Theme.S(8), add.Top); };

            radios = new Panel();
            radios.Dock = DockStyle.Fill;
            radios.AutoScroll = true;
            radios.Layout += delegate { PlaceCards(); };
            empty = Theme.Label("No radios yet. Choose Add radio to set up the first one.", Theme.Muted, 10.5f);
            empty.SetBounds(Theme.S(20), Theme.S(6), Theme.S(600), Theme.S(30));
            radios.Controls.Add(empty);

            Controls.Add(radios);
            Controls.Add(head);
            Controls.Add(antenna);
            BuildCards();
            timer.Interval = 150;
            timer.Tick += delegate { RefreshAll(); };
            timer.Start();
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(this); }

        void BuildCards()
        {
            radios.SuspendLayout();
            foreach (RadioCard c in cards) { radios.Controls.Remove(c); c.Dispose(); }
            cards.Clear();
            foreach (RadioConfig r in config.Shown)
            {
                RadioCard c = new RadioCard(r.Id);
                c.Click += delegate { engine.Activate(c.RadioId); RefreshAll(); };
                c.EditClicked += delegate { EditRadio(c.RadioId); };
                cards.Add(c);
                radios.Controls.Add(c);
            }
            empty.Visible = cards.Count == 0;
            add.Text = config.UseOmniRig ? "OmniRig settings" : "Add radio";
            radios.ResumeLayout(true);
            RefreshAll();
        }

        void PlaceCards()
        {
            int y = radios.AutoScrollPosition.Y;
            foreach (RadioCard c in cards)
            {
                c.SetBounds(Theme.S(20), y, Math.Max(100, radios.ClientSize.Width - Theme.S(40)), c.Height);
                y += c.Height + Theme.S(8);
            }
        }

        void RefreshAll()
        {
            for (int i = 0; i < cards.Count && i < config.Shown.Count; i++)
                cards[i].Show(config.Shown[i], i + 1, config.Shown[i].Id == config.ActiveId, engine.Rig(config.Shown[i].Id));
            string active = "";
            foreach (RadioConfig r in config.Shown) if (r.Id == config.ActiveId) active = r.Name;
            antenna.Show(engine.Antenna, config, active);
            if (update.Visible != updater.Ready.Length > 0) update.Visible = updater.Ready.Length > 0;
        }

        void AddRadio()
        {
            RadioConfig r = new RadioConfig();
            r.TcpPort = config.NextTcpPort();
            using (RadioDialog d = new RadioDialog(r, config, true))
            {
                if (d.ShowDialog(this) != DialogResult.OK || d.Result == null) return;
                config.Radios.Add(d.Result);
                if (config.Radios.Count == 1) config.ActiveId = d.Result.Id;
                config.Save();
                engine.StartRadio(d.Result);
            }
            BuildCards();
        }

        void EditRadio(string id)
        {
            RadioConfig o = config.UseOmniRig ? config.Shown.Find(delegate(RadioConfig r) { return r.Id == id; }) : null;
            if (o != null)
            {
                using (OmniRigDialog d = new OmniRigDialog(o))
                {
                    if (d.ShowDialog(this) != DialogResult.OK) return;
                    o.Name = d.RadioName;
                }
                config.Save();
                engine.StartRadio(o);
                RefreshAll();
                return;
            }
            int i = config.Radios.FindIndex(delegate(RadioConfig r) { return r.Id == id; });
            if (i < 0) return;
            // The radio is released while it is edited so that Test can use its port.
            Cursor = Cursors.WaitCursor;
            engine.StopRadio(id);
            Cursor = Cursors.Default;
            RadioConfig keep = config.Radios[i];
            using (RadioDialog d = new RadioDialog(keep, config, false))
            {
                if (d.ShowDialog(this) == DialogResult.OK)
                {
                    if (d.DeleteRequested)
                    {
                        config.Radios.RemoveAt(i);
                        if (config.ActiveId == id) config.ActiveId = "";
                        keep = null;
                    }
                    else if (d.Result != null) config.Radios[i] = keep = d.Result;
                    config.Save();
                }
            }
            if (keep != null) engine.StartRadio(keep);
            BuildCards();
        }

        void OpenSettings()
        {
            string before = config.RcuPort;
            bool chosen;
            using (SettingsDialog d = new SettingsDialog(config, updater, engine))
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                chosen = d.OmniRigChosen;
            }
            TopMost = config.AlwaysOnTop;
            if (config.RcuPort != before) engine.ReopenAntenna();
            if (chosen != config.UseOmniRig)
            {
                Cursor = Cursors.WaitCursor;
                engine.UseOmniRig(chosen);
                Cursor = Cursors.Default;
                BuildCards();
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key)
        {
            int n = key - Keys.F1;
            if (n >= 0 && n < 12 && n < config.Shown.Count) { engine.Activate(config.Shown[n].Id); RefreshAll(); return true; }
            return base.ProcessCmdKey(ref msg, key);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            timer.Stop();
            if (WindowState == FormWindowState.Normal) { config.WindowWidth = ClientSize.Width; config.WindowHeight = ClientSize.Height; }
            config.Save();
            Hide();
            updater.Dispose();
            engine.Dispose();
            base.OnFormClosing(e);
        }
    }

    /// <summary>Top half of the window: antenna frequency, direction, status bar and the antenna buttons.</summary>
    sealed class AntennaPanel : Panel
    {
        public event EventHandler SettingsClicked;

        readonly Engine engine;
        readonly Button follow, tune, retract, settings;
        readonly Button[] directions = new Button[3];
        readonly Font big = Theme.Font(34f, false), mid = Theme.Font(12.5f, false), small = Theme.Font(9.75f, false), status = Theme.Font(11f, true);
        string shown = "", line = "", activeName = "";
        Color lineBack = Theme.Raised, lineFore = Theme.Text;
        AntennaSnapshot a = new AntennaSnapshot();
        bool alarmed;

        public AntennaPanel(Engine e)
        {
            engine = e;
            DoubleBuffered = true;
            ResizeRedraw = true;
            BackColor = Theme.Panel;
            Height = Theme.S(230);
            for (int i = 0; i < 3; i++)
            {
                BeamDirection d = (BeamDirection)i;
                directions[i] = Theme.Button(Format.Direction(d), i == 2 ? 118 : 84, delegate { engine.SetDirection(d); });
                directions[i].AccessibleName = "Direction " + Format.Direction(d);
                Controls.Add(directions[i]);
            }
            follow = Theme.Button("Follow", 130, delegate { engine.SetFollow(!engine.Config.Follow || engine.Config.Retracted); });
            tune = Theme.Button("Tune now", 100, delegate { engine.TuneNow(); });
            retract = Theme.Button("Retract elements", 140, delegate
            {
                if (MessageBox.Show(FindForm(), "Retract all antenna elements?\n\nFollowing stays paused until you turn it on again.", "RigBeam",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) engine.Retract();
            });
            settings = Theme.Button("Settings", 90, delegate { if (SettingsClicked != null) SettingsClicked(this, EventArgs.Empty); });
            Controls.Add(follow); Controls.Add(tune); Controls.Add(retract); Controls.Add(settings);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (settings == null) return;
            int m = Theme.S(20), gap = Theme.S(8), right = Width - m;
            settings.Location = new Point(right - settings.Width, Theme.S(14));
            int x = right, y = Theme.S(72);
            for (int i = 2; i >= 0; i--) { x -= directions[i].Width; directions[i].Location = new Point(x, y); x -= gap; }
            y = Theme.S(178);
            follow.Location = new Point(m, y);
            tune.Location = new Point(follow.Right + gap, y);
            retract.Location = new Point(right - retract.Width, y);
        }

        public void Show(AntennaSnapshot s, AppConfig c, string active)
        {
            a = s;
            activeName = active;
            bool following = c.Follow && !c.Retracted;
            Describe(c, following);

            bool on = a.Online;
            for (int i = 0; i < 3; i++)
            {
                bool selected = on && (int)a.Status.Direction == i;
                directions[i].Enabled = on;
                Theme.Paint(directions[i], selected ? Theme.Accent : Theme.Raised, selected ? Theme.Ink : Theme.Text);
            }
            string f = following ? "Following: on" : "Following: off";
            if (follow.Text != f) follow.Text = f;
            Theme.Paint(follow, following ? Theme.Accent : Theme.Raised, following ? Theme.Ink : Theme.Text);
            tune.Enabled = retract.Enabled = on;

            bool danger = a.Moving && a.TransmittingRadio.Length > 0;
            if (danger && !alarmed) SystemSounds.Exclamation.Play();
            alarmed = danger;

            string now = line + lineBack + a.Online + a.Percent + a.Moving + (on ? a.Status.KHz + "," + a.Status.Direction + a.Status.DisplayOff : "") + a.Message + engine.Config.RcuPort + c.Retracted;
            if (now == shown) return;
            shown = now;
            AccessibleName = "Antenna. " + line;
            Invalidate();
        }

        void Set(string text, Color back, Color fore) { line = text; lineBack = back; lineFore = fore; }

        void Describe(AppConfig c, bool following)
        {
            string tx = a.TransmittingRadio;
            if (a.Moving && tx.Length > 0) { Set("STOP TRANSMITTING - elements are moving (" + tx + ")", Theme.Danger, Color.White); return; }
            if (!a.Online) { Set(a.Message, Theme.Raised, Theme.Warn); return; }
            if (a.Moving) { Set("Elements moving - do not transmit" + (a.Percent >= 0 ? "   " + a.Percent + "%" : ""), Theme.Warn, Theme.Ink); return; }
            if (a.Notice.Length > 0) { Set(a.Notice, Theme.Raised, Theme.Text); return; }
            if (c.Retracted) { Set("Elements retracted. Turn following on to extend them again.", Theme.Raised, Theme.Warn); return; }
            switch (a.Follow)
            {
                case FollowState.Off: Set("Not following. The antenna stays where it is.", Theme.Raised, Theme.Muted); break;
                case FollowState.NoRadio: Set("Choose which radio has the antenna", Theme.Raised, Theme.Warn); break;
                case FollowState.RadioOffline: Set("Waiting for " + activeName + " to connect", Theme.Raised, Theme.Warn); break;
                case FollowState.OutOfRange: Set(activeName + " is outside the antenna's range (" + a.Status.MinMHz + "-" + a.Status.MaxMHz + " MHz)", Theme.Raised, Theme.Warn); break;
                case FollowState.Holding: Set("Retune to " + Format.MHz(a.TargetKHz) + " is waiting" + (tx.Length > 0 ? " - " + tx + " is transmitting" : ""), Theme.Raised, Theme.Warn); break;
                case FollowState.Settling: Set("Waiting for the dial to rest", Theme.Raised, Theme.Text); break;
                case FollowState.Refused: Set("The RCU-06 refused " + Format.MHz(a.TargetKHz) + " MHz", Theme.Raised, Theme.Warn); break;
                default: Set("On frequency, following " + activeName, Theme.Raised, Theme.Good); break;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Graphics g = e.Graphics;
            int m = Theme.S(20);
            Theme.Text1(g, "Antenna", mid, Theme.Text, new Rectangle(m, Theme.S(14), Theme.S(90), Theme.S(34)), 0);
            Theme.Dot(g, a.Online ? Theme.Good : Theme.Danger, m + Theme.S(94), Theme.S(27), Theme.S(10));
            string port = engine.Config.RcuPort;
            string link = !a.Online ? "RCU-06 not connected" : port == SimulatorTransport.PortName ? "Simulated RCU-06" : "RCU-06 on " + port;
            if (a.Online && a.Status.DisplayOff) link += ", display off";
            Theme.Text1(g, link, small, Theme.Muted, new Rectangle(m + Theme.S(112), Theme.S(14), Math.Max(10, settings.Left - m - Theme.S(122)), Theme.S(34)), 0);

            string f = !a.Online ? "--.---" : a.Status.KHz == 0 ? "Retracted" : Format.MHz(a.Status.KHz);
            int room = directions[0].Left - m - Theme.S(10);
            Size sz = TextRenderer.MeasureText(g, f, big, new Size(9999, 999), TextFormatFlags.NoPadding);
            Theme.Text1(g, f, big, Theme.Text, new Rectangle(m, Theme.S(54), room, Theme.S(66)), 0);
            if (a.Online && a.Status.KHz > 0)
                Theme.Text1(g, "MHz   " + Format.Band(a.Status.KHz), mid, Theme.Muted, new Rectangle(m + sz.Width + Theme.S(10), Theme.S(70), Math.Max(10, room - sz.Width - Theme.S(10)), Theme.S(44)), 0);

            Rectangle bar = new Rectangle(m, Theme.S(128), Width - 2 * m, Theme.S(38));
            Theme.Fill(g, lineBack, bar);
            if (a.Moving && a.Percent >= 0 && a.TransmittingRadio.Length == 0)
                Theme.Fill(g, Color.FromArgb(230, 160, 30), new Rectangle(bar.X, bar.Bottom - Theme.S(5), bar.Width * a.Percent / 100, Theme.S(5)));
            Theme.Text1(g, line, status, lineFore, new Rectangle(bar.X + Theme.S(12), bar.Y, bar.Width - Theme.S(24), bar.Height), 0);
        }
    }
}
