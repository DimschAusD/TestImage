using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TestImage
{
    /// <summary>
    /// Löschrate in Dateien je Sekunde, für den Verlauf GRF_DublettenLoeschRate und die
    /// Statuszeile. Gilt für beide Löschwege: Papierkorb und Handy.
    ///
    /// Gemessen wird im festen Takt über die letzten Sekunden, nicht bei jeder Datei:
    /// Bleibt eine Datei hängen, käme sonst kein neuer Wert, und der Verlauf liefe auf der
    /// alten Höhe weiter, obwohl gerade nichts gelöscht wird.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>
        /// Zeitfenster der laufenden Rate. Auf dem Handy dauert eine Datei leicht eine
        /// Sekunde — ein kürzeres Fenster spränge dort zwischen null und eins.
        /// </summary>
        private static readonly TimeSpan LöschFenster = TimeSpan.FromSeconds(3);

        private const string LöschTitel = "Löschen";

        private readonly Queue<(TimeSpan Zeit, int Anzahl)> _löschProben = new();
        private readonly Stopwatch _löschStoppuhr = new();
        private DispatcherTimer? _löschTakt;
        private int _löschAnzahl;

        /// <summary>War der Verlauf schon vor dem Löschlauf von Hand aufgeklappt?</summary>
        private bool _verlaufWarOffen;

        /// <summary>Es wird gerade gelöscht; treibt den Verlauf.</summary>
        [ObservableProperty]
        public partial bool IsDublettenLoeschenAktiv { get; set; }

        /// <summary>Zum laufenden oder letzten Löschlauf gehört ein Verlauf.</summary>
        [ObservableProperty]
        public partial bool IsLoeschVerlaufVorhanden { get; set; }

        /// <summary>Laufende Löschrate in Dateien je Sekunde. Übersprungene zählen nicht.</summary>
        [ObservableProperty]
        public partial double DublettenLoeschRate { get; set; }

        /// <summary>Überschrift des Löschverlaufs; nach dem Lauf mit Anzahl, Dauer und Mittelwert.</summary>
        [ObservableProperty]
        public partial string LoeschVerlaufTitel { get; set; } = LöschTitel;

        /// <summary>Satz an der Stelle des Verlaufs, wenn der Lauf keinen ergab.</summary>
        [ObservableProperty]
        public partial string LoeschVerlaufLeerHinweis { get; set; } = KeinVerlauf;

        /// <summary>
        /// Klappt den Verlauf auf und beginnt zu messen. Die Verläufe der Suche bleiben
        /// daneben stehen; anders als bei der Suche bleibt auch BTN_LeserateVerlauf da.
        /// </summary>
        private void BeginneLöschVerlauf()
        {
            _löschAnzahl = 0;
            _löschProben.Clear();
            _löschProben.Enqueue((TimeSpan.Zero, 0));
            _verlaufWarOffen = IsDublettenLeserateSichtbar;

            DublettenLoeschRate = 0;
            LoeschVerlaufTitel = LöschTitel;
            LoeschVerlaufLeerHinweis = KeinVerlauf;
            IsLoeschVerlaufVorhanden = true;
            IsDublettenLeserateVorhanden = true;
            IsDublettenLeserateSichtbar = true;
            IsDublettenLoeschenAktiv = true;

            if (_löschTakt is null)
            {
                _löschTakt = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                _löschTakt.Tick += (_, _) => MissLöschRate();
            }

            _löschStoppuhr.Restart();
            _löschTakt.Start();
        }

        private void MissLöschRate()
        {
            var jetzt = _löschStoppuhr.Elapsed;
            _löschProben.Enqueue((jetzt, _löschAnzahl));

            while (_löschProben.Count > 2 && jetzt - _löschProben.Peek().Zeit > LöschFenster)
                _löschProben.Dequeue();

            var (zeit, anzahl) = _löschProben.Peek();
            double sekunden = (jetzt - zeit).TotalSeconds;
            DublettenLoeschRate = sekunden > 0 ? (_löschAnzahl - anzahl) / sekunden : 0;
        }

        /// <summary>
        /// Beendet die Messung und klappt den Verlauf wieder zu, damit die Trefferliste
        /// ihren Platz zurückbekommt — ausser er war schon vorher offen. Ohne begonnenen
        /// Verlauf (Handy nicht erreichbar) geschieht nichts.
        /// </summary>
        private void BeendeLöschVerlauf()
        {
            if (!IsDublettenLoeschenAktiv)
                return;

            _löschTakt?.Stop();
            _löschStoppuhr.Stop();

            var dauer = _löschStoppuhr.Elapsed;
            string schnitt = LöschSchnitt();

            LoeschVerlaufLeerHinweis = _löschAnzahl == 0
                ? "Kein Verlauf – es wurde nichts gelöscht"
                : "Das Löschen war zu kurz für einen Verlauf";

            if (schnitt.Length > 0)
            {
                string zeit = dauer.TotalMinutes >= 1
                    ? $"{(int)dauer.TotalMinutes}:{dauer.Seconds:00} min"
                    : $"{dauer.TotalSeconds:0} s";
                LoeschVerlaufTitel = $"{LöschTitel} – {_löschAnzahl} Dateien in {zeit}, {schnitt}";
            }

            IsDublettenLoeschenAktiv = false;

            if (!_verlaufWarOffen)
                IsDublettenLeserateSichtbar = false;
        }

        /// <summary>„ – 14 Dateien/s" für die laufende Statuszeile; in der ersten Sekunde leer.</summary>
        private string LöschRateZusatz()
            => _löschStoppuhr.Elapsed.TotalSeconds < 1
                ? string.Empty
                : $" – {LöschRateText(DublettenLoeschRate)}";

        /// <summary>Mittelwert des Laufs; leer, wenn er unter einer Sekunde blieb oder nichts gelöscht wurde.</summary>
        private string LöschSchnitt()
        {
            double sekunden = _löschStoppuhr.Elapsed.TotalSeconds;
            return _löschAnzahl == 0 || sekunden < 1
                ? string.Empty
                : $"im Schnitt {LöschRateText(_löschAnzahl / sekunden)}";
        }

        /// <summary>Anhang an die Schlussmeldung, leer ohne Mittelwert.</summary>
        private string LöschSchnittZusatz()
        {
            string schnitt = LöschSchnitt();
            return schnitt.Length == 0 ? string.Empty : $" Tempo: {schnitt}.";
        }

        private static string LöschRateText(double rate)
            => $"{rate.ToString(rate < 10 ? "0.#" : "0")} Dateien/s";
    }
}
