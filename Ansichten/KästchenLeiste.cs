using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TestImage.Bildersuche;

namespace TestImage.Ansichten
{
    /// <summary>
    /// Farbleiste zu einem Ordner der Übersicht: ein Feld je Zeile, in Listenreihenfolge.
    /// Grün = im Dubletten-Ordner vorhanden, weiss = fehlt dort (auch: gelöscht). Sie steht einmal über der
    /// Liste (STP_ÜbersichtLegende), für den Ordner der markierten Zeile.
    ///
    /// <b>Warum gezeichnet statt ein ItemsControl mit einem Border je Datei.</b> Die
    /// Kästchen waren auf 60 Dateien begrenzt und fehlten darüber ganz — bei Bildserien
    /// also meistens. Schon 60 Kästchen waren 660 px breit und drückten den Ordnernamen
    /// links aus dem Kopf. Die Leiste ist deshalb höchstens <see cref="HöchstBreite"/>
    /// breit: Bei wenigen Dateien stehen einzelne Kästchen da, bei vielen werden die
    /// Felder zu Streifen, und gleichfarbige Nachbarn fliessen zu einem Block zusammen.
    /// Die Lücken bleiben so bei jeder Dateizahl sichtbar, und gezeichnet wird ein
    /// Element statt tausender.
    ///
    /// Die Maus über einem Feld nennt die Datei dazu.
    /// </summary>
    public sealed class KästchenLeiste : FrameworkElement
    {
        private const double KästchenBreite = 9;
        private const double Abstand = 2;
        private const double Höhe = 11;

        /// <summary>Darunter fallen die Abstände weg — ein Feld bestünde sonst nur noch aus Rand.</summary>
        private const double MindestFeldFürKästchen = 5;

        private static readonly Brush HierFläche = Eingefroren(new SolidColorBrush(Color.FromRgb(0x6B, 0xB6, 0x8A)));
        private static readonly Pen HierRand = Eingefroren(new Pen(Eingefroren(new SolidColorBrush(Color.FromRgb(0x4E, 0x9A, 0x6E))), 1));
        private static readonly Pen NeutralRand = Eingefroren(new Pen(Eingefroren(new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1))), 1));

        private readonly ToolTip _tipp = new();

        /// <summary>Nur im Designer: erfundene Felder, damit man sieht, was hier erscheint.</summary>
        private readonly Feld[]? _beispiel;

        public KästchenLeiste()
        {
            ToolTip = _tipp;
            SnapsToDevicePixels = true;

            if (DesignerProperties.GetIsInDesignMode(this))
            {
                _beispiel = new Feld[180];
                for (int i = 0; i < _beispiel.Length; i++)
                    _beispiel[i] = i % 7 == 3 || (i / 9) % 3 == 1 ? Feld.Fehlt : Feld.Hier;
            }

            // Leer bliebe ein Tooltip-Rahmen ohne Text stehen.
            ToolTipOpening += (_, e) =>
            {
                if (_tipp.Content is null)
                    e.Handled = true;
            };
        }

        private enum Feld
        {
            Fehlt,
            Hier
        }

        #region Eigenschaften

        public static readonly DependencyProperty ZeilenProperty = DependencyProperty.Register(
            nameof(Zeilen), typeof(IReadOnlyList<ÜbersichtsZeile>), typeof(KästchenLeiste),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Die Zeilen der Gruppe; ein Feld je Zeile.</summary>
        public IReadOnlyList<ÜbersichtsZeile>? Zeilen
        {
            get => (IReadOnlyList<ÜbersichtsZeile>?)GetValue(ZeilenProperty);
            set => SetValue(ZeilenProperty, value);
        }

        public static readonly DependencyProperty StandProperty = DependencyProperty.Register(
            nameof(Stand), typeof(object), typeof(KästchenLeiste),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>
        /// Nur ein Anstoss zum Neuzeichnen: gebunden an den Untertitel der Gruppe, den ein
        /// Löschlauf neu zählt. So wird ein gelöschtes Feld grau, ohne dass die Leiste jeden
        /// Treffer einzeln beobachten müsste.
        /// </summary>
        public object? Stand
        {
            get => GetValue(StandProperty);
            set => SetValue(StandProperty, value);
        }

        public static readonly DependencyProperty HöchstBreiteProperty = DependencyProperty.Register(
            nameof(HöchstBreite), typeof(double), typeof(KästchenLeiste),
            new FrameworkPropertyMetadata(300.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

        /// <summary>
        /// Breiter wird die Leiste nie; bei vielen Dateien nimmt sie genau so viel. Für
        /// die ganze verfügbare Breite <c>Infinity</c> setzen.
        /// </summary>
        public double HöchstBreite
        {
            get => (double)GetValue(HöchstBreiteProperty);
            set => SetValue(HöchstBreiteProperty, value);
        }

        #endregion

        #region Messen und Zeichnen

        /// <summary>Die Felder in Zeichenreihenfolge; im Designer ohne Daten die erfundenen.</summary>
        private IReadOnlyList<Feld> Felder() =>
            Zeilen is { } zeilen ? zeilen.Select(ZustandVon).ToArray()
            : _beispiel ?? (IReadOnlyList<Feld>)Array.Empty<Feld>();

        protected override Size MeasureOverride(Size verfügbar)
        {
            int anzahl = Zeilen?.Count ?? _beispiel?.Length ?? 0;
            if (anzahl == 0)
                return new Size(0, 0);

            // Wenige Dateien: so breit wie die Kästchen. Viele: so breit wie erlaubt —
            // in der Legendenzeile ist das die ganze Zeile, je breiter, desto feiner.
            double breite = Math.Min(anzahl * (KästchenBreite + Abstand), HöchstBreite);
            if (!double.IsInfinity(verfügbar.Width))
                breite = Math.Min(breite, verfügbar.Width);

            return new Size(breite, Höhe);
        }

        protected override void OnRender(DrawingContext dc)
        {
            var felder = Felder();
            double breite = ActualWidth;

            // Durchsichtiger Grund, damit die Maus auch zwischen den Kästchen trifft.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, breite, Höhe));

            if (felder.Count == 0 || breite < 1)
                return;

            double feld = breite / felder.Count;

            if (feld >= MindestFeldFürKästchen)
            {
                // Einzelne Kästchen wie bisher: 1 px Luft links und rechts.
                for (int i = 0; i < felder.Count; i++)
                {
                    double links = Math.Round(i * feld) + Abstand / 2;
                    double rechts = Math.Round((i + 1) * feld) - Abstand / 2;
                    ZeichneFeld(dc, felder[i], new Rect(links + 0.5, 0.5, Math.Max(1, rechts - links - 1), Höhe - 1), 2);
                }

                return;
            }

            // Streifen: gleichfarbige Nachbarn als ein Block, damit keine Haarlinien
            // zwischen ihnen stehen. Ein Rahmen um alles hält die weissen Lücken sichtbar.
            int start = 0;
            for (int i = 1; i <= felder.Count; i++)
            {
                if (i < felder.Count && felder[i] == felder[start])
                    continue;

                double links = Math.Round(start * feld);
                double rechts = Math.Round(i * feld);
                var fläche = felder[start] == Feld.Hier ? HierFläche : Brushes.White;

                if (rechts > links)
                    dc.DrawRectangle(fläche, null, new Rect(links, 0, rechts - links, Höhe));

                start = i;
            }

            dc.DrawRoundedRectangle(null, NeutralRand, new Rect(0.5, 0.5, breite - 1, Höhe - 1), 2, 2);
        }

        private static void ZeichneFeld(DrawingContext dc, Feld zustand, Rect rahmen, double rundung)
        {
            switch (zustand)
            {
                case Feld.Hier:
                    dc.DrawRoundedRectangle(HierFläche, HierRand, rahmen, rundung, rundung);
                    break;
                default:
                    dc.DrawRoundedRectangle(Brushes.White, NeutralRand, rahmen, rundung, rundung);
                    break;
            }
        }

        /// <summary>
        /// Die Leiste zeigt nur den Dubletten-Ordner: Ein gelöschter Treffer liegt nicht
        /// mehr dort und zählt als fehlt. Ein eigenes Grau dafür war eine Farbe mehr, die
        /// man erst lernen musste.
        /// </summary>
        private static Feld ZustandVon(ÜbersichtsZeile zeile) =>
            zeile.Zustand == ÜbersichtsZustand.Vorhanden && zeile.Treffer is not { IstGeloescht: true }
                ? Feld.Hier
                : Feld.Fehlt;

        #endregion

        #region Tooltip

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);

            var zeilen = Zeilen;
            if (zeilen is null || zeilen.Count == 0 || ActualWidth < 1)
            {
                _tipp.Content = null;
                return;
            }

            int index = Math.Clamp((int)(e.GetPosition(this).X / ActualWidth * zeilen.Count), 0, zeilen.Count - 1);
            var zeile = zeilen[index];

            // Die Legende steht einmal über der Liste (STP_ÜbersichtLegende in BRD_Gleichstand).
            // Gelöscht zählt in der Leiste als fehlt; nur der Tooltip sagt noch, warum.
            _tipp.Content = zeile.Treffer is { IstGeloescht: true }
                ? $"{zeile.Name} – fehlt im Dubletten-Ordner (gelöscht)"
                : ZustandVon(zeile) == Feld.Hier
                    ? zeile.Name
                    : $"{zeile.Name} – fehlt im Dubletten-Ordner";
        }

        #endregion

        private static T Eingefroren<T>(T objekt) where T : Freezable
        {
            objekt.Freeze();
            return objekt;
        }
    }
}
