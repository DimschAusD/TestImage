using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Sucht byte-identische Dateien zwischen dem Dubletten-Ordner (dort wird gelöscht)
    /// und beliebig vielen Referenzordnern (die bleiben unangetastet).
    ///
    /// Denkweise wie im Zwei-Fenster-Dateimanager: eine Seite ist der Bestand, die
    /// andere kommt weg. Der Dubletten-Ordner ist die Seite, die weg kann.
    ///
    /// Ablauf in zwei Stufen, damit kein n²-Byte-Vergleich nötig ist:
    /// 1. Nach Dateigrösse gruppieren — nur Grössen, die auf beiden Seiten vorkommen.
    /// 2. Für die verbliebenen Kandidaten SHA-256 berechnen (parallel). Gleiche Grösse
    ///    und gleicher Hash heissen gleicher Inhalt — ein Byte-Vergleich hinterher würde
    ///    beide Dateien ein zweites Mal lesen, nur um eine Kollision auszuschliessen,
    ///    die es praktisch nicht gibt.
    ///
    /// Ausnahme von Stufe 2: Gibt es zu einer Dateigrösse genau eine Referenzdatei,
    /// werden die beiden Dateien direkt byteweise verglichen, statt sie zu hashen.
    /// Gelesen wird dabei gleich viel, aber der Vergleich bricht an der ersten
    /// abweichenden Stelle ab.
    /// </summary>
    internal static class ByteDublettenService
    {
        /// <summary>
        /// Was ein Suchlauf über sein eigenes Lesen berichtet: fertiger Satz für die
        /// Statuszeile, dazu die Einzelwerte für den Fall, dass sie jemand anders braucht.
        /// </summary>
        internal sealed class Leseprotokoll
        {
            /// <summary>Tatsächlich von den Datenträgern geholte Bytes.</summary>
            internal long GelesenBytes { get; set; }

            /// <summary>Dauer der Lesephase.</summary>
            internal TimeSpan Dauer { get; set; }

            /// <summary>
            /// Mittlere Rate der Lesephase — null, wenn nichts gelesen wurde oder sie unter
            /// einer Sekunde dauerte: Dann wäre die Zahl reines Rauschen.
            /// </summary>
            internal double? MbProSekunde => GelesenBytes <= 0 || Dauer.TotalSeconds < 1
                ? null
                : GelesenBytes / 1024.0 / 1024.0 / Dauer.TotalSeconds;

            /// <summary>Fertiger Zusatz für die Statuszeile — leer bei zu kurzen Läufen.</summary>
            internal string Text { get; set; } = string.Empty;

            /// <summary>
            /// Die ausführliche Fassung für den ToolTip: Leseplan mit Begründung, welcher
            /// Vergleichsweg getragen hat, Menge und Rate. Leer bei zu kurzen Läufen.
            /// </summary>
            internal string Auskunft { get; set; } = string.Empty;

            /// <summary>
            /// Dateien im Dubletten-Ordner, die in den eingestellten Umfang fielen — die
            /// linke Seite des Vergleichs.
            ///
            /// Zusammen mit <see cref="ReferenzDateien"/> die Grundlage für die Aussage,
            /// ob zwei Ordner deckungsgleich sind: Die Trefferzahl allein sagt nur, wie
            /// viel von der linken Seite drüben liegt, nicht ob drüben mehr liegt.
            /// </summary>
            internal int KandidatenDateien { get; set; }

            /// <summary>
            /// Dateien im Referenzbestand, die für den Vergleich in Frage kamen — ohne
            /// alles, was unterhalb des Dubletten-Ordners liegt, und ohne Doppelungen.
            /// </summary>
            internal int ReferenzDateien { get; set; }

            /// <summary>
            /// Die Dateien hinter <see cref="KandidatenDateien"/> — für die Übersicht, die
            /// auch zeigt, was hier ohne Gegenstück liegt. Gesammelt wurden sie ohnehin.
            /// </summary>
            internal IReadOnlyList<string> AlleKandidaten { get; set; } = Array.Empty<string>();

            /// <summary>
            /// Dateien, zu denen im Bestand eine gleichnamige, gleich grosse mit anderem
            /// Inhalt liegt. Keine Dubletten und deshalb nicht unter den Treffern.
            /// </summary>
            internal IReadOnlyList<ByteDublettenTreffer> Abweichende { get; set; } = Array.Empty<ByteDublettenTreffer>();

            /// <summary>Die Dateien hinter <see cref="ReferenzDateien"/> — für die Lücken der Übersicht.</summary>
            internal IReadOnlyList<string> AlleReferenzen { get; set; } = Array.Empty<string>();
        }

        /// <summary>
        /// Was ohne „alle Dateitypen" als Bild zählt. Internal, weil der Handy-Spiegel
        /// (<see cref="HandySpiegel"/>) nach derselben Liste kopiert — sonst holte er
        /// Videos vom Handy, die die Suche danach gar nicht ansieht.
        /// </summary>
        internal static readonly string[] Bildendungen =
            { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" };

        /// <summary>
        /// Lesepuffer je Datei – zugleich die Schrittweite der Fortschrittsmeldung.
        ///
        /// 4 MB statt 1 MB wegen der Netzlaufwerke: Über SMB kostet jeder Leseauftrag
        /// eine Umlaufzeit, und bei einer 1,5-GB-Videodatei sind das mit 1-MB-Blöcken
        /// 1500 Umläufe statt 375. Für kleine Dateien ändert sich nichts – der Puffer
        /// wird nur so weit gefüllt, wie die Datei reicht.
        /// </summary>
        private const int LeseBlock = 4 * 1024 * 1024;

        /// <summary>
        /// Untergrenze für den Lesepuffer. Kleine Dateien bekommen keinen 4-MB-Puffer:
        /// Der Vorrat hält geliehene Puffer bis zum Ende des Laufs, und bei einem Leser
        /// je Kern (im Byte-Vergleich zwei Puffer je Leser) blieben sonst auf einem
        /// 16-Kern-Rechner über 100 MB belegt, nur um lauter 30-KB-Bilder zu lesen.
        /// </summary>
        private const int KleinsterBlock = 64 * 1024;

        /// <summary>
        /// Lesepuffer passend zur Datei: so gross wie nötig, höchstens <see cref="LeseBlock"/>.
        /// Eine 1,5-GB-Videodatei bekommt die vollen 4 MB, ein Vorschaubild 64 KB.
        /// </summary>
        /// <summary>
        /// Lesepuffer für den Direktvergleich auf einer drehenden Platte. Dort laufen
        /// zwei Ströme gleichzeitig — Referenz und Kandidat —, und der eine Lesekopf muss
        /// zwischen ihnen hin und her.
        ///
        /// Mit 4-MB-Blöcken kostet ein solcher Sprung (Positionieren plus eine halbe
        /// Umdrehung, zusammen um die 10 ms) rund ein Viertel der Zeit, die der Block
        /// selbst zum Übertragen braucht. Der Sprung bleibt gleich teuer, wenn der Block
        /// wächst: Bei 16 MB fällt er kaum noch ins Gewicht.
        /// </summary>
        private const int GrosserLeseBlock = 16 * 1024 * 1024;

        private static int BlockGroesse(long dateiGroesse, bool grosseBloecke = false)
            => (int)Math.Clamp(
                dateiGroesse, KleinsterBlock, grosseBloecke ? GrosserLeseBlock : LeseBlock);

        private const string GrundNetz = "Netzfreigabe";

        /// <summary>
        /// Gleichzeitige Leser auf Netzlaufwerken. Mehr bremsen dort, statt zu nützen:
        /// Die Bandbreite der Freigabe teilt sich auf alle Ströme auf, und die
        /// Gegenstelle beginnt bei vielen parallelen Grossleseaufträgen zu drosseln.
        /// </summary>
        private const int NetzParallel = 4;

        /// <summary>
        /// Gleichzeitige Leser auf einer drehenden Platte voller kleiner Dateien. Hier
        /// entscheidet nicht die Übertragungsrate, sondern wie oft der Kopf positioniert;
        /// mit mehreren offenen Aufträgen kann die Platte selbst sie in eine günstige
        /// Reihenfolge bringen (NCQ). Bei grossen Dateien nützt das nichts mehr.
        /// </summary>
        private const int PlatteKleinParallel = 4;

        /// <summary>
        /// Ab dieser Grösse zählt eine Datei als gross: Ihr Lesen dauert lang genug, dass
        /// Suchzeiten nicht mehr ins Gewicht fallen — und lang genug, dass jeder weitere
        /// Leser auf derselben Platte nur noch stört.
        /// </summary>
        private const long GrosseDatei = 32L * 1024 * 1024;

        /// <summary>
        /// Mindestanteil, den eine Datei am Fortschritt hat. Öffnen, Suchen und Schliessen
        /// kosten auch bei einer 2-KB-Datei Zeit; ohne diesen Sockel bewegten tausend
        /// winzige Dateien den Balken kaum.
        /// </summary>
        private const long MindestGewicht = 64 * 1024;

        /// <summary>Kleinster Abstand zwischen zwei Fortschrittsmeldungen.</summary>
        private const int MeldeAbstandMs = 120;

        /// <summary>Über so viele Millisekunden wird die laufend angezeigte Leserate
        /// gemittelt — lang genug gegen das Zittern, kurz genug für einen Einbruch.</summary>
        internal const int RateFensterMs = 3000;

        /// <summary>Anteil einer Datei am Gesamtfortschritt (Bytes, mindestens der Sockel).</summary>
        private static long Gewicht(long groesse) => Math.Max(groesse, MindestGewicht);

        /// <summary>
        /// Wie viele Dateien gleichzeitig gelesen werden — und wie gross die Blöcke dabei
        /// sein sollen.
        ///
        /// Bis hierher galt „ein Leser je Prozessorkern", sofern nichts im Netz lag. Das
        /// ist die falsche Grösse: Gelesen wird nicht mit dem Prozessor, sondern mit dem,
        /// was unter dem Ordner liegt.
        ///
        /// <list type="bullet">
        /// <item><b>Netzfreigabe</b> – die Leitung teilt sich auf alle Ströme auf, und die
        /// Gegenstelle drosselt bei zu vielen. Bleibt bei <see cref="NetzParallel"/>.</item>
        /// <item><b>Drehende Platte, grosse Dateien</b> – ein einziger Lesekopf. Acht
        /// gleichzeitige Videovergleiche sind sechzehn Ströme, zwischen denen er
        /// unablässig springt; er überträgt dadurch keinen Deut mehr, verliert aber die
        /// Sprünge. Genau ein Vergleich zur Zeit, dafür mit grossen Blöcken.</item>
        /// <item><b>Drehende Platte, kleine Dateien</b> – hier zählt die Zahl der
        /// Positionierungen, nicht die Datenmenge. Mehrere offene Aufträge lassen die
        /// Platte selbst günstig umsortieren: <see cref="PlatteKleinParallel"/>.</item>
        /// <item><b>SSD oder unbekannt</b> – kein Kopf, der springen könnte; Tiefe hilft.
        /// Es bleibt bei einem Leser je Kern.</item>
        /// </list>
        ///
        /// Die Dateigrösse ist dabei kein Ratewert: Grösse und Anzahl der Kandidaten
        /// stehen zu diesem Zeitpunkt bereits fest.
        /// </summary>
        /// <param name="dateien">Zahl der Kandidaten.</param>
        /// <param name="bytes">Datenmenge der Kandidaten.</param>
        private static (int Leser, bool GrosseBloecke, string Grund) BestimmeLeseplan(
            string dublettenOrdner, IReadOnlyList<string> referenzOrdner, int dateien, long bytes)
        {
            int kerne = Environment.ProcessorCount;

            // Liegt eine der beiden Seiten im Netz, gilt die kleinere Leserzahl für den
            // ganzen Lauf — die Netzseite ist ohnehin die Bremse.
            if (IstNetzpfad(dublettenOrdner) || referenzOrdner.Any(IstNetzpfad))
                return (Math.Min(NetzParallel, kerne), false, GrundNetz);

            bool drehendePlatte =
                Laufwerkskunde.BestimmeGeraet(dublettenOrdner) is { Bekannt: true, DrehendePlatte: true }
                || referenzOrdner.Any(o =>
                    Laufwerkskunde.BestimmeGeraet(o) is { Bekannt: true, DrehendePlatte: true });

            if (!drehendePlatte)
                return (kerne, false, "keine Suchzeiten (SSD oder unbekannt)");

            long schnitt = dateien > 0 ? bytes / dateien : 0;

            return schnitt >= GrosseDatei
                ? (1, true, "drehende Platte, grosse Dateien")
                : (Math.Min(PlatteKleinParallel, kerne), false, "drehende Platte, kleine Dateien");
        }

        /// <summary>
        /// Sucht im Dubletten-Ordner alle Dateien, die byte-identisch auch in einem
        /// der Referenzordner liegen.
        /// </summary>
        /// <param name="dublettenOrdner">Ordner, aus dem gelöscht werden darf.</param>
        /// <param name="referenzOrdner">Ordner, deren Dateien behalten werden.</param>
        /// <param name="mitUnterordnern">Unterordner ebenfalls durchsuchen.</param>
        /// <param name="alleDateitypen">False = nur Bilddateien, True = jede Datei.</param>
        /// <param name="nurGleicherName">
        /// True = eine Datei kommt nur für Referenzdateien <b>gleichen Namens</b> in Frage.
        /// Die Ordnernamen müssen dabei nicht übereinstimmen — verglichen wird allein der
        /// Dateiname. Das ist die Denkweise der Dateimanager-Dublettensuche und macht den
        /// Lauf drastisch schneller, weil pro Kandidat statt einer ganzen Grössengruppe
        /// meist nur noch ein einziges Gegenstück übrig bleibt.
        /// </param>
        /// <param name="tiefenpruefung">
        /// True (Vorgabe) = der Inhalt wird gelesen und geprüft.
        /// False = <b>allein der Dateiname entscheidet</b>, keine einzige Datei wird
        /// geöffnet. Das ist in Sekunden fertig, kann aber gleichnamige Dateien mit
        /// verschiedenem Inhalt zusammenbringen — die Grössen stehen deshalb in jedem
        /// Treffer nebeneinander.
        /// Nur zusammen mit <paramref name="nurGleicherName"/> sinnvoll; ohne Namensbezug
        /// wird die Tiefenprüfung erzwungen, sonst gälte jede Datei gleicher Grösse als
        /// Dublette.
        /// </param>
        /// <param name="fortschritt">
        /// Meldet (Erledigt, Gesamt, Statustext) — beide Zahlen in <b>Bytes</b>, nicht in
        /// Dateien. Solange der Umfang noch unbekannt ist (Dateien werden erfasst), wird
        /// Gesamt = 0 gemeldet.
        /// </param>
        /// <param name="nichtLesbarAusgabe">
        /// Wird mit den Dateien gefüllt, die wegen einer Sperre nicht geprüft werden
        /// konnten. Diese sind <b>nicht</b> als „kein Duplikat" zu verstehen — sie wurden
        /// gar nicht erst verglichen.
        /// </param>
        /// <param name="protokoll">
        /// Nimmt auf, was der Lauf über sein eigenes Lesen sagen kann. Nötig, weil die
        /// letzte Fortschrittsmeldung vom Aufrufer sofort durch seinen eigenen
        /// Ergebnistext ersetzt wird und dort sonst verloren ginge.
        /// </param>
        /// <param name="leserate">
        /// Die laufende Leserate in MB/s als Zahl, für den Verlauf in der Ansicht —
        /// dieselbe, die auch in der Fortschrittszeile steht.
        /// </param>
        internal static async Task<List<ByteDublettenTreffer>> FindeByteDublettenAsync(
            string dublettenOrdner,
            IReadOnlyList<string> referenzOrdner,
            bool mitUnterordnern,
            bool alleDateitypen,
            bool nurGleicherName,
            bool tiefenpruefung,
            IProgress<(long Erledigt, long Gesamt, string Text)>? fortschritt,
            CancellationToken token,
            List<string>? nichtLesbarAusgabe = null,
            Leseprotokoll? protokoll = null,
            IProgress<double>? leserate = null)
        {
            var treffer = new List<ByteDublettenTreffer>();

            if (string.IsNullOrWhiteSpace(dublettenOrdner) || !Directory.Exists(dublettenOrdner))
                return treffer;

            // Sicherheitsnetz gegen eine Einstellung, die alles gleicher Grösse zur
            // Dublette erklären würde. Die Oberfläche lässt diese Kombination gar nicht
            // erst zu; falls sie doch ankommt, wird geprüft statt geraten.
            if (!nurGleicherName)
                tiefenpruefung = true;

            var suchTiefe = mitUnterordnern ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            string was = alleDateitypen ? "Dateien" : "Bilder";

            fortschritt?.Report((0, 0, "Dateien werden erfasst …"));

            // Der Dubletten-Ordner ist die Löschseite und wird deshalb aus dem
            // Referenzbestand ausgeklammert — nicht umgekehrt.
            //
            // Wichtig für den häufigen Fall, dass der Dubletten-Ordner unterhalb eines
            // Referenzordners liegt (z. B. Referenz "C:\Lesen", Dubletten
            // "C:\Lesen\Alter_Desktop\..."). Würde man stattdessen alles unterhalb der
            // Referenzordner schützen, bliebe kein einziger Kandidat übrig. Und ohne
            // diese Ausklammerung fände sich jede Datei über den Referenzordner selbst
            // wieder und wäre ihr eigenes Duplikat.
            var dublettenWurzel = NormalisiereOrdner(dublettenOrdner);

            // --- Referenzdateien (werden behalten) ---
            var referenzDateien = new List<string>();

            foreach (var ordner in referenzOrdner)
            {
                token.ThrowIfCancellationRequested();

                if (string.IsNullOrWhiteSpace(ordner) || !Directory.Exists(ordner))
                    continue;

                var gefunden = await Task.Run(
                    () => SammleDateien(ordner, suchTiefe, alleDateitypen), token);

                referenzDateien.AddRange(
                    gefunden.Where(d => !LiegtUnterhalb(d, dublettenWurzel)));
            }

            referenzDateien = referenzDateien
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            // Vor allen Abkürzungen festhalten: Der Aufrufer braucht die Menge beider
            // Seiten auch dann, wenn der Lauf gleich hier endet.
            if (protokoll is not null)
            {
                protokoll.ReferenzDateien = referenzDateien.Count;
                protokoll.AlleReferenzen = referenzDateien;
            }

            if (referenzDateien.Count == 0)
            {
                fortschritt?.Report((0, 0,
                    $"Ausserhalb des Dubletten-Ordners wurden in den Referenzordnern keine {was} gefunden."));
                return treffer;
            }

            // --- Löschkandidaten: alles im Dubletten-Ordner ---
            var kandidatenDateien = (await Task.Run(
                    () => SammleDateien(dublettenOrdner, suchTiefe, alleDateitypen), token))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (protokoll is not null)
            {
                protokoll.KandidatenDateien = kandidatenDateien.Count;
                protokoll.AlleKandidaten = kandidatenDateien;
            }

            if (kandidatenDateien.Count == 0)
            {
                fortschritt?.Report((0, 0, $"Im Dubletten-Ordner wurden keine {was} gefunden."));
                return treffer;
            }

            // Ab hier heissen die Referenzdateien intern „basis" (Bestand) und die
            // Kandidaten sind die Löschseite.
            var basisDateien = referenzDateien;
            var vergleichsDateien = kandidatenDateien;

            // --- Sonderweg: nur Namen vergleichen, ohne den Inhalt zu lesen ---
            //
            // Hier wird keine einzige Datei geöffnet. Der ganze Lauf besteht aus dem
            // Auflisten der Ordner und einem Nachschlagen je Kandidat und ist deshalb
            // auch über ein Netzlaufwerk in Sekunden fertig.
            //
            // Die Dateigrösse geht bewusst NICHT in die Bedingung ein: Wer den Inhalt
            // ausdrücklich nicht prüfen lässt, will den reinen Namensabgleich, wie ihn
            // ein Dateimanager anbietet. Eine heimlich mitlaufende Grössenbedingung würde
            // genau die Fälle verschweigen, um die es dabei geht — dieselbe Datei in
            // anderer Auflösung, anderer Qualitätsstufe, anderem Bearbeitungsstand.
            // Damit man das sieht, wandert die Grösse beider Seiten in den Treffer.
            if (!tiefenpruefung)
            {
                return NurNamenVergleichen(basisDateien, vergleichsDateien, fortschritt, token);
            }

            // --- Stufe 1: nach Dateigrösse vorfiltern ---
            fortschritt?.Report((0, 0,
                nurGleicherName
                    ? "Namen und Dateigrössen werden verglichen …"
                    : "Dateigrössen werden verglichen …"));

            var basisNachSchluessel = await Task.Run(
                () => GruppiereNachSchluessel(basisDateien, nurGleicherName, token), token);

            var kandidaten = new List<(string Datei, Vergleichsschluessel Schluessel)>();
            foreach (var datei in vergleichsDateien)
            {
                token.ThrowIfCancellationRequested();

                long laenge;
                try { laenge = new FileInfo(datei).Length; }
                catch { continue; }

                // Länge 0 ist zugelassen: Zwei leere Dateien sind byte-identisch.
                // Für sie greift in Stufe 2 die zusätzliche Namensprüfung.
                var schluessel = Schluessel(datei, laenge, nurGleicherName);

                if (laenge >= 0 && basisNachSchluessel.ContainsKey(schluessel))
                    kandidaten.Add((datei, schluessel));
            }

            if (kandidaten.Count == 0)
            {
                fortschritt?.Report((0, 0, "Keine Duplikate gefunden."));
                return treffer;
            }

            // --- Abkürzung bei eindeutiger Gruppe ---
            //
            // Gibt es zu einem Vergleichsschlüssel genau eine Referenzdatei, bringt der
            // Umweg über den Hash nichts ein. Beide Wege lesen Referenz und Kandidat je
            // einmal — der direkte Vergleich bricht aber an der ersten abweichenden Stelle
            // ab, während der Hash beide Dateien in jedem Fall bis zum Ende durchrechnet.
            //
            // Das ist der Normalfall bei Videos: grosse Dateien mit je eigener,
            // unverwechselbarer Grösse. Passen zwei davon nicht zusammen, sind statt
            // zweimal 1,5 GB nur ein paar Blöcke über die Leitung gegangen. Zählt der
            // Name mit, trifft die Abkürzung fast immer zu.
            //
            // Leere Dateien bleiben aussen vor: Für sie gilt weiter unten zusätzlich die
            // Namensprüfung, die es hier nicht gäbe.
            var direktKandidaten = new List<(string Datei, Vergleichsschluessel Schluessel)>();
            var hashKandidaten = new List<(string Datei, Vergleichsschluessel Schluessel)>();

            foreach (var kandidat in kandidaten)
            {
                if (kandidat.Schluessel.Groesse > 0 && basisNachSchluessel[kandidat.Schluessel].Count == 1)
                    direktKandidaten.Add(kandidat);
                else
                    hashKandidaten.Add(kandidat);
            }

            // --- Stufe 2: Hashes berechnen ---
            // Nur die Referenzdateien hashen, deren Schlüssel überhaupt bei Kandidaten vorkommt.
            var relevanteSchluessel = hashKandidaten.Select(k => k.Schluessel).ToHashSet();
            var zuHashendeBasis = basisNachSchluessel
                .Where(g => relevanteSchluessel.Contains(g.Key))
                .SelectMany(g => g.Value.Select(datei => (Datei: datei, Groesse: g.Key.Groesse)))
                .ToList();

            // --- Fortschritt in Bytes statt in Dateien ---
            //
            // Eine 2-GB-Datei braucht tausendmal so lange wie ein Vorschaubild, zählte
            // aber genauso viel wie dieses. Bei wenigen grossen Dateien stand der Balken
            // deshalb still und sprang am Ende ans Ziel. Gemessen wird jetzt die Menge
            // gelesener Bytes — laufend während des Lesens, nicht erst nach der Datei.
            //
            // Ein direkt verglichener Kandidat zählt doppelt: Bei ihm werden Referenz und
            // Kandidat in einem Zug gelesen, dafür entfällt das Hashen der Referenz.
            //
            // Dieses Gewicht steuert ausschliesslich Balken und Restzeit und wird NICHT
            // angezeigt. Es enthält die Referenzseite, den Sockel je Datei und den
            // doppelten Ansatz der Direktvergleiche und liegt deshalb weit über dem, was
            // im Dubletten-Ordner liegt — bei 12 GB Dubletten standen als Menge 23 GB da.
            long gesamt = zuHashendeBasis.Sum(b => Gewicht(b.Groesse))
                          + hashKandidaten.Sum(k => Gewicht(k.Schluessel.Groesse))
                          + direktKandidaten.Sum(k => 2 * Gewicht(k.Schluessel.Groesse));
            long erledigt = 0;

            // --- Angezeigte Menge: allein die Dubletten-Seite ---
            //
            // Genannt wird, wie viel vom Dubletten-Ordner abgeglichen ist — dieselben
            // Dateien und dieselben Bytes, die die Karte darüber ausweist. Nur so lässt
            // sich die Zeile mit dem eigenen Ordner vergleichen.
            long dublettenGesamt = hashKandidaten.Sum(k => k.Schluessel.Groesse)
                                   + direktKandidaten.Sum(k => k.Schluessel.Groesse);
            long dublettenFertig = 0;

            // Die Stückzahl daneben zählt aus demselben Grund nur die Kandidaten: Bei
            // tausenden kleinen Dateien sagt „342 von 5000" mehr über den Stand als eine
            // Megabyte-Angabe — aber nur, wenn sich die 5000 im Ordner wiederfinden.
            int dateienGesamt = hashKandidaten.Count + direktKandidaten.Count;
            int dateienFertig = 0;

            // Erst jetzt steht fest, womit man es zu tun hat — und erst damit lässt sich
            // beantworten, wie viele Dateien gleichzeitig angefasst werden dürfen.
            var plan = BestimmeLeseplan(dublettenOrdner, referenzOrdner, dateienGesamt, dublettenGesamt);
            int leserParallel = plan.Leser;

            // Tatsächlich von den Datenträgern geholte Bytes — ohne Sockel, ohne
            // Doppelzählung. Nur damit lässt sich am Ende eine Leserate angeben, und nur
            // eine gemessene Rate sagt, ob der Leseplan etwas taugt.
            long echtGelesen = 0;

            // Wie viele Dateien gerade unter den Händen sind.
            //
            // Eine Datei zählt erst als fertig, wenn sie ganz durch ist. Bei zehn
            // Videodateien und vier gleichzeitigen Lesern stand deshalb minutenlang
            // „0 von 10 Dateien" da, während der Balken auf die Hälfte lief — richtig
            // gerechnet, aber es sah nach einem Hänger aus. Mit der Zahl der gerade
            // bearbeiteten Dateien daneben ist die Null erklärt, statt verdächtig zu sein.
            int dateienInArbeit = 0;

            // Getrennt gezählt: Solange nur Referenzdateien gehasht werden, rührt sich
            // an der Dubletten-Seite nichts — Stückzahl und Menge stünden ohne Erklärung
            // still, während der Balken läuft.
            int basisInArbeit = 0;

            // Nach dem eigentlichen Vergleich: Gleichnamige mit anderem Inhalt werden
            // noch einmal ganz gelesen.
            bool nachprüfung = false;

            var meldeUhr = Stopwatch.StartNew();
            long letzteMeldungMs = -MeldeAbstandMs;

            // Leserate der letzten Sekunden, laufend in der Zeile. Gemessen an den
            // wirklich geholten Bytes, nicht an der Dubletten-Menge: Nur die ist mit der
            // Rate eines Kopierprogramms vergleichbar, und nur sie steht nicht still,
            // solange erst der Referenzbestand gelesen wird. Ein gleitendes Fenster statt
            // des Mittels seit dem Start, damit ein Einbruch der Leitung sichtbar wird.
            var rateFenster = new Queue<(long Ms, long Bytes)>();

            // Bucht gelesene Bytes und meldet den Stand — höchstens alle MeldeAbstandMs,
            // sonst überschütten die parallelen Leser die Oberfläche mit Meldungen.
            //
            // Drei Werte: das Fortschrittsgewicht für Balken und Restzeit, die Bytes der
            // Dubletten-Seite für die angezeigte Menge, und die wirklich vom Datenträger
            // geholten Bytes für die Leserate.
            Action<long, long, long> melde = (bytes, dublettenBytes, echteBytes) =>
            {
                long fertig = Interlocked.Add(ref erledigt, bytes);
                long ordner = Interlocked.Add(ref dublettenFertig, dublettenBytes);

                if (echteBytes != 0)
                    Interlocked.Add(ref echtGelesen, echteBytes);

                long jetzt = meldeUhr.ElapsedMilliseconds;
                long letzte = Interlocked.Read(ref letzteMeldungMs);

                if (jetzt - letzte < MeldeAbstandMs)
                    return;

                // Verliert ein Strang das Rennen, meldet der andere gerade ohnehin.
                if (Interlocked.CompareExchange(ref letzteMeldungMs, jetzt, letzte) != letzte)
                    return;

                long ziel = gesamt;
                int stueck = Volatile.Read(ref dateienFertig);
                int laufend = Volatile.Read(ref dateienInArbeit);
                int basisLaufend = Volatile.Read(ref basisInArbeit);

                string zusatz =
                    Volatile.Read(ref nachprüfung) ? " (abweichende Dateien werden genau verglichen)"
                    : laufend > 0 ? $" ({laufend} in Arbeit)"
                    : basisLaufend > 0 ? " (Referenzbestand wird gelesen)"
                    : string.Empty;

                string rate;
                lock (rateFenster)
                {
                    long geholt = Interlocked.Read(ref echtGelesen);
                    rateFenster.Enqueue((jetzt, geholt));
                    while (jetzt - rateFenster.Peek().Ms > RateFensterMs)
                        rateFenster.Dequeue();

                    // Unter einer Sekunde Messzeit ist die Rate reines Rauschen.
                    var (fensterMs, fensterBytes) = rateFenster.Peek();
                    if (jetzt - fensterMs >= 1000)
                    {
                        double mbProSekunde = (geholt - fensterBytes) / 1024.0 / 1024.0 / ((jetzt - fensterMs) / 1000.0);
                        rate = $" – liest {mbProSekunde:0} MB/s";
                        leserate?.Report(mbProSekunde);
                    }
                    else
                    {
                        rate = string.Empty;
                    }
                }

                fortschritt?.Report((Math.Min(fertig, ziel), ziel,
                    $"Wird geprüft … {stueck} von {dateienGesamt} Dateien"
                    + zusatz
                    + $" – {GroesseText(Math.Min(ordner, dublettenGesamt))}"
                    + $" von {GroesseText(dublettenGesamt)}"
                    + rate));
            };

            // Hängt die Leitung, meldet kein Leser mehr — Zeile und Verlauf blieben auf
            // der letzten Rate stehen, statt auf null zu fallen. Der Takt stösst die
            // Meldung deshalb auch ohne neue Bytes an. Aus, bevor die Schlussmeldung
            // kommt, sonst überschriebe ein später Schlag sie mit „Wird geprüft".
            using var takt = new Taktgeber(() => melde(0, 0, 0), 1000);

            var basisHashes = new ConcurrentDictionary<string, List<string>>(StringComparer.Ordinal);

            // Dateien, die trotz Wiederholung nicht gelesen werden konnten – werden am
            // Ende gemeldet, damit sie nicht unbemerkt aus der Prüfung fallen.
            var nichtLesbar = new ConcurrentBag<string>();

            // Dateien, die das Laufwerk nur über den Zwischenspeicher hergab. Sie sind
            // verglichen, aber nicht nachweislich von der Platte gelesen.
            var nichtDirekt = new ConcurrentBag<string>();
            var vorrat = new DirektLeser.Vorrat();

            var treffersammlung = new ConcurrentBag<ByteDublettenTreffer>();

            // --- Stufe 2a: eindeutige Grössengruppen direkt vergleichen ---
            await Parallel.ForEachAsync(
                direktKandidaten,
                new ParallelOptions { MaxDegreeOfParallelism = leserParallel, CancellationToken = token },
                async (kandidat, ct) =>
                {
                    string basisDatei = basisNachSchluessel[kandidat.Schluessel][0];
                    long groesse = kandidat.Schluessel.Groesse;

                    Interlocked.Increment(ref dateienInArbeit);
                    try
                    {
                        if (await SindByteGleichAsync(
                                basisDatei, kandidat.Datei, 2 * Gewicht(groesse), groesse,
                                plan.GrosseBloecke, vorrat, nichtDirekt, nichtLesbar, melde, ct))
                        {
                            treffersammlung.Add(new ByteDublettenTreffer
                            {
                                ReferenzDatei = basisDatei,
                                DublettenDatei = kandidat.Datei,
                                GroesseBytes = groesse,
                                ReferenzGroesseBytes = groesse
                            });
                        }

                        // Bewusst hier und nicht im finally: Eine abgebrochene Datei ist
                        // nicht fertig geprüft und darf nicht als erledigt zählen.
                        Interlocked.Increment(ref dateienFertig);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref dateienInArbeit);
                    }
                });

            await Parallel.ForEachAsync(
                zuHashendeBasis,
                new ParallelOptions { MaxDegreeOfParallelism = leserParallel, CancellationToken = token },
                async (eintrag, ct) =>
                {
                    var datei = eintrag.Datei;

                    // Referenzdatei: zählt weder zur Stückzahl noch zur Menge — beides
                    // benennt den Dubletten-Ordner. Nur der Balken kennt diese Arbeit.
                    Interlocked.Increment(ref basisInArbeit);
                    try
                    {
                        var hash = await BerechneHashAsync(
                            datei, Gewicht(eintrag.Groesse), 0,
                            plan.GrosseBloecke, vorrat, nichtDirekt, nichtLesbar, melde, ct);

                        if (hash != null)
                        {
                            basisHashes.AddOrUpdate(
                                HashSchluessel(hash, datei, nurGleicherName),
                                _ => new List<string> { datei },
                                (_, liste) => { lock (liste) { liste.Add(datei); } return liste; });
                        }
                    }
                    finally
                    {
                        Interlocked.Decrement(ref basisInArbeit);
                    }
                });

            // --- Stufe 2b: Kandidaten hashen und Hash-Treffer zuordnen ---
            await Parallel.ForEachAsync(
                hashKandidaten,
                new ParallelOptions { MaxDegreeOfParallelism = leserParallel, CancellationToken = token },
                async (kandidat, ct) =>
                {
                    long groesse = kandidat.Schluessel.Groesse;

                    Interlocked.Increment(ref dateienInArbeit);
                    try
                    {
                        var hash = await BerechneHashAsync(
                            kandidat.Datei, Gewicht(groesse), groesse,
                            plan.GrosseBloecke, vorrat, nichtDirekt, nichtLesbar, melde, ct);

                        // Zählt der Name mit, steckt er auch im Hash-Schlüssel: Sonst fänden
                        // sich über den reinen Inhalts-Hash wieder Dateien beliebigen Namens.
                        if (hash != null
                            && basisHashes.TryGetValue(
                                HashSchluessel(hash, kandidat.Datei, nurGleicherName), out var basisListe))
                        {
                            string[] schnappschuss;
                            lock (basisListe) { schnappschuss = basisListe.ToArray(); }

                            // Leere Dateien sind untereinander alle byte-identisch. Ohne
                            // zusätzliche Bedingung gäbe eine einzige leere Datei im
                            // Referenzbestand sämtliche leeren Dateien zum Löschen frei.
                            // Deshalb muss hier der Dateiname übereinstimmen.
                            if (groesse == 0)
                            {
                                string name = Path.GetFileName(kandidat.Datei);
                                schnappschuss = schnappschuss
                                    .Where(b => string.Equals(Path.GetFileName(b), name, StringComparison.OrdinalIgnoreCase))
                                    .ToArray();
                            }

                            // Gleiche Grösse und gleicher SHA-256: Der Inhalt ist damit
                            // identisch, zum Löschen genügt jeder Eintrag der Liste. Genommen
                            // wird der mit der ähnlichsten Ablage: Liegt dieselbe Datei
                            // mehrfach im Bestand, zeigt der Treffer so auf die Kopie des
                            // eigenen Ordners, und eine 1:1-Kopie ist als solche erkennbar.
                            var basisDatei = schnappschuss
                                .OrderByDescending(b => GemeinsamesPfadende(b, kandidat.Datei))
                                .ThenBy(b => b, StringComparer.OrdinalIgnoreCase)
                                .FirstOrDefault();
                            if (basisDatei != null)
                            {
                                treffersammlung.Add(new ByteDublettenTreffer
                                {
                                    ReferenzDatei = basisDatei,
                                    DublettenDatei = kandidat.Datei,
                                    GroesseBytes = groesse,
                                    ReferenzGroesseBytes = groesse
                                });
                            }
                        }

                        Interlocked.Increment(ref dateienFertig);
                    }
                    finally
                    {
                        Interlocked.Decrement(ref dateienInArbeit);
                    }
                });

            treffer = treffersammlung
                .OrderBy(t => t.DublettenOrdner, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.DublettenDateiName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            // --- Stufe 3: gleicher Name, gleiche Grösse, anderer Inhalt ---
            //
            // So sieht eine Kopie aus, bei der unterwegs etwas schiefging. Ohne diese Stufe
            // zählte sie nur als „ohne Gegenstück", genau wie eine Datei, die drüben fehlt.
            // Ganz gelesen wird sie noch einmal, weil der Vergleich oben beim ersten
            // Unterschied aufhört und das Muster der Unterschiede die Ursache verrät.
            var erledigteKandidaten = treffer.Select(t => t.DublettenDatei)
                .Concat(nichtLesbar)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // Im Hintergrund: Bei tausenden gleichnamigen Dateien wird viel verglichen.
            var verdächtige = await Task.Run(
                () => FindeVerdächtige(
                    kandidaten, erledigteKandidaten, basisNachSchluessel, basisDateien, vergleichsDateien,
                    dublettenOrdner, referenzOrdner, token),
                token);

            if (verdächtige.Count > 0)
            {
                Volatile.Write(ref nachprüfung, true);
                var abweichende = new ConcurrentBag<ByteDublettenTreffer>();

                await Parallel.ForEachAsync(
                    verdächtige,
                    new ParallelOptions { MaxDegreeOfParallelism = leserParallel, CancellationToken = token },
                    async (paar, ct) =>
                    {
                        var abweichung = await MissAbweichungAsync(
                            paar.Referenz, paar.Datei, plan.GrosseBloecke, vorrat, melde, ct);

                        if (abweichung is null)
                        {
                            nichtLesbar.Add(paar.Datei);
                            return;
                        }

                        abweichende.Add(new ByteDublettenTreffer
                        {
                            ReferenzDatei = paar.Referenz,
                            DublettenDatei = paar.Datei,
                            GroesseBytes = paar.Groesse,
                            ReferenzGroesseBytes = paar.Groesse,
                            Abweichung = abweichung,
                            IstMarkiert = false
                        });
                    });

                if (protokoll is not null)
                {
                    protokoll.Abweichende = abweichende
                        .OrderBy(t => t.DublettenDatei, StringComparer.OrdinalIgnoreCase)
                        .ToList();
                }
            }

            // Gesperrte Dateien ausdrücklich benennen: Sie wurden NICHT geprüft und
            // könnten sehr wohl Duplikate sein — ein zweiter Lauf findet sie meist.
            var uebergangeneListe = nichtLesbar.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            nichtLesbarAusgabe?.AddRange(uebergangeneListe);

            int uebergangen = uebergangeneListe.Count;
            string zusatz = uebergangen == 0
                ? string.Empty
                : $" {uebergangen} Datei(en) waren gesperrt und konnten nicht geprüft werden – Suche später wiederholen.";

            takt.Dispose();

            long ziel = Interlocked.Read(ref gesamt);

            long geholt = Interlocked.Read(ref echtGelesen);
            TimeSpan lesedauer = meldeUhr.Elapsed;
            var leistung = Leseleistung(
                geholt, lesedauer, plan, direktKandidaten.Count, hashKandidaten.Count,
                nichtDirekt.Distinct(StringComparer.OrdinalIgnoreCase).Count());

            if (protokoll is not null)
            {
                protokoll.GelesenBytes = geholt;
                protokoll.Dauer = lesedauer;
                protokoll.Text = leistung.Zeile;
                protokoll.Auskunft = leistung.Auskunft;
            }

            fortschritt?.Report((ziel, ziel,
                (treffer.Count == 0
                    ? "Keine Duplikate gefunden."
                    : $"{treffer.Count} Duplikate gefunden.")
                + zusatz
                + leistung.Zeile));

            return treffer;
        }

        /// <summary>
        /// Auflistung für die Ordner-Übersicht (nach dem Drop). Nach Pfad sortiert,
        /// damit die Anzeige stabil bleibt.
        /// </summary>
        internal static List<string> ListeDateien(
            string ordner, bool mitUnterordnern, bool alleDateitypen, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(ordner) || !Directory.Exists(ordner))
                return new List<string>();

            var tiefe = mitUnterordnern ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
            var dateien = SammleDateien(ordner, tiefe, alleDateitypen);

            token.ThrowIfCancellationRequested();

            dateien.Sort(StringComparer.OrdinalIgnoreCase);
            return dateien;
        }

        /// <summary>
        /// Sammelt die Dateien eines Ordners — standardmässig nur Bilder,
        /// mit <paramref name="alleDateitypen"/> jede Datei.
        ///
        /// Bewusst mit <see cref="EnumerationOptions"/> statt mit der SearchOption-Form:
        /// Jene stellt <c>IgnoreInaccessible</c> auf false und wirft beim ersten
        /// unzugänglichen Unterordner für den <b>gesamten</b> Durchlauf. Das
        /// darunterliegende <c>catch</c> lieferte dann eine leere Liste zurück — ein
        /// einziges gesperrtes Unterverzeichnis (System Volume Information, $Recycle.Bin,
        /// .vs, fremdes Benutzerprofil) liess also einen ganzen Referenzordner
        /// wirkungslos werden, ohne dass es jemand gemerkt hätte. Gemessen an
        /// C:\$Recycle.Bin: alte Form 0 Dateien mit Ausnahme, neue Form 3571 Dateien.
        ///
        /// <c>AttributesToSkip = 0</c> ist Absicht und hält den bisherigen Umfang:
        /// Der Vorgabewert überspränge versteckte und System-Dateien, die alte
        /// SearchOption-Form nahm sie mit.
        /// </summary>
        private static List<string> SammleDateien(string ordner, SearchOption tiefe, bool alleDateitypen)
        {
            try
            {
                var optionen = new EnumerationOptions
                {
                    RecurseSubdirectories = tiefe == SearchOption.AllDirectories,
                    IgnoreInaccessible = true,
                    AttributesToSkip = 0
                };

                var alle = Directory.EnumerateFiles(ordner, "*.*", optionen);

                if (!alleDateitypen)
                    alle = alle.Where(d => Bildendungen.Contains(Path.GetExtension(d).ToLowerInvariant()));

                return alle.ToList();
            }
            catch
            {
                return new List<string>();
            }
        }

        /// <summary>
        /// Wonach zwei Dateien überhaupt zueinander passen dürfen: immer die Grösse,
        /// wahlweise zusätzlich der Dateiname. <see cref="Name"/> ist leer, solange der
        /// Name keine Rolle spielt — dann verhält sich der Schlüssel wie die frühere
        /// reine Grössengruppierung.
        ///
        /// Der Name wird kleingeschrieben abgelegt, weil Windows Dateinamen ohne
        /// Rücksicht auf Gross- und Kleinschreibung vergibt: „Urlaub.jpg" und
        /// „urlaub.jpg" sind dieselbe Datei und müssen im selben Fach landen.
        /// Der Ordnerpfad geht bewusst nicht ein — gesucht wird ja gerade dieselbe
        /// Datei an anderer Stelle.
        /// </summary>
        private readonly record struct Vergleichsschluessel(long Groesse, string Name);

        private static Vergleichsschluessel Schluessel(string datei, long groesse, bool mitName)
            => new(groesse, mitName ? Path.GetFileName(datei).ToLowerInvariant() : string.Empty);

        /// <summary>
        /// Schlüssel für die Hash-Zuordnung. Zählt der Name mit, muss er auch hier
        /// hinein: Der Inhalts-Hash allein brächte sonst wieder Dateien beliebigen
        /// Namens zusammen und höbe die Einschränkung still wieder auf. Das
        /// Trennzeichen ist ein Nullbyte — in Dateinamen kann es nicht vorkommen.
        /// </summary>
        private static string HashSchluessel(string hash, string datei, bool mitName)
            => mitName ? hash + "\0" + Path.GetFileName(datei).ToLowerInvariant() : hash;

        private static Dictionary<Vergleichsschluessel, List<string>> GruppiereNachSchluessel(
            IEnumerable<string> dateien, bool mitName, CancellationToken token)
        {
            var map = new Dictionary<Vergleichsschluessel, List<string>>();

            foreach (var datei in dateien)
            {
                token.ThrowIfCancellationRequested();

                long laenge;
                try { laenge = new FileInfo(datei).Length; }
                catch { continue; }

                // Leere Dateien werden mitgenommen — sie kommen in Projektordnern
                // massenhaft vor (TemporaryGeneratedFile_*.cs und ähnliches) und
                // hielten den Ordner sonst dauerhaft „nicht leer".
                var schluessel = Schluessel(datei, laenge, mitName);

                if (!map.TryGetValue(schluessel, out var liste))
                {
                    liste = new List<string>();
                    map[schluessel] = liste;
                }

                liste.Add(datei);
            }

            return map;
        }

        /// <summary>
        /// Reiner Namensabgleich, ohne eine einzige Datei zu öffnen. Jeder Kandidat
        /// bekommt die erste Referenzdatei gleichen Namens zugeordnet.
        ///
        /// „Erste" heisst hier: die zuerst aufgelistete. Bei mehreren gleichnamigen
        /// Referenzdateien ist die Wahl beliebig, und das ist in Ordnung — gelöscht wird
        /// ohnehin nur der Kandidat, und der Bestand bleibt vollständig, egal welches
        /// Gegenstück im Treffer steht.
        ///
        /// Der Fortschritt zählt hier Dateien statt Bytes; gelesen wird ja nichts. Die
        /// Einheit ist der aufrufenden Seite gleichgültig, sie rechnet daraus einen
        /// Anteil.
        /// </summary>
        private static List<ByteDublettenTreffer> NurNamenVergleichen(
            List<string> basisDateien,
            List<string> vergleichsDateien,
            IProgress<(long Erledigt, long Gesamt, string Text)>? fortschritt,
            CancellationToken token)
        {
            fortschritt?.Report((0, 0, "Dateinamen werden verglichen …"));

            var basisNachName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var datei in basisDateien)
            {
                token.ThrowIfCancellationRequested();

                var name = Path.GetFileName(datei);

                if (!basisNachName.ContainsKey(name))
                    basisNachName[name] = datei;
            }

            var treffer = new List<ByteDublettenTreffer>();
            long gesamt = Math.Max(1, vergleichsDateien.Count);

            var meldeUhr = Stopwatch.StartNew();
            long letzteMeldungMs = -MeldeAbstandMs;

            for (int i = 0; i < vergleichsDateien.Count; i++)
            {
                token.ThrowIfCancellationRequested();

                var kandidat = vergleichsDateien[i];

                if (basisNachName.TryGetValue(Path.GetFileName(kandidat), out var basisDatei))
                {
                    treffer.Add(new ByteDublettenTreffer
                    {
                        ReferenzDatei = basisDatei,
                        DublettenDatei = kandidat,
                        GroesseBytes = DateiGroesse(kandidat),
                        ReferenzGroesseBytes = DateiGroesse(basisDatei),
                        IstNurNamensTreffer = true
                    });
                }

                long jetzt = meldeUhr.ElapsedMilliseconds;
                if (jetzt - letzteMeldungMs >= MeldeAbstandMs)
                {
                    letzteMeldungMs = jetzt;
                    fortschritt?.Report((i + 1, gesamt,
                        $"Namen werden verglichen … {i + 1} von {vergleichsDateien.Count} Dateien"));
                }
            }

            var sortiert = treffer
                .OrderBy(t => t.DublettenOrdner, StringComparer.OrdinalIgnoreCase)
                .ThenBy(t => t.DublettenDateiName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            int abweichend = sortiert.Count(t => t.HatAbweichendeGroesse);

            string zusatz = abweichend == 0
                ? string.Empty
                : $" Bei {abweichend} davon ist die Datei im Bestand unterschiedlich gross — "
                  + "gleicher Name heisst hier nicht gleicher Inhalt.";

            fortschritt?.Report((gesamt, gesamt,
                (sortiert.Count == 0
                    ? "Keine gleichnamigen Dateien gefunden."
                    : $"{sortiert.Count} gleichnamige Dateien gefunden (Inhalt nicht geprüft).") + zusatz));

            return sortiert;
        }

        /// <summary>Dateigrösse, 0 wenn sie nicht zu ermitteln ist.</summary>
        private static long DateiGroesse(string datei)
        {
            try { return new FileInfo(datei).Length; }
            catch { return 0; }
        }

        /// <summary>Wie oft ein gesperrter Zugriff wiederholt wird, bevor aufgegeben wird.</summary>
        private const int LeseVersuche = 3;

        /// <summary>Wartezeit zwischen zwei Leseversuchen.</summary>
        private const int LesePauseMs = 200;

        /// <summary>
        /// Buchführung für den Fortschritt einer einzelnen Datei: bucht laufend die
        /// gelesenen Bytes, nimmt bei einem Fehlversuch das Gebuchte zurück und gleicht
        /// am Ende auf das volle Budget aus. Dadurch stimmt die Summe auch dann, wenn
        /// eine Datei gesperrt ist oder ein Vergleich vorzeitig abbricht — sonst käme
        /// der Balken nie ganz an.
        /// </summary>
        private sealed class FortschrittsKonto
        {
            private readonly Action<long, long, long>? _melde;
            private readonly long _budget;
            private readonly long _dublettenBudget;
            private long _gebucht;
            private long _dublettenGebucht;

            /// <param name="budget">Fortschrittsgewicht dieser Datei (Balken, Restzeit).</param>
            /// <param name="dublettenBudget">
            /// Bytes, die auf der Dubletten-Seite liegen — 0 bei einer Referenzdatei.
            /// Nur diese Menge wird angezeigt.
            /// </param>
            internal FortschrittsKonto(Action<long, long, long>? melde, long budget, long dublettenBudget)
            {
                _melde = melde;
                _budget = budget;
                _dublettenBudget = dublettenBudget;
            }

            /// <param name="echteBytes">
            /// Vom Datenträger geholt — 0 beim blossen Auffüllen am Ende. Diese Zahl trägt
            /// die Leserate und darf nichts enthalten, was nie gelesen wurde.
            /// </param>
            internal void Bucht(long bytes, long dublettenBytes, long echteBytes)
            {
                _gebucht += bytes;
                _dublettenGebucht += dublettenBytes;
                _melde?.Invoke(bytes, dublettenBytes, echteBytes);
            }

            /// <summary>
            /// Nimmt alles Gebuchte zurück — vor einem erneuten Leseversuch.
            ///
            /// Die Leserate bleibt davon unberührt: Was vor dem Fehlschlag gelesen wurde,
            /// hat die Platte tatsächlich geliefert und tatsächlich Zeit gekostet.
            /// </summary>
            internal void Zurueck()
            {
                if (_gebucht == 0 && _dublettenGebucht == 0)
                    return;

                _melde?.Invoke(-_gebucht, -_dublettenGebucht, 0);
                _gebucht = 0;
                _dublettenGebucht = 0;
            }

            /// <summary>
            /// Bucht den Rest bis zum Budget — am Ende, wie es auch ausgegangen ist.
            ///
            /// Auch die Dubletten-Seite wird aufgefüllt: Ein Direktvergleich bricht an der
            /// ersten abweichenden Stelle ab, die Datei ist damit aber abgeglichen. Ohne
            /// das Auffüllen bliebe die angezeigte Menge unter dem Ordner stehen, während
            /// die Stückzahl vollzählig ist.
            /// </summary>
            internal void Abschluss()
            {
                long rest = _budget - _gebucht;
                long restDubletten = _dublettenBudget - _dublettenGebucht;

                if (rest > 0 || restDubletten > 0)
                    Bucht(Math.Max(rest, 0), Math.Max(restDubletten, 0), 0);
            }
        }

        /// <summary>
        /// True, wenn der Pfad auf einer Netzfreigabe liegt – als UNC-Pfad
        /// (<c>\\rechner\freigabe</c>) oder über einen verbundenen Laufwerksbuchstaben.
        /// Im Zweifel false: Lieber mit voller Leserzahl arbeiten, als lokal ohne Grund
        /// zu bremsen.
        /// </summary>
        private static bool IstNetzpfad(string? pfad)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(pfad))
                    return false;

                string voll = Path.GetFullPath(pfad);

                if (voll.StartsWith(@"\\", StringComparison.Ordinal))
                    return true;

                string? wurzel = Path.GetPathRoot(voll);
                if (string.IsNullOrEmpty(wurzel))
                    return false;

                return new DriveInfo(wurzel).DriveType == DriveType.Network;
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// SHA-256 der Datei, blockweise gelesen und blockweise gemeldet — so bewegt auch
        /// eine einzelne sehr grosse Datei den Fortschrittsbalken.
        ///
        /// Bei gesperrter Datei (Virenscanner, Explorer-Vorschau, anderes Programm) wird
        /// mehrfach nachgefasst — solche Sperren sind meist kurzlebig. Gelingt es
        /// endgültig nicht, wird der Pfad in <paramref name="nichtLesbar"/> vermerkt
        /// statt still übergangen: sonst verschwindet die Datei kommentarlos aus der
        /// Trefferliste.
        /// </summary>
        private static async Task<string?> BerechneHashAsync(
            string datei, long budget, long dublettenBudget, bool grosseBloecke,
            DirektLeser.Vorrat vorrat, ConcurrentBag<string> nichtDirekt,
            ConcurrentBag<string>? nichtLesbar,
            Action<long, long, long>? melde, CancellationToken token)
        {
            var konto = new FortschrittsKonto(melde, budget, dublettenBudget);

            // Referenzdateien (Budget 0) gehen nicht in die angezeigte Menge ein.
            bool zaehltZurDublettenSeite = dublettenBudget > 0;

            try
            {
                for (int versuch = 1; versuch <= LeseVersuche; versuch++)
                {
                    token.ThrowIfCancellationRequested();

                    try
                    {
                        using var leser = new DirektLeser(datei);

                        using var hasher = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);

                        var puffer = vorrat.Leihe(BlockGroesse(leser.Länge, grosseBloecke));
                        try
                        {
                            int gelesen;
                            while ((gelesen = await leser.LiesBlockAsync(puffer, token)) > 0)
                            {
                                hasher.AppendData(puffer.Speicher.Span[..gelesen]);
                                konto.Bucht(gelesen, zaehltZurDublettenSeite ? gelesen : 0, gelesen);
                            }
                        }
                        finally
                        {
                            vorrat.Zurück(puffer);
                        }

                        if (!leser.Direkt)
                            nichtDirekt.Add(datei);

                        return Convert.ToHexString(hasher.GetHashAndReset());
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (IOException) when (versuch < LeseVersuche)
                    {
                        konto.Zurueck();
                        await Task.Delay(LesePauseMs, token);   // Sperre abwarten
                    }
                    catch (UnauthorizedAccessException) when (versuch < LeseVersuche)
                    {
                        konto.Zurueck();
                        await Task.Delay(LesePauseMs, token);
                    }
                    catch
                    {
                        konto.Zurueck();
                        break;
                    }
                }

                nichtLesbar?.Add(datei);
                return null;
            }
            finally
            {
                konto.Abschluss();
            }
        }

        /// <summary>
        /// Direkter Byte-Vergleich zweier Dateien — der Weg der Abkürzung bei eindeutiger
        /// Grössengruppe, blockweise mit laufender Fortschrittsmeldung und Abbruch an der
        /// ersten Abweichung. Gelesen werden beide Dateien, deshalb zählt der
        /// Vergleich doppelt so viele Bytes wie eine Datei gross ist. Wie beim Hashen wird
        /// bei gesperrter Datei nachgefasst und ein endgültiger Fehlschlag vermerkt.
        /// </summary>
        /// <param name="a">Referenzdatei (bleibt liegen).</param>
        /// <param name="b">Datei aus dem Dubletten-Ordner — allein sie geht in die angezeigte Menge ein.</param>
        /// <param name="budget">Fortschrittsgewicht beider Seiten zusammen.</param>
        /// <param name="dublettenBudget">Grösse von <paramref name="b"/>, die angezeigte Menge.</param>
        private static async Task<bool> SindByteGleichAsync(
            string a, string b, long budget, long dublettenBudget, bool grosseBloecke,
            DirektLeser.Vorrat vorrat, ConcurrentBag<string> nichtDirekt,
            ConcurrentBag<string>? nichtLesbar,
            Action<long, long, long>? melde, CancellationToken token)
        {
            var konto = new FortschrittsKonto(melde, budget, dublettenBudget);

            try
            {
                for (int versuch = 1; versuch <= LeseVersuche; versuch++)
                {
                    token.ThrowIfCancellationRequested();

                    try
                    {
                        using var leserA = new DirektLeser(a);
                        using var leserB = new DirektLeser(b);

                        if (leserA.Länge != leserB.Länge)
                            return false;

                        int block = BlockGroesse(leserA.Länge, grosseBloecke);
                        var pufferA = vorrat.Leihe(block);
                        var pufferB = vorrat.Leihe(block);

                        try
                        {
                            while (true)
                            {
                                // Beide Seiten gleichzeitig anfordern statt nacheinander.
                                // Liegt eine Datei im Netz und die andere auf der lokalen
                                // Platte, addierten sich sonst die Wartezeiten, obwohl
                                // sich die beiden Geräte überhaupt nicht ins Gehege
                                // kommen. Task.WhenAll wird bewusst genutzt: Es wartet
                                // beide Aufträge ab, auch wenn der erste scheitert –
                                // sonst bliebe die Ausnahme des zweiten unbeobachtet.
                                var auftragA = leserA.LiesBlockAsync(pufferA, token);
                                var auftragB = leserB.LiesBlockAsync(pufferB, token);

                                await Task.WhenAll(auftragA, auftragB);

                                int gelesenA = auftragA.Result;
                                int gelesenB = auftragB.Result;

                                // Gelesen werden beide Seiten, angezeigt wird nur der
                                // Anteil der Dubletten-Datei.
                                konto.Bucht(gelesenA + gelesenB, gelesenB, gelesenA + gelesenB);

                                if (gelesenA != gelesenB)
                                    return false;

                                if (gelesenA == 0)
                                {
                                    if (!leserA.Direkt)
                                        nichtDirekt.Add(a);
                                    if (!leserB.Direkt)
                                        nichtDirekt.Add(b);

                                    return true;   // beide gleichzeitig am Ende
                                }

                                if (!pufferA.Speicher.Span[..gelesenA].SequenceEqual(pufferB.Speicher.Span[..gelesenB]))
                                    return false;
                            }
                        }
                        finally
                        {
                            vorrat.Zurück(pufferA);
                            vorrat.Zurück(pufferB);
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (IOException) when (versuch < LeseVersuche)
                    {
                        konto.Zurueck();
                        await Task.Delay(LesePauseMs, token);
                    }
                    catch (UnauthorizedAccessException) when (versuch < LeseVersuche)
                    {
                        konto.Zurueck();
                        await Task.Delay(LesePauseMs, token);
                    }
                    catch
                    {
                        konto.Zurueck();
                        break;
                    }
                }

                nichtLesbar?.Add(b);
                return false;
            }
            finally
            {
                konto.Abschluss();
            }
        }

        /// <summary>
        /// Sucht zu den Kandidaten ohne Dublette das Gegenstück, von dem sie eine
        /// beschädigte Kopie sein könnten: gleicher Name, gleiche Grösse.
        ///
        /// Das allein genügt nur bei Namen, die auf jeder Seite einmal vorkommen. Heisst in
        /// jedem Auftragsordner eine Datei „stkl.xls", sind zwei davon leicht zufällig
        /// gleich gross und haben trotzdem nichts miteinander zu tun. Dort zählt zusätzlich
        /// die Ablage, siehe <see cref="GehörtZusammen"/>.
        /// </summary>
        private static List<(string Referenz, string Datei, long Groesse)> FindeVerdächtige(
            List<(string Datei, Vergleichsschluessel Schluessel)> kandidaten,
            HashSet<string> erledigt,
            Dictionary<Vergleichsschluessel, List<string>> basisNachSchluessel,
            List<string> basisDateien, List<string> vergleichsDateien,
            string dublettenOrdner, IReadOnlyList<string> referenzOrdner,
            CancellationToken token)
        {
            var verdächtige = new List<(string Referenz, string Datei, long Groesse)>();

            var offen = kandidaten
                .Where(k => k.Schluessel.Groesse > 0 && !erledigt.Contains(k.Datei))
                .ToList();

            if (offen.Count == 0)
                return verdächtige;

            var basisNachName = basisDateien.ToLookup(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase);
            var dublettenNachName = vergleichsDateien.ToLookup(d => Path.GetFileName(d), StringComparer.OrdinalIgnoreCase);
            var kandidatenGrösse = kandidaten.ToDictionary(
                k => k.Datei, k => k.Schluessel.Groesse, StringComparer.OrdinalIgnoreCase);

            foreach (var (datei, schluessel) in offen)
            {
                token.ThrowIfCancellationRequested();

                string name = Path.GetFileName(datei);
                var gleichGross = basisNachSchluessel[schluessel]
                    .Where(b => string.Equals(Path.GetFileName(b), name, StringComparison.OrdinalIgnoreCase))
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);

                string? gegenüber = gleichGross
                    .Where(b => !erledigt.Contains(b))
                    .OrderByDescending(b => GemeinsamesPfadende(b, datei))
                    .ThenBy(b => b, StringComparer.OrdinalIgnoreCase)
                    .FirstOrDefault();

                if (gegenüber is null)
                    continue;

                var drüben = basisNachName[name];
                var hier = dublettenNachName[name];

                bool nameEinmalig = !drüben.Skip(1).Any() && !hier.Skip(1).Any();

                if (!nameEinmalig)
                {
                    // Derselbe Platz unter beiden Startordnern — auch wenn diese selbst
                    // verschieden heissen.
                    string platz = Path.GetRelativePath(dublettenOrdner, datei);
                    string? amSelbenPlatz = referenzOrdner
                        .Where(o => !string.IsNullOrWhiteSpace(o))
                        .Select(o => Path.Combine(o, platz))
                        .FirstOrDefault(p => gleichGross.Contains(p) && !erledigt.Contains(p));

                    if (amSelbenPlatz is not null)
                    {
                        gegenüber = amSelbenPlatz;
                    }
                    else if (!GehörtZusammen(datei, gegenüber, drüben, gleichGross.Contains)
                             || !GehörtZusammen(gegenüber, datei, hier,
                                 d => kandidatenGrösse.TryGetValue(d, out long g) && g == schluessel.Groesse))
                    {
                        continue;
                    }
                }

                verdächtige.Add((gegenüber, datei, schluessel.Groesse));
            }

            return verdächtige;
        }

        /// <summary>
        /// True, wenn <paramref name="partner"/> der Ablage nach das Gegenstück zu
        /// <paramref name="datei"/> ist: Der Ordner darüber heisst gleich, und keine andere
        /// gleichnamige Datei passt ebenso gut.
        ///
        /// Der zweite Teil fängt Ordner, die überall gleich heissen („Auftrag_1\Listen",
        /// „Auftrag_2\Listen" …). Gleich grosse stören dabei nicht: So sehen mehrere
        /// Sicherungen desselben Ordners aus.
        /// </summary>
        private static bool GehörtZusammen(
            string datei, string partner, IEnumerable<string> gleichnamige, Func<string, bool> istGleichGross)
        {
            int nähe = GemeinsamesPfadende(datei, partner);

            return nähe >= 2
                   && gleichnamige.All(g => GemeinsamesPfadende(datei, g) < nähe || istGleichGross(g));
        }

        /// <summary>
        /// Liest beide Dateien ganz und hält fest, worin sie sich unterscheiden. Null, wenn
        /// eine nicht lesbar ist oder sich inzwischen geändert hat.
        /// </summary>
        private static async Task<InhaltsAbweichung?> MissAbweichungAsync(
            string a, string b, bool grosseBloecke, DirektLeser.Vorrat vorrat,
            Action<long, long, long> melde, CancellationToken token)
        {
            try
            {
                using var leserA = new DirektLeser(a);
                using var leserB = new DirektLeser(b);

                if (leserA.Länge != leserB.Länge)
                    return null;

                var abweichung = new InhaltsAbweichung();
                int block = BlockGroesse(leserA.Länge, grosseBloecke);
                var pufferA = vorrat.Leihe(block);
                var pufferB = vorrat.Leihe(block);

                try
                {
                    while (true)
                    {
                        var auftragA = leserA.LiesBlockAsync(pufferA, token);
                        var auftragB = leserB.LiesBlockAsync(pufferB, token);
                        await Task.WhenAll(auftragA, auftragB);

                        int gelesen = auftragA.Result;
                        if (gelesen != auftragB.Result)
                            return null;

                        if (gelesen == 0)
                            return abweichung;

                        abweichung.Nimm(pufferA.Speicher.Span[..gelesen], pufferB.Speicher.Span[..gelesen]);
                        melde(0, 0, 2L * gelesen);
                    }
                }
                finally
                {
                    vorrat.Zurück(pufferA);
                    vorrat.Zurück(pufferB);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Was der Lauf von den Datenträgern geholt hat, wie schnell, und mit welchem
        /// Leseplan. Ohne diese Zeile lässt sich nicht beurteilen, ob eine Suche lange
        /// gedauert hat, weil viel zu lesen war, oder weil schlecht gelesen wurde.
        /// </summary>
        private static (string Zeile, string Auskunft) Leseleistung(
            long gelesen, TimeSpan dauer, (int Leser, bool GrosseBloecke, string Grund) plan,
            int direkt, int ueberHash, int nichtDirekt)
        {
            // Unabhängig von der Dauer: Diese Einschränkung gilt auch für kurze Läufe.
            string zwischenspeicher = nichtDirekt == 0
                ? string.Empty
                : $" — {nichtDirekt} Datei(en) nur über den Arbeitsspeicher lesbar, dort ist die Platte nicht geprüft";

            // Unter einer Sekunde ist die Rate reines Rauschen.
            if (gelesen <= 0 || dauer.TotalSeconds < 1)
                return (zwischenspeicher, string.Empty);

            double mbProSekunde = gelesen / 1024.0 / 1024.0 / dauer.TotalSeconds;
            int block = (plan.GrosseBloecke ? GrosserLeseBlock : LeseBlock) / (1024 * 1024);

            // Bei einer Netzfreigabe endet die Zusage an der Leitung: Ob das NAS die Datei
            // von seiner Platte oder aus seinem Speicher schickt, sieht man hier nicht.
            bool netz = plan.Grund == GrundNetz;
            string woher = netz || nichtDirekt > 0 ? "gelesen" : "direkt vom Laufwerk gelesen";

            string zeile = $" — {GroesseText(gelesen)} {woher} in {Zeitspanne(dauer)}"
                           + $", {mbProSekunde:0} MB/s"
                           + $" (par. {plan.Leser}, {direkt + ueberHash} ges.)"
                           + zwischenspeicher;

            // Der Grund gehört nicht in die Zeile, aber auch nicht weg: Welcher Weg den
            // Lauf getragen hat, ordnet eine schwache Rate zu. Der Direktvergleich ist
            // durch den Datenträger begrenzt, der Weg über die Prüfsumme durch den
            // Prozessor — ohne diese Angabe rät man beim nächsten Mal wieder.
            string auskunft =
                $"Leseplan: {plan.Leser} gleichzeitig, {block}-MB-Blöcke — {plan.Grund}."
                + $"\n{direkt} direkt verglichen, {ueberHash} über Prüfsumme."
                + $"\n{GroesseText(gelesen)} gelesen in {Zeitspanne(dauer)}, {mbProSekunde:0} MB/s."
                + (netz
                    ? "\nOhne den Arbeitsspeicher dieses PCs. Das Netzlaufwerk kann Dateien aber aus seinem eigenen Speicher schicken."
                    : string.Empty);

            return (zeile, auskunft);
        }

        /// <summary>
        /// Ruft eine Aktion in festem Abstand auf, bis er entsorgt wird. Nach
        /// <see cref="Dispose"/> kommt garantiert kein Schlag mehr — ein laufender wird
        /// abgewartet. Ein blosses Timer.Dispose sichert das nicht zu.
        /// </summary>
        internal sealed class Taktgeber : IDisposable
        {
            private readonly object _sperre = new();
            private readonly Action _schlag;
            private readonly Timer _uhr;
            private bool _aus;

            public Taktgeber(Action schlag, int abstandMs)
            {
                _schlag = schlag;
                _uhr = new Timer(_ => Schlagen(), null, abstandMs, abstandMs);
            }

            private void Schlagen()
            {
                lock (_sperre)
                {
                    if (!_aus)
                        _schlag();
                }
            }

            public void Dispose()
            {
                lock (_sperre)
                    _aus = true;

                _uhr.Dispose();
            }
        }

        /// <summary>Dauer als m:ss, bei kurzen Läufen in Sekunden.</summary>
        private static string Zeitspanne(TimeSpan dauer)
            => dauer.TotalMinutes >= 1
                ? $"{(int)dauer.TotalMinutes}:{dauer.Seconds:00} min"
                : $"{dauer.TotalSeconds:0} s";

        /// <summary>Bytes lesbar als MB oder GB.</summary>
        private static string GroesseText(long bytes)
            => bytes >= 1024L * 1024 * 1024
                ? $"{bytes / 1024.0 / 1024.0 / 1024.0:0.00} GB"
                : $"{bytes / 1024.0 / 1024.0:0.0} MB";

        /// <summary>
        /// Wie viele Pfadteile zweier Dateien von hinten übereinstimmen: Dateiname,
        /// Unterordner, dessen Elternordner …
        /// </summary>
        private static int GemeinsamesPfadende(string a, string b)
        {
            int gleich = 0;

            for (int i = 1; i <= a.Length && i <= b.Length; i++)
            {
                if (char.ToUpperInvariant(a[^i]) != char.ToUpperInvariant(b[^i]))
                    break;

                if (a[^i] == '\\')
                    gleich++;
            }

            return gleich;
        }

        private static string NormalisiereOrdner(string ordner)
        {
            var voll = Path.GetFullPath(ordner);
            return voll.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                   + Path.DirectorySeparatorChar;
        }

        /// <summary>True, wenn die Datei im angegebenen Ordner oder einem Unterordner liegt.</summary>
        private static bool LiegtUnterhalb(string datei, string ordnerMitTrenner)
        {
            try
            {
                return Path.GetFullPath(datei)
                    .StartsWith(ordnerMitTrenner, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// True, wenn im Ordner keine einzige Datei mehr liegt — auch nicht in
        /// Unterordnern. Reine Ordnergerüste ohne Inhalt gelten damit als leer, denn
        /// genau die bleiben nach einem Aufräumlauf zurück.
        /// </summary>
        internal static bool IstOrdnerLeer(string? ordner)
            => ZaehleVerbleibendeDateien(ordner) == 0;

        /// <summary>
        /// Anzahl der Dateien, die noch im Ordner liegen — alle Typen, alle Unterordner.
        /// −1, wenn der Ordner fehlt oder nicht lesbar ist.
        ///
        /// Wird gebraucht, um erklären zu können, warum ein Ordner nach dem Aufräumen
        /// nicht als leer gilt: Übrig bleibt alles ohne Gegenstück im Referenzbestand,
        /// bei „nur Bilder" zusätzlich sämtliche Nicht-Bilddateien.
        /// </summary>
        internal static int ZaehleVerbleibendeDateien(string? ordner)
            => MisstVerbleibendeDateien(ordner).Anzahl;

        /// <summary>
        /// Zählt die verbliebenen Dateien und summiert dabei ihre Grösse.
        /// Anzahl −1 und 0 Bytes, wenn der Ordner fehlt oder nicht lesbar ist.
        ///
        /// Gelaufen wird über <see cref="DirectoryInfo"/> statt über blosse Pfade: Die
        /// Länge steht bereits in dem Verzeichniseintrag, den die Auflistung ohnehin
        /// liest, und kostet deshalb keinen zusätzlichen Zugriff je Datei.
        ///
        /// Ordner für Ordner aus demselben Grund wie bei
        /// <see cref="ListeVerbleibendeDateien"/>: Ein einziger unzugänglicher
        /// Unterordner soll nicht den ganzen Durchlauf kosten.
        /// </summary>
        internal static (int Anzahl, long Bytes) MisstVerbleibendeDateien(string? ordner)
        {
            if (string.IsNullOrWhiteSpace(ordner) || !Directory.Exists(ordner))
                return (-1, 0);

            int anzahl = 0;
            long bytes = 0;

            var offen = new Stack<DirectoryInfo>();
            offen.Push(new DirectoryInfo(ordner));

            while (offen.Count > 0)
            {
                var aktuell = offen.Pop();

                try
                {
                    foreach (var datei in aktuell.EnumerateFiles())
                    {
                        anzahl++;

                        // Länge kann fehlschlagen, wenn die Datei zwischendurch
                        // verschwindet – die Datei bleibt trotzdem gezählt.
                        try { bytes += datei.Length; }
                        catch { }
                    }
                }
                catch
                {
                    // Dieser Ordner ist nicht lesbar – die übrigen trotzdem zählen.
                }

                try
                {
                    foreach (var unter in aktuell.EnumerateDirectories())
                        offen.Push(unter);
                }
                catch
                {
                    // Unterordner nicht auflistbar – der Rest zählt weiter.
                }
            }

            return (anzahl, bytes);
        }

        /// <summary>
        /// Sammelt die verbliebenen Dateien, höchstens <paramref name="hoechstens"/> Stück.
        /// Null, wenn der Ordner fehlt.
        ///
        /// Bewusst Ordner für Ordner statt mit SearchOption.AllDirectories: Jener wirft
        /// bei einem einzigen unzugänglichen Unterordner (etwa .vs in Projektordnern)
        /// eine Ausnahme für den gesamten Durchlauf. Ein Ordner voller leerer Unterordner
        /// galt dadurch fälschlich als „nicht leer" — hier wird nur der betroffene
        /// Unterordner übersprungen.
        ///
        /// Versteckte und System-Dateien zählen mit: desktop.ini oder Thumbs.db sieht man
        /// im Explorer meist nicht, sie liegen aber sehr wohl im Ordner.
        /// </summary>
        internal static List<string>? ListeVerbleibendeDateien(string? ordner, int hoechstens)
        {
            if (string.IsNullOrWhiteSpace(ordner) || !Directory.Exists(ordner))
                return null;

            var gefunden = new List<string>();
            var offen = new Stack<string>();
            offen.Push(ordner);

            while (offen.Count > 0 && gefunden.Count < hoechstens)
            {
                string aktuell = offen.Pop();

                try
                {
                    foreach (var datei in Directory.EnumerateFiles(aktuell))
                    {
                        gefunden.Add(datei);
                        if (gefunden.Count >= hoechstens)
                            break;
                    }
                }
                catch
                {
                    // Dieser Ordner ist nicht lesbar – die übrigen trotzdem prüfen.
                }

                try
                {
                    foreach (var unter in Directory.EnumerateDirectories(aktuell))
                        offen.Push(unter);
                }
                catch
                {
                    // dito
                }
            }

            return gefunden;
        }

        /// <summary>
        /// Verschiebt einen Ordner samt leerer Unterstruktur in den Papierkorb.
        /// Prüft zur Sicherheit noch einmal selbst, ob er wirklich leer ist — zwischen
        /// Anzeige und Klick kann sich der Inhalt geändert haben.
        /// </summary>
        /// <param name="endgültigErlaubt">Bedeutung wie bei <see cref="Papierkorb.Wegräumen"/>.</param>
        /// <exception cref="PapierkorbVerweigertException">
        /// Windows hätte endgültig gelöscht; der Ordner liegt noch da. Wird nicht zu
        /// false geschluckt, damit die Meldung den wahren Grund nennen kann.
        /// </exception>
        internal static bool OrdnerInDenPapierkorb(string ordner, bool endgültigErlaubt)
        {
            if (!IstOrdnerLeer(ordner))
                return false;

            try
            {
                Papierkorb.Wegräumen(ordner, endgültigErlaubt);
                return true;
            }
            catch (Exception ex) when (ex is not PapierkorbVerweigertException)
            {
                return false;
            }
        }

        /// <summary>
        /// Warnt, wenn auf dem Laufwerk dieses Pfades vermutlich kein Papierkorb liegt.
        /// Liefert einen fertigen Absatz für die Rückfrage — oder <c>""</c>, wenn nichts
        /// dagegen spricht.
        ///
        /// Der Hintergrund: <c>RecycleOption.SendToRecycleBin</c> ist ein Wunsch, keine
        /// Zusage. Wo Windows keinen Papierkorb führt, löscht derselbe Aufruf sofort und
        /// endgültig — ohne Fehler und ohne Hinweis. Dann verspricht die Rückfrage etwas,
        /// das nicht eintritt, und das ist schlimmer, als gar nichts zu versprechen.
        ///
        /// Zwei Fälle sind sicher erkennbar:
        ///
        /// <b>Netzlaufwerke</b> haben grundsätzlich keinen Papierkorb.
        ///
        /// <b>Alles ausser NTFS.</b> Der Papierkorb setzt NTFS voraus. Grosse externe
        /// Platten sind oft exFAT formatiert, USB-Stöcke FAT32 — dort ist gelöscht
        /// gelöscht.
        ///
        /// <b>Verknüpfungen aufs Netz.</b> Ein lokaler Ordner kann als Symlink oder
        /// Junction auf eine Freigabe zeigen; dann wird dem Ziel gefolgt.
        ///
        /// NICHT erkannt wird die dritte Möglichkeit: Der Nutzer kann den Papierkorb je
        /// Laufwerk abschalten („Dateien sofort löschen"). Das stünde in der Registrierung
        /// unter BitBucket und wird hier nicht geprüft. Diesen Fall fängt erst
        /// <see cref="Papierkorb.Wegräumen"/> ab: Die Datei bleibt dann liegen, statt still
        /// endgültig gelöscht zu werden — ebenso eine, die grösser ist als der Papierkorb.
        /// </summary>
        internal static string PapierkorbWarnung(string pfad) => PapierkorbWarnung(pfad, 0);

        private static string PapierkorbWarnung(string pfad, int tiefe)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(pfad))
                {
                    return string.Empty;
                }

                string voll = OhneLangpfadPräfix(Path.GetFullPath(pfad));

                // UNC-Pfad (\\rechner\freigabe): DriveInfo kann damit nichts anfangen.
                if (voll.StartsWith(@"\\", StringComparison.Ordinal))
                {
                    return Warntext("Netzlaufwerke führen keinen Papierkorb.");
                }

                // Ein Ordner auf der lokalen Platte kann eine Verknüpfung auf das NAS sein
                // (Symlink oder Junction). Dann sagt der Laufwerksbuchstabe „NTFS, lokal",
                // gelöscht wird aber auf dem NAS — ohne Papierkorb. Gefolgt wird dem Ziel;
                // die Tiefe fängt Verknüpfungen ab, die im Kreis zeigen.
                if (tiefe < 8 && VerknüpfungsZiel(voll) is string ziel)
                {
                    return PapierkorbWarnung(ziel, tiefe + 1);
                }

                string? wurzel = Path.GetPathRoot(voll);
                if (string.IsNullOrEmpty(wurzel))
                {
                    return string.Empty;
                }

                var laufwerk = new DriveInfo(wurzel);
                if (!laufwerk.IsReady)
                {
                    return string.Empty;
                }

                if (laufwerk.DriveType == DriveType.Network)
                {
                    return Warntext("Netzlaufwerke führen keinen Papierkorb.");
                }

                if (!string.Equals(laufwerk.DriveFormat, "NTFS", StringComparison.OrdinalIgnoreCase))
                {
                    return Warntext($"Das Laufwerk ist mit {laufwerk.DriveFormat} formatiert, "
                                    + "und einen Papierkorb gibt es nur auf NTFS.");
                }

                return string.Empty;
            }
            catch (Exception)
            {
                // Unbekanntes oder nicht lesbares Laufwerk: lieber nicht warnen als falsch
                // warnen. Eine Warnung, die zu oft grundlos kommt, wird weggeklickt.
                return string.Empty;
            }
        }

        /// <summary>
        /// Folgt der ersten Verknüpfung auf dem Weg zu <paramref name="voll"/> und liefert
        /// den Pfad, auf den sie tatsächlich zeigt — oder null, wenn keine dabei ist.
        /// </summary>
        private static string? VerknüpfungsZiel(string voll)
        {
            string? wurzel = Path.GetPathRoot(voll);
            var stufen = new List<string>();

            for (string? d = File.Exists(voll) ? Path.GetDirectoryName(voll) : voll;
                 !string.IsNullOrEmpty(d) && !string.Equals(d, wurzel, StringComparison.OrdinalIgnoreCase);
                 d = Path.GetDirectoryName(d))
            {
                stufen.Add(d);
            }

            // Von oben nach unten: Die oberste Verknüpfung bestimmt, wo alles darunter liegt.
            for (int i = stufen.Count - 1; i >= 0; i--)
            {
                if (new DirectoryInfo(stufen[i]).LinkTarget is not string ziel)
                {
                    continue;
                }

                ziel = OhneLangpfadPräfix(ziel);

                // Relative Ziele (bei Symlinks erlaubt) beziehen sich auf den Elternordner.
                if (!Path.IsPathRooted(ziel))
                {
                    ziel = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(stufen[i]) ?? string.Empty, ziel));
                }

                return ziel + voll.Substring(stufen[i].Length);
            }

            return null;
        }

        /// <summary>
        /// Nimmt die Kernel-Schreibweisen ab: <c>\\?\C:\…</c> und <c>\??\C:\…</c> sind
        /// lokale Pfade, <c>\\?\UNC\…</c> und <c>\??\UNC\…</c> Freigaben im Netz.
        /// Junctions liefern ihr Ziel in dieser Form.
        /// </summary>
        private static string OhneLangpfadPräfix(string pfad)
        {
            foreach (string präfix in new[] { @"\\?\", @"\??\" })
            {
                if (!pfad.StartsWith(präfix, StringComparison.Ordinal))
                {
                    continue;
                }

                string rest = pfad.Substring(präfix.Length);
                return rest.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase)
                    ? @"\\" + rest.Substring(4)
                    : rest;
            }

            return pfad;
        }

        /// <summary>
        /// Absatz für die Rückfrage, wenn es keinen Papierkorb gibt. Die Rückfrage selbst
        /// fragt dann nach endgültigem Löschen und lässt die Anleitung zum Zurückholen weg.
        /// Die Warnung darf nicht unter „Nichts wird endgültig gelöscht" stehen — sie
        /// widerspräche dem Satz direkt darüber.
        /// </summary>
        private static string Warntext(string grund) =>
            "\n\nACHTUNG — hier gibt es keinen Papierkorb:\n"
            + grund + "\n"
            + "Gelöscht ist sofort und endgültig gelöscht, es gibt keinen Weg zurück.";

        /// <summary>
        /// Verschiebt eine Datei in den Papierkorb (bewusst kein endgültiges Löschen).
        /// Bei kurzzeitiger Sperre wird wiederholt, statt sofort aufzugeben.
        /// </summary>
        /// <param name="endgültigErlaubt">Bedeutung wie bei <see cref="Papierkorb.Wegräumen"/>.</param>
        /// <exception cref="PapierkorbVerweigertException">
        /// Windows hätte endgültig gelöscht; die Datei liegt noch da.
        /// </exception>
        internal static void InDenPapierkorb(string datei, bool endgültigErlaubt)
        {
            for (int versuch = 1; ; versuch++)
            {
                try
                {
                    Papierkorb.Wegräumen(datei, endgültigErlaubt);
                    return;
                }

                // Eine Verweigerung ist keine Sperre — ein zweiter Versuch käme zum
                // selben Ergebnis.
                catch (IOException ex) when (ex is not PapierkorbVerweigertException && versuch < LeseVersuche)
                {
                    Thread.Sleep(LesePauseMs);
                }
                catch (UnauthorizedAccessException) when (versuch < LeseVersuche)
                {
                    Thread.Sleep(LesePauseMs);
                }
            }
        }
    }
}
