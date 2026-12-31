using System;
using System.Drawing;
using System.Windows.Forms;

namespace RigBeam
{
    /// <summary>One radio in the list. Click it, or press Enter or its F key, to give it the antenna.</summary>
    sealed class RadioCard : Control
    {
        public readonly string RadioId;
        public event EventHandler EditClicked;

        readonly Font nameFont = Theme.Font(12.5f, true), small = Theme.Font(9f, false), badge = Theme.Font(9f, true), dial = Theme.Font(18f, false);
        readonly Button edit;
        string title = "", detail = "", shown = "";
        int index;
        bool active, hover, online;
        RigSnapshot rig = new RigSnapshot();

        public RadioCard(string id)
        {
            RadioId = id;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint
                | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = Theme.S(76);
            BackColor = Theme.Panel;
            TabStop = true;
            Cursor = Cursors.Hand;
            AccessibleRole = AccessibleRole.RadioButton;
            edit = Theme.Button("Edit", 56, delegate { if (EditClicked != null) EditClicked(this, EventArgs.Empty); });
            edit.Height = Theme.S(30);
            Controls.Add(edit);
        }

        public void Show(RadioConfig c, int number, bool isActive, RigSnapshot s)
        {
            rig = s ?? new RigSnapshot();
            title = c.Name;
            index = number;
            active = isActive;
            online = rig.Fresh;
            string model = c.OmniRig > 0 ? (rig.Model.Length > 0 ? rig.Model + " through OmniRig" : "OmniRig") : c.ModelName + (c.Port.Length > 0 ? " on " + c.Port : "");
            detail = online ? model : rig.Online ? Hamlib.Explain(-5) : rig.Message;
            string now = title + "|" + detail + "|" + index + active + online + "" + rig.Transmitting + rig.PttKnown + rig.FreqHz + rig.Mode;
            if (now == shown) return;
            shown = now;
            AccessibleName = title + (active ? ", controls the antenna" : "") + ", " + (online ? Format.Dial(rig.FreqHz) + " " + rig.Mode : detail);
            edit.AccessibleName = "Edit " + title;
            Invalidate();
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (edit == null) return; // called once from the base constructor
            edit.Location = new Point(Width - edit.Width - Theme.S(14), (Height - edit.Height) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int w = Width, h = Height, s4 = Theme.S(4);
            g.Clear(hover && !active ? Theme.Raised : Theme.Panel);
            if (active) Theme.Fill(g, Theme.Accent, new Rectangle(0, 0, Theme.S(6), h));
            using (Pen p = new Pen(Focused ? Theme.Text : active ? Theme.Accent : Theme.Line))
                g.DrawRectangle(p, 0, 0, w - 1, h - 1);

            int right = edit.Left - Theme.S(14), x = Theme.S(20);
            int badgeW = Theme.S(44), dialW = Theme.S(176), modeW = Theme.S(70);
            Color dot = online ? Theme.Good : Theme.Danger;
            Theme.Dot(g, dot, x, Theme.S(20), Theme.S(10));

            int tx = right - badgeW, mx = tx - modeW, dx = mx - dialW;
            int left = x + Theme.S(20), leftW = Math.Max(10, (online ? dx : right) - left - Theme.S(8));
            Size nameSize = TextRenderer.MeasureText(g, title, nameFont, new Size(9999, 99), TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
            Theme.Text1(g, title, nameFont, Theme.Text, new Rectangle(left, Theme.S(10), leftW, Theme.S(28)), 0);
            string tag = active ? "Has the antenna" : index <= 12 ? "F" + index : "";
            int tagX = left + nameSize.Width + Theme.S(12);
            if (tag.Length > 0 && tagX + Theme.S(active ? 100 : 30) < left + leftW)
                Theme.Text1(g, tag, small, active ? Theme.Accent : Theme.Muted, new Rectangle(tagX, Theme.S(12), left + leftW - tagX, Theme.S(28)), 0);
            Theme.Text1(g, detail, small, online ? Theme.Muted : Theme.Warn, new Rectangle(left, Theme.S(40), leftW, Theme.S(24)), 0);

            if (!online) return;
            Theme.Text1(g, Format.Dial(rig.FreqHz), dial, Theme.Text, new Rectangle(dx, 0, dialW - Theme.S(10), h), TextFormatFlags.Right);
            Theme.Text1(g, rig.Mode, small, Theme.Muted, new Rectangle(mx, 0, modeW, h), 0);
            Rectangle b = new Rectangle(tx, (h - Theme.S(26)) / 2, badgeW - s4, Theme.S(26));
            if (rig.Transmitting) Theme.Fill(g, Theme.Danger, b);
            else using (Pen p = new Pen(Theme.Line)) g.DrawRectangle(p, b.X, b.Y, b.Width - 1, b.Height - 1);
            Theme.Text1(g, rig.Transmitting ? "TX" : rig.PttKnown ? "RX" : "TX ?", badge, rig.Transmitting ? Color.White : Theme.Muted, b, TextFormatFlags.HorizontalCenter);
        }

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }
        protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) { e.Handled = true; OnClick(EventArgs.Empty); }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { nameFont.Dispose(); small.Dispose(); badge.Dispose(); dial.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
