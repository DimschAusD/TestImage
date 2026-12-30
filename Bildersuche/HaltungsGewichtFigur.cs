using System;
using System.Linq;
using System.Windows;
using System.Windows.Media;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Strichfigur neben den Gewichtsreglern von „Ähnliche Form“: zeigt, wie viel Spielraum
    /// jedes Glied beim Haltungsvergleich hat.
    ///
    /// Gezeichnet wird die Vergleichsfigur der letzten Suche (<see cref="Figur"/>), so wie
    /// sie im Bild steht; ohne sie eine sitzende Figur wie das Zeichen auf BTN_AehnlicheForm.
    /// Um Rumpf, Arme und Unterschenkel liegt ein blasser Keil vom Gelenk aus: Abweichungen
    /// innerhalb des Keils kosten wenig. Die halbe Keilbreite ist umgekehrt
    /// proportional zum Gewicht — doppeltes Gewicht, halber Spielraum —, bei 0 % gedeckelt
    /// (<see cref="Spielraum"/>). Das ist ein Sinnbild der Gewichtung, kein gemessener
    /// Winkel: <see cref="Haltung.Aehnlichkeit(Haltung, Haltung, HaltungsGewichte)"/> wertet
    /// Klassen und Richtungen, keine festen Toleranzen.
    ///
    /// Hüften und Knie sind gefüllte Punkte: Die Körperhaltung (steht, sitzt, kniet …) zählt
    /// immer und hat keinen Regler. Bei Perspektive 0 % liegt ein blasses Spiegelbild
    /// dahinter, denn dann zählt die gespiegelte Figur als dieselbe Haltung.
    /// </summary>
    public sealed class HaltungsGewichtFigur : FrameworkElement
    {
        // ── Eigenschaften ───────────────────────────────────────────────────────

        public static readonly DependencyProperty FigurProperty = Eigenschaft(nameof(Figur), typeof(Haltung), null);
        public static readonly DependencyProperty RumpfProperty = Eigenschaft(nameof(Rumpf), typeof(double), 100.0);
        public static readonly DependencyProperty ArmeProperty = Eigenschaft(nameof(Arme), typeof(double), 20.0);
        public static readonly DependencyProperty BeineProperty = Eigenschaft(nameof(Beine), typeof(double), 180.0);
        public static readonly DependencyProperty PerspektiveProperty = Eigenschaft(nameof(Perspektive), typeof(double), 0.0);
        public static readonly DependencyProperty RumpfHervorProperty = Eigenschaft(nameof(RumpfHervor), typeof(bool), false);
        public static readonly DependencyProperty ArmeHervorProperty = Eigenschaft(nameof(ArmeHervor), typeof(bool), false);
        public static readonly DependencyProperty BeineHervorProperty = Eigenschaft(nameof(BeineHervor), typeof(bool), false);
        public static readonly DependencyProperty PerspektiveHervorProperty = Eigenschaft(nameof(PerspektiveHervor), typeof(bool), false);

        private static DependencyProperty Eigenschaft(string name, Type typ, object? standard)
            => DependencyProperty.Register(name, typ, typeof(HaltungsGewichtFigur),
                new FrameworkPropertyMetadata(standard, FrameworkPropertyMetadataOptions.AffectsRender));

        /// <summary>Die Vergleichsfigur; null = sitzende Ersatzfigur.</summary>
        public Haltung? Figur { get => (Haltung?)GetValue(FigurProperty); set => SetValue(FigurProperty, value); }

        /// <summary>Gewichte in Prozent wie an den Reglern (0…200). Die Vorgaben sind die Standardwerte.</summary>
        public double Rumpf { get => (double)GetValue(RumpfProperty); set => SetValue(RumpfProperty, value); }
        public double Arme { get => (double)GetValue(ArmeProperty); set => SetValue(ArmeProperty, value); }
        public double Beine { get => (double)GetValue(BeineProperty); set => SetValue(BeineProperty, value); }
        public double Perspektive { get => (double)GetValue(PerspektiveProperty); set => SetValue(PerspektiveProperty, value); }

        /// <summary>Hebt das Glied hervor, dessen Regler unter dem Mauszeiger liegt.</summary>
        public bool RumpfHervor { get => (bool)GetValue(RumpfHervorProperty); set => SetValue(RumpfHervorProperty, value); }
        public bool ArmeHervor { get => (bool)GetValue(ArmeHervorProperty); set => SetValue(ArmeHervorProperty, value); }
        public bool BeineHervor { get => (bool)GetValue(BeineHervorProperty); set => SetValue(BeineHervorProperty, value); }
        public bool PerspektiveHervor { get => (bool)GetValue(PerspektiveHervorProperty); set => SetValue(PerspektiveHervorProperty, value); }

        // ── Spielraum ───────────────────────────────────────────────────────────

        /// <summary>
        /// Halbe Keilbreite in Grad: <paramref name="bei100"/> bei 100 %, umgekehrt
        /// proportional zum Gewicht, höchstens <paramref name="hoechstens"/> (bei 0 %).
        /// </summary>
        internal static double Spielraum(double prozent, double bei100, double hoechstens)
            => prozent <= 0 ? hoechstens : Math.Min(hoechstens, bei100 * 100 / prozent);

        // Bei 100 %: der Rumpf am engsten (Ansicht und Oberkörper sind ein Grundzug der
        // Haltung), die Arme am weitesten (ihre Lage zählt nur in groben Klassen).
        private const double RumpfBei100 = 20, RumpfHoechstens = 45;
        private const double ArmeBei100 = 30, ArmeHoechstens = 90;
        private const double BeineBei100 = 25, BeineHoechstens = 70;

        /// <summary>Unter dieser halben Breite (Grad) wird kein Keil mehr gezeichnet.</summary>
        private const double KeinFaecherUnter = 2;

        // ── Zeichnen ────────────────────────────────────────────────────────────

        private static readonly Brush Strich = Gefroren(Color.FromRgb(0x2B, 0x2B, 0x2B));
        private static readonly Brush StrichHervor = Gefroren(Color.FromRgb(0x0F, 0x6E, 0x56));
        private static readonly Brush Schatten = Gefroren(Color.FromRgb(0x1D, 0x9E, 0x75));

        private static Brush Gefroren(Color farbe)
        {
            var b = new SolidColorBrush(farbe);
            b.Freeze();
            return b;
        }

        /// <summary>
        /// Sitzende Figur im Profil, Blick nach rechts — die Form des Zeichens auf
        /// BTN_AehnlicheForm. COCO-Reihenfolge; linke und rechte Seite leicht versetzt.
        /// </summary>
        private static readonly Point[] Sitzfigur =
        {
            new(7.6, 2.6),                                  // 0 Nase
            new(7.6, 2.6), new(7.6, 2.6), new(7.6, 2.6), new(7.6, 2.6), // Augen, Ohren (ungenutzt)
            new(6.0, 4.8), new(6.3, 4.8),                   // Schultern
            new(7.8, 7.4), new(8.1, 7.5),                   // Ellbogen
            new(10.0, 8.4), new(10.3, 8.5),                 // Handgelenke
            new(6.0, 10.0), new(6.3, 10.0),                 // Hüften
            new(11.0, 10.0), new(11.3, 9.8),                // Knie
            new(11.0, 15.0), new(11.3, 15.0),               // Knöchel
        };

        protected override void OnRender(DrawingContext dc)
        {
            double w = ActualWidth, h = ActualHeight;
            if (w < 8 || h < 8)
                return;

            var (punkte, sichtbar) = Punkte(Figur);

            // Ohne beide Schultern gibt es nichts, woran die Glieder hängen. Fehlen nur die
            // Hüften (Brustbild), steht der Oberkörper ohne Rumpflinie und Rumpf-Keil da.
            if (!Sichtbar(sichtbar, 5, 6))
                (punkte, sichtbar) = Punkte(null);
            bool hatHuefte = Sichtbar(sichtbar, 11, 12);

            Point schulter = Mitte(punkte[5], punkte[6]);
            Point huefte = Mitte(punkte[11], punkte[12]);
            double rumpfLaenge = Math.Max(hatHuefte ? Abstand(schulter, huefte) : Abstand(punkte[5], punkte[6]) * 1.5, 1e-6);
            var (kopfMitte, kopfRadius) = Kopfkreis(punkte, sichtbar, rumpfLaenge);
            bool kopf = sichtbar[0];

            // Einpassen: Rahmen um alle gesehenen Punkte samt Kopf, mittig, Seitenverhältnis bleibt.
            double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
            for (int k = 0; k < 17; k++)
            {
                if (!sichtbar[k] || k is >= 1 and <= 4)   // Augen und Ohren werden nicht gezeichnet
                    continue;
                Point p = k == 0 ? kopfMitte : punkte[k];
                double r = k == 0 ? kopfRadius : 0;
                minX = Math.Min(minX, p.X - r);
                maxX = Math.Max(maxX, p.X + r);
                minY = Math.Min(minY, p.Y - r);
                maxY = Math.Max(maxY, p.Y + r);
            }

            const double rand = 6;
            double massstab = Math.Min((w - 2 * rand) / Math.Max(maxX - minX, 1e-6), (h - 2 * rand) / Math.Max(maxY - minY, 1e-6));
            double versatzX = (w - (maxX - minX) * massstab) / 2 - minX * massstab;
            double versatzY = (h - (maxY - minY) * massstab) / 2 - minY * massstab;
            for (int k = 0; k < 17; k++)
                punkte[k] = new Point(punkte[k].X * massstab + versatzX, punkte[k].Y * massstab + versatzY);
            schulter = Mitte(punkte[5], punkte[6]);
            huefte = Mitte(punkte[11], punkte[12]);
            kopfMitte = new Point(kopfMitte.X * massstab + versatzX, kopfMitte.Y * massstab + versatzY);
            kopfRadius *= massstab;
            double mitteX = w / 2;

            dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h)));

            // Spiegelbild: bei 0 % deutlich, ab 100 % verschwunden.
            double spiegel = Math.Clamp(1 - Perspektive / 100, 0, 1) * (PerspektiveHervor ? 0.55 : 0.3);
            if (spiegel > 0.01)
            {
                var gespiegelt = new Point[17];
                for (int k = 0; k < 17; k++)
                    gespiegelt[k] = new Point(2 * mitteX - punkte[k].X, punkte[k].Y);
                dc.PushOpacity(spiegel);
                ZeichneFigur(dc, gespiegelt, sichtbar, hatHuefte, kopf, new Point(2 * mitteX - kopfMitte.X, kopfMitte.Y), kopfRadius, Stift(Schatten, 1.2), Stift(Schatten, 1.2), Stift(Schatten, 1.2), Mittellinie(Schatten));
                dc.Pop();
            }

            // Spielraum-Keile: vom Gelenk aus, so lang wie das Glied, ±halbe Keilbreite.
            // Je Gliedgruppe eine Deckkraft-Ebene: Überlagern sich die Keile beider Arme,
            // wird die Fläche nicht doppelt dunkel. Die hervorgehobene Gruppe kommt zuletzt.
            static Geometry? Keil(Point gelenk, Point spitze, double halb)
            {
                if (halb < KeinFaecherUnter)
                    return null;
                double radius = Abstand(gelenk, spitze);
                var geometrie = new StreamGeometry();
                using (var g = geometrie.Open())
                {
                    g.BeginFigure(gelenk, isFilled: true, isClosed: true);
                    g.LineTo(Drehe(spitze, gelenk, -halb), isStroked: false, isSmoothJoin: false);
                    g.ArcTo(Drehe(spitze, gelenk, halb), new Size(radius, radius), 0, halb > 90,
                        SweepDirection.Clockwise, isStroked: false, isSmoothJoin: false);
                }
                geometrie.Freeze();
                return geometrie;
            }

            var rumpfKeile = new GeometryGroup { FillRule = FillRule.Nonzero };
            if (hatHuefte && Keil(huefte, schulter, Spielraum(Rumpf, RumpfBei100, RumpfHoechstens)) is { } rumpfKeil)
                rumpfKeile.Children.Add(rumpfKeil);

            var armKeile = new GeometryGroup { FillRule = FillRule.Nonzero };
            double armWinkel = Spielraum(Arme, ArmeBei100, ArmeHoechstens);
            foreach (var (sch, ell, hand) in new[] { (5, 7, 9), (6, 8, 10) })
                if (sichtbar[sch] && sichtbar[ell] && Keil(punkte[sch], sichtbar[hand] ? punkte[hand] : punkte[ell], armWinkel) is { } armKeil)
                    armKeile.Children.Add(armKeil);

            var beinKeile = new GeometryGroup { FillRule = FillRule.Nonzero };
            double beinWinkel = Spielraum(Beine, BeineBei100, BeineHoechstens);
            foreach (var (knie, knoechel) in new[] { (13, 15), (14, 16) })
                if (sichtbar[knie] && sichtbar[knoechel] && Keil(punkte[knie], punkte[knoechel], beinWinkel) is { } beinKeil)
                    beinKeile.Children.Add(beinKeil);

            var gruppen = new[] { (rumpfKeile, RumpfHervor), (armKeile, ArmeHervor), (beinKeile, BeineHervor) };
            foreach (var (keile, hervor) in gruppen.OrderBy(g => g.Item2))
            {
                if (keile.Children.Count == 0)
                    continue;
                dc.PushOpacity(hervor ? 0.5 : 0.2);
                dc.DrawGeometry(Schatten, null, keile);
                dc.Pop();
            }

            // Die Figur selbst: Strichstärke nach Gewicht.
            ZeichneFigur(dc, punkte, sichtbar, hatHuefte, kopf, kopfMitte, kopfRadius,
                Stift(RumpfHervor ? StrichHervor : Strich, Dicke(Rumpf) + (RumpfHervor ? 0.6 : 0)),
                Stift(ArmeHervor ? StrichHervor : Strich, Dicke(Arme) + (ArmeHervor ? 0.6 : 0)),
                Stift(BeineHervor ? StrichHervor : Strich, Dicke(Beine) + (BeineHervor ? 0.6 : 0)),
                Mittellinie(RumpfHervor ? StrichHervor : Strich));

            // Körperhaltung: fest, ohne Regler.
            foreach (int k in new[] { 11, 12, 13, 14 })
                if (sichtbar[k])
                    dc.DrawEllipse(Strich, null, punkte[k], 2.2, 2.2);

            dc.Pop();
        }

        /// <summary>
        /// Rumpf als Viereck wie im RTMPose-Skelett von „Haltung zeigen“ (Schultern, Hüften,
        /// beide Flanken), alle vier Seiten mit dem Rumpf-Gewicht: Aus Schulter- und
        /// Hüftbreite misst der Vergleich die Blickrichtung. Darin gestrichelt die Strecke
        /// Hüftmitte → Schultermitte, deren Richtung verglichen wird. Kopf als Kreis
        /// (<see cref="Kopfkreis"/>), dazu Arme und Beine.
        /// </summary>
        private static void ZeichneFigur(DrawingContext dc, Point[] p, bool[] s, bool hatHuefte, bool kopf, Point kopfMitte, double kopfRadius,
            Pen rumpf, Pen arme, Pen beine, Pen mittellinie)
        {
            dc.DrawLine(rumpf, p[5], p[6]);
            if (hatHuefte)
            {
                dc.DrawLine(mittellinie, Mitte(p[11], p[12]), Mitte(p[5], p[6]));
                dc.DrawLine(rumpf, p[11], p[12]);
                dc.DrawLine(rumpf, p[5], p[11]);
                dc.DrawLine(rumpf, p[6], p[12]);
            }
            if (kopf)
                dc.DrawEllipse(null, rumpf, kopfMitte, kopfRadius, kopfRadius);

            foreach (var (a, b) in new[] { (5, 7), (7, 9), (6, 8), (8, 10) })
                if (s[a] && s[b])
                    dc.DrawLine(arme, p[a], p[b]);

            foreach (var (a, b) in new[] { (11, 13), (13, 15), (12, 14), (14, 16) })
                if (s[a] && s[b])
                    dc.DrawLine(beine, p[a], p[b]);
        }

        /// <summary>Kopfradius in Rumpflängen, wenn die Ohren fehlen — und zugleich der kleinste.</summary>
        private const double KopfMindestens = 0.2;

        /// <summary>Grösster Kopfradius, bezogen auf Rumpf oder Schulterbreite (das Längere). Fängt falsch gesetzte Ohren ab.</summary>
        private const double KopfHoechstens = 0.6;

        /// <summary>
        /// Mitte und Radius des Kopfes aus Nase und Ohren. Ein fester Anteil der Rumpflänge
        /// reicht nicht: Von oben oder nah aufgenommen ist der Kopf gross und der Rumpf
        /// verkürzt.
        ///
        /// Von vorn misst der Abstand der Ohren die Kopfbreite, von der Seite fallen die Ohren
        /// zusammen, und der Weg vom Ohr zur Nase misst die Tiefe. Der grössere der beiden
        /// Werte gilt. Beide werden zu klein, wenn der Kopf geneigt oder abgewandt ist, darum
        /// die Untergrenze <see cref="KopfMindestens"/>.
        ///
        /// Die Mitte liegt nahe bei den Ohren, nicht auf der Nase: Im Profil sässe der Kreis
        /// sonst vor dem Gesicht.
        /// </summary>
        private static (Point Mitte, double Radius) Kopfkreis(Point[] p, bool[] s, double rumpfLaenge)
        {
            double mindestens = rumpfLaenge * KopfMindestens;
            bool links = s[3], rechts = s[4];
            if (!s[0] || (!links && !rechts))
                return (p[0], mindestens);

            Point ohren = links && rechts ? Mitte(p[3], p[4]) : links ? p[3] : p[4];
            double radius = Math.Max(links ? Abstand(p[0], p[3]) : 0, rechts ? Abstand(p[0], p[4]) : 0) * 0.85;
            if (links && rechts)
                radius = Math.Max(radius, Abstand(p[3], p[4]) * 0.6);

            double hoechstens = Math.Max(rumpfLaenge, Abstand(p[5], p[6])) * KopfHoechstens;
            return (ohren + (p[0] - ohren) * 0.25, Math.Clamp(radius, mindestens, hoechstens));
        }

        /// <summary>Strichstärke zum Gewicht: 1 px bei 0 %, 3,4 px bei 200 %.</summary>
        private static double Dicke(double prozent) => 1.0 + 2.4 * Math.Clamp(prozent, 0, 200) / 200;

        private static Pen Mittellinie(Brush farbe)
        {
            var p = new Pen(farbe, 1.0) { DashStyle = new DashStyle(new double[] { 2, 2 }, 0) };
            p.Freeze();
            return p;
        }

        private static Pen Stift(Brush farbe, double dicke)
        {
            var p = new Pen(farbe, dicke) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
            p.Freeze();
            return p;
        }

        /// <summary>Körperpunkte der Figur (bezogen auf die längere Bildseite) und ob sie gesehen sind; ohne Figur die Sitzfigur.</summary>
        private static (Point[] Punkte, bool[] Sichtbar) Punkte(Haltung? figur)
        {
            var punkte = new Point[17];
            var sichtbar = new bool[17];
            for (int k = 0; k < 17; k++)
            {
                if (figur is null)
                {
                    punkte[k] = Sitzfigur[k];
                    sichtbar[k] = k == 0 || k >= 5;
                }
                else
                {
                    var (x, y, sicherheit) = figur.Koerperpunkt(k);
                    punkte[k] = new Point(x, y);
                    sichtbar[k] = sicherheit >= HaltungsService.PunktSichtbar;
                }
            }

            return (punkte, sichtbar);
        }

        private static bool Sichtbar(bool[] s, params int[] k) => Array.TrueForAll(k, i => s[i]);

        private static Point Mitte(Point a, Point b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

        private static double Abstand(Point a, Point b) => (a - b).Length;

        /// <summary>Dreht <paramref name="p"/> um <paramref name="um"/> (Grad, im Uhrzeigersinn auf dem Bildschirm).</summary>
        private static Point Drehe(Point p, Point um, double grad)
        {
            double t = grad * Math.PI / 180, c = Math.Cos(t), s = Math.Sin(t);
            double x = p.X - um.X, y = p.Y - um.Y;
            return new Point(um.X + x * c - y * s, um.Y + x * s + y * c);
        }
    }
}
