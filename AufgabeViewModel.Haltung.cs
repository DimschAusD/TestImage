using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TestImage.Bildersuche;

namespace TestImage
{
    /// <summary>
    /// „Haltung zeigen" in der Begriffe-Karte: das gewählte Bild mit dem Skelett, das
    /// „Ähnliche Form" für den Vergleich benutzt. So sieht man, ob Kopf, Schultern, Arme und
    /// Beine richtig erkannt wurden, bevor man einer Trefferliste traut.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>Eingeschaltet bleibt es beim Blättern an und zieht mit jedem Bild nach.</summary>
        [ObservableProperty]
        public partial bool HaltungZeigenAktiv { get; set; }

        /// <summary>Das gewählte Bild mit eingezeichneten Körperpunkten und Verbindungslinien.</summary>
        [ObservableProperty]
        public partial ImageSource? HaltungsBild { get; set; }

        /// <summary>Statuszeile: läuft, fehlende Modelle, Fehler oder wie viele Personen gefunden sind.</summary>
        [ObservableProperty]
        public partial string HaltungsText { get; set; } = string.Empty;

        /// <summary>Je Person, welche Körperteile erkannt, nicht erkannt oder am Rand verworfen sind.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HatHaltungsBefunde))]
        public partial IReadOnlyList<HaltungsBefund> HaltungsBefunde { get; set; } = Array.Empty<HaltungsBefund>();

        /// <summary>Legende und Statuszeile ergeben nur mit mindestens einer Figur Sinn.</summary>
        public bool HatHaltungsBefunde => HaltungsBefunde.Count > 0;

        /// <summary>
        /// Erklärung, wenn „Ähnliche Form“ für dieses Bild nicht nach Haltung ordnen kann (keine
        /// Person, zu wenig Körperpunkte); sonst leer.
        /// </summary>
        [ObservableProperty]
        public partial string HaltungsLeerHinweis { get; set; } = string.Empty;

        /// <summary>
        /// Die Hauptfigur für „Ähnliche Form": die mit den meisten gesehenen Körperpunkten
        /// (Schultern abwärts), bei Gleichstand die grössere. Unter drei Punkten lässt sich
        /// keine Haltung vergleichen — dann null.
        /// </summary>
        internal static Haltung? WaehleFormFigur(IReadOnlyList<Haltung> personen)
        {
            var figur = personen.OrderByDescending(h => h.SichtbareKoerperpunkte).FirstOrDefault();
            return figur is not null && figur.SichtbareKoerperpunkte >= MindestPunkteForm ? figur : null;
        }

        /// <summary>So viele Körperpunkte von den Schultern abwärts braucht eine Figur für den Haltungsvergleich.</summary>
        private const int MindestPunkteForm = 3;

        /// <summary>
        /// Alle Figuren eines Bildes, die „Ähnliche Form" vergleichen kann: jede Person mit
        /// genug Körperpunkten. Ein Skelett im Tier zählt nur, wenn es keine Person gibt.
        /// </summary>
        private static IReadOnlyList<Haltung> VergleichbareFiguren(IReadOnlyList<Haltung> personen)
        {
            var figuren = personen.Where(p => p.Tier is null && p.SichtbareKoerperpunkte >= MindestPunkteForm).ToList();
            if (figuren.Count == 0 && WaehleFormFigur(personen) is { } einzige)
                figuren.Add(einzige);
            return figuren;
        }

        /// <summary>
        /// Personen, die der Nutzer im angezeigten Bild abgewählt hat (Stelle in der
        /// Befundliste). Gilt nur für dieses Bild; ein anderes beginnt wieder mit allen.
        /// </summary>
        private (string Pfad, HashSet<int> Stellen)? _formAbgewaehlt;

        /// <summary>
        /// Die Figuren, mit denen „Ähnliche Form" zu diesem Bild sucht: alle vergleichbaren
        /// ohne die abgewählten.
        /// </summary>
        private IReadOnlyList<Haltung> FormFiguren(string? pfad, IReadOnlyList<Haltung> personen)
        {
            var figuren = VergleichbareFiguren(personen);
            if (_formAbgewaehlt is not { } ab || !string.Equals(ab.Pfad, pfad, StringComparison.OrdinalIgnoreCase))
                return figuren;

            var gewaehlt = figuren
                .Where(f => !Enumerable.Range(0, personen.Count).Any(i => ReferenceEquals(personen[i], f) && ab.Stellen.Contains(i)))
                .ToList();
            return gewaehlt.Count > 0 ? gewaehlt : figuren;
        }

        /// <summary>Eine Person wurde in ihrer Karte an- oder abgewählt; wirkt ab der nächsten Suche.</summary>
        private void FormFigurUmgeschaltet()
        {
            if (SelectedBildchen?.BName is not { Length: > 0 } pfad || _haltungsGrundbild is null)
                return;

            var befunde = HaltungsBefunde;
            _formAbgewaehlt = (pfad, Enumerable.Range(0, befunde.Count)
                .Where(i => befunde[i].IstWaehlbar && !befunde[i].IstVergleichsfigur)
                .ToHashSet());
            SetzeFormAuswahl(befunde);
            HaltungsBild = ZeichneHaltungen(_haltungsGrundbild, _haltungsPersonen, _haltungsHervorgehoben, FormFiguren(pfad, _haltungsPersonen));
        }

        /// <summary>Sperrt das letzte Häkchen — ohne Figur gäbe es nichts zu suchen — und setzt die Hinweise der Kartenköpfe.</summary>
        private static void SetzeFormAuswahl(IReadOnlyList<HaltungsBefund> befunde)
        {
            int gewaehlt = befunde.Count(b => b.IstVergleichsfigur);
            foreach (var b in befunde)
            {
                b.IstUmschaltbar = b.IstWaehlbar && !(b.IstVergleichsfigur && gewaehlt == 1);
                b.Gesamt.Hinweis = $"{b.PunkteGesehen} von 17 Körperpunkten sicher gesehen. "
                    + (!b.IstVergleichsfigur
                        ? b.IstWaehlbar
                            ? "Diese Person ist abgewählt, „Ähnliche Form“ sucht ohne sie."
                            : "Für „Ähnliche Form“ zählt diese Figur nicht."
                        : gewaehlt > 1
                            ? "„Ähnliche Form“ sucht Bilder, auf denen alle gewählten Personen ein Gegenstück haben."
                            : "Mit dieser Figur sucht „Ähnliche Form“.")
                    + " Klicken klappt die Einzelheiten auf oder zu.";
            }
        }

        /// <summary>
        /// „2 Personen erkannt", bei Tierporträts „Keine Person erkannt – vermutlich Hund".
        /// Ein Skelett im Tier zählt nicht als Person (<see cref="Haltung.Tier"/>).
        /// </summary>
        private static string HaltungsÜberschrift(IReadOnlyList<Haltung> figuren)
        {
            int personen = figuren.Count(f => f.Tier is null);
            string text = personen switch
            {
                0 => "Keine Person erkannt",
                1 => "1 Person erkannt",
                _ => $"{personen} Personen erkannt",
            };

            var tiere = figuren.Where(f => f.Tier is not null).Select(f => TierName(f.Tier!)).Distinct().ToList();

            // Ohne jede Figur lässt sich „keine Person" nicht behaupten: Bei einer Nahaufnahme
            // des Gesichts sieht RTMPose zu wenige Körperpunkte, und YOLOX wie CLIP bewerten
            // solche Porträts nicht höher als abstrakte Bilder. Sicher ist nur: kein Körper.
            if (personen == 0 && tiere.Count == 0)
                return "Kein Körper erkannt";

            if (tiere.Count > 0)
            {
                text += (personen == 0 ? " – vermutlich " : ", dazu vermutlich ") + string.Join(", ", tiere);
            }

            return text;
        }

        /// <summary>Deutscher Name der COCO-Tierklassen aus <see cref="ImageMatching.Cnn.YoloxPersonenErkenner"/>.</summary>
        private static string TierName(string cocoKlasse) => cocoKlasse switch
        {
            "bird" => "Vogel",
            "cat" => "Katze",
            "dog" => "Hund",
            "horse" => "Pferd",
            "sheep" => "Schaf",
            "cow" => "Kuh",
            "elephant" => "Elefant",
            "bear" => "Bär",
            "zebra" => "Zebra",
            "giraffe" => "Giraffe",
            _ => cocoKlasse,
        };

        /// <summary>Statuszeile unter den Befunden: Messwerte und Erklärung zum Eintrag unter dem Mauszeiger.</summary>
        [ObservableProperty]
        public partial string HaltungsHinweis { get; set; } = string.Empty;

        /// <summary>
        /// Eintrag unter dem Mauszeiger: Ein <see cref="HaltungsTeil"/> setzt seinen Hinweis
        /// und hebt seine Linien im Bild hervor, ein Text nur den Hinweis, null leert beides.
        /// </summary>
        [RelayCommand]
        private void CommandExecuteHaltungsHinweis(object? eintrag)
        {
            var teil = eintrag as HaltungsTeil;
            HaltungsHinweis = teil?.Hinweis ?? eintrag as string ?? string.Empty;
            HebeHaltungsTeilHervor(teil?.Punkte.Length > 0 ? teil : null);
        }

        /// <summary>Grundlage zum Neuzeichnen beim Hervorheben, ohne neu zu rechnen.</summary>
        private BitmapSource? _haltungsGrundbild;

        private IReadOnlyList<Haltung> _haltungsPersonen = Array.Empty<Haltung>();

        private HaltungsTeil? _haltungsHervorgehoben;

        private void HebeHaltungsTeilHervor(HaltungsTeil? teil)
        {
            if (ReferenceEquals(teil, _haltungsHervorgehoben) || _haltungsGrundbild is null)
                return;

            _haltungsHervorgehoben = teil;
            HaltungsBild = ZeichneHaltungen(_haltungsGrundbild, _haltungsPersonen, teil, FormFiguren(SelectedBildchen?.BName, _haltungsPersonen));
        }

        /// <summary>Bricht die Berechnung zum vorigen Bild ab, wenn schon weitergeblättert ist.</summary>
        private CancellationTokenSource? _haltungsAbbruch;

        /// <summary>Schaltet die Skelett-Anzeige ein oder aus.</summary>
        [RelayCommand]
        private void CommandExecuteHaltungZeigen()
        {
            HaltungZeigenAktiv = !HaltungZeigenAktiv;
            _ = AktualisiereHaltungsBildAsync();
        }

        /// <summary>
        /// Rechnet die Anzeige zum gewählten Bild neu — beim Einschalten und bei jedem
        /// Bildwechsel (aus <see cref="PruefeAktuellerOrdnerIndiziert"/>). Ausgeschaltet
        /// räumt es nur ab.
        /// </summary>
        private async Task AktualisiereHaltungsBildAsync()
        {
            _haltungsAbbruch?.Cancel();
            _haltungsAbbruch = null;
            if (CommandExecuteHaltungMitRtmPoseLCommand.IsRunning)
                CommandExecuteHaltungMitRtmPoseLCancelCommand.Execute(null);
            HaltungsBild = null;
            HaltungsText = string.Empty;
            HaltungsBefunde = Array.Empty<HaltungsBefund>();
            HaltungsHinweis = string.Empty;
            HaltungsLeerHinweis = string.Empty;
            _haltungsGrundbild = null;
            _haltungsPersonen = Array.Empty<Haltung>();
            _haltungsHervorgehoben = null;
            CommandExecuteHaltungMitRtmPoseLCommand.NotifyCanExecuteChanged();

            string? pfad = SelectedBildchen?.BName;

            // Rechnet der Vorlauf gerade genau dieses Bild, läuft er weiter und wird unten
            // abgewartet — ein Neubeginn verschenkte, was schon gerechnet ist.
            if (_haltungsVorlauf is { } alt
                && (!HaltungZeigenAktiv || !string.Equals(alt.Pfad, pfad, StringComparison.OrdinalIgnoreCase)))
            {
                alt.Abbruch.Cancel();
                _haltungsVorlauf = null;
            }

            if (!HaltungZeigenAktiv || string.IsNullOrEmpty(pfad))
                return;

            var vorlauf = _haltungsVorlauf?.Lauf;
            var cts = new CancellationTokenSource();
            _haltungsAbbruch = cts;
            var token = cts.Token;
            HaltungsText = "Bestimme Haltung…";

            // Das Bild schon ohne Skelett zeigen, während noch gerechnet wird: So ist zu
            // sehen, dass der Klick angekommen ist, und die Pfeile darunter rutschen nicht
            // für die ganze Rechenzeit nach oben.
            var vorabBild = new Progress<BitmapSource>(b =>
            {
                if (!token.IsCancellationRequested && _haltungsGrundbild is null)
                    HaltungsBild = b;
            });

            var dienst = HaltungsDienst;
            try
            {
                // Eigener Faden statt Thread-Pool: Während der Haltungsphase des
                // Indexierens belegt deren Parallel.ForEach alle Pool-Fäden, ein Task.Run
                // wartete dann, bis der Pool einen weiteren Faden nachschiebt.
                var ergebnis = await Task.Factory.StartNew(() =>
                {
                    // Ein laufendes Indexieren hält an, bis dieses Bild fertig ist.
                    using var vorfahrt = KlickVorfahrt.Nimm();

                    if (!dienst.Verfuegbar)
                        return (Verfuegbar: false, Bild: (BitmapSource?)null, Personen: (IReadOnlyList<Haltung>?)null);

                    // Dieselbe Ladegrösse wie für die Körperpunkte — dann liegen sie ohne
                    // Umrechnung richtig.
                    var rgb = WpfImaging.LoadRgb(pfad, 640);
                    var bild = BitmapSource.Create(rgb.Width, rgb.Height, 96, 96,
                        PixelFormats.Rgb24, null, rgb.Pixels, rgb.Width * 3);
                    bild.Freeze();
                    token.ThrowIfCancellationRequested();
                    ((IProgress<BitmapSource>)vorabBild).Report(bild);

                    if (vorlauf is not null)
                    {
                        // Scheitert der Vorlauf, rechnet HoleHaltungen das Bild eben selbst.
                        try { vorlauf.Wait(token); }
                        catch (AggregateException) { }
                    }

                    // Ohne Speichern — geschrieben wird erst, wenn das Skelett schon zu sehen ist (finally).
                    var haltungen = dienst.HoleHaltungen(new[] { pfad }, null, token, speichern: false);
                    token.ThrowIfCancellationRequested();

                    return (Verfuegbar: true, Bild: (BitmapSource?)bild,
                            Personen: haltungen.TryGetValue(pfad, out var p) ? p : null);
                }, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

                if (token.IsCancellationRequested)
                    return;

                if (!ergebnis.Verfuegbar)
                {
                    HaltungsText = "Dafür fehlen models\\rtmpose-m_body7.onnx oder models\\yolox_s.onnx.";
                    return;
                }

                ZeigeHaltungsErgebnis(ergebnis.Bild!, ergebnis.Personen ?? Array.Empty<Haltung>());
                _rtmPoseLVerfuegbar = dienst.GrossesModellVerfuegbar;
                CommandExecuteHaltungMitRtmPoseLCommand.NotifyCanExecuteChanged();
                _ = BestimmeHaltungenVorausAsync(dienst, token);
            }
            catch (OperationCanceledException)
            {
                // Weitergeblättert — das neue Bild hat schon seine eigene Berechnung.
            }
            catch (Exception ex)
            {
                if (!token.IsCancellationRequested)
                    HaltungsText = "Haltung nicht bestimmbar: " + ex.Message;
            }
            finally
            {
                // Neu bestimmte Körperpunkte im Hintergrund schreiben, auch nach dem
                // Weiterblättern. Ist nichts neu, schreibt SpeichereOffene nichts.
                _ = Task.Run(dienst.SpeichereOffene);
            }
        }

        /// <summary>So viele Nachbarbilder rechnet „Haltung zeigen" voraus, in Blätterrichtung zuerst.</summary>
        private const int HaltungenVoraus = 2;

        /// <summary>Das Bild, das der Vorlauf gerade rechnet; null, wenn keiner läuft. Nur im UI-Faden.</summary>
        private (string Pfad, CancellationTokenSource Abbruch, Task Lauf)? _haltungsVorlauf;

        /// <summary>
        /// Bestimmt die Haltungen der nächsten Bilder, während das aktuelle angesehen wird —
        /// neben einem laufenden Indexieren kostet jedes sonst nach dem Klick Sekunden. Ohne
        /// <see cref="KlickVorfahrt"/>, damit das Indexieren dabei nicht ganz steht (langsamer
        /// wird es, die Kerne reichen nicht für beides); was hier fertig wird, rechnet es
        /// nicht noch einmal. Aufruf aus dem UI-Faden.
        /// </summary>
        /// <param name="token">Der Auftrag des angezeigten Bildes: Nach dem Weiterblättern beginnt nichts Neues.</param>
        private async Task BestimmeHaltungenVorausAsync(HaltungsService dienst, CancellationToken token)
        {
            foreach (string nachbar in NachbarPfadeSammeln().Take(HaltungenVoraus))
            {
                if (token.IsCancellationRequested)
                    return;

                var abbruch = new CancellationTokenSource();
                var lauf = Task.Factory.StartNew(
                    () => { dienst.HoleHaltungen(new[] { nachbar }, null, abbruch.Token, speichern: false); },
                    abbruch.Token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                _haltungsVorlauf = (nachbar, abbruch, lauf);

                try
                {
                    await lauf;
                }
                catch
                {
                    // Abgebrochen oder nicht lesbar: Beim Hinblättern wird das Bild normal
                    // bestimmt, und dort steht dann auch die Meldung.
                }

                if (_haltungsVorlauf?.Lauf == lauf)
                    _haltungsVorlauf = null;

                _ = Task.Run(dienst.SpeichereOffene);
            }
        }

        /// <summary>Skelett, Befunde und Statuszeile für das angezeigte Bild setzen.</summary>
        private void ZeigeHaltungsErgebnis(BitmapSource bild, IReadOnlyList<Haltung> personen)
        {
            _haltungsGrundbild = bild;
            _haltungsPersonen = personen;
            _haltungsHervorgehoben = null;

            // Beim Neumessen kann sich die Zahl der Figuren ändern, dann passen die Stellen nicht mehr.
            string? pfad = SelectedBildchen?.BName;
            if (_formAbgewaehlt is { } ab && ab.Stellen.Any(i => i >= personen.Count))
                _formAbgewaehlt = null;

            var figuren = FormFiguren(pfad, personen);
            HaltungsBild = ZeichneHaltungen(bild, personen, null, figuren);
            var befunde = BeschreibeHaltungen(personen, figuren);
            SetzeFormAuswahl(befunde);
            foreach (var befund in befunde)
                befund.Umgeschaltet = FormFigurUmgeschaltet;
            HaltungsBefunde = befunde;
            HaltungsText = HaltungsÜberschrift(personen);
            HaltungsLeerHinweis = personen.Count == 0
                ? "Im Bild ist kein Körper zu erkennen, etwa bei einer Nahaufnahme des Gesichts. „Ähnliche Form“ ordnet dieses Bild darum nur nach Form, ohne Farbe – so findet er auch Tiere und Gegenstände."
                : WaehleFormFigur(personen) is null
                    ? "Keine Figur zeigt mindestens drei Körperpunkte von den Schultern abwärts. „Ähnliche Form“ ordnet dieses Bild darum nur nach Form, ohne Farbe."
                    : string.Empty;
        }

        /// <summary>Ob <c>models\rtmpose-l_body7.onnx</c> geladen ist — beim Anzeigen erfragt, weil das Laden Zeit kostet.</summary>
        private bool _rtmPoseLVerfuegbar;

        /// <summary>Sperrt „Mit RTMPose-l messen", solange es rechnet.</summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteHaltungMitRtmPoseLCommand))]
        public partial bool IsHaltungMitRtmPoseLLäuft { get; set; }

        /// <summary>
        /// Nur wenn ein Skelett angezeigt wird, das Modell da ist und mindestens eine Figur
        /// noch von m stammt — bei lauter l-Figuren käme dasselbe heraus.
        /// </summary>
        private bool CanExecuteCommandHaltungMitRtmPoseL()
            => _rtmPoseLVerfuegbar
               && !IsHaltungMitRtmPoseLLäuft
               && _haltungsGrundbild is not null
               && _haltungsPersonen.Any(p => !p.VonRtmPoseL);

        /// <summary>
        /// Misst das angezeigte Bild mit RTMPose-l neu, alle Figuren — auch die, bei denen m
        /// sicher war und die Stufe l deshalb nicht gerufen hat. Typischer Fall: abgeschnittene
        /// Beine, die m ohne Richtung lässt. Das Ergebnis ersetzt den gespeicherten Eintrag.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteCommandHaltungMitRtmPoseL), IncludeCancelCommand = true)]
        private async Task CommandExecuteHaltungMitRtmPoseL(CancellationToken token)
        {
            string? pfad = SelectedBildchen?.BName;
            var bild = _haltungsGrundbild;
            if (string.IsNullOrEmpty(pfad) || bild is null)
                return;

            IsHaltungMitRtmPoseLLäuft = true;
            var dienst = HaltungsDienst;
            string vorher = HaltungsText;
            HaltungsText = "Messe mit RTMPose-l…";
            try
            {
                // Eigener Faden wie in AktualisiereHaltungsBildAsync.
                var personen = await Task.Factory.StartNew(
                    () =>
                    {
                        using var vorfahrt = KlickVorfahrt.Nimm();
                        return dienst.MissMitRtmPoseL(pfad, token);
                    },
                    token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
                token.ThrowIfCancellationRequested();

                if (personen is null)
                {
                    HaltungsText = "RTMPose-l konnte das Bild nicht messen.";
                    return;
                }

                ZeigeHaltungsErgebnis(bild, personen);
            }
            catch (OperationCanceledException)
            {
                // Weitergeblättert — die Anzeige gehört schon dem neuen Bild.
            }
            catch (Exception ex)
            {
                HaltungsText = "RTMPose-l nicht möglich: " + ex.Message;
            }
            finally
            {
                if (HaltungsText == "Messe mit RTMPose-l…")
                    HaltungsText = vorher;
                IsHaltungMitRtmPoseLLäuft = false;
                _ = Task.Run(dienst.SpeichereOffene);
            }
        }

        // Verbindungslinien zwischen den COCO-Punkten. 0 Nase, 1/2 Augen, 3/4 Ohren,
        // 5/6 Schultern, 7/8 Ellbogen, 9/10 Handgelenke, 11/12 Hüften, 13/14 Knie,
        // 15/16 Knöchel; ungerade = links, gerade = rechts (aus Sicht der Figur).
        private static readonly (int Von, int Nach)[] HaltungsLinien =
        {
            (0, 1), (0, 2), (1, 3), (2, 4),             // Kopf
            (5, 6), (11, 12), (5, 11), (6, 12),         // Rumpf
            (5, 7), (7, 9), (11, 13), (13, 15),         // links
            (6, 8), (8, 10), (12, 14), (14, 16),        // rechts
        };

        private static readonly Brush StiftKopf = Gefroren(Color.FromRgb(0xFA, 0xCC, 0x15));
        private static readonly Brush StiftRumpf = Gefroren(Color.FromRgb(0xF9, 0x73, 0x16));
        private static readonly Brush StiftLinks = Gefroren(Color.FromRgb(0x22, 0xC5, 0x5E));
        private static readonly Brush StiftRechts = Gefroren(Color.FromRgb(0xEC, 0x48, 0x99));

        private static Brush Gefroren(Color farbe)
        {
            var b = new SolidColorBrush(farbe);
            b.Freeze();
            return b;
        }

        private static Brush StiftFuer(int von, int nach)
        {
            if (von <= 4 && nach <= 4)
                return StiftKopf;
            bool links = von % 2 == 1 && nach % 2 == 1;
            bool rechts = von % 2 == 0 && nach % 2 == 0;
            bool gliedmasse = !((von, nach) is (5, 6) or (11, 12) or (5, 11) or (6, 12));
            if (!gliedmasse)
                return StiftRumpf;
            return links ? StiftLinks : rechts ? StiftRechts : StiftRumpf;
        }

        /// <summary>
        /// Ob die Linie zwischen zwei Körperpunkten gezeichnet wird, und ob gestrichelt:
        /// durchgezogen, wenn beide Enden gesehen sind; gestrichelt ein Oberschenkel, der aus
        /// dem Bild läuft — das Knie am Ende ist dann nicht das echte, nur die Richtung zählt.
        /// </summary>
        private static (bool Zeichnen, bool Gestrichelt) LinienArt(Haltung person, int von, int nach)
        {
            bool Gesehen(int k) => person.Koerperpunkt(k).Sicherheit >= HaltungsService.PunktSichtbar;

            if (!Gesehen(von))
                return (false, false);
            if (person.OberschenkelLaeuftHinaus(nach))
                return (true, true);
            return (Gesehen(nach), false);
        }

        /// <summary>Stift für eine Linie des Skeletts; gestrichelt siehe <see cref="LinienArt"/>.</summary>
        private static Pen LinienStift(int von, int nach, double dicke, bool gestrichelt)
        {
            var stift = new Pen(StiftFuer(von, nach), dicke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            if (gestrichelt)
            {
                stift.DashCap = PenLineCap.Round;
                stift.DashStyle = new DashStyle(new double[] { 1.2, 2.4 }, 0);
            }

            return stift;
        }

        /// <summary>
        /// Legt Linien und Punkte über das Bild. Nur gesehene Punkte
        /// (<see cref="HaltungsService.PunktSichtbar"/>) werden gezeichnet; welche Linien,
        /// entscheidet <see cref="LinienArt"/>.
        ///
        /// Mit <paramref name="hervor"/> (Eintrag unter dem Mauszeiger) tritt alles andere
        /// zurück; dessen Linien und Punkte kommen kräftig mit weissem Saum darüber. Nicht
        /// gesehene Punkte des Eintrags erscheinen gestrichelt an der Stelle, an die das
        /// Modell sie geraten hatte.
        /// </summary>
        private static ImageSource ZeichneHaltungen(BitmapSource bild, IReadOnlyList<Haltung> personen, HaltungsTeil? hervor, IReadOnlyList<Haltung> formFiguren)
        {
            double w = bild.PixelWidth, h = bild.PixelHeight;
            double bezug = Math.Max(w, h);
            double dicke = Math.Max(2, bezug / 160);
            Point Lage((float X, float Y, float Sicherheit) p) => new(p.X * bezug, p.Y * bezug);

            var gruppe = new DrawingGroup();
            using (var dc = gruppe.Open())
            {
                dc.DrawImage(bild, new Rect(0, 0, w, h));

                if (hervor is not null)
                {
                    dc.DrawRectangle(Abdunkeln, null, new Rect(0, 0, w, h));
                    dc.PushOpacity(0.5);
                }

                foreach (var person in personen)
                {
                    foreach (var (von, nach) in HaltungsLinien)
                    {
                        var (zeichnen, gestrichelt) = LinienArt(person, von, nach);
                        if (!zeichnen)
                            continue;

                        dc.DrawLine(LinienStift(von, nach, dicke, gestrichelt), Lage(person.Koerperpunkt(von)), Lage(person.Koerperpunkt(nach)));
                    }

                    var rand = new Pen(Brushes.Black, dicke / 3);
                    for (int k = 0; k < 17; k++)
                    {
                        var p = person.Koerperpunkt(k);
                        if (p.Sicherheit >= HaltungsService.PunktSichtbar)
                            dc.DrawEllipse(Brushes.White, rand, Lage(p), dicke * 0.9, dicke * 0.9);
                    }
                }

                if (hervor is not null)
                {
                    dc.Pop();
                    if (hervor.Person < personen.Count)
                        ZeichneHervorhebung(dc, personen[hervor.Person], hervor.Punkte, bezug, dicke);
                }

                // Bei mehreren Figuren die Nummer aus der Befundliste („Person 2") über den
                // Kopf setzen — in eigenem Durchgang, damit keine Linie sie überdeckt.
                if (personen.Count > 1)
                {
                    for (int i = 0; i < personen.Count; i++)
                        ZeichnePersonenNummer(dc, personen[i], i + 1, formFiguren.Contains(personen[i]), bezug, w, h);
                }
            }

            // Ausserhalb des Bildes gesetzte Punkte sollen den Rahmen nicht vergrössern.
            gruppe.ClipGeometry = new RectangleGeometry(new Rect(0, 0, w, h));

            var ergebnis = new DrawingImage(gruppe);
            ergebnis.Freeze();
            return ergebnis;
        }

        private static readonly Brush NummerGrund = Gefroren(Color.FromArgb(0xE6, 0x1F, 0x29, 0x37));

        /// <summary>Marke der Figur, mit der „Ähnliche Form“ sucht — dasselbe Grün wie ihr Abzeichen in der Karte.</summary>
        private static readonly Brush NummerGrundVergleich = Gefroren(Color.FromArgb(0xF0, 0x04, 0x78, 0x57));

        /// <summary>Legt sich beim Hervorheben über das Foto, damit die Linien davor stehen.</summary>
        private static readonly Brush Abdunkeln = Gefroren(Color.FromArgb(0x26, 0x00, 0x00, 0x00));

        /// <summary>
        /// Linien zwischen zwei Punkten aus <paramref name="punkte"/> und die Punkte selbst,
        /// kräftig mit weissem Saum. Linien nach <see cref="LinienArt"/>; ein nicht
        /// gesehener Punkt wird als gestrichelter Ring an seiner geratenen Lage gezeigt.
        /// </summary>
        private static void ZeichneHervorhebung(DrawingContext dc, Haltung person, int[] punkte, double bezug, double dicke)
        {
            var menge = new HashSet<int>(punkte);
            bool Gesehen(int k) => person.Koerperpunkt(k).Sicherheit >= HaltungsService.PunktSichtbar;
            Point Lage(int k) => new(person.Koerperpunkt(k).X * bezug, person.Koerperpunkt(k).Y * bezug);

            var saum = new Pen(Brushes.White, dicke * 3.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            saum.Freeze();
            foreach (var (von, nach) in HaltungsLinien)
            {
                var (zeichnen, gestrichelt) = LinienArt(person, von, nach);
                if (!menge.Contains(von) || !menge.Contains(nach) || !zeichnen)
                    continue;

                dc.DrawLine(saum, Lage(von), Lage(nach));
                dc.DrawLine(LinienStift(von, nach, dicke * 2, gestrichelt), Lage(von), Lage(nach));
            }

            // Gesehene Punkte: weisser Punkt, dazu ein grosser weisser Ring mit
            // Abstand — er markiert das Gelenk, ohne die Linienenden zu überdecken.
            var rand = new Pen(Brushes.Black, dicke / 2.5);
            var ring = new Pen(Brushes.White, dicke * 1.0);
            var geraten = new Pen(Brushes.White, dicke / 1.8) { DashStyle = new DashStyle(new double[] { 1.5, 1.5 }, 0) };
            foreach (int k in menge)
            {
                if (k is < 0 or > 16)
                    continue;

                if (Gesehen(k))
                {
                    dc.DrawEllipse(Brushes.White, rand, Lage(k), dicke * 1.5, dicke * 1.5);
                    dc.DrawEllipse(null, ring, Lage(k), dicke * 2.6, dicke * 2.6);
                }
                else
                {
                    dc.DrawEllipse(null, geraten, Lage(k), dicke * 2.4, dicke * 2.4);
                }
            }
        }

        /// <summary>
        /// Runde Marke mit der Personennummer über dem höchsten gesehenen Punkt der Figur,
        /// waagrecht über dessen Lage; am Bildrand nach innen geschoben.
        /// </summary>
        private static void ZeichnePersonenNummer(DrawingContext dc, Haltung person, int nummer, bool vergleichsfigur, double bezug, double w, double h)
        {
            (double X, double Y)? oben = null;
            for (int k = 0; k < 17; k++)
            {
                var p = person.Koerperpunkt(k);
                if (p.Sicherheit >= HaltungsService.PunktSichtbar && (oben is null || p.Y * bezug < oben.Value.Y))
                    oben = (p.X * bezug, p.Y * bezug);
            }

            if (oben is not { } kopf)
                return;

            double radius = Math.Max(9, bezug / 36);
            double x = Math.Clamp(kopf.X, radius + 1, w - radius - 1);
            double y = Math.Clamp(kopf.Y - radius * 2.2, radius + 1, h - radius - 1);

            dc.DrawEllipse(vergleichsfigur ? NummerGrundVergleich : NummerGrund, new Pen(Brushes.White, Math.Max(1.5, radius / 6)), new Point(x, y), radius, radius);

            var text = new FormattedText(
                nummer.ToString(),
                System.Globalization.CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
                radius * 1.25,
                Brushes.White,
                1.0);
            dc.DrawText(text, new Point(x - text.Width / 2, y - text.Height / 2));
        }

        private static readonly (string Mehrzahl, string Einzahl, int Links, int Rechts)[] Koerperteile =
        {
            ("Schultern", "Schulter", 5, 6),
            ("Ellbogen", "Ellbogen", 7, 8),
            ("Handgelenke", "Handgelenk", 9, 10),
            ("Hüften", "Hüfte", 11, 12),
            ("Knie", "Knie", 13, 14),
            ("Knöchel", "Knöchel", 15, 16),
        };

        /// <summary>„Knie links" usw. für einen Punkt aus <see cref="Koerperteile"/>.</summary>
        private static string PunktName(int k)
        {
            foreach (var (_, einzahl, links, rechts) in Koerperteile)
            {
                if (k == links)
                    return einzahl + " links";
                if (k == rechts)
                    return einzahl + " rechts";
            }

            return $"Punkt {k}";
        }

        /// <summary>Erkannt / nicht erkannt / am Rand verworfen, je Person.</summary>
        /// <param name="formFiguren">Die Figuren, mit denen „Ähnliche Form" sucht (<see cref="FormFiguren"/>).</param>
        private static IReadOnlyList<HaltungsBefund> BeschreibeHaltungen(IReadOnlyList<Haltung> personen, IReadOnlyList<Haltung> formFiguren)
        {
            var befunde = new List<HaltungsBefund>();
            var vergleichbar = VergleichbareFiguren(personen);
            var hauptfigur = WaehleFormFigur(formFiguren);
            for (int i = 0; i < personen.Count; i++)
            {
                var person = personen[i];
                bool Gesehen(int k) => person.Koerperpunkt(k).Sicherheit >= HaltungsService.PunktSichtbar;

                // Sicherheit wie RTMPose sie liefert; gesprungene und verworfene Punkte stehen auf 0.
                string Sicherheit(int k) => Grund(k)
                    + (person.LautPluginAusserhalb(k) ? " (Plugin: ausserhalb des Bildes)" : string.Empty)
                    + (person.OberschenkelLaeuftHinaus(k) && !Gesehen(k) && Gesehen(k - 2) ? ", gestrichelt: geratene Richtung des Oberschenkels" : string.Empty);

                string Grund(int k) => person.Gesprungen.Any(g => g.Punkt == k)
                    ? "bei der Spiegelprobe gesprungen"
                    : person.AmRandVerworfen.Contains(k)
                    ? "am Rand verworfen"
                    : person.AusserhalbVerworfen.Contains(k)
                    ? "verworfen"
                    : person.AmRandAbgeschnitten(k)
                        ? person.Koerperpunkt(k).Sicherheit.ToString("P0") + ", am Rand abgeschnitten"
                        : person.Koerperpunkt(k).Sicherheit.ToString("P0");

                var erkannt = new List<HaltungsTeil>();
                var fehlt = new List<HaltungsTeil>();

                var kopfHinweis = new HaltungsTeil
                {
                    Name = "Kopf",
                    Hinweis = $"Sicherheit Nase {Sicherheit(0)} · Augen {Sicherheit(1)} / {Sicherheit(2)} · Ohren {Sicherheit(3)} / {Sicherheit(4)} (links / rechts)",
                    Punkte = new[] { 0, 1, 2, 3, 4 },
                };
                (Enumerable.Range(0, 5).Any(Gesehen) ? erkannt : fehlt).Add(kopfHinweis);

                foreach (var (mehrzahl, einzahl, links, rechts) in Koerperteile)
                {
                    bool l = Gesehen(links), r = Gesehen(rechts);
                    if (l == r)
                    {
                        (l ? erkannt : fehlt).Add(new HaltungsTeil
                        {
                            Name = mehrzahl,
                            Hinweis = $"Sicherheit links {Sicherheit(links)} · rechts {Sicherheit(rechts)}",
                            Punkte = new[] { links, rechts },
                        });
                    }
                    else
                    {
                        int gesehen = l ? links : rechts, ungesehen = l ? rechts : links;
                        erkannt.Add(new HaltungsTeil { Name = PunktName(gesehen), Hinweis = "Sicherheit " + Sicherheit(gesehen), Punkte = new[] { gesehen } });
                        fehlt.Add(new HaltungsTeil { Name = PunktName(ungesehen), Hinweis = "Sicherheit " + Sicherheit(ungesehen), Punkte = new[] { ungesehen } });
                    }
                }

                var verworfen = person.AmRandVerworfen.OrderBy(k => k).Select(k => new HaltungsTeil
                {
                    Name = PunktName(k),
                    Hinweis = "Lag gestaucht am Bildrand und zählt als nicht gesehen. Gestrichelt im Bild: wohin das Modell den Punkt gesetzt hatte.",
                    Punkte = new[] { k },
                }).Concat(person.AusserhalbVerworfen.OrderBy(k => k).Select(k => new HaltungsTeil
                {
                    Name = PunktName(k),
                    Hinweis = "Liegt laut Haltungs-Plugin ausserhalb des Bildes und zählt als nicht gesehen. Gestrichelt im Bild: wohin RTMPose den Punkt gesetzt hatte.",
                    Punkte = new[] { k },
                })).Concat(person.Gesprungen.OrderBy(g => g.Punkt).Select(g => new HaltungsTeil
                {
                    Name = PunktName(g.Punkt),
                    Hinweis = $"Sprang bei der Spiegelprobe um {g.Sprung:0.00} Rumpflängen: Im gespiegelten Bild setzt das Modell den Punkt woanders hin, er ist vermutlich geraten. Zählt als nicht gesehen. Gestrichelt im Bild: wohin das Modell ihn gesetzt hatte.",
                    Punkte = new[] { g.Punkt },
                })).ToList();

                // Fehlt nichts, sagt eine Zeile mit sieben grünen Chips nur „alles da" — dann
                // ein einziger Eintrag, der die unsicherste Stelle nennt.
                if (fehlt.Count == 0 && verworfen.Count == 0)
                {
                    int schwach = Enumerable.Range(0, 17).Where(Gesehen).OrderBy(k => person.Koerperpunkt(k).Sicherheit).First();
                    string schwachName = schwach < 5 ? new[] { "Nase", "Auge links", "Auge rechts", "Ohr links", "Ohr rechts" }[schwach] : PunktName(schwach);
                    erkannt = new List<HaltungsTeil>
                    {
                        new()
                        {
                            Name = "Alle Körperteile",
                            Hinweis = $"Kopf, Schultern, Ellbogen, Handgelenke, Hüften, Knie und Knöchel beidseitig gesehen. Unsicherste Stelle: {schwachName} mit {Sicherheit(schwach)}.",
                            Punkte = Enumerable.Range(0, 17).ToArray(),
                        },
                    };
                }

                var merkmale = BeschreibeMerkmale(person);
                foreach (var teil in merkmale.Concat(erkannt).Concat(fehlt).Concat(verworfen))
                    teil.Person = i;

                befunde.Add(new HaltungsBefund
                {
                    Titel = person.Tier is { } tier
                        ? (personen.Count > 1 ? $"Figur {i + 1}: vermutlich {TierName(tier)}" : $"Vermutlich {TierName(tier)}")
                        : personen.Count > 1 ? $"Person {i + 1}" : "Erkannte Person",
                    Nummer = personen.Count > 1 ? i + 1 : 0,
                    PunkteGesehen = Enumerable.Range(0, 17).Count(Gesehen),
                    Herkunft = (person.VonRtmPoseL ? "RTMPose-l" : "RTMPose-m")
                        + (person.BeineVomPluginGeprueft ? " + Plugin" : string.Empty)
                        + (person.FrischGemessen ? " · neu gemessen" : " · aus dem Index"),
                    HerkunftHinweis = (person.VonRtmPoseL
                            ? HaltungsPluginDienst.IstVerfuegbar
                                ? "Gesetzt vom grösseren Modell RTMPose-l."
                                : "Gesetzt vom grösseren Modell RTMPose-l: Das schnelle Modell RTMPose-m war bei dieser Figur unsicher oder hat Punkte geraten."
                            : HaltungsPluginDienst.IstVerfuegbar
                                ? "Gesetzt vom schnellen Modell RTMPose-m."
                                : "Gesetzt vom schnellen Modell RTMPose-m; es war bei dieser Figur sicher genug.")
                        + (person.BeineVomPluginGeprueft
                            ? $" Ob Knie und Knöchel im Bild liegen, prüft das Haltungs-Plugin ({HaltungsPluginDienst.Fassung})."
                            : string.Empty)
                        + (person.FrischGemessen
                            ? " Die Punkte wurden eben für dieses Bild berechnet."
                            : " Die Punkte stammen aus der Haltungsdatei des Ordners (.bildhaltung.json), berechnet beim Indexieren oder bei einem früheren Aufruf."),
                    IstVergleichsfigur = formFiguren.Contains(person),
                    IstWaehlbar = vergleichbar.Count > 1 && vergleichbar.Contains(person),
                    // Aufgeklappt nur die Hauptfigur; gibt es keine, die erste.
                    Ausgeklappt = ReferenceEquals(person, hauptfigur) || (hauptfigur is null && i == 0),
                    Gesamt = new HaltungsTeil
                    {
                        Person = i,
                        Punkte = Enumerable.Range(0, 17).ToArray(),
                    },
                    Merkmale = merkmale,
                    Erkannt = erkannt,
                    Fehlt = fehlt,
                    Verworfen = verworfen,
                });
            }

            return befunde;
        }

        /// <summary>
        /// Was „Ähnliche Form" an der Figur misst, in Worten: Blickrichtung, Lage des Rumpfs,
        /// gestreckte oder angewinkelte Glieder, zum Betrachter verkürzte Strecken. Die
        /// Grenzen der Worte (z. B. 150° für „gestreckt") dienen nur der Anzeige; der
        /// Vergleich rechnet mit den Werten selbst, die im Tooltip stehen.
        /// </summary>
        private static List<HaltungsTeil> BeschreibeMerkmale(Haltung person)
        {
            var merkmale = new List<HaltungsTeil>();
            bool Gesehen(int k) => person.Koerperpunkt(k).Sicherheit >= HaltungsService.PunktSichtbar;
            (double X, double Y) P(int k) => (person.Koerperpunkt(k).X, person.Koerperpunkt(k).Y);

            if (person.Blickrichtung() is float blick)
            {
                string wort = blick switch
                {
                    >= 0.5f => "von vorn",
                    >= 0.2f => "schräg von vorn",
                    > -0.2f => "von der Seite",
                    > -0.5f => "schräg von hinten",
                    _ => "von hinten",
                };
                merkmale.Add(new HaltungsTeil
                {
                    Name = "Ansicht " + wort,
                    Hinweis = $"Blickrichtung {blick:+0.00;−0.00;0.00} (+1 von vorn, 0 seitlich, −1 von hinten), aus dem waagrechten Abstand von Schultern und Hüften. Zählt bei „Ähnliche Form“ so viel wie der Rumpf.",
                    Punkte = new[] { 5, 6, 11, 12 },
                });
            }

            if (Gesehen(5) && Gesehen(6) && Gesehen(11) && Gesehen(12))
            {
                var (s5, s6, h11, h12) = (P(5), P(6), P(11), P(12));
                double dx = (s5.X + s6.X - h11.X - h12.X) / 2, dy = (s5.Y + s6.Y - h11.Y - h12.Y) / 2;
                double neigung = Math.Atan2(Math.Abs(dx), -dy) * 180 / Math.PI;   // 0° = aufrecht
                string wort = neigung switch
                {
                    < 20 => "Rumpf aufrecht",
                    < 55 => "Rumpf geneigt",
                    < 125 => "Rumpf waagrecht (liegend)",
                    _ => "Rumpf kopfüber",
                };
                merkmale.Add(new HaltungsTeil
                {
                    Name = wort,
                    Hinweis = $"{neigung:0}° aus der Senkrechten im Bild (Hüftmitte → Schultermitte). „Ähnliche Form“ vergleicht Richtungen im Bild, eine liegende Figur ist eine andere Haltung als eine stehende.",
                    Punkte = new[] { 5, 6, 11, 12 },
                });
            }

            if (person.Bildausschnitt() is float ausschnitt)
            {
                string bis = ausschnitt switch
                {
                    < 1.1f => "bis zur Hüfte",
                    < 1.7f => "bis zu den Oberschenkeln",
                    < 2.2f => "bis zu den Knien",
                    < 2.8f => "bis zu den Unterschenkeln",
                    _ => "ganze Figur",
                };
                merkmale.Add(new HaltungsTeil
                {
                    Name = "Ausschnitt " + bis,
                    Hinweis = $"Das Bild endet {ausschnitt:0.00} Rumpflängen unter den Schultern, entlang des Rumpfs gemessen. „Ähnliche Form“ bevorzugt Bilder mit gleichem Ausschnitt, nach Körperhaltung, Armen, Ansicht und Beinen.",
                    Punkte = new[] { 5, 6, 11, 12 },
                });
            }

            if (person.Koerperhaltung() is string koerperhaltung)
            {
                string knieText = person.Kniewinkel() is float knie ? $", Knie {knie:0}° gebeugt" : ", Kniewinkel nicht messbar";
                string rumpfText = person.Rumpfneigung() is float neigungRumpf ? $", Rumpf {neigungRumpf:0}° aus der Senkrechten" : "";
                merkmale.Add(new HaltungsTeil
                {
                    Name = "Körperhaltung: " + koerperhaltung,
                    Hinweis = $"Hüfte {person.Hueftwinkel():0}°{knieText}{rumpfText}. Zählt bei „Ähnliche Form“ am meisten und immer, ohne Regler – eine sitzende Figur findet sitzende, gleich was die Arme tun.",
                    Punkte = new[] { 5, 6, 11, 12, 13, 14, 15, 16 },
                });
            }

            if (person.Hueftwinkel() is float huefte)
            {
                merkmale.Add(new HaltungsTeil
                {
                    Name = huefte switch
                    {
                        < 30 => "Hüfte gestreckt (steht)",
                        < 50 => "Hüfte leicht gebeugt",
                        < 110 => "Hüfte gebeugt (sitzt oder kniet)",
                        _ => "Hüfte ganz gebeugt (Knie zur Brust)",
                    },
                    Hinweis = $"Oberschenkel {huefte:0}° gegen die Rumpfachse (0° = Bein setzt den Rumpf gerade fort). Ein zum Betrachter verkürzter Oberschenkel zählt als aus dem Bild heraus zeigend. Teil der Körperhaltung; je Seite wirkt Regler „Beine“.",
                    Punkte = new[] { 11, 12, 13, 14 },
                });
            }

            var armLagen = person.ArmLagen();
            foreach (var (seite, lage, punkte) in new[] { ("links", armLagen[0], new[] { 5, 7, 9 }), ("rechts", armLagen[1], new[] { 6, 8, 10 }) })
            {
                if (lage == ArmLage.Unbekannt)
                    continue;

                merkmale.Add(new HaltungsTeil
                {
                    Name = $"Armlage {seite}: " + lage switch
                    {
                        ArmLage.Haengt => "hängt",
                        ArmLage.Angewinkelt => "angewinkelt",
                        ArmLage.HandOben => "Hand oben",
                        ArmLage.AmBein => "an den Beinen",
                        _ => "seitlich weg",
                    },
                    Hinweis = "Grobe Armlage für „Ähnliche Form“ (hängt, angewinkelt, Hand auf Schulterhöhe oder höher, seitlich weg, Hand an Knie oder Unterschenkel bei angezogenen Beinen). Sie zählt nach der Körperhaltung; Regler „Arme“ wirkt darauf, auf 0 % sind die Arme egal.",
                    Punkte = punkte,
                });
            }

            // Gelenkwinkel: Ellbogen und Knie, je Seite. Ist eine der beiden Strecken
            // verkürzt, sagt der Winkel im Bild nichts über den echten — dann entfällt er.
            foreach (var (name, a, gelenk, b, nrA, nrB) in new[]
            {
                ("Arm links", 5, 7, 9, 2, 3), ("Arm rechts", 6, 8, 10, 4, 5),
                ("Bein links", 11, 13, 15, 6, 7), ("Bein rechts", 12, 14, 16, 8, 9),
            })
            {
                if (!Gesehen(a) || !Gesehen(gelenk) || !Gesehen(b))
                    continue;
                if (person.StreckenVerkuerzung(nrA) is { Vertrauen: < 1f } || person.StreckenVerkuerzung(nrB) is { Vertrauen: < 1f })
                    continue;

                var (pa, pg, pb) = (P(a), P(gelenk), P(b));
                double w1 = Math.Atan2(pa.Y - pg.Y, pa.X - pg.X), w2 = Math.Atan2(pb.Y - pg.Y, pb.X - pg.X);
                double winkel = Math.Abs(w1 - w2) * 180 / Math.PI;
                if (winkel > 180)
                    winkel = 360 - winkel;

                string gelenkName = gelenk is 7 or 8 ? "Ellbogen" : "Knie";
                merkmale.Add(new HaltungsTeil
                {
                    Name = name + (winkel >= 150 ? " gestreckt" : " angewinkelt"),
                    Hinweis = $"{gelenkName} {winkel:0}° im Bild (180° = gerade)",
                    Punkte = new[] { a, gelenk, b },
                });
            }

            // Hand über Schulterhöhe — im Bild, nicht zum Rumpf gemessen (y wächst nach unten).
            foreach (var (seite, schulter, hand) in new[] { ("links", 5, 9), ("rechts", 6, 10) })
            {
                if (Gesehen(schulter) && Gesehen(hand) && P(hand).Y < P(schulter).Y)
                    merkmale.Add(new HaltungsTeil
                    {
                        Name = $"Hand {seite} erhoben",
                        Hinweis = $"Handgelenk {seite} liegt im Bild höher als die Schulter",
                        Punkte = new[] { schulter, schulter + 2, hand },   // Schulter, Ellbogen, Handgelenk
                    });
            }

            for (int nr = 2; nr < Haltung.StreckenNamen.Count; nr++)
            {
                if (person.AbgeschnittenSichtbar(nr) is float sichtbar)
                {
                    merkmale.Add(new HaltungsTeil
                    {
                        Name = Haltung.StreckenNamen[nr] + " abgeschnitten",
                        Hinweis = $"Läuft aus dem Bild, das Knie ist nicht zu sehen; im Bild gestrichelt. Bei „Ähnliche Form“ zählt nur die Richtung, die Länge nicht — zu {sichtbar:P0}, je nachdem, wie viel davon zu sehen ist.",
                        Punkte = Haltung.StreckenPunkte(nr),
                    });
                    continue;
                }

                if (person.StreckenVerkuerzung(nr) is not { } v || v.Vertrauen >= 1f)
                    continue;

                merkmale.Add(new HaltungsTeil
                {
                    Name = Haltung.StreckenNamen[nr] + " verkürzt",
                    Hinweis = $"{v.Rumpflaengen:0.00} Rumpflängen — zeigt zum Betrachter hin (z. B. frontal sitzend). Bei „Ähnliche Form“ zählt die Richtung dieser Strecke nur zu {v.Vertrauen:P0}, ihre Länge entsprechend mehr.",
                    Punkte = Haltung.StreckenPunkte(nr),
                });
            }

            return merkmale;
        }
    }

    /// <summary>Ein Eintrag der Haltungs-Ansicht: Anzeigetext, Messwerte für die Statuszeile und die Punkte, die er betrifft.</summary>
    public sealed class HaltungsTeil
    {
        public string Name { get; set; } = string.Empty;

        public string Hinweis { get; set; } = string.Empty;

        /// <summary>Index der Person in der Befundliste.</summary>
        public int Person { get; set; }

        /// <summary>COCO-Punkte, die beim Überfahren im Bild hervorgehoben werden (Linien dazwischen inklusive).</summary>
        public int[] Punkte { get; set; } = Array.Empty<int>();
    }

    /// <summary>
    /// Anzeige-Befund einer Person für die Haltungs-Ansicht. Einfache Klasse mit
    /// Settern, damit der XAML-Designer Beispieldaten daraus bauen kann.
    /// </summary>
    public sealed partial class HaltungsBefund : ObservableObject
    {
        /// <summary>„Person 2" bei mehreren Personen, sonst „Erkannte Person".</summary>
        public string Titel { get; set; } = string.Empty;

        /// <summary>Nummer wie auf der Marke im Haltungsbild; 0 bei nur einer Person (dann keine Marke).</summary>
        public int Nummer { get; set; }

        /// <summary>„Ähnliche Form" sucht mit dieser Figur; bei mehreren Personen das Häkchen in der Karte.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ZeigtAbzeichen))]
        public partial bool IstVergleichsfigur { get; set; }

        /// <summary>True bei mehreren vergleichbaren Personen: Dann steht statt des Abzeichens ein Häkchen da.</summary>
        public bool IstWaehlbar { get; set; }

        /// <summary>False beim letzten gesetzten Häkchen.</summary>
        [ObservableProperty]
        public partial bool IstUmschaltbar { get; set; }

        /// <summary>Das Abzeichen „Vergleichsfigur", wenn es nichts auszuwählen gibt.</summary>
        public bool ZeigtAbzeichen => IstVergleichsfigur && !IstWaehlbar;

        /// <summary>Wird nach einem Klick auf das Häkchen gerufen.</summary>
        internal Action? Umgeschaltet { get; set; }

        partial void OnIstVergleichsfigurChanged(bool value) => Umgeschaltet?.Invoke();

        /// <summary>Anfangszustand der Karte; danach klappt der Kopf sie selbst auf und zu.</summary>
        public bool Ausgeklappt { get; set; } = true;

        /// <summary>Die ganze Figur — für den Kopf der Karte (Statuszeile und Hervorheben).</summary>
        public HaltungsTeil Gesamt { get; set; } = new();

        /// <summary>Wie viele der 17 Körperpunkte sicher gesehen sind.</summary>
        public int PunkteGesehen { get; set; }

        /// <summary>Welches Modell die Punkte gesetzt hat und ob sie eben gemessen oder gespeichert sind, z. B. „RTMPose-l · neu gemessen".</summary>
        public string Herkunft { get; set; } = string.Empty;

        /// <summary>Erklärung zu <see cref="Herkunft"/> als Tooltip.</summary>
        public string HerkunftHinweis { get; set; } = string.Empty;

        /// <summary>Was „Ähnliche Form" an der Figur misst (Blickrichtung, Rumpflage, Gelenkwinkel, Verkürzungen).</summary>
        public List<HaltungsTeil> Merkmale { get; set; } = new();

        public List<HaltungsTeil> Erkannt { get; set; } = new();

        public List<HaltungsTeil> Fehlt { get; set; } = new();

        /// <summary>Verworfene Punkte: am Bildrand gestaucht, laut Plugin ausserhalb des Bildes oder bei der Spiegelprobe gesprungen.</summary>
        public List<HaltungsTeil> Verworfen { get; set; } = new();
    }
}
