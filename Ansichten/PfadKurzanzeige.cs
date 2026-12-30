using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace TestImage.Ansichten
{
    /// <summary>
    /// Liegt über einem Pfadfeld und zeigt einen zu langen Pfad in der Mitte gekürzt:
    /// „D:\…\Urlaub\Handy". Laufwerk und Zielordner bleiben stehen; ein TextBox allein
    /// zeigt den Anfang und schneidet gerade den Zielordner ab.
    ///
    /// Nur Anzeige: Der Text des Feldes bleibt der volle Pfad. Passt er hinein oder hat
    /// das Feld den Fokus, zeichnet dieses Element nichts. Klicks gehen hindurch.
    ///
    /// Schrift, Farben und Abstände kommen aus dem Feld. Es muss dieselbe Fläche belegen,
    /// also gleiche Zelle und gleicher Margin.
    /// </summary>
    public sealed class PfadKurzanzeige : FrameworkElement
    {
        /// <summary>Einzug, den TextBox zusätzlich zu Rand und Padding vor den Text setzt.</summary>
        private const double TextBoxEinzug = 2;

        public PfadKurzanzeige()
        {
            IsHitTestVisible = false;
            ClipToBounds = true;
        }

        public static readonly DependencyProperty FeldProperty = DependencyProperty.Register(
            nameof(Feld), typeof(TextBox), typeof(PfadKurzanzeige),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, FeldGeändert));

        /// <summary>Das Pfadfeld darunter.</summary>
        public TextBox? Feld
        {
            get => (TextBox?)GetValue(FeldProperty);
            set => SetValue(FeldProperty, value);
        }

        private static void FeldGeändert(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var anzeige = (PfadKurzanzeige)d;

            if (e.OldValue is TextBox alt)
            {
                alt.TextChanged -= anzeige.TextGeändert;
                alt.GotFocus -= anzeige.FokusGeändert;
                alt.LostFocus -= anzeige.FokusGeändert;
            }

            if (e.NewValue is TextBox neu)
            {
                neu.TextChanged += anzeige.TextGeändert;
                neu.GotFocus += anzeige.FokusGeändert;
                neu.LostFocus += anzeige.FokusGeändert;
            }
        }

        private void TextGeändert(object sender, TextChangedEventArgs e) => InvalidateVisual();

        private void FokusGeändert(object sender, RoutedEventArgs e) => InvalidateVisual();

        protected override void OnRender(DrawingContext dc)
        {
            // IsFocused, nicht IsKeyboardFocused: Das Kontextmenü des Feldes nimmt die
            // Tastatur an sich, und der gekürzte Pfad verdeckte dann die Markierung.
            if (Feld is not { IsFocused: false } feld || string.IsNullOrWhiteSpace(feld.Text))
                return;

            var rand = feld.BorderThickness;
            double links = rand.Left + feld.Padding.Left + TextBoxEinzug;
            double platz = ActualWidth - links - rand.Right - feld.Padding.Right - TextBoxEinzug;

            if (platz < 20 || Text(feld, feld.Text).WidthIncludingTrailingWhitespace <= platz)
                return;

            var text = Gekürzt(feld, platz);

            // Deckt den Text des Feldes zu; der Rand bleibt frei, damit Hover sichtbar ist.
            dc.DrawRectangle(feld.Background, null, new Rect(
                rand.Left, rand.Top,
                Math.Max(0, ActualWidth - rand.Left - rand.Right),
                Math.Max(0, ActualHeight - rand.Top - rand.Bottom)));
            dc.DrawText(text, new Point(links, (ActualHeight - text.Height) / 2));
        }

        /// <summary>
        /// Wurzel und so viele der letzten Ordner, wie hineinpassen. Reicht es nicht einmal
        /// für den letzten, fällt die Wurzel weg, und zuletzt wird sein Name gekürzt.
        /// </summary>
        private FormattedText Gekürzt(TextBox feld, double platz)
        {
            string pfad = feld.Text.Trim().TrimEnd('\\');
            string wurzel = Wurzel(pfad);
            string[] teile = pfad[wurzel.Length..].Split('\\', StringSplitOptions.RemoveEmptyEntries);

            for (int ab = 1; ab < teile.Length; ab++)
            {
                var versuch = Text(feld, $"{wurzel}…\\{string.Join('\\', teile[ab..])}");
                if (versuch.Width <= platz)
                    return versuch;
            }

            var rest = Text(feld, teile.Length > 1 ? "…\\" + teile[^1] : pfad);
            rest.MaxTextWidth = platz;
            rest.MaxLineCount = 1;
            rest.Trimming = TextTrimming.CharacterEllipsis;
            return rest;
        }

        /// <summary>„D:\" oder „\\Server\Freigabe\"; leer, wenn der Text nicht so beginnt.</summary>
        private static string Wurzel(string pfad)
        {
            if (pfad.StartsWith(@"\\", StringComparison.Ordinal))
            {
                int server = pfad.IndexOf('\\', 2);
                int freigabe = server < 0 ? -1 : pfad.IndexOf('\\', server + 1);
                return freigabe < 0 ? string.Empty : pfad[..(freigabe + 1)];
            }

            return pfad.Length >= 3 && pfad[1] == ':' && pfad[2] == '\\' ? pfad[..3] : string.Empty;
        }

        private FormattedText Text(TextBox feld, string inhalt) => new(
            inhalt, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(feld.FontFamily, feld.FontStyle, feld.FontWeight, feld.FontStretch),
            feld.FontSize, feld.Foreground, null,
            TextOptions.GetTextFormattingMode(feld), VisualTreeHelper.GetDpi(this).PixelsPerDip);
    }
}
