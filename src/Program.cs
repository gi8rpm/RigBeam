using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("RigBeam")]
[assembly: AssemblyProduct("RigBeam")]
[assembly: AssemblyCompany("GI8RPM")]
[assembly: AssemblyCopyright("Made by GI8RPM")]
[assembly: AssemblyDescription("Switches an Ultrabeam RCU-06 between radios")]

namespace RigBeam
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            bool first;
            using (Mutex one = new Mutex(true, "RigBeam.SingleInstance", out first))
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                if (!first)
                {
                    MessageBox.Show("RigBeam is already running.", "RigBeam", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                AppDomain.CurrentDomain.UnhandledException += delegate(object o, UnhandledExceptionEventArgs e) 
                {
                    Log.Write("Fatal: " + e.ExceptionObject);
                    MessageBox.Show("RigBeam has to close because of an error.\n\nDetails are in " + Log.FilePath, "RigBeam", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e)
                {
                    Log.Write("Error: " + e.Exception);
                    MessageBox.Show("Something went wrong: " + e.Exception.Message + "\n\nDetails are in the log (Settings, Open log folder).", "RigBeam", MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                Log.Write("RigBeam " + Application.ProductVersion + " started");
                // A finished download is installed here, before any radio is opened.
                if (AppConfig.Load().AutoUpdate && Updater.Install(true)) return;
                Application.Run(new MainForm());
                Log.Write("RigBeam closed");
            }
        }
    }
}
