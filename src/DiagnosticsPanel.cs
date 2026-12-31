using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Text;
using System.Windows.Forms;

namespace RigBeam
{
    /// <summary>
    /// Settings, Diagnostics tab: works the antenna by hand, like the RCU-06's own screen, and shows what the controller
    /// reports. The buttons act at once. Every movement still goes through the engine, which refuses it while a radio
    /// transmits.
    /// </summary>
    sealed class DiagnosticsPanel : Panel
    {
        static readonly int[] StepsKHz = { 5, 10, 25, 50, 100, 500, 1000 };
        static readonly string[] Bands = { "40 m", "30 m", "20 m", "17 m", "15 m", "12 m", "10 m", "6 m" };
        static readonly int[] BandKHz = { 7100, 10125, 14175, 18118, 21225, 24940, 28500, 50150 };
        /// <summary>Where the antenna last was on each band since RigBeam started, as the control box remembers it.</summary>
        static readonly Dictionary<string, int> last = new Dictionary<string, int>();
        static readonly int[] StepsMm = { 1, 2, 5, 10, 25 };
        static int stepIndex = 2, stepMmIndex = 2;

        /// <summary>Tells the dialog which button Enter presses; null for its usual one.</summary>
        public Action<Button> EnterKey;

        readonly Engine engine;
        readonly Label frequency, state, line, details, length;
        readonly Button down, up, go, retract, follow, shorter, longer, restore;
        readonly CheckBox unlock;
        readonly ComboBox element, stepMm;
        readonly Button[] bands = new Button[8], directions = new Button[3];
        readonly ComboBox step;
        readonly TextBox entry;
        readonly Timer timer = new Timer();
        int chosen, chosenAt, heldSince, repeatAt; // chosen = frequency picked with the buttons; 0 = none
        int wantedMm, wantedAt, wantedElement, wantedKHz; // length picked with the buttons; 0 = none
        BeamDirection wantedDirection;
        Action held;                               // what the button that is held down repeats
        bool sent, sentMm, mouseStep;

        public DiagnosticsPanel(Engine e)
        {
            engine = e;
            BackColor = Theme.Back;
            frequency = Add(Theme.Label("", Theme.Text, 24f), 20, 0, 330, 50);
            frequency.TextAlign = ContentAlignment.MiddleLeft;
            state = Add(Theme.Label("", Theme.Muted, 11f), 350, 0, 230, 50);
            state.TextAlign = ContentAlignment.MiddleRight;
            line = Add(Theme.Label("", Theme.Text, 9.75f), 20, 54, 560, 30);
            line.TextAlign = ContentAlignment.MiddleLeft;
            line.Padding = new Padding(Theme.S(10), 0, 0, 0);

            down = Add(StepButton("Down", delegate { StepBy(-1); }), 20, 96, 92, 44);
            up = Add(StepButton("Up", delegate { StepBy(1); }), 118, 96, 92, 44);
            Label by = Add(Theme.Label("by", Theme.Muted, 9.75f), 220, 104, 22, 28);
            by.TextAlign = ContentAlignment.MiddleLeft;
            step = Drop("Step");
            foreach (int k in StepsKHz) step.Items.Add(k < 1000 ? k + " kHz" : "1 MHz");
            step.SelectedIndex = stepIndex;
            step.SelectedIndexChanged += delegate { stepIndex = step.SelectedIndex; };
            Add(step, 246, 106, 92, 26);
            Label to = Add(Theme.Label("Go to MHz", Theme.Muted, 9.75f), 352, 104, 72, 28);
            to.TextAlign = ContentAlignment.MiddleRight;
            entry = new TextBox();
            entry.BorderStyle = BorderStyle.FixedSingle;
            entry.BackColor = Theme.Panel;
            entry.ForeColor = Theme.Text;
            entry.AccessibleName = "Frequency in MHz";
            Add(entry, 430, 106, 80, 26);
            go = Add(Theme.Button("Go", 60, delegate { GoTo(); }), 518, 102, 62, 34);
            entry.Enter += delegate { if (EnterKey != null) EnterKey(go); };
            entry.Leave += delegate { if (EnterKey != null) EnterKey(null); };

            for (int i = 0; i < 8; i++)
            {
                int n = i;
                bands[i] = Add(Theme.Button(Bands[i], 65, delegate { PickBand(n); }), 20 + 71 * i, 152, 63, 36);
            }
            int x = 20;
            for (int i = 0; i < 3; i++)
            {
                BeamDirection d = (BeamDirection)i;
                int w = i == 2 ? 118 : 84;
                directions[i] = Add(Theme.Button(Format.Direction(d), w, delegate { engine.SetDirection(d); }), x, 200, w, 34);
                x += w + 6;
            }
            retract = Add(Theme.Button("Retract elements", 140, delegate
            {
                if (MessageBox.Show(FindForm(), "Retract all antenna elements?\n\nTo extend them again, choose a band or a frequency.", "RigBeam",
                    MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK) return;
                chosen = 0;
                engine.Retract();
            }), 440, 200, 140, 34);

            follow = Add(Theme.Button("Follow radio again", 150, delegate { chosen = 0; engine.SetFollow(true); }), 20, 246, 150, 34);
            Label hint = Add(Theme.Label("Choosing a frequency or band here turns following off, so that the radio does not move the antenna back.", Theme.Muted, 8.75f), 182, 246, 398, 34);
            hint.TextAlign = ContentAlignment.MiddleLeft;

            details = Add(Theme.Label("", Theme.Muted, 9f), 20, 290, 560, 84);
            details.BackColor = Theme.Panel;
            details.Padding = new Padding(Theme.S(10), Theme.S(7), Theme.S(10), 0);

            unlock = new CheckBox();
            unlock.Text = "Change element lengths for this band and direction";
            unlock.UseMnemonic = false;
            unlock.ForeColor = Theme.Text;
            Add(unlock, 20, 384, 400, 26);
            unlock.CheckedChanged += delegate { if (unlock.Checked && !Confirm()) unlock.Checked = false; wantedMm = 0; };
            element = Drop("Element");
            Add(element, 20, 418, 100, 26);
            element.SelectedIndexChanged += delegate { wantedMm = 0; };
            length = Add(Theme.Label("", Theme.Text, 12f), 128, 414, 92, 34);
            length.TextAlign = ContentAlignment.MiddleRight;
            shorter = Add(StepButton("Shorter", delegate { StepLength(-1); }), 230, 414, 76, 34);
            longer = Add(StepButton("Longer", delegate { StepLength(1); }), 312, 414, 76, 34);
            shorter.Font = longer.Font = Theme.Font(9.75f, false);
            stepMm = Drop("Length step");
            foreach (int k in StepsMm) stepMm.Items.Add(k + " mm");
            stepMm.SelectedIndex = stepMmIndex;
            stepMm.SelectedIndexChanged += delegate { stepMmIndex = stepMm.SelectedIndex; };
            Add(stepMm, 394, 418, 74, 26);
            restore = Add(Theme.Button("Undo all", 106, delegate { Restore(); }), 474, 414, 106, 34);

            timer.Interval = 80;
            timer.Tick += delegate { Tick(); };
            timer.Start();
            Disposed += delegate { timer.Dispose(); };
        }

        T Add<T>(T c, int x, int y, int w, int h) where T : Control
        {
            c.SetBounds(Theme.S(x), Theme.S(y), Theme.S(w), Theme.S(h));
            Controls.Add(c);
            return c;
        }

        /// <summary>A button that steps once when pressed and keeps stepping while it is held.</summary>
        Button StepButton(string text, Action way)
        {
            Button b = Theme.Button(text, 92, null);
            b.Font = Theme.Font(12f, true);
            b.MouseDown += delegate(object o, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                mouseStep = true;
                held = way;
                heldSince = repeatAt = Environment.TickCount;
                way();
            };
            b.MouseUp += delegate { held = null; };
            b.MouseCaptureChanged += delegate { held = null; };
            // A click with the mouse was handled above. This is for the keyboard.
            b.Click += delegate { if (!mouseStep) way(); mouseStep = false; };
            return b;
        }

        static int Since(int tick) { return unchecked(Environment.TickCount - tick); }

        void StepBy(int way)
        {
            AntennaSnapshot a = engine.Antenna;
            if (!a.Online) return;
            int from = chosen > 0 ? chosen : a.Status.KHz, by = StepsKHz[step.SelectedIndex];
            if (from == 0) return;
            // Land on round numbers: up from 14.163 by 25 gives 14.175, then 14.200.
            int to = way > 0 ? (from / by + 1) * by : (from - 1) / by * by;
            int low = a.Status.MinMHz * 1000, high = Math.Min(65535, a.Status.MaxMHz * 1000 + 999);
            Choose(Math.Max(low, Math.Min(high, to)), false);
        }

        void PickBand(int n)
        {
            int kHz;
            Choose(last.TryGetValue(Bands[n], out kHz) ? kHz : BandKHz[n], true);
        }

        void GoTo()
        {
            double mhz;
            if (!double.TryParse(entry.Text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out mhz) || mhz <= 0 || mhz > 65)
            {
                MessageBox.Show(FindForm(), "Type a frequency in MHz, such as 14.200.", "RigBeam", MessageBoxButtons.OK, MessageBoxIcon.Information);
                entry.Focus();
                return;
            }
            Choose((int)Math.Round(mhz * 1000), true);
        }

        /// <summary>With the step buttons the antenna moves only when they have rested, not once for every press.</summary>
        void Choose(int kHz, bool now)
        {
            chosen = kHz;
            chosenAt = Environment.TickCount;
            sent = now;
            if (now) engine.TuneTo(kHz);
            Refresh(engine.Antenna);
        }

        void Tick()
        {
            if (!Visible) { held = null; return; }
            if (held != null && Since(heldSince) > 450 && Since(repeatAt) > 110) { repeatAt = Environment.TickCount; held(); }
            AntennaSnapshot a = engine.Antenna;
            if (!a.Online) chosen = 0;
            if (chosen > 0 && !sent && held == null && Since(chosenAt) > 600)
            {
                sent = true;
                chosenAt = Environment.TickCount;
                engine.TuneTo(chosen);
            }
            // Show the controller's own frequency again once it has taken the new one, or clearly has not.
            if (chosen > 0 && sent && (a.Online && a.Status.KHz == chosen || Since(chosenAt) > 2500)) chosen = 0;
            TickLength(a);
            Refresh(a);
        }

        static void Set(Control c, string text) { if (c.Text != text) c.Text = text; }

        void Refresh(AntennaSnapshot a)
        {
            RcuStatus s = a.Status;
            bool on = a.Online && s != null;
            if (on && s.KHz > 0 && Format.Band(s.KHz).Length > 0) last[Format.Band(s.KHz)] = s.KHz;

            int kHz = chosen > 0 ? chosen : on ? s.KHz : 0;
            Set(frequency, !on ? "--.---" : kHz == 0 ? "Retracted" : Format.MHz(kHz) + " MHz");
            frequency.ForeColor = chosen > 0 ? Theme.Accent : Theme.Text;
            Set(state, !on ? "" : (kHz > 0 && Format.Band(kHz).Length > 0 ? Format.Band(kHz) + ", " : "") + Format.Direction(s.Direction));

            bool following = engine.Config.Follow && !engine.Config.Retracted;
            Color back = Theme.Raised, fore = Theme.Text;
            string text;
            if (!on) { text = a.Message; fore = Theme.Warn; }
            else if (a.Moving && a.TransmittingRadio.Length > 0) { text = "STOP TRANSMITTING - elements are moving (" + a.TransmittingRadio + ")"; back = Theme.Danger; fore = Color.White; }
            else if (a.Moving) { text = "Elements moving - do not transmit" + (a.Percent >= 0 ? "   " + a.Percent + "%" : ""); back = Theme.Warn; fore = Theme.Ink; }
            else if (a.SavingSeconds > 0) { text = "The control box is storing the change - leave it switched on for " + a.SavingSeconds + " s"; back = Theme.Warn; fore = Theme.Ink; }
            else if (a.Notice.Length > 0) text = a.Notice;
            else if (a.TransmittingRadio.Length > 0) { text = a.TransmittingRadio + " is transmitting. The antenna cannot be moved."; fore = Theme.Warn; }
            else if (s.Mode != 0) { text = "A setup menu is open on the control box"; fore = Theme.Warn; }
            else text = following ? "Ready. Following the radio." : "Ready. Not following the radio.";
            Set(line, text);
            line.BackColor = back;
            line.ForeColor = fore;

            string band = on && kHz > 0 ? Format.Band(kHz) : "";
            for (int i = 0; i < 8; i++)
            {
                bool selected = band == Bands[i];
                bands[i].Enabled = on && BandKHz[i] >= s.MinMHz * 1000 && BandKHz[i] <= s.MaxMHz * 1000 + 999;
                Theme.Paint(bands[i], selected ? Theme.Accent : Theme.Raised, selected ? Theme.Ink : Theme.Text);
            }
            for (int i = 0; i < 3; i++)
            {
                bool selected = on && (int)s.Direction == i;
                directions[i].Enabled = on;
                Theme.Paint(directions[i], selected ? Theme.Accent : Theme.Raised, selected ? Theme.Ink : Theme.Text);
            }
            down.Enabled = up.Enabled = on && kHz > 0;
            go.Enabled = retract.Enabled = on;
            follow.Enabled = !following;
            RefreshLength(a, on);
            Set(details, on ? Details(a, s) : "Nothing to show while the RCU-06 is not connected.");
        }

        ComboBox Drop(string name)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Theme.Panel;
            c.ForeColor = Theme.Text;
            c.AccessibleName = name;
            return c;
        }

        // ---- Element lengths ----

        bool Confirm()
        {
            return MessageBox.Show(FindForm(),
                "Ultrabeam sets the element lengths for every band. Changing them alters the SWR and the pattern, and the control box stores each change permanently.\n\n"
                + "- A change applies only to the band and direction selected now. Choose the band first, then the element.\n"
                + "- Change a few millimetres at a time. Then check the SWR on low power, and stop transmitting before the next change.\n"
                + "- Leave the control box switched on until RigBeam says that the change is stored.\n\n"
                + "RigBeam remembers the lengths from before your first change. \"Undo all\" puts them back. \"Factory Default\" on the control box resets it to Ultrabeam's own lengths.",
                "Change element lengths", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) == DialogResult.OK;
        }

        int Element { get { return element.SelectedItem == null ? -1 : int.Parse(((string)element.SelectedItem).Substring(8)) - 1; } }

        void StepLength(int way)
        {
            AntennaSnapshot a = engine.Antenna;
            int e = Element;
            if (!unlock.Checked || !a.Online || a.LengthsMm == null || e < 0 || a.LengthsMm[e] == 0 || chosen > 0) return;
            if (wantedMm == 0 || sentMm)
            {
                if (sentMm && wantedMm > 0) return; // the last change is still on its way
                wantedMm = a.LengthsMm[e];
                wantedElement = e;
                wantedKHz = a.Status.KHz;
                wantedDirection = a.Status.Direction;
            }
            sentMm = false;
            wantedMm = Math.Max(1, wantedMm + way * StepsMm[stepMm.SelectedIndex]);
            wantedAt = Environment.TickCount;
        }

        void TickLength(AntennaSnapshot a)
        {
            if (wantedMm == 0) return;
            if (!a.Online || a.Status.KHz != wantedKHz || a.Status.Direction != wantedDirection || chosen > 0) { wantedMm = 0; return; }
            if (!sentMm)
            {
                if (held != null || a.Moving || Since(wantedAt) < 800) return;
                sentMm = true;
                wantedAt = Environment.TickCount;
                engine.SetLength(wantedElement, wantedMm, wantedKHz, wantedDirection);
            }
            else if (a.LengthsMm != null && a.LengthsMm[wantedElement] == wantedMm || Since(wantedAt) > 3000) wantedMm = 0;
        }

        void Restore()
        {
            AntennaSnapshot a = engine.Antenna;
            if (a.Original == null || !a.Online) return;
            wantedMm = 0;
            // Lengths differ along the band, so they can only be put back at the frequency where they were read.
            if (a.Status.KHz != a.Original.KHz) { Choose(a.Original.KHz, true); return; }
            engine.RestoreLengths(a.Original);
        }

        void RefreshLength(AntennaSnapshot a, bool on)
        {
            bool able = on && a.Status.CanSetLengths && a.Status.KHz > 0;
            unlock.Enabled = able;
            Set(unlock, on && !a.Status.CanSetLengths ? "Changing element lengths needs RCU-06 firmware 4.42 or later" : "Change element lengths for this band and direction");
            if (a.LengthsMm != null)
            {
                List<string> names = new List<string>();
                for (int i = 0; i < 6; i++) if (a.LengthsMm[i] > 0) names.Add("Element " + (i + 1));
                bool same = names.Count == element.Items.Count;
                for (int i = 0; same && i < names.Count; i++) same = names[i] == (string)element.Items[i];
                if (!same)
                {
                    string old = element.SelectedItem as string;
                    element.Items.Clear();
                    element.Items.AddRange(names.ToArray());
                    if (names.Count > 0) element.SelectedIndex = Math.Max(0, names.IndexOf(old ?? ""));
                }
            }
            int e = Element;
            bool known = able && a.LengthsMm != null && e >= 0 && a.LengthsMm[e] > 0;
            Set(length, wantedMm > 0 ? wantedMm + " mm" : known ? a.LengthsMm[e] + " mm" : "");
            length.ForeColor = wantedMm > 0 ? Theme.Accent : unlock.Checked ? Theme.Text : Theme.Muted;
            bool ready = known && unlock.Checked && chosen == 0;
            element.Enabled = stepMm.Enabled = ready;
            shorter.Enabled = longer.Enabled = ready;
            restore.Enabled = able && unlock.Checked && a.Original != null && !a.Moving;
            Set(restore, able && a.Original != null && a.Original.KHz != a.Status.KHz ? "Go to " + Format.MHz(a.Original.KHz) : "Undo all");
        }

        static string Details(AntennaSnapshot a, RcuStatus s)
        {
            StringBuilder b = new StringBuilder();
            b.Append("Controller:  firmware ").Append(s.FirmwareMajor).Append('.').Append(s.FirmwareMinor.ToString("00"));
            b.Append(",  range ").Append(s.MinMHz).Append(" to ").Append(s.MaxMHz).Append(" MHz");
            b.Append(",  band number ").Append(s.Band).Append('\n');
            string[] modes = { "normal", "adjusting factory presets", "adjusting band data", "adjusting user settings" };
            b.Append("Screen:  ").Append(s.DisplayOff ? "off" : "on").Append(",  mode ").Append(s.Mode < modes.Length ? modes[s.Mode] : s.Mode.ToString()).Append('\n');
            b.Append("Motors:  ");
            if (!s.Moving) b.Append("stopped");
            else
            {
                string moving = "";
                for (int i = 0; i < 8; i++) if ((s.MotorBits & (1 << i)) != 0) moving += (moving.Length > 0 ? ", " : "") + (i + 1);
                b.Append("moving ").Append(moving);
                if (a.DistanceMm > 0) b.Append(",  ").Append(a.DistanceMm).Append(" mm to travel,  ").Append(Math.Max(0, a.Percent)).Append("% done");
            }
            b.Append("\nElement lengths for this band:  ");
            string lengths = "";
            if (a.LengthsMm != null)
                for (int i = 0; i < a.LengthsMm.Length; i++)
                    if (a.LengthsMm[i] > 0) lengths += (lengths.Length > 0 ? ",   " : "") + (i + 1) + ":  " + a.LengthsMm[i] + " mm";
            b.Append(a.LengthsMm == null ? "not read" : lengths.Length == 0 ? "none" : lengths);
            return b.ToString();
        }
    }
}
