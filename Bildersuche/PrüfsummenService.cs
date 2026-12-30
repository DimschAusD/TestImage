using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace TestImage.Bildersuche
{
    /// <summary>Befund je Datei. Die Reihenfolge ist die der Anzeige: das Schlimmste zuerst.</summary>
    public enum PrüfZustand
    {
        Beschädigt,
        NichtLesbar,
        Fehlt,

        /// <summary>In diesem Ordner liess sich keine Liste speichern.</summary>
        OhneListe,

        /// <summary>Liegt im Ordner, steht aber nicht in der Liste.</summary>
        Neu,

        /// <summary>Lesbar, aber weder eine Liste noch der Dateiname nennt eine Prüfsumme.</summary>
        OhneSollwert,

        Heil
    }

    /// <summary>Welche Prüfsummenliste ein Ordner für seine eigenen Dateien hat.</summary>
    public enum Listenstand
    {
        /// <summary>Kein Ordner, oder er lässt sich nicht öffnen.</summary>
        Unbekannt,

        /// <summary>Direkt im Ordner liegen keine Dateien, höchstens Unterordner.</summary>
        OhneDateien,

        Keine,

        /// <summary>Das Anlegen einer SHA1-Liste wurde abgebrochen.</summary>
        Angefangen,

        NurCrc32,
        Sha1
    }

    /// <param name="Name">Pfad relativ zum geprüften Ordner.</param>
    /// <param name="Pfad">Voller Pfad; bei fehlenden Dateien der Pfad aus der Liste.</param>
    public sealed record PrüfErgebnis(PrüfZustand Zustand, string Name, string Pfad, string Hinweis)
    {
        public string ZustandText => Zustand switch
        {
            PrüfZustand.Beschädigt => "beschädigt",
            PrüfZustand.NichtLesbar => "nicht lesbar",
            PrüfZustand.Fehlt => "fehlt",
            PrüfZustand.OhneListe => "keine Liste",
            PrüfZustand.Neu => "neu",
            PrüfZustand.OhneSollwert => "ohne Prüfsumme",
            _ => "heil"
        };

        public bool IstSchaden => Zustand is PrüfZustand.Beschädigt or PrüfZustand.NichtLesbar;

        /// <summary>Eine fehlende Datei lässt sich im Explorer nicht zeigen.</summary>
        public bool IstVorhanden => Zustand != PrüfZustand.Fehlt;
    }

    /// <summary>
    /// Legt Prüfsummenlisten an und prüft Dateien dagegen. An den geprüften Dateien wird
    /// nichts geändert: Sie werden nur zum Lesen geöffnet.
    ///
    /// Gelesen wird mit einem einzigen Leser und in Pfadreihenfolge. Der Dienst ist auch für
    /// Platten mit Sektorfehlern gedacht, und dort kostet jedes Umherspringen des Kopfes.
    /// </summary>
    internal static class PrüfsummenService
    {
        private const string Sha1Name = "SHA1";
        private const string Crc32Name = "CRC32";

        /// <summary>
        /// Stand eines Laufs. Der Lauf schreibt, die Oberfläche schaut in ihrem eigenen Takt
        /// nach. Eine Meldung je Block käme bei schnellen Laufwerken tausendfach.
        /// </summary>
        internal sealed class Fortschritt
        {
            private readonly int[] _zähler = new int[Enum.GetValues<PrüfZustand>().Length];
            private long _gelesen;
            private long _gesamt;
            private long _wirklich;
            private long _wirklichOhneSollwert;
            private bool _hatSollwert = true;
            private string _verfahren = Sha1Name;
            private int _gefunden;
            private int _nummer;
            private int _dateien;
            private int _ordner;
            private int _ordnerBegonnen;
            private readonly HashSet<string> _gezählteOrdner = new(StringComparer.OrdinalIgnoreCase);
            private bool _hatLesefehler;
            private bool _überspringen;
            private int _übersprungen;

            /// <summary>
            /// So viel Wartezeit darf eine Datei kosten, dann geht es mit der nächsten weiter.
            /// Null: nie von selbst überspringen, etwa auf langsamen Netzlaufwerken.
            /// </summary>
            internal TimeSpan? WartezeitJeDatei { get; init; }

            /// <summary>Ab wann ein einzelner Leseaufruf als Warten zählt.</summary>
            internal TimeSpan WartenAb { get; init; } = TimeSpan.FromSeconds(2);

            /// <summary>Dateien, die von selbst oder von Hand übersprungen wurden.</summary>
            internal int Übersprungen => Volatile.Read(ref _übersprungen);

            /// <summary>Von Hand: die laufende Datei aufgeben, sobald der Leseaufruf zurückkommt.</summary>
            internal void Überspringe() => Volatile.Write(ref _überspringen, true);

            internal bool SollÜberspringen => Volatile.Read(ref _überspringen);
            internal void BeginneDatei() => Volatile.Write(ref _überspringen, false);
            internal void ZähleÜbersprungen() => Interlocked.Increment(ref _übersprungen);
            private string _datei = string.Empty;

            internal long Gelesen => Volatile.Read(ref _gelesen);
            /// <summary>
            /// Tatsächlich vom Laufwerk geholte Bytes. <see cref="Gelesen"/> springt dagegen
            /// bei einer aufgegebenen Datei ans Ende, damit der Balken ankommt.
            /// </summary>
            internal long Wirklich => Volatile.Read(ref _wirklich);

            /// <summary>
            /// Teil von <see cref="Wirklich"/>, für den es keine Prüfsumme gibt: Die Datei liess
            /// sich lesen, ob ihr Inhalt stimmt, ist damit nicht gesagt.
            /// </summary>
            internal long WirklichOhneSollwert => Volatile.Read(ref _wirklichOhneSollwert);

            internal long Gesamt => Volatile.Read(ref _gesamt);

            /// <summary>Dateien und Ordner, die beim Suchen bisher auftauchten.</summary>
            internal int Gefunden => Volatile.Read(ref _gefunden);

            /// <summary>Das Laufwerk selbst hat beim Lesen versagt, nicht Rechte oder eine Sperre.</summary>
            internal bool HatLesefehler => Volatile.Read(ref _hatLesefehler);

            internal string Datei => Volatile.Read(ref _datei);

            /// <summary>Die wievielte Datei gerade gelesen wird, ab 1. Null, solange noch gesucht wird.</summary>
            internal int Nummer => Volatile.Read(ref _nummer);

            internal int Dateien => Volatile.Read(ref _dateien);
            internal int Anzahl(PrüfZustand zustand) => Volatile.Read(ref _zähler[(int)zustand]);

            internal void SetzeGelesen(long bytes) => Volatile.Write(ref _gelesen, bytes);

            internal void ZähleWirklich(int bytes)
            {
                Interlocked.Add(ref _wirklich, bytes);
                if (!_hatSollwert)
                    Interlocked.Add(ref _wirklichOhneSollwert, bytes);
            }

            internal void SetzeGesamt(List<Datei> dateien)
            {
                Volatile.Write(ref _ordner, dateien
                    .Select(d => Path.GetDirectoryName(d.Pfad))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Count());
                Volatile.Write(ref _dateien, dateien.Count);
                Volatile.Write(ref _gesamt, dateien.Sum(d => d.Größe));
            }

            /// <summary>Ordner, die Dateien enthalten.</summary>
            internal int Ordner => Volatile.Read(ref _ordner);

            /// <summary>Davon an der Reihe gewesen, der laufende mitgezählt.</summary>
            internal int OrdnerBegonnen => Volatile.Read(ref _ordnerBegonnen);

            /// <summary>
            /// In Pfadreihenfolge kommt ein Ordner nach seinen Unterordnern noch einmal dran,
            /// deshalb wird gemerkt, welche schon gezählt sind.
            /// </summary>
            private void ZähleOrdner(string ordner)
            {
                if (_gezählteOrdner.Add(ordner))
                    Interlocked.Increment(ref _ordnerBegonnen);
            }

            internal void MeldeLesefehler() => Volatile.Write(ref _hatLesefehler, true);
            internal void ZähleFund() => Interlocked.Increment(ref _gefunden);

            /// <summary>Prüfsumme, die zuletzt gebraucht wurde: SHA1 oder CRC32.</summary>
            internal string Verfahren => Volatile.Read(ref _verfahren);

            /// <param name="verfahren">Null, wenn es beim Prüfen nichts zum Vergleichen gibt.</param>
            internal void BeginneNächste(string datei, string? verfahren = Sha1Name)
            {
                _hatSollwert = verfahren is not null;
                if (verfahren is not null)
                    Volatile.Write(ref _verfahren, verfahren);

                ZähleOrdner(Path.GetDirectoryName(datei) ?? string.Empty);
                Volatile.Write(ref _datei, datei);
                Interlocked.Increment(ref _nummer);
            }

            /// <summary>
            /// Auch ein Ordner, in dem nichts zu lesen ist, zählt als Bewegung. Viele davon
            /// hintereinander sähen sonst aus, als antworte das Laufwerk nicht.
            /// </summary>
            /// <param name="erledigt">Dateien in den Ordnern davor.</param>
            internal void BeginneOrdner(string name, int erledigt)
            {
                ZähleOrdner(name == "." ? string.Empty : name);
                Volatile.Write(ref _datei, name);
                Volatile.Write(ref _nummer, erledigt);
            }

            internal void Zähle(PrüfZustand zustand) => Interlocked.Increment(ref _zähler[(int)zustand]);
        }

        /// <param name="Ergebnisse">Alles ausser „heil“, das Schlimmste zuerst.</param>
        /// <param name="Ausserhalb">
        /// Einträge der Liste, die zu anderen Ordnern gehören: Geprüft wurde nur ein
        /// Unterordner dessen, was die Liste umfasst.
        /// </param>
        /// <param name="Listen">Benutzte Listen.</param>
        /// <param name="FremdeListen">Gefundene Listen, zu denen im Ordner keine einzige Datei passt.</param>
        internal sealed record Prüfbericht(
            List<PrüfErgebnis> Ergebnisse, int Dateien, int Geprüft, int Ausserhalb,
            int Listen, int FremdeListen, bool Abgebrochen, bool LaufwerkWeg);

        /// <param name="Ziel">Gespeicherte Liste, mit der Anzahl statt des Platzhalters im Namen.</param>
        internal sealed record Anlagebericht(int Dateien, List<PrüfErgebnis> NichtLesbar, string Ziel);

        /// <param name="Ergebnisse">Nicht lesbare Dateien und Ordner ohne Liste.</param>
        /// <param name="Ordner">Ordner, die Dateien enthalten.</param>
        /// <param name="Vorhanden">Ordner, deren Liste schon vollständig war.</param>
        internal sealed record Ordnerbericht(
            List<PrüfErgebnis> Ergebnisse, int Ordner, int Angelegt, int Vorhanden,
            bool Abgebrochen, bool LaufwerkWeg);

        /// <summary>
        /// Was ein abgebrochener Prüflauf schon gelesen hat, damit der nächste dort
        /// weitermacht. Eine seitdem geänderte Datei wird neu gelesen.
        /// </summary>
        internal sealed class Prüfstand
        {
            private readonly Dictionary<string, (Datei Datei, Gelesen Wert)> _gelesen =
                new(StringComparer.OrdinalIgnoreCase);

            internal int Anzahl => _gelesen.Count;
            internal bool HatLesefehler { get; set; }

            internal void Merke(Datei datei, Gelesen wert) => _gelesen[datei.Pfad] = (datei, wert);

            internal Gelesen? Hole(Datei datei, bool mitSha1, bool mitCrc32)
                => _gelesen.TryGetValue(datei.Pfad, out var alt)
                   && alt.Datei.Größe == datei.Größe
                   && alt.Datei.Geändert == datei.Geändert
                   && (alt.Wert.Fehler is not null
                       || ((!mitSha1 || alt.Wert.Sha1 is not null) && (!mitCrc32 || alt.Wert.Crc32 is not null)))
                    ? alt.Wert
                    : null;
        }

        /// <summary>Das Laufwerk hat sich verabschiedet; jede weitere Datei gälte zu Unrecht als unlesbar.</summary>
        internal sealed class LaufwerkWegException(string ordner)
            : IOException($"Das Laufwerk ist nicht mehr erreichbar: {ordner}");

        #region Dateien sammeln

        internal sealed record Datei(string Pfad, string Rel, long Größe, DateTime Geändert);

        private sealed record Bestand(List<Datei> Dateien, List<string> GesperrteOrdner);

        /// <summary>
        /// Sammelt von Hand Ordner für Ordner statt mit RecurseSubdirectories: Ein einziger
        /// unlesbarer Ordner bräche sonst die ganze Aufzählung ab, und gerade den will man
        /// auf einer kranken Platte gemeldet bekommen.
        /// </summary>
        private static Bestand Sammle(
            string ordner, bool mitUnterordnern, string? ohneDatei, Fortschritt fortschritt, CancellationToken token)
        {
            var dateien = new List<Datei>();
            var gesperrt = new List<string>();
            var offen = new Stack<string>();
            offen.Push(ordner);

            var optionen = new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 };

            while (offen.TryPop(out string? aktuell))
            {
                token.ThrowIfCancellationRequested();

                try
                {
                    foreach (var fund in new DirectoryInfo(aktuell).EnumerateFileSystemInfos("*", optionen))
                    {
                        token.ThrowIfCancellationRequested();
                        fortschritt.ZähleFund();

                        if (fund is FileInfo datei)
                        {
                            if (!string.Equals(datei.FullName, ohneDatei, StringComparison.OrdinalIgnoreCase)
                                && !datei.Name.Equals(UnfertigeListe, StringComparison.OrdinalIgnoreCase))
                            {
                                dateien.Add(new Datei(
                                    datei.FullName, Path.GetRelativePath(ordner, datei.FullName),
                                    datei.Length, datei.LastWriteTime));
                            }
                        }
                        // Verknüpfte Ordner führen aus dem Ordner hinaus oder im Kreis.
                        else if (mitUnterordnern
                                 && (fund.Attributes & FileAttributes.ReparsePoint) == 0 && !IstSystemordner(fund))
                        {
                            offen.Push(fund.FullName);
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    PrüfeLaufwerk(ordner);
                    gesperrt.Add(aktuell);

                    if (IstLesefehler(ex))
                        fortschritt.MeldeLesefehler();
                }
            }

            dateien.Sort((a, b) => string.Compare(a.Pfad, b.Pfad, StringComparison.OrdinalIgnoreCase));
            return new Bestand(dateien, gesperrt);
        }

        private static bool IstSystemordner(FileSystemInfo fund)
            => fund.Name.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase)
               || fund.Name.Equals("$RECYCLE.BIN", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Fehlernummern, mit denen Windows ein Versagen des Laufwerks meldet: Prüfsummen- und
        /// Sektorfehler, Gerätefehler, Zeitüberschreitung und zerstörte Verzeichnisse.
        /// Gesperrte Dateien und fehlende Rechte gehören nicht dazu, sie sagen nichts über
        /// die Platte.
        /// </summary>
        private static bool IstLesefehler(Exception ex)
            => ex is IOException
               && (ex.HResult & 0xFFFF0000) == 0x80070000
               && (ex.HResult & 0xFFFF) is 23 or 25 or 26 or 27 or 30 or 31 or 121 or 483 or 1117 or 1392 or 1393;

        private static void PrüfeLaufwerk(string ordner)
        {
            if (!Directory.Exists(ordner))
                throw new LaufwerkWegException(ordner);
        }

        #endregion

        #region Lesen

        private const int Block = 1024 * 1024;

        /// <summary>Ausrichtung für das Lesen am Zwischenspeicher vorbei; passt auch für 512-Byte-Sektoren.</summary>
        private const int Ausrichtung = 4096;

        /// <summary>
        /// FILE_FLAG_NO_BUFFERING: an Windows' Zwischenspeicher vorbei. Eine eben kopierte
        /// Datei käme sonst aus dem Arbeitsspeicher und gälte als heil, ohne dass die Platte
        /// sie je wieder hergegeben hätte.
        /// </summary>
        private const FileOptions Direkt = (FileOptions)0x20000000;

        private const int SperrVersuche = 3;
        private const int SperrPauseMs = 200;

        internal sealed record Gelesen(string? Sha1, string? Crc32, string? Fehler);

        /// <summary>
        /// Ausgerichteter Lesepuffer. Angeheftet, damit die Speicherbereinigung ihn nicht
        /// verschiebt und die Ausrichtung zerstört.
        /// </summary>
        private sealed class Lesepuffer
        {
            private readonly byte[] _speicher = GC.AllocateUninitializedArray<byte>(Block + Ausrichtung, pinned: true);
            private readonly int _versatz;

            internal Lesepuffer()
            {
                long adresse = Marshal.UnsafeAddrOfPinnedArrayElement(_speicher, 0).ToInt64();
                _versatz = (int)((Ausrichtung - adresse % Ausrichtung) % Ausrichtung);
            }

            internal Span<byte> Daten => _speicher.AsSpan(_versatz, Block);
        }

        /// <summary>
        /// Liest eine Datei ganz und rechnet dabei mit.
        ///
        /// Bei einem Lesefehler ist nach dem ersten Versuch Schluss. Laufwerk und Windows
        /// haben die Stelle da schon mehrfach probiert; jeder weitere Anlauf kostet auf einer
        /// kranken Platte Minuten und womöglich weitere Sektoren. Wiederholt wird nur, wenn
        /// ein anderes Programm die Datei gerade gesperrt hält.
        /// </summary>
        private static Gelesen LiesDatei(
            Datei datei, string ordner, bool mitSha1, bool mitCrc32,
            Lesepuffer puffer, Fortschritt fortschritt, Action<long> gelesen, CancellationToken token)
        {
            bool direkt = true;
            var wartezeit = TimeSpan.Zero;
            fortschritt.BeginneDatei();

            void Zähle(long seit)
            {
                var dauer = Stopwatch.GetElapsedTime(seit);
                if (dauer >= fortschritt.WartenAb)
                    wartezeit += dauer;
            }

            for (int versuch = 1; ; versuch++)
            {
                long stelle = 0;
                long länge = datei.Größe;

                try
                {
                    using var sha1 = mitSha1 ? IncrementalHash.CreateHash(HashAlgorithmName.SHA1) : null;
                    var crc32 = mitCrc32 ? new Crc32() : null;

                    long beginn = Stopwatch.GetTimestamp();
                    using SafeFileHandle griff = File.OpenHandle(
                        datei.Pfad, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete,
                        direkt ? Direkt : FileOptions.SequentialScan);

                    länge = RandomAccess.GetLength(griff);
                    Zähle(beginn);

                    while (stelle < länge)
                    {
                        token.ThrowIfCancellationRequested();

                        bool zuLange = wartezeit >= fortschritt.WartezeitJeDatei;
                        if (zuLange || fortschritt.SollÜberspringen)
                        {
                            fortschritt.ZähleÜbersprungen();
                            if (zuLange)
                                fortschritt.MeldeLesefehler();

                            return new Gelesen(null, null,
                                (zuLange ? "Zu lange gewartet" : "Von Hand übersprungen")
                                + $" bei {Megabyte(stelle)} von {Megabyte(länge)} MB.");
                        }

                        beginn = Stopwatch.GetTimestamp();
                        int anzahl = RandomAccess.Read(griff, puffer.Daten, stelle);
                        Zähle(beginn);
                        fortschritt.ZähleWirklich(anzahl);

                        // Ein kurzer Block mitten in der Datei: Von dort aus ginge es nicht
                        // ausgerichtet weiter. Manche Netzlaufwerke liefern so.
                        if (direkt && stelle + anzahl < länge && (anzahl == 0 || anzahl % Ausrichtung != 0))
                            throw new NichtDirektException();

                        if (anzahl == 0)
                            return new Gelesen(null, null, "Die Datei endet früher als erwartet.");

                        sha1?.AppendData(puffer.Daten[..anzahl]);
                        crc32?.Nimm(puffer.Daten[..anzahl]);

                        stelle += anzahl;
                        gelesen(stelle);
                    }

                    return new Gelesen(
                        sha1 is null ? null : Convert.ToHexString(sha1.GetHashAndReset()), crc32?.Hex, null);
                }
                catch (NichtDirektException)
                {
                    direkt = false;
                }
                catch (UnauthorizedAccessException)
                {
                    PrüfeLaufwerk(ordner);
                    return new Gelesen(null, null, "Zugriff verweigert.");
                }
                catch (IOException ex)
                {
                    int fehler = ex.HResult & 0xFFFF;

                    // 1, 50, 87: Dieses Laufwerk kann das direkte Lesen nicht.
                    if (direkt && fehler is 1 or 50 or 87)
                    {
                        direkt = false;
                        continue;
                    }

                    bool gesperrt = fehler is 32 or 33;
                    if (gesperrt && versuch < SperrVersuche)
                    {
                        token.WaitHandle.WaitOne(SperrPauseMs);
                        token.ThrowIfCancellationRequested();
                        continue;
                    }

                    PrüfeLaufwerk(ordner);

                    if (IstLesefehler(ex))
                    {
                        fortschritt.MeldeLesefehler();
                        return new Gelesen(null, null, $"Lesefehler bei {Megabyte(stelle)} von {Megabyte(länge)} MB.");
                    }

                    return new Gelesen(null, null, gesperrt
                        ? "Von einem anderen Programm geöffnet."
                        : ex is FileNotFoundException or DirectoryNotFoundException
                            ? "Während der Prüfung verschwunden."
                            : $"Lässt sich nicht lesen (Fehler {fehler}).");
                }
            }
        }

        private sealed class NichtDirektException : Exception;

        private static string Megabyte(long bytes)
            => (bytes / 1024.0 / 1024.0).ToString("N1", CultureInfo.GetCultureInfo("de-DE"));

        #endregion

        #region Liste anlegen

        /// <summary>
        /// Steht im Dateinamen für die Anzahl der Dateien. Sie ist erst nach dem Anlegen
        /// bekannt; vorher zu zählen dauerte bei grossen Ordnern zu lange.
        /// </summary>
        internal const string AnzahlPlatzhalter = "Dat#";

        private static string MitAnzahl(string ziel, int anzahl)
        {
            string name = Path.GetFileName(ziel);
            if (!name.Contains(AnzahlPlatzhalter, StringComparison.OrdinalIgnoreCase))
                return ziel;

            string neu = Path.Combine(
                Path.GetDirectoryName(ziel)!,
                name.Replace(AnzahlPlatzhalter, $"Dat{anzahl}", StringComparison.OrdinalIgnoreCase));

            // Nach dem Überschreiben hat der Speichern-Dialog nur für den Namen mit
            // Platzhalter gefragt.
            string frei = neu;
            for (int nr = 2; File.Exists(frei); nr++)
                frei = Path.Combine(
                    Path.GetDirectoryName(neu)!,
                    $"{Path.GetFileNameWithoutExtension(neu)} ({nr}){Path.GetExtension(neu)}");

            return frei;
        }

        /// <summary>
        /// Virenscanner halten eine frisch geschriebene Datei gern kurz fest. Ohne Geduld
        /// ginge daran die fertige Liste samt der ganzen Rechenzeit verloren.
        /// </summary>
        private static void Benenne(string von, string nach)
        {
            const int Versuche = 50;

            for (int versuch = 1; ; versuch++)
            {
                try
                {
                    File.Move(von, nach, overwrite: true);
                    return;
                }
                catch (Exception ex) when (versuch < Versuche && (ex is IOException or UnauthorizedAccessException))
                {
                    Thread.Sleep(SperrPauseMs);
                }
            }
        }

        /// <summary>
        /// Schreibt eine einzige SHA1-Liste für einen Ordner, auf Wunsch samt Unterordnern.
        ///
        /// Geschrieben wird laufend in eine .tmp-Datei neben dem Ziel, die am Ende den
        /// richtigen Namen bekommt. So fällt ein schreibgeschütztes Ziel sofort auf statt
        /// nach Stunden, und ein Abbruch hinterlässt keine halbe Liste, die später wie eine
        /// vollständige aussähe.
        /// </summary>
        internal static Anlagebericht LegeListeAn(
            string ordner, bool mitUnterordnern, string ziel, Fortschritt fortschritt, CancellationToken token)
        {
            ordner = Path.GetFullPath(ordner);
            ziel = Path.GetFullPath(ziel);

            string vorläufig = ziel + ".tmp";
            var nichtLesbar = new List<PrüfErgebnis>();
            var uhr = Stopwatch.StartNew();

            try
            {
                Bestand bestand;

                // UTF-8 ohne Kennung am Anfang (BOM), wie in den älteren Listen: Beim Vergleich
                // zweier Listen warnen Textprogramme sonst vor verschiedenen Kodierungen.
                using (var text = new StreamWriter(vorläufig, false, new UTF8Encoding(false)))
                {
                    bestand = Sammle(ordner, mitUnterordnern, ziel, fortschritt, token);
                    bestand.Dateien.RemoveAll(d => d.Pfad.Equals(vorläufig, StringComparison.OrdinalIgnoreCase));

                    long gesamt = bestand.Dateien.Sum(d => d.Größe);
                    fortschritt.SetzeGesamt(bestand.Dateien);

                    foreach (string gesperrt in bestand.GesperrteOrdner)
                        nichtLesbar.Add(OrdnerNichtLesbar(ordner, gesperrt, fortschritt));

                    var puffer = new Lesepuffer();
                    long erledigt = 0;

                    foreach (var datei in bestand.Dateien)
                    {
                        token.ThrowIfCancellationRequested();
                        fortschritt.BeginneNächste(datei.Rel);

                        var beginn = uhr.Elapsed;
                        var wert = LiesDatei(
                            datei, ordner, mitSha1: true, mitCrc32: false, puffer, fortschritt,
                            stelle => fortschritt.SetzeGelesen(erledigt + stelle), token);

                        erledigt += datei.Größe;
                        fortschritt.SetzeGelesen(erledigt);

                        if (wert.Fehler is not null)
                        {
                            nichtLesbar.Add(new PrüfErgebnis(
                                PrüfZustand.NichtLesbar, datei.Rel, datei.Pfad, wert.Fehler));
                            fortschritt.Zähle(PrüfZustand.NichtLesbar);
                        }

                        PrüfsummenListe.SchreibeEintrag(
                            text, datei.Pfad, wert.Sha1, datei.Größe, datei.Geändert, uhr.Elapsed - beginn);
                    }

                    PrüfsummenListe.SchreibeFuss(
                        text, ordner, bestand.Dateien.Count, gesamt, uhr.Elapsed, nurDieserOrdner: !mitUnterordnern);
                }

                ziel = MitAnzahl(ziel, bestand.Dateien.Count);
                Benenne(vorläufig, ziel);
                return new Anlagebericht(bestand.Dateien.Count, nichtLesbar, ziel);
            }
            catch
            {
                try { File.Delete(vorläufig); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }
        }

        /// <summary>
        /// Angefangene Liste eines Ordners. Sie bleibt nach einem Abbruch liegen, damit es dort
        /// weitergeht. Wegen der Endung gilt sie beim Prüfen nicht als Liste.
        /// </summary>
        private const string UnfertigeListe = "SHA1_Dateien _unfertig_.tmp";

        /// <summary>So viel Rechenzeit geht höchstens verloren, wenn das Programm abstürzt.</summary>
        private static readonly TimeSpan SichernAlle = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Schreibt in jeden Ordner eine SHA1-Liste, die nur dessen eigene Dateien nennt.
        ///
        /// Ordner, deren Listen schon alle Dateien nennen, werden ausgelassen. Dadurch macht
        /// ein neuer Lauf da weiter, wo der letzte abgebrochen wurde. Bekannte Prüfsummen
        /// unveränderter Dateien werden übernommen und nicht neu berechnet: Ist eine Datei
        /// inzwischen beschädigt, gälte der Schaden sonst als Sollzustand.
        /// </summary>
        /// <param name="listenname">Dateiname der Listen, mit <see cref="AnzahlPlatzhalter"/>.</param>
        internal static Ordnerbericht LegeListenAn(
            string ordner, bool mitUnterordnern, string listenname, Fortschritt fortschritt, CancellationToken token)
        {
            ordner = Path.GetFullPath(ordner);

            var ergebnisse = new List<PrüfErgebnis>();
            int ordnerzahl = 0, angelegt = 0, vorhanden = 0;

            Ordnerbericht Bericht(bool abgebrochen = false, bool laufwerkWeg = false)
                => new(ergebnisse, ordnerzahl, angelegt, vorhanden, abgebrochen, laufwerkWeg);

            try
            {
                var bestand = Sammle(ordner, mitUnterordnern, null, fortschritt, token);
                fortschritt.SetzeGesamt(bestand.Dateien);

                foreach (string gesperrt in bestand.GesperrteOrdner)
                    ergebnisse.Add(OrdnerNichtLesbar(ordner, gesperrt, fortschritt));

                var gruppen = bestand.Dateien
                    .GroupBy(d => Path.GetDirectoryName(d.Pfad)!, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(g => g.Key, StringComparer.OrdinalIgnoreCase)
                    .Select(g => (Pfad: g.Key, Dateien: g.ToList()))
                    .ToList();

                ordnerzahl = gruppen.Count;

                var puffer = new Lesepuffer();
                long erledigt = 0;
                int nummer = 0;

                foreach (var (pfad, alle) in gruppen)
                {
                    token.ThrowIfCancellationRequested();
                    string rel = Path.GetRelativePath(ordner, pfad);
                    fortschritt.BeginneOrdner(rel, nummer);

                    try
                    {
                        if (LegeOrdnerlisteAn(ordner, pfad, alle, listenname, erledigt, puffer, ergebnisse, fortschritt, token))
                            angelegt++;
                        else
                            vorhanden++;
                    }
                    catch (Exception ex) when (ex is (IOException or UnauthorizedAccessException) and not LaufwerkWegException)
                    {
                        PrüfeLaufwerk(ordner);

                        // 39, 112: Der Datenträger ist voll. Das träfe jeden weiteren Ordner auch.
                        if (ex is IOException && (ex.HResult & 0xFFFF) is 39 or 112)
                            throw new IOException("Auf dem Laufwerk ist kein Platz mehr für die Listen.", ex);

                        fortschritt.Zähle(PrüfZustand.OhneListe);
                        ergebnisse.Add(new PrüfErgebnis(
                            PrüfZustand.OhneListe, rel, pfad, "In diesem Ordner lässt sich keine Liste speichern."));
                    }

                    nummer += alle.Count;
                    erledigt += alle.Sum(d => d.Größe);
                    fortschritt.SetzeGelesen(erledigt);
                }

                return Bericht();
            }
            catch (OperationCanceledException)
            {
                return Bericht(abgebrochen: true);
            }
            catch (LaufwerkWegException)
            {
                return Bericht(laufwerkWeg: true);
            }
        }

        /// <param name="erledigt">Bytes in den Ordnern davor.</param>
        /// <returns>False, wenn nichts zu tun war.</returns>
        private static bool LegeOrdnerlisteAn(
            string ordner, string pfad, List<Datei> alle, string listenname, long erledigt,
            Lesepuffer puffer, List<PrüfErgebnis> ergebnisse, Fortschritt fortschritt, CancellationToken token)
        {
            // Die Listen selbst kommen in keine Liste: Mit jeder neuen wäre die vorige sonst
            // wieder unvollständig.
            var funde = FindeListen(ordner, alle, token);
            var dateien = alle.Where(d => !funde.Pfade.Contains(d.Pfad)).ToList();

            var bekannt = new Dictionary<string, PrüfsummenListe.Eintrag>(StringComparer.OrdinalIgnoreCase);
            foreach (var (_, liste) in funde.Listen.OrderByDescending(l => l.Datei.Geändert))
                ÜbernimmBekannte(liste, pfad, dateien, bekannt);

            void MeldeNichtLesbar(Datei datei, string hinweis)
            {
                fortschritt.Zähle(PrüfZustand.NichtLesbar);
                ergebnisse.Add(new PrüfErgebnis(PrüfZustand.NichtLesbar, datei.Rel, datei.Pfad, hinweis));
            }

            void MeldeBekannteSchäden()
            {
                foreach (var datei in dateien)
                {
                    if (bekannt.TryGetValue(datei.Pfad, out var eintrag) && eintrag.Sha1 is null)
                        MeldeNichtLesbar(datei, "War schon beim letzten Mal nicht lesbar.");
                }
            }

            if (dateien.All(d => bekannt.ContainsKey(d.Pfad)))
            {
                MeldeBekannteSchäden();
                return false;
            }

            string vorläufig = Path.Combine(pfad, UnfertigeListe);
            if (File.Exists(vorläufig))
                ÜbernimmBekannte(PrüfsummenListe.Lies(vorläufig), pfad, dateien, bekannt);

            MeldeBekannteSchäden();

            var uhr = Stopwatch.StartNew();
            int geschrieben = 0;

            try
            {
                using var text = new StreamWriter(vorläufig, false, new UTF8Encoding(false));

                foreach (var datei in dateien)
                {
                    if (!bekannt.TryGetValue(datei.Pfad, out var eintrag))
                        continue;

                    PrüfsummenListe.SchreibeEintrag(
                        text, datei.Pfad, eintrag.Sha1, datei.Größe, datei.Geändert, TimeSpan.Zero);
                    fortschritt.BeginneNächste(datei.Rel);
                    erledigt += datei.Größe;
                    geschrieben++;
                }

                text.Flush();
                fortschritt.SetzeGelesen(erledigt);
                var gesichert = uhr.Elapsed;

                foreach (var datei in dateien)
                {
                    if (bekannt.ContainsKey(datei.Pfad))
                        continue;

                    token.ThrowIfCancellationRequested();
                    fortschritt.BeginneNächste(datei.Rel);

                    var beginn = uhr.Elapsed;
                    var wert = LiesDatei(
                        datei, ordner, mitSha1: true, mitCrc32: false, puffer, fortschritt,
                        stelle => fortschritt.SetzeGelesen(erledigt + stelle), token);

                    erledigt += datei.Größe;
                    fortschritt.SetzeGelesen(erledigt);

                    if (wert.Fehler is not null)
                        MeldeNichtLesbar(datei, wert.Fehler);

                    PrüfsummenListe.SchreibeEintrag(
                        text, datei.Pfad, wert.Sha1, datei.Größe, datei.Geändert, uhr.Elapsed - beginn);
                    geschrieben++;

                    if (uhr.Elapsed - gesichert >= SichernAlle)
                    {
                        text.Flush();
                        gesichert = uhr.Elapsed;
                    }
                }

                PrüfsummenListe.SchreibeFuss(
                    text, pfad, dateien.Count, dateien.Sum(d => d.Größe), uhr.Elapsed, nurDieserOrdner: true);
            }
            catch (OperationCanceledException) when (geschrieben == 0)
            {
                try { File.Delete(vorläufig); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                throw;
            }

            Benenne(vorläufig, MitAnzahl(Path.Combine(pfad, listenname), dateien.Count));
            return true;
        }

        /// <summary>
        /// Einträge zu Dateien, die seither unverändert sind. Eine Liste ohne Grösse und Datum
        /// kann das nicht belegen und zählt deshalb nicht.
        /// </summary>
        private static void ÜbernimmBekannte(
            PrüfsummenListe liste, string pfad, List<Datei> dateien,
            Dictionary<string, PrüfsummenListe.Eintrag> bekannt)
        {
            if (liste.Einträge.Count == 0)
                return;

            var zuordnung = new Zuordnung(liste, pfad, dateien);

            foreach (var datei in dateien)
            {
                if (zuordnung.EintragZu(datei) is not { } eintrag
                    || (eintrag.Sha1 is null && !eintrag.WarNichtLesbar)
                    || eintrag.Größe != datei.Größe
                    || eintrag.Geändert is not { } damals
                    || !GleicheZeit(damals, datei.Geändert))
                {
                    continue;
                }

                if (!bekannt.TryGetValue(datei.Pfad, out var bisher) || (bisher.Sha1 is null && eintrag.Sha1 is not null))
                    bekannt[datei.Pfad] = eintrag;
            }
        }

        private static PrüfErgebnis OrdnerNichtLesbar(string ordner, string gesperrt, Fortschritt fortschritt)
        {
            fortschritt.Zähle(PrüfZustand.NichtLesbar);
            return new PrüfErgebnis(
                PrüfZustand.NichtLesbar, Path.GetRelativePath(ordner, gesperrt), gesperrt,
                "Der Ordner lässt sich nicht öffnen.");
        }

        #endregion

        #region Prüfen

        /// <summary>Acht Hex-Ziffern in eckigen oder runden Klammern: die übliche Schreibweise.</summary>
        private static readonly Regex CrcInKlammern = new(
            @"[\[(]([0-9A-Fa-f]{8})[\])]", RegexOptions.CultureInvariant);

        /// <summary>Acht freistehende Hex-Ziffern irgendwo im Namen.</summary>
        private static readonly Regex CrcFrei = new(
            @"(?<![0-9A-Za-z])([0-9A-Fa-f]{8})(?![0-9A-Za-z])", RegexOptions.CultureInvariant);

        /// <summary>
        /// Prüft einen Ordner, auf Wunsch samt Unterordnern.
        ///
        /// Ist keine Liste vorgegeben, gelten die Listen, die in den Ordnern selbst liegen:
        /// jede für ihren Ordner und alles darunter. So passen Listen für einen einzelnen
        /// Ordner und Sammellisten zusammen. Gelesen wird jede Datei, auch ohne Prüfsumme,
        /// denn dabei zeigt sich, ob die Platte sie noch hergibt.
        ///
        /// Ein Abbruch und ein verschwundenes Laufwerk liefern den Bericht bis dahin.
        /// Fehlende und neue Dateien stehen dann nicht darin: Solange nicht alles gelesen
        /// ist, könnte eine vermisste Datei noch unter anderem Namen auftauchen.
        /// </summary>
        /// <param name="merker">Nimmt auf, was gelesen wurde. Was schon darin steht, wird nicht noch einmal gelesen.</param>
        internal static Prüfbericht Prüfe(
            string ordner, bool mitUnterordnern, string? listenDatei, Prüfstand merker,
            Fortschritt fortschritt, CancellationToken token)
        {
            ordner = Path.GetFullPath(ordner);
            listenDatei = listenDatei is null ? null : Path.GetFullPath(listenDatei);

            var vorgabe = listenDatei is null ? null : PrüfsummenListe.Lies(listenDatei);
            if (vorgabe is { Einträge.Count: 0 })
                throw new InvalidDataException("In der Liste stehen keine Prüfsummen.");

            if (merker.HatLesefehler)
                fortschritt.MeldeLesefehler();

            var ergebnisse = new List<PrüfErgebnis>();
            Bestand bestand;
            Listenfund funde;

            try
            {
                bestand = Sammle(ordner, mitUnterordnern, listenDatei, fortschritt, token);
                funde = FindeListen(ordner, bestand.Dateien, token);
            }
            catch (OperationCanceledException)
            {
                return new Prüfbericht(ergebnisse, 0, 0, 0, 0, 0, Abgebrochen: true, LaufwerkWeg: false);
            }

            fortschritt.SetzeGesamt(bestand.Dateien);

            foreach (string gesperrt in bestand.GesperrteOrdner)
                ergebnisse.Add(OrdnerNichtLesbar(ordner, gesperrt, fortschritt));

            // Die neueste zuerst: Nennen mehrere Listen dieselbe Datei, gilt der jüngste Stand.
            List<Zuordnung> zuordnungen = vorgabe is not null
                ? [new Zuordnung(vorgabe, ordner, bestand.Dateien) { MeldetFehlende = true }]
                : OrdneListenZu(funde, bestand.Dateien);

            bool mitSha1 = zuordnungen.Any(z => z.HatSha1);
            bool mitCrc32 = zuordnungen.Any(z => z.Liste.Einträge.Any(e => e.Crc32 is not null));

            // Dateien ohne Eintrag: Ob sie neu sind oder nur verschoben, zeigt sich erst am Ende.
            var ohneEintrag = new List<(Datei Datei, Gelesen Wert)>();

            // Beurteilt nach einer CRC32-Liste, der SHA1-Liste unter diesem Pfad unbekannt.
            var ohneSha1Eintrag = new List<(Datei Datei, Gelesen Wert)>();

            var puffer = new Lesepuffer();
            long erledigt = 0;
            int geprüft = 0;
            bool abgebrochen = false, laufwerkWeg = false;

            void Melde(PrüfZustand zustand, Datei datei, string hinweis = "")
            {
                // Die Listen selbst stehen in keiner Liste. Das ist kein Befund.
                if (zustand is PrüfZustand.Neu or PrüfZustand.OhneSollwert && funde.Pfade.Contains(datei.Pfad))
                    return;

                fortschritt.Zähle(zustand);
                if (zustand != PrüfZustand.Heil)
                    ergebnisse.Add(new PrüfErgebnis(zustand, datei.Rel, datei.Pfad, hinweis));
            }

            try
            {
                foreach (var datei in bestand.Dateien)
                {
                    token.ThrowIfCancellationRequested();

                    string name = Path.GetFileName(datei.Pfad);
                    bool dieseMitCrc32 = mitCrc32 || CrcFrei.IsMatch(name);
                    var eintrag = zuordnungen.Select(z => z.EintragZu(datei)).FirstOrDefault(e => e is not null);

                    fortschritt.BeginneNächste(
                        datei.Rel,
                        eintrag?.Sha1 is not null ? Sha1Name
                            : eintrag?.Crc32 is not null || NenntCrc32(name) ? Crc32Name
                            : null);

                    var wert = merker.Hole(datei, mitSha1, dieseMitCrc32);
                    if (wert is null)
                    {
                        wert = LiesDatei(
                            datei, ordner, mitSha1, dieseMitCrc32, puffer, fortschritt,
                            stelle => fortschritt.SetzeGelesen(erledigt + stelle), token);
                        merker.Merke(datei, wert);
                    }

                    erledigt += datei.Größe;
                    fortschritt.SetzeGelesen(erledigt);
                    geprüft++;

                    if (eintrag is null && zuordnungen.Count > 0)
                        ohneEintrag.Add((datei, wert));
                    else
                        Beurteile(datei, wert, eintrag, Melde);

                    if (eintrag is not null && wert.Sha1 is not null
                        && !zuordnungen.Any(z => z.HatSha1 && z.EintragZu(datei) is not null))
                    {
                        ohneSha1Eintrag.Add((datei, wert));
                    }
                }
            }
            catch (OperationCanceledException)
            {
                abgebrochen = true;
            }
            catch (LaufwerkWegException)
            {
                laufwerkWeg = true;
            }

            merker.HatLesefehler = fortschritt.HatLesefehler;
            int ausserhalb = 0;

            if (zuordnungen.Count > 0)
            {
                bool vollständig = !abgebrochen && !laufwerkWeg;
                ausserhalb = OrdneRestZu(
                    zuordnungen, ohneEintrag, ohneSha1Eintrag, bestand.GesperrteOrdner, ordner, mitUnterordnern, vollständig,
                    ergebnisse, fortschritt, Melde);
            }

            ergebnisse.Sort((a, b) =>
            {
                int nachZustand = a.Zustand.CompareTo(b.Zustand);
                return nachZustand != 0
                    ? nachZustand
                    : string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });

            return new Prüfbericht(
                ergebnisse, bestand.Dateien.Count, geprüft, ausserhalb,
                zuordnungen.Count, vorgabe is null ? funde.Listen.Count - zuordnungen.Count : 0,
                abgebrochen, laufwerkWeg);
        }

        #region Listen in den Ordnern

        private sealed record Listenfund(
            List<(Datei Datei, PrüfsummenListe Liste)> Listen, HashSet<string> Pfade);

        /// <summary>
        /// Prüfsummenlisten heissen crc… oder sha1… oder tragen eine der üblichen Endungen. Ob es
        /// wirklich eine ist, entscheidet der Inhalt.
        /// </summary>
        private static bool KannListeSein(Datei datei)
        {
            const long GrössteListe = 64L * 1024 * 1024;

            string name = Path.GetFileName(datei.Pfad);
            string endung = Path.GetExtension(name).ToLowerInvariant();

            return datei.Größe is > 0 and < GrössteListe
                   && (endung is ".sfv" or ".sha1" or ".crc"
                       || (endung is ".txt" or ""
                           && (name.StartsWith("crc", StringComparison.OrdinalIgnoreCase)
                               || name.StartsWith("sha1", StringComparison.OrdinalIgnoreCase)
                               || name.StartsWith("sha-1", StringComparison.OrdinalIgnoreCase))));
        }

        private static Listenfund FindeListen(string ordner, List<Datei> dateien, CancellationToken token)
        {
            var listen = new List<(Datei, PrüfsummenListe)>();

            foreach (var datei in dateien.Where(KannListeSein))
            {
                token.ThrowIfCancellationRequested();

                try
                {
                    var liste = PrüfsummenListe.Lies(datei.Pfad);
                    if (liste.Einträge.Count > 0)
                        listen.Add((datei, liste));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Als unlesbar gemeldet wird sie später wie jede andere Datei.
                    PrüfeLaufwerk(ordner);
                }
            }

            return new Listenfund(
                listen, listen.Select(l => l.Item1.Pfad).ToHashSet(StringComparer.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Schaut nur in den Ordner selbst, nicht in Unterordner: Die Auskunft soll sofort da
        /// sein und eine kranke Platte nicht belasten.
        /// </summary>
        internal static Listenstand BestimmeListenstand(string ordner, CancellationToken token)
        {
            ordner = Path.GetFullPath(ordner);
            if (!Directory.Exists(ordner))
                return Listenstand.Unbekannt;

            var bestand = Sammle(ordner, mitUnterordnern: false, null, new Fortschritt(), token);
            if (bestand.GesperrteOrdner.Count > 0)
                return Listenstand.Unbekannt;

            var funde = FindeListen(ordner, bestand.Dateien, token);
            var eigene = bestand.Dateien.Where(d => !funde.Pfade.Contains(d.Pfad)).ToList();

            var passende = funde.Listen
                .Select(l => l.Liste)
                .Where(l => eigene.Count == 0 || new Zuordnung(l, ordner, eigene).HatBezug)
                .ToList();

            return passende.Any(l => l.Einträge.Any(e => e.Sha1 is not null)) ? Listenstand.Sha1
                : eigene.Count == 0 ? Listenstand.OhneDateien
                : File.Exists(Path.Combine(ordner, UnfertigeListe)) ? Listenstand.Angefangen
                : passende.Any(l => l.Einträge.Any(e => e.Crc32 is not null)) ? Listenstand.NurCrc32
                : Listenstand.Keine;
        }

        /// <summary>
        /// Listen, zu denen keine Datei passt, fallen heraus: In einem Sammelordner für Listen
        /// gälte sonst jeder Eintrag als fehlend.
        ///
        /// Fehlende Dateien meldet je Ordner die neueste Liste. Was allein in einer älteren
        /// steht, wurde inzwischen vermutlich mit Absicht gelöscht. Ist die neueste eine
        /// CRC32-Liste, meldet auch die neueste SHA1-Liste: CRC32-Listen nennen oft nur einen
        /// Teil der Dateien, und was sie auslassen, fehlte sonst unbemerkt.
        /// </summary>
        private static List<Zuordnung> OrdneListenZu(Listenfund funde, List<Datei> dateien)
        {
            var unterhalb = new Dictionary<string, List<Datei>>(StringComparer.OrdinalIgnoreCase);
            foreach (var (datei, _) in funde.Listen)
                unterhalb.TryAdd(Path.GetDirectoryName(datei.Pfad)!, []);

            foreach (var datei in dateien)
            {
                for (string? o = Path.GetDirectoryName(datei.Pfad); o is not null; o = Path.GetDirectoryName(o))
                {
                    if (unterhalb.TryGetValue(o, out var gruppe))
                        gruppe.Add(datei);
                }
            }

            var ergebnis = new List<Zuordnung>();

            foreach (var (datei, liste) in funde.Listen.OrderByDescending(l => l.Datei.Geändert))
            {
                string basis = Path.GetDirectoryName(datei.Pfad)!;
                var zuordnung = new Zuordnung(liste, basis, unterhalb[basis]);

                if (!zuordnung.HatBezug)
                    continue;

                ergebnis.Add(zuordnung);
            }

            foreach (var gruppe in ergebnis.GroupBy(z => z.Anfang, StringComparer.OrdinalIgnoreCase))
            {
                var neueste = gruppe.First();
                neueste.MeldetFehlende = true;

                var sha1Liste = gruppe.FirstOrDefault(z => z.HatSha1);
                if (sha1Liste is null || sha1Liste == neueste)
                    continue;

                sha1Liste.MeldetFehlende = true;

                // Was beide nennen, meldet die SHA1-Liste, sonst stünde es doppelt im Bericht.
                var namen = sha1Liste.Liste.Einträge.Select(e => e.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
                neueste.OffeneEinträge.RemoveAll(e => namen.Contains(e.Name));
            }

            return ergebnis;
        }

        #endregion

        /// <summary>Urteil über eine gelesene Datei, deren Eintrag (oder dessen Fehlen) feststeht.</summary>
        private static void Beurteile(
            Datei datei, Gelesen wert, PrüfsummenListe.Eintrag? eintrag,
            Action<PrüfZustand, Datei, string> melde)
        {
            if (wert.Fehler is not null)
            {
                melde(PrüfZustand.NichtLesbar, datei, wert.Fehler);
                return;
            }

            bool? nachListe = eintrag is null ? null : StimmtMitListe(wert, eintrag);
            bool? nachName = StimmtMitNamen(Path.GetFileName(datei.Pfad), wert.Crc32);

            // Die CRC32 im Namen stammt vom Ersteller der Datei. Passt sie, ist der Inhalt
            // richtig, auch wenn die Liste von einem anderen Stand der Datei stammt. Passt
            // sie nicht, war die Datei womöglich schon beim Anlegen der Liste kaputt.
            if (nachName == false)
                melde(PrüfZustand.Beschädigt, datei, $"CRC32 im Namen passt nicht, berechnet: {wert.Crc32}.");
            else if (nachName == true || nachListe == true)
                melde(PrüfZustand.Heil, datei, string.Empty);
            else if (nachListe == false)
                melde(PrüfZustand.Beschädigt, datei, Unterschied(datei, eintrag!));
            else
                melde(PrüfZustand.OhneSollwert, datei, string.Empty);
        }

        private static bool? StimmtMitListe(Gelesen wert, PrüfsummenListe.Eintrag eintrag)
            => eintrag.Sha1 is not null ? eintrag.Sha1 == wert.Sha1
                : eintrag.Crc32 is not null ? eintrag.Crc32 == wert.Crc32
                : null;

        /// <summary>
        /// Nur bei diesen Dateien gehört die CRC32 im Namen sicher zur Datei selbst. Andere
        /// können nach einer Datei benannt sein, zu der sie gehören, und tragen dann deren
        /// CRC32, etwa „Beispiel [12345678].mp4.txt“.
        /// </summary>
        private static readonly HashSet<string> VideoEndungen = new(StringComparer.OrdinalIgnoreCase)
        {
            ".mkv", ".mp4", ".m4v", ".avi", ".ogm", ".wmv", ".mov", ".mpg", ".mpeg",
            ".ts", ".m2ts", ".webm", ".flv", ".rmvb"
        };

        /// <summary>
        /// Null, wenn der Name keine CRC32 nennt. Als falsch gilt nur ein Wert in Klammern,
        /// der kein Datum sein kann, und nur bei Videos: Freistehende acht Zeichen sind in
        /// Bildnamen oft Datum oder zufällige Kennung und machten heile Dateien zu
        /// beschädigten.
        /// </summary>
        private static bool? StimmtMitNamen(string name, string? crc32)
        {
            if (crc32 is null)
                return null;

            if (CrcFrei.Matches(name).Any(m => m.Groups[1].Value.Equals(crc32, StringComparison.OrdinalIgnoreCase)))
                return true;

            return NenntCrc32(name) ? false : null;
        }

        private static bool NenntCrc32(string name)
            => VideoEndungen.Contains(Path.GetExtension(name))
               && CrcInKlammern.Matches(name).Any(m => !KannDatumSein(m.Groups[1].Value));

        private static bool KannDatumSein(string text)
            => DateTime.TryParseExact(
                text, ["yyyyMMdd", "ddMMyyyy", "MMddyyyy"], CultureInfo.InvariantCulture,
                DateTimeStyles.None, out _);

        private static string Unterschied(Datei datei, PrüfsummenListe.Eintrag eintrag)
        {
            if (eintrag.Geändert is { } damals && !GleicheZeit(damals, datei.Geändert))
                return $"Inhalt anders. Datei wurde am {datei.Geändert:dd.MM.yyyy} geändert, vielleicht mit Absicht.";

            return eintrag.Größe >= 0 && eintrag.Größe != datei.Größe
                ? $"Inhalt anders. Grösse {datei.Größe:N0} statt {eintrag.Größe:N0} Byte."
                : "Inhalt anders, obwohl das Datum gleich ist.";
        }

        /// <summary>FAT rundet auf zwei Sekunden, und die Sommerzeit verschiebt um eine Stunde.</summary>
        private static bool GleicheZeit(DateTime a, DateTime b)
        {
            double abstand = Math.Abs((a - b).TotalSeconds);
            return abstand <= 3 || Math.Abs(abstand - 3600) <= 3;
        }

        /// <summary>Eintrag, zu dem unter seinem Pfad keine Datei liegt.</summary>
        private sealed class Offen(Zuordnung zuordnung, PrüfsummenListe.Eintrag eintrag, string? erwartet)
        {
            internal Zuordnung Zuordnung => zuordnung;
            internal PrüfsummenListe.Eintrag Eintrag => eintrag;

            /// <summary>Wo die Datei liegen müsste; null, wenn der Eintrag zu einem anderen Ordner gehört.</summary>
            internal string? Erwartet => erwartet;

            internal bool Vergeben { get; set; }
        }

        /// <summary>
        /// Verteilt, was nach Pfaden nicht zusammenfand: Nach einer Wiederherstellung liegen
        /// Dateien oft in anderen Ordnern oder tragen andere Namen, und Sammellisten ohne
        /// Pfade nennen von Dateien in Unterordnern nur den Namen.
        /// </summary>
        /// <returns>Zahl der Einträge, die zu anderen Ordnern gehören.</returns>
        private static int OrdneRestZu(
            List<Zuordnung> zuordnungen, List<(Datei Datei, Gelesen Wert)> dateien,
            List<(Datei Datei, Gelesen Wert)> ohneSha1Eintrag, List<string> gesperrteOrdner,
            string ordner, bool mitUnterordnern, bool vollständig, List<PrüfErgebnis> ergebnisse, Fortschritt fortschritt,
            Action<PrüfZustand, Datei, string> melde)
        {
            // Ordnerliste und Sammelliste nennen dieselbe Datei; einmal melden genügt. Einträge
            // ohne Pfad weichen nur einem mit Pfad, deshalb kommen sie zuletzt. Untereinander
            // bleiben sie alle stehen, dort kann derselbe Name mehrere Dateien meinen.
            var erwartete = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var offen = zuordnungen
                .Where(z => z.MeldetFehlende)
                .SelectMany(z => z.OffeneEinträge.Select(e => new Offen(z, e, z.ErwarteterPfad(e))))
                .OrderBy(o => o.Eintrag.IstNurName)
                .Where(o => o.Erwartet is null
                            || (o.Eintrag.IstNurName ? !erwartete.Contains(o.Erwartet) : erwartete.Add(o.Erwartet)))
                .ToList();

            var nachSha1 = NachSchlüssel(offen, e => e.Sha1);
            var nachCrc32 = NachSchlüssel(offen, e => e.Sha1 is null ? e.Crc32 : null);
            var nachName = NachSchlüssel(offen, e => e.Name);

            // Erst alle über den Inhalt, dann der Rest über den Namen: Sonst nähme eine
            // beschädigte Datei einer heilen den Eintrag weg.
            var übrig = new List<(Datei Datei, Gelesen Wert)>();

            foreach (var (datei, wert) in dateien)
            {
                var treffer = wert.Fehler is null
                    ? Nimm(nachSha1, wert.Sha1, datei, _ => true)
                      ?? Nimm(nachCrc32, wert.Crc32, datei, o => PasstCrcTreffer(o.Eintrag, datei))
                    : null;

                if (treffer is not null)
                    Beurteile(datei, wert, treffer, melde);
                else
                    übrig.Add((datei, wert));
            }

            // Nach der SHA1-Liste umbenannt und unter dem neuen Namen schon beurteilt: Der
            // alte Name gälte sonst als fehlend.
            foreach (var (datei, wert) in ohneSha1Eintrag)
                Nimm(nachSha1, wert.Sha1, datei, _ => true);

            foreach (var (datei, wert) in übrig)
            {
                // Ohne Grösse in der Liste muss der Name reichen, dann aber nur im selben Zweig.
                var treffer = Nimm(
                    nachName, Path.GetFileName(datei.Pfad), datei,
                    o => o.Eintrag.Größe == datei.Größe
                         || (o.Eintrag.Größe < 0 && o.Eintrag.IstNurName && o.Zuordnung.Umfasst(datei)));

                if (treffer is not null || wert.Fehler is not null
                    || StimmtMitNamen(Path.GetFileName(datei.Pfad), wert.Crc32) is not null)
                {
                    Beurteile(datei, wert, treffer, melde);
                }
                else if (vollständig)
                {
                    // Neu ist eine Datei nur für eine Liste, die ihren Ordner überhaupt umfasst.
                    if (zuordnungen.Any(z => z.GiltFür(datei)))
                        melde(PrüfZustand.Neu, datei, "Steht nicht in der Liste.");
                    else
                        melde(PrüfZustand.OhneSollwert, datei, string.Empty);
                }
            }

            if (!vollständig)
                return 0;

            int ausserhalb = 0;

            foreach (var rest in offen.Where(o => !o.Vergeben))
            {
                // In ausgelassene Unterordner wurde nicht geschaut, dort fehlt also nichts.
                if (rest.Erwartet is not { } erwartet
                    || (!mitUnterordnern && Path.GetRelativePath(ordner, erwartet).Contains('\\')))
                {
                    ausserhalb++;
                    continue;
                }

                // Eine Datei dieses Namens gibt es, beurteilt hat sie schon eine andere Liste.
                if (rest.Eintrag.IstNurName && rest.Zuordnung.NimmFreienNamen(rest.Eintrag.Name))
                    continue;

                // Der Ordner selbst steht schon als unlesbar im Bericht. Über die Dateien
                // darin ist nichts bekannt, also gelten sie auch nicht als fehlend.
                bool imGesperrten = gesperrteOrdner.Any(g => erwartet.StartsWith(
                    Path.TrimEndingDirectorySeparator(g) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase));

                var zustand = imGesperrten ? PrüfZustand.NichtLesbar : PrüfZustand.Fehlt;
                fortschritt.Zähle(zustand);
                ergebnisse.Add(new PrüfErgebnis(
                    zustand, Path.GetRelativePath(ordner, erwartet), erwartet,
                    imGesperrten ? "Liegt in einem Ordner, der sich nicht öffnen lässt." : "Steht in der Liste, ist aber nicht da."));
            }

            return ausserhalb;
        }

        /// <summary>
        /// CRC32 allein ist kurz genug für zufällige Treffer. Verlangt wird deshalb dieselbe
        /// Grösse oder, wenn die Liste keine nennt, derselbe Name.
        /// </summary>
        private static bool PasstCrcTreffer(PrüfsummenListe.Eintrag eintrag, Datei datei)
            => eintrag.Größe >= 0
                ? eintrag.Größe == datei.Größe
                : eintrag.Name.Equals(Path.GetFileName(datei.Pfad), StringComparison.OrdinalIgnoreCase);

        private static Dictionary<string, List<Offen>> NachSchlüssel(
            List<Offen> einträge, Func<PrüfsummenListe.Eintrag, string?> schlüssel)
        {
            var ergebnis = new Dictionary<string, List<Offen>>(StringComparer.OrdinalIgnoreCase);

            foreach (var offen in einträge)
            {
                if (schlüssel(offen.Eintrag) is not { } wert)
                    continue;

                if (!ergebnis.TryGetValue(wert, out var gruppe))
                    ergebnis[wert] = gruppe = [];

                gruppe.Add(offen);
            }

            return ergebnis;
        }

        /// <summary>Vergibt einen noch offenen Eintrag, am liebsten einen mit demselben Dateinamen.</summary>
        private static PrüfsummenListe.Eintrag? Nimm(
            Dictionary<string, List<Offen>> einträge, string? schlüssel, Datei datei, Func<Offen, bool> passt)
        {
            if (schlüssel is null || !einträge.TryGetValue(schlüssel, out var gruppe))
                return null;

            string name = Path.GetFileName(datei.Pfad);

            // Bei gleichem Namen zuerst die Liste, die dem Ordner am nächsten liegt.
            var wahl = gruppe
                .Where(o => !o.Vergeben && passt(o))
                .OrderByDescending(o => o.Eintrag.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                .ThenByDescending(o => o.Zuordnung.Anfang.Length)
                .FirstOrDefault();

            if (wahl is null)
                return null;

            Vergib(wahl);

            // Sammellisten weiter oben nennen dieselbe Datei noch einmal. Ohne diesen Schritt
            // gälte sie dort als fehlend, obwohl sie gerade gefunden wurde.
            foreach (var weiter in gruppe
                         .Where(o => !o.Vergeben && passt(o)
                                     && o.Zuordnung.Anfang.Length < wahl.Zuordnung.Anfang.Length
                                     && wahl.Zuordnung.Anfang.StartsWith(o.Zuordnung.Anfang, StringComparison.OrdinalIgnoreCase)
                                     && o.Eintrag.Name.Equals(wahl.Eintrag.Name, StringComparison.OrdinalIgnoreCase))
                         .DistinctBy(o => o.Zuordnung)
                         .ToList())
            {
                Vergib(weiter);
            }

            void Vergib(Offen offen)
            {
                offen.Vergeben = true;
                if (offen.Zuordnung.Umfasst(datei))
                    offen.Zuordnung.NimmFreienNamen(name);
            }

            return wahl.Eintrag;
        }

        /// <summary>
        /// Bringt die Pfade einer Liste mit dem Ordner zusammen, für den sie gelten soll.
        ///
        /// In der Liste stehen meist volle Pfade vom Tag des Anlegens. Nach einer
        /// Wiederherstellung oder auf einer anderen Platte stimmen Laufwerk und Oberordner
        /// nicht mehr. Gesucht wird deshalb der Anfang, nach dessen Abschneiden die meisten
        /// Einträge eine Datei im Ordner treffen.
        /// </summary>
        private sealed class Zuordnung
        {
            private readonly Dictionary<string, PrüfsummenListe.Eintrag> _nachPfad =
                new(StringComparer.OrdinalIgnoreCase);

            /// <summary>Dateien je Name, denen diese Liste noch keinen Eintrag zugeordnet hat.</summary>
            private readonly Dictionary<string, int> _freieNamen = new(StringComparer.OrdinalIgnoreCase);

            private readonly string _wurzel;

            /// <summary>Ordner, für den die Liste gilt, mit Trennstrich am Ende.</summary>
            internal string Anfang { get; }

            internal PrüfsummenListe Liste { get; }

            internal bool MeldetFehlende { get; set; }

            internal bool HatSha1 { get; }

            internal List<PrüfsummenListe.Eintrag> OffeneEinträge { get; } = [];

            /// <summary>Wenigstens ein Eintrag passt nach Pfad oder Name zu einer Datei.</summary>
            internal bool HatBezug { get; }

            /// <param name="basis">Ordner, für den die Liste gilt.</param>
            /// <param name="dateien">Alle Dateien darin und darunter.</param>
            internal Zuordnung(PrüfsummenListe liste, string basis, List<Datei> dateien)
            {
                Liste = liste;
                HatSha1 = liste.Einträge.Any(e => e.Sha1 is not null);
                Anfang = Path.TrimEndingDirectorySeparator(basis).TrimEnd('\\') + "\\";

                var vorhanden = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var datei in dateien)
                {
                    vorhanden.Add(datei.Pfad[Anfang.Length..]);

                    string name = Path.GetFileName(datei.Pfad);
                    _freieNamen[name] = _freieNamen.GetValueOrDefault(name) + 1;
                }

                _wurzel = FindeWurzel(liste, vorhanden);

                // Mehrere Einträge für denselben Pfad gibt es nur in Listen ohne Pfade. Welcher
                // gilt, entscheidet dann der Inhalt.
                foreach (var gruppe in liste.Einträge.GroupBy(
                             e => Relativ(e) ?? string.Empty, StringComparer.OrdinalIgnoreCase))
                {
                    if (vorhanden.Contains(gruppe.Key) && gruppe.Count() == 1)
                    {
                        _nachPfad[Anfang + gruppe.Key] = gruppe.First();
                        NimmFreienNamen(Path.GetFileName(gruppe.Key));
                    }
                    else
                    {
                        OffeneEinträge.AddRange(gruppe);
                    }
                }

                HatBezug = _nachPfad.Count > 0 || OffeneEinträge.Any(e => _freieNamen.ContainsKey(e.Name));
            }

            internal bool Umfasst(Datei datei)
                => datei.Pfad.StartsWith(Anfang, StringComparison.OrdinalIgnoreCase);

            internal bool GiltFür(Datei datei)
                => Umfasst(datei) && !(Liste.NurDieserOrdner && datei.Pfad.IndexOf('\\', Anfang.Length) >= 0);

            internal PrüfsummenListe.Eintrag? EintragZu(Datei datei) => _nachPfad.GetValueOrDefault(datei.Pfad);

            internal string? ErwarteterPfad(PrüfsummenListe.Eintrag eintrag)
                => Relativ(eintrag) is { } rel ? Anfang + rel : null;

            internal bool NimmFreienNamen(string name)
            {
                if (_freieNamen.GetValueOrDefault(name) <= 0)
                    return false;

                _freieNamen[name]--;
                return true;
            }

            /// <summary>Pfad unterhalb des Ordners; null, wenn der Eintrag zu einem anderen gehört.</summary>
            private string? Relativ(PrüfsummenListe.Eintrag eintrag)
            {
                if (_wurzel.Length == 0)
                    return Path.IsPathRooted(eintrag.Pfad) ? null : eintrag.Pfad;

                return eintrag.Pfad.StartsWith(_wurzel + "\\", StringComparison.OrdinalIgnoreCase)
                    ? eintrag.Pfad[(_wurzel.Length + 1)..]
                    : null;
            }

            private static string FindeWurzel(PrüfsummenListe liste, HashSet<string> vorhanden)
            {
                string vorgabe = (liste.Ordner ?? GemeinsamerOrdner(liste.Einträge)).TrimEnd('\\');
                var treffer = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

                foreach (var eintrag in liste.Einträge)
                {
                    string pfad = eintrag.Pfad;

                    if (vorhanden.Contains(pfad))
                        treffer[string.Empty] = treffer.GetValueOrDefault(string.Empty) + 1;

                    for (int i = pfad.IndexOf('\\'); i >= 0; i = pfad.IndexOf('\\', i + 1))
                    {
                        if (vorhanden.Contains(pfad[(i + 1)..]))
                            treffer[pfad[..i]] = treffer.GetValueOrDefault(pfad[..i]) + 1;
                    }
                }

                return treffer
                    .OrderByDescending(t => t.Value)
                    .ThenByDescending(t => t.Key.Equals(vorgabe, StringComparison.OrdinalIgnoreCase))
                    .ThenBy(t => t.Key.Length)
                    .Select(t => t.Key)
                    .FirstOrDefault() ?? vorgabe;
            }

            private static string GemeinsamerOrdner(List<PrüfsummenListe.Eintrag> einträge)
            {
                string gemeinsam = Path.GetDirectoryName(einträge[0].Pfad) ?? string.Empty;

                foreach (var eintrag in einträge)
                {
                    while (gemeinsam.Length > 0
                           && !eintrag.Pfad.StartsWith(
                               gemeinsam.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                    {
                        gemeinsam = Path.GetDirectoryName(gemeinsam) ?? string.Empty;
                    }
                }

                return gemeinsam;
            }
        }

        #endregion
    }
}
