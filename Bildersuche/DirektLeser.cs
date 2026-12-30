using System;
using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Liest eine Datei von vorn bis hinten am Zwischenspeicher von Windows vorbei
    /// (FILE_FLAG_NO_BUFFERING).
    ///
    /// Eine eben kopierte Datei liegt noch vollständig im Arbeitsspeicher. Ein gewöhnlicher
    /// Vergleich bekäme sie von dort und bestätigte eine Kopie, die auf der Platte
    /// womöglich nie richtig angekommen ist. Was beim Öffnen noch nicht geschrieben war,
    /// bringt Windows vor dem direkten Lesen erst auf die Platte.
    ///
    /// Direktes Lesen verlangt, dass Speicheradresse, Dateistelle und Menge auf
    /// Sektorgrenzen liegen — daher <see cref="Puffer"/> statt eines einfachen Arrays.
    /// Laufwerke, die es nicht beherrschen, werden gewöhnlich gelesen;
    /// <see cref="Direkt"/> sagt am Ende, welcher Weg es war.
    /// </summary>
    internal sealed class DirektLeser : IDisposable
    {
        /// <summary>Passt für 512-Byte- und 4-KB-Sektoren.</summary>
        private const int Ausrichtung = 4096;

        private const FileOptions OhneZwischenspeicher = (FileOptions)0x20000000;

        private readonly string _datei;
        private SafeFileHandle _griff;
        private long _stelle;

        /// <summary>
        /// FileShare.ReadWrite: Dateien, die ein anderes Programm gerade offen hat, sollen
        /// trotzdem geprüft werden können.
        /// </summary>
        internal DirektLeser(string datei)
        {
            _datei = datei;

            try
            {
                _griff = Öffne(direkt: true);
                Direkt = true;
            }
            catch (IOException ex) when (KannNichtDirekt(ex))
            {
                _griff = Öffne(direkt: false);
            }

            Länge = RandomAccess.GetLength(_griff);
        }

        /// <summary>Dateigrösse beim Öffnen.</summary>
        internal long Länge { get; }

        /// <summary>False, sobald ein Teil über den Zwischenspeicher gelesen wurde.</summary>
        internal bool Direkt { get; private set; }

        /// <summary>
        /// Füllt den Puffer bis zum Rand oder bis zum Dateiende; 0 heisst: alles gelesen.
        /// Ein einzelner Leseauftrag darf weniger liefern als verlangt — ohne Nachfassen
        /// liefen zwei verglichene Dateien gegeneinander versetzt.
        /// </summary>
        internal async Task<int> LiesBlockAsync(Puffer puffer, CancellationToken token)
        {
            int gefüllt = 0;

            while (gefüllt < puffer.Größe && _stelle < Länge)
            {
                int gelesen;
                try
                {
                    gelesen = await RandomAccess.ReadAsync(_griff, puffer.Speicher.Slice(gefüllt), _stelle, token);
                }
                catch (IOException ex) when (Direkt && KannNichtDirekt(ex))
                {
                    WechsleZumZwischenspeicher();
                    continue;
                }

                if (gelesen == 0)
                    break;

                // Während des Lesens gewachsen: nur bis zur Länge beim Öffnen.
                gelesen = (int)Math.Min(gelesen, Länge - _stelle);
                gefüllt += gelesen;
                _stelle += gelesen;

                // Ein kurzer Block mitten in der Datei: Von dort ginge es nicht mehr
                // ausgerichtet weiter. Manche Netzlaufwerke liefern so.
                if (Direkt && _stelle < Länge && gelesen % Ausrichtung != 0)
                    WechsleZumZwischenspeicher();
            }

            // Ein Urteil über eine Datei, an der gerade geschrieben wird, gälte schon beim
            // Aussprechen nicht mehr. Als IOException, damit der Aufrufer wiederholt.
            if (gefüllt == 0 && (_stelle != Länge || RandomAccess.GetLength(_griff) != Länge))
                throw new IOException($"Die Datei ändert sich während des Lesens: {_datei}");

            return gefüllt;
        }

        public void Dispose() => _griff.Dispose();

        private SafeFileHandle Öffne(bool direkt)
            => File.OpenHandle(
                _datei, FileMode.Open, FileAccess.Read, FileShare.ReadWrite,
                FileOptions.Asynchronous | (direkt ? OhneZwischenspeicher : FileOptions.SequentialScan));

        private void WechsleZumZwischenspeicher()
        {
            var neu = Öffne(direkt: false);
            _griff.Dispose();
            _griff = neu;
            Direkt = false;
        }

        /// <summary>1, 50, 87: Dieses Laufwerk kann das direkte Lesen nicht.</summary>
        private static bool KannNichtDirekt(IOException ex)
            => (ex.HResult & 0xFFFF) is 1 or 50 or 87;

        /// <summary>
        /// Ausgerichteter Lesepuffer. Angeheftet, damit die Speicherbereinigung ihn nicht
        /// verschiebt und die Ausrichtung zerstört.
        /// </summary>
        internal sealed class Puffer
        {
            internal Puffer(int größe)
            {
                Größe = größe;
                byte[] speicher = GC.AllocateUninitializedArray<byte>(größe + Ausrichtung, pinned: true);
                long adresse = Marshal.UnsafeAddrOfPinnedArrayElement(speicher, 0).ToInt64();
                int versatz = (int)((Ausrichtung - adresse % Ausrichtung) % Ausrichtung);
                Speicher = speicher.AsMemory(versatz, größe);
            }

            internal int Größe { get; }

            internal Memory<byte> Speicher { get; }
        }

        /// <summary>
        /// Puffer eines Suchlaufs zum Wiederverwenden. Lebt nur so lange wie der Lauf:
        /// Angeheftete Blöcke von mehreren Megabyte sollen danach nicht belegt bleiben.
        /// </summary>
        internal sealed class Vorrat
        {
            private readonly ConcurrentDictionary<int, ConcurrentBag<Puffer>> _frei = new();

            /// <summary>
            /// Mindestens so gross wie verlangt, aufgerundet auf eine Zweierpotenz: So
            /// bleibt die Zahl der Grössen klein, und jede liegt auf einer Sektorgrenze.
            /// </summary>
            internal Puffer Leihe(int größe)
            {
                int stufe = (int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)Math.Max(größe, Ausrichtung));
                return _frei.TryGetValue(stufe, out var frei) && frei.TryTake(out var puffer)
                    ? puffer
                    : new Puffer(stufe);
            }

            internal void Zurück(Puffer puffer)
                => _frei.GetOrAdd(puffer.Größe, _ => new ConcurrentBag<Puffer>()).Add(puffer);
        }
    }
}
