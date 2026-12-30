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
    /// Verlauf einer Rate über den ganzen Lauf, als Fläche unter einer Linie. Meist die
    /// Leserate in MB/s, beim Löschen Dateien/s — siehe <see cref="Einheit"/>.
    ///
    /// <b>Warum er das Lesen nicht bremst.</b> Der Graph tastet <see cref="Wert"/> in
    /// festem Takt ab (<see cref="Takt"/>) und zeichnet nur dann neu. Ein neuer Wert aus
    /// dem Dienst setzt bloss die Eigenschaft — kein Neuzeichnen je Meldung.
    /// Gezeichnet werden höchstens
    /// <see cref="Kapazität"/> Punkte: Ist die Liste voll, werden je zwei Nachbarn zu
    /// einem gemittelt und jeder Punkt fasst ab dann doppelt so viele Proben. So passt
    /// ein Lauf beliebiger Länge immer ganz in die Breite, und die Arbeit je Schlag
    /// bleibt gleich klein. Die Leser laufen ohnehin auf dem Threadpool, nicht hier.
    ///
    /// <b>Lebenslauf.</b> Wird <see cref="IsAktiv"/> wahr, beginnt ein neuer Verlauf;
    /// wird es falsch, bleibt der letzte stehen, damit man ihn nach dem Lauf lesen kann.
    ///
    /// Die Maus über dem Graphen zeigt Zeitpunkt und Rate an dieser Stelle.
    ///
    /// <b>Balken.</b> Mit <see cref="MitBildgrösse"/> steht unter dem Verlauf ein Streifen auf
    /// derselben Zeitachse, der die Grösse der gerade bearbeiteten Bilder zeigt
    /// (<see cref="Mass"/>). Eigener Streifen statt zweiter Linie: Zwei Skalen in einem Bild
    /// liessen sich nicht auseinanderhalten. Er unterscheidet nur nach Höhe, nicht nach
    /// Farbe, damit er auch bei Farbenblindheit lesbar ist.
    /// </summary>
    public sealed class LeserateGraph : FrameworkElement
    {
        /// <summary>Höchstzahl gezeichneter Punkte; gerade, damit das Halbieren aufgeht.</summary>
        private const int Kapazität = 240;

        private static readonly TimeSpan Takt = TimeSpan.FromMilliseconds(500);

        private static readonly Typeface Schrift = new("Segoe UI");

        private static readonly Pen RasterStift = Eingefroren(new Pen(new SolidColorBrush(Color.FromRgb(0xE5, 0xE7, 0xEB)), 1));

        private static readonly Pen ZeigerStift = Eingefroren(new Pen(new SolidColorBrush(Color.FromRgb(0x9C, 0xA3, 0xAF)), 1));

        private static readonly Pen RahmenStift = Eingefroren(new Pen(new SolidColorBrush(Color.FromRgb(0xCB, 0xD5, 0xE1)), 1));

        private static readonly Brush Dunkel = Eingefroren(new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x37)));

        private static readonly Brush Nebentext = Eingefroren(new SolidColorBrush(Color.FromRgb(0x4B, 0x55, 0x63)));

        /// <summary>Höhe des Balkenstreifens und sein Abstand zum Verlauf darüber.</summary>
        private const double StreifenHöhe = 30, StreifenAbstand = 8;

        /// <summary>
        /// Schmaler wird kein Balken; liegen die Punkte enger, teilen sich mehrere einen.
        /// Sonst verschwömmen sie bei einem langen Lauf zu einer Fläche.
        /// </summary>
        private const double MindestBalkenbreite = 4;

        private readonly List<double> _punkte = new();

        /// <summary>Zu jedem Punkt aus <see cref="_punkte"/> die Bildmasse, gleich lang.</summary>
        private readonly List<MassSumme> _massen = new();

        private readonly DispatcherTimer _uhr;

        /// <summary>Wie viele Proben ein Punkt zusammenfasst — verdoppelt sich mit jedem Verdichten.</summary>
        private int _probenJePunkt = 1;

        private double _sammlung;
        private int _gesammelt;
        private MassSumme _massSammlung;
        private Point? _maus;

        /// <summary>Aufsummierte Proben von <see cref="Mass"/>; Proben ohne Bild zählen nicht mit.</summary>
        private readonly record struct MassSumme(int Proben, double Megapixel, double Megabyte, double Figuren)
        {
            public static MassSumme operator +(MassSumme a, MassSumme b) =>
                new(a.Proben + b.Proben, a.Megapixel + b.Megapixel, a.Megabyte + b.Megabyte, a.Figuren + b.Figuren);

            public Bildmass? Schnitt => Proben > 0
                ? new Bildmass(Megapixel / Proben, Megabyte / Proben, Figuren / Proben)
                : null;
        }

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
                {
                    bool einbruch = i is > 70 and < 78;
                    _punkte.Add(Math.Min(1, i / 12.0) * (62 + 9 * Math.Sin(i / 5.0)) - (einbruch ? 40 : 0));
                    _massen.Add(new MassSumme(1, einbruch ? 36 : 6 + Math.Sin(i / 3.0), einbruch ? 14 : 2.5, einbruch ? 3 : 1));
                }
            }
        }

        #region Eigenschaften

        /// <summary>Aktuelle Rate in <see cref="Einheit"/>. Wird nur abgetastet, nicht bei jeder Änderung gezeichnet.</summary>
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

        public static readonly DependencyProperty EinheitProperty = DependencyProperty.Register(
            nameof(Einheit), typeof(string), typeof(LeserateGraph),
            new FrameworkPropertyMetadata("MB/s", FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Einheit hinter den Zahlen an der Achse und am Mauszeiger.</summary>
        public string Einheit
        {
            get => (string)GetValue(EinheitProperty);
            set => SetValue(EinheitProperty, value);
        }

        public static readonly DependencyProperty LeerHinweisProperty = DependencyProperty.Register(
            nameof(LeerHinweis), typeof(string), typeof(LeserateGraph),
            new FrameworkPropertyMetadata("Kein Verlauf aufgezeichnet", FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>
        /// Satz anstelle eines Verlaufs, wenn der beendete Lauf keinen ergab. Er kommt von
        /// aussen: Der Graph kennt nur seine Proben und könnte „nichts gelesen“ nicht von
        /// „zu schnell gelesen“ unterscheiden.
        /// </summary>
        public string LeerHinweis
        {
            get => (string)GetValue(LeerHinweisProperty);
            set => SetValue(LeerHinweisProperty, value);
        }

        public static readonly DependencyProperty MitBildgrösseProperty = DependencyProperty.Register(
            nameof(MitBildgrösse), typeof(bool), typeof(LeserateGraph),
            new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Zeigt unter dem Verlauf den Streifen mit der Bildgrösse in Megapixel.</summary>
        public bool MitBildgrösse
        {
            get => (bool)GetValue(MitBildgrösseProperty);
            set => SetValue(MitBildgrösseProperty, value);
        }

        /// <summary>Schnitt der gerade bearbeiteten Bilder, null ohne Bild. Wird wie <see cref="Wert"/> nur abgetastet.</summary>
        public static readonly DependencyProperty MassProperty = DependencyProperty.Register(
            nameof(Mass), typeof(Bildmass?), typeof(LeserateGraph), new PropertyMetadata(null));

        public Bildmass? Mass
        {
            get => (Bildmass?)GetValue(MassProperty);
            set => SetValue(MassProperty, value);
        }

        private static void AktivGeändert(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var graph = (LeserateGraph)d;

            if ((bool)e.NewValue)
            {
                graph._punkte.Clear();
                graph._massen.Clear();
                graph._massSammlung = default;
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
                {
                    graph._punkte.Add(graph._sammlung / graph._gesammelt);
                    graph._massen.Add(graph._massSammlung);
                }
            }

            graph.InvalidateVisual();
        }

        #endregion

        #region Abtasten

        private void Abtasten(object? sender, EventArgs e)
        {
            _sammlung += Math.Max(0, Wert);
            _gesammelt++;
            if (Mass is { } mass)
                _massSammlung += new MassSumme(1, mass.Megapixel, mass.Megabyte, mass.Figuren);

            if (_gesammelt < _probenJePunkt)
                return;

            _punkte.Add(_sammlung / _gesammelt);
            _massen.Add(_massSammlung);
            _massSammlung = default;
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
            {
                _punkte[i] = (_punkte[2 * i] + _punkte[2 * i + 1]) / 2;
                _massen[i] = _massen[2 * i] + _massen[2 * i + 1];
            }

            _punkte.RemoveRange(hälfte, _punkte.Count - hälfte);
            _massen.RemoveRange(hälfte, _massen.Count - hälfte);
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
            double gesamthöhe = ActualHeight;

            // Durchsichtiger Grund, damit die Maus überall trifft, nicht nur auf der Linie.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, breite, gesamthöhe));

            // Der Verlauf bekommt, was der Balkenstreifen übrig lässt.
            bool mitBalken = MitBildgrösse;
            double höhe = mitBalken ? gesamthöhe - StreifenHöhe - StreifenAbstand : gesamthöhe;

            if (breite < 20 || höhe < 20)
                return;

            double pixelJeDip = VisualTreeHelper.GetDpi(this).PixelsPerDip;

            // Ein beendeter Lauf ohne Verlauf: Es wurde nichts gelesen, oder das Lesen war
            // vorbei, bevor eine laufende Rate abgetastet werden konnte — die gibt es erst
            // nach einer Sekunde Messzeit. Eine leere Fläche sähe dann aus wie ein Fehler
            // der Anzeige — deshalb ein Satz an ihrer Stelle.
            if (!IsAktiv && (_punkte.Count < 2 || _punkte.Max() <= 0))
            {
                var hinweis = Text(LeerHinweis ?? string.Empty, Brushes.Gray, pixelJeDip);
                dc.DrawText(hinweis, new Point(Math.Max(0, (breite - hinweis.Width) / 2), (höhe - hinweis.Height) / 2));
                return;
            }

            if (_punkte.Count < 2)
                return;

            // Skala: Höchstwert mit etwas Luft, auf eine runde Stufe gebracht. Die Stufe
            // liefert zugleich die Rasterlinien — zwei bis vier, beschriftet mit Einheit,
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
                beschriftungen.Add((Math.Round(spanne - wert / oben * spanne) + 0.5, Text($"{wert.ToString(format)} {Einheit}", mitBalken ? Nebentext : Brushes.Gray, pixelJeDip)));

            // Die Skala des Streifens steht vorab fest: Ihre Beschriftung teilt sich den
            // linken Rand mit dem Verlauf, sonst lägen die Zeitachsen nicht übereinander.
            double balkenOben = mitBalken ? BalkenSkala() : 0;
            var balkenText = mitBalken ? Text($"{balkenOben:0} MP", Dunkel, pixelJeDip) : null;

            double achse = Math.Ceiling(Math.Max(
                beschriftungen.Select(b => b.Text.Width).DefaultIfEmpty(0).Max(),
                balkenText?.Width ?? 0)) + 6;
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

            // Wie viele Punkte sich einen Balken teilen.
            int jeBalken = Math.Max(1, (int)Math.Ceiling(MindestBalkenbreite / schrittX));
            if (balkenText is not null)
                ZeichneBalken(dc, balkenText, balkenOben, jeBalken, achse, schrittX, gesamthöhe, breite, pixelJeDip);

            if (_maus is Point maus)
                ZeichneZeiger(dc, maus, jeBalken, achse, schrittX, gesamthöhe, breite, pixelJeDip);
        }

        /// <summary>
        /// Oberes Ende des Streifens. Nach unten begrenzt: Ein Ordner mit lauter kleinen
        /// Bildern füllte ihn sonst ganz aus und sähe aus wie einer mit lauter grossen.
        /// </summary>
        private double BalkenSkala()
        {
            double höchster = _massen.Max(m => m.Schnitt?.Megapixel ?? 0);
            double stufe = RundeStufe(Math.Max(10, höchster) / 4);
            return Math.Max(10, Math.Ceiling(höchster / stufe) * stufe);
        }

        /// <summary>Schnitt des Balkens, zu dem ein Punkt gehört; null, wenn dort kein Bild geladen wurde.</summary>
        private Bildmass? BalkenSchnitt(int punkt, int jeBalken)
        {
            int von = punkt / jeBalken * jeBalken;
            var summe = default(MassSumme);
            for (int i = von; i < Math.Min(von + jeBalken, _massen.Count); i++)
                summe += _massen[i];

            return summe.Schnitt;
        }

        /// <summary>Der Streifen unter dem Verlauf. Wo kein Bild geladen wurde, bleibt eine Lücke.</summary>
        private void ZeichneBalken(
            DrawingContext dc, FormattedText skala, double oben, int jeBalken,
            double achse, double schrittX, double unten, double breite, double pixelJeDip)
        {
            double decke = unten - StreifenHöhe;
            dc.DrawText(skala, new Point(0, decke));
            dc.DrawLine(RasterStift, new Point(achse, unten - 0.5), new Point(breite, unten - 0.5));

            // Ein beendeter Lauf, der nichts laden musste, etwa Wasserzeichen ohne Muster.
            if (!IsAktiv && _massen.All(m => m.Proben == 0))
            {
                var hinweis = Text("Kein Bild geladen", Nebentext, pixelJeDip);
                dc.DrawText(hinweis, new Point(achse, decke + (StreifenHöhe - hinweis.Height) / 2));
                return;
            }

            for (int von = 0; von < _massen.Count; von += jeBalken)
            {
                if (BalkenSchnitt(von, jeBalken) is not { } schnitt)
                    continue;

                // Mittig um seine Punkte und auf ganze Pixel: So steht er genau unter der
                // Linie, und die Kanten bleiben scharf.
                int bis = Math.Min(von + jeBalken, _massen.Count);
                double links = Math.Round(Math.Max(achse, achse + (von - 0.5) * schrittX));
                double rechts = Math.Round(Math.Min(breite, achse + (bis - 0.5) * schrittX));
                double lücke = rechts - links >= 3 ? 1 : 0;
                double balkenhöhe = Math.Clamp(Math.Round(schnitt.Megapixel / oben * StreifenHöhe), 1, StreifenHöhe);

                dc.DrawRectangle(Dunkel, null, new Rect(links, unten - balkenhöhe, Math.Max(1, rechts - links - lücke), balkenhöhe));
            }
        }

        /// <summary>
        /// Senkrechter Strich am nächsten Punkt, daneben Zeitpunkt und Rate; mit Balken in
        /// einer zweiten Zeile Megapixel und Dateigrösse, und die Figuren, wo welche gezählt wurden.
        /// </summary>
        private void ZeichneZeiger(DrawingContext dc, Point maus, int jeBalken, double achse, double schrittX, double höhe, double breite, double pixelJeDip)
        {
            int index = Math.Clamp((int)Math.Round((maus.X - achse) / schrittX), 0, _punkte.Count - 1);
            double x = Math.Round(achse + index * schrittX) + 0.5;
            dc.DrawLine(ZeigerStift, new Point(x, 0), new Point(x, höhe));

            var zeit = TimeSpan.FromMilliseconds(index * _probenJePunkt * Takt.TotalMilliseconds);
            string zeitText = zeit.TotalMinutes >= 1
                ? $"{(int)zeit.TotalMinutes}:{zeit.Seconds:00} min"
                : $"{zeit.TotalSeconds:0} s";

            // Unter 10 mit Nachkommastelle: Auf dem Handy wird oft nur eine Datei je Sekunde
            // oder weniger gelöscht, gerundet stünde dort 0.
            double rate = _punkte[index];
            var text = Text($"{rate.ToString(rate < 10 ? "0.#" : "0")} {Einheit} nach {zeitText}", Brushes.Black, pixelJeDip);

            FormattedText? massText = null;
            if (MitBildgrösse && BalkenSchnitt(index, jeBalken) is { } mass)
            {
                string zahl = mass.Figuren.ToString("0.#");
                string figuren = mass.Figuren > 0 ? $" · {zahl} {(zahl == "1" ? "Figur" : "Figuren")}" : string.Empty;
                massText = Text($"{Kurz(mass.Megapixel)} MP · {Kurz(mass.Megabyte)} MB{figuren}", Brushes.Black, pixelJeDip);
            }

            // Rechts vom Strich, am rechten Rand links davon — der Text darf nicht abreissen.
            // In einem schmalen Graphen passt er auf keine Seite, dann an den linken Rand.
            double textBreite = Math.Max(text.Width, massText?.Width ?? 0);
            double textHöhe = text.Height + (massText?.Height ?? 0);
            double links = x + 4 + textBreite <= breite ? x + 4 : Math.Max(2, x - 4 - textBreite);
            dc.DrawRectangle(Brushes.White, massText is null ? null : RahmenStift, new Rect(links - 2, 1, textBreite + 4, textHöhe));
            dc.DrawText(text, new Point(links, 1));
            if (massText is not null)
                dc.DrawText(massText, new Point(links, 1 + text.Height));
        }

        private static string Kurz(double wert) => wert.ToString(wert < 10 ? "0.#" : "0");

        /// <summary>Mit Balken eine Stufe grösser: Dort ist mehr zu lesen.</summary>
        private FormattedText Text(string inhalt, Brush farbe, double pixelJeDip) =>
            new(inhalt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Schrift, MitBildgrösse ? 11 : 10, farbe, pixelJeDip);

        /// <summary>Nächstgrössere runde Stufe aus 1, 2, 5 × 10ⁿ.</summary>
        internal static double RundeStufe(double roh)
        {
            double zehner = Math.Pow(10, Math.Floor(Math.Log10(roh)));
            double anteil = roh / zehner;
            return (anteil <= 1 ? 1 : anteil <= 2 ? 2 : anteil <= 5 ? 5 : 10) * zehner;
        }

        private static T Eingefroren<T>(T zeichenmittel) where T : Freezable
        {
            zeichenmittel.Freeze();
            return zeichenmittel;
        }

        #endregion
    }

    /// <summary>Durchschnitt der Bilder, die in einem kurzen Zeitraum bearbeitet wurden.</summary>
    public readonly record struct Bildmass(double Megapixel, double Megabyte, double Figuren);
}
