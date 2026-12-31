using System;
using System.Drawing;
using System.Threading;
using System.Windows.Forms;

namespace RigBeam
{
    /// <summary>Settings of a radio that comes from OmniRig: only its name, because the rest is set in OmniRig.</summary>
    sealed class OmniRigDialog : FormBase
    {
        readonly TextBox name;
        public string RadioName { get { return name.Text.Trim(); } }

        public OmniRigDialog(RadioConfig r) : base("Rig " + r.OmniRig + " in OmniRig", 560, 176)
        {
            Caption("Name", 18);
            name = Input(r.Name, 18, 370, "Name");
            Hint("The radio model, port and speed are set in OmniRig, not here.", FieldX, 52, 370, 20);
            Button settings = Theme.Button("OmniRig settings", 140, delegate { ShowOmniRig(this); });
            settings.Location = new Point(Theme.S(LabelX), Theme.S(122));
            Button cancel = Theme.Button("Cancel", 80, null);
            cancel.DialogResult = DialogResult.Cancel;
            cancel.Location = new Point(Theme.S(372), Theme.S(122));
            Button save = Theme.Button("Save", 80, delegate { if (RadioName.Length > 0) DialogResult = DialogResult.OK; else name.Focus(); });
            Theme.Paint(save, Theme.Accent, Theme.Ink);
            save.Location = new Point(Theme.S(460), Theme.S(122));
            Controls.Add(settings); Controls.Add(cancel); Controls.Add(save);
            AcceptButton = save;
            CancelButton = cancel;
        }

        /// <summary>Opens OmniRig's settings window without holding up this one.</summary>
        public static void ShowOmniRig(Form owner)
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                string error = "";
                try { OmniRigConnection.ShowSettings(); } catch (Exception e) { error = e.Message; }
                if (error.Length == 0) return;
                try
                {
                    owner.BeginInvoke((MethodInvoker)delegate
                    {
                        MessageBox.Show(owner, "OmniRig could not be opened: " + error, "RigBeam", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    });
                }
                catch (InvalidOperationException) { } // the window was closed
            });
        }
    }
}
