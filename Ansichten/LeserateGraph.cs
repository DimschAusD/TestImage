using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace TestImage.Ansichten
{
    /// <summary>
    /// Verlauf der Leserate über den ganzen Lauf, als Fläche unter einer Linie.
    ///
    /// <b>Warum er das Lesen nicht bremst.</b> Der Graph tastet <see cref="Wert"/> in
    /// festem Takt ab (<see cref="Takt"/>) und zeichnet nur dann neu. Ein neuer Wert aus
    /// dem Dienst setzt bloss die Eigenschaft — kein Neuzeichnen je Meldung, wie es die
    /// Vorlage aus Verschlüsselung10 tat. Gezeichnet werden höchstens
    /// <see cref="Kapazität"/> Punkte: Ist die Liste voll, werden je zwei Nachbarn zu
    /// einem gemittelt und jeder Punkt fasst ab dann doppelt so viele Proben. So passt
    /// ein Lauf beliebiger Länge immer ganz in die Breite, und die Arbeit je Schlag
    /// bleibt gleich klein. Die Leser laufen ohnehin auf dem Threadpool, nicht hier.
    ///
    /// <b>Lebenslauf.</b> Wird <see cref="IsAktiv"/> wahr, beginnt ein neuer Verlauf;
    /// wird es falsch, bleibt der letzte stehen, damit man ihn nach dem Lauf lesen kann.
    ///
    /// Die Maus über dem Graphen zeigt Zeitpunkt und Rate an dieser Stelle.
    /// </summary>
    public sealed class LeserateGraph : FrameworkElement
    {
        /// <summary>Höchstzahl gezeichneter Punkte; gerade, damit das Halbieren aufgeht.</summary>
        private const int Kapazität = 240;

        private static readonly TimeSpan Takt = TimeSpan.FromMilliseconds(500);

        private static readonly Typeface Schrift = new("Segoe UI");

        private static readonly Pen RasterStift = Eingefroren(new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), 1));

        private static readonly Pen ZeigerStift = Eingefroren(new Pen(new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)), 1));

        private readonly List<double> _punkte = new();
        private readonly DispatcherTimer _uhr;

        /// <summary>Wie viele Proben ein Punkt zusammenfasst — verdoppelt sich mit jedem Verdichten.</summary>
        private int _probenJePunkt = 1;

        private double _sammlung;
        private int _gesammelt;
        private Point? _maus;

        public LeserateGraph()
        {
            _uhr = new DispatcherTimer(DispatcherPriority.Background) { Interval = Takt };
            _uhr.Tick += Abtasten;

            // Ein laufender Takt hielte das Element am Leben, auch wenn die Ansicht geht.
            Loaded += (_, _) => { if (IsAktiv) _uhr.Start(); };
            Unloaded += (_, _) => _uhr.Stop();

            // Im Designer ein erfundener Verlauf, damit man sieht, was hier erscheint.
            if (DesignerProperties.GetIsInDesignMode(this))
            {
                for (int i = 0; i < 120; i++)
                    _punkte.Add(Math.Min(1, i / 12.0) * (62 + 9 * Math.Sin(i / 5.0)) - (i is > 70 and < 78 ? 40 : 0));
            }
        }

        #region Eigenschaften

        /// <summary>Aktuelle Rate in MB/s. Wird nur abgetastet, nicht bei jeder Änderung gezeichnet.</summary>
        public static readonly DependencyProperty WertProperty = DependencyProperty.Register(
            nameof(Wert), typeof(double), typeof(LeserateGraph), new PropertyMetadata(0.0));

        public double Wert
        {
            get => (double)GetValue(WertProperty);
            set => SetValue(WertProperty, value);
        }

        /// <summary>Läuft der Vorgang? Wahr beginnt einen neuen Verlauf, falsch hält ihn an.</summary>
        public static readonly DependencyProperty IsAktivProperty = DependencyProperty.Register(
            nameof(IsAktiv), typeof(bool), typeof(LeserateGraph), new PropertyMetadata(false, AktivGeändert));

        public bool IsAktiv
        {
            get => (bool)GetValue(IsAktivProperty);
            set => SetValue(IsAktivProperty, value);
        }

        public static readonly DependencyProperty LinieProperty = DependencyProperty.Register(
            nameof(Linie), typeof(Brush), typeof(LeserateGraph),
            new FrameworkPropertyMetadata(new SolidColorBrush(Color.FromRgb(0x64, 0x74, 0x8B)), FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Farbe der Linie; die Fläche darunter nimmt sie durchscheinend auf.</summary>
        public Brush Linie
        {
            get => (Brush)GetValue(LinieProperty);
            set => SetValue(LinieProperty, value);
        }

        private static void AktivGeändert(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var graph = (LeserateGraph)d;

            if ((bool)e.NewValue)
            {
                graph._punkte.Clear();
                graph._probenJePunkt = 1;
                graph._sammlung = 0;
                graph._gesammelt = 0;
                graph._uhr.Start();
            }
            else
            {
                graph._uhr.Stop();

                // Den angefangenen Punkt nicht verwerfen — er ist das Ende des Laufs.
                if (graph._gesammelt > 0)
                    graph._punkte.Add(graph._sammlung / graph._gesammelt);
            }

            graph.InvalidateVisual();
        }

        #endregion

        #region Abtasten

        private void Abtasten(object? sender, EventArgs e)
        {
            _sammlung += Math.Max(0, Wert);
            _gesammelt++;

            if (_gesammelt < _probenJePunkt)
                return;

            _punkte.Add(_sammlung / _gesammelt);
            _sammlung = 0;
            _gesammelt = 0;

            if (_punkte.Count >= Kapazität)
                Verdichten();

            InvalidateVisual();
        }

        /// <summary>Je zwei Nachbarn zu einem Punkt mitteln; ab jetzt fasst ein Punkt doppelt so viel.</summary>
        private void Verdichten()
        {
            int hälfte = _punkte.Count / 2;
            for (int i = 0; i < hälfte; i++)
                _punkte[i] = (_punkte[2 * i] + _punkte[2 * i + 1]) / 2;

            _punkte.RemoveRange(hälfte, _punkte.Count - hälfte);
            _probenJePunkt *= 2;
        }

        #endregion

        #region Zeichnen

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            _maus = e.GetPosition(this);
            InvalidateVisual();
        }

        protected override void OnMouseLeave(MouseEventArgs e)
        {
            base.OnMouseLeave(e);
            _maus = null;
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext dc)
        {
            double breite = ActualWidth;
            double höhe = ActualHeight;

            // Durchsichtiger Grund, damit die Maus überall trifft, nicht nur auf der Linie.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, breite, höhe));

            if (breite < 20 || höhe < 20)
                return;

            double pixelJeDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            // Ein beendeter Lauf ohne gemessene Rate: Gab es keine Datei mit Gegenstück
            // gleicher Grösse, wurde nichts gelesen; war alles nach weniger als einer
            // Sekunde gelesen, meldet der Dienst keine Rate. Eine leere Fläche sähe dann
            // aus wie ein Fehler der Anzeige — deshalb ein Satz an ihrer Stelle.
            if (!IsAktiv && (_punkte.Count < 2 || _punkte.Max() <= 0))
            {
                var hinweis = Text("Keine Leserate gemessen – es gab nichts oder zu wenig zu lesen", Brushes.Gray, pixelJeDip);
                dc.DrawText(hinweis, new Point(Math.Max(0, (breite - hinweis.Width) / 2), (höhe - hinweis.Height) / 2));
                return;
            }

            if (_punkte.Count < 2)
                return;

            // Skala: Höchstwert mit etwas Luft, auf eine runde Stufe gebracht. Die Stufe
            // liefert zugleich die Rasterlinien — zwei bis vier, beschriftet in MB/s,
            // damit sich ein Wert mit dem eines Kopierprogramms vergleichen lässt.
            double stufe = RundeStufe(Math.Max(1, _punkte.Max()) * 1.15 / 3);
            double oben = Math.Ceiling(Math.Max(1, _punkte.Max()) * 1.15 / stufe) * stufe;

            // Die Beschriftungen bekommen links einen eigenen Streifen, so breit wie die
            // längste; der Verlauf beginnt erst rechts davon und kann sie nicht überdecken.
            //
            // Die Nulllinie liegt ein Pixel über dem Rand: Direkt auf dem Rand schnitte
            // ClipToBounds die halbe Linie ab, und ein Lauf ohne gelesene Bytes sähe aus
            // wie gar kein Verlauf. Unter 1 MB/s ist die Stufe 0,5 — ganze Zahlen machten
            // daraus zweimal „1 MB/s“.
            double spanne = höhe - 1;
            string format = stufe < 1 ? "0.#" : "0";

            var beschriftungen = new List<(double Y, FormattedText Text)>();
            for (double wert = stufe; wert < oben; wert += stufe)
                beschriftungen.Add((Math.Round(spanne - wert / oben * spanne) + 0.5, Text($"{wert.ToString(format)} MB/s", Brushes.Gray, pixelJeDip)));

            double achse = Math.Ceiling(beschriftungen.Select(b => b.Text.Width).DefaultIfEmpty(0).Max()) + 6;
            if (breite - achse < 20)
                return;

            foreach (var (y, text) in beschriftungen)
            {
                dc.DrawLine(RasterStift, new Point(achse, y), new Point(breite, y));
                // Ganz links, mittig auf Höhe der Rasterlinie — oben und unten nicht abgeschnitten.
                dc.DrawText(text, new Point(0, Math.Clamp(y - text.Height / 2, 0, höhe - text.Height)));
            }

            double schrittX = (breite - achse) / (_punkte.Count - 1);
            Point Punkt(int i) => new(achse + i * schrittX, spanne - _punkte[i] / oben * spanne);

            var fläche = new StreamGeometry();
            using (var zeichner = fläche.Open())
            {
                zeichner.BeginFigure(new Point(achse, höhe), isFilled: true, isClosed: true);
                for (int i = 0; i < _punkte.Count; i++)
                    zeichner.LineTo(Punkt(i), isStroked: false, isSmoothJoin: false);
                zeichner.LineTo(new Point(breite, höhe), isStroked: false, isSmoothJoin: false);
            }
            fläche.Freeze();

            var linie = new StreamGeometry();
            using (var zeichner = linie.Open())
            {
                zeichner.BeginFigure(Punkt(0), isFilled: false, isClosed: false);
                for (int i = 1; i < _punkte.Count; i++)
                    zeichner.LineTo(Punkt(i), isStroked: true, isSmoothJoin: true);
            }
            linie.Freeze();

            var füllung = Linie.Clone();
            füllung.Opacity = 0.15;
            füllung.Freeze();

            dc.DrawGeometry(füllung, null, fläche);
            dc.DrawGeometry(null, new Pen(Linie, 1.5) { LineJoin = PenLineJoin.Round }, linie);

            if (_maus is Point maus)
                ZeichneZeiger(dc, maus, achse, schrittX, höhe, breite, pixelJeDip);
        }

        /// <summary>Senkrechter Strich am nächsten Punkt, daneben Zeitpunkt und Rate.</summary>
        private void ZeichneZeiger(DrawingContext dc, Point maus, double achse, double schrittX, double höhe, double breite, double pixelJeDip)
        {
            int index = Math.Clamp((int)Math.Round((maus.X - achse) / schrittX), 0, _punkte.Count - 1);
            double x = Math.Round(achse + index * schrittX) + 0.5;
            dc.DrawLine(ZeigerStift, new Point(x, 0), new Point(x, höhe));

            var zeit = TimeSpan.FromMilliseconds(index * _probenJePunkt * Takt.TotalMilliseconds);
            string zeitText = zeit.TotalMinutes >= 1
                ? $"{(int)zeit.TotalMinutes}:{zeit.Seconds:00} min"
                : $"{zeit.TotalSeconds:0} s";

            var text = Text($"{_punkte[index]:0} MB/s nach {zeitText}", Brushes.Black, pixelJeDip);

            // Rechts vom Strich, am rechten Rand links davon — der Text darf nicht abreissen.
            double links = x + 4 + text.Width <= breite ? x + 4 : x - 4 - text.Width;
            dc.DrawRectangle(Brushes.White, null, new Rect(links - 2, 1, text.Width + 4, text.Height));
            dc.DrawText(text, new Point(links, 1));
        }

        private static FormattedText Text(string inhalt, Brush farbe, double pixelJeDip) =>
            new(inhalt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Schrift, 10, farbe, pixelJeDip);

        /// <summary>Nächstgrössere runde Stufe aus 1, 2, 5 × 10ⁿ.</summary>
        private static double RundeStufe(double roh)
        {
            double zehner = Math.Pow(10, Math.Floor(Math.Log10(roh)));
            double anteil = roh / zehner;
            return (anteil <= 1 ? 1 : anteil <= 2 ? 2 : anteil <= 5 ? 5 : 10) * zehner;
        }

        private static Pen Eingefroren(Pen stift)
        {
            stift.Freeze();
            return stift;
        }

        #endregion
    }
}
