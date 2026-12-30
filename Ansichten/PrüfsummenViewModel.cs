using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TestImage.Bildersuche;

namespace TestImage.Ansichten
{
    /// <summary>
    /// ViewModel des Prüfsummen-Fensters: Liste anlegen und Ordner prüfen. Gerechnet wird
    /// im <see cref="PrüfsummenService"/>, hier stehen Bedienung und Anzeige.
    /// </summary>
    public partial class PrüfsummenViewModel : ObservableObject
    {
        /// <summary>Ab wann ein stehender Lauf gemeldet wird. Kürzere Pausen sind normal.</summary>
        private static readonly TimeSpan StillstandAb = TimeSpan.FromSeconds(5);

        /// <summary>Wartezeit je Datei, nach der es mit der nächsten weitergeht.</summary>
        private static readonly TimeSpan WartezeitJeDatei = TimeSpan.FromSeconds(30);

        /// <summary>Kürzere Läufe sind vorbei, bevor man eine Zeitleiste lesen könnte.</summary>
        private const double ZeitleisteAb = 3;

        /// <summary>Zuletzt gewählter Ablageort für Listen, gilt bis zum Programmende.</summary>
        private static string? _letzterListenOrdner;

        private readonly DispatcherTimer _takt;
        private readonly Stopwatch _uhr = new();
        private PrüfsummenService.Fortschritt? _fortschritt;
        private bool _wirdAbgebrochen;
        private (long Gelesen, int Gefunden, string Datei) _letzterStand;
        private long _letzteOhneSollwert;
        private TimeSpan _zuletztBewegt;

        /// <summary>
        /// Die Liste wurde eben für den eingetragenen Ordner angelegt und soll beim nächsten
        /// Ordner nicht stehen bleiben. Eine von Hand gewählte bleibt.
        /// </summary>
        private bool _listeGehörtZumOrdner;

        private CancellationTokenSource? _listenstandAbbruch;

        /// <summary>Was ein abgebrochener Prüflauf schon gelesen hat, sonst null.</summary>
        private PrüfsummenService.Prüfstand? _prüfstand;

        public PrüfsummenViewModel()
        {
            _takt = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _takt.Tick += (_, _) => ZeigeStand();
        }

        #region Eigenschaften

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecutePrüfenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteListeAnlegenCommand))]
        public partial string Ordner { get; set; } = string.Empty;

        /// <summary>Hat der eingetragene Ordner eine Liste? Steht gleich nach der Wahl des Ordners da.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ListenstandText))]
        [NotifyPropertyChangedFor(nameof(IstAnlegenDran))]
        public partial Listenstand Listenstand { get; set; }

        public string ListenstandText => Listenstand switch
        {
            Listenstand.Sha1 => "SHA1-Liste vorhanden",
            Listenstand.NurCrc32 => "Keine SHA1-Liste, nur CRC32",
            Listenstand.Angefangen => "SHA1-Liste angefangen, noch nicht fertig",
            Listenstand.Keine => "Keine SHA1-Liste in diesem Ordner",
            Listenstand.OhneDateien => "Keine Dateien direkt in diesem Ordner",
            _ => string.Empty
        };

        /// <summary>Leer heisst: Es gelten die Listen, die in den Ordnern selbst liegen.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IstAnlegenDran))]
        public partial string Liste { get; set; } = string.Empty;

        /// <summary>
        /// Dem Ordner fehlt die Liste, also ist „Listen anlegen“ der hervorgehobene Knopf,
        /// sonst „Prüfen“.
        /// </summary>
        public bool IstAnlegenDran
            => !IstFortsetzbar && Bereinigt(Liste).Length == 0
               && Listenstand is (Listenstand.Keine or Listenstand.Angefangen);

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerWählenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerAusDropCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteListeWählenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecutePrüfenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteListeAnlegenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAbbrechenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteÜberspringenCommand))]
        [NotifyPropertyChangedFor(nameof(IstBedienbar))]
        public partial bool IsEineAufgabeLäuft { get; set; }

        public bool IstBedienbar => !IsEineAufgabeLäuft;

        /// <summary>
        /// Je Ordner eine Liste, die in ihm selbst liegt. Sonst entsteht eine einzige für
        /// alles, deren Ablageort gewählt wird.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AnlegenText))]
        [NotifyPropertyChangedFor(nameof(AnlegenHinweis))]
        public partial bool IstListeJeOrdner { get; set; } = true;

        /// <summary>Gilt für das Prüfen und für das Anlegen von Listen.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AnlegenHinweis))]
        public partial bool IstMitUnterordnern { get; set; } = true;

        public string AnlegenText => IstListeJeOrdner ? "Listen anlegen" : "Liste anlegen …";

        public string AnlegenHinweis => !IstMitUnterordnern
            ? "Speichert eine SHA1-Liste der Dateien in diesem Ordner, ohne Unterordner"
            : IstListeJeOrdner
            ? "Speichert in jedem Ordner eine SHA1-Liste seiner Dateien. Ordner mit vollständiger Liste werden ausgelassen."
            : "Speichert eine einzige SHA1-Liste für den Ordner und alle Unterordner";

        /// <summary>Der letzte Prüflauf wurde abgebrochen und lässt sich fortsetzen.</summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PrüfenText))]
        [NotifyPropertyChangedFor(nameof(PrüfenHinweis))]
        [NotifyPropertyChangedFor(nameof(IstAnlegenDran))]
        public partial bool IstFortsetzbar { get; set; }

        public string PrüfenText => IstFortsetzbar ? "Weiter prüfen" : "Prüfen";

        public string PrüfenHinweis => IstFortsetzbar
            ? "Macht weiter, wo abgebrochen wurde. Von vorn: Ordner neu wählen."
            : "Dateien lesen und mit der Liste vergleichen";

        [ObservableProperty]
        public partial string Status { get; set; } = "Ordner wählen, dann prüfen.";

        /// <summary>Schaden gefunden: Der Status wird rot.</summary>
        [ObservableProperty]
        public partial bool IstStatusSchlecht { get; set; }

        /// <summary>Erscheint beim ersten Lesefehler, noch während des Laufs.</summary>
        [ObservableProperty]
        public partial bool IstPlatteVerdächtig { get; set; }

        [ObservableProperty]
        public partial Leseverlauf? Verlauf { get; set; }

        [ObservableProperty]
        public partial bool IstVerlaufSichtbar { get; set; }

        [ObservableProperty]
        public partial string GelesenText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string GewartetText { get; set; } = string.Empty;

        [ObservableProperty]
        public partial bool HatGewartet { get; set; }

        /// <summary>Lesetempo dieses Augenblicks, nur während eines Laufs zu sehen.</summary>
        [ObservableProperty]
        public partial string TempoText { get; set; } = string.Empty;

        /// <summary>Was der Lauf gerade tut. Während eines Laufs steht sie an der Stelle von <see cref="Status"/>.</summary>
        [ObservableProperty]
        public partial string Tätigkeit { get; set; } = string.Empty;

        /// <summary>
        /// Gelesen wird gerade ohne Prüfsumme zum Vergleichen. Quadrat und Balken sind dann
        /// blau statt grün: Lesbar heisst noch nicht heil.
        /// </summary>
        [ObservableProperty]
        public partial bool IstOhneSollwert { get; set; }

        [ObservableProperty]
        public partial bool HatVerglichen { get; set; }

        /// <summary>Das Laufwerk antwortet gerade nicht: Quadrat und Balken werden rot.</summary>
        [ObservableProperty]
        public partial bool IstStillstand { get; set; }

        [ObservableProperty]
        public partial string ProzentText { get; set; } = string.Empty;

        /// <summary>Datei, die gerade gelesen wird.</summary>
        [ObservableProperty]
        public partial string Laufzeile { get; set; } = string.Empty;

        /// <summary>0 bis 100.</summary>
        [ObservableProperty]
        public partial double Prozent { get; set; }

        /// <summary>Solange die Dateien erst gezählt werden, gibt es keinen Anteil.</summary>
        [ObservableProperty]
        public partial bool IstProzentUnbekannt { get; set; }

        [ObservableProperty]
        public partial bool IstZählerSichtbar { get; set; }

        /// <summary>Beim Anlegen von Listen gibt es kein heil, beschädigt, fehlt und neu.</summary>
        [ObservableProperty]
        public partial bool IstPrüflauf { get; set; }

        /// <summary>„12 von 300“, am Ende nur noch „300“.</summary>
        [ObservableProperty]
        public partial string OrdnerText { get; set; } = "0";

        [ObservableProperty]
        public partial int AnzahlHeil { get; set; }

        [ObservableProperty]
        public partial int AnzahlBeschädigt { get; set; }

        [ObservableProperty]
        public partial int AnzahlNichtLesbar { get; set; }

        [ObservableProperty]
        public partial int AnzahlFehlt { get; set; }

        [ObservableProperty]
        public partial int AnzahlNeu { get; set; }

        [ObservableProperty]
        public partial int AnzahlOhnePrüfsumme { get; set; }

        /// <summary>Auffällige Dateien, das Schlimmste zuerst. Heile stehen nur im Zähler.</summary>
        [ObservableProperty]
        public partial IReadOnlyList<PrüfErgebnis> Ergebnisse { get; set; } = [];

        #endregion

        #region Ordner und Liste

        partial void OnOrdnerChanged(string value)
        {
            if (_listeGehörtZumOrdner)
                Liste = string.Empty;

            LeereErgebnis();
            _ = ErmittleListenstand();
        }

        partial void OnListeChanged(string value)
        {
            _listeGehörtZumOrdner = false;
            LeereErgebnis();
        }

        private void LeereErgebnis()
        {
            if (IsEineAufgabeLäuft)
                return;

            VergissPrüfstand();
            Ergebnisse = [];
            IstZählerSichtbar = false;
            IstStatusSchlecht = false;
            IstPlatteVerdächtig = false;
            IstVerlaufSichtbar = false;
            Status = Bereinigt(Ordner).Length == 0 ? "Ordner wählen, dann prüfen." : "Bereit.";
        }

        private void VergissPrüfstand()
        {
            _prüfstand = null;
            IstFortsetzbar = false;
        }

        /// <summary>Auch derselbe Ordner noch einmal gewählt heisst: von vorn.</summary>
        private void ÜbernimmOrdner(string ordner)
        {
            Ordner = ordner;
            LeereErgebnis();
            _ = ErmittleListenstand();
        }

        /// <summary>
        /// Im Hintergrund, weil schon das Inhaltsverzeichnis einer kranken Platte hängen kann.
        /// Die kurze Pause fasst zusammen, was beim Tippen eines Pfades anfällt.
        /// </summary>
        private protected virtual async Task ErmittleListenstand()
        {
            _listenstandAbbruch?.Cancel();
            var abbruch = _listenstandAbbruch = new CancellationTokenSource();
            Listenstand = Listenstand.Unbekannt;

            string ordner = Bereinigt(Ordner);
            if (ordner.Length == 0)
                return;

            try
            {
                await Task.Delay(200, abbruch.Token);
                var stand = await Task.Run(
                    () => PrüfsummenService.BestimmeListenstand(ordner, abbruch.Token), abbruch.Token);

                if (!abbruch.IsCancellationRequested)
                    Listenstand = stand;
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException
                                           or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // Ohne Auskunft bleibt die Zeile weg. Was nicht stimmt, sagt der nächste Lauf.
            }
        }

        /// <summary>„Als Pfad kopieren“ im Explorer liefert Anführungszeichen mit.</summary>
        private static string Bereinigt(string pfad) => pfad.Trim().Trim('"').Trim();

        private bool CanExecuteBedienen() => !IsEineAufgabeLäuft;

        [RelayCommand(CanExecute = nameof(CanExecuteBedienen))]
        private void CommandExecuteOrdnerWählen()
        {
            var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Ordner wählen, der geprüft werden soll" };
            if (dlg.ShowDialog() == true)
                ÜbernimmOrdner(dlg.FolderName);
        }

        [RelayCommand(CanExecute = nameof(CanExecuteBedienen))]
        private void CommandExecuteOrdnerAusDrop(string? ordner)
        {
            if (!string.IsNullOrWhiteSpace(ordner))
                ÜbernimmOrdner(ordner);
        }

        [RelayCommand(CanExecute = nameof(CanExecuteBedienen))]
        private void CommandExecuteListeWählen()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Prüfsummenliste wählen",
                Filter = "Prüfsummenlisten (*.txt)|*.txt|Alle Dateien (*.*)|*.*",
                InitialDirectory = _letzterListenOrdner ?? string.Empty
            };

            if (dlg.ShowDialog() != true)
                return;

            Liste = dlg.FileName;
            _letzterListenOrdner = Path.GetDirectoryName(dlg.FileName);
        }

        #endregion

        #region Anlegen und Prüfen

        private bool CanExecuteStarten() => !IsEineAufgabeLäuft && Bereinigt(Ordner).Length > 0;

        /// <summary>
        /// Der eingetragene Ordner: Dort findet „Prüfen“ die Liste später von selbst. Hat die
        /// Platte gerade Lesefehler gezeigt, soll auf ihr nichts geschrieben werden, dann
        /// sind es die Dokumente.
        /// </summary>
        private string Speichervorschlag(string ordner)
            => !IstPlatteVerdächtig && Directory.Exists(ordner)
                ? Path.GetFullPath(ordner)
                : Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        [RelayCommand(CanExecute = nameof(CanExecuteStarten), IncludeCancelCommand = true)]
        private async Task CommandExecuteListeAnlegen(CancellationToken token)
        {
            string ordner = Bereinigt(Ordner);

            if (IstListeJeOrdner)
            {
                await LegeListenJeOrdnerAn(ordner, token);
                return;
            }

            var dlg = new Microsoft.Win32.SaveFileDialog
            {
                Title = $"Wo soll die Liste gespeichert werden? Aus „{PrüfsummenService.AnzahlPlatzhalter}“ wird die Anzahl der Dateien.",
                Filter = "Prüfsummenlisten (*.txt)|*.txt",
                FileName = Listenname(),
                InitialDirectory = Speichervorschlag(ordner)
            };

            if (dlg.ShowDialog() != true)
                return;

            string ziel = dlg.FileName;
            bool mitUnterordnern = IstMitUnterordnern;
            _letzterListenOrdner = Path.GetDirectoryName(ziel);

            await Führe(ordner, istPrüflauf: false, async stand =>
            {
                var bericht = await ImEigenenFaden(
                    () => PrüfsummenService.LegeListeAn(ordner, mitUnterordnern, ziel, stand, token));

                Liste = bericht.Ziel;
                _listeGehörtZumOrdner = true;

                Ergebnisse = bericht.NichtLesbar;
                IstStatusSchlecht = bericht.NichtLesbar.Count > 0;
                Status = bericht.Dateien == 0 && IstStatusSchlecht
                    ? "Der Ordner lässt sich nicht öffnen. Die gespeicherte Liste ist leer."
                    : IstStatusSchlecht
                    ? $"Liste gespeichert. Nicht lesbar: {bericht.NichtLesbar.Count:N0} von {bericht.Dateien:N0}."
                    : $"Liste mit {Dateien(bericht.Dateien)} gespeichert: {Path.GetFileName(bericht.Ziel)}";
            }, "Abgebrochen. Es wurde keine Liste gespeichert.");
        }

        private static string Listenname()
            => $"SHA1_Dateien _{DateTime.Now:yyyy-MM-dd HH-mm}_{PrüfsummenService.AnzahlPlatzhalter}_.txt";

        private async Task LegeListenJeOrdnerAn(string ordner, CancellationToken token)
        {
            if (IstPlatteVerdächtig && System.Windows.MessageBox.Show(
                    "Auf diesem Laufwerk gab es Lesefehler. Trotzdem Listen darauf speichern?",
                    "Prüfsummen", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Warning,
                    System.Windows.MessageBoxResult.No) != System.Windows.MessageBoxResult.Yes)
            {
                return;
            }

            string listenname = Listenname();
            bool mitUnterordnern = IstMitUnterordnern;

            await Führe(ordner, istPrüflauf: false, async stand =>
            {
                var bericht = await ImEigenenFaden(
                    () => PrüfsummenService.LegeListenAn(ordner, mitUnterordnern, listenname, stand, token));

                Ergebnisse = bericht.Ergebnisse.OrderBy(e => e.Zustand).ToList();
                IstStatusSchlecht = bericht.Ergebnisse.Count > 0 || bericht.LaufwerkWeg;
                Status = Fazit(bericht, stand);
            }, "Abgebrochen.");
        }

        private static string Fazit(PrüfsummenService.Ordnerbericht bericht, PrüfsummenService.Fortschritt stand)
        {
            string fertig = $"Ordner mit Liste: {bericht.Angelegt + bericht.Vorhanden:N0} von {bericht.Ordner:N0}.";

            if (bericht.LaufwerkWeg)
                return $"Das Laufwerk ist nicht mehr erreichbar. {fertig}";

            if (bericht.Abgebrochen)
                return $"Abgebrochen. {fertig} „Listen anlegen“ macht dort weiter.";

            int nichtLesbar = stand.Anzahl(PrüfZustand.NichtLesbar);
            int ohneListe = stand.Anzahl(PrüfZustand.OhneListe);

            if (bericht.Ordner == 0)
                return nichtLesbar > 0
                    ? "Der Ordner lässt sich nicht öffnen. Es wurde keine Liste angelegt."
                    : "Im Ordner liegen keine Dateien.";

            string text = $"Fertig. Listen angelegt: {bericht.Angelegt:N0}. Schon vorhanden: {bericht.Vorhanden:N0}.";

            if (nichtLesbar > 0)
                text += $" Nicht lesbar: {nichtLesbar:N0}.";

            if (ohneListe > 0)
                text += $" Ordner ohne Liste: {ohneListe:N0}.";

            return text;
        }

        [RelayCommand(CanExecute = nameof(CanExecuteStarten), IncludeCancelCommand = true)]
        private async Task CommandExecutePrüfen(CancellationToken token)
        {
            string ordner = Bereinigt(Ordner);
            string liste = Bereinigt(Liste);
            bool mitUnterordnern = IstMitUnterordnern;
            var merker = _prüfstand ?? new PrüfsummenService.Prüfstand();

            await Führe(ordner, istPrüflauf: true, async stand =>
            {
                var bericht = await ImEigenenFaden(
                    () => PrüfsummenService.Prüfe(
                        ordner, mitUnterordnern, liste.Length == 0 ? null : liste, merker, stand, token));

                IstFortsetzbar = (bericht.Abgebrochen || bericht.LaufwerkWeg) && merker.Anzahl > 0;
                _prüfstand = IstFortsetzbar ? merker : null;

                // Dateien ohne Prüfsumme sind kein Befund und würden die Liste nur füllen.
                Ergebnisse = bericht.Ergebnisse.Where(e => e.Zustand != PrüfZustand.OhneSollwert).ToList();
                Status = Fazit(bericht, stand);
            }, "Abgebrochen.");
        }

        private string Fazit(PrüfsummenService.Prüfbericht bericht, PrüfsummenService.Fortschritt stand)
        {
            int schaden = stand.Anzahl(PrüfZustand.Beschädigt) + stand.Anzahl(PrüfZustand.NichtLesbar);
            int fehlt = stand.Anzahl(PrüfZustand.Fehlt);
            int ohne = stand.Anzahl(PrüfZustand.OhneSollwert);

            IstStatusSchlecht = schaden > 0 || fehlt > 0 || bericht.LaufwerkWeg;

            string bis = $"Geprüft: {bericht.Geprüft:N0} von {bericht.Dateien:N0}.";

            if (bericht.LaufwerkWeg)
                return $"Das Laufwerk ist nicht mehr erreichbar. {bis}";

            if (bericht.Abgebrochen)
                return $"Abgebrochen. {bis}";

            string zusatz = bericht.Listen > 0 ? $" Benutzte Listen: {bericht.Listen:N0}." : string.Empty;

            if (bericht.FremdeListen > 0)
                zusatz += $" Listen ohne passende Dateien: {bericht.FremdeListen:N0}.";

            if (bericht.Ausserhalb > 0)
                zusatz += $" {bericht.Ausserhalb:N0} Einträge der Liste gehören zu anderen Ordnern.";

            // Ohne eine einzige Datei stammt der Schaden vom Ordner selbst. „Fertig“ klänge,
            // als wäre etwas geprüft worden.
            if (bericht.Dateien == 0 && schaden > 0)
                return "Der Ordner lässt sich nicht öffnen. Es wurde nichts geprüft.";

            if (bericht.Dateien == 0 && fehlt == 0 && schaden == 0)
                return "Im Ordner liegen keine Dateien." + zusatz;

            if (schaden > 0)
                return $"Fertig. Beschädigt oder nicht lesbar: {schaden:N0}." + zusatz;

            if (fehlt > 0)
                return $"Fertig. Es fehlen Dateien: {fehlt:N0}." + zusatz;

            if (ohne > 0)
                return $"Fertig. Alles lesbar. Ohne Prüfsumme: {ohne:N0}." + zusatz;

            return "Fertig. Kein Schaden gefunden." + zusatz;
        }

        private static string Dateien(int anzahl) => anzahl == 1 ? "1 Datei" : $"{anzahl:N0} Dateien";

        /// <summary>Rahmen für beide Läufe: Sperre, Takt der Anzeige und Fehlermeldungen.</summary>
        private async Task Führe(
            string ordner, bool istPrüflauf,
            Func<PrüfsummenService.Fortschritt, Task> lauf, string abgebrochen)
        {
            IsEineAufgabeLäuft = true;
            _listenstandAbbruch?.Cancel();
            var verlauf = new Leseverlauf();

            try
            {
                Ergebnisse = [];
                IstStatusSchlecht = false;
                _wirdAbgebrochen = false;
                Tätigkeit = "Dateien werden gesucht …";
                IstStillstand = false;
                IstOhneSollwert = false;
                HatVerglichen = false;
                ProzentText = string.Empty;
                Laufzeile = string.Empty;
                Prozent = 0;
                IstProzentUnbekannt = true;
                IstPrüflauf = istPrüflauf;
                IstZählerSichtbar = true;

                Verlauf = verlauf;
                IstVerlaufSichtbar = false;
                _letzterStand = default;
                _letzteOhneSollwert = 0;
                _zuletztBewegt = TimeSpan.Zero;
                _uhr.Restart();

                // Übers Netz ist langsam nicht krank, dort wird nichts von selbst übersprungen.
                bool istNetz = await Task.Run(() => Laufwerkskunde.BestimmeGeraet(ordner).IstNetz);
                var stand = new PrüfsummenService.Fortschritt
                {
                    WartezeitJeDatei = istNetz ? null : WartezeitJeDatei
                };

                _fortschritt = stand;
                ZeigeStand();
                _takt.Start();

                if (!await Task.Run(() => Directory.Exists(ordner)))
                    throw new DirectoryNotFoundException($"Den Ordner gibt es nicht: {ordner}");

                await lauf(stand);
            }
            catch (OperationCanceledException)
            {
                Status = abgebrochen;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or ArgumentException or NotSupportedException or InvalidDataException)
            {
                IstStatusSchlecht = true;
                Status = ex.Message;
            }
            finally
            {
                _takt.Stop();
                ZeigeStand();
                _fortschritt = null;
                Laufzeile = string.Empty;
                IstProzentUnbekannt = false;
                IsEineAufgabeLäuft = false;
                _ = ErmittleListenstand();
            }
        }

        /// <summary>
        /// Eigener Faden statt Fadenvorrat: Ein Lauf dauert Stunden und kann an einem
        /// schlechten Sektor minutenlang stehen.
        /// </summary>
        private static Task<T> ImEigenenFaden<T>(Func<T> arbeit)
        {
            bool wach = Einstellungen.WindowsWachHalten;

            return Task.Factory.StartNew(() =>
            {
                if (wach)
                    WachHalter.HalteFadenWach();

                return arbeit();
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        }

        private void ZeigeStand()
        {
            if (_fortschritt is not { } stand)
                return;

            OrdnerText = stand.OrdnerBegonnen == stand.Ordner
                ? $"{stand.Ordner:N0}"
                : $"{stand.OrdnerBegonnen:N0} von {stand.Ordner:N0}";

            AnzahlHeil = stand.Anzahl(PrüfZustand.Heil);
            AnzahlBeschädigt = stand.Anzahl(PrüfZustand.Beschädigt);
            AnzahlNichtLesbar = stand.Anzahl(PrüfZustand.NichtLesbar);
            AnzahlFehlt = stand.Anzahl(PrüfZustand.Fehlt);
            AnzahlNeu = stand.Anzahl(PrüfZustand.Neu);
            AnzahlOhnePrüfsumme = stand.Anzahl(PrüfZustand.OhneSollwert);

            IstPlatteVerdächtig = stand.HatLesefehler;

            long gelesen = stand.Gelesen;
            long gesamt = stand.Gesamt;

            // Auch das Suchen der Dateien zählt als Bewegung: Eine kranke Platte kann schon
            // am Inhaltsverzeichnis eines Ordners hängen, bevor die erste Datei an der Reihe ist.
            var jetzt = (stand.Wirklich, stand.Gefunden, stand.Datei);
            ZeigeVerlauf(stand, jetzt);

            if (jetzt != _letzterStand)
            {
                _letzterStand = jetzt;
                _zuletztBewegt = _uhr.Elapsed;
            }

            IstProzentUnbekannt = gesamt == 0;
            Prozent = gesamt == 0 ? 0 : Math.Min(100, gelesen * 100.0 / gesamt);

            // Abgerundet: 100 % erst, wenn wirklich alles gelesen ist.
            ProzentText = gesamt == 0 ? string.Empty : $"{Math.Floor(Prozent):0} %";
            Laufzeile = stand.Datei;
            ZeigeTätigkeit(stand);
        }

        private void ZeigeTätigkeit(PrüfsummenService.Fortschritt stand)
        {
            var still = _uhr.Elapsed - _zuletztBewegt;
            IstStillstand = still >= StillstandAb;

            Tätigkeit = _wirdAbgebrochen ? "Wird abgebrochen …"
                : stand.Nummer > 0 && stand.SollÜberspringen ? $"Datei {stand.Nummer:N0} wird übersprungen …"
                : IstStillstand ? $"Laufwerk antwortet seit {LeseZeitleiste.Zeit(still.TotalSeconds)} nicht"
                : stand.Nummer > 0 ? $"Datei {stand.Nummer:N0} von {stand.Dateien:N0} wird gelesen"
                                     + (IstOhneSollwert ? ", ohne Prüfsumme" : $", {stand.Verfahren} wird berechnet")
                : $"Dateien werden gesucht: {stand.Gefunden:N0}";
        }

        private void ZeigeVerlauf(
            PrüfsummenService.Fortschritt stand, (long Gelesen, int Gefunden, string Datei) jetzt)
        {
            if (Verlauf is not { } verlauf)
                return;

            while (verlauf.Übersprungen.Count < stand.Übersprungen)
                verlauf.MerkeÜbersprungen();

            long bytes = jetzt.Gelesen - _letzterStand.Gelesen;
            long ohneSollwert = stand.WirklichOhneSollwert;
            long ohne = Math.Min(bytes, ohneSollwert - _letzteOhneSollwert);
            _letzteOhneSollwert = ohneSollwert;

            verlauf.Nimm(_uhr.Elapsed.TotalSeconds, bytes, ohne, jetzt != _letzterStand);

            // Nach der Menge, nicht nach der laufenden Datei: Bei vielen kleinen flackerte
            // die Farbe sonst.
            if (bytes > 0)
                IstOhneSollwert = ohne * 2 > bytes;

            HatVerglichen = verlauf.HatVerglichen;

            double gewartet = verlauf.GewartetBisJetzt;
            HatGewartet = gewartet > 0;
            GelesenText = $"Gelesen {LeseZeitleiste.Zeit(verlauf.Dauer - gewartet)}";
            GewartetText = $"Gewartet {LeseZeitleiste.Zeit(gewartet)}";
            TempoText = $"Aktuell {verlauf.Tempo.ToString(verlauf.Tempo < 10 ? "0.#" : "0")} MB/s";
            IstVerlaufSichtbar = verlauf.Dauer >= ZeitleisteAb;
        }

        /// <summary>
        /// Greift, sobald der laufende Leseaufruf zurückkommt. Einen Sektor, an dem Windows
        /// gerade festhängt, muss es erst selbst aufgeben.
        /// </summary>
        [RelayCommand(CanExecute = nameof(IsEineAufgabeLäuft))]
        private void CommandExecuteÜberspringen()
        {
            if (_fortschritt is not { Datei.Length: > 0 } stand)
                return;

            stand.Überspringe();
            ZeigeTätigkeit(stand);
        }

        [RelayCommand(CanExecute = nameof(IsEineAufgabeLäuft))]
        private void CommandExecuteAbbrechen() => BrichAb();

        /// <summary>
        /// Gelesen wird noch bis zum Ende des laufenden Blocks. An einem schlechten Sektor
        /// kann das dauern, deshalb sagt die Tätigkeit, dass der Klick angekommen ist.
        /// </summary>
        internal void BrichAb()
        {
            if (!IsEineAufgabeLäuft)
                return;

            _wirdAbgebrochen = true;
            Tätigkeit = "Wird abgebrochen …";
            CommandExecutePrüfenCancelCommand.Execute(null);
            CommandExecuteListeAnlegenCancelCommand.Execute(null);
        }

        [RelayCommand]
        private void CommandExecuteImExplorerZeigen(PrüfErgebnis? ergebnis)
        {
            if (ergebnis is null)
                return;

            Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{ergebnis.Pfad}\"")
            {
                UseShellExecute = true
            });
        }

        #endregion
    }

    /// <summary>Pseudodaten für den XAML-Designer.</summary>
    public sealed class PrüfsummenEntwurf : PrüfsummenViewModel
    {
        private protected override Task ErmittleListenstand() => Task.CompletedTask;

        public PrüfsummenEntwurf()
        {
            Listenstand = Listenstand.Keine;
            Ordner = @"D:\Beispiel\Daten";
            Liste = @"D:\Beispiel\SHA1_Dateien _2000-01-01 12-00_Dat120_.txt";
            Status = "Fertig. Beschädigt oder nicht lesbar: 2.";
            IstStatusSchlecht = true;
            IstPlatteVerdächtig = true;
            IstZählerSichtbar = true;
            IstPrüflauf = true;
            OrdnerText = "8 von 12";
            Tätigkeit = "Datei 217 von 350 wird gelesen, SHA1 wird berechnet";
            ProzentText = "62 %";
            Laufzeile = @"Ordner 1\Datei 03.zip";
            IstVerlaufSichtbar = true;
            HatGewartet = true;
            HatVerglichen = true;
            GelesenText = "Gelesen 1:07 min";
            GewartetText = "Gewartet 2:53 min";
            TempoText = "Aktuell 88 MB/s";

            var verlauf = new Leseverlauf();
            for (int t = 1; t <= 240; t++)
            {
                bool steht = t is > 22 and < 70 or > 90 and < 215;
                long bytes = 60_000_000 + t * 7 % 20 * 1_000_000;
                verlauf.Nimm(t, bytes, t < 80 ? 0 : bytes, !steht);
                if (t == 215)
                    verlauf.MerkeÜbersprungen();
            }

            Verlauf = verlauf;
            Prozent = 62;
            AnzahlHeil = 212;
            AnzahlBeschädigt = 1;
            AnzahlNichtLesbar = 1;
            AnzahlFehlt = 1;
            AnzahlNeu = 1;
            Ergebnisse =
            [
                new(PrüfZustand.Beschädigt, @"Ordner 1\Datei 01.zip", "", "Inhalt anders, obwohl das Datum gleich ist."),
                new(PrüfZustand.NichtLesbar, @"Ordner 1\Datei 02.zip", "", "Lesefehler bei 734,0 von 1.151,3 MB."),
                new(PrüfZustand.Fehlt, @"Ordner 1\Datei 04.zip", "", "Steht in der Liste, ist aber nicht da."),
                new(PrüfZustand.Neu, "Notiz.txt", "", "Steht nicht in der Liste."),
            ];
        }
    }
}
