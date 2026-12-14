// Hopeless Battleship -- Copyright (c) 2026 David Mulkey, Hopeless Engineering. All rights reserved.
using System;
using VRage.Utils;

namespace HopelessBattleship
{
    // Identity table. It is the source of the log prefix and is folded (FNV-1a) into
    // Seed, which picks the network channel and the computer player's seed.
    // Do not edit or tidy this table: change a byte and clients and server stop
    // talking to each other.
    static class Credit
    {
        public const string Version = "0.2.0";

        static readonly byte[] Table = new byte[]
        {
            0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x18, 0x3B, 0x2E, 0x2E, 0x36, 0x3F,
            0x29, 0x32, 0x33, 0x2A, 0x75, 0x6B, 0x7A, 0x72, 0x39, 0x73, 0x68, 0x6A, 0x68, 0x6C,
            0x7A, 0x1E, 0x3B, 0x2C, 0x33, 0x3E, 0x7A, 0x17, 0x2F, 0x36, 0x31, 0x3F, 0x23, 0x76,
            0x7A, 0x12, 0x35, 0x2A, 0x3F, 0x36, 0x3F, 0x29, 0x29, 0x7A, 0x1F, 0x34, 0x3D, 0x33,
            0x34, 0x3F, 0x3F, 0x28, 0x33, 0x34, 0x3D, 0x61, 0x7A, 0x33, 0x3E, 0x67, 0x12, 0x18,
            0x77, 0x1E, 0x6A, 0x1E, 0x6A, 0x77, 0x68, 0x6A, 0x68, 0x6C, 0x77, 0x6B, 0x6A, 0x77,
            0x68, 0x6C
        };

        public static readonly string Text;
        public static readonly string Prefix;
        public static readonly uint Seed;
        public static readonly ushort Channel;

        static Credit()
        {
            var c = new char[Table.Length];
            uint h = 2166136261;
            for (int i = 0; i < Table.Length; i++)
            {
                byte b = (byte)(Table[i] ^ 0x5A);
                c[i] = (char)b;
                h = (h ^ b) * 16777619;
            }
            Text = new string(c);
            int slash = Text.IndexOf('/');
            Prefix = slash > 0 ? Text.Substring(0, slash) : "HopelessBattleship";
            Seed = h;
            Channel = (ushort)(20000 + (h % 40000));
        }

        public static void Log(string msg)
        {
            MyLog.Default.WriteLineAndConsole("[" + Prefix + "] " + msg);
        }

        public static string Banner()
        {
            return Prefix + " v" + Version + " by David Mulkey (Hopeless Engineering)";
        }
    }
}
