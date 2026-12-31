using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RigBeam
{
    static class Theme
    {
        public static readonly Color Back = Color.FromArgb(24, 28, 33);
        public static readonly Color Panel = Color.FromArgb(34, 39, 46);
        public static readonly Color Raised = Color.FromArgb(48, 55, 64);
        public static readonly Color Line = Color.FromArgb(70, 79, 91);
        public static readonly Color Text = Color.FromArgb(236, 239, 243);
        public static readonly Color Muted = Color.FromArgb(164, 174, 186);
        public static readonly Color Accent = Color.FromArgb(255, 183, 77);     // the radio in charge of the antenna
        public static readonly Color Good = Color.FromArgb(102, 204, 138);
        public static readonly Color Warn = Color.FromArgb(255, 213, 79);
        public static readonly Color Danger = Color.FromArgb(229, 72, 77);
        public static readonly Color Ink = Color.FromArgb(24, 24, 24);          // text on bright colours

        static float scale;
        public static float Scale
        {
            get
            {
                if (scale == 0) using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
                return scale;
            }
        }
        public static int S(int v) { return (int)Math.Round(v * Scale); }

        public static Font Font(float size, bool bold)
        {
            return new Font("Segoe UI", size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Point);
        }

        public static void Text1(Graphics g, string t, Font f, Color c, Rectangle r, TextFormatFlags extra)
        {
            TextRenderer.DrawText(g, t, f, r, c, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis
                | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | extra);
        }

        public static void Fill(Graphics g, Color c, Rectangle r)
        {
            using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, r);
        }

        public static void Dot(Graphics g, Color c, int x, int y, int d)
        {
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, x, y, d, d);
            g.SmoothingMode = old;
        }

        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public static void DarkTitleBar(Form f)
        {
            try
            {
                int on = 1;
                if (DwmSetWindowAttribute(f.Handle, 20, ref on, 4) != 0) DwmSetWindowAttribute(f.Handle, 19, ref on, 4);
            }
            catch (Exception) { }
        }

        public static Button Button(string text, int width, EventHandler click)
        {
            Button b = new Button();
            b.Text = text;
            b.Width = S(width);
            b.Height = S(34);
            b.FlatStyle = FlatStyle.Flat;
            b.Font = Font(9.75f, false);
            Paint(b, Raised, Text);
            b.UseMnemonic = false;
            if (click != null) b.Click += click;
            return b;
        }

        public static void Paint(Button b, Color back, Color fore)
        {
            if (b.BackColor == back && b.ForeColor == fore) return;
            b.BackColor = back;
            b.ForeColor = fore;
            b.FlatAppearance.BorderColor = back == Raised ? Line : back;
            b.FlatAppearance.MouseOverBackColor = ControlPaint.Light(back, 0.25f);
            b.FlatAppearance.MouseDownBackColor = ControlPaint.Light(back, 0.1f);
        }

        public static Label Label(string text, Color c, float size)
        {
            Label l = new Label();
            l.Text = text;
            l.ForeColor = c;
            l.Font = Font(size, false);
            l.UseMnemonic = false;
            l.AutoSize = false;
            return l;
        }
    }

    /// <summary>Base for the dialogs: a simple column of labelled fields.</summary>
    class FormBase : Form
    {
        protected const int LabelX = 20, FieldX = 170;
        /// <summary>Where Put adds controls: the dialog itself, or a tab of it.</summary>
        protected Control Page;

        protected FormBase(string title, int width, int height)
        {
            Page = this;
            Text = title;
            AutoScaleMode = AutoScaleMode.None;
            BackColor = Theme.Back;
            ForeColor = Theme.Text;
            Font = Theme.Font(9.75f, false);
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = MinimizeBox = false;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(Theme.S(width), Theme.S(height));
        }

        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Theme.DarkTitleBar(this); }

        protected T Put<T>(T c, int x, int y, int w, int h) where T : Control
        {
            c.SetBounds(Theme.S(x), Theme.S(y), Theme.S(w), Theme.S(h));
            Page.Controls.Add(c);
            return c;
        }

        protected void Caption(string text, int y)
        {
            Label l = Put(Theme.Label(text, Theme.Text, 9.75f), LabelX, y, FieldX - LabelX - 8, 26);
            l.TextAlign = ContentAlignment.MiddleLeft;
        }

        protected Label Hint(string text, int x, int y, int w, int h)
        {
            return Put(Theme.Label(text, Theme.Muted, 8.75f), x, y, w, h);
        }

        protected TextBox Input(string value, int y, int w, string name)
        {
            TextBox t = new TextBox();
            t.BorderStyle = BorderStyle.FixedSingle;
            t.BackColor = Theme.Panel;
            t.ForeColor = Theme.Text;
            t.Text = value;
            t.AccessibleName = name;
            return Put(t, FieldX, y, w, 26);
        }

        protected ComboBox Combo(int y, int w, bool editable, string name, params object[] items)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = editable ? ComboBoxStyle.DropDown : ComboBoxStyle.DropDownList;
            c.FlatStyle = FlatStyle.Flat;
            c.BackColor = Theme.Panel;
            c.ForeColor = Theme.Text;
            c.AccessibleName = name;
            c.Items.AddRange(items);
            return Put(c, FieldX, y, w, 26);
        }

        protected CheckBox Check(string text, bool on, int y, int w)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.Checked = on;
            c.UseMnemonic = false;
            return Put(c, FieldX, y, w, 26);
        }

        /// <summary>The port name behind what is typed or picked, such as COM5 from "COM5  -  USB Serial Port".</summary>
        protected static string PortFrom(ComboBox c)
        {
            foreach (object o in c.Items)
            {
                PortItem p = o as PortItem;
                if (p != null && p.Text == c.Text) return p.Name;
            }
            return c.Text.Trim();
        }

        protected static void SelectPort(ComboBox c, string name)
        {
            foreach (object o in c.Items)
            {
                PortItem p = o as PortItem;
                if (p != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { c.SelectedItem = o; return; }
            }
            c.Text = name;
        }
    }
}
