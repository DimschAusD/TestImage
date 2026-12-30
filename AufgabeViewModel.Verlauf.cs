using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace TestImage
{
    /// <summary>
    /// Zurück/Vor für das Bild in GRD_Vorschau (BTN_VerlaufZurück, BTN_VerlaufVor und die
    /// Seitentasten der Maus über dem Suchpanel).
    ///
    /// <b>Nur Sprünge über Treffer kommen in den Verlauf, nicht das Blättern.</b> Beim
    /// Klick auf einen Treffer wird das Bild, von dem aus gesprungen wurde, und das Ziel
    /// gemerkt. Pfeiltasten und Miniaturleiste legen keine Einträge an — sonst füllte sich
    /// der Verlauf mit Zwischenbildern, und „Zurück" fände nicht mehr zum Ausgangsbild.
    ///
    /// Verhalten wie im Browser: Ein neuer Treffersprung nach einem „Zurück" verwirft den
    /// Vorwärts-Teil; ein Sprung über den Verlauf legt selbst keinen Eintrag an.
    ///
    /// Gesprungen wird über <see cref="CommandExecuteTrefferOeffnenCommand"/>, damit ein
    /// nicht mehr geladener Ordner nachgeladen und ein ausblendender Dateinamen-Filter
    /// aufgehoben wird wie beim Trefferklick. Die Trefferliste bleibt, wie sie ist.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>Ältere Einträge fallen vorn heraus.</summary>
        private const int BildVerlaufHöchstzahl = 50;

        private readonly List<string> _bildVerlauf = new();

        /// <summary>Eintrag, auf dem der Verlauf steht; -1 bei leerem Verlauf.</summary>
        private int _bildVerlaufPos = -1;

        /// <summary>Hält <see cref="MerkeTrefferSprung"/> still, solange der Verlauf selbst springt.</summary>
        private bool _bildVerlaufSprungLäuft;

        /// <summary>Tooltip von BTN_VerlaufZurück.</summary>
        [ObservableProperty]
        public partial string BildVerlaufZurückHinweis { get; set; } = BildVerlaufLeerHinweis;

        /// <summary>Tooltip von BTN_VerlaufVor.</summary>
        [ObservableProperty]
        public partial string BildVerlaufVorHinweis { get; set; } = BildVerlaufLeerHinweis;

        private const string BildVerlaufLeerHinweis =
            "Zurück und Vor merken sich die Bilder, zu denen über einen Treffer gesprungen wurde.\nNoch kein Sprung.";

        /// <summary>
        /// Aus <see cref="CommandExecuteTrefferOeffnen"/>, sobald das Zielbild ausgewählt ist.
        /// <paramref name="vonPfad"/> ist das Bild, das vor dem Klick gewählt war.
        /// </summary>
        private void MerkeTrefferSprung(string? vonPfad, string zuPfad)
        {
            if (_bildVerlaufSprungLäuft || GleicherPfad(vonPfad, zuPfad))
            {
                return;
            }

            // Vorwärts-Teil verwerfen: Ab hier verzweigt der Weg neu.
            if (_bildVerlaufPos + 1 < _bildVerlauf.Count)
            {
                _bildVerlauf.RemoveRange(_bildVerlaufPos + 1, _bildVerlauf.Count - _bildVerlaufPos - 1);
            }

            // Das Ausgangsbild nur, wenn es nicht schon der letzte Eintrag ist — nach
            // Blättern seit dem letzten Sprung ist es ein anderes, die Abzweigstelle.
            if (!string.IsNullOrEmpty(vonPfad)
                && (_bildVerlauf.Count == 0 || !GleicherPfad(_bildVerlauf[^1], vonPfad)))
            {
                BildVerlaufAnhängen(vonPfad);
            }

            BildVerlaufAnhängen(zuPfad);
            BildVerlaufAnzeigeNachführen();
        }

        private void BildVerlaufAnhängen(string pfad)
        {
            _bildVerlauf.Add(pfad);
            if (_bildVerlauf.Count > BildVerlaufHöchstzahl)
            {
                _bildVerlauf.RemoveAt(0);
            }

            _bildVerlaufPos = _bildVerlauf.Count - 1;
        }

        /// <summary>
        /// Ziel von „Zurück": Ist seit dem letzten Sprung weitergeblättert worden, erst der
        /// Eintrag, auf dem der Verlauf steht — also das zuletzt angesprungene Bild —, sonst
        /// der davor. -1, wenn es nichts gibt.
        /// </summary>
        private int BildVerlaufZielZurück()
        {
            if (_bildVerlaufPos < 0)
            {
                return -1;
            }

            if (!GleicherPfad(SelectedBildchen?.BName, _bildVerlauf[_bildVerlaufPos]))
            {
                return _bildVerlaufPos;
            }

            return _bildVerlaufPos - 1;
        }

        private int BildVerlaufZielVor()
            => _bildVerlaufPos + 1 < _bildVerlauf.Count ? _bildVerlaufPos + 1 : -1;

        private bool CanExecuteBildVerlaufZurück() => BildVerlaufZielZurück() >= 0;

        private bool CanExecuteBildVerlaufVor() => BildVerlaufZielVor() >= 0;

        [RelayCommand(CanExecute = nameof(CanExecuteBildVerlaufZurück))]
        private Task CommandExecuteBildVerlaufZurück()
            => SpringeImBildVerlaufAsync(BildVerlaufZielZurück);

        [RelayCommand(CanExecute = nameof(CanExecuteBildVerlaufVor))]
        private Task CommandExecuteBildVerlaufVor()
            => SpringeImBildVerlaufAsync(BildVerlaufZielVor);

        /// <summary>
        /// Springt zum Eintrag, den <paramref name="ziel"/> nennt. Verschwundene Bilder
        /// (verschoben, gelöscht) fliegen aus dem Verlauf, und es geht mit dem nächsten in
        /// derselben Richtung weiter.
        /// </summary>
        private async Task SpringeImBildVerlaufAsync(Func<int> ziel)
        {
            // Wie beim Trefferklick: Ein laufender Klick nimmt keinen zweiten an.
            if (CommandExecuteTrefferOeffnenCommand.IsRunning)
            {
                SucheStatus = $"Der vorige Klick ist noch nicht fertig ({_trefferOeffnenSchritt}) – dieser Klick wurde nicht ausgeführt.";
                return;
            }

            int übersprungen = 0;
            int pos = ziel();
            while (pos >= 0 && !File.Exists(_bildVerlauf[pos]))
            {
                BildVerlaufEintragEntfernen(pos);
                übersprungen++;
                pos = ziel();
            }

            if (pos < 0)
            {
                if (übersprungen > 0)
                {
                    SucheStatus = übersprungen == 1
                        ? "Das Bild aus dem Verlauf ist nicht mehr am Ort (verschoben/gelöscht)."
                        : $"{übersprungen} Bilder aus dem Verlauf sind nicht mehr am Ort (verschoben/gelöscht).";
                }

                BildVerlaufAnzeigeNachführen();
                return;
            }

            _bildVerlaufPos = pos;
            _bildVerlaufSprungLäuft = true;
            try
            {
                await CommandExecuteTrefferOeffnenCommand.ExecuteAsync(_bildVerlauf[pos]);
            }
            finally
            {
                _bildVerlaufSprungLäuft = false;
                BildVerlaufAnzeigeNachführen();
            }

            if (übersprungen > 0)
            {
                SucheStatus = übersprungen == 1
                    ? "Ein Bild aus dem Verlauf war nicht mehr am Ort und wurde übersprungen."
                    : $"{übersprungen} Bilder aus dem Verlauf waren nicht mehr am Ort und wurden übersprungen.";
            }
        }

        private void BildVerlaufEintragEntfernen(int index)
        {
            _bildVerlauf.RemoveAt(index);
            if (_bildVerlaufPos >= index)
            {
                _bildVerlaufPos--;
            }

            if (_bildVerlauf.Count == 0)
            {
                _bildVerlaufPos = -1;
            }
            else if (_bildVerlaufPos < 0)
            {
                _bildVerlaufPos = 0;
            }
        }

        /// <summary>
        /// Knöpfe freigeben/sperren und Tooltips setzen. Auch bei jedem Bildwechsel:
        /// Ob „Zurück" erst zum zuletzt angesprungenen Bild führt, hängt am gewählten Bild.
        /// </summary>
        private void BildVerlaufAnzeigeNachführen()
        {
            int zurück = BildVerlaufZielZurück();
            int vor = BildVerlaufZielVor();

            BildVerlaufZurückHinweis = zurück >= 0
                ? $"Zurück zu {Path.GetFileName(_bildVerlauf[zurück])}\n(Maus-Seitentaste zurück)"
                : _bildVerlauf.Count == 0 ? BildVerlaufLeerHinweis : "Zurück – das ist das erste Bild im Verlauf.";

            BildVerlaufVorHinweis = vor >= 0
                ? $"Vor zu {Path.GetFileName(_bildVerlauf[vor])}\n(Maus-Seitentaste vor)"
                : _bildVerlauf.Count == 0 ? BildVerlaufLeerHinweis : "Vor – das ist das letzte Bild im Verlauf.";

            CommandExecuteBildVerlaufZurückCommand.NotifyCanExecuteChanged();
            CommandExecuteBildVerlaufVorCommand.NotifyCanExecuteChanged();
        }

        private static bool GleicherPfad(string? a, string? b)
            => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }
}
