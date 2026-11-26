using System;
using System.IO;
using System.Windows;
using System.Windows.Threading;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Überwacht einen Ordner darauf, ob seine CLIP-Indexdatei auftaucht oder
    /// verschwindet.
    ///
    /// Ohne ihn bliebe ein von Hand gelöschter Index unbemerkt: „Schema-ähnlich" bliebe
    /// verfügbar und liefe ins Leere, und im Ordnerverzeichnis stünde der Ordner weiter
    /// als vorhanden.
    ///
    /// Bewusst nur auf **diese eine Datei**. Ein Wächter über die Bilddateien würde auch
    /// jede Verschiebung melden, die die Anwendung selbst auslöst — bei „alle ins
    /// kein_Fav" wären das hunderte Meldungen, und sie arbeitete gegen sich selbst.
    ///
    /// <b>Nur solange die Anwendung vorn ist.</b> Der FileSystemWatcher hält einen offenen
    /// Handle auf den Ordner. Löschte man im Explorer einen Ordner zwei Ebenen darüber,
    /// verlangte Windows Administratorrechte: Löschen in den Papierkorb heisst
    /// Verschieben, und NTFS verweigert das Verschieben eines Ordners, unter dem noch ein
    /// Handle offen ist („Zugriff verweigert"). Den Bildordner selbst lässt es verschieben
    /// — deshalb ging es Ebene für Ebene von unten. Am 25.10.2026 mit Directory.Move
    /// nachgestellt: mit offenem Wächter verweigert, ohne verschoben. Jetzt schliesst er beim
    /// Wechsel in eine andere Anwendung und öffnet beim Zurückkommen wieder; was sich in
    /// der Zwischenzeit an der Indexdatei getan hat, verrät der Vergleich mit ihrem Stand
    /// beim Wegschalten.
    /// </summary>
    internal sealed class IndexDateiWaechter : IDisposable
    {
        /// <summary>
        /// Sammelpause. Das Dateisystem meldet oft mehrfach für einen Vorgang —
        /// Erstellen und Ändern kurz hintereinander. Ohne diese Pause liefe die
        /// Auswertung mehrfach.
        /// </summary>
        private const int SammelPauseMs = 400;

        private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;
        private readonly DispatcherTimer _sammler;

        private FileSystemWatcher? _waechter;
        private string? _ordner;

        /// <summary>Die Anwendung ist nicht vorn; der Ordner ist freigegeben.</summary>
        private bool _pausiert;

        /// <summary>Beim Zurückkommen den Wächter wieder öffnen.</summary>
        private bool _wiederOeffnen;

        /// <summary>
        /// Der Wächter liess sich einrichten. Bleibt während der Pause stehen: Was dort
        /// geschieht, fängt der Vergleich mit <see cref="_standBeiPause"/> auf.
        /// </summary>
        private bool _ueberwachbar;

        /// <summary>Stand der Indexdatei beim Wegschalten.</summary>
        private IndexStand? _standBeiPause;

        private readonly record struct IndexStand(bool Vorhanden, DateTime Geaendert, long Laenge);

        /// <summary>
        /// Wird auf dem UI-Faden gerufen, wenn sich am Index etwas getan hat. Als
        /// Eigenschaft statt als Ereignis, damit mehrfaches Zuweisen unschädlich ist.
        /// </summary>
        internal Action? BeiAenderung { get; set; }

        /// <summary>
        /// True, wenn ein Ordner tatsächlich überwacht wird.
        ///
        /// Auf Laufwerken, die keine Überwachung zulassen, bleibt sie False — der Aufrufer
        /// muss den Indexstand dann weiter selbst nachsehen, statt sich auf eine Meldung
        /// zu verlassen, die nie kommt.
        /// </summary>
        internal bool IstAktiv => _ueberwachbar;

        internal IndexDateiWaechter()
        {
            _sammler = new DispatcherTimer(DispatcherPriority.Background, _dispatcher)
            {
                Interval = TimeSpan.FromMilliseconds(SammelPauseMs)
            };

            _sammler.Tick += (_, _) =>
            {
                _sammler.Stop();
                BeiAenderung?.Invoke();
            };

            if (Application.Current is { } anwendung)
            {
                anwendung.Deactivated += BeiDeaktiviert;
                anwendung.Activated += BeiAktiviert;
            }
        }

        /// <summary>
        /// Richtet die Überwachung auf einen Ordner ein. Derselbe Ordner erneut ist
        /// wirkungslos, <c>null</c> schaltet ab.
        /// </summary>
        internal void Ueberwache(string? ordner)
        {
            if (string.Equals(_ordner, ordner, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _ordner = ordner;

            SchliesseWaechter();
            _ueberwachbar = false;
            _wiederOeffnen = false;
            _standBeiPause = null;

            if (string.IsNullOrWhiteSpace(ordner) || !Directory.Exists(ordner))
            {
                return;
            }

            // Ordnerwechsel, während die Anwendung hinten ist: Den Handle erst beim
            // Zurückkommen öffnen, sonst hält er den neuen Ordner genauso fest.
            if (_pausiert)
            {
                _wiederOeffnen = true;
                _standBeiPause = LiesStand(ordner);
                return;
            }

            _ueberwachbar = OeffneWaechter(ordner);
        }

        /// <returns>False, wenn das Laufwerk keine Überwachung zulässt.</returns>
        private bool OeffneWaechter(string ordner)
        {
            if (!Directory.Exists(ordner))
            {
                return false;
            }

            try
            {
                _waechter = new FileSystemWatcher(ordner, BildAnalyseService.CacheDateiName)
                {
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size | NotifyFilters.LastWrite,
                    IncludeSubdirectories = false
                };

                _waechter.Created += Gemeldet;
                _waechter.Deleted += Gemeldet;
                _waechter.Changed += Gemeldet;
                _waechter.Renamed += Gemeldet;

                // Puffer übergelaufen oder Datenträger weg: Zustand einfach neu bewerten.
                _waechter.Error += (_, _) => Anstossen();

                _waechter.EnableRaisingEvents = true;
                return true;
            }
            catch
            {
                // Netzlaufwerke und manche Wechseldatenträger lassen keine Überwachung zu.
                // IstAktiv bleibt dann False, und der Aufrufer sieht bei jedem Bildwechsel
                // selbst nach — siehe PruefeAktuellerOrdnerIndiziert.
                SchliesseWaechter();
                return false;
            }
        }

        private void SchliesseWaechter()
        {
            _waechter?.Dispose();
            _waechter = null;
        }

        private static IndexStand LiesStand(string ordner)
        {
            var datei = new FileInfo(Path.Combine(ordner, BildAnalyseService.CacheDateiName));
            return datei.Exists
                ? new IndexStand(true, datei.LastWriteTimeUtc, datei.Length)
                : new IndexStand(false, default, 0);
        }

        /// <summary>
        /// Wechsel in eine andere Anwendung — etwa in den Explorer, um den Ordner zu
        /// löschen. Der Handle muss jetzt los, siehe Klassenbeschreibung.
        /// </summary>
        private void BeiDeaktiviert(object? sender, EventArgs e)
        {
            _pausiert = true;

            if (_waechter == null || _ordner == null)
            {
                return;
            }

            _standBeiPause = LiesStand(_ordner);
            SchliesseWaechter();
            _wiederOeffnen = true;
        }

        /// <summary>
        /// Zurück in der Anwendung: Wächter wieder öffnen und nur dann anstossen, wenn sich
        /// die Indexdatei in der Zwischenzeit verändert hat. Ein Anstoss ohne Anlass
        /// verwürfe die Suchtreffer, sobald der Ordner keinen Index hat.
        /// </summary>
        private void BeiAktiviert(object? sender, EventArgs e)
        {
            _pausiert = false;

            if (!_wiederOeffnen || _ordner == null)
            {
                return;
            }

            _wiederOeffnen = false;
            IndexStand? vorher = _standBeiPause;
            _standBeiPause = null;

            _ueberwachbar = OeffneWaechter(_ordner);

            if (vorher is { } stand && LiesStand(_ordner) != stand)
            {
                Anstossen();
            }
        }

        private void Gemeldet(object sender, FileSystemEventArgs e) => Anstossen();

        /// <summary>
        /// Startet die Sammelpause neu. Läuft auf einem fremden Faden, deshalb der
        /// Umweg über den Dispatcher — DispatcherTimer darf nur dort bedient werden.
        /// </summary>
        private void Anstossen()
        {
            _dispatcher.InvokeAsync(() =>
            {
                _sammler.Stop();
                _sammler.Start();
            });
        }

        public void Dispose()
        {
            _sammler.Stop();
            SchliesseWaechter();

            if (Application.Current is { } anwendung)
            {
                anwendung.Deactivated -= BeiDeaktiviert;
                anwendung.Activated -= BeiAktiviert;
            }
        }
    }
}
