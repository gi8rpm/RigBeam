using System;
using System.Collections.Generic;
using System.IO.Ports;

namespace RigBeam
{
    /// <summary>A byte pipe to the controller. Read never blocks; it returns 0 when nothing has arrived.</summary>
    public interface IRcuTransport : IDisposable
    {
        void Write(byte[] data);
        int Read(byte[] buffer);
        void DiscardInput();
    }

    public sealed class SerialTransport : IRcuTransport
    {
        readonly SerialPort port;

        public SerialTransport(string name)
        {
            port = new SerialPort(name, 19200, Parity.None, 8, StopBits.One);
            port.Handshake = Handshake.None;
            port.DtrEnable = false;   // The RCU-06 USB port uses no handshake lines.
            port.RtsEnable = false;
            port.WriteTimeout = 1000;
            port.Open();
            // .NET can crash in the stream's finalizer if the USB cable is pulled out, so close it by hand only.
            try { GC.SuppressFinalize(port.BaseStream); } catch (Exception) { }
        }

        public void Write(byte[] data) { port.Write(data, 0, data.Length); }

        public int Read(byte[] buffer)
        {
            int n = port.BytesToRead;
            return n <= 0 ? 0 : port.Read(buffer, 0, Math.Min(n, buffer.Length));
        }

        public void DiscardInput() { port.DiscardInBuffer(); }

        public void Dispose()
        {
            try { port.Close(); } catch (Exception) { }
        }
    }

    /// <summary>A pretend RCU-06, so the program can be tried without moving a real antenna.</summary>
    public sealed class SimulatorTransport : IRcuTransport
    {
        public const string PortName = "SIMULATOR";

        readonly RcuDecoder decoder = new RcuDecoder();
        readonly Queue<byte> output = new Queue<byte>();
        int kHz = 14150, lastSeq = -1;
        byte direction;
        int moveStart, moveMs;
        readonly Dictionary<string, int> corrections = new Dictionary<string, int>(); // element lengths changed by the user

        int Band { get { return Math.Max(0, Array.IndexOf(Names, Format.Band(kHz))); } }
        static readonly string[] Names = { "40 m", "30 m", "20 m", "17 m", "15 m", "12 m", "10 m", "6 m" };
        string Key(int element) { return Band + "/" + direction + "/" + element; }
        int Standard(int element) { return element > 2 || kHz == 0 ? 0 : (int)(142500000L / kHz * (105 - 5 * element) / 100); }
        int Correction(int element) { int c; return corrections.TryGetValue(Key(element), out c) ? c : 0; }

        double Progress
        {
            get
            {
                if (moveMs == 0) return 1;
                double p = unchecked(Environment.TickCount - moveStart) / (double)moveMs;
                if (p >= 1) { moveMs = 0; return 1; }
                return Math.Max(0, p);
            }
        }

        void Move(int distance)
        {
            moveStart = Environment.TickCount;
            moveMs = Math.Min(8000, 800 + distance / 2);
        }

        public void Write(byte[] data)
        {
            foreach (byte b in data)
            {
                RcuPacket p = decoder.Feed(b);
                if (p != null) Handle(p);
            }
        }

        void Handle(RcuPacket p)
        {
            byte code = RcuProtocol.Ok;
            byte[] data = new byte[0];
            bool repeat = p.Seq >= 128 && p.Seq == lastSeq;
            lastSeq = p.Seq;
            if (!repeat)
            {
                bool moving = Progress < 1;
                switch (p.Com)
                {
                    case RcuProtocol.CmdStatus:
                        data = new byte[] { 42, 4, 0, (byte)(kHz & 255), (byte)(kHz >> 8), (byte)Band, direction, 0, 0,
                            (byte)(moving ? 7 : 0), 6, 54 };
                        break;
                    case RcuProtocol.CmdRetract:
                        Move(12000); kHz = 0;
                        break;
                    case RcuProtocol.CmdFrequency:
                        int f = p.Data.Length >= 2 ? p.Data[0] | (p.Data[1] << 8) : -1;
                        if (f != 0 && (f < 6000 || f > 54000)) { code = RcuProtocol.BadParameter; break; }
                        int distance = Math.Abs(f - kHz);
                        if (p.Data.Length == 3 && p.Data[2] <= 2 && p.Data[2] != direction) { direction = p.Data[2]; distance += 3000; }
                        kHz = f;
                        if (distance > 0) Move(distance);
                        break;
                    case RcuProtocol.CmdLengths:
                        data = new byte[12];
                        for (int k = 0; k < 3 && kHz > 0; k++)
                        {
                            int mm = Standard(k) + Correction(k);
                            data[2 * k] = (byte)(mm & 255);
                            data[2 * k + 1] = (byte)(mm >> 8);
                        }
                        break;
                    case RcuProtocol.CmdSetLength:
                        int element = p.Data.Length == 4 ? p.Data[0] : 9;
                        int wanted = p.Data.Length == 4 ? p.Data[2] | (p.Data[3] << 8) : 0;
                        if (element > 5 || Standard(element) == 0 || Math.Abs(wanted - Standard(element)) > 300) { code = RcuProtocol.BadParameter; break; }
                        corrections[Key(element)] = wanted - Standard(element);
                        Move(0);
                        break;
                    case RcuProtocol.CmdProgress:
                        data = new byte[] { (byte)(moving ? 0xE8 : 0), (byte)(moving ? 3 : 0), (byte)(Progress * 60), 0 };
                        break;
                    default:
                        code = RcuProtocol.Bad;
                        break;
                }
            }
            foreach (byte b in RcuProtocol.Encode(p.Seq, code, data)) output.Enqueue(b);
        }

        public int Read(byte[] buffer)
        {
            int n = 0;
            while (n < buffer.Length && output.Count > 0) buffer[n++] = output.Dequeue();
            return n;
        }

        public void DiscardInput() { output.Clear(); }
        public void Dispose() { }
    }
}
