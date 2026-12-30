using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TestImage.Bildersuche;

namespace TestImage
{
    /// <summary>
    /// Zweite Darstellung der Trefferliste: die Übersicht. Die Löschliste bleibt, wie
    /// sie ist — beim stumpfen Ordnervergleich schaut man ein, zwei Zeilen an und
    /// löscht. Die Übersicht dient der anderen Frage: Was von einer Serie liegt schon
    /// hier, was fehlt noch?
    ///
    /// Sie wird erst beim Umschalten gebaut. Wer nur löscht, zahlt dafür nichts.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>True = Übersicht gewählt, false = Löschliste.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IstDublettenLöschliste))]
        [NotifyPropertyChangedFor(nameof(ZeigeDublettenÜbersicht))]
        [NotifyPropertyChangedFor(nameof(ZeigeÜbersichtsLeiste))]
        public partial bool IstDublettenÜbersicht { get; set; }

        /// <summary>Gegenstück für den zweiten Knopf des Umschalters.</summary>
        public bool IstDublettenLöschliste
        {
            get => !IstDublettenÜbersicht;
            set => IstDublettenÜbersicht = !value;
        }

        /// <summary>
        /// True, sobald ein Suchlauf die Grundlage geliefert hat. Die reine Auflistung
        /// nach dem Einlesen hat nichts verglichen — dort gibt es keine Übersicht, und
        /// der Umschalter ist ausgeblendet.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ZeigeDublettenÜbersicht))]
        [NotifyPropertyChangedFor(nameof(ZeigeÜbersichtsLeiste))]
        public partial bool DublettenÜbersichtVerfügbar { get; set; }

        /// <summary>
        /// Was tatsächlich zu sehen ist. Die Wahl bleibt über Suchläufe hinweg stehen;
        /// ohne Grundlage fällt die Ansicht trotzdem auf die Löschliste zurück, statt
        /// eine leere Fläche zu zeigen, deren Umschalter verschwunden ist.
        /// </summary>
        public bool ZeigeDublettenÜbersicht => IstDublettenÜbersicht && DublettenÜbersichtVerfügbar;

        /// <summary>Gruppierte Zeilen für LBX_DublettenÜbersicht; null, solange nicht gebaut.</summary>
        [ObservableProperty]
        public partial ICollectionView? DublettenÜbersichtsAnsicht { get; set; }

        /// <summary>
        /// Bestandsordner, dessen Leiste über der Liste steht (STP_ÜbersichtLegende):
        /// der Ordner der markierten Zeile, ohne Auswahl der erste. Eine Leiste je
        /// Gruppenkopf war zu schmal für Serien mit tausenden Dateien.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ZeigeÜbersichtsLeiste))]
        public partial ÜbersichtsGruppe? LeistenGruppe { get; set; }

        /// <summary>Markierte Zeile in LBX_DublettenÜbersicht; wählt die Leiste.</summary>
        [ObservableProperty]
        public partial ÜbersichtsZeile? AusgewählteÜbersichtsZeile { get; set; }

        /// <summary>Legende und Leiste über der Liste — nur mit einem Bestandsordner, sonst gibt es nichts zu zeigen.</summary>
        public bool ZeigeÜbersichtsLeiste => ZeigeDublettenÜbersicht && LeistenGruppe is not null;

        /// <summary>Zeilen ohne Gegenstück haben keine Leiste; dann bleibt die bisherige stehen.</summary>
        partial void OnAusgewählteÜbersichtsZeileChanged(ÜbersichtsZeile? value)
        {
            if (value?.Gruppe is { IstBestandsordner: true } gruppe)
                LeistenGruppe = gruppe;
        }

        /// <summary>Beide Seiten des letzten Suchlaufs — die Lücken stehen nicht in den Treffern.</summary>
        private sealed record Vergleichsbestand(
            IReadOnlyList<string> Kandidaten,
            IReadOnlyList<string> Referenzen,
            IReadOnlyCollection<string> NichtLesbar);

        private Vergleichsbestand? _vergleichsbestand;

        private List<ÜbersichtsGruppe> _übersichtsGruppen = new();

        partial void OnIstDublettenÜbersichtChanged(bool value)
        {
            if (value)
                BaueÜbersichtBeiBedarf();
        }

        /// <summary>
        /// Neue Treffer, neue Grundlage: Eine gebaute Übersicht gehört zum vorigen Stand
        /// und wird verworfen. Ist sie gerade gewählt, entsteht sie gleich neu.
        /// </summary>
        private void SetzeVergleichsbestand(Vergleichsbestand? bestand)
        {
            _vergleichsbestand = bestand;
            _übersichtsGruppen = new();
            DublettenÜbersichtsAnsicht = null;
            AusgewählteÜbersichtsZeile = null;
            LeistenGruppe = null;

            DublettenÜbersichtVerfügbar = bestand is not null
                                          && (ByteDublettenTreffer.Count > 0 || bestand.Kandidaten.Count > 0);

            if (IstDublettenÜbersicht)
                BaueÜbersichtBeiBedarf();
        }

        private void BaueÜbersichtBeiBedarf()
        {
            if (DublettenÜbersichtsAnsicht is not null || _vergleichsbestand is not { } bestand)
                return;

            _übersichtsGruppen = DublettenÜbersicht.Erstelle(

                // Anderer Inhalt ist kein Gegenstück: Diese Dateien zählen hier als fehlend.
                ByteDublettenTreffer.Where(t => !t.IstInhaltAbweichend).ToList(),
                bestand.Kandidaten,
                bestand.Referenzen,
                bestand.NichtLesbar,
                new NaturalStringComparer());

            DublettenÜbersichtsAnsicht = DublettenÜbersicht.AlsAnsicht(_übersichtsGruppen);
            LeistenGruppe = _übersichtsGruppen.FirstOrDefault(g => g.IstBestandsordner);
        }

        /// <summary>Nach einem Löschlauf: „6 von 12 hier" zählt neu, die Liste bleibt stehen.</summary>
        private void AktualisiereÜbersichtsZähler()
        {
            foreach (var gruppe in _übersichtsGruppen)
                gruppe.AktualisiereUntertitel();
        }

        /// <summary>
        /// Zeigt die Datei der Zeile im Explorer — bei „fehlt hier" die im Bestand, sonst
        /// die auf der Löschseite.
        /// </summary>
        [RelayCommand]
        private void CommandExecuteÜbersichtImExplorerZeigen(ÜbersichtsZeile? zeile)
        {
            if (zeile is null || !File.Exists(zeile.Pfad))
                return;

            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{zeile.Pfad}\"")
            {
                UseShellExecute = true
            });
        }
    }
}
