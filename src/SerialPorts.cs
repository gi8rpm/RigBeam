using System;
using System.Collections.Generic;
using System.IO.Ports;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RigBeam
{
    public sealed class PortItem
    {
        public string Name = "", Text = "";
        public override string ToString() { return Text; }
    }

    public static class SerialPorts
    {
        /// <summary>COM ports that exist now, with the device names Windows shows in Device Manager.</summary>
        public static List<PortItem> List()
        {
            Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string bus in new string[] { "USB", "FTDIBUS", "ACPI", "BTHENUM", "ROOT", "PCI", "MF" }) FindNames(bus, names);
            List<PortItem> list = new List<PortItem>();
            string[] ports;
            try { ports = SerialPort.GetPortNames(); } catch (Exception) { ports = new string[0]; }
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string raw in ports)
            {
                // Some Bluetooth drivers leave stray characters after the number.
                Match m = Regex.Match(raw, @"^COM\d+", RegexOptions.IgnoreCase);
                string p = m.Success ? m.Value.ToUpperInvariant() : raw;
                if (!seen.Add(p)) continue;
                PortItem i = new PortItem();
                i.Name = p;
                string n;
                i.Text = names.TryGetValue(p, out n) ? p + "  -  " + n : p;
                list.Add(i);
            }
            list.Sort(delegate(PortItem a, PortItem b) { return Number(a.Name).CompareTo(Number(b.Name)); });
            return list;
        }

        static int Number(string p)
        {
            int n;
            return int.TryParse(Regex.Replace(p, @"\D", ""), out n) ? n : 9999;
        }

        static void FindNames(string bus, Dictionary<string, string> names)
        {
            try
            {
                using (RegistryKey root = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\" + bus))
                {
                    if (root == null) return;
                    foreach (string device in root.GetSubKeyNames())
                        using (RegistryKey d = root.OpenSubKey(device))
                        {
                            if (d == null) continue;
                            foreach (string instance in d.GetSubKeyNames())
                                using (RegistryKey i = d.OpenSubKey(instance))
                                using (RegistryKey p = i == null ? null : i.OpenSubKey("Device Parameters"))
                                {
                                    string port = p == null ? null : p.GetValue("PortName") as string;
                                    string name = i == null ? null : i.GetValue("FriendlyName") as string;
                                    if (string.IsNullOrEmpty(port) || string.IsNullOrEmpty(name)) continue;
                                    names[port] = Regex.Replace(name, @"\s*\(COM\d+.*\)$", "");
                                }
                        }
                }
            }
            catch (Exception) { }
        }
    }
}
