using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Schnell-Liste: zeigt alle Bilder als Kachel-Raster, das zeilenweise
    /// virtualisiert wird (nur sichtbare Zeilen werden erzeugt). Ein Klick auf eine
    /// Kachel springt zum Bild und schließt das Popup (über den Command im ViewModel).
    /// Das aktuell gewählte Bild wird markiert und sichtbar gescrollt.
    /// </summary>
    public partial class BildListePanel : UserControl
    {
        public BildListePanel()
        {
            InitializeComponent();
        }

        private void LBX_BildListe_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            ScrolleZurAuswahl();
        }

        private void UserControl_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue is true)
                ScrolleZurAuswahl();
        }

        private bool _meldungSteht;

        /// <summary>
        /// Meldet dem ViewModel die Kacheln der sichtbaren Zeilen, damit die Ladeschleife
        /// sie vorzieht. Beim Ziehen der Bildlaufleiste kommen Dutzende Ereignisse; gemeldet
        /// wird einmal, wenn der Faden Luft hat — dann mit der Stelle, an der man steht.
        /// </summary>
        private void LBX_BildListe_ScrollChanged(object sender, ScrollChangedEventArgs e)
        {
            if (_meldungSteht) return;
            _meldungSteht = true;

            Dispatcher.BeginInvoke(DispatcherPriority.Background, new System.Action(() =>
            {
                _meldungSteht = false;
                if (DataContext is not AufgabeViewModel vm) return;

                // ContainerFromIndex liefert bei virtualisierten Listen nur für erzeugte
                // Zeilen einen Behälter — das sind die sichtbaren samt kleinem Vorlauf.
                var erzeuger = LBX_BildListe.ItemContainerGenerator;
                var sichtbar = new List<BildListeItem>();
                for (int i = 0; i < LBX_BildListe.Items.Count; i++)
                {
                    if (erzeuger.ContainerFromIndex(i) is not null
                        && LBX_BildListe.Items[i] is IReadOnlyList<BildListeItem> zeile)
                    {
                        sichtbar.AddRange(zeile);
                    }
                }

                vm.BildListeSichtbareMelden(sichtbar);
            }));
        }

        /// <summary>Holt die Zeile mit dem gewählten Bild nach dem Layout in den sichtbaren Bereich.</summary>
        private void ScrolleZurAuswahl()
        {
            if (LBX_BildListe.SelectedItem == null) return;

            Dispatcher.BeginInvoke(DispatcherPriority.Background, new System.Action(() =>
            {
                if (LBX_BildListe.SelectedItem != null)
                    LBX_BildListe.ScrollIntoView(LBX_BildListe.SelectedItem);
            }));
        }
    }
}
