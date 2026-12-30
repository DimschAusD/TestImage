using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using TestImage.Bildersuche;

namespace TestImage.Ansichten
{
    /// <summary>
    /// Was ein Lauf wann getan hat: gelesen, gewartet, übersprungen.
    ///
    /// Die gelesenen Bytes liegen in Fächern fester Breite. Ist der Vorrat voll, werden je
    /// zwei Nachbarn zusammengelegt. Ein einmal gefülltes Fach behält dadurch seinen Wert.
    /// Würde die Dauer bei jedem Zeichnen neu in Spalten geteilt, wanderten Bytes
    /// zwischen Nachbarn hin und her und der ganze Verlauf zappelte.
    /// </summary>
    public sealed class Leseverlauf
    {
        /// <summary>Ab wann ein Stillstand als Warten zählt. Kürzere Pausen macht jede Festplatte.</summary>
        internal const double WartenAb = 2;

        /// <summary>Höchstzahl der Fächer; gerade, damit das Zusammenlegen aufgeht.</summary>
        private const int Kapazität = 240;

        /// <summary>Über so viele Sekunden wird die Rate gemittelt, wie beim Dublettenvergleich.</summary>
        private const double Mittelung = ByteDublettenService.RateFensterMs / 1000.0;

        private readonly List<(double Bytes, double OhneSollwert, double Gewartet)> _fächer = [];

        /// <summary>Gelesene Bytes der letzten Sekunden, für <see cref="Tempo"/>.</summary>
        private readonly Queue<(double Zeit, long Bytes)> _zuletzt = new();

        private long _bytes;

        /// <summary>
        /// Lesetempo dieses Augenblicks in MB/s. Aus den Fächern lässt es sich nicht
        /// ablesen: In einem langen Lauf fasst eines davon mehrere Minuten.
        /// </summary>
        internal double Tempo { get; private set; }

        /// <summary>Sekunden je Fach.</summary>
        internal double Fachbreite { get; private set; } = 0.5;

        /// <summary>Beendete Wartezeiten in Sekunden seit Beginn.</summary>
        internal List<(double Von, double Bis)> Wartezeiten { get; } = [];

        internal List<double> Übersprungen { get; } = [];

        /// <summary>Sekunden seit Beginn.</summary>
        internal double Dauer { get; private set; }

        internal double Gewartet { get; private set; }

        /// <summary>Beginn des laufenden Stillstands, zugleich Ende des letzten Abschnitts.</summary>
        internal double Bewegt { get; private set; }

        /// <summary>Wartezeit samt dem Stillstand, der gerade noch andauert.</summary>
        internal double GewartetBisJetzt => Gewartet + (Dauer - Bewegt >= WartenAb ? Dauer - Bewegt : 0);

        internal event Action? Geändert;

        /// <summary>Ein Teil des Gelesenen wurde mit einer Prüfsumme verglichen.</summary>
        internal bool HatVerglichen { get; private set; }

        /// <summary>In diesem Fach wurde überwiegend gelesen, was keine Prüfsumme hat.</summary>
        internal bool IstOhneSollwert(int fach) => _fächer[fach].OhneSollwert * 2 > _fächer[fach].Bytes;

        /// <param name="ohneSollwert">Teil der Bytes, für den es keine Prüfsumme gibt.</param>
        /// <param name="bewegt">Seit dem letzten Aufruf ging es voran, auch ohne gelesene Bytes.</param>
        internal void Nimm(double jetzt, long bytes, long ohneSollwert, bool bewegt)
        {
            HatVerglichen |= bytes > ohneSollwert;
            Dauer = Math.Max(Dauer, jetzt);

            _bytes += bytes;
            _zuletzt.Enqueue((Dauer, _bytes));
            while (Dauer - _zuletzt.Peek().Zeit > Mittelung)
                _zuletzt.Dequeue();

            var (beginn, vorher) = _zuletzt.Peek();
            Tempo = Dauer > beginn ? (_bytes - vorher) / 1024.0 / 1024.0 / (Dauer - beginn) : 0;

            if (bewegt && Dauer > Bewegt)
            {
                bool warten = Dauer - Bewegt >= WartenAb;
                Verteile(Bewegt, Dauer, warten ? 0 : bytes, warten ? 0 : ohneSollwert, warten);

                if (warten)
                {
                    Wartezeiten.Add((Bewegt, Dauer));
                    Gewartet += Dauer - Bewegt;
                }

                Bewegt = Dauer;
            }

            Geändert?.Invoke();
        }

        internal void MerkeÜbersprungen() => Übersprungen.Add(Dauer);

        /// <summary>
        /// MB/s je fertigem Fach, gemittelt über die letzten Sekunden. Einzelne Fächer
        /// schwanken schon deshalb, weil zwischen kleinen Dateien der Lesekopf wandert.
        /// Über Wartezeit hinweg wird nicht gemittelt, sonst stiege die Linie danach nur
        /// langsam wieder an.
        /// </summary>
        internal double[] Raten()
        {
            var raten = new double[Math.Min(_fächer.Count, (int)(Bewegt / Fachbreite))];
            int fenster = Math.Max(1, (int)Math.Round(Mittelung / Fachbreite));
            int beginn = 0;

            for (int i = 0; i < raten.Length; i++)
            {
                if (_fächer[i].Gewartet > Fachbreite / 2)
                {
                    beginn = i + 1;
                    continue;
                }

                int erstes = Math.Max(beginn, i - fenster + 1);
                double bytes = 0;
                for (int k = erstes; k <= i; k++)
                    bytes += _fächer[k].Bytes;

                raten[i] = bytes / 1024 / 1024 / ((i - erstes + 1) * Fachbreite);
            }

            return raten;
        }

        private void Verteile(double von, double bis, double bytes, double ohneSollwert, bool warten)
        {
            while (bis / Fachbreite >= Kapazität)
                LegeZusammen();

            int letztes = (int)(bis / Fachbreite);
            while (_fächer.Count <= letztes)
                _fächer.Add(default);

            for (int i = (int)(von / Fachbreite); i <= letztes; i++)
            {
                double dauer = Math.Min(bis, (i + 1) * Fachbreite) - Math.Max(von, i * Fachbreite);
                if (dauer <= 0)
                    continue;

                double anteil = dauer / (bis - von);
                var (bisher, ohne, gewartet) = _fächer[i];
                _fächer[i] = (bisher + bytes * anteil, ohne + ohneSollwert * anteil, gewartet + (warten ? dauer : 0));
            }
        }

        private void LegeZusammen()
        {
            if (_fächer.Count % 2 == 1)
                _fächer.Add(default);

            int hälfte = _fächer.Count / 2;
            for (int i = 0; i < hälfte; i++)
            {
                var (a, b) = (_fächer[2 * i], _fächer[2 * i + 1]);
                _fächer[i] = (a.Bytes + b.Bytes, a.OhneSollwert + b.OhneSollwert, a.Gewartet + b.Gewartet);
            }

            _fächer.RemoveRange(hälfte, _fächer.Count - hälfte);
            Fachbreite *= 2;
        }
    }

    /// <summary>
    /// Zeitleiste eines Laufs: das Lesetempo als Fläche unter einer Linie, gezeichnet wie im
    /// <see cref="LeserateGraph"/>, rote Flächen für Wartezeit. Grün ist das Lesetempo nur, wo
    /// eine Prüfsumme gebraucht wurde, sonst blau. Die ganze Dauer passt
    /// immer in die Breite. Die Maus zeigt Zeitpunkt und Rate an ihrer Stelle.
    /// </summary>
    public sealed class LeseZeitleiste : FrameworkElement
    {
        public static readonly DependencyProperty VerlaufProperty = DependencyProperty.Register(
            nameof(Verlauf), typeof(Leseverlauf), typeof(LeseZeitleiste),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, AufVerlaufGeändert));

        public Leseverlauf? Verlauf
        {
            get => (Leseverlauf?)GetValue(VerlaufProperty);
            set => SetValue(VerlaufProperty, value);
        }

        /// <summary>Schmalere Lücken zwischen zwei Wartezeiten wären nur Striche im Rot.</summary>
        private const int KleinsteLücke = 3;

        private Point? _maus;

        /// <summary>Platz unter dem Verlauf für die Zeiten und den Hinweis auf übersprungene Dateien.</summary>
        private const double Fuss = 34;

        private static readonly Brush Tinte = Fest(0x1F, 0x29, 0x37);
        private static readonly Brush Nebentinte = Fest(0x4B, 0x55, 0x63);
        private static readonly Brush Rot = Fest(0xD0, 0x00, 0x00);
        private static readonly Pen Achse = FesterStift(Nebentinte);
        private static readonly Pen Raster = FesterStift(Fest(0xE5, 0xE7, 0xEB));
        private static readonly Pen Linie = FesterStift(Fest(0x15, 0x80, 0x3D), 2);
        private static readonly Brush Füllung = Fest(0x16, 0xA3, 0x4A, 0.3);
        private static readonly Pen LinieOhne = FesterStift(Fest(0x1D, 0x4E, 0xD8), 2);
        private static readonly Brush FüllungOhne = Fest(0x1D, 0x4E, 0xD8, 0.3);
        private static readonly Typeface Schrift = new("Segoe UI");
        private static readonly Typeface SchriftHalbfett = new(
            new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

        private static readonly double[] Schritte =
            [1, 2, 5, 10, 30, 60, 120, 300, 600, 1800, 3600, 7200, 18000, 36000, 86400];

        private static Brush Fest(byte r, byte g, byte b, double deckkraft = 1)
        {
            var pinsel = new SolidColorBrush(Color.FromRgb(r, g, b)) { Opacity = deckkraft };
            pinsel.Freeze();
            return pinsel;
        }

        private static Pen FesterStift(Brush pinsel, double dicke = 1)
        {
            var stift = new Pen(pinsel, dicke) { LineJoin = PenLineJoin.Round };
            stift.Freeze();
            return stift;
        }

        private static void AufVerlaufGeändert(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var leiste = (LeseZeitleiste)d;

            if (e.OldValue is Leseverlauf alt)
                alt.Geändert -= leiste.InvalidateVisual;

            if (e.NewValue is Leseverlauf neu)
                neu.Geändert += leiste.InvalidateVisual;
        }

        /// <summary>„48 s“, „2:05 min“ oder „1:20 h“.</summary>
        internal static string Zeit(double sekunden)
        {
            var dauer = TimeSpan.FromSeconds(Math.Round(sekunden));

            return dauer.TotalSeconds < 60 ? $"{dauer.TotalSeconds:0} s"
                : dauer.TotalHours < 1 ? $"{dauer.Minutes}:{dauer.Seconds:00} min"
                : $"{(int)dauer.TotalHours}:{dauer.Minutes:00} h";
        }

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
            double unten = ActualHeight - Fuss;

            // Durchsichtiger Grund, damit die Maus überall trifft, nicht nur auf der Linie.
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, breite, ActualHeight));

            if (Verlauf is not { Dauer: > 0 } verlauf || unten < 20)
                return;

            var raten = verlauf.Raten();
            double höchste = 1;
            foreach (double rate in raten)
                höchste = Math.Max(höchste, rate);

            double stufe = LeserateGraph.RundeStufe(höchste * 1.15 / 3);
            double oben = Math.Ceiling(höchste * 1.15 / stufe) * stufe;

            // Die Beschriftungen stehen links in einem eigenen Streifen, so breit wie die längste.
            var stufen = new List<(double Y, FormattedText Text)>();
            double links = 0;
            for (double wert = stufe; wert < oben; wert += stufe)
            {
                var text = Text($"{wert.ToString(stufe < 1 ? "0.#" : "0")} MB/s", 12, Nebentinte, Schrift);
                stufen.Add((Math.Round(unten - wert / oben * unten) + 0.5, text));
                links = Math.Max(links, Math.Ceiling(text.Width) + 6);
            }

            if (breite - links < 40)
                return;

            foreach (var (y, text) in stufen)
            {
                dc.DrawLine(Raster, new Point(links, y), new Point(breite, y));
                dc.DrawText(text, new Point(0, Math.Clamp(y - text.Height / 2, 0, unten - text.Height)));
            }

            double jeSekunde = (breite - links) / verlauf.Dauer;
            ZeichneRaten(dc, verlauf, raten, links, jeSekunde, unten, oben);

            var flächen = Warteflächen(verlauf, links, breite, jeSekunde);
            foreach (var (von, bis, sekunden) in flächen)
            {
                dc.DrawRectangle(Rot, null, new Rect(von, 0, bis - von, unten));

                var text = Text($"wartet {Zeit(sekunden)}", 13, Brushes.White, SchriftHalbfett);
                if (text.Width + 8 <= bis - von)
                    dc.DrawText(text, new Point(von + (bis - von - text.Width) / 2, (unten - text.Height) / 2));
            }

            dc.DrawLine(Achse, new Point(links, unten + 0.5), new Point(breite, unten + 0.5));
            ZeichneZeiten(dc, verlauf, links, breite, unten);

            if (_maus is Point maus && maus.X >= links)
                ZeichneZeiger(dc, maus.X, verlauf, raten, flächen, links, breite, jeSekunde, unten);
        }

        private static void ZeichneRaten(
            DrawingContext dc, Leseverlauf verlauf, double[] raten,
            double links, double jeSekunde, double unten, double oben)
        {
            if (raten.Length == 0)
                return;

            double Y(int i) => unten - raten[i] / oben * unten;

            // Ein Fach steht für seine Mitte. Bis zum Rand gelten der erste und der letzte
            // Wert weiter: Das angefangene Fach wäre noch zu ungenau. Dauert gerade eine
            // Wartezeit an, endet die Linie dort, wo sie begann.
            double ende = verlauf.Dauer - verlauf.Bewegt >= Leseverlauf.WartenAb ? verlauf.Bewegt : verlauf.Dauer;
            var punkte = new List<Point>(raten.Length + 1);
            for (int i = 0; i < raten.Length; i++)
                punkte.Add(new Point(links + (i + 0.5) * verlauf.Fachbreite * jeSekunde, Y(i)));
            punkte.Add(new Point(links + ende * jeSekunde, Y(raten.Length - 1)));

            var anfang = new Point(links, Y(0));

            var fläche = new StreamGeometry();
            using (var zeichner = fläche.Open())
            {
                zeichner.BeginFigure(new Point(links, unten), isFilled: true, isClosed: true);
                zeichner.LineTo(anfang, isStroked: false, isSmoothJoin: false);
                zeichner.PolyLineTo(punkte, isStroked: false, isSmoothJoin: false);
                zeichner.LineTo(new Point(punkte[^1].X, unten), isStroked: false, isSmoothJoin: false);
            }
            fläche.Freeze();

            var linie = new StreamGeometry();
            using (var zeichner = linie.Open())
            {
                zeichner.BeginFigure(anfang, isFilled: false, isClosed: false);
                zeichner.PolyLineTo(punkte, isStroked: true, isSmoothJoin: true);
            }
            linie.Freeze();

            // Je Abschnitt gleicher Art dieselbe Form in anderer Farbe, beschnitten auf den Abschnitt.
            for (int i = 0; i < raten.Length;)
            {
                int beginn = i;
                bool ohne = verlauf.IstOhneSollwert(i);
                while (i < raten.Length && verlauf.IstOhneSollwert(i) == ohne)
                    i++;

                double von = links + beginn * verlauf.Fachbreite * jeSekunde;
                double bis = i == raten.Length ? punkte[^1].X : links + i * verlauf.Fachbreite * jeSekunde;

                dc.PushClip(new RectangleGeometry(new Rect(von, -2, Math.Max(0, bis - von), unten + 4)));
                dc.DrawGeometry(ohne ? FüllungOhne : Füllung, null, fläche);
                dc.DrawGeometry(null, ohne ? LinieOhne : Linie, linie);
                dc.Pop();
            }
        }

        /// <summary>
        /// Rote Flächen in Pixeln. Rot wird ein Pixel erst, wenn mehr als die Hälfte seiner
        /// Zeit gewartet wurde: In einem langen Lauf bekäme sonst jede kurze Pause einen
        /// Strich, und viele davon sähen aus wie dauerndes Warten.
        /// </summary>
        private static List<(double Von, double Bis, double Sekunden)> Warteflächen(
            Leseverlauf verlauf, double links, double breite, double jeSekunde)
        {
            var warten = new double[(int)Math.Ceiling(breite - links)];

            void Verteile(double von, double bis)
            {
                int letzter = Math.Min(warten.Length - 1, (int)(bis * jeSekunde));
                for (int i = (int)(von * jeSekunde); i <= letzter; i++)
                    warten[i] += Math.Max(0, Math.Min(bis, (i + 1) / jeSekunde) - Math.Max(von, i / jeSekunde));
            }

            foreach (var (von, bis) in verlauf.Wartezeiten)
                Verteile(von, bis);

            if (verlauf.Dauer - verlauf.Bewegt >= Leseverlauf.WartenAb)
                Verteile(verlauf.Bewegt, verlauf.Dauer);

            var flächen = new List<(double Von, double Bis, double Sekunden)>();
            for (int i = 0; i < warten.Length; i++)
            {
                if (warten[i] <= 0.5 / jeSekunde)
                    continue;

                int anfang = i;
                double sekunden = 0;
                while (i < warten.Length && warten[i] > 0.5 / jeSekunde)
                    sekunden += warten[i++];

                double von = links + anfang;
                double bis = Math.Min(breite, links + i);

                if (flächen.Count > 0 && von - flächen[^1].Bis < KleinsteLücke)
                    flächen[^1] = (flächen[^1].Von, bis, flächen[^1].Sekunden + sekunden);
                else
                    flächen.Add((von, bis, sekunden));
            }

            return flächen;
        }

        /// <summary>Senkrechter Strich an der Maus, daneben Rate oder Wartezeit und der Zeitpunkt.</summary>
        private void ZeichneZeiger(
            DrawingContext dc, double x, Leseverlauf verlauf, double[] raten,
            List<(double Von, double Bis, double Sekunden)> flächen,
            double links, double breite, double jeSekunde, double unten)
        {
            double zeit = Math.Min(verlauf.Dauer, (x - links) / jeSekunde);
            int rot = flächen.FindIndex(f => x >= f.Von && x < f.Bis);
            string inhalt;

            if (rot >= 0)
            {
                inhalt = $"wartet {Zeit(flächen[rot].Sekunden)} ab {Zeit((flächen[rot].Von - links) / jeSekunde)}";
            }
            else if (raten.Length > 0)
            {
                double rate = raten[Math.Min(raten.Length - 1, (int)(zeit / verlauf.Fachbreite))];
                inhalt = $"{rate.ToString(rate < 10 ? "0.#" : "0")} MB/s nach {Zeit(zeit)}";
                if (verlauf.IstOhneSollwert(Math.Min(raten.Length - 1, (int)(zeit / verlauf.Fachbreite))))
                    inhalt += ", ohne Prüfsumme";
            }
            else
            {
                return;
            }

            x = Math.Round(x) + 0.5;
            dc.DrawLine(Achse, new Point(x, 0), new Point(x, unten));

            // Rechts vom Strich, am rechten Rand links davon: Der Text darf nicht abreissen.
            var text = Text(inhalt, 12, Tinte, Schrift);
            double textLinks = x + 4 + text.Width <= breite ? x + 4 : x - 4 - text.Width;
            dc.DrawRectangle(Brushes.White, null, new Rect(textLinks - 2, 1, text.Width + 4, text.Height));
            dc.DrawText(text, new Point(textLinks, 1));
        }

        private void ZeichneZeiten(DrawingContext dc, Leseverlauf verlauf, double links, double breite, double unten)
        {
            double jeSekunde = (breite - links) / verlauf.Dauer;
            double schritt = Array.Find(Schritte, s => s * jeSekunde >= 90);
            if (schritt == 0)
                schritt = Schritte[^1];

            for (double t = 0; t <= verlauf.Dauer; t += schritt)
            {
                var text = Text(t == 0 ? "0" : Zeit(t), 12, Nebentinte, Schrift);
                double x = Math.Max(links, links + t * jeSekunde - text.Width / 2);
                if (x + text.Width <= breite)
                    dc.DrawText(text, new Point(x, unten + 2));
            }

            double frei = 0;
            foreach (double t in verlauf.Übersprungen)
            {
                double x = links + t * jeSekunde;
                dc.DrawLine(Achse, new Point(x, unten), new Point(x, unten + 5));

                var text = Text("übersprungen", 12, Tinte, Schrift);
                double textLinks = Math.Clamp(x - text.Width / 2, 0, Math.Max(0, breite - text.Width));
                if (textLinks < frei)
                    continue;

                dc.DrawText(text, new Point(textLinks, unten + 17));
                frei = textLinks + text.Width + 8;
            }
        }

        private FormattedText Text(string text, double grösse, Brush farbe, Typeface schrift)
            => new(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, schrift, grösse, farbe,
                   VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
}
