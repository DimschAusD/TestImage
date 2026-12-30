using System;
using System.Buffers.Binary;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// CRC32, wie es in Dateinamen und in ZIP-, RAR- und 7z-Archiven steht (Polynom
    /// 0xEDB88320). Rechnet acht Byte je Schritt; Byte für Byte bliebe die Rechnung hinter
    /// einer schnellen SSD zurück.
    /// </summary>
    internal sealed class Crc32
    {
        private static readonly uint[][] Tafeln = ErzeugeTafeln();

        private uint _stand = 0xFFFFFFFF;

        internal string Hex => (~_stand).ToString("X8");

        internal void Nimm(ReadOnlySpan<byte> daten)
        {
            var t = Tafeln;
            uint crc = _stand;

            while (daten.Length >= 8)
            {
                uint a = BinaryPrimitives.ReadUInt32LittleEndian(daten) ^ crc;
                uint b = BinaryPrimitives.ReadUInt32LittleEndian(daten[4..]);

                crc = t[7][a & 0xFF] ^ t[6][(a >> 8) & 0xFF] ^ t[5][(a >> 16) & 0xFF] ^ t[4][a >> 24]
                      ^ t[3][b & 0xFF] ^ t[2][(b >> 8) & 0xFF] ^ t[1][(b >> 16) & 0xFF] ^ t[0][b >> 24];

                daten = daten[8..];
            }

            foreach (byte wert in daten)
                crc = t[0][(crc ^ wert) & 0xFF] ^ (crc >> 8);

            _stand = crc;
        }

        private static uint[][] ErzeugeTafeln()
        {
            var tafeln = new uint[8][];
            for (int i = 0; i < 8; i++)
                tafeln[i] = new uint[256];

            for (uint n = 0; n < 256; n++)
            {
                uint wert = n;
                for (int bit = 0; bit < 8; bit++)
                    wert = (wert & 1) != 0 ? 0xEDB88320 ^ (wert >> 1) : wert >> 1;

                tafeln[0][n] = wert;
            }

            for (int n = 0; n < 256; n++)
            {
                for (int i = 1; i < 8; i++)
                    tafeln[i][n] = (tafeln[i - 1][n] >> 8) ^ tafeln[0][tafeln[i - 1][n] & 0xFF];
            }

            return tafeln;
        }
    }
}
