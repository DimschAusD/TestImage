using System;
using System.IO;
using System.Windows;
using System.Windows.Input;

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
            element.DragEnter -= BeimZiehenUeber;
            element.DragOver -= BeimZiehenUeber;
            element.DragLeave -= BeimVerlassen;
            element.Drop -= BeimAblegen;

            if (e.NewValue is null)
            {
                element.AllowDrop = false;
                return;
            }

            element.AllowDrop = true;
            element.DragEnter += BeimZiehenUeber;
            element.DragOver += BeimZiehenUeber;
            element.DragLeave += BeimVerlassen;
            element.Drop += BeimAblegen;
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

        /// <summary>Daten des laufenden Zugs und der Ordner, der dafür ermittelt wurde.</summary>
        private static IDataObject? _geprüfteDaten;
        private static string? _geprüfterOrdner;

        /// <summary>
        /// <see cref="HoleOrdner"/> einmal je Zug statt bei jedem DragOver: Das feuert
        /// laufend, und jedes Mal stand ein Directory.Exists/File.Exists im UI-Faden —
        /// auf einer schlafenden Platte stockte schon das Ziehen. Das Ergebnis ändert
        /// sich während eines Zugs nicht; WPF reicht für einen Zug dasselbe Datenobjekt
        /// durch. Wäre es doch ein neues, wird eben neu geprüft wie bisher.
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
