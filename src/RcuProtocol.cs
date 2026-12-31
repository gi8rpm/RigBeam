using System;
using System.Collections.Generic;

namespace RigBeam
{
    public enum BeamDirection { Normal = 0, Reverse = 1, Bidirectional = 2 }

    public sealed class RcuPacket
    {
        public byte Seq;
        public byte Com;
        public byte[] Data = new byte[0];
    }

    /// <summary>Contents of the reply to command 1 (general status).</summary>
    public sealed class RcuStatus
    {
        public int FirmwareMajor, FirmwareMinor, Mode, KHz, Band, MotorBits, MinMHz, MaxMHz;
        public BeamDirection Direction;
        public bool DisplayOff;

        /// <summary>Changing element lengths came with firmware 4.42.</summary>
        public bool CanSetLengths { get { return FirmwareMajor > 4 || FirmwareMajor == 4 && FirmwareMinor >= 42; } }

        public bool Moving { get { return MotorBits != 0; } }

        public static RcuStatus Parse(byte[] d)
        {
            if (d == null || d.Length < 12) return null;
            RcuStatus s = new RcuStatus();
            s.FirmwareMinor = d[0];
            s.FirmwareMajor = d[1];
            s.Mode = d[2];
            s.KHz = d[3] | (d[4] << 8);
            s.Band = d[5];
            int dir = d[6] & 0x0F;
            s.Direction = dir == 1 ? BeamDirection.Reverse : dir == 2 ? BeamDirection.Bidirectional : BeamDirection.Normal;
            s.DisplayOff = (d[7] & 0x02) != 0;
            s.MotorBits = d[9];
            s.MinMHz = d[10];
            s.MaxMHz = d[11];
            return s;
        }
    }

    /// <summary>
    /// RCU-06 USB packet format, from Ultrabeam's "RCU-06 USB port description".
    /// Command 12 changes an element's length for the present band and direction, and the controller stores it.
    /// </summary>
    public static class RcuProtocol
    {
        public const byte STX = 0xF5, ETX = 0xFA, DLE = 0xF6;
        public const byte CmdStatus = 1, CmdRetract = 2, CmdFrequency = 3, CmdLengths = 9, CmdProgress = 10, CmdSetLength = 12;
        public const byte Ok = 0, Bad = 1, BadParameter = 2, Error = 3;

        static byte Update(byte chk, byte b) { return (byte)(((chk ^ b) + 1) & 0xFF); }

        static void Put(List<byte> o, byte b)
        {
            if (b == STX || b == ETX || b == DLE) { o.Add(DLE); o.Add((byte)(b & 0x7F)); }
            else o.Add(b);
        }

        public static byte[] Encode(byte seq, byte com, params byte[] data)
        {
            List<byte> o = new List<byte>();
            byte chk = 0x55;
            o.Add(STX);
            Put(o, seq); chk = Update(chk, seq);
            Put(o, com); chk = Update(chk, com);
            foreach (byte b in data) { Put(o, b); chk = Update(chk, b); }
            Put(o, chk);
            o.Add(ETX);
            return o.ToArray();
        }

        public static byte[] FrequencyData(int kHz, BeamDirection dir)
        {
            return new byte[] { (byte)(kHz & 0xFF), (byte)((kHz >> 8) & 0xFF), (byte)dir };
        }

        /// <summary>Checks the frame between STX and ETX, already unquoted. Returns null if it is damaged.</summary>
        internal static RcuPacket FromBody(List<byte> body)
        {
            if (body.Count < 3) return null;
            byte chk = 0x55;
            foreach (byte b in body) chk = Update(chk, b);
            if (chk != 1) return null;
            RcuPacket p = new RcuPacket();
            p.Seq = body[0];
            p.Com = body[1];
            p.Data = body.GetRange(2, body.Count - 3).ToArray();
            return p;
        }
    }

    /// <summary>Turns a stream of bytes into packets, dropping noise and damaged frames.</summary>
    public sealed class RcuDecoder
    {
        readonly List<byte> body = new List<byte>();
        bool inside, quoted;

        public RcuPacket Feed(byte b)
        {
            if (b == RcuProtocol.STX) { body.Clear(); inside = true; quoted = false; return null; }
            if (!inside) return null;
            if (b == RcuProtocol.ETX) { inside = false; return RcuProtocol.FromBody(body); }
            if (b == RcuProtocol.DLE) { quoted = true; return null; }
            body.Add(quoted ? (byte)(b | 0x80) : b);
            quoted = false;
            if (body.Count > 130) inside = false;
            return null;
        }
    }
}
