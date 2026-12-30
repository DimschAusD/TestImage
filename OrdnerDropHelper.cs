using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;

namespace TestImage
{
    /// <summary>
    /// Macht ein beliebiges Element zur Ablagefläche für einen Ordner: Zieht man eine
    /// Datei darauf, wird deren Ordner ermittelt und an <see cref="CommandProperty"/>
    /// übergeben; zieht man einen Ordner darauf, wird dieser direkt genommen.
    ///
    /// Absichtlich getrennt von <see cref="FileDragDropHelper"/>: Der ruft
    /// <c>IFileDragDropTarget.OnFileDrop</c> auf und lädt damit die ganze Bildliste neu.
    /// Hier soll nur ein Pfad gesetzt werden.
    /// </summary>
    public static class OrdnerDropHelper
    {
        /// <summary>Command, das den ermittelten Ordnerpfad als Parameter erhält.</summary>
        public static readonly DependencyProperty CommandProperty =
            DependencyProperty.RegisterAttached(
                "Command",
                typeof(ICommand),
                typeof(OrdnerDropHelper),
                new PropertyMetadata(null, AufCommandGeaendert));

        public static ICommand? GetCommand(DependencyObject d) => (ICommand?)d.GetValue(CommandProperty);

        public static void SetCommand(DependencyObject d, ICommand? wert) => d.SetValue(CommandProperty, wert);

        /// <summary>
        /// True, solange ein gültiger Ordner über dem Element schwebt. Für Style-Trigger
        /// gedacht, damit die Ablagefläche sichtbar reagiert.
        /// </summary>
        private static readonly DependencyPropertyKey IstZielAktivKey =
            DependencyProperty.RegisterAttachedReadOnly(
                "IstZielAktiv",
                typeof(bool),
                typeof(OrdnerDropHelper),
                new PropertyMetadata(false));

        public static readonly DependencyProperty IstZielAktivProperty = IstZielAktivKey.DependencyProperty;

        public static bool GetIstZielAktiv(DependencyObject d) => (bool)d.GetValue(IstZielAktivProperty);

        private static void SetzeZielAktiv(DependencyObject d, bool wert) =>
            d.SetValue(IstZielAktivKey, wert);

        private static void AufCommandGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement element)
                return;

            // Alte Anmeldungen lösen, damit ein erneutes Setzen nicht doppelt registriert.
            element.PreviewDragEnter -= BeimZiehenUeber;
            element.PreviewDragOver -= BeimZiehenUeber;
            element.PreviewDragLeave -= BeimVerlassen;
            element.PreviewDrop -= BeimAblegen;

            if (e.NewValue is null)
            {
                element.AllowDrop = false;
                return;
            }

            // Preview: Ein Textfeld in der Fläche käme sonst zuerst an die Reihe und
            // lehnte Dateien ab — mitten in der Ablagezeile bliebe ein totes Stück.
            element.AllowDrop = true;
            element.PreviewDragEnter += BeimZiehenUeber;
            element.PreviewDragOver += BeimZiehenUeber;
            element.PreviewDragLeave += BeimVerlassen;
            element.PreviewDrop += BeimAblegen;
        }

        private static void BeimZiehenUeber(object sender, DragEventArgs e)
        {
            // DragOver feuert laufend; gemeldet wird nur, was spürbar hängt.
            var mess = System.Diagnostics.Stopwatch.StartNew();
            bool passt = HoleOrdnerGemerkt(e) != null;
            if (mess.ElapsedMilliseconds >= 20)
                System.Diagnostics.Debug.WriteLine($"[Dubletten-Drop] Ordner prüfen beim Ziehen (UI-Faden): {mess.ElapsedMilliseconds} ms");

            e.Effects = passt ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;

            if (sender is DependencyObject d)
                SetzeZielAktiv(d, passt);
        }

        private static void BeimVerlassen(object sender, DragEventArgs e)
        {
            if (sender is DependencyObject d)
                SetzeZielAktiv(d, false);

            // Nicht das Datenobjekt eines abgebrochenen Zugs festhalten.
            _geprüfteDaten = null;
            _geprüfterOrdner = null;
        }

        private static void BeimAblegen(object sender, DragEventArgs e)
        {
            if (sender is not DependencyObject d)
                return;

            SetzeZielAktiv(d, false);
            e.Handled = true;

            string? ordner = HoleOrdnerGemerkt(e);
            _geprüfteDaten = null;
            _geprüfterOrdner = null;

            if (ordner is null)
                return;

            var command = GetCommand(d);
            var mess = System.Diagnostics.Stopwatch.StartNew();
            if (command?.CanExecute(ordner) == true)
                command.Execute(ordner);
            System.Diagnostics.Debug.WriteLine($"[Dubletten-Drop] Ablegen bis zum ersten await (UI-Faden): {mess.ElapsedMilliseconds} ms");
        }

        #region Zug über einer grösseren Fläche

        /// <summary>
        /// Meldet, dass ein Ordner über der Fläche schwebt: Parameter <c>true</c>, sobald er
        /// sie erreicht, <c>false</c>, wenn er sie verlassen hat, abgebrochen oder abgelegt
        /// wurde. Damit kann eine Ansicht eingeklappte Ablagezeilen rechtzeitig zeigen.
        ///
        /// Die Fläche selbst nimmt nichts an — abgelegt wird nur auf Elementen mit
        /// <see cref="CommandProperty"/> darin.
        /// </summary>
        public static readonly DependencyProperty ZugCommandProperty =
            DependencyProperty.RegisterAttached(
                "ZugCommand",
                typeof(ICommand),
                typeof(OrdnerDropHelper),
                new PropertyMetadata(null, AufZugCommandGeaendert));

        public static ICommand? GetZugCommand(DependencyObject d) => (ICommand?)d.GetValue(ZugCommandProperty);

        public static void SetZugCommand(DependencyObject d, ICommand? wert) => d.SetValue(ZugCommandProperty, wert);

        /// <summary>Fläche, über der gerade ein Ordner schwebt. Es gibt immer nur einen Zug.</summary>
        private static UIElement? _zugFläche;

        private static DispatcherTimer? _zugWächter;

        /// <summary>Wie oft der Wächter den Zug hintereinander nicht mehr gesehen hat.</summary>
        private static int _zugVermisst;

        private static void AufZugCommandGeaendert(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not UIElement element)
                return;

            element.PreviewDragEnter -= BeimZugÜberFläche;
            element.DragEnter -= BeimZugNebenZiel;
            element.DragOver -= BeimZugNebenZiel;

            if (e.NewValue is null)
            {
                element.AllowDrop = false;
                return;
            }

            element.AllowDrop = true;
            element.PreviewDragEnter += BeimZugÜberFläche;
            element.DragEnter += BeimZugNebenZiel;
            element.DragOver += BeimZugNebenZiel;
        }

        private static void BeimZugÜberFläche(object sender, DragEventArgs e)
        {
            if (_zugFläche is not null || sender is not UIElement fläche)
                return;

            if (HoleOrdnerGemerkt(e) is null || GetZugCommand(fläche) is not { } command || !command.CanExecute(true))
                return;

            _zugFläche = fläche;
            _zugVermisst = 0;

            if (_zugWächter is null)
            {
                _zugWächter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                _zugWächter.Tick += (_, _) => PrüfeZug();
            }

            _zugWächter.Start();
            command.Execute(true);
        }

        /// <summary>Neben den Ablagezeilen: Verbotszeichen statt eines Zeigers, der eine Ablage verspricht.</summary>
        private static void BeimZugNebenZiel(object sender, DragEventArgs e)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
        }

        /// <summary>
        /// Stellt das Ende des Zugs an Maustaste und Zeigerposition fest. DragLeave taugt
        /// dafür nicht: Es feuert auch bei jedem Wechsel zwischen zwei Elementen innerhalb
        /// der Fläche, und über Elementen mit AllowDrop="False" bleiben die Ereignisse aus.
        ///
        /// Erst der zweite Blick ohne Zug zählt. Zwischen dem Loslassen der Taste und dem
        /// Drop liegt ein Augenblick, in dem die Ablagezeile noch dastehen muss.
        /// </summary>
        private static void PrüfeZug()
        {
            if (_zugFläche is not { } fläche)
            {
                _zugWächter?.Stop();
                return;
            }

            if (IstMaustasteGedrückt() && IstZeigerÜber(fläche))
            {
                _zugVermisst = 0;
                return;
            }

            if (++_zugVermisst < 2)
                return;

            _zugWächter?.Stop();
            _zugFläche = null;
            _geprüfteDaten = null;
            _geprüfterOrdner = null;

            if (GetZugCommand(fläche) is { } command && command.CanExecute(false))
                command.Execute(false);
        }

        private static bool IstZeigerÜber(UIElement fläche)
        {
            if (!fläche.IsVisible || PresentationSource.FromVisual(fläche) is null || !GetCursorPos(out var zeiger))
                return false;

            Point punkt = fläche.PointFromScreen(new Point(zeiger.X, zeiger.Y));
            return new Rect(fläche.RenderSize).Contains(punkt);
        }

        /// <summary>
        /// Über Windows statt <see cref="Mouse"/>: Der Zug gehört dem Explorer, WPF bekommt
        /// währenddessen keine Mausereignisse. Rechts zählt mit, damit lässt sich auch ziehen.
        /// </summary>
        internal static bool IstMaustasteGedrückt()
            => GetAsyncKeyState(VK_LBUTTON) < 0 || GetAsyncKeyState(VK_RBUTTON) < 0;

        private const int VK_LBUTTON = 0x01;
        private const int VK_RBUTTON = 0x02;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X;
            public int Y;
        }

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetCursorPos(out POINT punkt);

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int taste);

        #endregion

        /// <summary>Daten des laufenden Zugs und der Ordner, der dafür ermittelt wurde.</summary>
        private static IDataObject? _geprüfteDaten;
        private static string? _geprüfterOrdner;

        /// <summary>
        /// <see cref="HoleOrdner"/> einmal je Zug statt bei jedem DragOver: Das feuert
        /// laufend, und jedes Mal stand ein Directory.Exists/File.Exists im UI-Faden —
        /// auf einer schlafenden Platte stockte schon das Ziehen. Das Ergebnis ändert
        /// sich während eines Zugs nicht; WPF reicht für einen Zug dasselbe Datenobjekt
        /// durch. Wäre es doch ein neues, wird eben neu geprüft.
        /// </summary>
        private static string? HoleOrdnerGemerkt(DragEventArgs e)
        {
            if (!ReferenceEquals(e.Data, _geprüfteDaten))
            {
                _geprüfteDaten = e.Data;
                _geprüfterOrdner = HoleOrdner(e);
            }

            return _geprüfterOrdner;
        }

        /// <summary>
        /// Ordner aus den gezogenen Daten bestimmen: bei einem Verzeichnis dieses selbst,
        /// bei einer Datei deren Verzeichnis. Null, wenn nichts Brauchbares dabei ist.
        /// </summary>
        private static string? HoleOrdner(DragEventArgs e)
        {
            try
            {
                if (!e.Data.GetDataPresent(DataFormats.FileDrop))
                    return null;

                if (e.Data.GetData(DataFormats.FileDrop) is not string[] pfade || pfade.Length == 0)
                    return null;

                string erster = pfade[0];

                if (Directory.Exists(erster))
                    return erster;

                if (File.Exists(erster))
                {
                    string? ordner = Path.GetDirectoryName(erster);
                    return string.IsNullOrEmpty(ordner) ? null : ordner;
                }

                return null;
            }
            catch
            {
                return null;
            }
        }
    }
}
