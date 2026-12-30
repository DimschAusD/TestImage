using CommunityToolkit.Mvvm.Input;
using TestImage.Ansichten;

namespace TestImage
{
    public partial class AufgabeViewModel
    {
        /// <summary>
        /// Öffnet das Prüfsummen-Fenster mit dem Dubletten-Ordner. Ein Handy-Ordner wird nicht
        /// übernommen: Dahinter steht nur die Kopie auf dem PC, geprüft würde also nicht das Handy.
        /// </summary>
        [RelayCommand]
        private void CommandExecutePrüfsummenÖffnen()
            => PrüfsummenFenster.Zeige(IstDublettenOrdnerHandy ? null : OrdnerOderLeer(DublettenOrdner));
    }
}
