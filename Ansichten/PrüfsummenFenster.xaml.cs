using System.ComponentModel;
using System.Windows;
using System.Windows.Input;

namespace TestImage.Ansichten
{
    /// <summary>
    /// Fenster zum Anlegen und Prüfen von Prüfsummenlisten. Hier steht nur Fensterkram,
    /// alles andere im <see cref="PrüfsummenViewModel"/>.
    /// </summary>
    public partial class PrüfsummenFenster : Window
    {
        private static PrüfsummenFenster? _offen;

        private readonly PrüfsummenViewModel _modell;

        private PrüfsummenFenster(PrüfsummenViewModel modell)
        {
            InitializeComponent();
            DataContext = _modell = modell;
        }

        /// <summary>
        /// Öffnet das Fenster oder holt das offene nach vorn. Nur eines, damit nicht zwei
        /// Läufe dieselbe Platte gleichzeitig lesen.
        /// </summary>
        /// <param name="ordner">Vorgeschlagener Ordner; ein schon eingetragener bleibt stehen.</param>
        internal static void Zeige(string? ordner)
        {
            if (_offen is { } fenster)
            {
                if (fenster.WindowState == WindowState.Minimized)
                    fenster.WindowState = WindowState.Normal;

                fenster.Activate();
                return;
            }

            _offen = new PrüfsummenFenster(new PrüfsummenViewModel { Ordner = ordner ?? string.Empty })
            {
                Owner = Application.Current?.MainWindow
            };
            _offen.Show();
        }

        /// <summary>Esc schliesst, aber nicht mitten in einem Lauf: Der kann Stunden alt sein.</summary>
        private void Fenster_TasteGedrueckt(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape && !_modell.IsEineAufgabeLäuft)
            {
                e.Handled = true;
                Close();
            }
        }

        protected override void OnClosing(CancelEventArgs e)
        {
            base.OnClosing(e);

            if (e.Cancel)
                return;

            _modell.BrichAb();
            _offen = null;
        }
    }
}
