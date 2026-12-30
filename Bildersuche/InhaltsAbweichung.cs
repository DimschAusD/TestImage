using System;
using System.Numerics;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Worin sich zwei gleich grosse Dateien gleichen Namens unterscheiden. Das Muster
    /// verrät etwas über die Ursache: Einzelne gekippte Bits passen zu fehlerhaftem
    /// Arbeitsspeicher, durchgehend falsche Sektoren zu Laufwerk oder USB, und wo fast
    /// alles anders ist, ist es wohl gar nicht dieselbe Datei.
    /// </summary>
    public sealed class InhaltsAbweichung
    {
        private const int Sektor = 512;

        /// <summary>Gesamtgrösse einer der beiden Dateien.</summary>
        public long Gesamt { get; private set; }

        /// <summary>Zahl der Bytes, die sich unterscheiden.</summary>
        public long Bytes { get; private set; }

        /// <summary>Bytes davon, bei denen nur ein einziges Bit anders ist.</summary>
        private long _einzelbits;

        /// <summary>Umfang der Sektoren, in denen mindestens ein Byte abweicht.</summary>
        private long _betroffen;

        /// <summary>Nimmt das nächste Stück beider Dateien auf. Stücke beginnen auf Sektorgrenzen.</summary>
        internal void Nimm(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
        {
            Gesamt += a.Length;

            for (int start = 0; start < a.Length; start += Sektor)
            {
                int länge = Math.Min(Sektor, a.Length - start);
                var teilA = a.Slice(start, länge);
                var teilB = b.Slice(start, länge);

                if (teilA.SequenceEqual(teilB))
                    continue;

                _betroffen += länge;

                for (int i = 0; i < länge; i++)
                {
                    int unterschied = teilA[i] ^ teilB[i];
                    if (unterschied == 0)
                        continue;

                    Bytes++;
                    if (BitOperations.PopCount((uint)unterschied) == 1)
                        _einzelbits++;
                }
            }
        }

        /// <summary>
        /// Beim ersten Vergleich verschieden, beim zweiten gleich: Dann schwankt das Lesen
        /// selbst, und auf keine der beiden Aussagen ist Verlass.
        /// </summary>
        private bool LesenSchwankt => Bytes == 0;

        private bool WohlAndereDatei => Bytes * 2 > Gesamt;

        public string Kurz
            => LesenSchwankt ? "beim zweiten Lesen gleich"
               : WohlAndereDatei ? $"anderer Inhalt — {Math.Max(1, Bytes * 100 / Gesamt)} % anders"
               : Bytes == 1 ? "anderer Inhalt — 1 Byte anders"
               : $"anderer Inhalt — {Bytes:N0} Bytes anders";

        public string Erklärung
            => "Gleicher Name, gleiche Grösse, aber anderer Inhalt.\n"
               + (LesenSchwankt
                   ? "Beim zweiten Lesen waren beide Dateien gleich. Der PC liest also nicht zuverlässig –\n"
                     + "mögliche Ursachen sind Arbeitsspeicher, USB-Verbindung oder Laufwerk."
                   : WohlAndereDatei
                       ? "Mehr als die Hälfte ist anders. Vermutlich ist es eine andere Datei\n"
                         + "oder ein anderer Bearbeitungsstand."
                       : _einzelbits == Bytes
                           ? "Es sind nur einzelne Bits gekippt. Das spricht für den Arbeitsspeicher."
                           : Bytes * 10 > _betroffen * 9
                               ? "Es sind ganze Blöcke anders. Das spricht eher für Laufwerk oder USB-Verbindung."
                               : "Eine der beiden Dateien ist möglicherweise beschädigt oder wurde bearbeitet.");
    }
}
