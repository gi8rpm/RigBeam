// A pretend OmniRig for the tests: the same COM object name and members, taken from OmniRig's published type library
// (github.com/VE3NEA/OmniRig, OmniRig_TLB.pas), with two radios that have no hardware behind them.
//   FakeOmniRig.exe register     as administrator; REPLACES a real OmniRig's registration, so only on a test machine
//   FakeOmniRig.exe unregister
//   FakeOmniRig.exe              runs the server for ten minutes
// Rig 1 can report transmit. Rig 2 cannot. To test errors, SendCustomCommand(n) sets Status to n.
using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32;

[ComVisible(true), Guid("5C1F6B0E-6B0B-4B0E-9C0E-7E5D1A2B3C41"), ClassInterface(ClassInterfaceType.AutoDispatch)]
public class FakeRig
{
    const int PM_RX = 0x00200000, PM_TX = 0x00400000;
    int tx = PM_RX;
    public FakeRig() { }
    public FakeRig(string type, int freq, int readable) { RigType = type; Freq = freq; ReadableParams = readable; Status = 4; Mode = 0x08000000; }
    public string RigType { get; set; }
    public int ReadableParams { get; set; }
    public int Status { get; set; }
    public int Freq { get; set; }
    public int Mode { get; set; }
    // As in OmniRig, a value that the radio file cannot read never changes.
    public int Tx { get { return tx; } set { if ((ReadableParams & PM_TX) != 0) tx = value; } }
    public int GetRxFrequency() { return Freq; }
    public void SendCustomCommand(int status) { Status = status; }
}

[ComVisible(true), Guid("5C1F6B0E-6B0B-4B0E-9C0E-7E5D1A2B3C42"), ClassInterface(ClassInterfaceType.AutoDispatch), ProgId("Fake.OmniRigX")]
public class FakeOmniRigX
{
    static readonly FakeRig one = new FakeRig("IC-7300", 14074000, 0x00600002), two = new FakeRig("FT-857", 7074000, 2);
    public FakeRig Rig1 { get { return one; } }
    public FakeRig Rig2 { get { return two; } }
    public int InterfaceVersion { get { return 0x0101; } }
    public bool DialogVisible { get; set; }
}

static class Program
{
    const string Classes = @"SOFTWARE\Classes\", Id = "{5C1F6B0E-6B0B-4B0E-9C0E-7E5D1A2B3C42}";

    static void Main(string[] a)
    {
        string what = a.Length > 0 ? a[0] : "";
        if (what == "register")
        {
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Classes + @"OmniRig.OmniRigX\CLSID")) k.SetValue("", Id);
            using (RegistryKey k = Registry.LocalMachine.CreateSubKey(Classes + @"CLSID\" + Id + @"\LocalServer32"))
                k.SetValue("", "\"" + System.Reflection.Assembly.GetExecutingAssembly().Location + "\"");
        }
        else if (what == "unregister")
        {
            Registry.LocalMachine.DeleteSubKeyTree(Classes + "OmniRig.OmniRigX", false);
            Registry.LocalMachine.DeleteSubKeyTree(Classes + @"CLSID\" + Id, false);
        }
        else
        {
            new RegistrationServices().RegisterTypeForComClients(typeof(FakeOmniRigX), RegistrationClassContext.LocalServer, RegistrationConnectionType.MultipleUse);
            Thread.Sleep(600000);
        }
    }
}
