using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Lokale Kopie eines Handy-Ordners, damit die Dublettensuche ihn wie einen
    /// gewöhnlichen Ordner behandeln kann.
    ///
    /// <b>Warum ein Spiegel statt eines direkten Zugriffs:</b> Die ganze Dublettensuche —
    /// Auflisten, Grössen, Hashen, Byte-Vergleich, Vorschau, Explorer-Sprung — arbeitet
    /// mit Dateisystempfaden. Ein Handy hat keine (siehe <see cref="HandyZugriff"/>).
    /// Lesen muss die Suche jede Datei ohnehin einmal ganz; liegt sie danach lokal,
    /// läuft alles Weitere unverändert und ohne zweiten Weg über USB.
    ///
    /// <b>Löschen</b> geht auf das Handy (<see cref="LöschSitzung"/>): Dort ist die Datei
    /// sofort und endgültig weg, ein MTP-Gerät hat keinen Papierkorb. Die Spiegelkopie
    /// wandert danach in den Windows-Papierkorb — sie ist der Weg zurück.
    ///
    /// Der Spiegel liegt im Datenordner der Anwendung unter „Handyspiegel", im Aufbau des
    /// Explorer-Pfads: „Dieser PC\Mein Handy\Interner gemeinsamer Speicher\Pictures"
    /// wird zu „Handyspiegel\Mein Handy\Interner gemeinsamer Speicher\Pictures".
    /// Wohin der Spiegel auf dem Gerät zeigt, steht in einer Beschreibung unter
    /// „Handyspiegel\.spiegel" — bewusst nicht im Spiegelordner selbst, sonst zählte
    /// sie dort als übrig gebliebene Datei.
    /// </summary>
    internal static class HandySpiegel
    {
        /// <summary>Oberster Ordner aller Spiegel.</summary>
        internal static string Wurzel { get; } = Datenordner.Ordner("Handyspiegel");

        private static string BeschreibungsOrdner => Path.Combine(Wurzel, ".spiegel");

        /// <summary>
        /// Zeitabweichung, die beim Vergleich Handy ↔ Kopie noch als gleich gilt.
        /// Die Shell liefert das Datum des Geräts auf die Sekunde.
        /// </summary>
        private static readonly TimeSpan DatumsSpiel = TimeSpan.FromSeconds(2);

        /// <summary>Wohin ein Spiegel auf dem Gerät zeigt.</summary>
        internal sealed class Beschreibung
        {
            public string Anker { get; set; } = string.Empty;
            public string[] Segmente { get; set; } = Array.Empty<string>();
            public string Anzeige { get; set; } = string.Empty;
        }

        #region Einrichten und Erkennen

        /// <summary>
        /// Legt den Spiegelordner zu einer Ordnerwahl an und liefert seinen Pfad.
        /// Ein schon vorhandener Spiegel desselben Ordners wird weiterbenutzt — beim
        /// Abgleich kommen dann nur neue oder geänderte Dateien über USB.
        /// </summary>
        internal static string Einrichten(HandyZugriff.OrdnerWahl wahl)
        {
            string ordner = SpiegelPfad(wahl.Anzeige);
            Directory.CreateDirectory(ordner);
            Directory.CreateDirectory(BeschreibungsOrdner);

            var beschreibung = new Beschreibung
            {
                Anker = wahl.Anker,
                Segmente = wahl.Segmente,
                Anzeige = wahl.Anzeige
            };

            File.WriteAllText(BeschreibungsDatei(ordner),
                JsonSerializer.Serialize(beschreibung, new JsonSerializerOptions { WriteIndented = true }));

            return ordner;
        }

        /// <summary>
        /// True, wenn <paramref name="ordner"/> ein Handy-Spiegel ist. Der Vergleich
        /// mit <see cref="Wurzel"/> kommt zuerst und kostet keinen Plattenzugriff —
        /// das Pfadfeld meldet jedes getippte Zeichen.
        /// </summary>
        internal static bool IstSpiegel(string? ordner) => LiesBeschreibung(ordner) is not null;

        internal static Beschreibung? LiesBeschreibung(string? ordner)
        {
            if (string.IsNullOrWhiteSpace(ordner) || !LiegtUnterWurzel(ordner))
                return null;

            try
            {
                string datei = BeschreibungsDatei(ordner);
                return File.Exists(datei)
                    ? JsonSerializer.Deserialize<Beschreibung>(File.ReadAllText(datei))
                    : null;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Ordner einer Spiegeldatei so, wie er auf dem Handy heisst
        /// („Dieser PC\Mein Handy\…\Screenshots"), sonst null. Reine Textarbeit,
        /// ohne Plattenzugriff — läuft für jede Zeile der Trefferliste.
        /// </summary>
        internal static string? AnzeigeOrdner(string? datei)
        {
            if (string.IsNullOrEmpty(datei) || !LiegtUnterWurzel(datei))
                return null;

            string? ordner = Path.GetDirectoryName(datei);
            if (ordner is null || ordner.Length <= Wurzel.Length)
                return null;

            return "Dieser PC" + ordner.Substring(Wurzel.Length);
        }

        private static bool LiegtUnterWurzel(string pfad)
        {
            try
            {
                string voll = Path.GetFullPath(pfad);
                return voll.StartsWith(Wurzel + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// Spiegelpfad aus dem Explorer-Pfad. Die erste Stufe („Dieser PC") fällt weg;
        /// Zeichen, die Windows in Ordnernamen nicht erlaubt, werden zu „_".
        /// </summary>
        private static string SpiegelPfad(string anzeige)
        {
            var stufen = anzeige.Split('\\', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (stufen.Count > 1)
                stufen.RemoveAt(0);

            var verboten = Path.GetInvalidFileNameChars();
            var sauber = stufen.Select(s =>
            {
                var zeichen = s.Select(c => verboten.Contains(c) ? '_' : c).ToArray();
                string name = new string(zeichen).Trim().TrimEnd('.');
                return name.Length == 0 ? "_" : name;
            });

            return Path.Combine(new[] { Wurzel }.Concat(sauber).ToArray());
        }

        private static string BeschreibungsDatei(string spiegelOrdner)
        {
            string schlüssel = Path.GetFullPath(spiegelOrdner).TrimEnd(Path.DirectorySeparatorChar).ToLowerInvariant();
            string name = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(schlüssel)))[..20];
            return Path.Combine(BeschreibungsOrdner, name + ".json");
        }

        #endregion

        #region Speicherplatz

        /// <summary>Was alle Handykopien zusammen belegen und was daneben noch frei ist.</summary>
        /// <param name="FreiBytes">Freier Platz auf dem Laufwerk der Kopien, -1 wenn nicht feststellbar.</param>
        internal readonly record struct Platzbedarf(long Bytes, int Dateien, long FreiBytes);

        /// <summary>Laufwerk der Kopien, wie der Explorer es nennt („C:").</summary>
        internal static string Laufwerk => Path.GetPathRoot(Wurzel)?.TrimEnd('\\') ?? string.Empty;

        /// <summary>
        /// Bleibt beim Kopieren mindestens frei. Auf dem Systemlaufwerk braucht Windows
        /// selbst Platz, etwa für die Auslagerungsdatei.
        /// </summary>
        private const long PlatzReserve = 1024L * 1024 * 1024;

        /// <summary>Misst alle Spiegel zusammen. Geht den ganzen Ordner durch, gehört also in den Hintergrund.</summary>
        internal static Platzbedarf MissPlatz()
        {
            long bytes = 0;
            int dateien = 0;

            try
            {
                var optionen = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    IgnoreInaccessible = true,
                    AttributesToSkip = 0
                };

                foreach (var datei in new DirectoryInfo(Wurzel).EnumerateFiles("*", optionen))
                {
                    if (datei.FullName.StartsWith(BeschreibungsOrdner, StringComparison.OrdinalIgnoreCase))
                        continue;

                    bytes += datei.Length;
                    dateien++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Noch kein Spiegel, oder er wird gerade gelöscht: Es gilt, was bis hierher gezählt ist.
            }

            return new Platzbedarf(bytes, dateien, FreierPlatz());
        }

        private static long FreierPlatz()
        {
            try { return new DriveInfo(Path.GetPathRoot(Wurzel)!).AvailableFreeSpace; }
            catch { return -1; }   // Netzpfad oder Laufwerk nicht bereit
        }

        #endregion

        #region Abgleich

        /// <summary>Zwischenstand eines Abgleichs.</summary>
        /// <param name="Promille">Anteil der kopierten Bytes, null solange der Umfang nicht feststeht.</param>
        /// <param name="Kopiert">Fertig kopierte Dateien.</param>
        /// <param name="ZuKopieren">Dateien, die in diesem Lauf kopiert werden.</param>
        /// <param name="Text">Was gerade geschieht, mit Stückzahl und Menge.</param>
        /// <param name="Grund">Warum kopiert wird, leer solange noch gelistet wird.</param>
        /// <param name="Bytes">Bisher kopierte Bytes.</param>
        /// <param name="MbProSekunde">Rate der letzten Sekunden, null in der ersten Sekunde.</param>
        internal readonly record struct AbgleichStand(
            int? Promille, int Kopiert, int ZuKopieren, string Text, string Grund,
            long Bytes = 0, double? MbProSekunde = null);

        /// <summary>Kleinster Abstand zwischen zwei Meldungen innerhalb einer Datei.</summary>
        private const int MeldeAbstandMs = 150;

        /// <summary>
        /// Bringt den Spiegel auf den Stand des Handys: Neue und geänderte Dateien
        /// kommen über USB, Kopien von Dateien, die auf dem Handy nicht mehr liegen,
        /// wandern in den Papierkorb.
        ///
        /// Abgeglichen wird nur, was die Suche danach auch ansieht (Unterordner und
        /// Dateitypen wie eingestellt) — sonst kopierte ein Handy-Ordner mit Videos
        /// Gigabytes, die keiner vergleicht.
        /// </summary>
        /// <exception cref="HandyNichtErreichbarException">Handy abgezogen, gesperrt oder nicht auf Dateiübertragung.</exception>
        internal static async Task<(int Kopiert, int Gesamt)> AbgleichenAsync(
            string spiegelOrdner, bool mitUnterordnern, bool alleDateitypen,
            IProgress<AbgleichStand>? fortschritt, CancellationToken token)
        {
            var beschreibung = LiesBeschreibung(spiegelOrdner)
                               ?? throw new InvalidOperationException("Kein Handy-Spiegel: " + spiegelOrdner);

            using var sitzung = new HandyZugriff.Sitzung(beschreibung.Anker, beschreibung.Segmente);

            void MeldeListe(string text) => fortschritt?.Report(new AbgleichStand(null, 0, 0, text, string.Empty));

            MeldeListe("Handy wird gelesen …");

            var aufGerät = await sitzung.ListeDateienAsync(
                mitUnterordnern,
                n => { if (n % 50 == 0) MeldeListe($"Handy wird gelesen … {n} Dateien"); },
                token);

            if (aufGerät is null)
                throw new HandyNichtErreichbarException(beschreibung.Anzeige);

            if (!alleDateitypen)
                aufGerät = aufGerät.Where(d => IstBild(d.RelativerPfad)).ToList();

            // Was kopiert werden muss: fehlt im Spiegel oder weicht ab. Im Hintergrund,
            // weil jede Datei dafür auf der Platte nachgesehen wird.
            var (fehlend, grund) = await Task.Run(() =>
            {
                var liste = aufGerät
                    .Where(d => !StimmtÜberein(Path.Combine(spiegelOrdner, d.RelativerPfad), d.Grösse, d.GeändertUtc))
                    .ToList();
                return (liste, KopierGrund(spiegelOrdner, liste));
            }, token);

            long gesamtBytes = fehlend.Sum(d => Math.Max(0, d.Grösse));

            // Vorher statt mittendrin: Sonst bräche das Kopieren erst ab, wenn die Platte voll ist.
            long frei = FreierPlatz();
            if (frei >= 0 && gesamtBytes > 0 && gesamtBytes > frei - PlatzReserve)
                throw new HandyKopiePasstNichtException(Laufwerk, Menge(gesamtBytes), Menge(frei));

            long bytesBisher = 0;
            int kopiert = 0;

            // Gemeldet wird nach Bytes und auch innerhalb einer Datei: Nach Stückzahl
            // stünden Balken und Text bei einer grossen Datei still, obwohl kopiert wird.
            //
            // Die Rate gilt für ein gleitendes Fenster wie bei der Suche, damit ein
            // Einbruch sichtbar wird. Gemeldet wird aus drei Fäden (Kopierfaden,
            // Taktgeber, Aufrufer), deshalb die Sperre um Zähler und Fenster.
            var sperre = new object();
            var rateFenster = new Queue<(long Ms, long Bytes)>();
            var kopierUhr = Stopwatch.StartNew();
            long letzteMeldungMs = 0;

            void MeldeKopieren(long neueBytes = 0, bool dateiFertig = false, bool gedrosselt = false)
            {
                lock (sperre)
                {
                    bytesBisher += neueBytes;
                    if (dateiFertig)
                        kopiert++;

                    long jetzt = kopierUhr.ElapsedMilliseconds;
                    if (gedrosselt && jetzt - letzteMeldungMs < MeldeAbstandMs)
                        return;

                    letzteMeldungMs = jetzt;

                    rateFenster.Enqueue((jetzt, bytesBisher));
                    while (jetzt - rateFenster.Peek().Ms > ByteDublettenService.RateFensterMs)
                        rateFenster.Dequeue();

                    // Unter einer Sekunde Messzeit ist die Rate reines Rauschen.
                    var (fensterMs, fensterBytes) = rateFenster.Peek();
                    double? rate = jetzt - fensterMs >= 1000
                        ? (bytesBisher - fensterBytes) / 1024.0 / 1024.0 / ((jetzt - fensterMs) / 1000.0)
                        : null;

                    int promille = gesamtBytes > 0
                        ? (int)Math.Min(1000, bytesBisher * 1000 / gesamtBytes)
                        : kopiert * 1000 / fehlend.Count;

                    fortschritt?.Report(new AbgleichStand(promille, kopiert, fehlend.Count,
                        $"Vom Handy kopieren … {kopiert} / {fehlend.Count} · {Menge(bytesBisher)} von {Menge(gesamtBytes)}"
                        + (rate is double wert ? $" · {wert:0} MB/s" : string.Empty),
                        grund, bytesBisher, rate));
                }
            }

            if (fehlend.Count > 0)
            {
                MeldeKopieren();

                // Stockt das Kabel oder das Handy, kommen keine Bytes und damit keine
                // Meldungen — ohne den Takt bliebe die letzte Rate stehen, statt zu fallen.
                using var takt = new ByteDublettenService.Taktgeber(() => MeldeKopieren(), 1000);

                foreach (var datei in fehlend)
                {
                    token.ThrowIfCancellationRequested();

                    await sitzung.KopiereAsync(
                        datei.RelativerPfad,
                        Path.Combine(spiegelOrdner, datei.RelativerPfad),
                        datei.GeändertUtc,
                        gelesen => MeldeKopieren(gelesen, gedrosselt: true),
                        token);

                    MeldeKopieren(dateiFertig: true);
                }
            }

            // Kopien, deren Original auf dem Handy fehlt (dort gelöscht oder verschoben):
            // in den Papierkorb statt endgültig weg — es könnte die letzte Kopie sein.
            var aufGerätPfade = new HashSet<string>(aufGerät.Select(d => d.RelativerPfad), StringComparer.OrdinalIgnoreCase);
            await Task.Run(() => RäumeVerwaisteKopien(spiegelOrdner, aufGerätPfade, mitUnterordnern, alleDateitypen), token);

            return (kopiert, aufGerät.Count);
        }

        /// <summary>
        /// Warum kopiert wird, nach Bildern und anderen Dateien getrennt: Nach dem
        /// Einschalten von „Alle Dateitypen“ sieht man so, dass nicht die schon
        /// vorhandenen Bilder noch einmal geholt werden.
        /// </summary>
        private static string KopierGrund(string spiegelOrdner, List<HandyZugriff.GeräteDatei> fehlend)
        {
            int bilder = 0, andere = 0, geändert = 0;

            foreach (var datei in fehlend)
            {
                if (File.Exists(Path.Combine(spiegelOrdner, datei.RelativerPfad)))
                    geändert++;
                else if (IstBild(datei.RelativerPfad))
                    bilder++;
                else
                    andere++;
            }

            var neu = new List<string>();
            if (bilder > 0)
                neu.Add(bilder == 1 ? "1 Bild" : $"{bilder} Bilder");
            if (andere > 0)
                neu.Add(andere == 1 ? "1 andere Datei" : $"{andere} andere Dateien");

            var gründe = new List<string>();
            if (neu.Count > 0)
                gründe.Add("noch nicht auf dem PC: " + string.Join(", ", neu));
            if (geändert > 0)
                gründe.Add($"auf dem Handy geändert: {geändert}");

            return string.Join("; ", gründe);
        }

        private static void RäumeVerwaisteKopien(
            string spiegelOrdner, HashSet<string> aufGerät, bool mitUnterordnern, bool alleDateitypen)
        {
            var optionen = new EnumerationOptions
            {
                RecurseSubdirectories = mitUnterordnern,
                IgnoreInaccessible = true,
                AttributesToSkip = 0
            };

            foreach (string datei in Directory.EnumerateFiles(spiegelOrdner, "*", optionen).ToList())
            {
                // Reste eines abgebrochenen Kopierens: nur Bruchstücke, endgültig weg.
                if (datei.EndsWith(".teil", StringComparison.OrdinalIgnoreCase))
                {
                    try { File.Delete(datei); } catch { /* nächster Abgleich */ }
                    continue;
                }

                if (!alleDateitypen && !IstBild(datei))
                    continue;

                string relativ = Path.GetRelativePath(spiegelOrdner, datei);
                if (aufGerät.Contains(relativ))
                    continue;

                try { Papierkorb.Wegräumen(datei, endgültigErlaubt: false); }
                catch { /* bleibt liegen; lieber eine Kopie zu viel als eine verloren */ }
            }
        }

        private static bool StimmtÜberein(string lokal, long grösse, DateTime geändertUtc)
        {
            var info = new FileInfo(lokal);
            if (!info.Exists || info.Length != grösse)
                return false;

            return geändertUtc == DateTime.MinValue
                   || (info.LastWriteTimeUtc - geändertUtc).Duration() <= DatumsSpiel;
        }

        private static bool IstBild(string pfad)
            => ByteDublettenService.Bildendungen.Contains(Path.GetExtension(pfad).ToLowerInvariant());

        private static string Menge(long bytes) => bytes >= 1024L * 1024 * 1024
            ? $"{bytes / 1024.0 / 1024.0 / 1024.0:0.00} GB"
            : $"{bytes / 1024.0 / 1024.0:0.0} MB";

        #endregion

        #region Löschen

        /// <summary>
        /// Ein Löschlauf auf dem Handy. Listet beim Öffnen den Ordner einmal auf und
        /// löscht dann Datei für Datei — jede nur, wenn sie auf dem Handy noch genau
        /// so gross und so alt ist wie ihre Spiegelkopie. Verglichen wurde ja die
        /// Kopie; hat sich das Original seither geändert, gilt der Vergleich nicht.
        /// </summary>
        internal sealed class LöschSitzung : IDisposable
        {
            private readonly HandyZugriff.Sitzung _sitzung;
            private readonly string _spiegelOrdner;
            private readonly Dictionary<string, HandyZugriff.GeräteDatei> _aufGerät;

            private LöschSitzung(HandyZugriff.Sitzung sitzung, string spiegelOrdner,
                                 Dictionary<string, HandyZugriff.GeräteDatei> aufGerät)
            {
                _sitzung = sitzung;
                _spiegelOrdner = spiegelOrdner;
                _aufGerät = aufGerät;
            }

            /// <exception cref="HandyNichtErreichbarException">Handy abgezogen, gesperrt oder nicht auf Dateiübertragung.</exception>
            internal static async Task<LöschSitzung> ÖffnenAsync(string spiegelOrdner, CancellationToken token)
            {
                var beschreibung = LiesBeschreibung(spiegelOrdner)
                                   ?? throw new InvalidOperationException("Kein Handy-Spiegel: " + spiegelOrdner);

                var sitzung = new HandyZugriff.Sitzung(beschreibung.Anker, beschreibung.Segmente);
                try
                {
                    var liste = await sitzung.ListeDateienAsync(mitUnterordnern: true, null, token)
                                ?? throw new HandyNichtErreichbarException(beschreibung.Anzeige);

                    return new LöschSitzung(sitzung, spiegelOrdner,
                        liste.ToDictionary(d => d.RelativerPfad, StringComparer.OrdinalIgnoreCase));
                }
                catch
                {
                    sitzung.Dispose();
                    throw;
                }
            }

            /// <summary>
            /// Löscht das Original einer Spiegeldatei auf dem Handy und legt danach die
            /// Kopie in den Papierkorb.
            /// </summary>
            /// <exception cref="IOException">Original fehlt oder weicht von der Kopie ab; nichts wurde gelöscht.</exception>
            internal async Task LöscheAsync(string spiegelDatei)
            {
                string relativ = Path.GetRelativePath(_spiegelOrdner, spiegelDatei);

                if (!_aufGerät.TryGetValue(relativ, out var original))
                    throw new FileNotFoundException("Die Datei liegt nicht mehr auf dem Handy.", spiegelDatei);

                if (!StimmtÜberein(spiegelDatei, original.Grösse, original.GeändertUtc))
                    throw new IOException("Die Datei auf dem Handy hat sich seit dem Kopieren geändert.");

                await _sitzung.LöscheEndgültigAsync(relativ);
                _aufGerät.Remove(relativ);

                // Das Original ist weg — ab hier zählt die Datei als gelöscht. Passt die
                // Kopie nicht in den Papierkorb, bleibt sie liegen; der nächste Abgleich
                // versucht es erneut.
                await Task.Run(() =>
                {
                    try { Papierkorb.Wegräumen(spiegelDatei, endgültigErlaubt: false); }
                    catch { /* siehe oben */ }
                });
            }

            public void Dispose() => _sitzung.Dispose();
        }

        #endregion
    }

    /// <summary>Für die Kopien ist auf dem PC zu wenig Platz; geprüft vor der ersten Datei.</summary>
    internal sealed class HandyKopiePasstNichtException : IOException
    {
        public HandyKopiePasstNichtException(string laufwerk, string nötig, string frei)
            : base($"Zu wenig Platz auf {laufwerk} — vom Handy fehlen noch {nötig}, frei sind {frei}. "
                   + "Es wurde nichts kopiert. Platz schaffen oder einen kleineren Handy-Ordner wählen.")
        {
        }
    }

    /// <summary>Das Handy ist nicht erreichbar; die Meldung nennt die üblichen Gründe.</summary>
    internal sealed class HandyNichtErreichbarException : IOException
    {
        public HandyNichtErreichbarException(string anzeige)
            : base($"Handy nicht erreichbar: {anzeige}. Ist es per USB angeschlossen, entsperrt "
                   + "und am Handy auf „Dateiübertragung“ gestellt?")
        {
        }
    }
}
