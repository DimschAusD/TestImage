using System;
using System.Windows;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace TestImage
{
    /// <summary>
    /// Schnelles Blättern mit den Pfeilen: jeder Druck kommt an, und zu sehen ist
    /// sofort, was schon im Speicher liegt.
    ///
    /// <b>Das Zusammenspiel.</b> Die Pfeile sperren beim Bildladen nicht mehr (siehe
    /// CanExecuteBildNachLinksCommand). Jeder Schritt zeigt sofort eine Vorschau aus
    /// dem Speicher (<see cref="SchnellvorschauZeigen"/>), ohne die Platte anzufassen.
    /// Ein Ladelauf, dessen Bild nicht mehr gewählt ist, hört am nächsten Halt auf
    /// (<see cref="LadelaufVeraltet"/>) und übergibt an das gewählte Bild. Beim
    /// Durchblättern wird so kein grosses Bild dekodiert, das man nie zu sehen bekäme;
    /// das scharfe Bild kommt dort, wo man stehenbleibt.
    ///
    /// <b>Warte-Indikator.</b> Er zeigt nur, was man am Bild merkt: Vom gewählten Bild
    /// ist noch gar nichts zu sehen, oder es steht nur die unscharfe Vorschau, und das
    /// scharfe Bild lässt nach dem letzten Schritt spürbar auf sich warten. Solange man
    /// weiterblättert, ist die Vorschau gewollt und kein Warten.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>
        /// So lange nach einem Schritt gilt eine unscharfe Vorschau noch nicht als
        /// Warten. Etwa ein Takt der Tastenwiederholung mit Luft: Wer die Taste hält
        /// oder schnell klickt, bleibt darunter.
        /// </summary>
        private static readonly TimeSpan BlätterPause = TimeSpan.FromMilliseconds(350);

        /// <summary>Datei, aus der <see cref="DisplayImage"/> gerade stammt — gleich in welcher Auflösung.</summary>
        private string? _angezeigterPfad;

        /// <summary>True, solange <see cref="DisplayImage"/> nur eine Vorschau ist (Miniatur, 100 Pixel).</summary>
        private bool _nurVorschauSichtbar;

        /// <summary>True bis <see cref="BlätterPause"/> nach dem letzten Bildwechsel.</summary>
        private bool _ebenGeblättert;

        /// <summary>
        /// Ein Ladelauf für das gewählte Bild ist bestellt, aber noch nicht gestartet.
        /// Schliesst die Lücke zwischen Abbruch und Neustart, damit der Indikator dort
        /// nicht kurz ausgeht.
        /// </summary>
        private bool _nachziehenAusstehend;

        private DispatcherTimer? _blätterPauseUhr;

        private string? GewählterPfad => (AufgabenView?.CurrentItem as MeinBildchen)?.BName;

        /// <summary>
        /// Teil von <see cref="WartenLäuft"/>: Das Bildladen ist am Bild zu merken.
        ///
        /// Nur solange wirklich geladen wird oder ein Lauf bestellt ist. Ohne diese
        /// Bedingung bliebe der Indikator stehen, wenn ein Bild gar nicht ankommt —
        /// etwa weil die Datei inzwischen fehlt.
        /// </summary>
        private bool BildWartenSichtbar
        {
            get
            {
                if (!CommandExecuteKleinesBildGrossesBildLadenCommand.IsRunning && !_nachziehenAusstehend)
                {
                    return false;
                }

                string? gewählt = GewählterPfad;
                if (string.IsNullOrEmpty(gewählt))
                {
                    return false;
                }

                if (!string.Equals(_angezeigterPfad, gewählt, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return _nurVorschauSichtbar && !_ebenGeblättert;
            }
        }

        /// <summary>
        /// Aufruf bei jedem Wechsel der Ansicht (AufgabenView.CurrentChanged): zeigt
        /// sofort, was vom neuen Bild schon im Speicher liegt.
        ///
        /// Reihenfolge nach Schärfe: das vorgeladene grosse Bild, dessen 100-Pixel-
        /// Vorschau, die Miniatur (siehe <see cref="MiniaturOhnePlatte"/>). Liegt nichts davon bereit, bleibt das
        /// vorige Bild stehen, und der Indikator meldet das Warten.
        ///
        /// Nicht in Originalgrösse und nicht im hineingezoomten Bildmodus: Dort zeigte
        /// eine Miniatur ein winziges Bildchen bzw. führte aus dem Zoom.
        /// </summary>
        private void SchnellvorschauZeigen()
        {
            BlätterUhrNeuStarten();

            string? pfad = GewählterPfad;

            if (!string.IsNullOrEmpty(pfad)
                && !string.Equals(_angezeigterPfad, pfad, StringComparison.OrdinalIgnoreCase)
                && !OriginalGebraucht)
            {
                var vorrat = VorratNachschlagen(pfad);

                if (vorrat is not null)
                {
                    BildAnzeigen(vorrat.Gross, pfad, scharf: true);
                }
                else if (MiniaturOhnePlatte(AufgabenView?.CurrentItem as MeinBildchen, pfad) is BitmapSource miniatur)
                {
                    BildAnzeigen(miniatur, pfad, scharf: false);
                }
            }

            OnPropertyChanged(nameof(WartenLäuft));
        }

        /// <summary>
        /// Die 120-Pixel-Miniatur, sofern sie schon irgendwo dekodiert vorliegt.
        ///
        /// <c>MeinBildchen.Miniatur</c> setzt nur die Miniaturleiste, und nur für ihre
        /// erzeugten Kacheln. Im Bildmodus ist die Schwebe-Leiste meist unsichtbar und
        /// setzt nichts. Die Bildliste und die Suchergebnisse legen ihre Miniaturen aber in
        /// den gemeinsamen Speicher des Konverters — dort nachzusehen ist ein
        /// Wörterbuchzugriff, keine Platte. Ein Treffer geht gleich ins Bildchen, dann
        /// hat ihn auch die Leiste, wenn sie wieder eingeblendet wird.
        /// </summary>
        private static BitmapSource? MiniaturOhnePlatte(MeinBildchen? bildchen, string pfad)
        {
            if (bildchen?.Miniatur is BitmapSource gesetzt)
            {
                return gesetzt;
            }

            if (!CLconverterStringZuKleinemImage.TryHoleAusCache(pfad, out var ausSpeicher))
            {
                return null;
            }

            if (bildchen is not null)
            {
                bildchen.Miniatur = ausSpeicher;
            }

            return ausSpeicher;
        }

        /// <summary>
        /// Die eine Stelle, an der ein Bild des Ladewegs oder der Vorschau angezeigt
        /// wird. Hält fest, zu welcher Datei es gehört und ob es nur eine Vorschau ist.
        /// </summary>
        private void BildAnzeigen(BitmapSource bild, string pfad, bool scharf)
        {
            _angezeigterPfad = pfad;
            _nurVorschauSichtbar = !scharf;
            DisplayImage = bild;
            OnPropertyChanged(nameof(WartenLäuft));
        }

        private void BlätterUhrNeuStarten()
        {
            _ebenGeblättert = true;

            if (_blätterPauseUhr is null)
            {
                _blätterPauseUhr = new DispatcherTimer { Interval = BlätterPause };
                _blätterPauseUhr.Tick += (_, _) =>
                {
                    _blätterPauseUhr.Stop();
                    _ebenGeblättert = false;
                    OnPropertyChanged(nameof(WartenLäuft));
                };
            }

            // Stop/Start setzt die Frist zurück: gemessen wird ab dem letzten Schritt.
            _blätterPauseUhr.Stop();
            _blätterPauseUhr.Start();
        }

        /// <summary>
        /// True, wenn das Bild dieses Ladelaufs nicht mehr gewählt ist. Räumt dann die
        /// Ladeschalter ab und bestellt den Lauf für das gewählte Bild — der Aufrufer
        /// kehrt nur noch zurück.
        /// </summary>
        /// <param name="schalterAbräumen">
        /// false, solange der Lauf <c>PrüfungLäuft</c> noch nicht selbst gesetzt hat —
        /// dann gehört der Schalter womöglich einem langen Vorgang und bleibt stehen.
        /// </param>
        private bool LadelaufVeraltet(string pfad, bool schalterAbräumen = true)
        {
            if (string.Equals(SelectedBildchen?.BName, pfad, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            if (schalterAbräumen)
            {
                IsDisplayImageLoading = false;
                PrüfungLäuft = false;
            }

            NachziehenFallsAuswahlGewechselt(pfad);
            return true;
        }

        /// <summary>
        /// Nachziehen, wenn die Auswahl während des Ladens weitergewandert ist.
        ///
        /// Der Ladebefehl lässt keine zwei Durchläufe nebeneinander zu: Solange einer
        /// läuft, meldet CanExecute false, und der SelectionChanged-Trigger der
        /// Miniaturleisten läuft ins Leere. Das gewählte Bild wird dann von hier aus
        /// geladen.
        ///
        /// Über den Dispatcher nachgestellt, nicht direkt: Erst wenn der laufende
        /// Durchlauf zurückgekehrt ist, gilt er als beendet und CanExecute wieder als
        /// true — ein Aufruf von hier aus liefe sonst in dieselbe Sperre.
        /// </summary>
        private void NachziehenFallsAuswahlGewechselt(string pfad)
        {
            if (SelectedBildchen?.BName is not string inzwischenGewählt || inzwischenGewählt == pfad)
            {
                return;
            }

            _nachziehenAusstehend = true;
            OnPropertyChanged(nameof(WartenLäuft));

            _ = Application.Current.Dispatcher.InvokeAsync(
                () =>
                {
                    _nachziehenAusstehend = false;

                    // Hat inzwischen ein Auswahlwechsel selbst einen Lauf gestartet,
                    // keinen zweiten daneben: Der laufende sieht an seinen Halten
                    // nach, ob er noch der richtige ist, und zieht sonst selbst nach.
                    if (CommandExecuteKleinesBildGrossesBildLadenCommand.CanExecute(null))
                    {
                        CommandExecuteKleinesBildGrossesBildLadenCommand.Execute(null);
                    }

                    OnPropertyChanged(nameof(WartenLäuft));
                },
                DispatcherPriority.Background);
        }
    }
}
