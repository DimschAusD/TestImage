using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.IO.Enumeration;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TestImage.Bildersuche;

namespace TestImage
{
    /// <summary>
    /// Verzeichnis der indizierten Ordner — Anzeige und Pflege.
    ///
    /// Erster Baustein der geplanten Suche über mehrere Ordner: Zuerst muss die
    /// Anwendung überhaupt wissen, welche Ordner einen Index haben. Die Suche selbst
    /// kommt danach.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>
        /// Bekannte Ordner mit Index, neueste zuerst. Bereits beim Erzeugen gefüllt,
        /// damit die Liste gleich nach dem Start dasteht und nicht erst, wenn zufällig
        /// ein indizierter Ordner geöffnet wird.
        /// </summary>
        public ObservableCollection<IndexOrdnerEintrag> IndexOrdnerListe { get; } =
            new(IndexOrdnerVerzeichnis.Alle(pruefen: false));

        /// <summary>
        /// Zusammenfassung über der Liste, z. B. „12 Ordner · 8.430 Bilder".
        /// </summary>
        [ObservableProperty]
        public partial string IndexOrdnerZusammenfassung { get; set; } = FasseIndexOrdnerZusammen();

        /// <summary>Steuert, ob die Liste überhaupt angezeigt wird.</summary>
        [ObservableProperty]
        public partial bool HatIndexOrdner { get; set; } = IndexOrdnerVerzeichnis.Alle(pruefen: false).Count > 0;

        private static string FasseIndexOrdnerZusammen()
        {
            int gesamt = IndexOrdnerVerzeichnis.Alle(pruefen: false).Count;
            if (gesamt == 0)
            {
                return "keine Ordner bekannt";
            }

            int vorhanden = IndexOrdnerVerzeichnis.AnzahlVorhanden();
            int bilder = IndexOrdnerVerzeichnis.BilderGesamt();
            int fehlend = gesamt - vorhanden;

            return $"{vorhanden} Ordner · {bilder:N0} Bilder"
                 + (fehlend > 0 ? $" · {fehlend} fehlen" : string.Empty);
        }

        /// <summary>
        /// Zeigt das Verzeichnis sofort mit dem zuletzt bekannten Stand und prüft im
        /// Hintergrund, welche Ordner noch da sind.
        /// </summary>
        private void AktualisiereIndexOrdner()
        {
            ZeigeIndexOrdner();
            _ = PruefeIndexOrdnerAsync();
        }

        private bool _indexOrdnerPruefungLäuft;
        private bool _indexOrdnerNochmalPruefen;

        /// <summary>
        /// Prüft alle bekannten Ordner im Hintergrund und zeigt die Liste neu, wenn sich
        /// etwas geändert hat. Im UI-Faden stünde die Oberfläche dafür still, samt
        /// Warte-Indikator. Aufruf aus dem UI-Faden; kommt während einer Prüfung ein
        /// weiterer, läuft danach genau eine weitere Runde statt zweier nebeneinander.
        /// </summary>
        private async Task PruefeIndexOrdnerAsync()
        {
            _indexOrdnerNochmalPruefen = true;
            if (_indexOrdnerPruefungLäuft)
            {
                return;
            }

            _indexOrdnerPruefungLäuft = true;
            try
            {
                while (_indexOrdnerNochmalPruefen)
                {
                    _indexOrdnerNochmalPruefen = false;

                    var eintraege = IndexOrdnerVerzeichnis.Alle(pruefen: false);
                    var vorhanden = await Task.Run(() => IndexOrdnerVerzeichnis.PruefeVorhanden(eintraege));

                    bool geaendert = false;
                    for (int i = 0; i < eintraege.Count; i++)
                    {
                        if (eintraege[i].Existiert != vorhanden[i])
                        {
                            eintraege[i].Existiert = vorhanden[i];
                            geaendert = true;
                        }
                    }

                    if (geaendert)
                    {
                        ZeigeIndexOrdner();
                    }
                }
            }
            finally
            {
                _indexOrdnerPruefungLäuft = false;
            }
        }

        /// <summary>
        /// Ein Laufwerk kam dazu oder ist weg: Liste und Ordnerzahlen nachziehen. Ohne das
        /// blieben die Ordner einer zurückgekehrten Platte als fehlend stehen, und jede Suche
        /// über alle Ordner liesse sie aus.
        /// </summary>
        internal void LaufwerkGewechselt(bool angesteckt)
        {
            if (angesteckt)
            {
                Laufwerkskunde.Vergiss();

                // Lag der angezeigte Ordner auf dieser Platte, ist sein Wächter mit ihr
                // gestorben. Abmelden, damit derselbe Ordner neu überwacht wird.
                if (!AktuellerOrdnerIndiziert)
                {
                    _indexWaechter.Ueberwache(null);
                    PruefeAktuellerOrdnerIndiziert(erzwingen: true);
                }
            }

            _ = PruefeIndexOrdnerAsync();
        }

        /// <summary>Füllt Liste und Zahlen aus dem bekannten Stand, ohne die Platte zu fragen.</summary>
        private void ZeigeIndexOrdner()
        {
            IndexOrdnerListe.Clear();

            foreach (var eintrag in IndexOrdnerVerzeichnis.Alle(pruefen: false))
            {
                IndexOrdnerListe.Add(eintrag);
            }

            HatIndexOrdner = IndexOrdnerListe.Count > 0;
            IndexOrdnerZusammenfassung = FasseIndexOrdnerZusammen();
            OnPropertyChanged(nameof(OrdnerVerwaltenText));

            // Die Ordnerzahlen im Bereichsmenü hängen an dieser Liste.
            AktualisiereSuchbereichText();

            // Kopfzeile der Einstellungen: aus der Liste und dem tatsächlich Vorhandenen
            // gezählt, nie als fester Text.
            int vorhanden = IndexOrdnerVerzeichnis.AnzahlVorhanden();
            IndexOrdnerText = IndexOrdnerListe.Count == 0
                ? "kein Ordner indexiert"
                : $"{vorhanden} Ordner indexiert";
        }

        /// <summary>
        /// Trägt einen Ordner nach, wenn dort eine Indexdatei liegt. Dadurch tauchen auch
        /// Ordner auf, die schon vor dieser Funktion indexiert wurden — man muss sie
        /// nur einmal geöffnet haben.
        /// </summary>
        private void MerkeOrdnerFallsIndiziert(string? ordner)
        {
            IndexOrdnerVerzeichnis.Merke(ordner, bilder: 0);

            // Ohne Prüfung aller Ordner: Sie läse neben dem Bild, das gerade lädt, vom
            // selben Laufwerk. Beim Start und beim Öffnen der Ordnerkarte wird geprüft.
            ZeigeIndexOrdner();
        }

        #region Wächter auf die Indexdatei

        private readonly IndexDateiWaechter _indexWaechter = new();

        /// <summary>
        /// Richtet die Überwachung auf den Ordner des angezeigten Bildes ein. Wird bei
        /// jedem Bildwechsel gerufen; derselbe Ordner erneut ist wirkungslos.
        /// </summary>
        private void UeberwacheIndexDatei(string? ordner)
        {
            // Zuweisen statt Ereignis-Abonnement: mehrfaches Setzen bleibt harmlos, und
            // es braucht keinen Konstruktor in dieser Teilklasse.
            _indexWaechter.BeiAenderung = BeiIndexDateiAenderung;
            _indexWaechter.Ueberwache(ordner);
        }

        /// <summary>
        /// Die Indexdatei des überwachten Ordners ist aufgetaucht oder verschwunden —
        /// etwa weil sie von Hand gelöscht wurde.
        /// </summary>
        private void BeiIndexDateiAenderung()
        {
            // Setzt AktuellerOrdnerIndiziert neu; darüber werden „Schema-ähnlich" und
            // die verwandten Befehle freigegeben oder gesperrt.
            //
            // Erzwungen: Es ist genau der Fall, dass sich der Indexstand ändert, ohne
            // dass das Bild oder der Ordner gewechselt hätte.
            PruefeAktuellerOrdnerIndiziert(erzwingen: true);

            // Und die Liste nachziehen: Ein Ordner ohne Indexdatei gilt dort als fehlend.
            AktualisiereIndexOrdner();

            // Der Wächter meldet auch das *Auftauchen* der Datei. Dann hat gerade ein
            // Indexlauf geschrieben, und dessen Meldungen dürfen nicht abgeräumt werden.
            if (AktuellerOrdnerIndiziert || IndexLaeuft)
                return;

            // Laufwerk weg ist nicht gelöscht: Meldungen und Treffer gelten wieder, sobald
            // es zurück ist.
            if (AktuellerBildOrdner() is { Length: > 0 } bildOrdner && !Laufwerkskunde.IstErreichbar(bildOrdner))
                return;

            // Index gelöscht: auch die Meldungen zurücksetzen, nicht nur die Befehle.
            // Sonst sperrt sich der Knopf richtig, während daneben weiter „Fertig: …
            // Bilder indexiert" steht — zu einer Datei, die es nicht mehr gibt.
            IndexAnzahlText = string.Empty;
            IndexFortschrittText = "Index gelöscht – der Ordner ist nicht mehr indexiert.";
            WasserzeichenStatus = string.Empty;

            // Auch die Trefferliste gehört zu dem Index, den es nicht mehr gibt. Sie blieb
            // stehen, während die Knöpfe schon gesperrt waren — anklickbare Kacheln zu
            // einer Suche, die sich nicht wiederholen lässt.
            VerwerfeSuchtreffer("Index gelöscht – die Treffer dazu wurden verworfen.");

            // Wasserzeichen-Befunde neu von der Platte lesen statt blind zu leeren:
            // Die Befunddatei ist eine eigene Datei. Liegt sie noch, bleibt sie gültig;
            // wurde sie mitgelöscht, räumt das Laden Abzeichen und Kasten auf.
            LadeWasserzeichenBefunde(AktuellerBildOrdner());
        }

        #endregion

        /// <summary>Nimmt einen Ordner aus dem Verzeichnis. Die Indexdatei bleibt liegen.</summary>
        [RelayCommand]
        private void CommandExecuteIndexOrdnerEntfernen(string? pfad)
        {
            if (IndexOrdnerVerzeichnis.Entferne(pfad))
            {
                AktualisiereIndexOrdner();
            }
        }

        /// <summary>Liest das Verzeichnis neu ein — für den Auffrischen-Knopf in der Liste.</summary>
        [RelayCommand]
        private void CommandExecuteIndexOrdnerAuffrischen() => AktualisiereIndexOrdner();

        /// <summary>Beschriftung des Menüpunktes, der zur Ordnerliste führt.</summary>
        public string OrdnerVerwaltenText =>
            $"Ordner verwalten … ({IndexOrdnerListe.Count})";

        /// <summary>
        /// Ordnerkarte sichtbar. Standardmässig zu — sie gehört zum Verwalten, nicht
        /// zum Suchen, und würde sonst dauerhaft Platz im Panel belegen.
        /// </summary>
        [ObservableProperty]
        public partial bool IsIndexOrdnerKarteOffen { get; set; }

        /// <summary>Menüpunkt „Ordner verwalten …" im Bereichsmenü.</summary>
        [RelayCommand]
        private void CommandExecuteIndexOrdnerZeigen()
        {
            AktualisiereIndexOrdner();
            IsIndexOrdnerKarteOffen = true;
        }

        /// <summary>
        /// Blendet die Ordnerkarte wieder aus. Wird beim Starten einer Suche gerufen:
        /// Ab da geht es um Ergebnisse, und die Verwaltung wäre nur im Weg.
        /// </summary>
        private void SchliesseIndexOrdnerKarte() => IsIndexOrdnerKarteOffen = false;

        /// <summary>
        /// Schliessknopf auf der Karte selbst. Ohne ihn bliebe sie stehen, bis man
        /// irgendetwas sucht — man will sie aber auch einfach wieder wegräumen können.
        /// </summary>
        [RelayCommand]
        private void CommandExecuteIndexOrdnerKarteSchliessen() => SchliesseIndexOrdnerKarte();

        /// <summary>Rückmeldung zum letzten Ordner-Drop. Leer, solange nichts abgelegt wurde.</summary>
        [ObservableProperty]
        public partial string IndexOrdnerHinweis { get; set; } = string.Empty;

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteIndexOrdnerAusDropCommand))]
        public partial bool IndexOrdnerSucheLäuft { get; set; }

        private bool CanExecuteIndexOrdnerAusDrop() => !IndexOrdnerSucheLäuft;

        /// <summary>
        /// Nimmt einen abgelegten Ordner samt allen Unterordnern auf, soweit dort
        /// Indexdateien liegen.
        ///
        /// Damit lässt sich eine gewachsene Sammlung in einem Zug nachtragen, statt jeden
        /// Ordner einmal öffnen zu müssen. Indexiert wird dabei nichts — es wird nur
        /// gefunden, was schon einen Index hat.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteIndexOrdnerAusDrop), IncludeCancelCommand = true)]
        private async Task CommandExecuteIndexOrdnerAusDrop(string? wurzel, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(wurzel) || !Directory.Exists(wurzel))
            {
                return;
            }

            IndexOrdnerSucheLäuft = true;
            IndexOrdnerHinweis = "Suche Indexdateien …";

            try
            {
                var gefunden = await Task.Run(() => SucheIndizierteOrdner(wurzel, token), token);

                int neu = 0;
                foreach (string ordner in gefunden)
                {
                    if (IndexOrdnerVerzeichnis.Alle(pruefen: false).All(
                            e => !string.Equals(e.Pfad, ordner, StringComparison.OrdinalIgnoreCase)))
                    {
                        neu++;
                    }

                    IndexOrdnerVerzeichnis.Merke(ordner, bilder: 0);
                }

                AktualisiereIndexOrdner();

                IndexOrdnerHinweis = gefunden.Count == 0
                    ? "Dort liegen keine indizierten Ordner."
                    : $"{gefunden.Count} indizierte Ordner gefunden, {neu} neu aufgenommen.";
            }
            catch (OperationCanceledException)
            {
                IndexOrdnerHinweis = "Suche abgebrochen.";
            }
            catch (Exception ex)
            {
                IndexOrdnerHinweis = "Fehler bei der Suche: " + ex.Message;
            }
            finally
            {
                IndexOrdnerSucheLäuft = false;
            }
        }

        /// <summary>
        /// Durchläuft den Baum und sammelt alle Ordner mit Indexdatei.
        ///
        /// Bewusst über einen eigenen Stapel statt <c>EnumerateDirectories</c> mit
        /// <c>AllDirectories</c>: Das bricht bei einem einzigen unzugänglichen
        /// Unterordner den gesamten Durchlauf ab. So wird nur der betroffene Zweig
        /// übersprungen.
        /// </summary>
        private static List<string> SucheIndizierteOrdner(string wurzel, CancellationToken token)
        {
            var treffer = new List<string>();
            var offen = new Stack<string>();
            offen.Push(wurzel);

            while (offen.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                string aktuell = offen.Pop();

                try
                {
                    if (File.Exists(Path.Combine(aktuell, BildAnalyseService.CacheDateiName)))
                    {
                        treffer.Add(aktuell);
                    }

                    foreach (string unter in Directory.EnumerateDirectories(aktuell))
                    {
                        offen.Push(unter);
                    }
                }
                catch
                {
                    // Zugriff verweigert o. ä. – diesen Zweig auslassen, Rest weiterlaufen.
                }
            }

            return treffer;
        }

        #region Ordnerbaum indexieren

        /// <summary>
        /// Nicht während eines Abgleichs und nicht neben einem anderen Indexlauf — beide
        /// teilen sich die Platte und die Fortschrittsanzeige.
        /// </summary>
        private bool CanExecuteOrdnerBaumIndexieren() => !PrüfungLäuft && !IndexLaeuft;

        /// <summary>
        /// Indexiert einen Ordner samt allen Unterordnern in einem Zug — für Sammlungen aus
        /// vielen kleinen Ordnern, die man sonst einzeln laden und indexieren müsste.
        ///
        /// Erreichbar über den Rechtsklick auf BTN_IndexOrdnerErstellen (Parameter null,
        /// dann fragt eine Ordnerauswahl) oder durch Ablegen eines Ordners auf dem Knopf
        /// (Parameter ist der Ordner).
        ///
        /// Ziel: Jedes Bild im Baum hat danach einen CLIP-Index, auch die in den Ablagen
        /// (kein_Fav, Doppelt usw.).
        /// <list type="number">
        /// <item>Vorab: Liegt im Baum überhaupt ein Bild? Die Suche hört beim ersten Fund
        /// auf. Ist ein riesiger Ordner ohne Bilder gewählt, steht das fest, bevor die
        /// Modelle geladen sind und bevor der Baum Ordner für Ordner abgegangen wird.</item>
        /// <item>CLIP-Index, Ordner für Ordner, wie sie gefunden werden — die Arbeit beginnt
        /// nicht erst, wenn der ganze Baum gelesen ist. Ein Ordner ohne Index wird
        /// indexiert; ein Ordner mit Index wird gegen seinen Bestand abgeglichen
        /// (<see cref="ImageMatching.Core.ImageIndex.ZaehleAbweichungen"/>) und nur bei
        /// Abweichungen nachgeführt: neue, geänderte oder gelöschte Bilder. Dabei werden
        /// nur die neuen und geänderten Bilder gerechnet.</item>
        /// <item>Körperhaltungen für jeden Ordner, in dem welche fehlen — abgeglichen beim
        /// Durchlauf in Schritt 2 (<see cref="HaltungsService.ZaehleFehlende"/>), in
        /// derselben Reihenfolge. Das sind die Ordner mit neuen oder geänderten Bildern und
        /// alles, was ein früher abgebrochener Haltungs-Durchgang liegen liess. Erst nach
        /// dem CLIP-Durchgang, damit ein Abbruch hier keinen CLIP-Index kostet.</item>
        /// </list>
        /// Die Wasserzeichenprüfung des Einzelknopfs entfällt: Sie liest jedes Bild noch
        /// einmal von der Platte und ist für die Suche nicht nötig. Nachholen lässt sie
        /// sich je Ordner über den Einzelknopf.
        ///
        /// Übergangen werden nur Systemordner (Papierkorb, System Volume Information) —
        /// Bilder darin sind gelöschte Bilder.
        ///
        /// Verschwindet das Laufwerk mittendrin, wartet der Lauf, bis es zurück ist, und
        /// nimmt sich den angefangenen Ordner noch einmal vor
        /// (<see cref="WarteAufLaufwerkAsync"/>). Sonst schlüge jeder weitere Ordner in
        /// Sekundenbruchteilen fehl, und der Lauf meldete sich als fertig.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteOrdnerBaumIndexieren), IncludeCancelCommand = true)]
        private async Task CommandExecuteOrdnerBaumIndexieren(string? wurzel, CancellationToken token)
        {
            if (string.IsNullOrWhiteSpace(wurzel))
            {
                // Eine Ebene über dem geladenen Ordner beginnen: Bei vielen kleinen Ordnern
                // steckt der geladene meist in dem, der gemeint ist.
                string? geladen = GeladenerOrdner();
                string? darueber = string.IsNullOrEmpty(geladen) ? null : Path.GetDirectoryName(geladen);

                var dlg = new Microsoft.Win32.OpenFolderDialog
                {
                    Title = "Ordner wählen – er wird samt allen Unterordnern indexiert",
                    InitialDirectory = darueber ?? geladen ?? string.Empty
                };

                if (dlg.ShowDialog() != true)
                {
                    return;
                }

                wurzel = dlg.FolderName;
            }

            IndexLaeuft = true;
            IndexFortschritt = 0;
            IndexFortschrittText = "Suche Bilder …";
            IndexLaufOrdner = $"„{OrdnerAnzeigename(wurzel)}“";
            BeginneIndexVerlauf(mitWasserzeichen: false);

            // Sofort zeigen, dass der Abbruch angekommen ist: Was gerade gerechnet wird,
            // läuft noch bis zur nächsten Prüfstelle.
            using var abbruchMeldung = token.Register(() =>
                IndexFortschrittText = "Breche ab …");

            // CLIP neu indexiert oder nachgeführt.
            var bearbeitet = new List<string>();
            int nachgeführt = 0;

            // Ordner, in denen Körperhaltungen fehlen — unabhängig davon, ob CLIP dort
            // gearbeitet hat. Sonst holte kein Lauf mehr nach, was ein abgebrochener
            // Haltungs-Durchgang liegen liess: Der CLIP-Index wäre ja vollständig.
            var haltungsOrdner = new List<string>();
            var vorhanden = new List<string>();
            int berechnet = 0;
            int durchsucht = 0;
            int haltungFertig = 0;
            bool imHaltungsDurchgang = false;
            int fehler = 0;
            string letzterFehler = string.Empty;
            string? angefangen = null;
            string? bildOrdner = AktuellerBildOrdner();

            // Für den zweiten Versuch eines Ordners: wer ihn schon hatte, wessen Unterordner
            // schon auf dem Stapel liegen und wer ohne Index begann.
            var wiederholt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var gestapelt = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var neuBegonnen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int aussetzer = 0;

            // Nach einem Aussetzer immer noch einmal. Sonst genau einmal: Das Laufwerk kann
            // zwischen Fehler und Nachsehen schon wieder da sein.
            async Task<bool> NochEinmalAsync(string ordner)
            {
                if (await WarteAufLaufwerkAsync(ordner, token))
                {
                    aussetzer++;
                    return true;
                }

                return wiederholt.Add(ordner);
            }

            try
            {
                if (!await Task.Run(() => BaumHatBilder(wurzel, token), token))
                {
                    IndexFortschrittText = "Dort liegen keine Bilder – auch nicht in den Unterordnern.";
                    return;
                }

                IndexFortschrittText = "Lade KI-Modelle …";
                await StelleClipBereitAsync();
                if (!_bildAnalyse.Bereit)
                {
                    IndexFortschrittText = "CLIP-Modelle nicht gefunden (models-Ordner).";
                    return;
                }

                // Vorab, weil der Durchlauf je Ordner auch die Haltungen abgleicht. Ohne
                // Modelle gibt es keinen Haltungs-Durchgang, dann entfällt auch der Abgleich.
                var haltungen = HaltungsDienst;
                HaltungsService? haltungsAbgleich =
                    await Task.Run(() => haltungen.Verfuegbar, token) ? haltungen : null;
                if (haltungsAbgleich is null)
                {
                    IndexSchrittEntfällt(IndexVerlaufHaltung);
                }

                // ── Durchgang 1: CLIP-Index, Ordner für Ordner, wie sie gefunden werden ──
                //
                // Tiefe zuerst, Unterordner nach Namen: So läuft die Arbeit in der
                // Reihenfolge, in der der Explorer die Ordner zeigt.
                var stapel = new Stack<string>();
                stapel.Push(wurzel);

                // Ein Verlauf über alle Ordner. Das Durchsehen fertiger Ordner zählt mit
                // und zeigt sich als Senke: Dort wird gesucht, nicht gerechnet.
                IndexVerlaufClip.Starte();

                while (stapel.Count > 0)
                {
                    token.ThrowIfCancellationRequested();
                    string aktuell = stapel.Pop();
                    durchsucht++;

                    // Der Anfang bleibt über alle Ordner gleich, und der Ordnername steht in
                    // IndexLaufOrdner: Vorn im Satz verschöbe er mit jedem Ordner die Zahlen.
                    string kopf = $"{bearbeitet.Count} Ordner indexiert, {durchsucht} durchgesehen";
                    IndexFortschritt = 0;
                    IndexFortschrittText = $"{kopf} …";
                    IndexLaufOrdner = $"„{OrdnerAnzeigename(aktuell)}“";

                    // Jeder Gang zur Platte im Hintergrund — auf einer langsamen Platte
                    // stünde sonst das Fenster.
                    var befund = await Task.Run(() => PruefeOrdnerFuerIndex(aktuell, haltungsAbgleich, token), token);

                    if (!befund.Lesbar)
                    {
                        if (await NochEinmalAsync(aktuell))
                        {
                            stapel.Push(aktuell);
                            durchsucht--;
                            continue;
                        }

                        fehler++;
                        letzterFehler = $"„{OrdnerAnzeigename(aktuell)}“: nicht lesbar";
                    }

                    if (gestapelt.Add(aktuell))
                    {
                        for (int u = befund.Unterordner.Count - 1; u >= 0; u--)
                        {
                            stapel.Push(befund.Unterordner[u]);
                        }
                    }

                    if (!befund.Lesbar)
                    {
                        continue;
                    }

                    if (befund.HaltungenFehlend > 0 && !haltungsOrdner.Contains(aktuell))
                    {
                        haltungsOrdner.Add(aktuell);
                    }

                    // Weder Bilder noch Index: nichts zu tun. Index ohne Abweichung: vollständig.
                    if (befund.Abweichungen == 0)
                    {
                        if (befund.HatIndex)
                        {
                            vorhanden.Add(aktuell);
                        }

                        continue;
                    }

                    if (!befund.HatIndex)
                    {
                        neuBegonnen.Add(aktuell);
                    }

                    bool neu = neuBegonnen.Contains(aktuell);
                    if (!neu)
                    {
                        IndexLaufOrdner = $"„{OrdnerAnzeigename(aktuell)}“ ({befund.Abweichungen} Abweichungen zum Index)";
                    }

                    IndexVerlaufClip.NächsterAbschnitt();
                    var ordnerUhr = System.Diagnostics.Stopwatch.StartNew();

                    // Im UI-Faden angelegt: Progress meldet in den Faden zurück, in dem es
                    // entstand.
                    var fortschritt = new Progress<(int done, int total, string file)>(p =>
                    {
                        // Nachzügler nach dem Abbruch überschrieben sonst „Breche ab …".
                        if (token.IsCancellationRequested)
                        {
                            return;
                        }

                        IndexFortschritt = p.total > 0 ? 100.0 * p.done / p.total : 0;
                        IndexVerlaufClip.Stand(p.done);

                        int restSek = 0;
                        if (p.done > 0 && p.total > 0)
                        {
                            double proSek = p.done / Math.Max(ordnerUhr.Elapsed.TotalSeconds, 0.001);
                            restSek = (int)Math.Ceiling((p.total - p.done) / Math.Max(proSek, 0.001));
                        }

                        string rest = FormatiereRestzeit(restSek);
                        IndexFortschrittText = rest.Length > 0
                            ? $"{kopf} – Bild {p.done}/{p.total} – noch ~{rest}"
                            : $"{kopf} – Bild {p.done}/{p.total}…";
                    });

                    angefangen = aktuell;
                    try
                    {
                        int anzahl = await _bildAnalyse.IndexiereOrdnerAsync(aktuell, fortschritt, token, IndexVerlaufClip.Sammler);

                        // Vor der Abbruchprüfung: Was geschrieben ist, gehört ins Verzeichnis.
                        IndexOrdnerVerzeichnis.Merke(aktuell, anzahl);
                        token.ThrowIfCancellationRequested();

                        berechnet += Math.Max(0, _bildAnalyse.LetzteVerarbeiteteBilder - _bildAnalyse.LetzteUebersprungene);

                        // Der Lauf übergeht ein nicht lesbares Bild stillschweigend. Fehlen
                        // welche, die Lücken gleich nachholen; Fertiges wird nicht neu gerechnet.
                        if ((anzahl == 0 || _bildAnalyse.LetzteUebersprungene > 0)
                            && await NochEinmalAsync(aktuell))
                        {
                            stapel.Push(aktuell);
                            durchsucht--;
                            continue;
                        }

                        bearbeitet.Add(aktuell);
                        if (!neu)
                        {
                            nachgeführt++;
                        }

                        angefangen = null;
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (Exception ex)
                    {
                        angefangen = null;
                        if (await NochEinmalAsync(aktuell))
                        {
                            stapel.Push(aktuell);
                            durchsucht--;
                            continue;
                        }

                        // Ein unlesbarer Ordner hält den Rest nicht auf.
                        fehler++;
                        letzterFehler = $"„{Path.GetFileName(aktuell)}“: {ex.Message}";
                    }
                }

                // ── Durchgang 2: Körperhaltungen für jeden Ordner, in dem welche fehlen ──
                //
                // Darunter alle Ordner mit neuen oder geänderten Bildern aus Durchgang 1,
                // und dazu, was ein früher abgebrochener Durchgang 2 liegen liess.
                IndexVerlaufClip.Beende(abgebrochen: false);
                if (haltungsAbgleich is not null && haltungsOrdner.Count > 0)
                {
                    imHaltungsDurchgang = true;
                    var hUhr = System.Diagnostics.Stopwatch.StartNew();
                    IndexVerlaufHaltung.Starte();
                    wiederholt.Clear();

                    for (int i = 0; i < haltungsOrdner.Count; i++)
                    {
                        token.ThrowIfCancellationRequested();

                        string ordner = haltungsOrdner[i];
                        string kopf = $"Körperhaltungen, Ordner {i + 1}/{haltungsOrdner.Count}";
                        int nr = i;

                        IndexFortschritt = 100.0 * nr / haltungsOrdner.Count;
                        IndexFortschrittText = $"{kopf} …";
                        IndexLaufOrdner = $"„{OrdnerAnzeigename(ordner)}“";
                        IndexVerlaufHaltung.NächsterAbschnitt();

                        // Hier ist die Gesamtzahl bekannt, also ein Balken und eine Restzeit
                        // über alle Ordner dieses Durchgangs.
                        var hFortschritt = new Progress<(int Fertig, int Gesamt)>(p =>
                        {
                            if (token.IsCancellationRequested)
                            {
                                return;
                            }

                            double imOrdner = p.Gesamt > 0 ? (double)p.Fertig / p.Gesamt : 0;
                            double anteil = (nr + imOrdner) / haltungsOrdner.Count;
                            IndexFortschritt = 100.0 * anteil;
                            IndexVerlaufHaltung.Stand(p.Fertig);

                            int restSek = anteil > 0.001
                                ? (int)Math.Ceiling(hUhr.Elapsed.TotalSeconds * (1 - anteil) / anteil)
                                : 0;
                            string rest = FormatiereRestzeit(restSek);

                            IndexFortschrittText = rest.Length > 0
                                ? $"{kopf} – Bild {p.Fertig}/{p.Gesamt} – insgesamt noch ~{rest}"
                                : $"{kopf} – Bild {p.Fertig}/{p.Gesamt}…";
                        });

                        try
                        {
                            // Ein fehlender Ordner und ein nicht lesbares Bild werfen hier
                            // nichts, deshalb danach nachsehen, ob etwas offen blieb.
                            bool lücken = await Task.Run(() =>
                            {
                                haltungsAbgleich.BestimmeOrdner(ordner, hFortschritt, token, IndexVerlaufHaltung.Sammler);
                                return !Laufwerkskunde.IstErreichbar(ordner)
                                    || haltungsAbgleich.OrdnerMitLuecken([ordner], null, token).Count > 0;
                            }, token);
                            token.ThrowIfCancellationRequested();

                            // Das Warten zählt nicht für die Restzeit.
                            hUhr.Stop();
                            bool nochmal = lücken && await NochEinmalAsync(ordner);
                            hUhr.Start();
                            if (nochmal)
                            {
                                i--;
                                continue;
                            }

                            haltungFertig++;
                        }
                        catch (OperationCanceledException)
                        {
                            throw;
                        }
                        catch (Exception ex)
                        {
                            hUhr.Stop();
                            bool nochmal = await NochEinmalAsync(ordner);
                            hUhr.Start();
                            if (nochmal)
                            {
                                i--;
                                continue;
                            }

                            fehler++;
                            letzterFehler = $"„{Path.GetFileName(ordner)}“ (Körperhaltungen): {ex.Message}";
                        }
                    }

                    IndexVerlaufHaltung.Beende(abgebrochen: false);
                }
                else if (haltungsAbgleich is not null)
                {
                    IndexVerlaufHaltung.NichtsZuTun();
                }

                IndexFortschritt = 100;

                string schonDaText = vorhanden.Count == 0
                    ? string.Empty
                    : vorhanden.Count == 1
                        ? " 1 Ordner war schon vollständig indexiert."
                        : $" {vorhanden.Count} Ordner waren schon vollständig indexiert.";

                string fehlerText = fehler == 0
                    ? string.Empty
                    : fehler == 1
                        ? $" 1 Fehler – {letzterFehler}"
                        : $" {fehler} Fehler, zuletzt {letzterFehler}";

                // Sonst wundert man sich über die lange Laufzeit und den Knick im Verlauf.
                string aussetzerText = aussetzer == 0
                    ? string.Empty
                    : aussetzer == 1
                        ? " Das Laufwerk war zwischendurch einmal weg."
                        : $" Das Laufwerk war zwischendurch {aussetzer}-mal weg.";

                if (bearbeitet.Count == 0 && haltungsOrdner.Count == 0 && fehler == 0)
                {
                    IndexFortschrittText = vorhanden.Count == 0
                        ? "Dort liegen keine lesbaren Bilder."
                        : "Nichts zu tun:" + schonDaText;
                    return;
                }

                string haltungText = haltungFertig == 0
                    ? string.Empty
                    : haltungFertig == 1
                        ? " Körperhaltungen in 1 Ordner ergänzt."
                        : $" Körperhaltungen in {haltungFertig} Ordnern ergänzt.";

                int neuIndexiert = bearbeitet.Count - nachgeführt;
                var teile = new List<string>();
                if (neuIndexiert > 0)
                {
                    teile.Add($"{neuIndexiert} Ordner neu indexiert");
                }

                if (nachgeführt > 0)
                {
                    teile.Add($"{nachgeführt} Ordner nachgeführt");
                }

                // Waren alle CLIP-Indexe vollständig, steht das schon in schonDaText.
                string clipText = teile.Count == 0
                    ? string.Empty
                    : $" {string.Join(", ", teile)}, {berechnet} Bilder berechnet.";

                IndexFortschrittText = $"Fertig:{clipText}{haltungText}{schonDaText}{aussetzerText}{fehlerText}";

                if (_alleSuchTreffer.Count > 0)
                {
                    SucheStatus = "Index aktualisiert – Treffer noch vom vorigen Stand, für neue Bilder erneut suchen.";
                }
            }
            catch (OperationCanceledException)
            {
                if (imHaltungsDurchgang)
                {
                    IndexFortschrittText =
                        $"Körperhaltungen abgebrochen nach {haltungFertig} von {haltungsOrdner.Count} Ordnern. "
                        + "Die CLIP-Indexe sind fertig; die fehlenden Haltungen holt der nächste Lauf nach.";
                }
                else
                {
                    // Der angefangene Ordner hat jetzt eine unvollständige Indexdatei. Der
                    // nächste Lauf erkennt das am Abgleich und führt ihn nach.
                    string restText = angefangen is null
                        ? string.Empty
                        : $" „{Path.GetFileName(angefangen)}“ ist nur zum Teil indexiert – der nächste Lauf ergänzt den Rest.";

                    IndexFortschrittText = $"Abgebrochen nach {bearbeitet.Count} Ordnern.{restText}";
                }
            }
            catch (Exception ex)
            {
                IndexFortschrittText = "Fehler beim Indexieren: " + ex.Message;
            }
            finally
            {
                IndexOrdnerVerzeichnis.MerkeVorhandene(vorhanden);
                BeendeIndexVerlauf(token.IsCancellationRequested);
                IndexLaufOrdner = string.Empty;
                IndexLaeuft = false;
                AktualisiereIndexOrdner();

                // Lag der Ordner des gewählten Bildes im Baum, hat er jetzt einen Index:
                // „Schema-ähnlich" freischalten und die Filter nachziehen.
                if (!string.IsNullOrEmpty(bildOrdner)
                    && bearbeitet.Contains(bildOrdner, StringComparer.OrdinalIgnoreCase))
                {
                    PruefeAktuellerOrdnerIndiziert(erzwingen: true);
                    await AktualisiereFilterOptionenAsync();
                }
            }
        }

        /// <summary>
        /// Wartet, falls das Laufwerk hinter <paramref name="ordner"/> weg ist, bis es unter
        /// demselben Buchstaben zurück ist oder der Lauf abgebrochen wird. Eine USB-Platte
        /// meldet sich nach einem Aussetzer meist von selbst wieder.
        /// </summary>
        /// <returns>True, wenn gewartet wurde; False, wenn das Laufwerk da ist.</returns>
        private async Task<bool> WarteAufLaufwerkAsync(string ordner, CancellationToken token)
        {
            if (await Task.Run(() => Laufwerkskunde.IstErreichbar(ordner), token))
            {
                return false;
            }

            string laufwerk = (Path.GetPathRoot(ordner) ?? ordner).TrimEnd(Path.DirectorySeparatorChar);
            IndexFortschrittText = $"Laufwerk {laufwerk} ist weg – es geht weiter, sobald es wieder da ist.";

            do
            {
                await Task.Delay(TimeSpan.FromSeconds(3), token);
            }
            while (!await Task.Run(() => Laufwerkskunde.IstErreichbar(ordner), token));

            return true;
        }

        /// <summary>
        /// Versteckte Einträge gehören dazu — dieselbe Auswahl wie <c>Directory.EnumerateFiles</c>
        /// im Index, sonst wiche der Abgleich vom Indexlauf ab. Unzugängliches wird
        /// übergangen statt den ganzen Lauf abzubrechen.
        /// </summary>
        private static readonly EnumerationOptions BaumOptionen = new()
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
        };

        private static readonly EnumerationOptions OrdnerOptionen = new()
        {
            RecurseSubdirectories = false,
            IgnoreInaccessible = true,
            AttributesToSkip = 0,
        };

        /// <summary>
        /// Systemordner (Papierkorb, System Volume Information) nicht betreten: Bilder im
        /// Papierkorb sind gelöschte Bilder.
        /// </summary>
        private static bool IstDurchsuchbar(FileAttributes attribute)
            => (attribute & FileAttributes.System) == 0;

        /// <summary>
        /// Liegt irgendwo im Baum ein Bild, das der Index aufnimmt? Hört beim ersten Fund
        /// auf. Die Aufzählung arbeitet einen Ordner ganz ab, bevor sie in Unterordner geht —
        /// Bilder direkt in der Wurzel sind also sofort gefunden.
        /// </summary>
        private static bool BaumHatBilder(string wurzel, CancellationToken token)
        {
            var suche = new FileSystemEnumerable<bool>(
                wurzel,
                (ref FileSystemEntry _) => true,
                BaumOptionen)
            {
                ShouldIncludePredicate = (ref FileSystemEntry e) =>
                    !e.IsDirectory && ImageMatching.Core.ImageIndex.IstIndexBild(e.FileName),
                ShouldRecursePredicate = (ref FileSystemEntry e) =>
                {
                    token.ThrowIfCancellationRequested();
                    return IstDurchsuchbar(e.Attributes);
                },
            };

            return suche.Any();
        }

        /// <summary>Ein Ordner beim Durchlaufen des Baums.</summary>
        /// <param name="Abweichungen">
        /// Was ein Indexlauf hier ändern würde; 0 = nichts zu tun. Ohne Index ist das die
        /// Zahl der Bilder.
        /// </param>
        /// <param name="HaltungenFehlend">Bilder ohne gültige Körperhaltung; 0 auch, wenn nicht geprüft wurde.</param>
        /// <param name="Unterordner">Nach Namen sortiert, in dieser Reihenfolge abzuarbeiten.</param>
        /// <param name="Lesbar">False = beim Lesen gescheitert; die übrigen Angaben sind dann unvollständig.</param>
        private sealed record OrdnerBefund(bool HatIndex, int Abweichungen, int HaltungenFehlend, List<string> Unterordner, bool Lesbar);

        /// <summary>Letzter Teil des Pfads; bei einem ganzen Laufwerk (D:\) gibt es keinen, dann der Pfad.</summary>
        private static string OrdnerAnzeigename(string ordner)
            => Path.GetFileName(ordner) is { Length: > 0 } name ? name : ordner;

        /// <summary>
        /// Liest einen Ordner in einem einzigen Durchgang: Bilder mit Grösse und
        /// Änderungszeit, dazu die Unterordner. Liegt ein Index da, wird er gegen die Bilder
        /// abgeglichen, ebenso die Körperhaltungen. Ein Ordner ohne Zugriffsrecht liefert
        /// einfach nichts; scheitert das Lesen, ist der Befund nicht <c>Lesbar</c>.
        /// </summary>
        /// <param name="haltungen">Null = Körperhaltungen nicht abgleichen (Modelle fehlen).</param>
        private static OrdnerBefund PruefeOrdnerFuerIndex(string ordner, HaltungsService? haltungen, CancellationToken token)
        {
            var bilder = new List<(string Pfad, long Groesse, long Ticks)>();
            var unterordner = new List<string>();
            bool hatIndex = false;
            int abweichungen = 0;
            int haltungenFehlend = 0;
            bool lesbar = true;

            try
            {
                var eintraege = new FileSystemEnumerable<(bool IstOrdner, string Pfad, long Groesse, long Ticks)>(
                    ordner,
                    (ref FileSystemEntry e) => e.IsDirectory
                        ? (true, e.ToFullPath(), 0L, 0L)
                        : (false, e.ToFullPath(), e.Length, e.LastWriteTimeUtc.UtcTicks),
                    OrdnerOptionen)
                {
                    ShouldIncludePredicate = (ref FileSystemEntry e) => e.IsDirectory
                        ? IstDurchsuchbar(e.Attributes)
                        : ImageMatching.Core.ImageIndex.IstIndexBild(e.FileName),
                };

                foreach (var e in eintraege)
                {
                    if (e.IstOrdner)
                    {
                        unterordner.Add(e.Pfad);
                    }
                    else
                    {
                        bilder.Add((e.Pfad, e.Groesse, e.Ticks));
                    }
                }

                unterordner.Sort(StringComparer.OrdinalIgnoreCase);
                token.ThrowIfCancellationRequested();

                string cache = Path.Combine(ordner, BildAnalyseService.CacheDateiName);
                hatIndex = File.Exists(cache);
                abweichungen = hatIndex
                    ? ImageMatching.Core.ImageIndex.ZaehleAbweichungen(cache, bilder)
                    : bilder.Count;

                token.ThrowIfCancellationRequested();
                haltungenFehlend = haltungen?.ZaehleFehlende(bilder) ?? 0;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // Laufwerk weg, Lesefehler o. ä. – der Aufrufer entscheidet über einen zweiten Versuch.
                lesbar = false;
            }

            return new OrdnerBefund(hatIndex, abweichungen, haltungenFehlend, unterordner, lesbar);
        }

        #endregion

        #region Suchbereich

        /// <summary>
        /// Die Ablagen, die diese Anwendung selbst anlegt.
        ///
        /// Dient dem Erkennen einer Ablage — etwa für „eine Ebene hoch", das nur aus
        /// einer Ablage heraus führen darf. <b>Kein</b> Ausschluss für den Suchbereich:
        /// Warum, steht bei <see cref="ErmittleSuchOrdner(int)"/>.
        /// </summary>
        private static readonly string[] AussortiertOrdner =
            { "kein_Fav", "KI_Fehler", "Doppelt", "Besonders", "Wasserzeichen" };

        /// <summary>Nur der Ordner des angezeigten Bildes (bisheriges Verhalten).</summary>
        public const int BereichOrdner = 0;

        /// <summary>Der Ordner des Bildes und alles darunter, was indiziert ist.</summary>
        public const int BereichZweig = 1;

        /// <summary>Alle bekannten indizierten Ordner.</summary>
        public const int BereichAlle = 2;

        /// <summary>
        /// Suchbereich für „Schema-ähnlich". Absichtlich ein einzelner Schalter am Knopf
        /// statt mehrerer Knöpfe — sonst gäbe es je Bereich einen eigenen Befehl, einen
        /// eigenen Abbrechen-Knopf und einen eigenen Fortschritt für dieselbe Sache.
        /// </summary>
        [ObservableProperty]
        public partial int Suchbereich { get; set; } = BereichOrdner;

        partial void OnSuchbereichChanged(int value) => AktualisiereSuchbereichText();

        /// <summary>
        /// Meldet alles, was vom Bereich abhängt. Auch nach einem Ordnerwechsel zu rufen,
        /// weil sich dann die Anzahl der betroffenen Ordner ändert.
        /// </summary>
        private void AktualisiereSuchbereichText()
        {
            OnPropertyChanged(nameof(SuchbereichText));
            OnPropertyChanged(nameof(SchemaKnopfText));
            OnPropertyChanged(nameof(SuchfeldBereichText));
            OnPropertyChanged(nameof(BereichZweigText));
            OnPropertyChanged(nameof(BereichAlleText));
            OnPropertyChanged(nameof(BereichIstOrdner));
            OnPropertyChanged(nameof(BereichIstZweig));
            OnPropertyChanged(nameof(BereichIstAlle));
        }

        /// <summary>Beschriftung des Schalters, mit Anzahl — damit der Zustand sichtbar ist.</summary>
        public string SuchbereichText => Suchbereich switch
        {
            BereichZweig => $"mit Unterordnern ({ErmittleSuchOrdner().Count})",
            BereichAlle => $"alle Ordner ({ErmittleSuchOrdner().Count})",
            _ => "dieser Ordner"
        };

        /// <summary>
        /// Beschriftung des Suchknopfes. Im Normalfall kurz, sonst mit dem Bereich —
        /// so bleibt der Zustand sichtbar, ohne dass ein eigenes Feld dafür Platz kostet.
        /// </summary>
        public string SchemaKnopfText => Suchbereich switch
        {
            BereichZweig => $"Ähnliche Bilder · Zweig ({ErmittleSuchOrdner().Count})",
            BereichAlle => $"Ähnliche Bilder · alle ({ErmittleSuchOrdner().Count})",
            _ => "Ähnliche Bilder"
        };

        /// <summary>
        /// Beschriftung des Bereich-Chips im Suchfeld (MNU_SuchbereichFeld). Kurz, weil das
        /// Feld schmal ist; die Anzahl steht dabei, sobald mehr als ein Ordner gemeint ist.
        /// </summary>
        public string SuchfeldBereichText => Suchbereich switch
        {
            BereichZweig => $"Zweig · {ErmittleSuchOrdner().Count}",
            BereichAlle => $"alle · {ErmittleSuchOrdner().Count}",
            _ => "Ordner"
        };

        public string BereichZweigText => $"mit Unterordnern ({ZaehleOrdner(BereichZweig)})";

        public string BereichAlleText => $"alle Ordner ({ZaehleOrdner(BereichAlle)})";

        /// <summary>
        /// Anzahl der Ordner, die ein Bereich umfassen würde — ohne den aktuellen Bereich
        /// anzufassen.
        ///
        /// <c>Suchbereich</c> hier nie kurzzeitig umsetzen: Das löst die Benachrichtigung
        /// für die Beschriftungen aus, die Bindung liest sie neu, und dabei wird wieder
        /// hier hereingerufen — eine Endlosschleife, die sofort beim Start zum
        /// Stapelüberlauf führt.
        /// </summary>
        private int ZaehleOrdner(int bereich) => ErmittleSuchOrdner(bereich).Count;

        // Für die Häkchen im Aufklappmenü. Als drei Eigenschaften statt eines Konverters:
        // MenuItem.IsChecked ist ein bool, und das Setzen auf false beim Abwählen soll
        // nichts bewirken – die Auswahl wird über das jeweils angeklickte Element gesetzt.
        public bool BereichIstOrdner
        {
            get => Suchbereich == BereichOrdner;
            set
            {
                if (value)
                {
                    Suchbereich = BereichOrdner;
                }
            }
        }

        public bool BereichIstZweig
        {
            get => Suchbereich == BereichZweig;
            set
            {
                if (value)
                {
                    Suchbereich = BereichZweig;
                }
            }
        }

        public bool BereichIstAlle
        {
            get => Suchbereich == BereichAlle;
            set
            {
                if (value)
                {
                    Suchbereich = BereichAlle;
                }
            }
        }

        /// <summary>
        /// Welche Ordner der gewählte Bereich tatsächlich umfasst — fehlende sind bereits
        /// aussortiert.
        /// </summary>
        public System.Collections.Generic.List<string> ErmittleSuchOrdner()
            => ErmittleSuchOrdner(Suchbereich);

        /// <summary>
        /// Wie oben, aber für einen ausdrücklich angegebenen Bereich — damit sich die
        /// Ordnerzahlen der Menüpunkte berechnen lassen, ohne die Auswahl zu verändern.
        ///
        /// <b>Die Ablagen dieser Anwendung werden mitgesucht</b>, sofern sie indiziert
        /// sind — keine Ausschlussliste. In <c>bekannt</c> steht nur, was eine Indexdatei
        /// besitzt, und die entsteht ausschliesslich durch ausdrückliches Indexieren — des
        /// geladenen Ordners oder eines gewählten Ordnerbaums. Ein <c>kein_Fav</c> kommt
        /// also nie versehentlich hinein — wer es indiziert, will die Nachlese: das noch liegengebliebene Bild
        /// als Anfrage nehmen und seine schon weggelegten Geschwister wiederfinden. Ein
        /// Ausschluss nähme genau die heraus, und der Zweig schrumpfte auf den
        /// Ausgangsordner zurück.
        /// </summary>
        public System.Collections.Generic.List<string> ErmittleSuchOrdner(int bereich)
        {
            var leer = new System.Collections.Generic.List<string>();

            // Der geladene Ordner ist das Mass, nicht das gewählte Bild: Steht die
            // Auswahl auf einem bereits verschobenen — roten — Eintrag, zeigt dessen
            // Pfad in die Ablage. Der Zweig hinge dann unter kein_Fav statt unter dem
            // Künstlerordner, und gesucht würde trotzdem im geladenen Ordner, weil
            // CommandExecuteSchemaAehnlich von dort ausgeht. Dieselbe Begründung wie
            // bei CanExecuteOrdnerEineEbeneHoch.
            string? heimat = GeladenerOrdner() ?? AktuellerBildOrdner();
            if (string.IsNullOrEmpty(heimat))
            {
                return leer;
            }

            if (bereich == BereichOrdner)
            {
                return new System.Collections.Generic.List<string> { heimat };
            }

            // Ohne frische Existenzprüfung: Diese Methode hängt an vier Beschriftungen
            // und wird bei jedem Ordnerwechsel mehrfach im UI-Faden ausgewertet. Die
            // Prüfung wäre dort je Eintrag ein Gang ans Dateisystem — auf einer
            // schlafenden USB-Platte oder einem getrennten Netzpfad Sekunden. Was hier
            // durchrutscht, fängt die Suche selbst ab; Begründung bei
            // IndexOrdnerVerzeichnis.Alle(bool).
            var bekannt = IndexOrdnerVerzeichnis.Alle(pruefen: false)
                .Where(e => e.Existiert)
                .Select(e => e.Pfad);

            if (bereich == BereichZweig)
            {
                string wurzel = heimat.TrimEnd(System.IO.Path.DirectorySeparatorChar)
                                + System.IO.Path.DirectorySeparatorChar;

                bekannt = bekannt.Where(p =>
                    string.Equals(p, heimat, System.StringComparison.OrdinalIgnoreCase)
                    || p.StartsWith(wurzel, System.StringComparison.OrdinalIgnoreCase));
            }

            // Der eigene Ordner gehört immer dazu, auch wenn er noch nicht im
            // Verzeichnis steht – sonst fehlte ausgerechnet das Anfragebild. Und er
            // steht vorn: SucheNachSerieInOrdnernAsync nimmt den ersten Eintrag als
            // Heimat, wenn das Anfragebild selbst in einem Ordner ohne Index liegt.
            var ergebnis = new System.Collections.Generic.List<string> { heimat };

            ergebnis.AddRange(bekannt.Where(p =>
                !string.Equals(p, heimat, System.StringComparison.OrdinalIgnoreCase)));

            return ergebnis;
        }

        /// <summary>True, wenn der Ordner eine der Ablagen dieser Anwendung ist.</summary>
        private static bool IstAussortiert(string pfad)
        {
            string name = System.IO.Path.GetFileName(
                pfad.TrimEnd(System.IO.Path.DirectorySeparatorChar));

            return AussortiertOrdner.Contains(name, System.StringComparer.OrdinalIgnoreCase);
        }

        #endregion
    }
}
