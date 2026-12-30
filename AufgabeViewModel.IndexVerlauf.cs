using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TestImage.Ansichten;
using TestImage.Bildersuche;

namespace TestImage
{
    /// <summary>
    /// Verlauf der Indexier-Geschwindigkeit in Bildern je Sekunde, einer je Schritt:
    /// CLIP-Index, Körperhaltungen, Wasserzeichen (UGR_IndexVerlauf unter PGB_IndexFortschritt).
    ///
    /// Eigene Skala je Schritt, weil die Schritte sehr verschieden schnell laufen — auf
    /// einer gemeinsamen Skala läge der langsame Haltungs-Verlauf flach am Boden. Die
    /// Titel nummerieren die Schritte und zeigen, welcher gerade läuft: PGB_IndexFortschritt
    /// beginnt mit jedem Schritt, beim Ordnerbaum sogar mit jedem Ordner, wieder bei null.
    ///
    /// Beim Ordnerbaum läuft ein Verlauf über alle Ordner eines Durchgangs. Ein Einbruch
    /// zeigt so einen schweren Ordner, statt dass mit jedem Ordner ein neuer Graph beginnt.
    /// </summary>
    public partial class AufgabeViewModel
    {
        public IndexVerlaufSchritt IndexVerlaufClip { get; } = new("Indexieren");

        public IndexVerlaufSchritt IndexVerlaufHaltung { get; } = new("Körperhaltungen");

        public IndexVerlaufSchritt IndexVerlaufWasserzeichen { get; } = new("Wasserzeichen");

        /// <summary>Zum laufenden oder letzten Indexieren gehört ein Verlauf; zeigt BTN_IndexVerlauf.</summary>
        [ObservableProperty]
        public partial bool IsIndexVerlaufVorhanden { get; set; }

        /// <summary>UGR_IndexVerlauf ist aufgeklappt.</summary>
        [ObservableProperty]
        public partial bool IsIndexVerlaufSichtbar { get; set; }

        /// <summary>War der Verlauf schon vor dem Lauf von Hand aufgeklappt?</summary>
        private bool _indexVerlaufWarOffen;

        private IndexVerlaufSchritt[] IndexVerlaufSchritte =>
            [IndexVerlaufClip, IndexVerlaufHaltung, IndexVerlaufWasserzeichen];

        /// <summary>
        /// Klappt den Verlauf auf und stellt die Schritte des Laufs bereit; sie warten, bis
        /// sie dran sind. Ob es Körperhaltungen gibt, zeigt sich erst nach dem Laden der
        /// Modelle — bis dahin steht der Schritt da, sonst <see cref="IndexSchrittEntfällt"/>.
        /// </summary>
        private void BeginneIndexVerlauf(bool mitWasserzeichen)
        {
            _indexVerlaufWarOffen = IsIndexVerlaufSichtbar;

            IndexVerlaufClip.Vorsehen();
            IndexVerlaufHaltung.Vorsehen();
            if (mitWasserzeichen)
                IndexVerlaufWasserzeichen.Vorsehen();
            else
                IndexVerlaufWasserzeichen.Entfallen();

            NummeriereIndexVerlauf();
            IsIndexVerlaufVorhanden = true;
            IsIndexVerlaufSichtbar = true;
        }

        private void IndexSchrittEntfällt(IndexVerlaufSchritt schritt)
        {
            schritt.Entfallen();
            NummeriereIndexVerlauf();
        }

        /// <summary>Durchzählen nur, wenn es mehr als einen Schritt gibt — allein gibt es nichts zu unterscheiden.</summary>
        private void NummeriereIndexVerlauf()
        {
            var vorhanden = IndexVerlaufSchritte.Where(s => s.IsVorhanden).ToList();
            for (int i = 0; i < vorhanden.Count; i++)
                vorhanden[i].Nummer = vorhanden.Count > 1 ? i + 1 : 0;
        }

        /// <summary>
        /// Schliesst jeden noch offenen Schritt ab und klappt den Verlauf wieder zu, damit die
        /// Trefferliste den Platz zurückbekommt — ausser er war schon vorher offen.
        /// BTN_IndexVerlauf holt ihn zurück.
        /// </summary>
        private void BeendeIndexVerlauf(bool abgebrochen)
        {
            if (!IsIndexVerlaufVorhanden)
                return;

            foreach (var schritt in IndexVerlaufSchritte)
                schritt.Beende(abgebrochen);

            if (!_indexVerlaufWarOffen)
                IsIndexVerlaufSichtbar = false;
        }

        [RelayCommand]
        private void CommandExecuteIndexVerlaufToggle() => IsIndexVerlaufSichtbar = !IsIndexVerlaufSichtbar;
    }

    /// <summary>
    /// Ein Schritt des Indexierens mit eigener Rate in Bildern je Sekunde, gemessen im festen
    /// Takt über die letzten Sekunden wie beim Löschen (AufgabeViewModel.Loeschrate.cs): Hängt
    /// ein Bild, kommt keine Meldung, und die Linie muss trotzdem fallen.
    ///
    /// Daneben <see cref="Mass"/>, die Grösse der Bilder aus demselben Zeitfenster: Ein
    /// Einbruch der Linie steht so genau über den Bildern, die ihn verursacht haben.
    /// </summary>
    public sealed partial class IndexVerlaufSchritt : ObservableObject
    {
        /// <summary>RTMPose braucht für ein Bild mit mehreren Figuren leicht eine Sekunde.</summary>
        private static readonly TimeSpan Fenster = TimeSpan.FromSeconds(3);

        private enum Zustand { Wartet, Läuft, Fertig, Abgebrochen }

        private readonly Queue<(TimeSpan Zeit, int Anzahl, BildmassSammler.Summe Masse)> _proben = new();
        private readonly Stopwatch _uhr = new();
        private readonly DispatcherTimer _takt;
        private Zustand _zustand;

        /// <summary>Fertige Bilder aus abgeschlossenen Abschnitten (Ordnern).</summary>
        private int _basis;

        /// <summary>Fertige Bilder im laufenden Abschnitt.</summary>
        private int _abschnitt;

        private int Anzahl => _basis + _abschnitt;

        public IndexVerlaufSchritt(string name)
        {
            Name = name;
            Titel = name;
            _takt = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _takt.Tick += (_, _) => Messen();
        }

        public string Name { get; }

        /// <summary>
        /// Nimmt die Bildmasse des laufenden Schritts auf; geht an den Dienst, der rechnet. Je
        /// Lauf ein neuer, damit ein Nachzügler des vorigen Laufs nicht hineinzählt.
        /// </summary>
        public BildmassSammler Sammler { get; private set; } = new();

        /// <summary>Gehört zum laufenden oder letzten Lauf.</summary>
        [ObservableProperty]
        public partial bool IsVorhanden { get; set; }

        /// <summary>Läuft gerade; treibt den Graphen.</summary>
        [ObservableProperty]
        public partial bool IsAktiv { get; set; }

        /// <summary>Kommt erst noch; der Titel steht dann grau.</summary>
        [ObservableProperty]
        public partial bool IsWartend { get; set; }

        [ObservableProperty]
        public partial double Rate { get; set; }

        /// <summary>Schnitt der Bilder aus dem Zeitfenster von <see cref="Rate"/>; null, wenn keines geladen wurde.</summary>
        [ObservableProperty]
        public partial Bildmass? Mass { get; set; }

        [ObservableProperty]
        public partial string Titel { get; set; }

        [ObservableProperty]
        public partial string LeerHinweis { get; set; } = "Noch nicht dran";

        /// <summary>Platz in der Reihe; 0 ohne Nummer.</summary>
        [ObservableProperty]
        public partial int Nummer { get; set; }

        partial void OnNummerChanged(int value) => TitelNachführen();

        public void Vorsehen()
        {
            _takt.Stop();
            _uhr.Reset();
            _basis = 0;
            _abschnitt = 0;
            _zustand = Zustand.Wartet;
            Rate = 0;
            LeerHinweis = "Noch nicht dran";
            IsAktiv = false;
            IsWartend = true;
            IsVorhanden = true;
            TitelNachführen();
        }

        public void Entfallen()
        {
            _takt.Stop();
            IsAktiv = false;
            IsWartend = false;
            IsVorhanden = false;
        }

        public void Starte()
        {
            if (!IsVorhanden)
                return;

            _basis = 0;
            _abschnitt = 0;
            _proben.Clear();
            _proben.Enqueue((TimeSpan.Zero, 0, default));
            Sammler = new BildmassSammler();
            _zustand = Zustand.Läuft;
            Rate = 0;
            Mass = null;
            IsWartend = false;
            IsAktiv = true;
            TitelNachführen();

            _uhr.Restart();
            _takt.Start();
        }

        /// <summary>Fertige Bilder im laufenden Abschnitt, wie der Fortschritt sie meldet.</summary>
        public void Stand(int fertig)
        {
            if (_zustand == Zustand.Läuft)
                _abschnitt = fertig;
        }

        /// <summary>Ein neuer Ordner beginnt; seine Meldungen zählen wieder ab null.</summary>
        public void NächsterAbschnitt()
        {
            _basis += _abschnitt;
            _abschnitt = 0;
        }

        /// <summary>Der Schritt war vorgesehen, aber es gab nichts zu rechnen.</summary>
        public void NichtsZuTun()
        {
            if (!IsVorhanden)
                return;

            _zustand = Zustand.Fertig;
            IsWartend = false;
            IsAktiv = false;
            LeerHinweis = "Es fehlte nichts";
            TitelNachführen();
        }

        /// <summary>Schliesst einen laufenden Schritt ab; ein wartender bleibt unbegonnen stehen.</summary>
        public void Beende(bool abgebrochen)
        {
            if (!IsVorhanden)
                return;

            if (_zustand == Zustand.Wartet)
            {
                IsWartend = false;
                LeerHinweis = "Der Lauf endete vorher";
                Titel = $"{Kopf} – nicht begonnen";
                return;
            }

            if (_zustand != Zustand.Läuft)
                return;

            _takt.Stop();
            _uhr.Stop();
            _zustand = abgebrochen ? Zustand.Abgebrochen : Zustand.Fertig;

            LeerHinweis = Anzahl > 0
                ? "Zu kurz für einen Verlauf"
                : abgebrochen
                    ? "Abgebrochen, bevor ein Bild fertig war"
                    : "Es war nichts zu rechnen";

            IsAktiv = false;
            TitelNachführen();
        }

        private void Messen()
        {
            var jetzt = _uhr.Elapsed;
            int anzahl = Anzahl;
            var masse = Sammler.Stand;
            _proben.Enqueue((jetzt, anzahl, masse));

            while (_proben.Count > 2 && jetzt - _proben.Peek().Zeit > Fenster)
                _proben.Dequeue();

            var (zeit, alt, alteMasse) = _proben.Peek();
            double sekunden = (jetzt - zeit).TotalSeconds;
            Rate = sekunden > 0 ? (anzahl - alt) / sekunden : 0;

            double bilder = masse.Bilder - alteMasse.Bilder;
            Mass = bilder > 0
                ? new Bildmass(
                    (masse.Pixel - alteMasse.Pixel) / bilder / 1_000_000,
                    (masse.Bytes - alteMasse.Bytes) / bilder / (1024 * 1024),
                    (masse.Figuren - alteMasse.Figuren) / bilder)
                : null;

            TitelNachführen();
        }

        private string Kopf => Nummer > 0 ? $"{Nummer} · {Name}" : Name;

        private void TitelNachführen()
        {
            Titel = _zustand switch
            {
                Zustand.Wartet => $"{Kopf} – wartet",
                Zustand.Läuft => _uhr.Elapsed.TotalSeconds < 1
                    ? $"{Kopf} – läuft"
                    : $"{Kopf} – läuft, {Anzahl} Bilder, {RateText(Rate)}",
                _ when Anzahl == 0 => _zustand == Zustand.Abgebrochen
                    ? $"{Kopf} – abgebrochen"
                    : $"{Kopf} – nichts zu tun",
                _ => $"{Kopf} – {(_zustand == Zustand.Abgebrochen ? "abgebrochen nach " : "")}{Anzahl} Bilder in {DauerText(_uhr.Elapsed)}{Schnitt()}",
            };
        }

        /// <summary>„, im Schnitt 3,1 Bilder/s"; leer unter einer Sekunde.</summary>
        private string Schnitt()
        {
            double sekunden = _uhr.Elapsed.TotalSeconds;
            return sekunden < 1 ? string.Empty : $", im Schnitt {RateText(Anzahl / sekunden)}";
        }

        private static string DauerText(TimeSpan dauer)
            => dauer.TotalMinutes >= 1
                ? $"{(int)dauer.TotalMinutes}:{dauer.Seconds:00} min"
                : $"{dauer.TotalSeconds:0} s";

        private static string RateText(double rate)
            => $"{rate.ToString(rate < 10 ? "0.#" : "0")} Bilder/s";
    }
}
