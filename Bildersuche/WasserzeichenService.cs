using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TestImage.Bildersuche
{
    /// <summary>Befund zu einem einzelnen Bild.</summary>
    public sealed class WasserzeichenBefund
    {
        public string Pfad { get; set; } = string.Empty;

        /// <summary>Übereinstimmung mit der gelernten Maske, −1 … +1.</summary>
        public float Aehnlichkeit { get; set; }

        /// <summary>True, wenn die Übereinstimmung über der Schwelle liegt.</summary>
        public bool HatSichtbares { get; set; }

        /// <summary>Name des Musters, das am besten passte. Leer, wenn keines passte.</summary>
        public string MaskenName { get; set; } = string.Empty;

        /// <summary>
        /// Schwelle, gegen die verglichen wurde — die des jeweiligen Musters. Ohne sie
        /// wäre die Ähnlichkeit nicht einzuordnen, da jedes Muster seine eigene hat.
        /// </summary>
        public float VerwendeteSchwelle { get; set; }

        /// <summary>
        /// Kennung des Musters hinter <see cref="MaskenName"/>. Der Name allein genügt
        /// nicht: Nach dem Dazulernen heisst das Muster noch gleich, ist aber ein anderes.
        /// </summary>
        public string MaskenKennung { get; set; } = string.Empty;

        /// <summary>
        /// Kennung des Musterstands, gegen den dieses Bild geprüft wurde. Leer, wenn die
        /// Prüfung noch aussteht oder der Befund älter ist als diese Angabe.
        /// </summary>
        public string Stand { get; set; } = string.Empty;

        /// <summary>Dateigrösse bei der Prüfung; mit <see cref="Geaendert"/> der Nachweis, dass es noch dasselbe Bild ist.</summary>
        public long Groesse { get; set; }

        /// <summary>Änderungszeit der Datei (UTC-Ticks) bei der Prüfung.</summary>
        public long Geaendert { get; set; }

        /// <summary>Gefundene Metadaten-Markierungen (Autor, Copyright, XMP, C2PA …).</summary>
        public List<string> MetadatenHinweise { get; set; } = new();

        public bool HatMetadaten => MetadatenHinweise.Count > 0;

        public bool HatIrgendetwas => HatSichtbares || HatMetadaten;

        /// <summary>Kurzbegründung für den Tooltip am Badge.</summary>
        public string Begruendung()
        {
            var teile = new List<string>();

            if (HatSichtbares)
            {
                string muster = string.IsNullOrWhiteSpace(MaskenName) ? "Wasserzeichen" : MaskenName;
                teile.Add($"Sichtbares Wasserzeichen erkannt – Muster „{muster}“ ({Aehnlichkeit * 100f:F0} % Übereinstimmung)");
            }

            teile.AddRange(MetadatenHinweise);

            return teile.Count == 0 ? "Keine Markierung gefunden" : string.Join("\n", teile);
        }
    }

    /// <summary>Ergebnis eines Prüflaufs über einen Ordner, auch eines abgebrochenen.</summary>
    internal sealed class WasserzeichenPruefung
    {
        /// <summary>Alle bekannten Befunde des Ordners, übernommene wie frische.</summary>
        public Dictionary<string, WasserzeichenBefund> Befunde { get; init; } =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>In diesem Lauf tatsächlich geprüfte Bilder.</summary>
        public int Geprueft { get; init; }

        /// <summary>Nach einem Abbruch noch ausstehende Bilder; 0, wenn der Lauf durchkam.</summary>
        public int Offen { get; init; }
    }

    /// <summary>
    /// Prüft Bilder auf Wasserzeichen — sichtbar aufgeprägte über die gelernte
    /// <see cref="WasserzeichenMaske"/>, unsichtbare über <see cref="MetadatenPruefer"/>.
    /// Die Befunde liegen als Seitendatei neben dem CLIP-Index, damit das Fremdprojekt
    /// ImageMatching.Core unverändert bleibt.
    /// </summary>
    internal static class WasserzeichenService
    {
        /// <summary>Befunddatei je Bildordner.</summary>
        internal const string CacheDateiName = ".bildwasserzeichen.json";

        /// <summary>
        /// Sammlung der gelernten Muster, gilt anwendungsweit (nicht je Ordner).
        /// Mehrzahl, weil ein Anbieter durchaus mehrere Zeichentypen verwendet —
        /// DeviantArt etwa mindestens drei.
        /// </summary>
        internal const string MaskenDateiName = "wasserzeichen.masken.json";

        /// <summary>Einzelmaske der ersten Fassung. Wird beim ersten Laden übernommen.</summary>
        internal const string MaskenDateiNameAlt = "wasserzeichen.maske.json";

        /// <summary>
        /// Ab dieser Korrelation gilt ein Wasserzeichen als erkannt.
        ///
        /// Eingemessen an 32 DeviantArt-Bildern gegen 120 unmarkierte: Treffer lagen
        /// bei 0,154 … 0,279, unmarkierte Bilder bei −0,071 … 0,050. Der Wert liegt
        /// mittig in dieser Lücke und trennte beide Mengen fehlerfrei.
        /// </summary>
        internal const float Schwelle = 0.10f;

        private static List<WasserzeichenMaske>? _masken;

        internal static string MaskenPfad => Datenordner.Datei(MaskenDateiName);

        private static string MaskenPfadAlt => Datenordner.Datei(MaskenDateiNameAlt);

        /// <summary>Alle gelernten Muster. Ohne mindestens eines greift nur die Metadatenprüfung.</summary>
        internal static IReadOnlyList<WasserzeichenMaske> Masken => HoleMasken();

        /// <summary>Mindestens ein Muster vorhanden?</summary>
        internal static bool MaskeVorhanden => HoleMasken().Count > 0;

        /// <summary>
        /// Mindestens ein Muster, das beim Prüfen herangezogen wird. Ohne das wird zwar
        /// geprüft, aber jedes Bild fällt durch.
        /// </summary>
        internal static bool VerwendbaresMusterVorhanden => HoleMasken().Any(m => m.IstVerwendbar);

        /// <summary>Mindestens ein Muster, das die Belegt-Grenze erreicht.</summary>
        internal static bool BelegtesMusterVorhanden => HoleMasken().Any(m => m.IstBelegt);

        /// <summary>Namen der Muster, die beim Prüfen übersprungen werden — nur die nie nachgemessenen.</summary>
        internal static IReadOnlyList<string> UebersprungeneMuster =>
            HoleMasken().Where(m => !m.IstVerwendbar).Select(m => m.Name).ToList();

        /// <summary>
        /// Namen der Muster, die zwar mitprüfen, aber die Belegt-Grenze noch nicht
        /// erreichen. Sie finden weniger und gelegentlich daneben — das gehört gesagt,
        /// ohne sie deshalb abzuschalten.
        /// </summary>
        internal static IReadOnlyList<string> SchwacheMuster =>
            HoleMasken().Where(m => m.IstVerwendbar && !m.IstBelegt).Select(m => m.Name).ToList();

        /// <summary>Summe der Bilder, aus denen die Muster gelernt wurden.</summary>
        internal static int MaskenGrundmenge => HoleMasken().Sum(m => m.Grundmenge);

        private static List<WasserzeichenMaske> HoleMasken()
        {
            if (_masken is null)
            {
                _masken = LadeMasken();

                // Einzelmaske der ersten Fassung übernehmen, damit ein bereits
                // gelerntes Muster beim Umstieg nicht verlorengeht.
                if (_masken.Count == 0 && File.Exists(MaskenPfadAlt))
                {
                    var alt = WasserzeichenMaske.Laden(MaskenPfadAlt);
                    if (alt is not null)
                    {
                        alt.Name = string.IsNullOrWhiteSpace(alt.Name) ? "Muster 1" : alt.Name;
                        _masken.Add(alt);
                        SpeichereMasken(_masken);
                    }
                }
            }

            return _masken;
        }

        /// <summary>Erzwingt das Neuladen, nachdem sich die Muster geändert haben.</summary>
        internal static void MaskeVergessen() => _masken = null;

        #region Muster lernen und verwalten

        /// <summary>
        /// Lernt ein Muster aus einem Ordner, in dem <b>alle</b> Bilder denselben
        /// Zeichentyp tragen, und legt es unter <paramref name="name"/> in der Sammlung
        /// ab. Ein gleichnamiges Muster wird ersetzt — nochmal lernen heisst auffrischen.
        /// </summary>
        /// <returns>Anzahl der verwendeten Bilder, 0 bei Misserfolg.</returns>
        /// <param name="bereich">
        /// Stelle im Bild, an der das Zeichen sitzt. Wird im Muster gespeichert und beim
        /// Prüfen wieder verwendet — ein Zeichen oben rechts findet man nicht, wenn man
        /// in der Bildmitte sucht.
        /// </param>
        internal static async Task<int> LerneMaskeAsync(
            string ordner,
            string name,
            WasserzeichenBereich bereich,
            IProgress<(int Erledigt, int Gesamt)>? fortschritt,
            CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(ordner) || !Directory.Exists(ordner))
                return 0;

            var dateien = SammleBilder(ordner);
            if (dateien.Count < 5)
                return 0;

            string grundName = string.IsNullOrWhiteSpace(name) ? "Muster" : name.Trim();

            var ergebnis = await Task.Run(
                () => LerneUndTeile(dateien, bereich, fortschritt, token), token).ConfigureAwait(false);

            if (ergebnis.Count == 0)
                return 0;

            var alle = HoleMasken();

            // Gleichnamige ersetzen – auch die nummerierten aus einem früheren Lauf.
            alle.RemoveAll(m => string.Equals(m.Name, grundName, StringComparison.OrdinalIgnoreCase)
                             || m.Name.StartsWith(grundName + " ", StringComparison.OrdinalIgnoreCase));

            if (ergebnis.Count == 1)
            {
                ergebnis[0].Name = grundName;
                LetzteLernMeldung = string.Empty;
            }
            else
            {
                for (int i = 0; i < ergebnis.Count; i++)
                    ergebnis[i].Name = $"{grundName} {i + 1}";

                LetzteLernMeldung =
                    $" Der Ordner enthielt zweierlei Zeichen – aufgeteilt in "
                    + string.Join(" und ", ergebnis.Select(m => $"„{m.Name}“ ({m.Grundmenge})"))
                    + ".";
            }

            alle.AddRange(ergebnis);
            SpeichereMasken(alle);

            return ergebnis.Sum(m => m.Grundmenge);
        }

        /// <summary>Zusatz zur Statusmeldung des letzten Lernvorgangs; leer, wenn nichts zu sagen war.</summary>
        internal static string LetzteLernMeldung { get; private set; } = string.Empty;

        /// <summary>
        /// Anteil der Bilder eines Ordners, die zu einem vorhandenen Muster passen müssen,
        /// damit der Ordner als <b>dasselbe Zeichen</b> gilt und dort dazugelernt wird.
        ///
        /// Nicht alle, sondern eine deutliche Mehrheit: In einem echten Ordner sind
        /// erfahrungsgemäss einzelne Bilder ohne Zeichen dabei, und ein einzelnes davon
        /// darf die Zuordnung nicht kippen. Umgekehrt ist ein fremder Zeichentyp weit von
        /// diesem Wert entfernt — er liegt beim Prüfen nahe null.
        /// </summary>
        private const double ZuordnungsAnteil = 0.6;

        /// <summary>
        /// Lernt aus einem Ordner und ordnet ihn dabei selbst ein: Passen seine Bilder zu
        /// einem bereits gelernten Muster, wird dieses <b>ergänzt</b>; sonst entsteht ein
        /// neues.
        ///
        /// Das ist der Weg zum gemeinsamen Muster. Was in allen Ordnern gleich aussieht,
        /// behält sein Gewicht; was je Ordner wechselt, verliert es. Die Prüfung davor ist
        /// dabei kein Beiwerk: Ein Anbieter verwendet durchaus mehrere Zeichentypen ohne
        /// Gemeinsamkeit — DeviantArt allein drei. Würde man die blind zusammenrechnen,
        /// entstünde ein Muster, das keines davon mehr erkennt.
        /// </summary>
        /// <returns>
        /// Name des betroffenen Musters, seine neue Grundmenge, ob es neu angelegt wurde,
        /// sowie der Stand <b>davor</b> — Bilderzahl und Trennschärfe des ergänzten
        /// Musters. Beim neuen Muster sind die beiden 0 und <c>null</c>. Name leer und
        /// Anzahl 0 heisst: zu wenige oder unlesbare Bilder.
        /// </returns>
        internal static async Task<(string Name, int Bilder, bool IstNeu,
                                    int VorherBilder, float? VorherTrennschaerfe)>
            ErgaenzeOderLerneAsync(
                string ordner,
                string name,
                WasserzeichenBereich bereich,
                IProgress<(int Erledigt, int Gesamt)>? fortschritt,
                CancellationToken token)
        {
            // Zurücksetzen, sonst hinge der Hinweis eines früheren Fehlversuchs auch an
            // einem Lauf, der gar nichts zu speichern hatte.
            LetzterSpeicherFehler = string.Empty;

            if (string.IsNullOrWhiteSpace(ordner) || !Directory.Exists(ordner))
                return (string.Empty, 0, false, 0, null);

            var dateien = SammleBilder(ordner);
            if (dateien.Count < 5)
                return (string.Empty, 0, false, 0, null);

            // Grund, falls eine mögliche Ergänzung abgelehnt wurde. Wird der Meldung
            // angehängt — sonst taucht unerklärt ein zweites Muster auf.
            string abgelehnt = string.Empty;

            // Muster aus Dateien vor dieser Erweiterung tragen keine Summen und können
            // nicht fortgeschrieben werden. Sie stehen hier gar nicht erst zur Wahl.
            var erweiterbare = HoleMasken().Where(m => m.KannErweitertWerden).ToList();

            if (erweiterbare.Count > 0)
            {
                var (beste, felder) = await Task.Run(
                    () => SucheBestesMuster(dateien, erweiterbare, fortschritt, token), token)
                    .ConfigureAwait(false);

                if (beste is not null && felder is not null)
                {
                    var erweitert = beste.Erweitere(felder);

                    // Die Nutzenprüfung sitzt hier, unmittelbar vor dem Speichern, und
                    // damit im gemeinsamen Weg beider Zweige. Lohnt es nicht, entsteht
                    // unten ein eigenes Muster — der Ordner geht also nicht verloren, er
                    // reisst nur kein anderes mit herunter.
                    if (erweitert is not null && ErgaenzungLohnt(beste, erweitert, out abgelehnt))
                    {
                        var alle = HoleMasken();
                        int platz = alle.IndexOf(beste);
                        if (platz >= 0)
                            alle[platz] = erweitert;
                        else
                            alle.Add(erweitert);

                        SpeichereMasken(alle);

                        LetzteLernMeldung = string.Empty;

                        return (erweitert.Name, erweitert.Grundmenge, false,
                                beste.Grundmenge, beste.Trennschaerfe);
                    }
                }
            }

            int anzahl = await LerneMaskeAsync(ordner, name, bereich, fortschritt, token)
                .ConfigureAwait(false);

            // Nach LerneMaskeAsync anhängen, nicht davor: Die Methode setzt die Meldung
            // selbst (Aufteilung in zwei Muster) und würde einen früheren Text überschreiben.
            if (abgelehnt.Length > 0)
                LetzteLernMeldung = (" " + abgelehnt + " Deshalb ein eigenes Muster."
                                     + LetzteLernMeldung).TrimEnd();

            return anzahl > 0 ? (name, anzahl, true, 0, null) : (string.Empty, 0, false, 0, null);
        }

        /// <summary>
        /// Sucht das Muster, zu dem die Bilder des Ordners am besten passen — und gibt die
        /// dabei berechneten Merkmalsfelder gleich mit zurück, weil das Dazulernen sie
        /// unmittelbar wieder braucht.
        ///
        /// Die Felder hängen an Vorverarbeitung und Bildstelle des jeweiligen Musters, ein
        /// Zeichen oben rechts wird in der Bildmitte nicht gefunden. Deshalb je Kombination
        /// aus beidem ein eigener Durchgang — bei gleichartigen Mustern also nur einer.
        /// </summary>
        private static (WasserzeichenMaske? Beste, List<float[]>? Felder) SucheBestesMuster(
            List<string> dateien,
            List<WasserzeichenMaske> masken,
            IProgress<(int Erledigt, int Gesamt)>? fortschritt,
            CancellationToken token)
        {
            WasserzeichenMaske? beste = null;
            List<float[]>? besteFelder = null;
            double besterAnteil = 0;

            // Zweite Wahl: ein noch nicht belegtes Muster, das durch diesen Ordner
            // messbar besser wird. Es braucht einen eigenen Weg, weil seine Schwelle
            // nichts taugt — sie liegt auf der Untergrenze, und ob 60 % des Ordners sie
            // reissen, ist dort Zufall. Ohne das entstünde bei jedem Ordner ein neues
            // schwaches Muster, und genau die Bilder, die zusammengehören, kämen nie
            // zusammen — obwohl das Sammeln bei einem schwachen Zeichen der einzige Weg
            // ist (die Trennschärfe wächst mit √n).
            WasserzeichenMaske? kandidat = null;
            List<float[]>? kandidatFelder = null;
            double besterZuwachs = 0;

            foreach (var gruppe in masken.GroupBy(m => (m.Modus, m.Bereich)))
            {
                var felder = new List<float[]>(dateien.Count);

                for (int i = 0; i < dateien.Count; i++)
                {
                    token.ThrowIfCancellationRequested();

                    var feld = WasserzeichenMaske.Merkmalsfeld(
                        dateien[i], gruppe.Key.Modus, gruppe.Key.Bereich);

                    if (feld is not null)
                        felder.Add(feld);

                    fortschritt?.Report((i + 1, dateien.Count));
                }

                if (felder.Count < 5)
                    continue;

                foreach (var maske in gruppe)
                {
                    if (maske.IstBelegt)
                    {
                        float schwelle = maske.Schwelle > 0f ? maske.Schwelle : Schwelle;
                        int passend = felder.Count(f => maske.Pruefe(f) >= schwelle);
                        double anteil = (double)passend / felder.Count;

                        if (anteil >= ZuordnungsAnteil && anteil > besterAnteil)
                        {
                            besterAnteil = anteil;
                            beste = maske;
                            besteFelder = felder;
                        }

                        continue;
                    }

                    double erreicht = BewerteErgaenzung(maske, felder);

                    if (erreicht > besterZuwachs)
                    {
                        besterZuwachs = erreicht;
                        kandidat = maske;
                        kandidatFelder = felder;
                    }
                }
            }

            // Ein belegtes Muster hat Vorrang: Dort ist bewiesen, dass der Ordner
            // dasselbe Zeichen trägt, nicht nur, dass er dem Muster guttut.
            return beste is not null ? (beste, besteFelder) : (kandidat, kandidatFelder);
        }

        /// <summary>
        /// Trennschärfe, die ein noch schwaches Muster mit diesem Ordner erreicht —
        /// 0, wenn sich gar kein Muster bilden lässt. <b>Nur zur Auswahl</b>, ob dieser
        /// Ordner zu diesem Muster gehört; ob die Ergänzung sich lohnt, entscheidet
        /// danach <see cref="ErgaenzungLohnt"/> für alle Wege gleich.
        /// </summary>
        private static double BewerteErgaenzung(WasserzeichenMaske maske, List<float[]> felder)
        {
            if (!maske.KannErweitertWerden || maske.Trennschaerfe is not { } alt || alt <= 0f)
                return 0;

            var probe = maske.Erweitere(felder);
            return probe?.Trennschaerfe ?? 0;
        }

        /// <summary>
        /// Lohnt sich die Ergänzung, oder verwässert sie das Muster?
        ///
        /// Diese Prüfung gilt für <b>jede</b> Ergänzung. Sie stand vorher nur im Zweig
        /// der schwachen Muster, und damit war ausgerechnet dort keine, wo am meisten zu
        /// verlieren ist: Belegte Muster wurden allein über die 60-%-Regel zugeordnet und
        /// anschliessend ungeprüft gespeichert. Die 60-%-Regel beantwortet aber „gehört
        /// der Ordner zu diesem Zeichen?" — nicht „wird das Muster dadurch besser?". Ein
        /// zugehöriger Ordner kann trotzdem überwiegend Rauschen mitbringen. Genau so ist
        /// ein Muster von 0,288 (n=38) über mehrere je einzeln unauffällige Schritte auf
        /// 0,155 (n=212) heruntergewandert.
        ///
        /// Verlangt wird nur, dass die Signalrate nicht deutlich <b>fällt</b>. Das klingt
        /// milde, trennt aber sauber, und ein strengeres Mass wäre nachweislich falsch:
        ///
        /// Ein Ordner desselben Künstlers bringt den vollen Zuwachs (16 + 19 Bilder:
        /// 0,041 → 0,058 bei 0,061 Erwartung). Ein Ordner eines <i>anderen</i> Künstlers
        /// mit demselben Zeichen bringt zunächst fast nichts (35 + 29 Bilder:
        /// 0,058 → 0,059), weil der Künstlerschriftzug des ersten dabei wegmittelt,
        /// während erst das gemeinsame Logo übrig bleibt. Es lohnt sich trotzdem:
        /// Über sechs Ordner von vier Künstlern hinweg wuchs ein gemeinsames Muster
        /// durchgehend weiter, 0,037 bei 16 Bildern auf 0,077 bei 118 — nur mit
        /// r/√n ≈ 0,0071 statt 0,010. Eine Regel, die den vollen Zuwachs verlangt, würde
        /// genau diesen Weg abschneiden — und er ist der einzige, wenn je Künstler nur
        /// rund 20 Bilder vorliegen.
        ///
        /// Ein fremdes Zeichen fällt dagegen klar durch: derselbe Versuch mit dem
        /// Eckbanner-Ordner ergab 0,041 → 0,012, also ein Fünftel. Zwischen einem
        /// Fünftel und „bleibt ungefähr stehen" liegt genug Platz.
        /// </summary>
        private static bool ErgaenzungLohnt(
            WasserzeichenMaske alt, WasserzeichenMaske erweitert, out string begruendung)
        {
            begruendung = string.Empty;

            // Nie nachgemessen: Es gibt nichts zu vergleichen, also auch nichts zu
            // verhindern. Solche Muster müssen ohnehin einmal neu gelernt werden.
            if (alt.Trennschaerfe is not { } vorher || vorher <= 0f
                || erweitert.Trennschaerfe is not { } nachher)
                return true;

            // Ratsche: Ein belegtes Muster darf durch eine Ergänzung nicht unbelegt
            // werden. Sonst kostet ein einziger Ordner die Erkennung, die vorher
            // nachweislich da war.
            //
            // Diese Bedingung stand schon einmal hier, aber innerhalb der Bewertung, die
            // nur für nicht belegte Muster lief — sie konnte also nie zutreffen.
            if (alt.IstBelegt && !erweitert.IstBelegt)
            {
                begruendung = $"Das Muster wäre dadurch unter die Belegt-Grenze gefallen "
                            + $"({vorher * 100f:0.0} % → {nachher * 100f:0.0} %).";
                return false;
            }

            // Verglichen wird die Signalrate r/√n, nicht der rohe Wert. Der Wert muss bei
            // gleichem Zeichen ohnehin mit √n wachsen; ein Ordner, der die Bilderzahl
            // verdreifacht und den Wert nur hält, hat nichts beigetragen, sondern
            // verdünnt. Die Rate ist gegen die Bilderzahl unempfindlich und trennt
            // sauber: gemessen an sieben Ergänzungen lag sie bei gleichem Zeichen
            // zwischen 0,76 und 1,16 der bisherigen, bei fremdem Zeichen bei 0,48 und 0,51.
            double rateAlt = vorher / Math.Sqrt(alt.Grundmenge);
            double rateNeu = nachher / Math.Sqrt(erweitert.Grundmenge);

            if (rateNeu >= rateAlt * ErgaenzungMindestanteil)
                return true;

            begruendung = $"Der Ordner hätte das Muster verwässert – Signalrate {rateNeu / rateAlt:0.00}× "
                        + $"(nötig {ErgaenzungMindestanteil:0.00}×), Trennschärfe "
                        + $"{vorher * 100f:0.0} % → {nachher * 100f:0.0} % bei "
                        + $"{alt.Grundmenge} → {erweitert.Grundmenge} Bildern.";
            return false;
        }

        /// <summary>
        /// Anteil der bisherigen Signalrate, den ein ergänzter Ordner mindestens halten
        /// muss. Gemessen: gleiches Zeichen 0,76 … 1,16, fremdes Zeichen 0,48 … 0,51 —
        /// dazwischen ist reichlich Platz.
        /// </summary>
        private const double ErgaenzungMindestanteil = 0.75;

        /// <summary>
        /// Mindestabstand zwischen eigener und fremder Übereinstimmung, damit eine
        /// Aufteilung als bewiesen gilt.
        ///
        /// Gemessen an einem Ordner mit zwei Zeichen: 0,214 gegen 0,003 und 0,196 gegen
        /// 0,003 — der Abstand lag also bei rund 0,20. Bei sortenreinem Material passen
        /// beide Hälften auf beides, der Abstand geht gegen null. Ein Zehntel ist deshalb
        /// weit genug von beiden Fällen entfernt.
        /// </summary>
        private const float TrennAbstand = 0.10f;

        /// <summary>
        /// Lernt aus dem Ordner und teilt auf, wenn darin zweierlei Zeichen stecken.
        ///
        /// Warum nicht einfach an der grössten Lücke schneiden: Die Messung an echtem
        /// Material zeigte nur eine Lücke von 1,0 Prozentpunkten in einem einzigen
        /// breiten Berg — kein verlässliches Kriterium. Der Schnitt wird deshalb nur
        /// versuchsweise gemacht und danach <b>überprüft</b>: Passt jede Hälfte deutlich
        /// besser zu ihrem eigenen Muster als zum anderen, war es wirklich zweierlei.
        /// Sonst bleibt es beim einen Muster.
        /// </summary>
        private static List<WasserzeichenMaske> LerneUndTeile(
            List<string> dateien,
            WasserzeichenBereich bereich,
            IProgress<(int Erledigt, int Gesamt)>? fortschritt,
            CancellationToken token)
        {
            var leer = new List<WasserzeichenMaske>();

            // Bei „alle Bereiche" zuerst die Stelle finden – danach steht sie fest.
            if (bereich == WasserzeichenBereich.Alle)
            {
                var beste = LerneBesteStelle(dateien, fortschritt, token);
                if (beste is null) return leer;
                bereich = beste.Bereich;
            }

            // Merkmalsfelder einmal berechnen. Alles Weitere rechnet nur noch darauf –
            // kein Bild wird ein zweites Mal von der Platte geholt.
            var felder = new List<float[]>(dateien.Count);
            for (int i = 0; i < dateien.Count; i++)
            {
                token.ThrowIfCancellationRequested();

                var feld = WasserzeichenMaske.Merkmalsfeld(
                    dateien[i], WasserzeichenVorverarbeitung.Hochpass, bereich);

                if (feld is not null)
                    felder.Add(feld);

                fortschritt?.Report((i + 1, dateien.Count));
            }

            var basis = WasserzeichenMaske.LerneAusFeldern(
                felder, WasserzeichenVorverarbeitung.Hochpass, bereich);

            if (basis is null) return leer;

            var geteilt = VersucheAufteilung(basis, felder, bereich, token);
            return geteilt ?? new List<WasserzeichenMaske> { basis };
        }

        /// <summary>
        /// Versucht die Aufteilung und gibt sie nur zurück, wenn die Kreuzprüfung sie
        /// bestätigt. <c>null</c> heisst: eine Sorte, beim Grundmuster bleiben.
        /// </summary>
        private static List<WasserzeichenMaske>? VersucheAufteilung(
            WasserzeichenMaske basis,
            List<float[]> felder,
            WasserzeichenBereich bereich,
            CancellationToken token)
        {
            if (felder.Count < 12)
                return null;   // zu wenig, um zwei brauchbare Muster daraus zu machen

            var bewertet = felder
                .Select(f => (Feld: f, Wert: basis.Pruefe(f)))
                .OrderBy(p => p.Wert)
                .ToList();

            // Grösste Lücke im mittleren Bereich – Ausreisser an den Rändern zählen nicht.
            int von = (int)(bewertet.Count * 0.10);
            int bis = (int)(bewertet.Count * 0.90);

            float besteLuecke = 0;
            int schnitt = -1;

            for (int i = von; i < bis && i + 1 < bewertet.Count; i++)
            {
                float luecke = bewertet[i + 1].Wert - bewertet[i].Wert;
                if (luecke > besteLuecke) { besteLuecke = luecke; schnitt = i; }
            }

            if (schnitt < 0) return null;

            var unten = bewertet.Take(schnitt + 1).Select(p => p.Feld).ToList();
            var oben = bewertet.Skip(schnitt + 1).Select(p => p.Feld).ToList();

            if (unten.Count < 5 || oben.Count < 5)
                return null;

            token.ThrowIfCancellationRequested();

            var maskeA = WasserzeichenMaske.LerneAusFeldern(oben, WasserzeichenVorverarbeitung.Hochpass, bereich);
            var maskeB = WasserzeichenMaske.LerneAusFeldern(unten, WasserzeichenVorverarbeitung.Hochpass, bereich);

            if (maskeA is null || maskeB is null)
                return null;

            // Kreuzprüfung: Jede Hälfte muss zu ihrem eigenen Muster deutlich besser
            // passen als zum anderen. Bei sortenreinem Material passt beides auf beides,
            // die Abstände gehen gegen null und die Aufteilung wird verworfen.
            //
            // Der eigene Wert wird dabei ohne Selbstbewertung gemessen — siehe
            // EigenwertOhneSelbstbewertung. Nicht oben.Average(f => maskeA.Pruefe(f)):
            // Ein Muster aus wenigen Bildern hat deren Motivrauschen eingebacken und
            // erkennt genau diese Bilder wieder. Gemessen an 19 sortenreinen
            // DeviantArt-Bildern: eigen 0,32 gegen fremd 0,007 — „bewiesen", obwohl alle
            // dasselbe Zeichen tragen. Der Ordner zerfiele in zwei Muster mit Schwellen
            // von 0,33 und 0,21, die danach nichts mehr finden. Ohne Selbstbewertung
            // bleiben 0,04 und −0,01 übrig, und es bleibt richtigerweise bei einem Muster.
            double aFremd = oben.Average(f => (double)maskeB.Pruefe(f));
            double bFremd = unten.Average(f => (double)maskeA.Pruefe(f));
            double aEigen = EigenwertOhneSelbstbewertung(oben, bereich);
            double bEigen = EigenwertOhneSelbstbewertung(unten, bereich);

            bool bewiesen = (aEigen - aFremd) >= TrennAbstand
                         && (bEigen - bFremd) >= TrennAbstand;

            return bewiesen ? new List<WasserzeichenMaske> { maskeA, maskeB } : null;
        }

        /// <summary>
        /// Wie gut eine Hälfte zu ihrem eigenen Muster passt — gemessen an Bildern, die
        /// beim Lernen dieses Musters <b>nicht</b> dabei waren (leave-one-out).
        ///
        /// Der Gegenwert („fremd") braucht das nicht: Das andere Muster kennt diese Bilder
        /// ohnehin nicht. Erst dadurch werden beide Zahlen vergleichbar.
        /// </summary>
        /// <remarks>
        /// Nicht jedes Bild einzeln, sondern höchstens <see cref="LooStichprobe"/> gleichmässig
        /// verteilte: Jede Auslassung kostet ein neu gemitteltes Muster, das wäre sonst
        /// quadratisch in der Bilderzahl. Ein Dutzend Stichproben genügt für einen
        /// Mittelwert, der nur gegen eine Schwelle verglichen wird.
        ///
        /// Bleiben nach dem Auslassen weniger als fünf Bilder, entsteht kein Muster
        /// (<c>LerneAusFeldern</c> liefert dann null). Der Rückgabewert 0 heisst in dem
        /// Fall „nicht belegbar" – die Aufteilung unterbleibt, und das ist bei einer
        /// Handvoll Bildern auch richtig.
        /// </remarks>
        private static double EigenwertOhneSelbstbewertung(
            List<float[]> haelfte, WasserzeichenBereich bereich)
        {
            int schritt = Math.Max(1, haelfte.Count / LooStichprobe);

            double summe = 0;
            int gezaehlt = 0;
            var ohne = new List<float[]>(haelfte.Count);

            for (int k = 0; k < haelfte.Count; k += schritt)
            {
                ohne.Clear();
                for (int i = 0; i < haelfte.Count; i++)
                {
                    if (i != k)
                        ohne.Add(haelfte[i]);
                }

                var maske = WasserzeichenMaske.LerneAusFeldern(
                    ohne, WasserzeichenVorverarbeitung.Hochpass, bereich);

                if (maske is null)
                    continue;

                summe += maske.Pruefe(haelfte[k]);
                gezaehlt++;
            }

            return gezaehlt == 0 ? 0 : summe / gezaehlt;
        }

        /// <summary>Höchstzahl ausgelassener Bilder je Hälfte – hält die Kreuzprüfung linear.</summary>
        private const int LooStichprobe = 12;

        /// <summary>
        /// Lernt an allen fünf Stellen und behält die mit dem deutlichsten Muster.
        ///
        /// Der Vergleich läuft über <see cref="WasserzeichenMaske.MusterStaerke"/>: Wo
        /// wirklich ein Zeichen liegt, bleibt nach dem Mitteln Struktur übrig; eine leere
        /// Ecke wird flach. Am Ende trägt die Maske die gefundene Stelle, die Prüfung
        /// kostet also nicht mehr als sonst.
        /// </summary>
        private static WasserzeichenMaske? LerneBesteStelle(
            List<string> dateien,
            IProgress<(int Erledigt, int Gesamt)>? fortschritt,
            CancellationToken token)
        {
            var stellen = new[]
            {
                WasserzeichenBereich.Mitte,
                WasserzeichenBereich.ObenLinks,
                WasserzeichenBereich.ObenRechts,
                WasserzeichenBereich.UntenLinks,
                WasserzeichenBereich.UntenRechts
            };

            WasserzeichenMaske? beste = null;
            double besteStaerke = double.NegativeInfinity;

            int gesamt = dateien.Count * stellen.Length;

            for (int i = 0; i < stellen.Length; i++)
            {
                token.ThrowIfCancellationRequested();

                // Fortschritt über alle Durchgänge hinweg zählen, sonst spränge die
                // Anzeige fünfmal auf null zurück.
                int versatz = i * dateien.Count;
                var teilFortschritt = new Progress<(int Erledigt, int Gesamt)>(
                    p => fortschritt?.Report((versatz + p.Erledigt, gesamt)));

                var kandidat = WasserzeichenMaske.Lerne(
                    dateien, teilFortschritt, token,
                    WasserzeichenVorverarbeitung.Hochpass, stellen[i]);

                if (kandidat is null)
                    continue;

                double staerke = kandidat.MusterStaerke;
                if (staerke > besteStaerke)
                {
                    besteStaerke = staerke;
                    beste = kandidat;
                }
            }

            return beste;
        }

        /// <summary>Entfernt ein Muster aus der Sammlung.</summary>
        internal static bool EntferneMaske(string name)
        {
            var alle = HoleMasken();
            if (alle.RemoveAll(m => string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) == 0)
                return false;

            SpeichereMasken(alle);
            return true;
        }

        private static List<WasserzeichenMaske> LadeMasken()
        {
            var liste = new List<WasserzeichenMaske>();

            try
            {
                if (!File.Exists(MaskenPfad))
                    return liste;

                using var fs = File.OpenRead(MaskenPfad);
                var daten = JsonSerializer.Deserialize<List<WasserzeichenMaske.MaskenDatei>>(fs);

                if (daten is null)
                    return liste;

                foreach (var d in daten)
                {
                    var maske = WasserzeichenMaske.AusDatensatz(d);
                    if (maske is not null)
                        liste.Add(maske);
                }
            }
            catch
            {
                // beschädigte Datei → wie „noch nichts gelernt" behandeln
            }

            return liste;
        }

        /// <summary>
        /// Fehlermeldung des letzten Speicherversuchs; leer, wenn es geklappt hat.
        ///
        /// Nicht verschlucken: Sonst meldet die Ansicht „Muster gelernt", und beim
        /// nächsten Start ist es weg — ohne dass irgendwo stünde, warum. Ein Lernlauf über hunderte Bilder ist zu teuer, um so zu enden.
        /// </summary>
        internal static string LetzterSpeicherFehler { get; private set; } = string.Empty;

        /// <summary>
        /// Schreibt die Sammlung. <c>false</c>, wenn das nicht gelang — dann gelten die
        /// Muster nur noch für diese Sitzung.
        ///
        /// Geschrieben wird über eine Nebendatei, die erst zum Schluss an die Stelle der
        /// alten tritt. Direkt in die Zieldatei zu schreiben hiess: Wer den Vorgang
        /// unterbricht — Absturz, Stromausfall, volle Platte —, hat eine halbe Datei, und
        /// die zählt beim Laden als „nichts gelernt". Bei rund 2 MB je Muster ist das
        /// Fenster nicht theoretisch, und verloren wäre die Arbeit aller Lernläufe.
        /// </summary>
        private static bool SpeichereMasken(List<WasserzeichenMaske> masken)
        {
            string neben = MaskenPfad + ".neu";

            try
            {
                using (var fs = File.Create(neben))
                {
                    JsonSerializer.Serialize(fs, masken.Select(m => m.AlsDatensatz()).ToList());
                    fs.Flush(true);   // auf die Platte, nicht nur in den Zwischenspeicher
                }

                if (File.Exists(MaskenPfad))
                    File.Replace(neben, MaskenPfad, null);
                else
                    File.Move(neben, MaskenPfad);

                LetzterSpeicherFehler = string.Empty;
                return true;
            }
            catch (Exception ex)
            {
                LetzterSpeicherFehler = ex.Message;

                try { if (File.Exists(neben)) File.Delete(neben); }
                catch { /* Rest der Nebendatei stört nicht, sie wird überschrieben */ }

                return false;
            }
        }

        #endregion

        #region Ordner prüfen

        /// <summary>Höchstens so lange läuft eine Prüfung, ohne den Zwischenstand zu sichern.</summary>
        private static readonly TimeSpan SicherungsAbstand = TimeSpan.FromSeconds(30);

        /// <summary>
        /// Bringt die Befunde eines Ordners auf den Stand der bekannten Muster und schreibt
        /// sie in die Seitendatei. Wird beim Indexieren mitgerufen.
        ///
        /// Geprüft wird nur, was noch fehlt: neue und geänderte Bilder gegen alle Muster,
        /// bekannte Bilder nur gegen die Muster, die seit ihrer Prüfung dazugekommen sind.
        /// Welche das sind, steht bei jedem Befund (<see cref="WasserzeichenBefund.Stand"/>),
        /// nicht einmal je Ordner — sonst wäre nach einem Abbruch nicht zu erkennen, welche
        /// Bilder schon fertig sind, und jeder Lauf finge von vorn an.
        /// </summary>
        /// <param name="masse">Zählt die Grösse der geladenen Bilder mit, für den Verlauf.</param>
        internal static async Task<WasserzeichenPruefung> PruefeOrdnerAsync(
            string ordner,
            IProgress<(int Erledigt, int Gesamt)>? fortschritt,
            CancellationToken token,
            BildmassSammler? masse = null)
        {
            if (string.IsNullOrWhiteSpace(ordner))
                return new WasserzeichenPruefung();

            // Alle verwendbaren Muster gehen in den Lauf — auch die schwachen. Sind es
            // keine, bleibt die Liste leer und PruefeDatei lädt gar kein Bild erst; sonst
            // liefe ein vollständiger Dekodierdurchlauf über den Ordner, dessen Ergebnis
            // ohnehin verworfen würde.
            var masken = HoleMasken().Where(m => m.IstVerwendbar).ToList();

            // Ohne Token: Auch ein Abbruch gleich zu Beginn soll das bisher Bekannte
            // zurückgeben statt einer Ausnahme.
            return await Task.Run(() => PruefeOrdner(ordner, masken, fortschritt, token, masse), CancellationToken.None)
                .ConfigureAwait(false);
        }

        /// <summary>Ein Bild, das in diesem Lauf an die Reihe kommt.</summary>
        /// <param name="Masken">Die Muster, gegen die es noch geprüft werden muss.</param>
        /// <param name="Bisher">Noch gültiger Befund gegen die übrigen Muster, sonst <c>null</c>.</param>
        private sealed record PruefAuftrag(
            FileInfo Datei,
            List<(string Kennung, WasserzeichenMaske Maske)> Masken,
            WasserzeichenBefund? Bisher);

        private static WasserzeichenPruefung PruefeOrdner(
            string ordner,
            List<WasserzeichenMaske> masken,
            IProgress<(int Erledigt, int Gesamt)>? fortschritt,
            CancellationToken token,
            BildmassSammler? masse)
        {
            var dateien = SammleBildDateien(ordner);
            if (dateien.Count == 0)
                return new WasserzeichenPruefung();

            var mitKennung = masken.Select(m => (Kennung: m.BerechneKennung(), Maske: m)).ToList();
            var aktuell = mitKennung.Select(m => m.Kennung).ToHashSet();
            var stand = PruefStand.Aus(aktuell);

            var alt = LiesDatei(ordner);
            var staende = new Dictionary<string, PruefStand>();
            foreach (var s in alt?.Staende ?? new())
                staende[s.Kennung] = s;
            staende[stand.Kennung] = stand;

            // Nach Dateiname, nicht nach Pfad: Die Seitendatei wandert mit, wenn der
            // Bilderordner verschoben oder umbenannt wird, die Pfade darin stimmen dann
            // nicht mehr. Grösse und Änderungszeit sichern ab, dass es dasselbe Bild ist.
            var bekannt = new Dictionary<string, WasserzeichenBefund>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in alt?.Befunde ?? new())
                bekannt[Path.GetFileName(b.Pfad)] = b;

            var befunde = new System.Collections.Concurrent.ConcurrentDictionary<string, WasserzeichenBefund>(
                StringComparer.OrdinalIgnoreCase);
            var auftraege = new List<PruefAuftrag>();

            foreach (var datei in dateien)
            {
                if (!bekannt.TryGetValue(datei.Name, out var b))
                {
                    auftraege.Add(new PruefAuftrag(datei, mitKennung, null));
                    continue;
                }

                bool unveraendert = b.Groesse == datei.Length
                                    && b.Geaendert == datei.LastWriteTimeUtc.Ticks;

                if (!unveraendert
                    || !staende.TryGetValue(b.Stand, out var alterStand)
                    || alterStand.Verfahren != PruefVerfahren)
                {
                    // Befunde aus der Zeit vor der Buchführung (Geaendert 0) vorerst
                    // behalten: Bricht der Lauf ab, bevor das Bild dran war, stünde es
                    // sonst ohne Abzeichen da.
                    if (unveraendert || b.Geaendert == 0)
                    {
                        b.Pfad = datei.FullName;
                        befunde[b.Pfad] = b;
                    }

                    auftraege.Add(new PruefAuftrag(datei, mitKennung, null));
                    continue;
                }

                b.Pfad = datei.FullName;
                befunde[b.Pfad] = b;

                // Das Muster, das am besten passte, gibt es nicht mehr (entfernt oder
                // ergänzt). Das zweitbeste steht nirgends, also gegen alle neu prüfen.
                if (b.MaskenKennung.Length > 0 && !aktuell.Contains(b.MaskenKennung))
                {
                    auftraege.Add(new PruefAuftrag(datei, mitKennung, null));
                    continue;
                }

                var fehlende = mitKennung.Where(m => !alterStand.Muster.Contains(m.Kennung)).ToList();
                if (fehlende.Count > 0)
                    auftraege.Add(new PruefAuftrag(datei, fehlende, b));
                else
                    b.Stand = stand.Kennung;   // höchstens Muster weggefallen, die nicht die besten waren
            }

            int erledigt = 0;
            var sicherungsUhr = System.Diagnostics.Stopwatch.StartNew();
            var sicherungsSperre = new object();

            // Wie beim Indexieren mehrere Bilder gleichzeitig: Jedes Bild wird für sich
            // geladen und gerechnet, es gibt keine gemeinsamen Zwischenstände. Der Aufwand
            // liegt im Dekodieren und in der Korrelation, beides skaliert über die Kerne.
            // Einzeln der Reihe nach ausgegeben, siehe ImageIndex.IndexFolder.
            Parallel.ForEach(
                System.Collections.Concurrent.Partitioner.Create(
                    auftraege, System.Collections.Concurrent.EnumerablePartitionerOptions.NoBuffering),
                new ParallelOptions { MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount) },
                auftrag =>
                {
                    // Abbruch ohne Ausnahme, damit die bereits geprüften Bilder
                    // erhalten bleiben – wie beim Indexieren.
                    if (token.IsCancellationRequested)
                        return;

                    WasserzeichenBefund befund;
                    try
                    {
                        befund = PruefeDatei(auftrag, stand.Kennung, token, masse);
                    }
                    catch (OperationCanceledException)
                    {
                        // Abgebrochen, bevor die Datei gelesen war: Das Bild bleibt offen.
                        return;
                    }

                    befunde[befund.Pfad] = befund;

                    int stückzahl = Interlocked.Increment(ref erledigt);
                    fortschritt?.Report((stückzahl, auftraege.Count));

                    // Zwischenstand sichern, falls die Anwendung mitten im Lauf endet. Wer
                    // die Sperre nicht bekommt, rechnet weiter, statt auf die Platte zu warten.
                    if (Monitor.TryEnter(sicherungsSperre))
                    {
                        try
                        {
                            if (sicherungsUhr.Elapsed >= SicherungsAbstand)
                            {
                                Speichere(ordner, befunde.Values, staende);
                                sicherungsUhr.Restart();
                            }
                        }
                        finally
                        {
                            Monitor.Exit(sicherungsSperre);
                        }
                    }
                });

            Speichere(ordner, befunde.Values, staende);

            return new WasserzeichenPruefung
            {
                Befunde = new Dictionary<string, WasserzeichenBefund>(befunde, StringComparer.OrdinalIgnoreCase),
                Geprueft = erledigt,
                Offen = auftraege.Count - erledigt
            };
        }

        /// <summary>
        /// Einzelnes Bild prüfen (sichtbares Wasserzeichen + Metadaten). Es gewinnt das
        /// Muster mit der höchsten Übereinstimmung — die Zeichentypen schliessen sich
        /// gegenseitig aus, ein Bild trägt nur einen davon.
        /// </summary>
        private static WasserzeichenBefund PruefeDatei(
            PruefAuftrag auftrag, string standKennung, CancellationToken token, BildmassSammler? masse)
        {
            string pfad = auftrag.Datei.FullName;
            var bisher = auftrag.Bisher;

            var befund = new WasserzeichenBefund
            {
                Pfad = pfad,
                Groesse = auftrag.Datei.Length,
                Geaendert = auftrag.Datei.LastWriteTimeUtc.Ticks,
                Stand = standKennung
            };

            float beste = 0f;
            float besteSchwelle = Schwelle;
            string besterName = string.Empty;
            string besteKennung = string.Empty;

            // Verglichen wird das Verhältnis Wert zu eigener Schwelle, nicht der rohe
            // Wert. Sonst gewänne immer das Muster mit der niedrigsten Schwelle, auch
            // wenn ein anderes seine eigene Schwelle deutlicher überschreitet.
            float besterAbstand = float.NegativeInfinity;

            // Beim Nachprüfen tritt der bisherige Sieger gegen die neuen Muster an.
            if (bisher is not null && bisher.MaskenKennung.Length > 0)
            {
                beste = bisher.Aehnlichkeit;
                besteSchwelle = bisher.VerwendeteSchwelle;
                besterName = bisher.MaskenName;
                besteKennung = bisher.MaskenKennung;
                besterAbstand = beste / Math.Max(besteSchwelle, 0.0001f);
            }

            // Ohne Muster gibt es nichts zu vergleichen – dann die Datei auch nicht laden.
            //
            // Sonst liefe bei jedem Indexieren ein vollständiger zweiter Dekodierdurchlauf
            // über den ganzen Ordner, dessen Ergebnis sofort verworfen würde.
            byte[]? daten = null;
            Dateimass mass = default;
            if (auftrag.Masken.Count > 0)
            {
                try
                {
                    daten = WpfImaging.LiesNacheinander(pfad, token);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Nicht lesbar: daten bleibt null, das Bild bleibt unten offen.
                }

                // Einmal dekodieren, alle Muster gegen dasselbe Bild prüfen. Auch der
                // Ausschnitt entsteht nur einmal je Stelle – Muster derselben Ecke teilen
                // ihn sich, das Aufbereiten ist der teure Teil nach dem Dekodieren.
                var bild = daten is null ? null : LadeBild(daten);

                if (bild is not null)
                {
                    mass = new Dateimass((long)bild.PixelWidth * bild.PixelHeight, daten!.Length);
                    var felder = new Dictionary<(WasserzeichenVorverarbeitung, WasserzeichenBereich), float[]?>();

                    foreach (var (kennung, maske) in auftrag.Masken)
                    {
                        if (!felder.TryGetValue((maske.Modus, maske.Bereich), out var feld))
                        {
                            feld = WasserzeichenMaske.Merkmalsfeld(bild, maske.Modus, maske.Bereich);
                            felder[(maske.Modus, maske.Bereich)] = feld;
                        }

                        float wert = feld is null ? 0f : maske.Pruefe(feld);

                        // Muster ohne eigene Schwelle (aus der Zeit davor) nutzen die allgemeine.
                        float eigene = maske.Schwelle > 0f ? maske.Schwelle : Schwelle;
                        float abstand = wert / Math.Max(eigene, 0.0001f);

                        if (abstand > besterAbstand)
                        {
                            besterAbstand = abstand;
                            beste = wert;
                            besteSchwelle = eigene;
                            besterName = maske.Name;
                            besteKennung = kennung;
                        }
                    }
                }
                else
                {
                    // Nicht lesbar – womöglich nur gerade gesperrt. Ohne Stand bleibt das
                    // Bild offen und kommt beim nächsten Lauf wieder dran.
                    befund.Stand = string.Empty;
                }
            }

            befund.Aehnlichkeit = beste;
            befund.VerwendeteSchwelle = besteSchwelle;
            befund.HatSichtbares = beste >= besteSchwelle;

            // Den besten Namen auch unterhalb der Schwelle festhalten. Ohne ihn liesse
            // sich später nicht mehr sagen, welches Muster überhaupt am nächsten dran war
            // — und genau das braucht man, um zu beurteilen, ob knapp danebenlag oder
            // schlicht nichts da war.
            befund.MaskenName = besterName;
            befund.MaskenKennung = besteKennung;

            // Aus den schon gelesenen Daten: Die Metadatenprüfung öffnet die Datei sonst
            // noch zweimal, auf einer Drehplatte je ein weiterer Sprung des Lesekopfs.
            befund.MetadatenHinweise = bisher?.MetadatenHinweise
                ?? (daten is null ? MetadatenPruefer.Pruefe(pfad) : MetadatenPruefer.Pruefe(daten)).ToList();

            // Erst am Ende: Gleich danach meldet der Aufrufer den Fortschritt, im Verlauf
            // stehen Tempo und Grösse so an derselben Stelle.
            masse?.Melde(mass);
            return befund;
        }

        /// <summary>
        /// Lädt das Bild einmal, eingefroren, damit es über Fadengrenzen hinweg benutzt
        /// werden darf. <c>null</c>, wenn die Daten kein lesbares Bild sind.
        /// </summary>
        private static System.Windows.Media.Imaging.BitmapSource? LadeBild(byte[] daten)
        {
            try
            {
                using var strom = new MemoryStream(daten, writable: false);
                var bmp = new System.Windows.Media.Imaging.BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
                bmp.StreamSource = strom;
                bmp.EndInit();
                bmp.Freeze();
                return bmp;
            }
            catch
            {
                return null;
            }
        }

        #endregion

        #region Befunde speichern und laden

        /// <summary>
        /// Hochzählen, sobald <see cref="PruefeDatei"/> oder <see cref="MetadatenPruefer"/>
        /// anders urteilt als bisher — alle Bilder werden dann einmal neu geprüft. Geänderte
        /// Muster brauchen das nicht, die verraten sich durch ihre Kennung.
        /// </summary>
        private const int PruefVerfahren = 1;

        private sealed class BefundDatei
        {
            public int Version { get; set; } = 1;

            /// <summary>Fehlt in Dateien vor der Buchführung – deren Bilder werden einmal neu geprüft.</summary>
            public List<PruefStand> Staende { get; set; } = new();

            public List<WasserzeichenBefund> Befunde { get; set; } = new();
        }

        /// <summary>
        /// Die Muster, gegen die eine Gruppe von Bildern geprüft wurde. Einmal je Datei
        /// abgelegt und von den Befunden nur genannt, weil die Liste bei fast allen
        /// Bildern eines Ordners dieselbe ist.
        /// </summary>
        private sealed class PruefStand
        {
            public string Kennung { get; set; } = string.Empty;
            public int Verfahren { get; set; }
            public HashSet<string> Muster { get; set; } = new();

            public static PruefStand Aus(HashSet<string> muster)
            {
                string text = PruefVerfahren + "|" + string.Join("|", muster.OrderBy(m => m, StringComparer.Ordinal));
                byte[] hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text));

                return new PruefStand
                {
                    Kennung = Convert.ToHexString(hash, 0, 8),
                    Verfahren = PruefVerfahren,
                    Muster = muster
                };
            }
        }

        private static readonly object SpeicherSperre = new();

        /// <summary>
        /// Schreibt über eine Nebendatei: Ein Absturz mitten im Schreiben kostete sonst
        /// auch die Befunde aller früheren Läufe.
        /// </summary>
        private static void Speichere(
            string ordner,
            IEnumerable<WasserzeichenBefund> befunde,
            Dictionary<string, PruefStand> staende)
        {
            lock (SpeicherSperre)
            {
                string ziel = Path.Combine(ordner, CacheDateiName);
                string neben = ziel + ".neu";

                try
                {
                    var liste = befunde.ToList();
                    var datei = new BefundDatei
                    {
                        Befunde = liste,
                        Staende = liste.Select(b => b.Stand).Distinct()
                                       .Where(staende.ContainsKey)
                                       .Select(s => staende[s])
                                       .ToList()
                    };

                    using (var fs = File.Create(neben))
                        JsonSerializer.Serialize(fs, datei);

                    File.Move(neben, ziel, overwrite: true);
                }
                catch
                {
                    // Schreibgeschützter Ordner o. ä. – der Befund geht dann nur verloren.
                    try { File.Delete(neben); } catch { }
                }
            }
        }

        /// <summary>Die Seitendatei eines Ordners, <c>null</c> wenn sie fehlt oder beschädigt ist.</summary>
        private static BefundDatei? LiesDatei(string ordner)
        {
            try
            {
                string pfad = Path.Combine(ordner, CacheDateiName);
                if (!File.Exists(pfad))
                    return null;

                using var fs = File.OpenRead(pfad);
                var datei = JsonSerializer.Deserialize<BefundDatei>(fs);

                // Ältere Befunde enthalten noch unübersetzte Werte. Hier nachgeholt statt über
                // PruefVerfahren, das alle Bilder neu lesen liesse.
                foreach (var b in datei?.Befunde ?? new())
                    b.MetadatenHinweise = b.MetadatenHinweise.ConvertAll(MetadatenPruefer.UebersetzeHinweis);

                return datei;
            }
            catch
            {
                // beschädigte Datei → wie „nicht geprüft" behandeln
                return null;
            }
        }

        /// <summary>
        /// Gespeicherte Befunde eines Ordners, leer wenn noch nicht geprüft.
        ///
        /// Nach Dateiname auf diesen Ordner bezogen, wie beim Prüfen: Die Seitendatei
        /// wandert mit, wenn der Bilderordner kopiert wird oder die Platte einen anderen
        /// Laufwerksbuchstaben bekommt, die Pfade darin zeigen dann noch auf den alten Ort.
        /// Die Datei beschreibt nur Bilder direkt in ihrem Ordner. Ein Befund mit dem
        /// richtigen Pfad hat Vorrang vor einem umgeschriebenen.
        /// </summary>
        internal static Dictionary<string, WasserzeichenBefund> Lade(string ordner)
        {
            var map = new Dictionary<string, WasserzeichenBefund>(StringComparer.OrdinalIgnoreCase);

            foreach (var b in LiesDatei(ordner)?.Befunde ?? new())
            {
                string hier = Path.Combine(ordner, Path.GetFileName(b.Pfad));
                if (string.Equals(hier, b.Pfad, StringComparison.OrdinalIgnoreCase))
                {
                    map[hier] = b;
                }
                else if (map.TryAdd(hier, b))
                {
                    b.Pfad = hier;
                }
            }

            return map;
        }

        #endregion

        private static readonly string[] Bildendungen =
            { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" };

        /// <summary>
        /// Anzahl der Bilder in einem Ordner – für den Hinweis vor dem Lernen, ohne
        /// dafür eine zweite Endungsliste zu pflegen.
        /// </summary>
        public static int ZähleBilder(string ordner) => SammleBilder(ordner).Count;

        /// <summary>True, wenn <see cref="SammleBilder"/> diese Datei aufnimmt.</summary>
        internal static bool IstSammelBild(ReadOnlySpan<char> dateiName)
        {
            ReadOnlySpan<char> endung = Path.GetExtension(dateiName);
            foreach (string e in Bildendungen)
            {
                if (endung.Equals(e, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        internal static List<string> SammleBilder(string ordner) =>
            SammleBildDateien(ordner).Select(d => d.FullName).ToList();

        /// <summary>
        /// Wie <see cref="SammleBilder"/>, aber mit Grösse und Änderungszeit. Beides liefert
        /// das Auflisten gleich mit – einzeln nachgefragt wäre es ein Plattenzugriff je Bild.
        /// </summary>
        private static List<FileInfo> SammleBildDateien(string ordner)
        {
            try
            {
                return new DirectoryInfo(ordner)
                    .EnumerateFiles("*.*", SearchOption.TopDirectoryOnly)
                    .Where(d => IstSammelBild(d.Name))
                    .ToList();
            }
            catch
            {
                return new List<FileInfo>();
            }
        }
    }
}
