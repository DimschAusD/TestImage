using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TestImage.Bildersuche;
using TestImage.Geraete;

namespace TestImage
{
    public partial class AufgabeViewModel : ObservableObject, IFileDragDropTarget    /*ModelBase,*/
    {
        // v2x.0.367.242 Beta 2026-01-31 (.NETCore v9.0)
        // v2x.0.300.842 Beta 2026-02-08 (.NETCore v9.0)
        // v2x.0.300.842 Beta 2026-02-08 (.NETCore v9.0)
        // v2x.0.195.838 Beta 2026-04-23 (.NETCore v10.0)
        // v2x.0.175.654 Beta 2026-04-24 (.NETCore v10.0)
        // v2x.0.172.205 Beta 2026-06-27 (.NETCore net10.0)
        // v2x.0.129.332 Beta 2026-07-18 (.NETCore net10.0)
        // v2x.0.80.860 Beta 2026-08-20 (.NETCore net10.0)
        // v2x.0.72.254 Beta 2026-08-30 (.NETCore net10.0)
        // v2x.0.73.140 Beta 2026-09-01 (.NETCore net10.0)
        // v2x.0.70.881 Beta 2026-09-02 (.NETCore net10.0)   
        // v2x.0.70.751 Beta 2026-09-03 (.NETCore net10.0)
        // v2x.0.57.870 Beta 2026-09-10 (.NETCore net10.0)
        // v2x.0.18.914 Beta 2026-11-28 (.NETCore net10.0)
        [ObservableProperty]
        public partial string Version { get; set; } = "v2x.0.13.295 Beta 2026-12-30 (.NETCore net11.0)";






        [ObservableProperty]
        public partial int CountInnerZählerTest { get; set; }


        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsHauptVerzeichnisZuruckVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteVerschiebenZurückCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsKeinFavVerzeichnisVerschiebenCommand))]
        public partial string BildchenVorher { get; set; } = string.Empty;

        private string _filterText = string.Empty;

        /// <summary>
        /// True, solange <c>AufgabenView.Refresh()</c> läuft. Solange wird
        /// <c>SelectedBildchen</c> nicht gemeldet — siehe
        /// <see cref="AktualisiereAufgabenView"/>.
        /// </summary>
        private bool _ansichtWirdAufgebaut;


        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsKeinFavVerzeichnisVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsHauptVerzeichnisZuruckVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildStretchAnpassenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildLinksCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildNachRechtsCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderInsKeinFavVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteSuchenGleichesBildByteVergleichCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteSuchenUngefährGleichesBildCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsKIFehlerVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsBesondersVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderMiteinanderAufByteGleichheitPrüfenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderSHA256AbgleichPrüfenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteDoppelteAblegenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderNeuEinlesenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerEineEbeneHochCommand))]
        // Gegenstück zur Sperre im Indexieren: Läuft ein Abgleich, ist der Index-Knopf aus.
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerIndexierenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerBaumIndexierenCommand))]
        public partial bool PrüfungLäuft { get; set; } = false;


        /// <summary>
        /// True wenn alle Bilder nach kein_Fav verschoben wurden (kein BildFürLinks==false mehr).
        /// Hintergrund soll dann rot werden.
        /// </summary>
        [ObservableProperty]
        public partial bool AlleBilderVerschoben { get; set; } = false;

        [ObservableProperty]
        public partial int InnerZählerCount { get; set; } = 0;

        /// <summary>
        /// Gets or sets a value indicating whether the image file is damaged.
        /// <br>  Ampelfarbe: ConverterAmpelFarbe — true heisst auffaellig.</br>
        /// </summary>
        [ObservableProperty]
        public partial bool? IsBildDateiBeschädigt { get; set; } = false;


        /// <summary>
        /// Gets or sets a value indicating whether the header matches the extension.
        /// <br>  Ampelfarbe: ConverterAmpelFarbe — positiv formuliert, daher ConverterParameter=Gut.</br>
        /// </summary>
        [ObservableProperty]
        public partial bool? IsHeaderPassendZurErweiterung { get; set; } = false;


        /// <summary>
        /// Gets or sets a value indicating whether a frame is present in the image.
        /// <br>  Ampelfarbe: ConverterAmpelFarbe — positiv formuliert, daher ConverterParameter=Gut.</br>
        /// </summary>
        [ObservableProperty]
        public partial bool? IsFrameImBildDrin { get; set; } = false;


        /// <summary>
        /// Gets or sets a value indicating whether the Bild download is corrupted.
        /// <br>  Ampelfarbe: ConverterAmpelFarbe — true heisst auffaellig.</br>
        /// </summary>
        [ObservableProperty]
        public partial bool? IsBildDownloadCorrupted { get; set; } = false;

        /// <summary>
        /// Gets or sets a value indicating whether the image file is null or missing.
        /// <br>  Ampelfarbe: ConverterAmpelFarbe — true heisst auffaellig.</br>
        /// <br>  (Die alte Notiz nannte hier G2, gebunden war aber G5. G2 hätte die Farben
        /// vertauscht: eine 0-Byte-Datei wäre grün gewesen.)</br>
        /// </summary>
        [ObservableProperty]
        public partial bool? IsBildNullDatei { get; set; } = false;

        /// <summary>
        /// Meldungstext der Karte BRD_MeldungKarte im Streifen über dem Bild: „nix .jpg"
        /// bei einer abgelegten Nicht-Bilddatei, Restzeiten und Durchsätze der Sammelläufe.
        ///
        /// Leer heisst „nichts zu melden" — die Karte blendet sich dann aus. Deshalb hier
        /// auch kein Startwert mehr; „⓵ mvvmDrop" hätte sonst beim Programmstart im
        /// Streifen gestanden.
        /// </summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteMeldungSchliessenCommand))]
        public partial string LabelDropContent { get; set; } = string.Empty;

        /// <summary>
        /// Nur zu schliessen, wenn wirklich etwas steht — und nicht, während ein Vorgang
        /// läuft: Dann trägt die Karte Restzeit und Durchsatz, und die sollen nicht beim
        /// ersten Klick verschwinden.
        /// </summary>
        private bool CanExecuteMeldungSchliessen()
            => !string.IsNullOrEmpty(LabelDropContent) && !AufgabeLäuft;

        /// <summary>
        /// Blendet die Meldungskarte aus.
        ///
        /// Eine Meldung wie „Filter blendet dieses Bild aus" gehört zum letzten Drop.
        /// Bis hierher blieb sie stehen, bis der nächste Vorgang den Text überschrieb —
        /// sie stand also noch da, wenn längst weitergearbeitet wurde. Ausgelöst wird das
        /// aus NormalAnsicht.xaml.cs beim ersten Klick irgendwo in der Ansicht.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteMeldungSchliessen))]
        private void CommandExecuteMeldungSchliessen()
        {
            LabelDropContent = string.Empty;
        }

        [ObservableProperty]
        public partial ImageSource Bildchen { get; set; } = null;

        [ObservableProperty]
        public partial bool SollBildGeprüftWerden { get; set; } = false;

        /// <summary>
        /// Fortschritt aller Prüfbefehle, einzige Quelle dafür. Keine zweite Eigenschaft
        /// daneben (etwa ein fertig formatierter Prozenttext): Zwei Wahrheiten über
        /// denselben Fortschritt laufen auseinander.
        /// </summary>
        [ObservableProperty]
        public partial double PercentageValueVerschieben { get; set; }

        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderMiteinanderAufByteGleichheitPrüfenCommand))]
        public partial bool MultiByteParallelGleichheit { get; set; } = true;

        [ObservableProperty]
        public partial bool IsImageMaximiert { get; set; } = false;

        /// <summary>
        /// Tastenübersicht im Bildmodus eingeblendet (F1 oder ?). Dort gibt es keine
        /// sichtbaren Knöpfe – ohne diese Liste wären die Kürzel nicht auffindbar.
        /// </summary>
        [ObservableProperty]
        public partial bool IsVollbildHilfeOffen { get; set; }

        /// <summary>Blendet die Tastenübersicht ein oder aus (Hinweisfeld und F1).</summary>
        [RelayCommand]
        private void CommandExecuteVollbildHilfeToggle()
            => IsVollbildHilfeOffen = !IsVollbildHilfeOffen;

        [ObservableProperty]
        public partial bool IsWebcamAktiv { get; set; }

        [ObservableProperty]
        public partial bool IsMikrofonAktiv { get; set; }

        [ObservableProperty]
        public partial bool IsScreenShareAktiv { get; set; }

        /// <summary>Mindestens ein Gerät hängt über Bluetooth am Rechner.</summary>
        [ObservableProperty]
        public partial bool IsBluetoothAktiv { get; set; }

        /// <summary>
        /// Ein Eingabegerät ist seit dem Start neu dazugekommen. Eigene Anzeige neben
        /// <see cref="IsBluetoothAktiv"/>: Ein Kopfhörer, der sich anmeldet, ist Alltag;
        /// eine Tastatur, die sich anmeldet, kann tippen.
        /// </summary>
        [ObservableProperty]
        public partial bool IsBluetoothWarnung { get; set; }

        /// <summary>
        /// Der Treiber des eigenen Adapters ist alt — der kleine rote Punkt am Feld, wie
        /// eine Benachrichtigung unter Android: „im Tooltip steht etwas". Unabhängig von
        /// <see cref="IsBluetoothAktiv"/>, denn das betrifft den Chip, nicht ein Gerät.
        /// </summary>
        [ObservableProperty]
        public partial bool IsBluetoothTreiberAlt { get; set; }

        /// <summary>
        /// Bluetooth ist ausgeschaltet. Dann wird der Punkt grau: Der alte Treiber ist
        /// bekannt, aber ein abgeschalteter Funk ist von aussen nicht erreichbar.
        /// </summary>
        [ObservableProperty]
        public partial bool IsBluetoothAus { get; set; }

        /// <summary>Was genau hängt dran – steht im Tooltip des Feldes.</summary>
        [ObservableProperty]
        public partial string BluetoothHinweis { get; set; } = "Bluetooth";

        private readonly System.Windows.Threading.DispatcherTimer _geraeteTimer;

        private void GeraeteTimerTick(object? sender, EventArgs e)
        {
            IsWebcamAktiv = GeraeteWaechter.IstAktiv("webcam");
            IsMikrofonAktiv = GeraeteWaechter.IstAktiv("microphone");
            IsScreenShareAktiv = GeraeteWaechter.IstAktiv("screenCapture");

            AktualisiereBluetooth();
        }

        /// <summary>
        /// Fragt den Bluetooth-Stand ab und formuliert den Tooltip.
        ///
        /// Anders als Kamera und Mikrofon lässt sich bei Bluetooth nicht sagen, ob gerade
        /// etwas übertragen wird – Windows führt dazu nichts. Angezeigt wird deshalb, was
        /// angemeldet ist, und hervorgehoben, was tippen könnte.
        /// </summary>
        private void AktualisiereBluetooth()
        {
            var stand = BluetoothWaechter.HoleStand();

            IsBluetoothAktiv = stand.HatGeraete;
            IsBluetoothWarnung = stand.HatWarnung;
            IsBluetoothTreiberAlt = IstTreiberAlt(stand.Adapter);
            IsBluetoothAus = stand.IstAusgeschaltet;

            string adapterZeile = AdapterZeile(stand.Adapter, stand.IstAusgeschaltet);

            if (stand.HatWarnung)
            {
                BluetoothHinweis =
                    "Achtung: seit dem Start neu angemeldetes Eingabegerät\n"
                    + Aufzaehlung(stand.NeueEingabegeraete)
                    + "\nEin solches Gerät kann tippen und klicken. War das nicht du, "
                    + "Bluetooth abschalten und die Kopplungen durchsehen."
                    + adapterZeile;
                return;
            }

            if (!stand.AdapterVorhanden)
            {
                BluetoothHinweis = "Bluetooth — aus oder kein Adapter vorhanden";
                return;
            }

            if (stand.IstAusgeschaltet)
            {
                BluetoothHinweis = "Bluetooth — ausgeschaltet" + adapterZeile;
                return;
            }

            if (!stand.HatGeraete)
            {
                BluetoothHinweis = "Bluetooth — an, kein Gerät angemeldet" + adapterZeile;
                return;
            }

            BluetoothHinweis = $"Bluetooth — {stand.Geraete.Count} angemeldet\n"
                               + Aufzaehlung(stand.Geraete);

            if (stand.Eingabegeraete.Count > 0)
            {
                BluetoothHinweis += "\nEingabegerät darunter (kann tippen und klicken): "
                                    + string.Join(", ", stand.Eingabegeraete);
            }

            BluetoothHinweis += adapterZeile;
        }

        /// <summary>
        /// Schlusszeilen des Tooltips zum eigenen Adapter: Bluetooth-Version und
        /// Treiberdatum, bei altem Treiber mit Hinweis.
        ///
        /// Die Version allein sagt über die Sicherheit wenig — KNOB, BIAS und BLUFFS stecken
        /// im Protokoll und treffen 4.2 bis 5.4 gleichermassen. Was ein alter Chip hat, ein
        /// neuer nicht: Der Hersteller liefert keine Firmware mehr, und die kommt nur mit
        /// dem Treiber. Deshalb schlägt der Hinweis am Treiberdatum an, nicht an der Version.
        /// Die Fläche und das Zeichen bleiben für „was hängt dran" reserviert; den alten
        /// Treiber meldet nur der kleine Punkt, rot bei eingeschaltetem, grau bei
        /// ausgeschaltetem Bluetooth.
        /// </summary>
        private static string AdapterZeile(BluetoothAdapter? adapter, bool ausgeschaltet)
        {
            if (adapter is null)
            {
                return string.Empty;
            }

            var teile = new System.Collections.Generic.List<string> { adapter.Name };

            if (adapter.Version is not null)
            {
                teile.Add("Bluetooth " + adapter.Version);
            }

            if (adapter.TreiberDatum is DateTime datum)
            {
                teile.Add($"Treiber vom {datum:dd.MM.yyyy}");
            }

            string zeile = "\n\nAdapter: " + string.Join(" · ", teile);

            if (IstTreiberAlt(adapter) && ausgeschaltet)
            {
                zeile += "\nDer Treiber ist über zwei Jahre alt. Solange Bluetooth ausgeschaltet "
                         + "ist, spielt das keine Rolle.";
            }
            else if (IstTreiberAlt(adapter))
            {
                zeile += "\nDer Treiber ist über zwei Jahre alt. Sicherheitskorrekturen für den "
                         + "Funkchip kommen nur mit dem Treiber — beim Hersteller nachsehen, ob es "
                         + "einen neueren gibt. Gibt es keinen mehr, Bluetooth ausgeschaltet lassen, "
                         + "solange es nicht gebraucht wird.";
            }

            return zeile;
        }

        /// <summary>
        /// Treiber älter als zwei Jahre. Unterstützte Chips bekommen mehrmals im Jahr neue
        /// Treiber; wer zwei Jahre keinen bekommen hat, bekommt meist keinen mehr.
        /// </summary>
        private static bool IstTreiberAlt(BluetoothAdapter? adapter) =>
            adapter?.TreiberDatum is DateTime datum && datum < DateTime.Today.AddYears(-2);

        /// <summary>
        /// Geräteliste für den Tooltip: je Zeile eines, höchstens sechs.
        ///
        /// Durch Kommas getrennt in einer Zeile liefe der Tooltip schon mit ein paar
        /// angemeldeten Geräten quer über den Bildschirm. Untereinander bleibt er schmal, und die Obergrenze hält ihn auch dann kurz, wenn jemand seine
        /// halbe Wohnung gekoppelt hat.
        /// </summary>
        private static string Aufzaehlung(System.Collections.Generic.IReadOnlyList<string> namen)
        {
            const int hoechstens = 6;

            var zeilen = namen.Take(hoechstens).Select(n => "· " + n).ToList();

            if (namen.Count > hoechstens)
            {
                zeilen.Add($"· … und {namen.Count - hoechstens} weitere");
            }

            return string.Join("\n", zeilen);
        }

        #region UI_Output
        [ObservableProperty]
        public partial int OriginalImageWidth { get; set; } = -1;
        [ObservableProperty]
        public partial int OriginalImageHeight { get; set; } = -1;
        #endregion






        public AufgabeViewModel()
        {
            // FileSystemWatcher im Hintergrund vorwärmen.
            //
            // Beim ersten Drop einer Sitzung lud .NET mitten in der Auswahl
            // System.IO.FileSystem.Watcher.dll nach — sichtbar im Ausgabefenster, und
            // der Ladevorgang lag im UI-Faden, weil UeberwacheIndexDatei den Wächter
            // dort erzeugt. Ein Bruchteil des ersten Ruckelns geht darauf.
            //
            // Einmal anfassen und wegwerfen genügt: Danach ist die Assembly geladen,
            // und der echte Wächter entsteht ohne Nachlad. Kein Pfad, kein
            // EnableRaisingEvents — dieses Exemplar überwacht nichts.
            //
            // Fehler still: Es ist reine Vorsorge. Klappt sie nicht, lädt die Assembly
            // eben beim ersten Drop.
            _ = Task.Run(() =>
            {
                try
                {
                    using var vorwaermer = new System.IO.FileSystemWatcher();
                }
                catch
                {
                }
            });

            _geraeteTimer = new System.Windows.Threading.DispatcherTimer
            {
                Interval = TimeSpan.FromSeconds(2)
            };
            _geraeteTimer.Tick += GeraeteTimerTick;
            _geraeteTimer.Start();
            GeraeteTimerTick(null, EventArgs.Empty);

            // Zurück aus einer anderen Anwendung: Dort kann der Ordner gelöscht worden
            // sein, meist im Explorer. Ohne diese Prüfung fiele das erst beim Blättern
            // auf — die Sprungbremse in EntferneVerschwundenesBild räumt Bild für Bild,
            // und man müsste sich bis zum leeren Zustand durchklicken. Die Prüfung läuft im
            // Hintergrund und ändert nur etwas, wenn wirklich Dateien fehlen.
            if (Application.Current is { } anwendung)
            {
                anwendung.Activated += (_, _) => _ = PruefeListeAufVerschwundeneDateienAsync(sofort: true);
            }

            ocAufgabens = new ObservableCollection<MeinBildchen>();

            // Ändert sich die Bilderliste, ist der Schnell-Listen-Cache veraltet.
            ocAufgabens.CollectionChanged += (_, e) =>
            {
                _bildListeVeraltet = true;
                _ordnerEinheitVeraltet = true;

                // Nur beim kompletten Neuaufbau — anderer Ordner — den Vorrat wegwerfen.
                //
                // Beim Verschieben einzelner Bilder bleibt er gültig: Er ist nach Pfad
                // geschlüsselt, ein verschobenes Bild hat einen neuen, und sein alter
                // Eintrag wird nie mehr getroffen und fällt von selbst hinten heraus. Ihn
                // hier zu leeren hiesse, ausgerechnet im Sortierlauf jedes folgende Bild
                // wieder von der Platte zu holen.
                if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                {
                    VorratLeeren();
                }
            };

            // Sortierweise aus der letzten Sitzung — vor dem Vergleicher, denn der merkt
            // sich die Weise, die er bei seiner Erzeugung vorfindet.
            //
            // Der Setter setzt über OnSortierenWieExplorerChanged den Standard des
            // Vergleichers; die Ansicht rührt er hier noch nicht an, es gibt sie ja noch
            // nicht.
            SortierenWieExplorer = Einstellungen.SortierenWieExplorer;
            ClipVorladen = Einstellungen.ClipVorladen;

            AufgabenView = CollectionViewSource.GetDefaultView(ocAufgabens) as ListCollectionView;
            AufgabenView.SortDescriptions.Clear();
            AufgabenView.CustomSort = new NaturalStringComparer();

            AufgabenView.Filter += PersonViewSource_Filter;

            // Erkannten Text zum jeweils angezeigten Bild nachziehen.
            //
            // Bewusst hier und nicht im Setter von SelectedBildchen: Das Bild wechselt
            // auch über die Pfeiltasten, die Miniaturleiste und die Trefferliste, und
            // die gehen alle über die Ansicht, nicht über die Eigenschaft. CurrentChanged
            // ist die eine Stelle, an der jeder dieser Wege vorbeikommt.
            AufgabenView.CurrentChanged += (s, e) => OcrVolltextAnfordern();

            // Aus demselben Grund hier: Jeder Weg zum nächsten Bild zeigt sofort, was
            // davon schon im Speicher liegt. Siehe AufgabeViewModel.Schnellblättern.cs.
            AufgabenView.CurrentChanged += (s, e) => SchnellvorschauZeigen();

            // Die erkannten Begriffe gehören zum gewählten Bild, auch nach dem Blättern.
            AufgabenView.CurrentChanged += (s, e) => BegriffeNachführen();

            // Ob „Zurück" erst zum zuletzt angesprungenen Bild führt, hängt am gewählten Bild.
            AufgabenView.CurrentChanged += (s, e) => BildVerlaufAnzeigeNachführen();

            // Warte-Indikator der Vollbildansicht an das Bildladen hängen.
            WarteAnzeigeAnkoppeln();

            // Welche der bekannten Indexordner noch da sind, im Hintergrund nachsehen.
            _ = PruefeIndexOrdnerAsync();

        }

        /// <summary>
        /// Sperrt nur bei einem echten langen Vorgang, nicht beim Laden des Bildes.
        /// Das Bildladen setzt ebenfalls <c>PrüfungLäuft</c>; hinge der Pfeil daran,
        /// fiele jeder Druck während des Ladens weg. Beim schnellen Klicken war das
        /// die Mehrzahl. Was beim Blättern über ein noch ladendes Bild hinweg zu
        /// sehen ist, regelt AufgabeViewModel.Schnellblättern.cs.
        /// </summary>
        private bool CanExecuteBildNachLinksCommand()
        {
            return !PruefungOhneBildladen
                    && AufgabenView != null
                    && AufgabenView.CurrentPosition > 0;

        }


        [RelayCommand(CanExecute = nameof(CanExecuteBildNachLinksCommand))]
        private void CommandExecuteBildLinks()
        {

            // Copilot Code

            // 422


            if (AufgabenView.CurrentPosition < 0)
            {
                return;
            }

            // Hier stand eine Existenzprüfung des aktuellen Bildes, die bei jedem
            // Blätterschritt auf die Platte ging — im UI-Faden. Schlief die Platte, kostete
            // allein das die ganze Anlaufzeit, und zwar auch dann, wenn alle Dateien da
            // waren. Verschwundene Dateien fallen jetzt dort auf, wo sie ohnehin auffallen:
            // beim Laden des Bildes, siehe EntferneVerschwundenesBild.

            // Kein aktuelles Element → nichts zu tun
            if (AufgabenView.CurrentPosition <= 0 || AufgabenView.Count == 0)
            {
                return;
            }

            // Eine eindeutige Ausgangsposition
            int startIndex = AufgabenView.CurrentPosition;

            // Der Vorauslauf soll dorthin arbeiten, wo man gerade hingeht.
            _blätterRichtung = -1;

            // Nach links suchen: startIndex - 1 → 0
            for (int i = startIndex - 1; i >= 0; i--)
            {
                if (AufgabenView.GetItemAt(i) is MeinBildchen mb &&
                    mb.BildFürLinks == false)
                {
                    AufgabenView.MoveCurrentToPosition(i);
                    return;
                }
            }

            // Falls links nichts mehr existiert → erstes Bild anzeigen
            if (AufgabenView.Count > 0)
            {
                AufgabenView.MoveCurrentToFirst();
            }


        }


        /// <summary>
        /// Zweite Sicherung gegen den Stillstand bei Position -1: Gibt es überhaupt Bilder
        /// und steht die Ansicht auf keinem, führt der Pfeil nach rechts zum ersten.
        ///
        /// <c>CurrentPosition &lt; 0</c> muss deshalb erlaubt bleiben. Verlangt diese
        /// Bedingung <c>&gt;= 0</c>, ist -1 eine Sackgasse — der Pfeil nach links verlangt
        /// <c>&gt; 0</c>, also sperren dann beide Richtungen.
        ///
        /// Das Bildladen sperrt nicht — Begründung bei CanExecuteBildNachLinksCommand.
        /// </summary>
        private bool CanExecuteBildNachRechtsCommand()
        {
            return !PruefungOhneBildladen
                 && AufgabenView != null
                 && AufgabenView.Count > 0
                 && (AufgabenView.CurrentPosition < 0
                     || AufgabenView.CurrentPosition < AufgabenView.Count - 1);
        }



        [RelayCommand(CanExecute = nameof(CanExecuteBildNachRechtsCommand))]
        private void CommandExecuteBildNachRechts()
        {
            // Copilot Code


            // Existenzprüfung entfernt — Begründung siehe CommandExecuteBildLinks.

            if (AufgabenView.Count == 0)
            {
                return;
            }

            // Kein aktuelles Element: zum ersten Bild, nicht bloss return. Ein return
            // macht die Position -1 endgültig — sie löst sich weder durch Blättern noch
            // durch Warten auf.
            if (AufgabenView.CurrentPosition < 0)
            {
                AufgabenView.MoveCurrentToFirst();
                return;
            }


            // Ausgangsposition festhalten (eine einzige Index-Wahrheit)
            int startIndex = AufgabenView.CurrentPosition;

            // Der Vorauslauf soll dorthin arbeiten, wo man gerade hingeht.
            _blätterRichtung = 1;

            // Nächstes Bild suchen, das noch nicht "für Links" markiert ist
            for (int i = startIndex + 1; i < AufgabenView.Count; i++)
            {
                if (AufgabenView.GetItemAt(i) is MeinBildchen mb &&
                    mb.BildFürLinks == false)
                {
                    AufgabenView.MoveCurrentToPosition(i);
                    return;
                }
            }

            // Falls rechts kein passendes Bild mehr existiert → letztes anzeigen
            if (AufgabenView.Count > 0)
            {
                AufgabenView.MoveCurrentToLast();
            }
        }


        /// <summary>
        /// Wie oft hintereinander schon zum nächsten Bild weitergesprungen wurde, weil die
        /// Datei fehlte. Zurückgesetzt, sobald ein Bild wieder lädt.
        /// </summary>
        private int _verschwundenHintereinander;

        /// <summary>Ab hier nicht mehr weiterspringen — der Hintergrundlauf räumt ohnehin auf.</summary>
        private const int MaxVerschwundenHintereinander = 3;

        /// <summary>
        /// Nimmt das eine Bild aus der Liste, dessen Datei beim Laden nicht mehr da war,
        /// und geht zum nächsten. Stösst zugleich den Hintergrundlauf an, der den Rest der
        /// Liste nachsieht.
        ///
        /// Hier fällt eine verschwundene Datei ohne zusätzlichen Plattenzugriff auf: Der
        /// Ladeweg muss sie ohnehin öffnen. Kein Blätterschritt fragt deshalb
        /// vorsorglich nach.
        ///
        /// Die Sprungbremse ist für den Fall, dass jemand den ganzen Ordner gelöscht hat:
        /// Ohne sie ginge das Weiterspringen durch die komplette Liste, jedes Mal mit einem
        /// neuen Ladeversuch. Nach ein paar Fehlgriffen wird nur noch entfernt und der
        /// Aufräumlauf abgewartet.
        /// </summary>
        private void EntferneVerschwundenesBild(string pfad)
        {
            var bildchen = OcAufgabens.FirstOrDefault(
                b => string.Equals(b.BName, pfad, StringComparison.OrdinalIgnoreCase));

            bool weiterspringen = _verschwundenHintereinander < MaxVerschwundenHintereinander;
            _verschwundenHintereinander++;

            if (bildchen is not null)
            {
                // Einzeln entfernen, nicht Liste leeren und neu füllen: Die Ansicht rückt
                // dabei von selbst auf den Nachbarn und behält ihre Position.
                OcAufgabens.Remove(bildchen);
            }
            else if (weiterspringen)
            {
                AufgabenView?.MoveCurrentToNext();
            }

            // Am Ende der Liste bleibt die Ansicht sonst hinter dem letzten Eintrag stehen.
            if (AufgabenView is { IsCurrentAfterLast: true } view && OcAufgabens.Count > 0)
            {
                view.MoveCurrentToLast();
            }

            if (weiterspringen)
            {
                _ = PruefeListeAufVerschwundeneDateienAsync();
                LadeAktuellesBildNach();
                return;
            }

            // Sprungbremse erreicht: nicht länger Bild für Bild weitertasten, sondern die
            // Liste in einem Zug durchsehen — und erst danach nachladen.
            //
            // Das Nachladen fehlte hier. Der Eintrag war entfernt, die Ansicht auf den
            // Nachbarn gerückt, das grosse Bild aber blieb beim vorigen stehen. Sichtbar
            // wurde das, sobald im Explorer mehrere verstreute Bilder gelöscht wurden: Ab
            // dem vierten Fehlgriff zeigten Miniaturleiste und grosses Bild zwei
            // verschiedene Dateien.
            _ = SaeubereListeUndLadeNachAsync();
        }

        /// <summary>
        /// Erst die ganze Liste säubern, dann einmal nachladen. Nach dem Durchlauf steht
        /// die Ansicht auf einem Eintrag, den es wirklich gibt — der Ladeversuch trifft
        /// also, statt die nächste Runde des Weitertastens auszulösen.
        /// </summary>
        private async Task SaeubereListeUndLadeNachAsync()
        {
            await PruefeListeAufVerschwundeneDateienAsync(sofort: true);
            LadeAktuellesBildNach();
        }

        /// <summary>
        /// Stösst das Laden des gerade gewählten Bildes von Hand an.
        ///
        /// Nötig, weil der Auswahlwechsel beim Entfernen eines Eintrags auf ein CanExecute
        /// trifft, das gerade false ist: Der Ladebefehl lässt keinen zweiten Lauf zu,
        /// solange der erste arbeitet, und die Meldung geht ins Leere. Sichtbar war das als
        /// „Eintrag verschwindet, Anzeige bleibt beim alten Bild stehen".
        ///
        /// Deshalb über den Dispatcher mit niedriger Priorität: Bis dahin ist der laufende
        /// Befehl beendet und lässt den nächsten zu.
        /// </summary>
        private void LadeAktuellesBildNach()
        {
            Application.Current?.Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    if (CommandExecuteKleinesBildGrossesBildLadenCommand.CanExecute(null))
                    {
                        CommandExecuteKleinesBildGrossesBildLadenCommand.Execute(null);
                    }
                }),
                System.Windows.Threading.DispatcherPriority.Background);
        }

        private bool _pruefeVerschwundeneLaeuft;
        private DateTime _letztePruefungVerschwundene = DateTime.MinValue;

        /// <summary>
        /// Wartezeit zwischen zwei Aufräumläufen. Ohne sie liefe bei einem geleerten Ordner
        /// mit jedem Fehlgriff ein neuer Durchlauf über die ganze Liste.
        /// </summary>
        private static readonly TimeSpan PauseZwischenAufraeumlaeufen = TimeSpan.FromSeconds(10);

        /// <summary>
        /// Sieht die ganze Liste durch und entfernt Einträge, deren Datei es nicht mehr
        /// gibt — etwa weil sie im Explorer gelöscht wurde, während die Anwendung lief.
        ///
        /// Geprüft wird im Hintergrund, nicht im UI-Faden. Entfernt wird einzeln, nie
        /// über <c>Clear()</c> mit Neubefüllen: <c>Clear()</c> setzt die Ansicht auf −1,
        /// und bei −1 sperren beide Blätterbefehle — wer eine Datei im Explorer löschte
        /// und dann blätterte, stand fest.
        /// </summary>
        /// <param name="sofort">
        /// Übergeht die Wartezeit zwischen zwei Läufen. Gesetzt, wenn das Weitertasten
        /// aufgegeben hat: Dann ist dieser Durchlauf die einzige Stelle, die den Zustand
        /// noch klärt, und zehn Sekunden zu warten hiesse zehn Sekunden lang ein Bild zu
        /// zeigen, das nicht zur Auswahl gehört.
        /// </param>
        private async Task PruefeListeAufVerschwundeneDateienAsync(bool sofort = false)
        {
            if (_pruefeVerschwundeneLaeuft
                || (!sofort && DateTime.UtcNow - _letztePruefungVerschwundene < PauseZwischenAufraeumlaeufen))
            {
                return;
            }

            _pruefeVerschwundeneLaeuft = true;

            try
            {
                // Momentaufnahme der Pfade: Die Liste darf sich während der Prüfung ändern,
                // und die Sammlung selbst gehört dem UI-Faden.
                var pfade = OcAufgabens.Select(b => b.BName).ToList();

                // Die Rückgängig-Datei liegt in der Ablage und steht deshalb nicht in der
                // Liste. Im Explorer gelöscht oder zurückgeschoben, zeigte
                // IC_RückgängigVorher sie trotzdem weiter an.
                string vorher = BildchenVorher;

                var (fehlende, vorherWeg) = await Task.Run(() =>
                {
                    var weg = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

                    foreach (var p in pfade)
                    {
                        if (!string.IsNullOrEmpty(p) && !File.Exists(p))
                        {
                            weg.Add(p);
                        }
                    }

                    return (weg, !string.IsNullOrEmpty(vorher) && !File.Exists(vorher));
                });

                // Nur leeren, wenn während der Prüfung nicht schon ein neues Bild
                // verschoben wurde — das gehört dann nicht zu diesem Befund.
                if (vorherWeg && BildchenVorher == vorher)
                {
                    CLconverterStringZuKleinemImage.InvalidateCache(vorher);
                    BildchenVorher = string.Empty;
                }

                if (fehlende.Count == 0)
                {
                    return;
                }

                // Womit die Ansicht in den Durchlauf geht. Danach der Vergleich: Nur wenn
                // sich das aktuelle Element geändert hat, muss das grosse Bild nachziehen.
                object? vorherAktuell = AufgabenView?.CurrentItem;

                // Alles weg — der ganze Ordner wurde gelöscht: in einem Zug leeren. Einzeln
                // entfernt fror die Oberfläche bei einem Ordner mit gut tausend Bildern
                // zwei bis vier Sekunden ein; jedes Remove zog Ansicht, Miniaturleiste und
                // Auswahl einzeln nach. Der Einwand gegen Clear() oben — Position −1
                // sperrt das Blättern — gilt bei leerer Liste nicht, es gibt nichts zu
                // blättern.
                if (OcAufgabens.All(b => fehlende.Contains(b.BName)))
                {
                    OcAufgabens.Clear();
                }
                else
                {
                    foreach (var bildchen in OcAufgabens.Where(b => fehlende.Contains(b.BName)).ToList())
                    {
                        OcAufgabens.Remove(bildchen);
                    }
                }

                // Steht die Ansicht danach hinter dem Ende, zurück auf das letzte Bild.
                if (AufgabenView is { IsCurrentAfterLast: true } view && OcAufgabens.Count > 0)
                {
                    view.MoveCurrentToLast();
                }

                // Nichts mehr übrig — der ganze Ordner wurde gelöscht. Dann gibt es keinen
                // Eintrag, den das Nachladen zeigen könnte, und die Bildfläche behielte das
                // letzte Bild. Dieselben Nachläufer wie beim Neu-Einlesen eines
                // verschwundenen Ordners.
                if (OcAufgabens.Count == 0)
                {
                    LeereBildAnzeige();
                    OriginalBildVerwerfen();
                    PruefeAktuellerOrdnerIndiziert();
                    LadeWasserzeichenBefunde(null);
                    AktualisiereZeitleiste();
                    return;
                }

                // War das angezeigte Bild unter den entfernten, steht die Auswahl jetzt auf
                // einem anderen Eintrag — das grosse Bild aber noch beim alten. Von selbst
                // holt es das nicht nach: Der Auswahlwechsel kommt aus dem Entfernen, nicht
                // aus einem Klick, und trifft je nach Zeitpunkt auf einen belegten
                // Ladebefehl.
                if (!ReferenceEquals(vorherAktuell, AufgabenView?.CurrentItem))
                {
                    LadeAktuellesBildNach();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }
            finally
            {
                _letztePruefungVerschwundene = DateTime.UtcNow;
                _pruefeVerschwundeneLaeuft = false;
            }
        }





        private bool PersonViewSource_Filter(object obj)
        {
            //throw new NotImplementedException();

            InnerZählerCount++;

            var aufgabe = obj as MeinBildchen;
            if (aufgabe == null)
            {
                return false;
            }
            else
            {
                if (string.IsNullOrEmpty(FilterText))
                {
                    return true;
                    //if (AufgabenView.CurrentPosition == -1)
                    //{
                    //    return true;
                    //}

                }
                else
                {
                    // Nur der Dateiname mit Endung, nicht der ganze Pfad.
                    //
                    // Mit BName wurde der volle Pfad durchsucht, und damit traf jeder
                    // Ordnername mit: In C:\Bilder\Künstler\kein_Fav\ lieferte die Eingabe
                    // „kein" sämtliche Bilder des Ordners, obwohl kein einziger Dateiname
                    // das Wort enthält. Dasselbe galt für den Laufwerksbuchstaben und den
                    // Künstlernamen — nach dem zu filtern ergab nie eine Auswahl, sondern
                    // liess immer alles stehen.
                    string dateiname = Path.GetFileName(aufgabe.BName) ?? string.Empty;
                    return dateiname.IndexOf(FilterText, StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
        }

        private ObservableCollection<MeinBildchen> ocAufgabens { get; set; }







        /// <summary>
        /// Drop durch den Nutzer (IFileDragDropTarget). Die Suchtreffer bleiben stehen, auch
        /// wenn dabei der Ordner wechselt.
        /// </summary>
        public Task OnFileDrop(string[] filepaths)
        {
            // Ein eigener Drop ist ein neuer Ausgangspunkt — der Rückweg zum vorigen entfällt.
            AusgangsBildPfad = string.Empty;
            return OnFileDrop(filepaths, vomNutzer: true);
        }

        /// <summary>
        /// Erklärt, warum eine abgelegte Datei nicht angezeigt wird — für BRD_MeldungKarte.
        ///
        /// Die Liste der Endungen kommt von der Prüfung selbst und wird nicht zweitgeschrieben:
        /// Kommt dort ein Format dazu, steht es sofort in der Meldung.
        ///
        /// Der Ordner-Fall ist eigens genannt, weil er der wahrscheinlichste Fehlgriff ist.
        /// Ein Ordner hat keine Endung, und „Datei ohne Endung kann nicht angezeigt werden"
        /// hätte niemandem geholfen.
        /// </summary>
        private static string MeldungNichtAnzeigbar(string pfad, string[] endungen)
        {
            string erlaubt = string.Join(", ", endungen.Select(e => e.TrimStart('.').ToUpperInvariant()));

            if (Directory.Exists(pfad))
            {
                return $"Das ist ein Ordner – ziehe eine Bilddatei hierher ({erlaubt}).";
            }

            string endung = Path.GetExtension(pfad).TrimStart('.');
            string was = string.IsNullOrEmpty(endung)
                ? "Eine Datei ohne Endung"
                : endung.ToUpperInvariant() + "-Dateien";

            return $"{was} kann diese Anwendung nicht anzeigen. Möglich sind {erlaubt}.";
        }

        /// <param name="vomNutzer">
        /// True für den Drop des Nutzers, False für interne Aufrufe (Suchtreffer aus einem
        /// anderen Ordner öffnen, Neu-Einlesen). Intern merkt sich ein Ordnerwechsel den
        /// Ausgangsordner als Rückweg (<c>AusgangsBildPfad</c>).
        /// </param>
        /// <remarks>
        /// Setzt nur den Warte-Schalter und ruft <see cref="OnFileDropKern"/>. Getrennt,
        /// weil der Kern an einem Dutzend Stellen mit <c>return</c> aussteigt — ein
        /// try/finally darum ist die einzige Fassung, bei der der Schalter auf jedem
        /// dieser Wege wieder fällt.
        /// </remarks>
        private async Task OnFileDrop(string[] filepaths, bool vomNutzer)
        {
            OrdnerEinlesenLäuft = true;
            try
            {
                await OnFileDropKern(filepaths, vomNutzer);
            }
            finally
            {
                OrdnerEinlesenLäuft = false;
            }
        }

        private async Task OnFileDropKern(string[] filepaths, bool vomNutzer)
        {
            // 1570

            //throw new NotImplementedException();

            if (filepaths == null)
            {
                return;
            }

            InnerZählerCount++;

            // Mehrfachauswahl: Der Zweig darunter greift nur bei genau einer Datei.
            // Gezogen wird aber gern mit Strg mehreres auf einmal, und ohne diesen Fall
            // täte die Anwendung schlicht nichts.
            //
            // Eine Datei genügt: Eingelesen wird ohnehin ihr ganzer Ordner. Deshalb die
            // Bitte statt einer stillen Auswahl der ersten Datei — die wäre geraten, und
            // bei Dateien aus zwei Ordnern läge die Wahl daneben.
            if (filepaths.Length > 1)
            {
                LabelDropContent =
                    $"{filepaths.Length} Dateien – bitte nur ein Bild ziehen. Der ganze Ordner wird geladen.";
                return;
            }

            if (filepaths.Length == 1)
            {
                // Unterstützte Bildformate
                var extensions = new[] { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" };

                var fullDateiName = filepaths[0];

                if (string.IsNullOrEmpty(fullDateiName))
                {
                    return;
                }

                // Nachschauen ob es eine pdf ist
                if (!extensions.Contains(Path.GetExtension(fullDateiName).ToLower()))
                {
                    LabelDropContent = MeldungNichtAnzeigbar(fullDateiName, extensions);
                    //KnalNenFehlerSoundRein();
                    return;
                }

                // !fullDateiName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)

                // Vor dem Überschreiben von DropDateiName prüfen, ob der Ordner wechselt.
                // Nur dann sind die alten Suchtreffer hinfällig; beim erneuten Drop aus
                // demselben Ordner bleiben sie brauchbar.
                string? alterOrdner = string.IsNullOrEmpty(DropDateiName)
                    ? null : Path.GetDirectoryName(DropDateiName);
                string? neuerOrdner = Path.GetDirectoryName(fullDateiName);
                bool ordnerWechselt = !string.Equals(alterOrdner, neuerOrdner, StringComparison.OrdinalIgnoreCase);

                if (ordnerWechselt)
                {
                    // Rückgängig gehört zum Ordner, aus dem verschoben wurde. Nach dem
                    // Wechsel zeigte IC_RückgängigVorher weiter das Bild aus dem alten
                    // Ordner, und BTN_VerschieberRückgängigMachen hätte es dorthin
                    // zurückgeholt — in eine Liste, die gar nicht mehr geladen ist.
                    // Beim Neu-Einlesen desselben Ordners bleibt es stehen.
                    BildchenVorher = string.Empty;

                    // Die Meldungen im IndexSuchPanel gehören zum Ordner, nicht zur Sitzung.
                    // Nach dem Indexieren von kein_Fav und BTN_OrdnerEineEbeneHoch stand
                    // über dem nicht indexierten Ordner darüber weiter „Fertig: 93 Bilder
                    // indexiert." — Wasserzeichen und OCR ziehen ihre Zeile schon selbst
                    // nach (BefundeVorbereiten, MeldeOcrBestand), diese drei nicht.
                    //
                    // Die Indexzeilen auch bei internen Aufrufen (Suchtreffer aus einem
                    // anderen Ordner öffnen): Der Indexbefund des vorigen Ordners stimmt
                    // dort ebenso wenig.
                    //
                    // Nicht während des Indexierens: Dann ist IndexFortschrittText der
                    // laufende Fortschritt und steht zugleich in der Kopfleiste.
                    if (!IndexLaeuft)
                    {
                        IndexFortschrittText = string.Empty;
                        IndexAnzahlText = string.Empty;
                    }

                    // Die Trefferliste bleibt beim Ordnerwechsel stehen, samt „12 Treffer für …",
                    // wie bei jedem anderen Bildwechsel. Gehört sie zu einem anderen Bild,
                    // färbt PruefeSuchFrageBild sie bernsteinfarben. Ein Klick auf einen
                    // Treffer öffnet dessen Ordner — wie bei einer Suche über mehrere Ordner.
                    if (!vomNutzer && string.IsNullOrEmpty(AusgangsBildPfad) && !string.IsNullOrEmpty(DropDateiName))
                    {
                        // Intern weg aus dem Ordner (Treffer geöffnet, Ansicht aktualisiert):
                        // Woher man kam, bleibt als Rückweg stehen.
                        AusgangsBildPfad = DropDateiName;
                    }
                }

                // Leeren statt den Dateinamen zu setzen: Der steht in der Statuszeile
                // unter dem Bild. Nicht einfach weglassen — sonst bliebe hier die Meldung
                // des vorigen Vorgangs stehen, etwa eine alte Restzeit oder „nix .jpg".
                LabelDropContent = string.Empty;
                DropDateiName = fullDateiName;
                ListeIstUebernommen = false;   // ab hier steht wieder ein ganzer Ordner in der Liste

                // Zeitmessung der Drop-Strecke, Ausgabe ins Debug-Fenster.
                //
                // Der Warte-Ring stockt, wenn der UI-Faden länger als ein Bildaufbau am
                // Stück belegt ist. Wo das passiert, ist von aussen nicht zu sehen: In
                // dieser Strecke stecken fünf Abschnitte, die es sein könnten. Also
                // messen statt raten.
                //
                // Debug.WriteLine trägt [Conditional("DEBUG")] — im Release fallen die
                // Aufrufe weg, die Stoppuhr bleibt und kostet nichts Messbares.
                var dropUhr = Stopwatch.StartNew();
                long dropMarke = 0;

                void DropTakt(string abschnitt)
                {
                    long jetzt = dropUhr.ElapsedMilliseconds;
                    Debug.WriteLine($"[Drop] {abschnitt}: {jetzt - dropMarke} ms");
                    dropMarke = jetzt;
                }

                // Das abgelegte Bild sofort zeigen, bevor der Ordner durchlaufen wird.
                //
                // Sonst steht die Bildfläche vom Leeren der Liste bis zum Ende des
                // Einlesens leer da. Das ist kein Platzhalter: Es ist genau das Bild, das
                // gleich ausgewählt wird – nur in der 100-Pixel-Stufe, die die Ladestrecke
                // ohnehin als erstes erzeugt. Kurz darauf ersetzt sie es durch das grosse.
                //
                // Fehler hier bewusst still: Ist die Datei unlesbar, meldet das die
                // reguläre Ladestrecke gleich danach.
                try
                {
                    DisplayImage = await Task.Run(() => MieneServices.CreateBitmap(fullDateiName, 100));
                }
                catch
                {
                    // Vorschau ist nur Beiwerk – das Einlesen läuft trotzdem weiter.
                }

                DropTakt("Vorschau");

                ocAufgabens.Clear();
                OnPropertyChanged(nameof(CountBildchenFürLinks));

                // Über die interface Files einlesen
                var cl = new Files.CLdateienEnlesen();

                // Erst im Hintergrund sammeln, dann wie gehabt einfügen.
                //
                // Directory.EnumerateFiles liefert träge – die Platte wird erst beim
                // Durchlaufen gelesen. Ohne Task.Run lag diese Arbeit im UI-Faden, und bei
                // tausenden Dateien auf einer langsamen Platte stand die Oberfläche
                // sekundenlang. Ein Task.Yield hilft dagegen nicht: Es verlagert nichts,
                // sondern stellt die Fortsetzung nur zurück in die Dispatcher-Warteschlange.
                //
                // Bewusst nur dieser eine Eingriff: Die Schleife darunter bleibt Zeile für
                // Zeile die alte. Sie fügt weiter einzeln in die laufende Ansicht ein, und
                // damit bleibt auch erhalten, dass beim ersten Bild das aktuelle Element
                // gesetzt wird – daran hängt die Anzeige.
                string ordner = Path.GetDirectoryName(fullDateiName)!;

                // Den Ordner erst wiederfinden, bevor er gelesen wird.
                //
                // Zwischen dem Einlesen und dem Neu-Einlesen kann er verschwunden sein:
                // im Explorer gelöscht, Wechseldatenträger abgezogen, Netzpfad getrennt.
                // Directory.EnumerateFiles wirft dann DirectoryNotFoundException. Die kam
                // aus einem AsyncRelayCommand, den niemand abfing, und riss die ganze
                // Anwendung mit — nachgestellt mit: Bilder nach kein_Fav verschieben, den
                // Ordner im Explorer löschen, BTN_BilderAktualisieren drücken.
                //
                // Die Liste ist oben schon geleert; das bleibt so, denn es gibt wirklich
                // nichts mehr zu zeigen. Nur die Bildfläche muss mit — dort stünde sonst
                // weiter das Bild aus dem gelöschten Ordner.
                if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner))
                {
                    LabelDropContent = $"Diesen Ordner gibt es nicht mehr: {ordner}";

                    AlterDropCount = 0;
                    AufgabenView.Refresh();
                    LeereBildAnzeige();

                    // Dieselben Nachläufer wie am Ende des Normalfalls, damit nichts vom
                    // vorigen Ordner stehen bleibt: Index-Zustand, Wasserzeichen-Befunde
                    // und Zeitleiste beziehen sich sonst weiter auf den verschwundenen.
                    PruefeAktuellerOrdnerIndiziert();
                    LadeWasserzeichenBefunde(null);
                    AktualisiereZeitleiste();
                    return;
                }

                var dateies = await Task.Run(async () =>
                {
                    var liste = new System.Collections.Generic.List<string>();

                    await foreach (var datei in cl.DateienEinlesenAsync(ordner, false))
                    {
                        liste.Add(datei);
                    }

                    return liste;
                });

                DropTakt($"Dateiliste ({dateies.Count} Einträge)");

                // Warum nicht mehr Task.Yield je Datei:
                //
                // Task.Yield stellt die Fortsetzung über den Dispatcher zu — mit
                // DispatcherPriority.Normal (9). Zeichnen (Render, 7) und Eingaben
                // (Input, 5) stehen darunter und kommen erst dran, wenn die
                // Warteschlange leer ist. Die Schleife legte also ununterbrochen
                // Normal-Aufträge nach und verhungerte damit genau das, wofür das
                // Yield gedacht war: Die Oberfläche stand ein bis zwei Sekunden still,
                // sichtbar daran, dass der Hinweis „Bild hier ablegen" noch dastand,
                // obwohl scdd_Drop ihn längst auf Collapsed gesetzt hatte.
                //
                // Dispatcher.Yield(Input) reiht sich unter Render (7) ein: Zeichnen,
                // Binden und Layout kommen vor der Fortsetzung dran, gewartete
                // Mauseingaben liegen gleichauf und werden der Reihe nach bedient.
                // Je Unterbrechung kommt damit mehr durch als beim alten Task.Yield,
                // nicht weniger — alles Höherwertige wird davor abgearbeitet.
                //
                // Nicht Background (4): Von dort aus müsste die Schleife zusätzlich
                // hinter jeder Leerlaufarbeit warten und im ungünstigsten Fall je
                // Unterbrechung einen ganzen Bildaufbau — der Ladevorgang würde
                // spürbar länger. Input hält die Anzeige frei, ohne das Einlesen
                // auszubremsen.
                //
                // Takt statt je Datei: 25 ms sind kürzer als ein Bildaufbau bei
                // 30 Hz, die Anzeige wirkt also durchgehend flüssig, und die Zahl
                // der Unterbrechungen hängt an der Dauer statt an der Dateimenge.
                //
                // Einzeln einfügen, damit beim ersten Bild das aktuelle Element
                // gesetzt wird.
                //
                // Das Yield nicht streichen und nicht stapelweise einfügen: Ohne Yield
                // pumpt der Dispatcher überhaupt nicht mehr, das Fenster ist bis zum
                // Ende der Schleife tot, und stapelweise fällt zusätzlich weg, dass
                // das erste Bild sofort als aktuelles Element ankommt.
                var anzeigeTakt = Stopwatch.StartNew();

                // Die längste Strecke ohne Unterbrechung ist die Zahl, an der das
                // Stocken hängt — nicht der Mittelwert. Bleibt sie nah bei 25 ms,
                // liegt ein sichtbarer Ruckler nicht an dieser Schleife.
                long längsteBlockade = 0;
                int pausen = 0;

                //int index = 0;
                foreach (var datei in dateies)
                {
                    if (anzeigeTakt.ElapsedMilliseconds >= 25)
                    {
                        if (anzeigeTakt.ElapsedMilliseconds > längsteBlockade)
                        {
                            längsteBlockade = anzeigeTakt.ElapsedMilliseconds;
                        }

                        pausen++;

                        await System.Windows.Threading.Dispatcher.Yield(
                            System.Windows.Threading.DispatcherPriority.Input);
                        anzeigeTakt.Restart();
                    }

                    //Debug.WriteLine(datei);
                    if (extensions.Contains(System.IO.Path.GetExtension(datei).ToLower()))
                    {
                        ocAufgabens.Add(new MeinBildchen { BName = datei, BildFürLinks = false });
                        //if (datei == fullDateiName)
                        //{
                        //    _AufgabenViewIndex = index = ocAufgabens.Count - 1;
                        //}

                    }
                }

                DropTakt($"Einfügen ({ocAufgabens.Count} Bilder, {pausen} Pausen, längste Blockade {längsteBlockade} ms)");

                AlterDropCount = ocAufgabens.Count;

                await System.Windows.Threading.Dispatcher.Yield(
                    System.Windows.Threading.DispatcherPriority.Input);

                // Dieser Refresh war am 07.09.2026 kurzzeitig entfernt — zu Unrecht.
                //
                // Belegt war nur „Count 3812 → 3812, Position 7 → 7". Das deckt Anzahl
                // und Auswahl ab, aber nicht die Reihenfolge, und genau die steht hier
                // zur Debatte:
                //
                // ListCollectionView mit CustomSort fügt jedes Add per Binärsuche an
                // seiner Stelle ein; Refresh sortiert stattdessen die ganze Liste am
                // Stück. Beide Wege liefern nur dann dieselbe Folge, wenn der
                // Vergleicher streng widerspruchsfrei ist — bei Ungleichheiten hängt
                // das Ergebnis der Binärsuche von der Einfügereihenfolge ab, das der
                // Sortierung nicht. Dann zieht der Refresh die Reihenfolge gerade, und
                // ohne ihn steht die Einfügefolge da.
                //
                // Die Messung unten sagt, ob das hier zutrifft.
                var folgeVorher = AufgabenView.Cast<MeinBildchen>().Select(b => b.BName).ToArray();

                AufgabenView.Refresh();

                var folgeNachher = AufgabenView.Cast<MeinBildchen>().Select(b => b.BName).ToArray();

                int ersteAbweichung = -1;
                int abweichungen = 0;

                for (int i = 0; i < Math.Min(folgeVorher.Length, folgeNachher.Length); i++)
                {
                    if (!string.Equals(folgeVorher[i], folgeNachher[i], StringComparison.Ordinal))
                    {
                        abweichungen++;
                        if (ersteAbweichung < 0)
                        {
                            ersteAbweichung = i;
                        }
                    }
                }

                if (abweichungen == 0)
                {
                    Debug.WriteLine($"[Drop] Refresh 1 Reihenfolge: unverändert ({folgeVorher.Length} Einträge)");
                }
                else
                {
                    Debug.WriteLine($"[Drop] Refresh 1 Reihenfolge: {abweichungen} von {folgeVorher.Length} Positionen anders, "
                                    + $"erste bei {ersteAbweichung + 1}");
                    Debug.WriteLine($"[Drop]   ohne Refresh stünde dort: {Path.GetFileName(folgeVorher[ersteAbweichung])}");
                    Debug.WriteLine($"[Drop]   mit Refresh steht dort:   {Path.GetFileName(folgeNachher[ersteAbweichung])}");
                }



                // Rabat Code
                // NEWYEAR2026
                // ITDEAL15

                //string ordner = Path.GetDirectoryName(fullDateiName);


                //var images = Directory
                //     .EnumerateFiles(ordner)
                //     .Where(file => extensions.Contains(Path.GetExtension(file).ToLower()));


                //var jpgs = Directory.EnumerateFiles(ordner, "*.jpg");

                //ocAufgabens.Clear();


                // Refresh, Auswahl und zweiter Refresh kosten bei tausenden Bildern je rund
                // 100 ms. Am Stück stünde der Warte-Indikator dafür sichtbar still, deshalb
                // dazwischen zeichnen lassen — Input aus demselben Grund wie oben beim Einfügen.
                await System.Windows.Threading.Dispatcher.Yield(
                    System.Windows.Threading.DispatcherPriority.Input);

                // Aufgaben view zu curent machen
                // OrdinalIgnoreCase wie in allen anderen Pfadvergleichen (siehe
                // CommandExecuteTrefferOeffnen). Links steht der Name so, wie ihn das
                // Dateisystem beim Einlesen geliefert hat, rechts so, wie ihn die
                // Drop-Quelle schreibt — der Explorer trifft die echte Schreibweise,
                // andere Quellen müssen das nicht. Ein reiner == liesse das abgelegte
                // Bild dann unausgewählt, obwohl es in der Liste steht.
                //
                // Ohne Risiko: Windows lässt im selben Ordner keine zwei Dateien zu, die
                // sich nur in der Gross-/Kleinschreibung unterscheiden.
                var bildchen = OcAufgabens.FirstOrDefault(
                    b => string.Equals(b.BName, fullDateiName, StringComparison.OrdinalIgnoreCase));

                // Zweigeteilt gemessen: Das Suchen ist eine Schleife über die Liste, das
                // Setzen löst die ganze Kette am Auswahlwechsel aus — Bild laden,
                // Indexstand prüfen, Miniaturleiste hinscrollen. 127 ms am Stück können
                // aus beidem kommen, und nur eins davon lohnt das Nachsehen.
                DropTakt("Bild in der Liste suchen");

                if (bildchen != null)
                {
                    var ivm = AufgabenView.IndexOf(bildchen);

                    DropTakt("Position ermitteln");

                    if (ivm != -1)
                    {
                        AufgabenView.MoveCurrentToPosition(ivm);
                    }
                }

                DropTakt("Auswahl setzen");

                await System.Windows.Threading.Dispatcher.Yield(
                    System.Windows.Threading.DispatcherPriority.Input);

                // Auch dieser Refresh ist zurück, aus demselben Grund wie der erste:
                // Die Messung von damals deckte die Reihenfolge nicht ab.
                AufgabenView.Refresh();
                AlleBilderVerschoben = false;

                DropTakt("Refresh 2");

                // Dieser Weg läuft an AktualisiereAufgabenView vorbei: Steht beim
                // Neu-Einlesen ein Filter, kann er im neuen Ordner treffen oder auch
                // nicht — ohne diese Meldung behielte das Feld die Farbe des alten.
                OnPropertyChanged(nameof(FilterOhneTreffer));

                // Index-Status des (neuen) Ordners bestimmen → steuert „Schema-ähnlich".
                PruefeAktuellerOrdnerIndiziert();

                // Die Ordnerzahlen am Bereichsschalter („Zweig (2)") hängen am geladenen
                // Ordner und bleiben sonst auf dem Stand des vorigen stehen. Hier und
                // nicht in PruefeAktuellerOrdnerIndiziert: Die Zahl kostet einen Lauf
                // über das Ordnerverzeichnis samt Existenzprüfung je Eintrag, und jene
                // Methode läuft bei jedem Bildwechsel.
                AktualisiereSuchbereichText();

                DropTakt("Indexprüfung");

                // Bereits gespeicherte Wasserzeichen-Befunde übernehmen (Badges).
                // Async-Fassung: Das Lesen der Befunddatei lag hier im UI-Faden.
                await LadeWasserzeichenBefundeAsync(Path.GetDirectoryName(fullDateiName));

                DropTakt("Wasserzeichen-Befunde");

                // Übersichtsleiste (Bilder je Zeitraum) im Hintergrund neu aufbauen.
                AktualisiereZeitleiste();

                DropTakt("Zeitleiste anstossen");

                // Zuletzt: Sagen, wenn ein stehender Filter das abgelegte Bild versteckt.
                // Erst hier steht fest, was die Ansicht nach dem Einlesen zeigt.
                MeldeVersteckendenFilter(fullDateiName);

                DropTakt("Filtermeldung");

                // Nachweis, dass die Auswahl auf dem abgelegten Bild steht.
                //
                // Seit dem Wegfall beider Refresh-Aufrufe trägt allein das Einfügen die
                // Ansicht. Am Bildschirm ist das nur zu beurteilen, wenn man den Ordner
                // auswendig kennt — in einem Ordner mit tausenden Bildern sieht eine
                // falsche Auswahl genauso richtig aus wie die richtige. Diese Zeile
                // vergleicht, was abgelegt wurde, mit dem, was am Ende gewählt ist.
                //
                // OrdinalIgnoreCase wie überall sonst beim Pfadvergleich: Der Explorer
                // liefert die echte Schreibweise, andere Drop-Quellen müssen das nicht.
                string gewaehlt = (AufgabenView.CurrentItem as MeinBildchen)?.BName ?? string.Empty;
                bool auswahlTrifft = string.Equals(gewaehlt, fullDateiName, StringComparison.OrdinalIgnoreCase);

                Debug.WriteLine($"[Drop] Auswahl {(auswahlTrifft ? "RICHTIG" : "FALSCH")}: "
                                + $"abgelegt „{Path.GetFileName(fullDateiName)}“, "
                                + $"gewählt „{(gewaehlt.Length == 0 ? "(nichts)" : Path.GetFileName(gewaehlt))}“, "
                                + $"Position {AufgabenView.CurrentPosition + 1} von {AufgabenView.Count}, "
                                + $"Filter „{FilterText}“");

                Debug.WriteLine($"[Drop] ---- gesamt: {dropUhr.ElapsedMilliseconds} ms ----");
            }









        }


        /// <summary>
        /// Meldet nach einem Drop, wenn ein stehender Filter das abgelegte Bild versteckt.
        ///
        /// Wer eine Datei hierher zieht, will genau sie sehen. Steht aber noch ein Filter
        /// aus einer früheren Suche, entscheidet dessen Text mit: Passt er nicht auf den
        /// Dateinamen, fehlt das Bild in Liste und Miniaturleiste, obwohl der Ordner
        /// eingelesen wurde — MoveCurrentToPosition weiter oben findet es in der
        /// gefilterten Ansicht nicht. Zu sehen war davon nichts; es blieb kommentarlos
        /// die 100-Pixel-Vorschau aus OnFileDrop stehen, ein Bild also, das in keiner
        /// Liste steht.
        ///
        /// Der Filter bleibt bewusst stehen. Ihn im Vorbeigehen zu leeren würde eine von
        /// Hand gesetzte Auswahl verwerfen — gesagt wird stattdessen, was los ist.
        /// </summary>
        private void MeldeVersteckendenFilter(string fullDateiName)
        {
            if (string.IsNullOrEmpty(FilterText))
            {
                return;
            }

            string dateiname = Path.GetFileName(fullDateiName);

            // Dieselbe Prüfung wie in PersonViewSource_Filter. Läuft sie hier anders,
            // meldet die Karte etwas anderes, als die Liste zeigt.
            if (dateiname.IndexOf(FilterText, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return;
            }

            if (AufgabenView.IsEmpty)
            {
                // Kein einziger Treffer: Liste und Miniaturleiste sind leer, dann darf
                // auch die Bildfläche nichts mehr zeigen.
                LeereBildAnzeige();
                LabelDropContent = $"Filter „{FilterText}“ passt hier auf keine Datei – die Liste ist leer.";
                return;
            }

            // Es gibt Treffer, nur nicht den gewünschten. Ohne gültige Auswahl bliebe die
            // Vorschau des abgelegten Bildes stehen — dann lieber den ersten Treffer
            // zeigen, denn den enthält die Liste wirklich.
            if (AufgabenView.CurrentItem is null)
            {
                AufgabenView.MoveCurrentToFirst();
            }

            LabelDropContent = $"Filter „{FilterText}“ blendet „{dateiname}“ aus – die Liste zeigt {AufgabenView.Count} andere Treffer.";
        }

        public ListCollectionView AufgabenView { get; }

        /// <summary>
        /// Setzt alles zurück, was das gerade angezeigte Bild beschreibt.
        ///
        /// Nötig, weil diese Werte allein von CommandExecuteKleinesBildGrossesBildLaden
        /// gefüllt werden, und das läuft nur bei einem Auswahlwechsel. Bleibt gar nichts
        /// mehr zum Auswählen übrig — ein Filter blendet alles aus —, gibt es keinen
        /// Wechsel mehr, und die Werte des letzten Bildes bleiben stehen.
        ///
        /// -1 ist bei den Abmessungen der Startwert und heisst hier wie dort „unbekannt".
        /// </summary>
        private void LeereBildAnzeige()
        {
            DisplayImage = null;
            _angezeigterPfad = null;
            _nurVorschauSichtbar = false;
            OriginalImageWidth = -1;
            OriginalImageHeight = -1;
            BildFarbsignatur = null;
        }

        /// <summary>
        /// Anzahl der Bildchen mit BildFürLinks == true.
        /// </summary>
        public int CountBildchenFürLinks => ocAufgabens.Count(x => x.BildFürLinks);

        // FilterText
        public string FilterText
        {
            get
            {
                return _filterText;
            }
            set
            {
                if (SetProperty(ref _filterText, value))
                {
                    // Genau eine Aktualisierung je Tastendruck.
                    //
                    // Hier wurde zusätzlich der Filter an- und abgehängt, je nachdem ob
                    // Text da war. Das hatte zwei Folgen. Erstens löst schon das Zuweisen
                    // von Filter eine Aktualisierung aus — es liefen also zwei kurz
                    // hintereinander. Zweitens hängt += den Delegaten an, statt ihn zu
                    // ersetzen: Mit jedem getippten Zeichen kam eine weitere Kopie der
                    // Prüfung dazu, und -= nahm nur eine davon wieder weg.
                    //
                    // Der Filter hängt seit dem Konstruktor an der Ansicht und bleibt dort.
                    // Bei leerem Text lässt PersonViewSource_Filter ohnehin alles durch.
                    AktualisiereAufgabenView();
                    CommandExecuteFilterLeerenCommandCommand?.NotifyCanExecuteChanged();

                    // Die Bildfläche nachziehen.
                    //
                    // Sie hängt allein an CommandExecuteKleinesBildGrossesBildLaden, und
                    // das läuft nur bei einem Auswahlwechsel in der Liste. Filtert man
                    // alles weg, gibt es keinen Wechsel mehr — CanExecute verlangt eine
                    // vorhandene Datei und schaltet ab. Das zuletzt geladene Bild blieb
                    // deshalb stehen, während Liste und Leiste leer waren.
                    // Auch hier melden, nicht nur im Setter von SelectedBildchen: Filtert
                    // man von leer auf leer weiter — „fff" zu „ffff" —, wechselt die
                    // Auswahl nicht, die Ansicht bleibt aber leer.
                    CommandExecuteBildListeToggleCommand?.NotifyCanExecuteChanged();

                    // Den Cache der Schnell-Liste verwerfen.
                    //
                    // Er wird sonst nur von ocAufgabens.CollectionChanged verworfen, und
                    // ein Filterwechsel rührt die Quellliste gar nicht an. Befüllt wird
                    // die Liste aber aus AufgabenView, also gefiltert — ohne diese Zeile
                    // zeigte ein offenes Kachelpanel nach dem Leeren des Filters weiter
                    // die alte, engere Auswahl.
                    _bildListeVeraltet = true;

                    if (IsBildListeOffen)
                    {
                        // Ohne await: Der Setter ist nicht async, und FuelleBildListeAsync
                        // bricht einen noch laufenden Aufbau selbst ab und fängt seine
                        // Abbruch-Ausnahme. Beim Tippen im Filter lösen die Zwischenstände
                        // damit reihum ab, statt sich zu stapeln.
                        _ = FuelleBildListeAsync();
                    }

                    if (AufgabenView.IsEmpty)
                    {
                        LeereBildAnzeige();
                    }
                    else if (AufgabenView.CurrentItem is null)
                    {
                        // Umgekehrter Fall: Der Filter gibt wieder Bilder frei, aber das
                        // vorherige ist nicht mehr dabei. MoveCurrentToFirst löst den
                        // Auswahlwechsel aus, an dem das Laden hängt.
                        AufgabenView.MoveCurrentToFirst();
                    }
                }
            }
        }

        /// <summary>
        /// Läuft der Filter gerade ins Leere? Färbt TXB_DateinameFiltern rot.
        ///
        /// Nur wahr, solange wirklich gefiltert wird: Eine leere Ansicht ohne Filtertext
        /// ist kein Fehlschlag, sondern ein leerer Ordner — dort wäre Rot eine Falschmeldung.
        ///
        /// Gemeldet wird in <see cref="AktualisiereAufgabenView"/>, also überall dort, wo
        /// sich die gefilterte Auswahl ändert.
        /// </summary>
        public bool FilterOhneTreffer => !string.IsNullOrEmpty(FilterText) && AufgabenView is { IsEmpty: true };

        /// <summary>
        /// Baut die Bilderansicht neu auf und meldet <c>SelectedBildchen</c> erst danach.
        ///
        /// An derselben Ansicht hängen drei Listen — Dateiliste, Miniaturleiste,
        /// Vollbildleiste —, alle mit <c>IsSynchronizedWithCurrentItem</c> und einer
        /// Zweiwege-Bindung von <c>SelectedItem</c> auf <c>SelectedBildchen</c>.
        ///
        /// Beim Aufbau bekommt jede von ihnen der Reihe nach ein Reset gemeldet. Die
        /// erste sucht sich sofort eine neue Auswahl und schreibt sie über ihre Bindung
        /// ins ViewModel zurück — mitten in den laufenden Aufbau hinein. Wird von dort
        /// aus <c>SelectedBildchen</c> gemeldet, greift die zweite Liste danach, hat ihr
        /// eigenes Reset aber noch vor sich: Sie sucht die Position ihres alten Standes
        /// (etwa 16) in einer Ansicht, die schon auf ein Bild geschrumpft ist, und
        /// <c>Selector.SetCurrentToSelected</c> wirft eine ArgumentOutOfRangeException.
        ///
        /// Deshalb bleibt die Meldung während des Aufbaus aus und kommt einmal hinterher,
        /// wenn alle drei Listen umgestellt sind. Wer nur die Ansicht selbst aktualisiert
        /// (die übrigen <c>AufgabenView.Refresh()</c> im ViewModel), ist davon unberührt —
        /// dort kommt der Anstoss nicht aus einer Bindung, sondern aus dem Code.
        /// </summary>
        private void AktualisiereAufgabenView()
        {
            _ansichtWirdAufgebaut = true;
            try
            {
                AufgabenView.Refresh();
            }
            finally
            {
                _ansichtWirdAufgebaut = false;
            }

            OnPropertyChanged(nameof(SelectedBildchen));

            // Der Rot-Zustand des Filterfelds hängt daran, ob die Ansicht nach dem
            // Refresh leer ist — das steht erst hier fest.
            OnPropertyChanged(nameof(FilterOhneTreffer));

            // Ein Filter ohne Treffer nimmt auch das angezeigte Bild weg.
            CommandExecuteDateiImExplorerÖffnenCommand.NotifyCanExecuteChanged();
        }



        public ObservableCollection<MeinBildchen> OcAufgabens
        {
            get => ocAufgabens;
            //get;set;
        }


        //     public ObservableCollection<MeinBildchen> OcLinkeBilder { get; set; }




        /// <summary>
        /// A person to edit.
        /// </summary>
        public MeinBildchen? SelectedBildchen
        {
            get
            {
                // Fehler
                //if (_AufgabenViewIndex==-1)
                //{
                //    // Filter löschen
                //    AufgabenView.Filter -= PersonViewSource_Filter;
                //}
                //else
                //{
                //    // Filter setzen
                //    AufgabenView.Filter += PersonViewSource_Filter;
                //}

                //return AufgabenView.CurrentItem as MeinBildchen;
                return AufgabenView.CurrentItem as MeinBildchen;

            }
            set
            {

                // Fehler

                //if (_AufgabenViewIndex == -1)
                //{
                //    // Filter löschen
                //    AufgabenView.Filter -= PersonViewSource_Filter;
                //}
                //else
                //{
                //    // Filter setzen
                //    AufgabenView.Filter += PersonViewSource_Filter;
                //}


                // Nur bewegen, wenn sich wirklich etwas ändert.
                //
                // An derselben Ansicht hängen drei Listen (Dateiliste, Miniaturleiste,
                // Vollbildleiste), alle mit IsSynchronizedWithCurrentItem. Jede schreibt
                // ihre Auswahl über SelectedItem hierher zurück. Ohne den Vergleich
                // schickt jeder Klick eine Runde durch alle drei — und trifft dabei
                // womöglich eine, die gerade neu aufbaut.
                if (!ReferenceEquals(AufgabenView.CurrentItem, value))
                {
                    AufgabenView.MoveCurrentTo(value);
                }

                OnPropertyChanged(nameof(SelectedBildchen.BildFürLinks));

                // Während die Ansicht neu aufgebaut wird, nicht melden: Die Listen stehen
                // dann auf verschiedenen Ständen, und die Meldung schickte eine von ihnen
                // auf eine Position, die es nicht mehr gibt. AktualisiereAufgabenView holt
                // die Meldung nach, sobald alle umgestellt sind.
                if (!_ansichtWirdAufgebaut)
                {
                    OnPropertyChanged();
                }

                // Neuer Ordner? → prüfen, ob er indiziert ist (steuert „Schema-ähnlich").
                PruefeAktuellerOrdnerIndiziert();


                // Commands schauen
                CommandExecuteBildNachRechtsCommand?.NotifyCanExecuteChanged();
                CommandExecuteBildLinksCommand?.NotifyCanExecuteChanged();
                CommandExecuteBildInsHauptVerzeichnisZuruckVerschiebenCommand?.NotifyCanExecuteChanged();
                CommandExecuteBildInsKeinFavVerzeichnisVerschiebenCommand?.NotifyCanExecuteChanged();
                CommandExecuteOrdnerEineEbeneHochCommand?.NotifyCanExecuteChanged();
                CommandExecuteBildStretchAnpassenCommand?.NotifyCanExecuteChanged();
                CommandExecuteAlleBilderInsKeinFavVerschiebenCommand?.NotifyCanExecuteChanged();
                CommandExecuteAlleBilderKopierenNachCommand?.NotifyCanExecuteChanged();
                CommandExecuteDateiImExplorerÖffnenCommand?.NotifyCanExecuteChanged();
                CommandExecuteSuchleisteToggleCommand?.NotifyCanExecuteChanged();
                CommandExecuteBildListeToggleCommand?.NotifyCanExecuteChanged();

            }
        }



        /// <summary>
        /// Prüft ob alle Bilder verschoben sind (kein BildFürLinks==false mehr).
        /// Setzt AlleBilderVerschoben auf true/false.
        /// </summary>
        private void UpdateAlleBilderVerschoben()
        {
            AlleBilderVerschoben = OcAufgabens.Count > 0
                && !OcAufgabens.Any(b => b.BildFürLinks == false);

            // CanExecuteCommandAlleBilderNeuEinlesen fragt BildFürLinks ab, und das ist
            // keine Eigenschaft, die einen Befehl benachrichtigt. Neu ausgewertet wurde
            // nur beim Umschalten von PrüfungLäuft — und das fällt im finally zurück,
            // BEVOR BildFürLinks gesetzt wird. Ausgewertet wurde also der alte Stand.
            // Nach dem letzten Bild kam keine weitere Verschiebung, die das nachholte:
            // BTN_BilderAktualisieren blieb gesperrt, obwohl es etwas einzulesen gab.
            CommandExecuteAlleBilderNeuEinlesenCommand.NotifyCanExecuteChanged();
        }

        #region Command Bild ins kein_Fav Verzeichnis verschieben

        private bool CanExecuteBildInsKeinFavVerzeichnisVerschiebenCommand()
        {
            if (SelectedBildchen == null)
            {
                return false;
            }
            else
            {
                // !IndexLaeuft: siehe die übrigen Verschiebe-Befehle – während des
                // Indexierens darf keine Datei wegwandern. Das Blättern bleibt frei.
                //
                // Kein File.Exists: ein Plattenzugriff im UI-Faden, bei jeder Auswertung.
                // Ausführlich steht das bei CanExecuteKleinesBildGrossesBildLaden. Hier
                // wog es schwerer als dort, weil die Verknüpfung & nicht kurzschliesst —
                // die Platte wurde also selbst dann gefragt, wenn schon PrüfungLäuft die
                // Antwort war. Ob die Datei noch da ist, prüft der Befehl selbst,
                // unmittelbar vor dem File.Move.
                return (OcAufgabens.Count > 0)
                     & (AufgabenView.CurrentPosition <= AufgabenView.Count
                    & (!SelectedBildchen.BName.Contains("kein_Fav")) & !PrüfungLäuft & !IndexLaeuft);
            }


        }

        [RelayCommand(CanExecute = nameof(CanExecuteBildInsKeinFavVerzeichnisVerschiebenCommand))]
        private async Task CommandExecuteBildInsKeinFavVerzeichnisVerschieben()
        {
            // Vor dem Setzen von PrüfungLäuft: Fehlt die Grundlage, ist nichts zu tun
            // und auch nichts zurückzunehmen. CanExecute deckt den Normalweg ab, aber
            // der Befehl ist auch aus dem Code aufrufbar, und GetDirectoryName gibt bei
            // einem Wurzelpfad wie „D:\" null zurück.
            string? source = SelectedBildchen?.BName;
            string? quellOrdner = Path.GetDirectoryName(source);

            if (string.IsNullOrEmpty(source) || string.IsNullOrEmpty(quellOrdner))
            {
                return;
            }

            PrüfungLäuft = true;

            bool moveErfolgreich = false;

            string zielVerzeichnis = Path.Combine(quellOrdner, "kein_Fav");

            string zielDateiName = Path.Combine(
                zielVerzeichnis,
                Path.GetFileName(source));

            try
            {
                // Verzeichnis sicherstellen
                if (!Directory.Exists(zielVerzeichnis))
                {
                    Directory.CreateDirectory(zielVerzeichnis);
                }

                // Dateisystem === EINZIGER kritischer Teil
                if (!File.Exists(zielDateiName) && File.Exists(source))
                {
                    var länge = new FileInfo(source).Length;
                    if (länge > 0)
                    {
                        await Task.Run(() => File.Move(source, zielDateiName));
                        CLconverterStringZuKleinemImage.InvalidateCache(source);
                        moveErfolgreich = true;
                    }
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Fehler beim Verschieben der Datei:\n\n" + ex.Message,
                    "Verschieben fehlgeschlagen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                PrüfungLäuft = false;
            }

            // ❗ Ab hier NUR weiter, wenn Move wirklich erfolgreich war
            if (!moveErfolgreich)
            {
                return;
            }

            // === MODEL / COLLECTION ===

            var bildchen = OcAufgabens
                .FirstOrDefault(b => b.BName == source);

            if (bildchen != null)
            {
                bildchen.BName = zielDateiName;
                bildchen.BildFürLinks = true;

                OnPropertyChanged(nameof(CountBildchenFürLinks));
            }

            BildchenVorher = zielDateiName;

            // === NAVIGATION ===
            MoveToNextNichtLinkesBild();

            AufgabenView.Refresh();
            UpdateAlleBilderVerschoben();

        }


        private void MoveToNextNichtLinkesBild()
        {
            var startIndex = AufgabenView.CurrentPosition;

            for (int i = startIndex + 1; i < AufgabenView.Count; i++)
            {
                if (AufgabenView.GetItemAt(i) is MeinBildchen mb &&
                    mb.BildFürLinks == false)
                {
                    AufgabenView.MoveCurrentToPosition(i);
                    return;
                }
            }

            // Falls nichts mehr gefunden
            AufgabenView.MoveCurrentToLast();
            CommandExecuteBildInsKeinFavVerzeichnisVerschiebenCommand
                ?.NotifyCanExecuteChanged();
        }


        #endregion

        #region Command Bild ins Haupt-Verzeichnis zurück verschieben

        /// <summary>
        /// Ordner eine Ebene über der Datei — das Ziel des Zurückverschiebens.
        /// <c>null</c>, wenn es keinen gibt (Datei direkt im Wurzelverzeichnis).
        /// </summary>
        private static string? ZielOrdnerEineEbeneHoeher(string? bildPfad)
        {
            if (string.IsNullOrEmpty(bildPfad))
            {
                return null;
            }

            string? ordner = Path.GetDirectoryName(bildPfad);
            if (string.IsNullOrEmpty(ordner))
            {
                return null;
            }

            string? darueber = Path.GetDirectoryName(ordner);
            return string.IsNullOrEmpty(darueber) ? null : darueber;
        }

        private bool CanExecuteBildInsHauptVerzeichnisZuruckVerschiebenCommand()
        {
            if (SelectedBildchen == null || string.IsNullOrEmpty(SelectedBildchen.BName))
            {
                return false;
            }

            // !IndexLaeuft aus demselben Grund wie beim Verschieben aller Bilder: Der
            // Index verweist auf Pfade, und was während des Laufs wegwandert, steht
            // hinterher falsch darin.
            //
            // Kein File.Exists: Plattenzugriff im UI-Faden bei jeder Auswertung, siehe
            // CanExecuteKleinesBildGrossesBildLaden. Der Befehl selbst prüft die Datei
            // und meldet sich, wenn sie fehlt — der Kommentar dort sagt es sogar schon:
            // Zwischen Prüfung und Druck kann sie ohnehin verschwinden.
            if (PrüfungLäuft || IndexLaeuft)
            {
                return false;
            }

            // Ohne Ordner darüber gibt es kein Ziel.
            if (ZielOrdnerEineEbeneHoeher(SelectedBildchen.BName) is null)
            {
                return false;
            }

            // Weg 1: In dieser Sitzung von hier weggelegt.
            if (SelectedBildchen.BildFürLinks)
            {
                return true;
            }

            // Weg 2: Die Datei liegt in einer der Ablagen dieser Anwendung — kein_Fav,
            // KI_Fehler, Doppelt, Besonders, Wasserzeichen.
            //
            // Nötig, weil beim Laden eines Ordners jedes Bild BildFürLinks = false
            // bekommt. Öffnet man ein Bild aus einem kein_Fav-Ordner, wäre der Knopf
            // sonst tot, obwohl gerade dort das Zurücklegen gebraucht wird.
            //
            // Die Prüfung ist bewusst am Ordner festgemacht und nicht einfach
            // weggelassen: Das Ziel ist der Elternordner der Datei, und das ist nur
            // richtig, solange sie in einer Ablage liegt. Bei einem gewöhnlichen
            // Künstlerbild würde ↑ es sonst aus dem Künstlerordner herausbefördern;
            // die Marke aus Weg 1 allein schützt davor nicht.
            string? eigenerOrdner = Path.GetDirectoryName(SelectedBildchen.BName);
            return !string.IsNullOrEmpty(eigenerOrdner) && IstAussortiert(eigenerOrdner);
        }
        [RelayCommand(CanExecute = nameof(CanExecuteBildInsHauptVerzeichnisZuruckVerschiebenCommand))]
        private async Task CommandExecuteBildInsHauptVerzeichnisZuruckVerschieben()
        {
            PrüfungLäuft = true;

            bool moveErfolgreich = false;

            var source = SelectedBildchen.BName;
            var dateiname = Path.GetFileName(source);
            var hauptVerzeichnis = ZielOrdnerEineEbeneHoeher(source);

            if (hauptVerzeichnis is null)
            {
                PrüfungLäuft = false;
                return;
            }

            var zielVollPfad = Path.Combine(hauptVerzeichnis, dateiname);

            try
            {
                if (File.Exists(zielVollPfad))
                {
                    // Melden statt still nichts tun, sonst wirkt der Knopf kaputt.
                    // Umbenannt wird bewusst nicht — ein Bild mit angehängter Nummer
                    // findet man später nicht wieder.
                    MessageBox.Show(
                        "Im Ordner darüber liegt bereits eine Datei mit diesem Namen:\n\n"
                        + zielVollPfad + "\n\n"
                        + "Das Bild bleibt deshalb, wo es ist.",
                        "Nicht zurückverschoben",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
                else if (File.Exists(source))
                {
                    await Task.Run(() => File.Move(source, zielVollPfad));
                    CLconverterStringZuKleinemImage.InvalidateCache(source);
                    moveErfolgreich = true;
                }
                else
                {
                    // Aus demselben Grund wie der Zweig oben melden statt lautlos
                    // nichts tun. CanExecute prüft zwar auf Vorhandensein, aber
                    // zwischen der Prüfung und dem Druck kann die Datei verschwinden —
                    // umbenannt im Explorer, weggeräumt von einem anderen Programm,
                    // oder der Pfad in der Liste ist veraltet.
                    MessageBox.Show(
                        "Die Datei ist nicht mehr da, wo sie erwartet wurde:\n\n"
                        + source + "\n\n"
                        + "Vermutlich wurde sie ausserhalb der Anwendung verschoben "
                        + "oder umbenannt. Ein erneutes Einlesen des Ordners bringt "
                        + "die Liste wieder auf Stand.",
                        "Nicht zurückverschoben",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Fehler beim Zurückverschieben der Datei:\n\n" + ex.Message,
                    "Verschieben fehlgeschlagen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                PrüfungLäuft = false;
            }

            // ❗ nur bei echtem Erfolg
            if (!moveErfolgreich)
            {
                return;
            }

            // === MODEL / COLLECTION UPDATE ===
            //
            // Zwei Fälle, und sie sind gegensätzlich. Auseinandergehalten werden sie an
            // BildFürLinks, weil genau das die Herkunft des Bildes festhält:
            //
            //   true  – Das Bild kam aus DIESER Liste und wurde in dieser Sitzung in die
            //           Ablage gelegt. Zurückverschieben bringt es in den Ordner der
            //           Liste. Es gehört also weiter dazu: bleiben, Marke löschen.
            //
            //   false – Das Bild wurde mit dem Ordner geladen, und der Ordner IST die
            //           Ablage (ein kein_Fav-Ordner als Drop-Ziel). Zurückverschieben
            //           bringt es aus dem Listenordner heraus. Es gehört danach nicht
            //           mehr dazu: entfernen und weitergehen.

            var bildchen = OcAufgabens.FirstOrDefault(b => b.BName == source);
            if (bildchen != null && bildchen.BildFürLinks)
            {
                var index = OcAufgabens.IndexOf(bildchen);
                var indexSelected = AufgabenView.CurrentPosition;

                bildchen.BName = zielVollPfad;
                bildchen.BildFürLinks = false;

                OnPropertyChanged(nameof(CountBildchenFürLinks));
                OcAufgabens.Move(index, indexSelected);

                BildchenVorher = string.Empty;

                AufgabenView.MoveCurrentToPosition(AufgabenView.CurrentPosition);
                AufgabenView.Refresh();
            }
            else if (bildchen != null)
            {
                // Stelle vorher merken: Nach dem Entfernen rückt genau das nächste Bild
                // auf diesen Platz. Das ist das „CurrentIndex + 1", nur ohne rechnen.
                int stelle = AufgabenView.CurrentPosition;

                OcAufgabens.Remove(bildchen);
                OnPropertyChanged(nameof(CountBildchenFürLinks));
                BildchenVorher = string.Empty;

                // Kein Refresh hier: Das Entfernen kommt über die ObservableCollection
                // ohnehin in der Ansicht an, und ein Refresh würde die Auswahl auf den
                // Anfang zurückwerfen — also genau das zunichte machen, was gleich folgt.
                //
                // War es das letzte Bild, bleibt nur das neue Ende. Ist die Liste leer,
                // gibt es nichts mehr auszuwählen.
                int neueStelle = Math.Min(stelle, AufgabenView.Count - 1);
                if (neueStelle >= 0)
                {
                    AufgabenView.MoveCurrentToPosition(neueStelle);
                }
            }

            UpdateAlleBilderVerschoben();

        }

        #endregion

        #region Command Filter löschen

        private bool CanExecuteFilterLeerenCommand()
        {
            return !string.IsNullOrEmpty(FilterText);
        }

        [RelayCommand(CanExecute = nameof(CanExecuteFilterLeerenCommand))]
        private void CommandExecuteFilterLeerenCommand()
        {
            FilterText = string.Empty;
        }

        #endregion

        #region Command VerschiebenZurück

        private bool CanExecuteVerschiebenZurück()
        {
            // !IndexLaeuft: Rückgängig verschiebt ebenfalls eine Datei.
            //
            // Kein File.Exists: Plattenzugriff im UI-Faden bei jeder Auswertung, siehe
            // CanExecuteKleinesBildGrossesBildLaden. Der Befehl prüft die Datei selbst,
            // bevor er sie bewegt.
            return !string.IsNullOrEmpty(BildchenVorher)
                & !IndexLaeuft;
        }
        [RelayCommand(CanExecute = nameof(CanExecuteVerschiebenZurück))]
        private void CommandExecuteVerschiebenZurück()
        {
            var vorherSelectedFullName = BildchenVorher;
            var vorherSelectedName = Path.GetFileName(vorherSelectedFullName);


            // Datei ins Haupt-Verzeichnis zurück verschieben
            var dateiname = Path.GetFileName(BildchenVorher);

            // Beispiel: C:\Beispiel\Bilder\Sammlung\kein_Fav\beispiel.jpg
            //
            // Zweimal GetDirectoryName führt von der Datei über die Ablage in den Ordner
            // darüber. Welche Ablage es war, spielt keine Rolle — dasselbe gilt für
            // KI_Fehler und Besonders, die BildchenVorher ebenfalls setzen.
            var elternVerzeichnis = Path.GetDirectoryName(Path.GetDirectoryName(BildchenVorher));
            string zielVollPfad = Path.Combine(elternVerzeichnis, dateiname);
            if (File.Exists(BildchenVorher) & !File.Exists(zielVollPfad))
            {
                File.Move(BildchenVorher, zielVollPfad);
                CLconverterStringZuKleinemImage.InvalidateCache(BildchenVorher);

                var bildchen = OcAufgabens.FirstOrDefault(b => b.BName == BildchenVorher);
                //var indexSelected = AufgabenView.CurrentPosition;

                if (bildchen != null)
                {
                    bildchen.BName = zielVollPfad;
                    bildchen.BildFürLinks = false;
                    OnPropertyChanged(nameof(CountBildchenFürLinks));

                    //OcAufgabens.Move(index, indexSelected);
                }

                AufgabenView.Refresh();
            }

            BildchenVorher = string.Empty;

            UpdateAlleBilderVerschoben();

            // Curent Position wiederherstellen
            var wiederZuWählendesBildchen = OcAufgabens.FirstOrDefault(b => Path.GetFileName(b.BName) == vorherSelectedName);
            if (wiederZuWählendesBildchen != null)
            {
                SelectedBildchen = wiederZuWählendesBildchen;
            }

        }


        #endregion

        #region Command Ordner eine Ebene höher

        /// <summary>
        /// Bildendungen, die <see cref="OnFileDrop(string[])"/> annimmt.
        /// </summary>
        private static readonly string[] AnzeigbareEndungen =
            { ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp" };

        /// <summary>True, wenn die Bildfläche diese Datei annimmt. Nur nach Endung, ohne Plattenzugriff.</summary>
        internal static bool IstAnzeigbar(string pfad)
            => AnzeigbareEndungen.Contains(Path.GetExtension(pfad), StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Das Bild aus <paramref name="ordner"/>, das in der Ansicht auf
        /// <paramref name="bezugsPfad"/> folgen würde — also die Stelle, an der das
        /// weggelegte Bild vorher stand.
        ///
        /// Das Bild in der Ablage stammt aus genau diesem Ordner, sein Name sortiert dort
        /// also weiterhin an seiner alten Stelle mit. Gesucht wird der erste Name, der
        /// dahinter liegt; gibt es keinen, war das Bild das letzte des Ordners, dann das
        /// letzte vorhandene. Ohne <paramref name="bezugsPfad"/> das erste.
        ///
        /// Sortiert mit demselben <see cref="NaturalStringComparer"/> und über denselben
        /// Schlüssel wie die Ansicht — welcher das ist, entscheidet allein
        /// <see cref="NaturalStringComparer.Schlüssel"/>, je nach eingestellter
        /// <see cref="Sortierweise"/>. Deshalb wird hier der ganze Pfad hereingereicht
        /// und nicht ein hier selbst zurechtgeschnittener Name: Ein eigener Schlüssel
        /// liefe auseinander, sobald die Weise wechselt.
        ///
        /// Der gleiche Vergleicher ist hier keine Kosmetik: <see cref="OnFileDrop(string[])"/>
        /// wählt die übergebene Datei aus, und daran hängt der Ladebefehl für das grosse
        /// Bild. Eine anders sortierte Auswahl landet an der falschen Stelle, und ein
        /// Nachfassen mit MoveCurrentTo kommt zu spät: Der Ladebefehl läuft dann bereits
        /// und lehnt als AsyncRelayCommand den zweiten Anlauf ab — die Miniaturleiste
        /// spränge, die Bildfläche zeigte das andere Bild.
        ///
        /// <c>null</c>, wenn der Ordner kein Bild enthält oder nicht lesbar ist.
        /// </summary>
        private static string? NachfolgerInAnsichtsordnung(string ordner, string? bezugsPfad)
        {
            try
            {
                var vergleicher = new NaturalStringComparer();

                var kandidaten = Directory.EnumerateFiles(ordner)
                    .Where(d => AnzeigbareEndungen.Contains(Path.GetExtension(d).ToLowerInvariant()))
                    // Das „!" ist hier belastbar: Schlüssel gibt nur für einen null-Pfad
                    // null zurück, und EnumerateFiles liefert keinen.
                    .OrderBy(d => vergleicher.Schlüssel(d)!, vergleicher)
                    .ToList();

                if (kandidaten.Count == 0)
                {
                    return null;
                }

                string? bezugsSchlüssel = vergleicher.Schlüssel(bezugsPfad);
                if (string.IsNullOrEmpty(bezugsSchlüssel))
                {
                    return kandidaten[0];
                }

                // Streng grösser, nicht grösser-gleich: Trägt der Ordner zufällig einen
                // gleichnamigen Eintrag, ist das nicht das weggelegte Bild — der
                // Nachfolger ist dann trotzdem der richtige Landeplatz.
                int nachfolger = kandidaten.FindIndex(
                    d => vergleicher.Compare(vergleicher.Schlüssel(d), bezugsSchlüssel) > 0);

                return nachfolger >= 0 ? kandidaten[nachfolger] : kandidaten[^1];
            }
            catch (IOException)
            {
                return null;
            }
            catch (UnauthorizedAccessException)
            {
                return null;
            }
        }

        /// <summary>
        /// Nur eingeschaltet, wenn der <b>geladene Ordner</b> eine der Ablagen dieser
        /// Anwendung ist — <c>kein_Fav</c>, <c>KI_Fehler</c>, <c>Doppelt</c>,
        /// <c>Besonders</c>, <c>Wasserzeichen</c>. Die Liste steht als
        /// <c>AussortiertOrdner</c> in AufgabeViewModel.IndexOrdner.cs.
        ///
        /// Ohne diese Bedingung führte der Knopf aus einem gewöhnlichen Künstlerordner
        /// heraus in dessen Elternordner — dieselbe Falle, gegen die auch
        /// <see cref="CanExecuteBildInsHauptVerzeichnisZuruckVerschiebenCommand"/> den
        /// Ordnernamen prüft.
        ///
        /// <b>Massgeblich ist der Droppfad, nicht das gewählte Bild.</b> Ein verschobenes
        /// Bild bleibt in <c>ocAufgabens</c> stehen und trägt dann <c>kein_Fav</c> im Pfad
        /// — am gewählten Bild gemessen ging der Knopf deshalb an, obwohl der geladene
        /// Ordner ein ganz gewöhnlicher war. Ein Klick auf einen solchen Treffer in der
        /// Ergebnisleiste genügte dafür. Die geladene Liste ist das Mass, nicht der
        /// einzelne Eintrag.
        ///
        /// Bewusst ohne Zugriff auf die Platte: CanExecute wird bei jedem Bildwechsel
        /// ausgewertet, und ein Verzeichnislauf je Wechsel wäre auf Netzlaufwerken
        /// spürbar. Ob im Ordner darüber wirklich Bilder liegen, klärt erst der Klick.
        /// </summary>
        private bool CanExecuteOrdnerEineEbeneHoch()
        {
            if (PrüfungLäuft || IndexLaeuft || SelectedBildchen == null)
            {
                return false;
            }

            string? ordner = GeladenerOrdner();
            if (string.IsNullOrEmpty(ordner) || !IstAussortiert(ordner))
            {
                return false;
            }

            return !string.IsNullOrEmpty(Path.GetDirectoryName(ordner));
        }

        /// <summary>
        /// Der Ordner, dessen Bilder gerade in <c>ocAufgabens</c> stehen — abgeleitet aus
        /// <see cref="DropDateiName"/>, dem zuletzt abgelegten oder angefahrenen Bild.
        ///
        /// Nicht aus <c>SelectedBildchen</c>: Dessen Pfad wandert mit jedem Verschieben in
        /// die Ablage, während die Liste unverändert den alten Ordner zeigt.
        /// </summary>
        private string? GeladenerOrdner()
        {
            if (string.IsNullOrEmpty(DropDateiName))
            {
                return null;
            }

            try
            {
                return Path.GetDirectoryName(DropDateiName);
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Verlässt die Ablage und zeigt den Ordner darüber an — das „.." des
        /// Dateimanagers, beschränkt auf die Ablagen dieser Anwendung.
        ///
        /// Gewählt wird dort das Bild, das dem weggelegten folgt, nicht das erste des
        /// Ordners: Man kommt an der Stelle heraus, an der man aufgehört hat.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteOrdnerEineEbeneHoch))]
        private async Task CommandExecuteOrdnerEineEbeneHoch()
        {
            // Derselbe Massstab wie in CanExecute: der geladene Ordner. Am gewählten Bild
            // gemessen führte der Knopf aus einem gewöhnlichen Ordner heraus, sobald die
            // Auswahl auf einem verschobenen Eintrag stand.
            string? ordner = GeladenerOrdner();
            string? darueber = string.IsNullOrEmpty(ordner) ? null : Path.GetDirectoryName(ordner);
            if (string.IsNullOrEmpty(darueber))
            {
                return;
            }

            // An der Stelle landen, an der das weggelegte Bild vorher stand — nicht am
            // Anfang. In einem Ordner mit tausend Bildern ist der Weg zurück sonst weit.
            // Ganzer Pfad statt eines hier zurechtgeschnittenen Namens: Welcher Teil den
            // Sortierschlüssel bildet, hängt an der eingestellten Sortierweise und wird
            // allein im Vergleicher entschieden.
            string? zielBild = NachfolgerInAnsichtsordnung(darueber, SelectedBildchen?.BName);

            if (zielBild == null)
            {
                SucheStatus = $"Kein Bild in {Path.GetFileName(darueber)} – dort gibt es nichts anzuzeigen.";
                return;
            }

            // VOR dem Einlesen, sonst sortiert die Ansicht den neuen Ordner nicht so, wie
            // erstesBild es annimmt: Nach „Treffer übernehmen" steht CustomSort auf null,
            // damit die Rangfolge der Trefferliste stehen bleibt (siehe
            // CommandExecuteTrefferInListeUebernehmen). Hier wird ein ganzer Ordner frisch
            // geladen — die Rangfolge ist hinfällig, und ohne Vergleicher stünde der
            // Ordner in Einlesereihenfolge.
            AufgabenView.CustomSort ??= new NaturalStringComparer();

            // OnFileDrop liest den Ordner der übergebenen Datei ein und wählt sie danach
            // aus. Der öffentliche Weg (vomNutzer: true) ist hier richtig: Der Ordner
            // wechselt tatsächlich, ein Rückweg in die Ablage wird nicht gemerkt.
            await OnFileDrop(new[] { zielBild });

            // Notnagel für den Fall, dass ein gesetzter Filter genau dieses Bild
            // ausblendet. Dann fände OnFileDrop es nicht und die Ansicht stünde auf -1 —
            // von dort käme man ohne Zutun nicht mehr weiter. Im Normalfall läuft dieser
            // Zweig nicht, und nur deshalb entsteht hier kein zweiter Ladeauftrag.
            if (AufgabenView.CurrentItem == null && AufgabenView.Count > 0)
            {
                AufgabenView.MoveCurrentToFirst();
                SelectedBildchen = AufgabenView.CurrentItem as MeinBildchen;
            }
        }

        #endregion

        #region Command Datei im Explorer anzeigen

        /// <summary>
        /// Nur: Gibt es ein Bild, das gemeint sein kann? Kein <c>File.Exists</c> — das wäre
        /// ein Plattenzugriff im UI-Faden bei jeder Auswertung, siehe
        /// <see cref="CanExecuteKleinesBildGrossesBildLaden"/>. Ob die Datei da ist, prüft
        /// der Befehl selbst.
        /// </summary>
        private bool CanExecuteDateiImExplorerÖffnen(MeinBildchen? bild)
            => !string.IsNullOrEmpty((bild ?? SelectedBildchen)?.BName);

        /// <param name="bild">
        /// Die mit Rechtsklick angeklickte Miniatur (siehe
        /// HorizontalListBoxBehavior.RechtsklickOhneAuswahl). Ohne sie — Taste E, Menütaste,
        /// leerer Rand der Leiste — das angezeigte Bild.
        /// </param>
        [RelayCommand(CanExecute = nameof(CanExecuteDateiImExplorerÖffnen))]
        private async Task CommandExecuteDateiImExplorerÖffnen(MeinBildchen? bild)
        {
            // Sichere Kopie: Die Auswahl kann wechseln, während die Platte antwortet.
            string? pfad = (bild ?? SelectedBildchen)?.BName;

            if (string.IsNullOrEmpty(pfad))
            {
                return;
            }

            if (!await Task.Run(() => File.Exists(pfad)))
            {
                // Als Fenster und nicht über LabelDropContent: Dessen Karte gibt es nur in
                // der Normalansicht, der Befehl kommt aber auch aus dem Vollbild.
                MessageBox.Show(
                    "Die Datei ist nicht mehr da, wo sie erwartet wurde:\n\n"
                    + pfad + "\n\n"
                    + "Vermutlich wurde sie ausserhalb der Anwendung verschoben, "
                    + "umbenannt oder gelöscht. Ein erneutes Einlesen des Ordners "
                    + "bringt die Liste wieder auf Stand.",
                    "Im Explorer zeigen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            Process.Start("explorer.exe", "/select, \"" + pfad + "\"");
        }

        #endregion


        #region Command Kleines Bild grosses Bild Laden mit Infos

        /// <summary>
        /// Nur: Ist überhaupt ein Bild gewählt?
        ///
        /// Kein <c>File.Exists</c> hier — das wäre ein Plattenzugriff im UI-Faden, und zwar
        /// bei jeder Auswertung. Ausgelöst wird sie von beiden Miniaturleisten, die über
        /// <c>IsSynchronizedWithCurrentItem</c> an derselben Ansicht hängen. Auf einer
        /// schlafenden Platte kostet ein einziger solcher Zugriff die ganze Anlaufzeit,
        /// und solange steht die Oberfläche.
        ///
        /// Ob die Datei wirklich da ist, prüft der Befehl selbst — im Hintergrund und
        /// gebündelt mit dem Lesen der Bildmasse.
        /// </summary>
        private bool CanExecuteKleinesBildGrossesBildLaden()
            => !string.IsNullOrEmpty(SelectedBildchen?.BName);

        [RelayCommand(CanExecute = nameof(CanExecuteKleinesBildGrossesBildLaden))]
        private async Task CommandExecuteKleinesBildGrossesBildLaden()
        {
            // Sichere Kopie des Pfads. Ab hier gilt sie für den ganzen Durchlauf — auch
            // im Prüf-Zweig, der vorher an jeder Stelle SelectedBildchen neu las. Die
            // Auswahl kann während der Wartezeiten wechseln (ein Klick in die
            // Miniaturleiste verschiebt sie, selbst wenn er kein Laden auslöst); der
            // Zweig mischte dann Vorschau, grosses Bild und Prüfergebnis aus zwei
            // Bildern und rechnete die Dekodiergrösse aus einem dritten.
            var path = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            // Ladebalken auf Anfang.
            //
            // Ohne das stand dort noch der Endwert des vorigen Bildes — der Balken
            // erschien also gefüllt und sprang dann auf die erste Stufe zurück. Er zeigte
            // beim Start jedes Bildes „fertig".
            ProgressValue = LadestufeStart;

            // Zeit stoppen
            var stopwatch = Stopwatch.StartNew();

            int decodeWidth = 0;
            int decodeHeight = 0;

            // Image pixel abfragen — im Hintergrund, zusammen mit der Frage, ob es die
            // Datei noch gibt.
            //
            // Beides öffnet die Datei. Genau hier stand die Oberfläche, wenn die Platte
            // erst anlaufen musste: ReadOriginalSize lief als einziger Schritt dieses
            // Befehls im UI-Faden, alles darunter war längst ausgelagert. Ein Klick, der
            // währenddessen kam — etwa auf den Bildmodus-Umschalter —, wurde erst danach
            // bearbeitet und sah aus, als reagiere die Anwendung nicht.
            // Vorher noch billiger: Hat der Vorauslauf dieses Bild schon geholt, sind die
            // Masse längst bekannt und die Platte bleibt ganz aussen vor. Siehe
            // AufgabeViewModel.Bildvorrat.cs.
            var vorrat = VorratNachschlagen(path);

            bool dateiDa;
            int breite, hoehe;

            if (vorrat is not null)
            {
                // Ohne Nachfrage bei der Platte als vorhanden geführt. Der Vorauslauf hat
                // die Datei vor wenigen Sekunden geöffnet; verschwindet sie in diesem
                // Fenster von aussen, fällt das eine Bild später auf — beim
                // Hintergrundlauf, der die Liste ohnehin nachsieht. Erneut nachzusehen
                // wäre genau der Zugriff, den der Vorrat einspart.
                dateiDa = true;
                breite = vorrat.OriginalBreite;
                hoehe = vorrat.OriginalHöhe;
            }
            else
            {
                (dateiDa, breite, hoehe) = await Task.Run(() =>
                {
                    if (!File.Exists(path))
                    {
                        return (false, 0, 0);
                    }

                    var (w, h) = MieneServices.ReadOriginalSize(path);
                    return (true, w, h);
                });
            }

            // Datei ist weg: Eintrag heraus, zum nächsten Bild, Rest im Hintergrund
            // nachsehen. Der Ladeweg ist die einzige Stelle, an der das ohne zusätzlichen
            // Plattenzugriff auffällt — er musste die Datei ohnehin öffnen.
            if (!dateiDa)
            {
                EntferneVerschwundenesBild(path);
                return;
            }

            // Es lädt wieder – die Sprungbremse darf von vorn zählen.
            _verschwundenHintereinander = 0;

            // Halt: schon weitergeblättert? Dann gehören auch die Masse nicht mehr zur
            // Anzeige. Siehe AufgabeViewModel.Schnellblättern.cs.
            if (LadelaufVeraltet(path, schalterAbräumen: false))
            {
                return;
            }

            OriginalImageWidth = breite;
            OriginalImageHeight = hoehe;

            // Monitor‑Decode‑Größe
            (int monitorWidth, int monitorHeight) = MieneServices.GetMonitorDecodeSize();

            // Dieselbe Rechnung wie im Vorauslauf — sie steht deshalb nur einmal, in
            // AufgabeViewModel.Bildvorrat.cs. Träfe der Vorauslauf eine andere Grösse,
            // hätte er umsonst gelesen.
            (decodeWidth, decodeHeight) = DekodierGrösseRechnen(
                OriginalImageWidth, OriginalImageHeight, monitorWidth, monitorHeight);

            // Passt die Dekodiergrösse nicht zum Vorrat — anderer Bildschirm, Fenster auf
            // einen zweiten Monitor gezogen —, taugt das vorgeladene grosse Bild nicht
            // mehr. Vorschau und Masse bleiben brauchbar.
            bool grossAusVorrat = vorrat is not null
                && vorrat.DekodierBreite == decodeWidth
                && vorrat.DekodierHöhe == decodeHeight;



            // Nachschauen ob Bild geprüft werden soll
            // Bild soll nicht geprüft werden
            if (!SollBildGeprüftWerden)
            {
                IsBildDateiBeschädigt = null;
                IsHeaderPassendZurErweiterung = null;
                IsFrameImBildDrin = null;
                IsBildDownloadCorrupted = null;
                IsBildNullDatei = null;
                SetzeExifBefund(null);

                PrüfungLäuft = false;


                // Bild anzeigen

                PrüfungLäuft = true;
                IsDisplayImageLoading = true;

                // 1. Stufe: Kleines Vorschaubild laden (сто Pixel)
                var kl = vorrat?.Klein ?? await Task.Run(() => MieneServices.CreateBitmap(path, 100));
                ProgressValue = LadestufeVorschauGeladen;

                // Farbsignatur aus dem Vorschaubild – nicht aus dem grossen Bild.
                BildFarbsignatur = await Task.Run(() => Bildersuche.Farbsignatur.Erstelle(kl));

                SWkleinesBild = stopwatch.Elapsed.TotalMilliseconds.ToString("F3") + " ms";

                // Halt: schon weitergeblättert? Siehe AufgabeViewModel.Schnellblättern.cs.
                if (LadelaufVeraltet(path))
                {
                    return;
                }

                // Die Zwischenstufe nur zeigen, solange das grosse Bild fehlt. Liegt es im
                // Vorrat bereit, blitzte hier sonst das 100-Pixel-Bild auf, obwohl das
                // scharfe im selben Augenblick folgen kann. Steht schon die
                // Schnellvorschau dieses Bildes, ist sie mindestens so gut.
                if (!grossAusVorrat
                    && !string.Equals(_angezeigterPfad, path, StringComparison.OrdinalIgnoreCase))
                {
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        BildAnzeigen(kl, path, scharf: false);
                    });
                }

                ProgressValue = LadestufeVorschauSichtbar;

                // Bewertung erst NACH dem Anzeigen: Sie ändert nichts am Bild und darf es
                // deshalb nicht aufhalten. Läuft auch ohne Häkchen, siehe
                // AufgabeViewModel.Bildbewertung.cs.
                await BewerteAusVorschauAsync(path, kl);

                // Halt vor dem teuersten Schritt: kein grosses Bild für ein Bild
                // dekodieren, an dem man schon vorbei ist.
                if (LadelaufVeraltet(path))
                {
                    return;
                }

                stopwatch = Stopwatch.StartNew();

                // Grosses Bild nicht laden wenn CommandExecuteAlleBilderInsKeinFavVerschieben läuft
                if (CommandExecuteAlleBilderInsKeinFavVerschiebenCommand.IsRunning /*|| SelectedBildchen!=null*/)
                {
                    // Abbrechen, wenn der andere Befehl läuft

                    PrüfungLäuft = false;
                    return;
                }

                // 2. Stufe: Volles Bild laden – oder aus dem Vorrat nehmen.
                var gr = grossAusVorrat
                    ? vorrat!.Gross
                    : await Task.Run(() => MieneServices.CreateBitmap(path, decodeWidth, decodeHeight));

                // Halt: Während des Dekodierens weitergeblättert — nie ein überholtes
                // Bild über die Vorschau des gewählten legen.
                if (LadelaufVeraltet(path))
                {
                    return;
                }

                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    BildAnzeigen(gr, path, scharf: true);
                });

                // In Originalgrösse die volle Auflösung nachreichen.
                _ = LadeOriginalBildAsync(path);

                // Jetzt steht das Bild – erst ab hier darf der Vorauslauf an die Platte.
                VorratNachfüllen(path, breite, hoehe, decodeWidth, decodeHeight, kl, gr);

                // SWgrossesBild
                SWgrossesBild = stopwatch.Elapsed.TotalMilliseconds.ToString("F3") + " ms";

                ProgressValue = LadestufeGrossSichtbar;

                await BewerteKantendichteAsync(gr);

                // Ohne Häkchen folgt keine Prüfung mehr — dann ist hier wirklich Schluss,
                // und der Balken darf ans Ende springen.
                ProgressValue = LadestufeFertig;

                IsDisplayImageLoading = false;
                PrüfungLäuft = false;

            }
            else
            {
                // Bild prüfen

                // Prüfkastchen zurücksetzen
                IsBildDateiBeschädigt = null;
                IsHeaderPassendZurErweiterung = null;
                IsFrameImBildDrin = null;
                IsBildDownloadCorrupted = null;
                IsBildNullDatei = null;
                SetzeExifBefund(null);


                if (!File.Exists(path))
                {
                    IsBildDateiBeschädigt = true;
                    IsHeaderPassendZurErweiterung = false;
                    IsFrameImBildDrin = false;
                    IsBildDownloadCorrupted = false;
                    IsBildNullDatei = true;

                    // Bildchen entfernen
                    var bildchen = OcAufgabens.FirstOrDefault(b => b.BName == path);
                    //var indexSelected = AufgabenView.CurrentPosition;

                    if (bildchen != null)
                    {
                        //var index = OcAufgabens.IndexOf(bildchen);

                        //bildchen.BName = zielVollPfad;
                        //bildchen.BildFürLinks = false;

                        //OcAufgabens.Move(index, indexSelected);
                        OcAufgabens.Remove(bildchen);
                        AufgabenView.MoveCurrentToNext();

                        AufgabenView.Refresh();

                    }

                    return;
                }



                PrüfungLäuft = true;
                IsDisplayImageLoading = true;
                //  ProgressValue = двадцать; // Startwert

                // 1. Stufe: Kleines Vorschaubild laden (сто Pixel)
                var kl = vorrat?.Klein ?? await Task.Run(() => MieneServices.CreateBitmap(path, 100));
                ProgressValue = LadestufeVorschauGeladen;

                // Farbsignatur aus dem Vorschaubild – nicht aus dem grossen Bild.
                BildFarbsignatur = await Task.Run(() => Bildersuche.Farbsignatur.Erstelle(kl));

                // Halte wie im Zweig darüber.
                if (LadelaufVeraltet(path))
                {
                    return;
                }

                // Zwischenstufe nur ohne Vorrat und ohne Schnellvorschau – Begründung im
                // Zweig darüber.
                if (!grossAusVorrat
                    && !string.Equals(_angezeigterPfad, path, StringComparison.OrdinalIgnoreCase))
                {
                    await Application.Current.Dispatcher.InvokeAsync(() =>
                    {
                        BildAnzeigen(kl, path, scharf: false);
                    });
                }

                ProgressValue = LadestufeVorschauSichtbar;

                // Bewertung erst NACH dem Anzeigen – siehe AufgabeViewModel.Bildbewertung.cs.
                await BewerteAusVorschauAsync(path, kl);

                if (LadelaufVeraltet(path))
                {
                    return;
                }

                // Künstliche Verzögerung, damit man den Fortschritt sieht
                //await Task.Delay(20);

                // 2. Stufe: Volles Bild laden – oder aus dem Vorrat nehmen.
                var gr = grossAusVorrat
                    ? vorrat!.Gross
                    : await Task.Run(() => MieneServices.CreateBitmap(path, decodeWidth, decodeHeight));

                if (LadelaufVeraltet(path))
                {
                    return;
                }

                await Application.Current.Dispatcher.InvokeAsync(() =>
                {
                    BildAnzeigen(gr, path, scharf: true);
                });

                // In Originalgrösse die volle Auflösung nachreichen.
                _ = LadeOriginalBildAsync(path);

                // Erst ab hier darf der Vorauslauf an die Platte. Die Dateiprüfung
                // weiter unten liest ebenfalls von ihr — beide zusammen sind immer noch
                // billiger als ein Bild, das erst mit dem Klick beginnt.
                VorratNachfüllen(path, breite, hoehe, decodeWidth, decodeHeight, kl, gr);

                ProgressValue = LadestufeGrossSichtbar;

                await BewerteKantendichteAsync(gr);

                SWgrossesBild = stopwatch.Elapsed.TotalMilliseconds.ToString("F3") + " ms";

                //    ProgressValue = сто; // Fertig
                //await Task.Delay(200); // Kurz anzeigen
                IsDisplayImageLoading = false;

                //// Mach den g1 In einen Task auslagern
                //await Task.Run(() =>
                //{
                //    var g1 = MieneServices.IsBildDateiBeschädigt(SelectedBildchen.BName);
                //    Application.Current.Dispatcher.Invoke(() =>
                //    {
                //        IsBildDateiBeschädigt = g1;
                //        Debug.WriteLine($"IsBildDateiBeschädigt: {g1}");
                //    });
                //});

                //ProgressValue = 3;

                //await Task.Run(() =>
                //{
                //    var g2 = MieneServices.IsHeaderPassendZurErweiterung(SelectedBildchen.BName);

                //    Application.Current.Dispatcher.InvokeAsync(() =>
                //    {
                //        IsHeaderPassendZurErweiterung = g2;
                //        Debug.WriteLine($"IsHeaderPassendZurErweiterung : {g2}");
                //    });
                //});
                //ProgressValue = 4;

                //await Task.Run(() =>
                //{
                //    var g3 = MieneServices.IsFrameImBildDrin(SelectedBildchen.BName);

                //    Application.Current.Dispatcher.InvokeAsync(() =>
                //    {
                //        IsFrameImBildDrin = g3;
                //        Debug.WriteLine($"IsFrameImBildDrin: {g3}");
                //    });
                //});
                //ProgressValue = 5;

                //await Task.Run(() =>
                //{
                //    var g4 = MieneServices.IsBildDownloadCorrupted(SelectedBildchen.BName);
                //    Application.Current.Dispatcher.Invoke(() =>
                //    {
                //        IsBildDownloadCorrupted = g4;
                //        Debug.WriteLine($"IsBildDownloadCorrupted: {g4}");
                //    });
                //});
                //ProgressValue = 6;

                //await Task.Run(() =>
                //{
                //    var g5 = MieneServices.IsBildNullDatei(SelectedBildchen.BName);
                //    Application.Current.Dispatcher.Invoke(() =>
                //    {
                //        IsBildNullDatei = g5;
                //        Debug.WriteLine($"g5  IsBildNullDatei: {g5}");
                //    });
                //});
                //ProgressValue = 7;

                //PrüfungLäuft = false;

                // Halt vor der Dateiprüfung: Sie liest die ganze Datei und lohnt nur
                // für das Bild, bei dem man stehengeblieben ist.
                if (LadelaufVeraltet(path))
                {
                    return;
                }

                PrüfungLäuft = true;
                try
                {
                    var r = await Task.Run(() =>
                        BildCheckCopilot.PruefeBildDatei(path));
                    IsBildDateiBeschädigt = r.IstBeschädigt;
                    IsHeaderPassendZurErweiterung = r.HeaderPasst;
                    IsFrameImBildDrin = r.HatFrame;
                    IsBildDownloadCorrupted = r.DownloadKorrupt;
                    IsBildNullDatei = r.IstNullDatei;
                    ErkanntesFormat = r.DetektiertesFormat;
                    SetzeHeaderText(path, r.HeaderPasst, r.DetektiertesFormat);

                    // Nach der Dateiprüfung: Die Datei liegt jetzt im Cache von Windows,
                    // und es werden nur Kopf und Metadaten gelesen, keine Pixel.
                    var exif = await Task.Run(() => Bildersuche.MetadatenPruefer.LiesExifLage(path));
                    SetzeExifBefund(exif);

                    Debug.WriteLine($"Header={r.HeaderPasst}, Frame={r.HatFrame}, " +
                                    $"Korrupt={r.DownloadKorrupt}, Null={r.IstNullDatei}, Format={r.DetektiertesFormat}");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Bildprüfung Fehler: {ex}");

                    // IsHeaderPassendZurErweiterung, nicht HeaderPasstZurErweiterung: Das
                    // Ampelfeld bindet diese hier. Auf die zweite Eigenschaft fast gleichen
                    // Namens zu schreiben lässt im Fehlerfall den Wert des vorigen Bildes stehen.
                    IsHeaderPassendZurErweiterung = false;
                    HeaderText = "Prüfung fehlgeschlagen: " + ex.Message;
                    IsFrameImBildDrin = false;
                    IsBildDownloadCorrupted = true;
                    IsBildNullDatei = false;
                    ErkanntesFormat = "unknown";
                }
                finally
                {
                    PrüfungLäuft = false;
                    ProgressValue = LadestufeFertig;
                }

            }

            // Das Bild steht — ab hier darf CLIP im Hintergrund nachladen.
            _erstesBildAngezeigt = true;
            StarteClipVorladen();

            // Nachziehen, wenn die Auswahl während des Ladens weitergewandert ist.
            //
            // Ohne das bliebe ein Bildchen, das während eines Durchlaufs angeklickt
            // oder mit den Pfeilen erreicht wurde, zwar ausgewählt, geladen würde es
            // aber nie — angezeigt bliebe das vorige. Siehe
            // AufgabeViewModel.Schnellblättern.cs.
            NachziehenFallsAuswahlGewechselt(path);
        }

        // HeaderPasstZurErweiterung ist entfallen. Eine zweite Eigenschaft fast gleichen
        // Namens neben IsHeaderPassendZurErweiterung, an die nichts gebunden war. Sie
        // wurde nur im Fehlerzweig der Bildprüfung gesetzt — das Ampelfeld behielt dort
        // also die Farbe des vorigen Bildes.

        [ObservableProperty]
        public partial string ErkanntesFormat { get; set; } = "unknown";

        #endregion




        /// <summary>
        /// Das grosse Bild. <c>null</c>, solange keines geladen ist — etwa wenn ein Filter
        /// alles ausblendet. Der Kontur-Zweig prüft darauf, AnzeigeBild ist ebenfalls
        /// nullable.
        /// </summary>
        [ObservableProperty]
        public partial BitmapSource? DisplayImage { get; set; }

        [ObservableProperty]
        public partial bool IsDisplayImageLoading { get; set; }

        /// <summary>
        /// Stufen des Bildladens für PGB_BildLadenStufen.
        ///
        /// <b>Vier echte Stufen, in beiden Zweigen dieselben.</b> Die Dateiprüfung ist
        /// eine einzige Stufe, weil <c>PruefeBildDatei</c> sie in einem Aufruf erledigt.
        ///
        /// Als benannte Werte statt blosser Zahlen, damit <c>Maximum</c> in der XAML und
        /// die Zuweisungen hier nicht wieder auseinanderlaufen.
        /// </summary>
        private const int LadestufeStart = 0;

        private const int LadestufeVorschauGeladen = 1;
        private const int LadestufeVorschauSichtbar = 2;
        private const int LadestufeGrossSichtbar = 3;

        /// <summary>Muss zu <c>Maximum</c> von PGB_BildLadenStufen passen.</summary>
        private const int LadestufeFertig = 4;

        [ObservableProperty]
        public partial int ProgressValue { get; set; }






        [ObservableProperty]
        public partial Stretch ImageStretch { get; set; } = Stretch.Uniform;

        [ObservableProperty]
        public partial ScrollBarVisibility MyHorizontalScrollBarVisibility { get; set; } = ScrollBarVisibility.Disabled;

        [ObservableProperty]
        public partial string SWkleinesBild { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string SWgrossesBild { get; set; } = string.Empty;





        #region Command Bild Stretch anpassen

        /// <summary>
        /// Ist überhaupt ein Bild gewählt?
        ///
        /// Hier stand File.Exists — ein Plattenzugriff im UI-Faden bei jeder Auswertung,
        /// und dieser hier für nichts: Der Befehl schaltet nur zwischen zwei Werten von
        /// ImageStretch um und fasst keine Datei an. Gemeint war „es gibt ein Bild", und
        /// das steht schon im Pfad.
        /// </summary>
        private bool CanExecuteBildStretchAnpassen()
        {
            return !string.IsNullOrEmpty(SelectedBildchen?.BName) && (!PrüfungLäuft);
        }

        [RelayCommand(CanExecute = nameof(CanExecuteBildStretchAnpassen))]
        private void CommandExecuteBildStretchAnpassen()
        {
            if (ImageStretch == Stretch.Uniform)
            {
                ImageStretch = Stretch.None;
                MyHorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            }
            else if (ImageStretch == Stretch.None)
            {
                ImageStretch = Stretch.Uniform;
                MyHorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;

            }
            else
            {
                ImageStretch = Stretch.Uniform;
            }
        }

        /// <summary>
        /// Das Bild in voller Auflösung — nur in der Stellung Originalgrösse und nur, wenn
        /// die Datei grösser ist als der Bildschirm.
        ///
        /// <b>Warum es das braucht.</b> <see cref="DisplayImage"/> ist auf Bildschirmgrösse
        /// dekodiert. Stretch.None zeigte deshalb nicht die Bildpunkte der Datei, sondern
        /// dieses verkleinerte Bild: Bei einem grossen Foto stand nach dem Umschalten
        /// „22 %" statt 100 %, und Einzelheiten, für die man umschaltet, fehlten.
        ///
        /// Nur auf ausdrücklichen Wunsch geladen und beim Zurückschalten sofort verworfen:
        /// Ein Foto mit 10.000 Punkten Breite belegt entpackt mehrere hundert MB.
        ///
        /// Dasselbe gilt für den Zoom im Bildmodus: Dort wurde das verkleinerte Bild
        /// hochgezogen und wirkte verwaschen. Die Vollbildansicht fordert das Original
        /// beim Hineinzoomen an und gibt es beim Zurückfahren wieder frei.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AnzeigeBild))]
        [NotifyPropertyChangedFor(nameof(VollbildBild))]
        public partial BitmapSource? OriginalBild { get; set; }

        /// <summary>
        /// Was imgVollbild zeigt: die volle Auflösung, sobald sie da ist, sonst das
        /// dekodierte Bild. Ohne Kontur — die gehört nur zur Normalansicht.
        /// </summary>
        public BitmapSource? VollbildBild => OriginalBild ?? DisplayImage;

        /// <summary>Die Vollbildansicht ist hineingezoomt und braucht das Original.</summary>
        private bool _zoomBrauchtOriginal;

        /// <summary>Originalgrösse in der Normalansicht oder Zoom im Bildmodus.</summary>
        private bool OriginalGebraucht => ImageStretch == Stretch.None || _zoomBrauchtOriginal;

        /// <summary>Aufruf aus der Vollbildansicht, sobald sie über das Einpassen hinaus zoomt.</summary>
        public void OriginalBildFürZoomAnfordern()
        {
            _zoomBrauchtOriginal = true;
            _ = LadeOriginalBildAsync(SelectedBildchen?.BName);
        }

        /// <summary>Aufruf aus der Vollbildansicht, wenn sie wieder eingepasst ist.</summary>
        public void OriginalBildFürZoomFreigeben()
        {
            _zoomBrauchtOriginal = false;

            if (!OriginalGebraucht)
            {
                OriginalBildVerwerfen();
            }
        }

        /// <summary>
        /// True, solange die volle Auflösung geladen wird. Hängt an
        /// <see cref="WartenLäuft"/> und zeigt damit die Schlange: Zwischen dem
        /// verkleinerten Bild und dem Original vergeht bei grossen Dateien eine spürbare
        /// Zeit, in der sonst nichts verriet, dass noch etwas kommt.
        /// </summary>
        [ObservableProperty]
        public partial bool OriginalBildLädt { get; set; }

        partial void OnOriginalBildLädtChanged(bool value) =>
            OnPropertyChanged(nameof(WartenLäuft));

        /// <summary>Pfad, für den <see cref="OriginalBild"/> liegt oder gerade lädt.</summary>
        private string? _originalBildPfad;

        /// <summary>Zählt hoch, sobald ein laufendes Laden nicht mehr gebraucht wird.</summary>
        private int _originalBildLauf;

        partial void OnImageStretchChanged(Stretch value)
        {
            if (value == Stretch.None)
                _ = LadeOriginalBildAsync(SelectedBildchen?.BName);
            else if (!OriginalGebraucht)
                OriginalBildVerwerfen();
        }

        private void OriginalBildVerwerfen()
        {
            _originalBildLauf++;
            _originalBildPfad = null;
            OriginalBild = null;

            // Ein verworfenes Laden setzt das Flag nicht mehr zurück (siehe Lauf-Prüfung
            // in LadeOriginalBildAsync) — also hier.
            OriginalBildLädt = false;
        }

        /// <summary>
        /// Lädt die Datei ohne Verkleinerung, falls Originalgrösse eingestellt ist und das
        /// angezeigte Bild nicht schon alle Bildpunkte hat.
        /// </summary>
        private async Task LadeOriginalBildAsync(string? pfad)
        {
            if (!OriginalGebraucht || string.IsNullOrEmpty(pfad) || _originalBildPfad == pfad)
            {
                return;
            }

            // Passt die Datei auf den Bildschirm, wurde sie unverkleinert dekodiert —
            // DisplayImage ist dann schon das Original. Unbekannte Masse: ebenso nichts tun.
            var (monitorBreite, monitorHöhe) = MieneServices.GetMonitorDecodeSize();
            var (dekodierBreite, _) = DekodierGrösseRechnen(
                OriginalImageWidth, OriginalImageHeight, monitorBreite, monitorHöhe);

            if (OriginalImageWidth <= 0 || dekodierBreite >= OriginalImageWidth)
            {
                return;
            }

            int lauf = ++_originalBildLauf;
            int erwarteteBreite = OriginalImageWidth;
            _originalBildPfad = pfad;

            BitmapSource bild;
            OriginalBildLädt = true;
            try
            {
                bild = await Task.Run(() => MieneServices.CreateBitmap(pfad));
            }
            finally
            {
                // Nur der eigene Lauf nimmt das Flag zurück — ein inzwischen neu
                // gestarteter hat es wieder gesetzt und ist noch nicht fertig.
                if (lauf == _originalBildLauf)
                {
                    OriginalBildLädt = false;
                }
            }

            if (lauf != _originalBildLauf || !OriginalGebraucht)
            {
                return;
            }

            // CreateBitmap liefert bei einem Lesefehler einen leeren Platzhalter statt
            // einer Ausnahme. Der hätte nicht die Breite der Datei — dann lieber beim
            // verkleinerten Bild bleiben als eine leere Fläche zeigen.
            if (bild.PixelWidth != erwarteteBreite)
            {
                return;
            }

            OriginalBild = bild;
        }

        #endregion

        #region Command Alle Bilder ins kein Fav verschieben
        private bool CanExecuteAlleBilderInsKeinFavVerschieben()
        {
            // !IndexLaeuft: Während des Indexierens dürfen keine Dateien wegwandern.
            // Der Index wird gerade geschrieben und verweist auf Pfade — verschobene
            // Bilder machen ihn stellenweise unbrauchbar, ohne dass man es ihm ansieht.
            // Reihenfolge nach Kosten: erst die Schalter, dann die Frage am gewählten
            // Bild, zuletzt die beiden Durchläufe durch die Liste. && schliesst kurz,
            // also bleibt der teure Teil aus, sobald ein billiger schon nein sagt —
            // und ausgewertet wird das hier bei jedem Tastendruck.
            return (!PrüfungLäuft)
                && (!IndexLaeuft)
                && (SelectedBildchen != null && !SelectedBildchen.BName.Contains("kein_Fav"))
                && OcAufgabens.Any(b => b.BildFürLinks == false)
                && ListeStammtAusEinemOrdner;
        }

        /// <summary>
        /// True, solange alle Bilder der Liste aus demselben Ordner stammen.
        ///
        /// Die Einzelbild-Befehle leiten ihr Ziel aus dem Pfad des jeweiligen Bildes ab
        /// und sind deshalb gegen gemischte Listen unempfindlich.
        /// <see cref="CommandExecuteAlleBilderInsKeinFavVerschieben"/> berechnet das
        /// Zielverzeichnis dagegen **einmal** aus dem gewählten Bild und schöbe dann
        /// alles dorthin — bei einer Liste aus mehreren Ordnern würde er die Bilder
        /// quer über Ordnergrenzen in ein einziges kein_Fav zusammenkippen, in einem
        /// Rutsch und kaum rückgängig zu machen.
        ///
        /// Deshalb ist der Befehl dann gesperrt. Wieder verfügbar wird er über
        /// „Alle Bilder neu einlesen", das die Liste auf einen Ordner zurücksetzt.
        /// </summary>
        public bool ListeStammtAusEinemOrdner
        {
            get
            {
                // Zwischenstand, solange sich weder die Liste noch ein Pfad geändert hat.
                //
                // Diese Eigenschaft hängt in einem CanExecute, und CanExecute wird über
                // CommandManager.RequerySuggested bei jedem Tastendruck neu ausgewertet.
                // Ohne den Zwischenstand lief bei jedem Druck auf eine Pfeiltaste ein
                // Durchlauf durch die ganze Liste — und zwar der volle: Der Ausstieg
                // greift erst beim ersten abweichenden Ordner, im Normalfall stammt aber
                // alles aus einem. Jedes Element kostete dabei ein Path.GetDirectoryName,
                // also eine Zeichenkette, die gleich wieder weggeworfen wird.
                if (!_ordnerEinheitVeraltet && _ordnerEinheitGeneration == MeinBildchen.PfadGeneration)
                {
                    return _ordnerEinheitStand;
                }

                string? ersterOrdner = null;
                bool einheitlich = true;

                foreach (var bild in OcAufgabens)
                {
                    if (string.IsNullOrWhiteSpace(bild.BName))
                    {
                        continue;
                    }

                    string? ordner = Path.GetDirectoryName(bild.BName);

                    if (ersterOrdner is null)
                    {
                        ersterOrdner = ordner;
                    }
                    else if (!string.Equals(ersterOrdner, ordner, StringComparison.OrdinalIgnoreCase))
                    {
                        einheitlich = false;
                        break;
                    }
                }

                _ordnerEinheitStand = einheitlich;
                _ordnerEinheitGeneration = MeinBildchen.PfadGeneration;
                _ordnerEinheitVeraltet = false;

                return einheitlich;
            }
        }

        /// <summary>Zuletzt gerechnetes Ergebnis von <see cref="ListeStammtAusEinemOrdner"/>.</summary>
        private bool _ordnerEinheitStand;

        /// <summary>Stand von <see cref="MeinBildchen.PfadGeneration"/> bei dieser Rechnung.</summary>
        private int _ordnerEinheitGeneration = -1;

        /// <summary>
        /// Die Bilderliste hat sich geändert — der Zwischenstand gilt nicht mehr. Die
        /// Pfadgeneration allein genügt hier nicht: Ein Bild zu entfernen ändert keinen
        /// einzigen Pfad, kann aber sehr wohl aus einer gemischten Liste eine
        /// einheitliche machen.
        /// </summary>
        private bool _ordnerEinheitVeraltet = true;
        [RelayCommand(CanExecute = nameof(CanExecuteAlleBilderInsKeinFavVerschieben), IncludeCancelCommand = true)]
        private async Task CommandExecuteAlleBilderInsKeinFavVerschieben(CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                PrüfungLäuft = true;

                await MeTa_AlleBilderInsKeinFavVerschieben(token);
            }

            catch (OperationCanceledException)
            {
                // Abbruch ist ok
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
            }

            finally
            {
                PrüfungLäuft = false;
                LabelDropContent = sw.Elapsed.TotalSeconds + " Sek";
                AufgabenView.Refresh();
                UpdateAlleBilderVerschoben();
            }


        }

        private async Task MeTa_AlleBilderInsKeinFavVerschieben(CancellationToken token)
        {

            // Copilot Code


            // ---------- SELECTION SNAPSHOT ----------
            string? vorherSelectedFullName = SelectedBildchen?.BName;
            string? vorherSelectedFileName = Path.GetFileName(vorherSelectedFullName);

            // ---------- GUARDS ----------
            if (vorherSelectedFullName is null)
            {
                return;
            }

            string? baseDir = Path.GetDirectoryName(vorherSelectedFullName);
            if (string.IsNullOrEmpty(baseDir))
            {
                return;
            }

            // ---------- ZIELVERZEICHNIS ----------
            string zielVerzeichnis = Path.Combine(baseDir, "kein_Fav");

            // CreateDirectory ist idempotent (existiert schon → kein Fehler)
            Directory.CreateDirectory(zielVerzeichnis);

            // ---------- SNAPSHOT DER ARBEITSLISTE ----------
            var bilderZuVerschieben = OcAufgabens.Where(b => b.BildFürLinks == false).ToList();

            if (bilderZuVerschieben.Count == 0)
            {
                return;
            }

            // ---------- PROGRESS ----------
            int total = bilderZuVerschieben.Count;
            int done = 0;
            DateTime started = DateTime.Now;

            IProgress<CLProgressStückzahl> progress = new Progress<CLProgressStückzahl>(p =>
                {
                    PercentageValueVerschieben = p.Percent;
                    LabelDropContent = p.Restzeit;
                });

            // ---------- HAUPTSCHLEIFE ----------
            foreach (var bildchen in bilderZuVerschieben)
            {
                token.ThrowIfCancellationRequested();

                string source = bildchen.BName;
                string zielDateiFullName = Path.Combine(zielVerzeichnis, Path.GetFileName(source));

                // Defensive Guards pro Datei
                if (!File.Exists(source) || File.Exists(zielDateiFullName))
                {
                    done++;
                    progress.Report(new CLProgressStückzahl(started, total, done, false));
                    continue;
                }

                try
                {
                    await MieneServices.CopyAndDeleteFileAsync(source, zielDateiFullName, token);

                    // ✅ NUR BEI ERFOLG Model ändern
                    bildchen.BName = zielDateiFullName;
                    bildchen.BildFürLinks = true;

                    done++;
                    OnPropertyChanged(nameof(CountBildchenFürLinks));

                    progress.Report(new CLProgressStückzahl(started, total, done, false));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(
                        $"Fehler beim Verschieben:\n{source}\n\n{ex.Message}",
                        "Verschieben fehlgeschlagen",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
            }

            // ---------- SELECTION WIEDERHERSTELLEN ----------
            if (!string.IsNullOrEmpty(vorherSelectedFileName))
            {
                var wiederZuWählendesBildchen = OcAufgabens.FirstOrDefault(b => Path.GetFileName(b.BName)
                .Equals(vorherSelectedFileName, StringComparison.OrdinalIgnoreCase));

                if (wiederZuWählendesBildchen != null)
                {
                    SelectedBildchen = wiederZuWählendesBildchen;
                }
                else if (OcAufgabens.Count > 0)
                {
                    // Fallback: erstes Bild
                    SelectedBildchen = OcAufgabens[0];
                }
            }

        }

        #endregion

        #region Command Gleiches Bild suchen, Byte vergleich

        private bool CanExecuteSuchenGleichesBildByteVergleich()
        {
            // !IndexLaeuft: Gegenstück zur Sperre am Indexieren – nur ein schwerer
            // Vorgang gleichzeitig, sonst zeigt die gemeinsame Leiste nur einen davon.
            return OcAufgabens.Count > 1 && (!PrüfungLäuft) && (!IndexLaeuft);
        }

        [RelayCommand(CanExecute = nameof(CanExecuteSuchenGleichesBildByteVergleich), IncludeCancelCommand = true)]
        private async Task CommandExecuteSuchenGleichesBildByteVergleich(CancellationToken token)
        {
            // Wie beim Grau-Abgleich: ohne Vergleichsbild kein Massstab. Ist es auf der
            // Platte schon weg (von Hand gelöscht), schlüge jeder Vergleich fehl.
            // Vor dem try, damit das finally die Meldung nicht überschreibt.
            if (SelectedBildchen is null)
            {
                LabelDropContent = "Kein Bild gewählt — der Byte-Abgleich vergleicht mit dem angezeigten Bild.";
                return;
            }

            if (!File.Exists(SelectedBildchen.BName))
            {
                LabelDropContent = "Das angezeigte Bild gibt es nicht mehr — gelöscht oder verschoben.";
                return;
            }

            var sw = Stopwatch.StartNew();
            try
            {
                PrüfungLäuft = true;

                await MeTa_SuchenGleichesBildByteVergleich(token);
            }
            catch (Exception)
            {

            }
            finally
            {
                PrüfungLäuft = false;
                PercentageValueVerschieben = 0.0;
                LabelDropContent = "Gs  " + sw.Elapsed.TotalSeconds.ToString("F2") + " Sek";
                AufgabenView.Refresh();
            }


        }

        private async Task MeTa_SuchenGleichesBildByteVergleich(CancellationToken token)
        {
            //throw new NotImplementedException();
            var sw = Stopwatch.StartNew();
            DateTime started = DateTime.Now;
            IProgress<CLProgressStückzahl> progressStück = new Progress<CLProgressStückzahl>(value => PercentageValueVerschieben = value.Percent);

            var bilder = OcAufgabens.ToList();
            long gszähler = bilder.Count;
            int zähler = 0;

            int total = /*(int)((gszähler * gszähler) + gszähler)*/(int)gszähler;
            object progressLock = new();
            int lastPercent = 0;
            CountInnerZählerTest = 1;

            string vergleichsbild = SelectedBildchen!.BName;

            // Gleich, ungleich, oder null = nicht vergleichbar. Eine Datei, die noch in der
            // Liste steht, aber auf der Platte fehlt (im Explorer gelöscht) oder gerade
            // gesperrt ist, warf hier eine Ausnahme — die brach Parallel.ForEachAsync für
            // alle ab, das leere catch des Commands schluckte sie, und der Lauf endete
            // sofort ohne Wirkung. Wie beim Grau-Abgleich bleibt so eine Datei stehen.
            async Task<bool?> VergleicheAsync(string ziel)
            {
                if (ziel == vergleichsbild || !File.Exists(ziel))
                {
                    return null;
                }

                try
                {
                    return await MieneServices.IsFileGleichAsync(vergleichsbild, ziel, token);
                }
                catch (IOException)
                {
                    return null;
                }
                catch (UnauthorizedAccessException)
                {
                    return null;
                }
            }

            if (MultiByteParallelGleichheit)
            {
                //
                // Aufgabe Paralleler Byte Vergleich:
                // Alle Bilder in der Collection mit dem ausgewählten Bild vergleichen und die Bilder entfernen,
                // die nicht gleich sind. Fortschrittsanzeige mit Prozent und Restzeit.

                var pcCount = Environment.ProcessorCount;
                var results = new ConcurrentBag<string>();

                //  /* var result= *//*await Task.WhenAll(*/
                await Parallel.ForEachAsync(bilder, new ParallelOptions { MaxDegreeOfParallelism = pcCount }, async (filep, _) =>
                {
                    //// Probieren Progress
                    //var pgs = new CLProgressStückzahl(started, gszähler, zähler++, false);

                    //progressStück?.Report(pgs);
                    //LabelDropContent = pgs.Restzeit;

                    //Console.WriteLine($"Task {item} gestartet.");
                    //await Task.Delay(1000); // Simuliert Arbeit
                    if (await VergleicheAsync(filep.BName) == false)
                    {
                        results.Add(filep.BName);
                    }

                    // 2060
                    int current = Interlocked.Increment(ref zähler);
                    int percent = (int)((double)current / total * 100);

                    bool shouldReport = false;
                    lock (progressLock)
                    {
                        if (percent > lastPercent)
                        {
                            lastPercent = percent;
                            shouldReport = true;
                        }
                    }

                    if (shouldReport)
                    {
                        CountInnerZählerTest++;
                        var pgs = new CLProgressStückzahl(started, total, current, false);
                        progressStück?.Report(pgs);
                        await Application.Current.Dispatcher.InvokeAsync(() =>
                        {
                            LabelDropContent = "Rest " + pgs.Restzeit + "  ( " + pgs.StückPerSecond.ToString("F0") + " Stk/Sek )";
                        });
                    }

                    //Console.WriteLine($"Task {item} beendet.");
                });

                foreach (var item in results)
                {
                    if (File.Exists(item) & (item != SelectedBildchen?.BName))
                    {
                        // Bildchen aus der Collection entfernen
                        var bildchen = OcAufgabens.FirstOrDefault(b => b.BName == item);
                        if (bildchen != null)
                        {
                            OcAufgabens.Remove(bildchen);
                        }
                    }
                }
                //
            }
            else
            {
                //Einzelner Byte Vergleich, langsam, da jedes Bild nacheinander geprüft wird
                foreach (var item in bilder)
                {
                    var pgs = new CLProgressStückzahl(started, gszähler, zähler++, false);

                    progressStück?.Report(pgs);
                    LabelDropContent = pgs.Restzeit;

                    if (await VergleicheAsync(item.BName) == false)
                    {
                        // Bildchen aus der Collection entfernen
                        OcAufgabens.Remove(item);
                    }
                }
            }








        }


        #endregion

        #region Command Ungefähr Gleiches Bild suchen, max 10 % Abweichung

        private bool CanExecuteSuchenUngefährGleichesBild()
        {
            return OcAufgabens.Count > 1 && (!PrüfungLäuft) && (!IndexLaeuft);

        }

        [RelayCommand(CanExecute = nameof(CanExecuteSuchenUngefährGleichesBild), IncludeCancelCommand = true)]
        private async Task CommandExecuteSuchenUngefährGleichesBild(CancellationToken token)
        {
            // Ohne gewähltes Bild ergab der Hash 0, und fast die ganze Liste wurde
            // aussortiert. Vor dem try, damit das finally die Meldung nicht überschreibt.
            if (SelectedBildchen is null)
            {
                LabelDropContent = "Kein Bild gewählt — der Grau-Abgleich vergleicht mit dem angezeigten Bild.";
                return;
            }

            var sw = Stopwatch.StartNew();
            try
            {
                PrüfungLäuft = true;

                await MeTa_SuchenUngefährGleichesBild(token);
            }
            catch (Exception)
            {

            }
            finally
            {
                PrüfungLäuft = false;
                PercentageValueVerschieben = 0.0;
                LabelDropContent = sw.Elapsed.TotalSeconds.ToString("F2") + " Sek";
                AufgabenView.Refresh();
            }


        }

        private async Task MeTa_SuchenUngefährGleichesBild(CancellationToken token)
        {
            //throw new NotImplementedException();
            var sw = Stopwatch.StartNew();
            DateTime started = DateTime.Now;
            IProgress<CLProgressStückzahl> progressStück = new Progress<CLProgressStückzahl>(value => PercentageValueVerschieben = value.Percent);

            var bilder = OcAufgabens.ToList();
            long gszähler = bilder.Count - 1;
            int zähler = 0;

            if (MultiByteParallelGleichheit)
            {
                // Paralleler Vergleich mit Hamming Distance:
                ulong hash2 = await MieneServices.GetImageHash(SelectedBildchen?.BName, token);

                // Hash 0 heisst „nicht lesbar": Ein lesbares Bild hat immer mindestens ein
                // Feld, das nicht dunkler als der Durchschnitt ist. Ist das Vergleichsbild
                // unlesbar, gibt es keinen Massstab — dann nichts aussortieren.
                if (hash2 == 0)
                {
                    return;
                }

                var pcCount = Environment.ProcessorCount;
                var results = new ConcurrentBag<string>();

                await Parallel.ForEachAsync(bilder, new ParallelOptions { MaxDegreeOfParallelism = pcCount }, async (filep, _) =>
                {
                    var pgs = new CLProgressStückzahl(started, gszähler, zähler++, false);
                    progressStück?.Report(pgs);
                    LabelDropContent = "Rest  " + pgs.Restzeit;
                    if (File.Exists(filep.BName) & (filep.BName != SelectedBildchen?.BName))
                    {
                        ulong hash1 = await MieneServices.GetImageHash(filep.BName, token);
                        // ulong hash2 = await MieneServices.GetImageHash(SelectedBildchen?.BName);
                        int distance = await MieneServices.HammingDistance(hash1, hash2, token);

                        // Unlesbare Bilder (Hash 0) bleiben: Über sie lässt sich nichts sagen.
                        if (hash1 != 0 && distance > 10)
                        {
                            results.Add(filep.BName);
                        }
                    }
                });

                foreach (var item in results)
                {
                    if (File.Exists(item) & (item != SelectedBildchen?.BName))
                    {
                        // Bildchen aus der Collection entfernen
                        var bildchen = OcAufgabens.FirstOrDefault(b => b.BName == item);
                        if (bildchen != null)
                        {
                            OcAufgabens.Remove(bildchen);
                        }
                    }
                }

            }
            else
            {
                // Einzen prüfen, langsam, da jedes Bild nacheinander geprüft wird
                ulong hash2 = await MieneServices.GetImageHash(SelectedBildchen?.BName, token);

                // Unlesbares Vergleichsbild: kein Massstab, nichts aussortieren (siehe oben).
                if (hash2 == 0)
                {
                    return;
                }

                foreach (var item in bilder)
                {
                    var pgs = new CLProgressStückzahl(started, gszähler, zähler++, false);

                    progressStück?.Report(pgs);

                    LabelDropContent = "Rest  " + pgs.Restzeit;

                    if (File.Exists(item.BName) & (item.BName != SelectedBildchen?.BName))
                    {
                        ulong hash1 = await MieneServices.GetImageHash(item.BName, token);
                        // ulong hash2 = await MieneServices.GetImageHash(SelectedBildchen?.BName);

                        int distance = await MieneServices.HammingDistance(hash1, hash2, token);

                        // Unlesbare Bilder (Hash 0) bleiben: Über sie lässt sich nichts sagen.
                        if (hash1 != 0 && distance > 10)
                        {
                            // Bildchen aus der Collection entfernen
                            OcAufgabens.Remove(item);
                        }
                    }
                }
            }



        }

        #endregion

        #region Command Fenster Minimieren

        /// <summary>
        /// Überprüft, ob das Fenster minimiert werden kann.
        /// </summary>
        /// <returns></returns>
        private bool CanExecuteFensterMinimieren()
        {
            return true;
        }

        /// <summary>
        /// Minimizes the currently active window of the application.
        /// </summary>
        /// <remarks>This method ensures that the window state is updated on the UI thread by invoking the
        /// operation through the application's dispatcher. If no window is currently active, the method performs no
        /// action.</remarks>
        [RelayCommand(CanExecute = nameof(CanExecuteFensterMinimieren))]
        private void CommandExecuteFensterMinimieren()
        {
            Application.Current.Dispatcher.Invoke(() =>
            {
                // Aktuelles Fenster minimieren
                var currentWindow = Application.Current.Windows.OfType<Window>().SingleOrDefault(w => w.IsActive);
                if (currentWindow != null)
                {
                    currentWindow.WindowState = WindowState.Minimized;
                }
            });
        }

        #endregion

        #region Command Alle Bilder miteinander auf Byte Gleichheit prüfen
        private bool CanExecuteAlleBilderMiteinanderAufByteGleichheitPrüfen()
        {
            return OcAufgabens.Count > 1 && (!PrüfungLäuft) && (!IndexLaeuft) /*&& (!MultiByteParallelGleichheit)*/;

        }

        [RelayCommand(CanExecute = nameof(CanExecuteAlleBilderMiteinanderAufByteGleichheitPrüfen), IncludeCancelCommand = true)]
        private async Task CommandExecuteAlleBilderMiteinanderAufByteGleichheitPrüfen(CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                PrüfungLäuft = true;

                await MeTa_AlleBilderMiteinanderAufByteGleichheitPrüfenAsync(token);
            }
            catch (Exception)
            {

            }
            finally
            {
                PrüfungLäuft = false;
                LabelDropContent = "Gs  " + sw.Elapsed.TotalSeconds.ToString("F2") + " Sek";
                PercentageValueVerschieben = 0.0;
                AufgabenView.Refresh();
            }


        }

        private async Task MeTa_AlleBilderMiteinanderAufByteGleichheitPrüfenAsync(CancellationToken token)
        {
            //throw new NotImplementedException();
            // 1574

            var sw = Stopwatch.StartNew();
            DateTime started = DateTime.Now;
            IProgress<CLProgressStückzahl> progressStück = new Progress<CLProgressStückzahl>(value => PercentageValueVerschieben = value.Percent);

            var bilder = OcAufgabens.ToList();
            long gszähler = bilder.Count;
            int zähler = 0;
            CountInnerZählerTest = 1;

            if (MultiByteParallelGleichheit)
            {
                //  return;
                //
                // Aufgabe Paralleler Byte Vergleich:
                // Alle Bilder in der Collection mit dem ausgewählten Bild vergleichen und die Bilder entfernen,
                // die nicht gleich sind. Fortschrittsanzeige mit Prozent und Restzeit.

                var pcCount = Environment.ProcessorCount;
                var results = new ConcurrentBag<string>();

                // Bilder, die sich nicht lesen liessen (verschoben, gesperrt). Sie bleiben in
                // der Liste: Über sie lässt sich nichts sagen.
                var nichtLesbar = new ConcurrentBag<string>();

                int total = (int)((gszähler * gszähler) + gszähler);
                object progressLock = new object();
                int lastPercent = 0;


                foreach (var item1 in bilder)
                {
                    // Jede Aufgabe öffnet item1 selbst, statt einen gemeinsamen Stream zu teilen.
                    // IsFileGleich2Async liest den übergebenen Stream ab seiner aktuellen
                    // Position und spult nie zurück: Nach dem ersten Vergleich stand er am
                    // Ende oder mittendrin, alle weiteren galten als „nicht gleich". Dazu
                    // lasen mehrere Aufgaben gleichzeitig aus demselben Stream.
                    await Parallel.ForEachAsync(bilder, new ParallelOptions { MaxDegreeOfParallelism = pcCount }, async (filep, _) =>
                    {
                        if (item1.BName != filep.BName)
                        {
                            if (File.Exists(item1.BName) & File.Exists(filep.BName))
                            {
                                // Zwischen File.Exists und dem Öffnen kann eine Datei verschwinden
                                // oder gesperrt werden. Das brach vorher den ganzen Lauf ab, und
                                // das leere catch im Befehl schluckte es. Welche der beiden Dateien
                                // es war, sagt die Ausnahme nicht verlässlich — beide behalten ist
                                // besser als ein Bild zu Unrecht auszusortieren.
                                bool gleich2;
                                try
                                {
                                    gleich2 = await MieneServices.IsFileGleichAsync(item1.BName, filep.BName, token);
                                }
                                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                                {
                                    nichtLesbar.Add(item1.BName);
                                    nichtLesbar.Add(filep.BName);
                                    gleich2 = false;
                                }

                                if (gleich2)
                                {
                                    results.Add(item1.BName);
                                }
                            }
                        }


                        //zähler++;

                        // Vom Copilot gelöstes Problem mit der Progress Anzeige, da die Bilder parallel geprüft werden
                        // und somit die Fortschrittsanzeige nicht mehr linear ist,
                        // sondern je nach Geschwindigkeit der einzelnen Tasks variiert.
                        // Daher wird hier der Fortschritt anhand der Anzahl der geprüften Bilder berechnet und angezeigt.
                        // Kommentar ein bischen blödsinnig
                        int current = Interlocked.Increment(ref zähler);
                        int percent = (int)((double)current / (double)total * 100);

                        bool shouldReport = false;
                        lock (progressLock)
                        {
                            if (percent > lastPercent)
                            {
                                lastPercent = percent;
                                shouldReport = true;
                            }
                        }

                        if (shouldReport)
                        {
                            CountInnerZählerTest++;
                            var pgs = new CLProgressStückzahl(started, total, current, false);
                            progressStück?.Report(pgs);
                            await Application.Current.Dispatcher.InvokeAsync(() =>
                            {
                                LabelDropContent = "Rest " + pgs.Restzeit + "  ( " + pgs.StückPerSecond.ToString("F0") + " Stk/Sek )";
                            });
                        }

                    });
                }

                // Aussortiert wird nur nach vollständigem Durchlauf, nicht mehr im finally.
                // Dort lief es auch beim Abbrechen: results war dann erst angefangen, und
                // jedes noch nicht geprüfte Bild flog aus der Liste — nach einem frühen
                // Abbruch war sie leer.

                // Rückwärts durchlaufen, damit Indizes nicht verschoben werden
                for (int i = OcAufgabens.Count - 1; i >= 0; i--)
                {
                    MeinBildchen? item = OcAufgabens[i];
                    if (!results.Contains(item.BName) && !nichtLesbar.Contains(item.BName))
                    {
                        // Bildchen aus der Collection entfernen
                        OcAufgabens.Remove(item);
                    }
                }
            }
            else
            {
                //Einzelner Byte Vergleich, langsam, da jedes Bild nacheinander geprüft wird

                //List<MeinBildchen> li= new List<MeinBildchen>();
                var results = new ConcurrentBag<MeinBildchen>();

                // Bilder, die sich nicht lesen liessen — bleiben in der Liste (wie im Multi-Zweig).
                var nichtLesbar = new ConcurrentBag<string>();

                foreach (var item1 in bilder)
                {
                    await Task.Run(async () =>
                    {
                        // Eine verschwundene oder gesperrte Datei brach vorher schon hier den
                        // ganzen Lauf ab — ohne Meldung, mit halb aussortierter Liste.
                        FileStream stream1;
                        try
                        {
                            stream1 = new FileStream(item1.BName, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, true);
                        }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                        {
                            nichtLesbar.Add(item1.BName);
                            return;
                        }

                        using var stream1Freigabe = stream1;
                        foreach (var item2 in bilder)
                        {
                            var pgs = new CLProgressStückzahl(started, gszähler * gszähler - gszähler, zähler++, false);
                            progressStück?.Report(pgs);
                            LabelDropContent = pgs.Restzeit;

                            if (item1.BName != item2.BName)
                            {
                                if (File.Exists(item1.BName) & File.Exists(item2.BName))
                                {
                                    //var gleich = await MieneServices.IsFileGleichAsync(item1.BName, item2.BName, token);

                                    // stream1 ist schon offen — schlägt es fehl, liegt es an item2.
                                    bool gleich2;
                                    try
                                    {
                                        gleich2 = await MieneServices.IsFileGleich2Async(stream1, item2.BName, token);
                                    }
                                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                                    {
                                        nichtLesbar.Add(item2.BName);
                                        gleich2 = false;
                                    }

                                    if (gleich2)
                                    {
                                        results.Add(item1);

                                        // Position anpassen, damit die Bilder neben einander liegen, da sie gleich sind
                                        var index1 = OcAufgabens.IndexOf(item1);
                                        var index2 = OcAufgabens.IndexOf(item2);
                                        // Nur ein Duplikat weiter hinten heranholen. Jedes Paar wird
                                        // zweimal gefunden (A–B, dann B–A); beim zweiten Mal steht es
                                        // schon davor, und Move(index2, index1 + 1) riss es wieder
                                        // auseinander: [B, A, X] → [A, X, B].
                                        if (index2 > index1 + 1)
                                        {
                                            Application.Current.Dispatcher.Invoke(() =>
                                            {
                                                OcAufgabens.Move(index2, index1 + 1);
                                            });

                                        }
                                        else
                                        {
                                            //Debug.WriteLine("nicht gleich  " + item2.BName);
                                            //Debug.WriteLine("pgs  " + pgs.StückPerSecond);
                                        }
                                    }
                                }
                            }

                            // Hier stand „Version = … Stk/Sek": Das überschrieb die angezeigte
                            // Versionsnummer der App bis zum Neustart.
                        }

                    }, token);


                    if (!results.Contains(item1) && !nichtLesbar.Contains(item1.BName))
                    {
                        OcAufgabens.Remove(item1);

                    }
                }
            }
        }



        #endregion

        #region Command Bild ins KI Fehler verschieben
        private bool CanExecuteBildInsKIFehlerVerschiebenCommand()
        {
            return SelectedBildchen != null && !PrüfungLäuft && !IndexLaeuft;
        }

        [RelayCommand(CanExecute = nameof(CanExecuteBildInsKIFehlerVerschiebenCommand))]
        private async Task CommandExecuteBildInsKIFehlerVerschieben()
        {
            // copilot Lösung, die den Code aufräumt und die Logik beibehält

            // ---------- GUARDS (Null & State) ----------

            if (SelectedBildchen?.BName is not string source)
            {
                return;
            }

            string? baseDirectory = Path.GetDirectoryName(source);
            if (string.IsNullOrEmpty(baseDirectory))
            {
                return;
            }

            // ---------- PATHS (jetzt garantiert non-null) ----------

            string zielVerzeichnis = Path.Combine(baseDirectory, "KI_Fehler");
            string zielDateiFullName = Path.Combine(zielVerzeichnis, Path.GetFileName(source));

            PrüfungLäuft = true;
            bool moveErfolgreich = false;

            var sw = Stopwatch.StartNew();


            try
            {
                if (!File.Exists(source))
                {
                    return;
                }

                if (!Directory.Exists(zielVerzeichnis))
                {
                    Directory.CreateDirectory(zielVerzeichnis);
                }

                if (File.Exists(zielDateiFullName))
                {
                    MessageBox.Show(
                        "Die Datei existiert bereits im Zielverzeichnis:\n" + zielDateiFullName,
                        "Datei vorhanden",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                // ✅ Dateisystem async
                await Task.Run(() => File.Move(source, zielDateiFullName));
                CLconverterStringZuKleinemImage.InvalidateCache(source);
                moveErfolgreich = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Fehler beim Verschieben der Datei:\n\n" + ex.Message,
                    "Verschieben fehlgeschlagen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                sw.Stop();
                Debug.WriteLine($"Dauer: {sw.ElapsedMilliseconds} ms");
                PrüfungLäuft = false;
            }

            if (!moveErfolgreich)
            {
                return;
            }

            // ✅ Model / Collection Update NUR bei Erfolg
            var bildchen = OcAufgabens.FirstOrDefault(b => b.BName == source);
            if (bildchen != null)
            {
                bildchen.BName = zielDateiFullName;
                bildchen.BildFürLinks = true;

                OnPropertyChanged(nameof(SelectedBildchen));
                OnPropertyChanged(nameof(CountBildchenFürLinks));
            }

            // Daran hängt BTN_VerschieberRückgängigMachen und Strg+Z. Ohne diese Zeile
            // holte Rückgängig die letzte kein_Fav-Verschiebung zurück statt dieser hier.
            BildchenVorher = zielDateiFullName;

            // Weiter zum nächsten noch nicht weggelegten Bild — wie beim ↓ nach kein_Fav.
            //
            // VOR dem Refresh, genau wie dort: MoveToNextNichtLinkesBild sucht über
            // BildFürLinks, und das ist oben schon gesetzt. Nach dem Refresh stünde die
            // aktuelle Position womöglich woanders.
            MoveToNextNichtLinkesBild();

            AufgabenView.Refresh();

            // Nicht über UpdateAlleBilderVerschoben: Das schaltet auch den roten
            // Hintergrund, und der gehört allein zu kein_Fav. Begründung des
            // Nachmeldens dort.
            CommandExecuteAlleBilderNeuEinlesenCommand.NotifyCanExecuteChanged();

        }

        #endregion

        #region Command Bild ins Besonders-Verzeichnis verschieben

        private bool CanExecuteBildInsBesondersVerschieben()
        {
            return SelectedBildchen != null && !PrüfungLäuft && !IndexLaeuft;
        }

        /// <summary>
        /// Verschiebt das gewählte Bild in den Unterordner „Besonders" (Shift+↓).
        /// Gegenstück zu kein_Fav (↓) und KI_Fehler (K), nur mit anderem Ziel.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteBildInsBesondersVerschieben))]
        private async Task CommandExecuteBildInsBesondersVerschieben()
        {
            await VerschiebeAktuellesBildInUnterordnerAsync("Besonders");
        }

        /// <summary>
        /// Verschiebt das gewählte Bild in einen Unterordner seines aktuellen Ordners
        /// und zieht die Liste nach. Der Ordner wird bei Bedarf angelegt; existiert die
        /// Datei am Ziel bereits, passiert nichts ausser einem Hinweis.
        ///
        /// <b>Springt danach zum nächsten noch nicht weggelegten Bild</b> — dasselbe tun
        /// auch ↓ (kein_Fav) und K (KI_Fehler). Das gehört zum Vertrag dieser Methode und
        /// nicht in den einzelnen Befehl, damit kein weiterer Aufrufer es vergisst.
        /// Bei einem gescheiterten Verschieben bleibt die Auswahl stehen.
        /// </summary>
        private async Task VerschiebeAktuellesBildInUnterordnerAsync(string unterordner)
        {
            if (SelectedBildchen?.BName is not string source)
            {
                return;
            }

            string? baseDirectory = Path.GetDirectoryName(source);
            if (string.IsNullOrEmpty(baseDirectory))
            {
                return;
            }

            string zielVerzeichnis = Path.Combine(baseDirectory, unterordner);
            string zielDateiFullName = Path.Combine(zielVerzeichnis, Path.GetFileName(source));

            PrüfungLäuft = true;
            bool moveErfolgreich = false;

            var sw = Stopwatch.StartNew();

            try
            {
                if (!File.Exists(source))
                {
                    return;
                }

                if (!Directory.Exists(zielVerzeichnis))
                {
                    Directory.CreateDirectory(zielVerzeichnis);
                }

                if (File.Exists(zielDateiFullName))
                {
                    MessageBox.Show(
                        "Die Datei existiert bereits im Zielverzeichnis:\n" + zielDateiFullName,
                        "Datei vorhanden",
                        MessageBoxButton.OK,
                        MessageBoxImage.Information);
                    return;
                }

                await Task.Run(() => File.Move(source, zielDateiFullName));
                CLconverterStringZuKleinemImage.InvalidateCache(source);
                moveErfolgreich = true;
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    "Fehler beim Verschieben der Datei:\n\n" + ex.Message,
                    "Verschieben fehlgeschlagen",
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }
            finally
            {
                sw.Stop();
                Debug.WriteLine($"Verschieben nach '{unterordner}': {sw.ElapsedMilliseconds} ms");
                PrüfungLäuft = false;
            }

            if (!moveErfolgreich)
            {
                return;
            }

            var bildchen = OcAufgabens.FirstOrDefault(b => b.BName == source);
            if (bildchen != null)
            {
                bildchen.BName = zielDateiFullName;
                bildchen.BildFürLinks = true;

                OnPropertyChanged(nameof(SelectedBildchen));
                OnPropertyChanged(nameof(CountBildchenFürLinks));
            }

            // Daran hängt BTN_VerschieberRückgängigMachen und Strg+Z.
            BildchenVorher = zielDateiFullName;

            // Weiter zum nächsten noch nicht weggelegten Bild — wie bei ↓ und K.
            //
            // VOR dem Refresh, genau wie dort: MoveToNextNichtLinkesBild sucht über
            // BildFürLinks, und das ist oben schon gesetzt.
            MoveToNextNichtLinkesBild();

            AufgabenView.Refresh();

            // Wie bei K: nachmelden, ohne den roten Hintergrund anzufassen.
            CommandExecuteAlleBilderNeuEinlesenCommand.NotifyCanExecuteChanged();
        }

        #endregion

        #region Command Alle Bilder SHA256 Abgleich prüfen
        private bool CanExecuteAlleBilderSHA256AbgleichPrüfen()
        {
            return OcAufgabens.Count > 1 && (!PrüfungLäuft) && (!IndexLaeuft) /*&& (!MultiByteParallelGleichheit)*/;
        }

        [RelayCommand(CanExecute = nameof(CanExecuteAlleBilderSHA256AbgleichPrüfen), IncludeCancelCommand = true)]
        private async Task CommandExecuteAlleBilderSHA256AbgleichPrüfen(CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            string hinweis = string.Empty;
            try
            {
                PrüfungLäuft = true;

                if (!await MeTa_AlleBilderSHA256AbgleichPrüfenAsync(token))
                {
                    hinweis = "Keine Doppelten gefunden — die Liste bleibt unverändert.  ";
                }
            }
            catch (Exception)
            {

            }
            finally
            {
                PrüfungLäuft = false;
                LabelDropContent = hinweis + "Gs  " + sw.Elapsed.TotalSeconds.ToString("F2") + " Sek";
                PercentageValueVerschieben = 0.0;
                AufgabenView.Refresh();
            }

        }

        /// <returns><c>false</c>, wenn kein einziges Paar gefunden wurde — dann bleibt die Liste, wie sie war.</returns>
        private async Task<bool> MeTa_AlleBilderSHA256AbgleichPrüfenAsync(CancellationToken token)
        {
            // throw new NotImplementedException();
            // 2054

            var sw = Stopwatch.StartNew();
            DateTime started = DateTime.Now;
            IProgress<CLProgressStückzahl> progressStück = new Progress<CLProgressStückzahl>(value =>
            {
                // Wird auf dem UI-Thread ausgeführt – sichere, zentrale Aktualisierung
                PercentageValueVerschieben = value.Percent;
                LabelDropContent = "Rest " + value.Restzeit + "  ( " + value.StückPerSecond.ToString("F0") + " Stk/Sek )";
            });



            var bilder = OcAufgabens.ToList();
            long gszähler = bilder.Count;
            int zähler = 0;
            CountInnerZählerTest = 1;

            // Läuft immer; die Checkbox steuert nur, wie viele Dateien gleichzeitig
            // gelesen werden: Laut ihrem Tooltip lohnt Parallelität nur bei
            // einer schnellen Platte, auf einer langsamen liest eine nach der anderen.
            {
                //  return;
                //
                // Aufgabe Paralleler Byte Vergleich:
                // Alle Bilder in der Collection mit dem ausgewählten Bild vergleichen und die Bilder entfernen,
                // die nicht gleich sind. Fortschrittsanzeige mit Prozent und Restzeit.

                var pcCount = MultiByteParallelGleichheit ? Environment.ProcessorCount : 1;
                var results = new ConcurrentBag<CLSHA256Bild>();

                // Dateien, die sich nicht lesen liessen (verschoben, gesperrt). Sie bleiben in
                // der Liste: Über sie lässt sich nichts sagen.
                var nichtLesbar = new ConcurrentBag<string>();


                int total = (int)bilder.Count;
                object progressLock = new object();
                int lastPercent = 0;


                CountInnerZählerTest = 1;
                await Parallel.ForEachAsync(bilder, new ParallelOptions { MaxDegreeOfParallelism = pcCount }, async (filep, _) =>
                {

                    // Eine fehlende oder gesperrte Datei brach vorher den ganzen Lauf ab, und
                    // das leere catch im Befehl schluckte es. Abbrechen (OperationCanceled)
                    // wird bewusst nicht gefangen.
                    string hash2;
                    try
                    {
                        hash2 = await MieneServices.GetFileHashSHA256Async(filep.BName, token);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Nur stehen lassen, was noch da ist: Eine im Explorer gelöschte
                        // Datei ist kein Duplikat mehr, sondern ein toter Eintrag — sie
                        // stünde sonst zwischen den Gleichen und zeigte nichts.
                        if (File.Exists(filep.BName))
                        {
                            nichtLesbar.Add(filep.BName);
                        }

                        hash2 = string.Empty;
                    }

                    // PositionAnzeige wird nicht mehr gesetzt: Sie wurde nirgends gelesen, und
                    // AufgabenView.IndexOf lief hier parallel aus Hintergrund-Fäden auf der
                    // Ansicht der Oberfläche — bei n Bildern n × n Schritte.
                    if (hash2.Length > 0)
                    {
                        var cl = new CLSHA256Bild();
                        cl.Name = filep.BName;
                        cl.Hash = hash2;
                        results.Add(cl);
                    }


                    int current = Interlocked.Increment(ref zähler);
                    int percent = (int)((double)current / total * 100);

                    bool shouldReport = false;
                    lock (progressLock)
                    {
                        if (percent > lastPercent)
                        {
                            lastPercent = percent;
                            shouldReport = true;
                        }
                    }

                    if (shouldReport)
                    {
                        CountInnerZählerTest++;
                        var pgs = new CLProgressStückzahl(started, total, current, false);
                        progressStück?.Report(pgs);

                    }
                });


                // Paralleler Vergleich der Hashes
                zähler = 0;
                total = results.Count * results.Count + results.Count;
                CountInnerZählerTest = 1;
                var pgsL = new CLProgressStückzahl(started, 100, (long)(100D / 3D), false);
                progressStück?.Report(pgsL);

                var results2 = new ConcurrentBag<CLSHA256Bild>();
                await Task.Run(async () =>
                {
                    foreach (var item in results)
                    {
                        // Der Token an Task.Run wird nur vor dem Start geprüft. Ohne diese
                        // Zeile liefe der Hash-Vergleich nach dem Abbrechen zu Ende, und
                        // danach würde trotzdem aussortiert.
                        token.ThrowIfCancellationRequested();

                        // Leider ohne Fortschrittsanzeige
                        //await Parallel.ForEachAsync(results, new ParallelOptions { MaxDegreeOfParallelism = pcCount-1 }, async (cl, _) =>
                        //{
                        //    if (item.Name != cl.Name)
                        //    {
                        //        if (item.Hash == cl.Hash)
                        //        {
                        //            if (!results2.Any(r => r.Name == item.Name))
                        //            {
                        //                results2.Add(cl);
                        //            }

                        //            if (!results2.Any(r => r.Name == item.Name))
                        //            {
                        //                results2.Add(item);
                        //            }
                        //        }
                        //    }

                        foreach (var cl in results)
                        {
                            if (item.Name != cl.Name)
                            {
                                if (item.Hash == cl.Hash)
                                {
                                    if (!results2.Any(r => r.Name == item.Name))
                                    {
                                        results2.Add(cl);
                                    }

                                    if (!results2.Any(r => r.Name == item.Name))
                                    {
                                        results2.Add(item);
                                    }
                                }
                            }
                        }

                        int current = Interlocked.Increment(ref zähler);
                        int percent = (int)((double)current / total * 100);

                        bool shouldReport = false;
                        lock (progressLock)
                        {
                            if (percent > lastPercent)
                            {
                                lastPercent = percent;
                                shouldReport = true;
                            }
                        }

                        if (shouldReport)
                        {
                            CountInnerZählerTest++;
                            var pgs = new CLProgressStückzahl(started, total, current, false);
                            progressStück?.Report(pgs);
                        }
                    }
                }, token);


                pgsL = new CLProgressStückzahl(started, 100, (long)(2D / 3D * 100D), false);
                progressStück?.Report(pgsL);


                CountInnerZählerTest = 0;

                // Kein Paar: nichts aussortieren. Sonst flog die ganze Liste heraus — übrig
                // blieb nur das angezeigte Bild ohne Listeneintrag, und über ihm der
                // Hinweis „Bild hier ablegen" der leeren Liste.
                if (results2.IsEmpty)
                {
                    return false;
                }

                // Bildchen aus der Collection entfernen

                // Rückwärts durchlaufen, damit Indizes nicht verschoben werden
                for (int i = OcAufgabens.Count - 1; i >= 0; i--)
                {
                    //MeinBildchen item = OcAufgabens[i];
                    MeinBildchen item = OcAufgabens.ElementAt(i);
                    var gh = item.BName;

                    if (!results2.Any(r => r.Name == gh) && !nichtLesbar.Contains(gh))
                    {
                        // Bildchen aus der Collection entfernen
                        OcAufgabens.Remove(item);
                    }

                }

                // Gleiche nebeneinander. Nach Namen sortiert standen die Mitglieder einer
                // Gruppe verstreut zwischen anderen Gruppen — „a.jpg" neben „b.jpg", obwohl
                // a zu x und b zu y gehört. Die Gruppen folgen einander in der Namensfolge
                // ihres ersten Bildes, innerhalb einer Gruppe nach Namen; nicht lesbare
                // Dateien ans Ende.
                //
                // Wie bei „Treffer übernehmen": CustomSort aus, sonst ordnete die Ansicht
                // wieder nach Namen. Das nächste Einlesen setzt die Namensfolge zurück.
                var hashJeName = results2.GroupBy(r => r.Name).ToDictionary(g => g.Key, g => g.First().Hash);
                var namensfolge = new NaturalStringComparer();

                var reihenfolge = OcAufgabens
                    .Where(b => hashJeName.ContainsKey(b.BName))
                    .GroupBy(b => hashJeName[b.BName])
                    .Select(g => g.OrderBy(b => b.BName, namensfolge).ToList())
                    .OrderBy(g => g[0].BName, namensfolge)
                    .SelectMany(g => g)
                    .Concat(OcAufgabens.Where(b => !hashJeName.ContainsKey(b.BName)).OrderBy(b => b.BName, namensfolge))
                    .ToList();

                object? gewählt = AufgabenView.CurrentItem;
                AufgabenView.CustomSort = null;

                // Move statt Clear/Add: Die Einträge bleiben dieselben, samt Markierungen.
                for (int i = 0; i < reihenfolge.Count; i++)
                {
                    int alt = OcAufgabens.IndexOf(reihenfolge[i]);
                    if (alt != i)
                    {
                        OcAufgabens.Move(alt, i);
                    }
                }

                if (gewählt != null)
                {
                    AufgabenView.MoveCurrentTo(gewählt);
                }

                pgsL = new CLProgressStückzahl(started, 100, (long)(3D / 3D * 100D), false);
                progressStück?.Report(pgsL);




            }

            return true;
        }
        #endregion

        #region Bildersuche (Index-Leiste & Filter-Popover)

        /// <summary>Analysiert das gewählte Bild per CLIP (erkennt Begriffe).</summary>
        private readonly BildAnalyseService _bildAnalyse = new();

        /// <summary>Personen im Bild (YOLOX), für den Personenfilter von „Ähnliche Form".</summary>
        private readonly PersonenService _personen = new();

        /// <summary>Körperhaltungen für „Ähnliche Form"; nutzt die Personenrahmen von <see cref="_personen"/>.</summary>
        private HaltungsService? _haltungsDienst;
        private HaltungsService HaltungsDienst => _haltungsDienst ??= new HaltungsService(_personen);

        /// <summary>True, wenn die schlanke Such-/Index-Leiste eingeblendet ist.</summary>
        [ObservableProperty]
        public partial bool IsSuchleisteOffen { get; set; }

        /// <summary>True, wenn die Schnell-Liste (alle Miniaturen im Popup) eingeblendet ist.</summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildListeToggleCommand))]
        public partial bool IsBildListeOffen { get; set; }

        /// <summary>Die Zeilen der Schnell-Liste (je <see cref="BildListeSpalten"/> Kacheln) – ermöglicht zeilenweise Virtualisierung.</summary>
        [ObservableProperty]
        public partial ObservableCollection<System.Collections.Generic.IReadOnlyList<Bildersuche.BildListeItem>> BildListeZeilen { get; set; } = new();

        /// <summary>Die Zeile, die das aktuell gewählte Bild enthält (zum Sichtbar-Scrollen).</summary>
        [ObservableProperty]
        public partial System.Collections.Generic.IReadOnlyList<Bildersuche.BildListeItem>? AktuelleZeile { get; set; }

        /// <summary>Feste Spaltenzahl pro Zeile (die Popup-Breite ist fix).</summary>
        private const int BildListeSpalten = 5;

        /// <summary>True, während die Vorschaubilder der Schnell-Liste im Hintergrund laden.</summary>
        [ObservableProperty]
        public partial bool BildListeLaedt { get; set; }

        private CancellationTokenSource? _bildListeCts;

        /// <summary>True, sobald die Schnell-Liste einmal vollständig geladen wurde.</summary>
        private bool _bildListeGeladen;

        /// <summary>True, wenn sich die Bilderliste seither geändert hat (Cache verwerfen).</summary>
        private bool _bildListeVeraltet;

        /// <summary>
        /// Kacheln, die das Kachel-Panel gerade zeigt. Die Ladeschleife nimmt sie vor der
        /// übrigen Reihe — wer beim Überfliegen weit scrollt, soll dort Bilder sehen und
        /// nicht warten, bis die Schleife von der Startstelle aus angekommen ist. Nur im
        /// UI-Faden benutzt: Schleife und Panel laufen beide dort.
        /// </summary>
        private readonly System.Collections.Generic.Queue<Bildersuche.BildListeItem> _bildListeVorrang = new();

        /// <summary>
        /// Meldet die Kacheln der sichtbaren Zeilen. Ersetzt die vorige Meldung: Was aus dem
        /// Sichtfenster gescrollt ist, hat keinen Vorrang mehr.
        /// </summary>
        internal void BildListeSichtbareMelden(System.Collections.Generic.IEnumerable<Bildersuche.BildListeItem> sichtbar)
        {
            _bildListeVorrang.Clear();
            foreach (var kachel in sichtbar)
            {
                if (kachel.Thumb is null)
                {
                    _bildListeVorrang.Enqueue(kachel);
                }
            }
        }

        // Beim Schließen (Button, Klick außerhalb, Kachelklick) das Befüllen abbrechen.
        partial void OnIsBildListeOffenChanged(bool value)
        {
            if (!value)
            {
                _bildListeCts?.Cancel();
            }
        }

        /// <summary>Kurzstatus der Bildanalyse (z. B. „Analysiere…", „6 Begriffe erkannt").</summary>
        [ObservableProperty]
        public partial string AnalyseStatus { get; set; } = string.Empty;

        /// <summary>True während die Analyse läuft (für einen Ladehinweis).</summary>
        [ObservableProperty]
        public partial bool AnalyseLaeuft { get; set; }

        /// <summary>Vorschaubild das gerade analysiert wurde (für die Anzeige im Popup).</summary>
        [ObservableProperty]
        public partial ImageSource? AnalyseBildVorschau { get; set; }

        /// <summary>Heatmap-Overlay (halbtransparent) über der Vorschau — zeigt wo der Begriff erkannt wurde.</summary>
        [ObservableProperty]
        public partial ImageSource? HeatmapOverlay { get; set; }

        /// <summary>True während die Heatmap berechnet wird.</summary>
        [ObservableProperty]
        public partial bool HeatmapLaeuft { get; set; }

        [ObservableProperty]
        public partial bool FilterLaeuft { get; set; }

        [ObservableProperty]
        public partial int SerieFortschritt { get; set; }

        /// <summary>True während Suche/BFS (Marquee), False während Thumbnails laden (echter %-Balken).</summary>
        [ObservableProperty]
        public partial bool SerieIndeterminate { get; set; }


        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteErweiterteSerieSucheCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteDublettenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteSchemaAehnlichCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAehnlicheFormCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteFavSortierenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteUebersichtCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteTrefferUebernehmenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteSuchtrefferLeerenCommand))]
        [NotifyPropertyChangedFor(nameof(SuchFortschrittSichtbar))]
        public partial bool SerieSucheLaeuft { get; set; }

        /// <summary>
        /// True, solange „Ähnliche Form“ zu den schon gezeigten Treffern noch Bilder ohne
        /// gespeicherte Haltung ergänzt. Anders als <see cref="SerieSucheLaeuft"/> sperrt das
        /// nichts: Die Treffer sind da, Regler und andere Suchen sollen gehen.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(SuchFortschrittSichtbar))]
        public partial bool FormErgaenzungLaeuft { get; set; }

        /// <summary>Balken und Abbrechen-Knopf der Bildsuchen (GRD_SerieFortschritt).</summary>
        public bool SuchFortschrittSichtbar => SerieSucheLaeuft || FormErgaenzungLaeuft;

        /// <summary>Die erkannten Begriffe des aktuellen Bildes (z. B. „Blume 34 %").</summary>
        public ObservableCollection<ErkannterBegriff> ErkannteBegriffe { get; } = new();

        /// <summary>Treffer der Freitextsuche (klickbare Miniaturen), nach Schwelle gefiltert.</summary>
        public ObservableCollection<SuchErgebnis> SuchErgebnisse { get; } = new();

        /// <summary>Welche Suche die angezeigten Treffer geliefert hat.</summary>
        public enum TrefferHerkunft
        {
            Unbekannt,
            Freitext,
            Begriff,
            Filter,
            Übersicht,
            Dubletten,
            Schema,
            Form,
            Serie,
            FavSortierung,
            Ocr,
        }

        /// <summary>
        /// Herkunft der angezeigten Treffer. Der Kopf der Trefferkarte zeigt danach Titel und
        /// Zeichen des Knopfes, der sie geliefert hat. Gesetzt von <see cref="LeereTrefferCache"/>,
        /// das jede Suche zu Beginn ruft; die Render-Methoden leeren nur die Anzeige und lassen
        /// sie stehen.
        /// </summary>
        [ObservableProperty]
        public partial TrefferHerkunft AktuelleTrefferHerkunft { get; set; }

        /// <summary>Alle Top-Treffer der letzten Suche (ungefiltert, mit Score) für das Live-Filtern.</summary>
        private readonly System.Collections.Generic.List<(SuchErgebnis Erg, float Score)> _alleSuchTreffer = new();

        /// <summary>
        /// True, sobald ein Treffersatz zum Filtern vorliegt. Steuert die Sichtbarkeit der
        /// Schwellen-Slider und bleibt beim Schieben stabil — anders als
        /// <see cref="SuchErgebnisse"/>.Count, das beim Hochziehen auf 0 fällt und den
        /// Slider sonst mitsamt seiner Karte ausblenden würde (er könnte nicht mehr
        /// zurückgezogen werden).
        /// </summary>
        [ObservableProperty]
        public partial bool HatTrefferCache { get; set; }

        /// <summary>
        /// True, wenn die Trefferliste wegen eines Ordnerwechsels verworfen wurde. Färbt
        /// IC_SuchErgebnisse ein, damit der Grund auch dann erkennbar ist, wenn die
        /// Suchleiste erst später über BTN_IndexSuchleiste wieder geöffnet wird.
        /// </summary>
        [ObservableProperty]
        public partial bool SuchErgebnisseVeraltet { get; set; }

        /// <summary>
        /// Das Bild, zu dem die angezeigten Treffer gesucht wurden (Schema-ähnlich, Ähnliche Form,
        /// erweiterte Serie). Null bei Suchen ohne Fragebild — Freitext, Begriff, Dubletten
        /// gehören zu keinem Bild, ein Bildwechsel macht sie nicht fremd.
        /// </summary>
        private string? _suchFrageBild;

        /// <summary>
        /// True, solange das gewählte Bild (BRD_VorschauBild) ein anderes ist als das, zu dem
        /// die Treffer gesucht wurden. Färbt IC_SuchErgebnisse bernsteinfarben; die Treffer bleiben
        /// stehen. Zurück auf dem Fragebild verschwindet die Färbung wieder.
        /// </summary>
        [ObservableProperty]
        public partial bool SuchErgebnisseZuAnderemBild { get; set; }

        /// <summary>Gleicht das gewählte Bild mit dem Fragebild der Treffer ab (<see cref="SuchErgebnisseZuAnderemBild"/>).</summary>
        private void PruefeSuchFrageBild()
            => SuchErgebnisseZuAnderemBild = _suchFrageBild is not null
                && SuchErgebnisse.Count > 0
                && !string.Equals(_suchFrageBild, _letzterAnalysePfad, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Restzeit lesbar aufbereiten: unter einer Minute in Sekunden, darüber in
        /// Minuten und Sekunden. „462 s“ sagt niemandem etwas, „7 min 42 s“ schon.
        /// Liefert leer, wenn keine sinnvolle Schätzung vorliegt.
        /// </summary>
        private static string FormatiereRestzeit(int sekunden)
        {
            if (sekunden <= 0)
            {
                return string.Empty;
            }

            if (sekunden < 60)
            {
                return $"{sekunden} s";
            }

            int minuten = sekunden / 60;
            int rest = sekunden % 60;

            return rest > 0 ? $"{minuten} min {rest} s" : $"{minuten} min";
        }

        /// <summary>Leert den Treffer-Cache und meldet den Zustand an die Oberfläche.</summary>
        /// <param name="herkunft">
        /// Die Suche, die gleich neue Treffer liefert. Ohne Angabe (Verwerfen, Schliessen)
        /// gehören die Treffer zu keiner Suche mehr.
        /// </param>
        private void LeereTrefferCache(TrefferHerkunft herkunft = TrefferHerkunft.Unbekannt)
        {
            // Eine noch laufende Ergänzung von „Ähnliche Form“ gehört zu den alten Treffern.
            _formErgaenzungAbbruch?.Cancel();

            _alleSuchTreffer.Clear();
            HatTrefferCache = false;
            AktuelleTrefferHerkunft = herkunft;

            // Jede neue Suche ist keine FS-Sortierung mehr – sonst filterte der Regler
            // die frischen Treffer mit dem falschen Renderer.
            ErgebnisseSindFavSortierung = false;

            // Ebenso „Ähnliche Form": Die Markierung setzt nur dieser Befehl, und zwar
            // nach dem Leeren. Jede andere Suche läuft hier durch und nimmt sie zurück.
            ErgebnisseSindFormAehnlich = false;
            _ergebnisseSindFormNachHaltung = false;
            FormNachHaltung = false;
            _formFrage = null;
            _formFragen = null;
            _formEigene = null;
            _formLiegtWerte = null;
            // Eine neue Suche mit „Ähnliche Form“ setzt gleich ihre eigene Figur; bis dahin
            // bleibt die alte stehen, statt kurz auf die Sitzfigur zu springen.
            if (herkunft != TrefferHerkunft.Form)
            {
                OnPropertyChanged(nameof(FormVergleichsfigur));
            }

            _formFragePfad = null;
            _formHaltungen = null;
            _formSuchOrdner = null;
            _formSchemaWerte = null;

            // Jeder Suchlauf beginnt hiermit → Einfärbung des letzten Wechsels aufheben.
            SuchErgebnisseVeraltet = false;

            // Ebenso das Fragebild: Nur die Suchen, die von einem Bild ausgehen, setzen es
            // nach dem Leeren neu.
            _suchFrageBild = null;
            SuchErgebnisseZuAnderemBild = false;

            // Ebenso der Wort-Hinweis: Er gehört zur Freitextsuche. Bliebe er stehen,
            // behauptete er bei einer Schema- oder Seriensuche etwas über Wörter, die
            // dort gar nicht vorkamen.
            SuchWortHinweisWoerter = string.Empty;
            SuchWortHinweisText = string.Empty;
        }

        /// <summary>
        /// Bricht jede andere laufende Suche ab, die in die Trefferfläche schreibt, und
        /// wartet, bis sie ausgestiegen ist. Jede Suche ruft das, bevor sie die Fläche leert:
        /// Eine neu gestartete Suche löst die laufende ab, statt neben ihr her zu schreiben.
        ///
        /// Warten statt nur abbrechen: Die alte Suche meldet sich beim Aussteigen noch einmal
        /// („abgebrochen", Leiste aus). Geschähe das erst nach dem Start der neuen,
        /// überschriebe es deren Statuszeile und Fortschritt.
        ///
        /// Die eigene Suche bleibt aussen vor. Startet derselbe Befehl ein zweites Mal,
        /// bricht das Toolkit den ersten Lauf selbst ab (siehe <see cref="_begriffSucheLauf"/>).
        /// </summary>
        private async Task BrichAndereSuchenAbAsync(TrefferHerkunft eigene)
        {
            var laufende = new System.Collections.Generic.List<Task>();

            foreach (var (herkunft, befehl) in TrefferSuchBefehle())
            {
                if (herkunft == eigene || !befehl.IsRunning)
                {
                    continue;
                }

                befehl.Cancel();
                if (befehl.ExecutionTask is { } lauf)
                {
                    laufende.Add(lauf);
                }
            }

            if (eigene != TrefferHerkunft.Filter && _filterLauf is { IsCompleted: false } filter)
            {
                _filterAbbruch?.Cancel();
                laufende.Add(filter);
            }

            if (laufende.Count == 0)
            {
                return;
            }

            SucheStatus = "Vorige Suche wird beendet…";
            try
            {
                await Task.WhenAll(laufende);
            }
            catch
            {
                // Wie sie ausgestiegen ist, meldet jede Suche selbst (Fehler über ihren
                // Befehl). Hier zählt nur, dass sie fertig ist.
            }
        }

        /// <summary>Die Befehle, die in die Trefferfläche schreiben, mit ihrer Herkunft.</summary>
        private System.Collections.Generic.IEnumerable<(TrefferHerkunft Herkunft, IAsyncRelayCommand Befehl)> TrefferSuchBefehle()
        {
            yield return (TrefferHerkunft.Freitext, CommandExecuteFreitextSucheCommand);
            yield return (TrefferHerkunft.Begriff, CommandExecuteBegriffSucheCommand);
            yield return (TrefferHerkunft.Übersicht, CommandExecuteUebersichtCommand);
            yield return (TrefferHerkunft.Dubletten, CommandExecuteDublettenCommand);
            yield return (TrefferHerkunft.Schema, CommandExecuteSchemaAehnlichCommand);
            yield return (TrefferHerkunft.Form, CommandExecuteAehnlicheFormCommand);
            yield return (TrefferHerkunft.Serie, CommandExecuteErweiterteSerieSucheCommand);
            yield return (TrefferHerkunft.FavSortierung, CommandExecuteFavSortierenCommand);
            yield return (TrefferHerkunft.Ocr, CommandExecuteOcrSuchenCommand);
        }

        /// <summary>
        /// Verwirft die angezeigten Suchtreffer samt Cache. Gerufen, wenn der Index des
        /// Ordners gelöscht wurde — nicht beim Ordnerwechsel, dort bleiben die Treffer
        /// stehen.
        /// </summary>
        /// <param name="grund">
        /// Meldung für die Statuszeile, wenn tatsächlich Treffer verworfen wurden. Ohne
        /// Angabe gilt der Ordnerwechsel als Grund.
        /// </param>
        private void VerwerfeSuchtreffer(string? grund = null)
        {
            bool hatteTreffer = SuchErgebnisse.Count > 0 || _alleSuchTreffer.Count > 0;

            SuchErgebnisse.Clear();
            LeereTrefferCache();
            ErgebnisseSindSchemaAehnlich = false;
            _letzteFrage = string.Empty;

            if (hatteTreffer)
            {
                SucheStatus = grund ?? "Neuer Ordner geladen – Suche bitte wiederholen.";

                // Nach LeereTrefferCache() setzen, das die Markierung zurücknimmt.
                SuchErgebnisseVeraltet = true;
            }

            CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
        }

        /// <summary>Letzte Suchanfrage (für die Statuszeile beim Neu-Filtern).</summary>
        private string _letzteFrage = string.Empty;

        /// <summary>
        /// Fortschritt der Freitextsuche in Prozent für die dünne Linie am unteren Rand
        /// des Suchfelds (PGB_SuchfeldLinie).
        /// </summary>
        [ObservableProperty]
        public partial int SuchfeldFortschritt { get; set; }

        /// <summary>
        /// True, solange die Dauer unbekannt ist (Modell laden, Index abfragen) — dann
        /// läuft die Linie als Marquee. Beim Laden der Miniaturen wird auf echten
        /// Prozent-Fortschritt umgeschaltet.
        /// </summary>
        [ObservableProperty]
        public partial bool SuchfeldIndeterminate { get; set; } = true;

        /// <summary>Kurzstatus der Freitextsuche.</summary>
        [ObservableProperty]
        public partial string SucheStatus { get; set; } = string.Empty;

        /// <summary>Der aktuell hervorgehobene Begriff (für visuelles Feedback im Chip).</summary>
        [ObservableProperty]
        public partial string? AktuellerHeatmapBegriff { get; set; }

        /// <summary>True = Begriffe auf Deutsch anzeigen, False = englische Originale.</summary>
        [ObservableProperty]
        public partial bool BegriffeAufDeutsch { get; set; } = true;

        /// <summary>Letzte Roh-Ergebnisse (englisch) für erneutes Rendern bei Sprachwechsel.</summary>
        private System.Collections.Generic.IReadOnlyList<(string Word, float Score)> _letzteBegriffe =
            System.Array.Empty<(string, float)>();

        /// <summary>Das Bild, zu dem <see cref="_letzteBegriffe"/> gehört.</summary>
        private string? _letzterAnalysePfad;

        /// <summary>
        /// Zählt die Analysen mit. Beim Blättern kann eine neue beginnen, bevor die alte
        /// fertig ist; nur die jüngste darf die Chips schreiben.
        /// </summary>
        private int _analyseNr;

        /// <summary>Zählt die Auswahlwechsel für <see cref="BegriffeNachführen"/>; nur der letzte analysiert.</summary>
        private int _nachführNr;

        partial void OnBegriffeAufDeutschChanged(bool value) => RenderBegriffe();


        /// <summary>
        /// True, wenn das Einstellungen-Feld der Normalansicht aufgeklappt ist.
        ///
        /// Eigener Zustand neben <see cref="IsIndexPopoverOffen"/>: Dieses Feld hängt
        /// am Zahnrad der Kopfleiste und beschreibt den Rechner, jenes hängt an der
        /// Bildersuche und beschreibt den Suchlauf.
        /// </summary>
        [ObservableProperty]
        public partial bool IsEinstellungenOffen { get; set; }

        /// <summary>
        /// True = Namen sortieren wie der Windows-Explorer, False = wie der
        /// SpeedCommander. Standard ist der SpeedCommander, weil die Bilderordner in
        /// dieser Reihenfolge angelegt sind.
        /// </summary>
        [ObservableProperty]
        public partial bool SortierenWieExplorer { get; set; }

        /// <summary>
        /// True = CLIP lädt im Hintergrund, sobald das erste Bild steht. Die erste Suche
        /// oder Analyse wartet dann nicht mehr auf den Modellstart; dafür liegen die
        /// Modelle ab da im Speicher, auch wenn die Sitzung sie nie braucht.
        /// </summary>
        [ObservableProperty]
        public partial bool ClipVorladen { get; set; }

        /// <summary>Gesetzt, sobald ein Bild fertig angezeigt ist — vorher wird nicht vorgeladen.</summary>
        private bool _erstesBildAngezeigt;

        private bool _clipVorladenGestartet;

        partial void OnClipVorladenChanged(bool value)
        {
            Einstellungen.ClipVorladen = value;

            // Mitten in der Sitzung eingeschaltet: nicht bis zum nächsten Bild warten.
            // Beim Laden im Konstruktor steht noch kein Bild, dort greift erst der
            // Aufruf am Ende des Bildladens.
            if (value && _erstesBildAngezeigt)
            {
                StarteClipVorladen();
            }
        }

        /// <summary>
        /// Startet das Vorladen einmal je Sitzung, ohne darauf zu warten.
        ///
        /// Erst nach dem ersten Bild: Sonst stritte der Modellstart beim Programmstart
        /// mit dem Einlesen des Ordners um Platte und Rechenzeit. Still, ohne ClipLaedt
        /// und Statuszeile — es hat ja niemand danach gefragt. Wer währenddessen eine
        /// Suche startet, läuft in StelleClipBereitAsync auf das Gate in
        /// StelleSicherGeladenAsync, bekommt dort den Hinweis und wartet nur den Rest ab.
        /// </summary>
        private void StarteClipVorladen()
        {
            if (!ClipVorladen || _clipVorladenGestartet || _bildAnalyse.Bereit)
            {
                return;
            }

            _clipVorladenGestartet = true;
            _ = VorladenAsync();

            async Task VorladenAsync()
            {
                try
                {
                    var uhr = Stopwatch.StartNew();
                    bool bereit = await _bildAnalyse.StelleSicherGeladenAsync();
                    Debug.WriteLine($"[CLIP] Vorladen: {(bereit ? "bereit" : "keine Modelle")} nach {uhr.ElapsedMilliseconds} ms");
                }
                catch (Exception ex)
                {
                    Debug.WriteLine(ex);
                }
            }
        }

        /// <summary>
        /// Stellt die Weise für alle künftig erzeugten Vergleicher um, hält sie für die
        /// nächste Sitzung fest und sortiert die Ansicht sofort neu.
        /// </summary>
        partial void OnSortierenWieExplorerChanged(bool value)
        {
            NaturalStringComparer.Standard = value
                ? Sortierweise.WindowsExplorer
                : Sortierweise.SpeedCommander;

            // Beim Laden im Konstruktor schreibt das nichts: Dort steht schon derselbe
            // Wert in der Datei, und ein unveränderter Wert rührt sie nicht an.
            Einstellungen.SortierenWieExplorer = value;

            // Nur, wenn die Ansicht gerade überhaupt nach Namen sortiert: Nach „In Liste
            // übernehmen" steht CustomSort auf null, damit die Trefferliste in ihrer
            // Rangfolge stehen bleibt. Ein Umschalten hier dürfte die nicht zerschlagen —
            // beim nächsten Einlesen greift die neue Weise ohnehin.
            if (AufgabenView?.CustomSort == null)
            {
                return;
            }

            // Neue Instanz statt nur des umgesetzten Standards: Die ListCollectionView
            // sortiert erst neu, wenn ihr CustomSort zugewiesen wird.
            object? gewaehlt = AufgabenView.CurrentItem;
            AufgabenView.CustomSort = new NaturalStringComparer();

            // Beim Sortierlauf kann die Auswahl verrutschen. Bleibt sie stehen, ist das
            // Nachfassen ein Leerlauf und löst kein CurrentChanged aus.
            if (gewaehlt != null)
            {
                AufgabenView.MoveCurrentTo(gewaehlt);
            }
        }


        /// <summary>Standardwert der Tag-Schwelle (Reset-Button).</summary>
        public const double TagSchwelleStandard = 0.23;

        /// <summary>
        /// Schwelle für die Auto-Tags (0..1).
        /// </summary>
        [ObservableProperty]
        public partial double TagSchwelle { get; set; } = TagSchwelleStandard;

        partial void OnTagSchwelleChanged(double value) => RenderBegriffe();

        /// <summary>Setzt die Tag-Schwelle auf den Standardwert zurück.</summary>
        [RelayCommand]
        private void CommandExecuteTagSchwelleZuruecksetzen() => TagSchwelle = TagSchwelleStandard;

        /// <summary>
        /// Füllt <see cref="ErkannteBegriffe"/> aus den Roh-Treffern, gefiltert nach Schwelle und Sprache.
        /// </summary>
        private void RenderBegriffe()
        {
            ErkannteBegriffe.Clear();
            foreach (var (wort, score) in _letzteBegriffe)
            {
                if (score < TagSchwelle)
                {
                    continue;
                }

                string anzeige = BegriffeAufDeutsch ? BegriffUebersetzer.ZuDeutsch(wort) : wort;
                ErkannteBegriffe.Add(new ErkannterBegriff(wort, anzeige, score, _letzterAnalysePfad));
            }
            HeatmapOverlay = null;
            AktuellerHeatmapBegriff = null;
        }

        [RelayCommand]
        private async Task CommandExecuteBegriffHeatmap(ErkannterBegriff? chip)
        {
            // Das Bild des Chips, nicht das gewählte: Die Heatmap liegt über der Vorschau
            // des analysierten Bildes.
            string? pfad = chip?.BildPfad;
            if (chip is null || string.IsNullOrEmpty(pfad))
            {
                return;
            }

            string englisch = chip.Wort;
            string chipText = chip.ToString();

            if (AktuellerHeatmapBegriff == chipText)
            {
                HeatmapOverlay = null;
                AktuellerHeatmapBegriff = null;
                return;
            }

            AktuellerHeatmapBegriff = chipText;
            HeatmapLaeuft = true;
            try
            {
                var scores = await _bildAnalyse.HeatmapAsync(pfad, englisch, gridSize: 4);
                if (scores == null)
                { HeatmapOverlay = null; return; }

                // Seitenverhältnis des Originals übernehmen, damit Overlay bei Uniform passt.
                double aspW = 1, aspH = 1;
                if (AnalyseBildVorschau is BitmapSource bmpSrc && bmpSrc.PixelWidth > 0 && bmpSrc.PixelHeight > 0)
                { aspW = bmpSrc.PixelWidth; aspH = bmpSrc.PixelHeight; }
                HeatmapOverlay = ErzeugeHeatmapBild(scores, aspW, aspH);
            }
            finally { HeatmapLaeuft = false; }
        }

        /// <summary>
        /// Zählt die Läufe von <see cref="CommandExecuteBegriffSuche"/>. Ein zweiter
        /// Rechtsklick startet sofort einen neuen Lauf, der Befehl bricht den alten dabei
        /// nur ab. Der alte meldet sich danach noch einmal (Fortschritt, „abgebrochen",
        /// Leiste aus) — das darf er nur, solange er der jüngste ist.
        /// </summary>
        private int _begriffSucheLauf;

        /// <summary>
        /// Höchstzahl der Treffer, wenn der Chip-Rechtsklick über mehrere Ordner sucht: Ohne
        /// Grenze lädt ein häufiger Begriff minutenlang Miniaturen. Gezeigt werden die
        /// deutlichsten. Im Einzelordner gilt keine Grenze.
        /// </summary>
        private const int BegriffSucheGrenzeUeberOrdner = 300;

        [RelayCommand(IncludeCancelCommand = true)]
        private async Task CommandExecuteBegriffSuche(ErkannterBegriff? begriff, CancellationToken token)
        {
            if (begriff is null)
            {
                return;
            }

            int lauf = ++_begriffSucheLauf;
            bool IstJuengster() => lauf == _begriffSucheLauf;

            string anzeigeName = begriff.Anzeige;
            string englisch = begriff.Wort;

            // Geladener Ordner, nicht der des gewählten Bildes — dieselbe Regel wie bei
            // der Übersicht, Begründung bei CanExecuteOrdnerEineEbeneHoch.
            string? ordner = GeladenerOrdner() ?? Path.GetDirectoryName(SelectedBildchen?.BName);
            if (string.IsNullOrEmpty(ordner))
            {
                return;
            }

            // Das Suchfeld zeigt, wonach die Liste sucht. Mit Leerzeichen am Ende, damit
            // keine Vorschlagsliste aufklappt (siehe OnSucheTextChanged) — wie bei
            // CommandExecuteVorschlagGewaehlt.
            SucheText = anzeigeName + " ";

            // Auch hier: Sobald gesucht wird, gehört der Platz den Ergebnissen.
            SchliesseIndexOrdnerKarte();

            await BrichAndereSuchenAbAsync(TrefferHerkunft.Begriff);
            SuchErgebnisse.Clear();
            LeereTrefferCache(TrefferHerkunft.Begriff);
            SucheStatus = $"Suche alle Bilder mit '{anzeigeName}'…";

            // Fortschrittsleiste GRD_SerieFortschritt (in BRD_SuchErgebnisseKarte) mitbenutzen: erst Marquee für die
            // Index-Abfrage, danach echter Balken fürs Laden der Miniaturen.
            SerieFortschritt = 0;
            SerieIndeterminate = true;
            SerieSucheLaeuft = true;

            try
            {
                // Ein Chip trägt seinen Score, eine Übersichtskachel nicht. Der Chip sucht
                // nach seiner eigenen Regel (Platz und Schwellenregler), damit sein Bild
                // sicher unter den Treffern ist; die Kachel nach den gespeicherten
                // Begriffen, damit ihre Anzahl zur Trefferliste passt.
                System.Collections.Generic.IReadOnlyList<string> pfade;
                string hinweis = string.Empty;

                // Ohne Grenze im Einzelordner; über mehrere Ordner siehe BegriffSucheGrenzeUeberOrdner.
                int grenze = int.MaxValue;

                // Das Bild des Chips, wenn es unter den Treffern ist — es bleibt auch dann
                // sichtbar, wenn es hinter der Grenze liegt.
                string? sicherZeigen = null;

                if (begriff.Score.HasValue)
                {
                    // Der Chip folgt dem Suchbereich wie das Suchfeld — sonst fände „Lilie"
                    // getippt alle Ordner, „Lilie" per Rechtsklick nur den geladenen.
                    var bekannteOrdner = Suchbereich == BereichOrdner
                        ? new System.Collections.Generic.List<string> { ordner }
                        : ErmittleSuchOrdner();
                    var suchOrdner = await AufEigenemFaden(() => NurOrdnerMitIndex(bekannteOrdner), token);
                    bool ueberMehrere = suchOrdner.Count > 1;
                    if (ueberMehrere)
                    {
                        grenze = BegriffSucheGrenzeUeberOrdner;
                    }

                    var ordnerFortschritt = new Progress<(int Fertig, int Gesamt)>(p =>
                    {
                        if (p.Gesamt > 1 && IstJuengster())
                        {
                            SerieIndeterminate = false;
                            SerieFortschritt = (int)(p.Fertig * 100.0 / p.Gesamt);
                            SucheStatus = $"Suche alle Bilder mit '{anzeigeName}' – Ordner {p.Fertig}/{p.Gesamt}…";
                        }
                    });

                    var ergebnis = await _bildAnalyse.SucheNachErkanntemBegriffAsync(
                        suchOrdner, englisch, (float)TagSchwelle, begriff.BildPfad, ordnerFortschritt, token);
                    pfade = ergebnis.Pfade;

                    // Das Bild des Chips trägt den Begriff nachweislich. Findet der Index es
                    // nicht, kommt es trotzdem in die Treffer, und der Hinweis sagt, warum.
                    string? eigenes = begriff.BildPfad;
                    bool imOrdner = eigenes is not null && File.Exists(eigenes)
                        && suchOrdner.Contains(Path.GetDirectoryName(eigenes) ?? string.Empty, StringComparer.OrdinalIgnoreCase);
                    bool gefunden = eigenes is not null
                        && pfade.Contains(eigenes, StringComparer.OrdinalIgnoreCase);

                    if (gefunden)
                    {
                        sicherZeigen = eigenes;
                    }
                    else
                    {
                        hinweis = !imOrdner
                            ? ueberMehrere
                                ? " Das analysierte Bild liegt in keinem der durchsuchten Ordner."
                                : " Das analysierte Bild liegt nicht im geladenen Ordner."
                            : ergebnis.IndexBilder == 0
                                ? " Der Ordner hat noch keinen Index."
                                : ergebnis.BildImIndex is not { } imIndex
                                    ? " Das analysierte Bild fehlt im Index – Index aktualisieren."
                                    : $" Im Index hat das analysierte Bild '{anzeigeName}' nur mit {imIndex.Score * 100f:F0} % auf Platz {imIndex.Rang}.";

                        if (imOrdner)
                        {
                            pfade = pfade.Prepend(eigenes!).ToList();
                        }
                    }
                }
                else
                {
                    // Die Kachel bleibt beim geladenen Ordner, unabhängig vom Suchbereich:
                    // Ihre Anzahl stammt aus der Übersicht dieses Ordners, und die
                    // Trefferliste soll genau diese Bilder zeigen.
                    pfade = await _bildAnalyse.SucheNachKonzeptAsync(ordner, englisch);
                }

                token.ThrowIfCancellationRequested();

                // Karteileichen des Index aussortieren (siehe NurVorhandene). Ein Gang ans
                // Dateisystem je Treffer — nicht im UI-Faden, und nur so weit, bis die
                // Grenze voll ist: Die Liste ist nach Score sortiert, der Rest käme ohnehin
                // nicht in die Anzeige.
                int imIndexGesamt = pfade.Count;
                if (imIndexGesamt > grenze)
                {
                    SucheStatus = $"Prüfe die deutlichsten Treffer zu '{anzeigeName}'…";
                }

                var kandidaten = pfade;
                pfade = await AufEigenemFaden(() =>
                {
                    var vorhanden = kandidaten
                        .Where(p =>
                        {
                            token.ThrowIfCancellationRequested();
                            return File.Exists(p);
                        })
                        .Take(grenze)
                        .ToList();

                    if (sicherZeigen is not null
                        && !vorhanden.Contains(sicherZeigen, StringComparer.OrdinalIgnoreCase)
                        && File.Exists(sicherZeigen))
                    {
                        vorhanden.Insert(0, sicherZeigen);
                    }

                    return vorhanden;
                }, token);
                bool begrenzt = imIndexGesamt > pfade.Count && grenze != int.MaxValue && pfade.Count >= grenze;

                if (pfade.Count == 0)
                {
                    SucheStatus = $"Kein Bild mit '{anzeigeName}' im Index gefunden." + hinweis;
                    return;
                }

                _letzteFrage = anzeigeName;

                // Ab hier echter Prozent-Fortschritt: Balken und Restzeit bilden das Laden
                // der Miniaturen ab, den langsamen Teil.
                SerieIndeterminate = false;

                var uhr = System.Diagnostics.Stopwatch.StartNew();
                int gezeigt = 0;
                int gesamt = pfade.Count;
                var ladeFortschritt = new Progress<int>(fertig =>
                {
                    // Die Fäden melden fast gleichzeitig; eine Meldung kann eine spätere
                    // überholen. Der Balken läuft nur vorwärts.
                    if (fertig <= gezeigt || !IstJuengster())
                    {
                        return;
                    }
                    gezeigt = fertig;

                    SerieFortschritt = (int)(fertig * 100.0 / gesamt);

                    // SchaetzeRestzeit liegt in AufgabeViewModel.ByteDubletten.cs (gleiche partial-Klasse).
                    string rest = SchaetzeRestzeit(uhr.Elapsed, fertig, gesamt);
                    SucheStatus = $"'{anzeigeName}': {fertig} / {gesamt}"
                        + (rest.Length > 0 ? " – " + rest : string.Empty);
                });

                var thumbs = await LadeThumbsAufEigenenFaedenAsync(pfade, ladeFortschritt, token);
                token.ThrowIfCancellationRequested();

                var ergebnisse = new System.Collections.Generic.List<SuchErgebnis>(pfade.Count);
                for (int i = 0; i < pfade.Count; i++)
                {
                    ergebnisse.Add(new SuchErgebnis
                    {
                        Path = pfade[i],
                        DateiName = Path.GetFileName(pfade[i]),
                        ProzentText = "✓",
                        Thumb = thumbs[i]
                    });
                }

                await FuegeErgebnisseEinAsync(ergebnisse.Select(e => (e, 1f)).ToList(), token: token);

                SucheStatus = (begrenzt
                        ? $"Die {pfade.Count} deutlichsten von {imIndexGesamt:N0} Bildern mit '{anzeigeName}' im Index."
                        : pfade.Count == 1 ? $"1 Bild mit '{anzeigeName}'." : $"{pfade.Count} Bilder mit '{anzeigeName}'.")
                    + hinweis;
                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            }
            catch (OperationCanceledException)
            {
                if (IstJuengster())
                {
                    SucheStatus = $"Suche nach '{anzeigeName}' abgebrochen.";
                }
            }
            finally
            {
                if (IstJuengster())
                {
                    SerieSucheLaeuft = false;
                }
            }
        }

        /// <summary>
        /// Führt <paramref name="arbeit"/> auf einem eigenen Faden aus statt im Thread-Pool.
        /// Während des Indexierens belegt dessen Parallel.ForEach alle Pool-Fäden; ein
        /// Task.Run wartete dann, bis der Pool einen weiteren nachschiebt, und jeder
        /// Rechtsklick käme träge. Dieselbe Lösung wie bei der Haltung.
        /// </summary>
        private static Task<T> AufEigenemFaden<T>(Func<T> arbeit, CancellationToken token)
            => Task.Factory.StartNew(arbeit, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);

        /// <summary>
        /// Lädt die Miniaturen zu <paramref name="pfade"/> auf einigen eigenen Fäden (siehe
        /// <see cref="AufEigenemFaden"/>). Das Ergebnis steht an derselben Stelle wie sein
        /// Pfad, die Reihenfolge der Treffer bleibt also erhalten.
        ///
        /// Höchstens vier Fäden und höchstens die Hälfte der Kerne: Läuft nebenher ein
        /// Indexieren, soll die Suche dem nicht die ganze Maschine wegnehmen.
        /// </summary>
        /// <param name="fortschritt">Meldet die Zahl fertiger Miniaturen; <c>null</c> = keine Meldung.</param>
        private static async Task<ImageSource?[]> LadeThumbsAufEigenenFaedenAsync(
            System.Collections.Generic.IReadOnlyList<string> pfade,
            IProgress<int>? fortschritt,
            CancellationToken token)
        {
            var thumbs = new ImageSource?[pfade.Count];
            if (pfade.Count == 0)
            {
                return thumbs;
            }

            int naechster = -1;
            int fertig = 0;
            int anzahl = Math.Min(pfade.Count, Math.Clamp(Environment.ProcessorCount / 2, 1, 4));

            var faeden = new Task[anzahl];
            for (int f = 0; f < anzahl; f++)
            {
                faeden[f] = Task.Factory.StartNew(() =>
                {
                    int i;
                    while ((i = Interlocked.Increment(ref naechster)) < pfade.Count)
                    {
                        token.ThrowIfCancellationRequested();
                        thumbs[i] = LadeThumb(pfade[i]);
                        fortschritt?.Report(Interlocked.Increment(ref fertig));
                    }
                }, token, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            }

            await Task.WhenAll(faeden);
            return thumbs;
        }


        private static ImageSource ErzeugeHeatmapBild(float[,] scores, double bildBreite = 1, double bildHoehe = 1)
        {
            int rows = scores.GetLength(0);
            int cols = scores.GetLength(1);

            // Zellgröße so wählen, dass das Seitenverhältnis des Originals erhalten bleibt.
            double aspect = bildBreite / bildHoehe;
            int cellW, cellH;
            if (aspect >= 1)
            { cellW = 64; cellH = (int)(64 / aspect); }
            else
            { cellH = 64; cellW = (int)(64 * aspect); }
            if (cellW < 4)
            {
                cellW = 4;
            }

            if (cellH < 4)
            {
                cellH = 4;
            }

            int w = cols * cellW;
            int h = rows * cellH;

            // Min/Max normieren für besseren Kontrast
            float min = float.MaxValue, max = float.MinValue;
            for (int r = 0; r < rows; r++)
            {
                for (int c = 0; c < cols; c++)
                {
                    if (scores[r, c] < min)
                    {
                        min = scores[r, c];
                    }

                    if (scores[r, c] > max)
                    {
                        max = scores[r, c];
                    }
                }
            }

            float range = max - min;
            if (range < 0.001f)
            {
                range = 1f;
            }

            var pixels = new byte[w * h * 4]; // BGRA
            for (int r = 0; r < rows; r++)
            {
                float norm = (scores[r, 0] - min) / range; // will be set per col
                for (int c = 0; c < cols; c++)
                {
                    norm = (scores[r, c] - min) / range;
                    // Farbe: transparent(niedrig) → rot halbtransparent(hoch)
                    byte alpha = (byte)(norm * 160);
                    byte red = (byte)(200 + norm * 55);
                    byte green = (byte)((1f - norm) * 80);
                    byte blue = 0;

                    for (int py = r * cellH; py < (r + 1) * cellH; py++)
                    {
                        for (int px = c * cellW; px < (c + 1) * cellW; px++)
                        {
                            int i = (py * w + px) * 4;
                            pixels[i] = blue;
                            pixels[i + 1] = green;
                            pixels[i + 2] = red;
                            pixels[i + 3] = alpha;
                        }
                    }
                }
            }

            var bmp = BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, pixels, w * 4);
            bmp.Freeze();
            return bmp;
        }

        /// <summary>
        /// True, wenn das Filter-Popover aufgeklappt ist.
        /// </summary>
        [ObservableProperty]
        public partial bool IsIndexPopoverOffen { get; set; }

        // Schließt die Leiste (auch per Klick daneben) → Einstellungen mit einklappen.
        partial void OnIsSuchleisteOffenChanged(bool value)
        {
            if (!value)
                IsIndexPopoverOffen = false;
        }

        /// <summary>
        /// Freitext für die Bildersuche (z. B. „Mann mit blauem Hut")
        /// </summary>
        [ObservableProperty]
        public partial string SucheText { get; set; } = string.Empty;

        /// <summary>
        /// Grauer Ghost-Rest der Autovervollständigung (nach dem Getippten).
        /// </summary>
        [ObservableProperty]
        public partial string SucheVorschlagRest { get; set; } = string.Empty;

        /// <summary>
        /// True während das CLIP-Modell (einmalig) geladen wird.
        /// </summary>
        [ObservableProperty]
        public partial bool ClipLaedt { get; set; }

        public ObservableCollection<string> SucheVorschlaege { get; } = new();

        [ObservableProperty]
        public partial bool VorschlaegeOffen { get; set; }

        partial void OnSucheTextChanged(string value)
        {
            string rest = string.Empty;
            SucheVorschlaege.Clear();

            if (!string.IsNullOrEmpty(value) && !value.EndsWith(" "))
            {
                int sp = value.LastIndexOf(' ');
                string letztes = sp >= 0 ? value[(sp + 1)..] : value;
                if (letztes.Length > 0)
                {
                    string? treffer = BegriffUebersetzer.Vervollstaendige(letztes);
                    if (treffer != null)
                        rest = treffer[letztes.Length..];

                    foreach (string v in BegriffUebersetzer.AlleVorschlaege(letztes))
                        SucheVorschlaege.Add(v);
                }
            }

            SucheVorschlagRest = rest;
            VorschlaegeOffen = SucheVorschlaege.Count > 0;
        }

        [RelayCommand]
        private void CommandExecuteVorschlagUebernehmen()
        {
            if (!string.IsNullOrEmpty(SucheVorschlagRest))
            {
                SucheText += SucheVorschlagRest;
                SucheVorschlagRest = string.Empty;
            }
        }

        [RelayCommand]
        private void CommandExecuteVorschlagGewaehlt(string wort)
        {
            if (string.IsNullOrEmpty(wort))
            {
                return;
            }

            int sp = SucheText.LastIndexOf(' ');
            string prefix = sp >= 0 ? SucheText[..(sp + 1)] : "";
            SucheText = prefix + wort + " ";
            SucheVorschlaege.Clear();
            VorschlaegeOffen = false;
            SucheVorschlagRest = string.Empty;
        }

        /// <summary>Hinweis während des Modellstarts – als Konstante, damit er sicher wiedererkannt wird.</summary>
        private const string ClipLadeHinweis = "Lade KI-Modell … (einmalig beim ersten Mal, dauert einen Moment)";

        /// <summary>Stellt sicher, dass CLIP geladen ist; zeigt dabei das Lade-Symbol.</summary>
        private async Task StelleClipBereitAsync()
        {
            if (_bildAnalyse.Bereit)
            {
                return;
            }

            // Der einmalige Modellstart dauert spürbar. Der Hinweis geht zusätzlich in
            // die Statuszeile unter den Buttons – STP_ClipLaedt sitzt weiter unten im
            // Panel und wird übersehen, wenn der Blick auf dem geklickten Knopf liegt.
            ClipLaedt = true;
            SucheStatus = ClipLadeHinweis;
            try
            { await _bildAnalyse.StelleSicherGeladenAsync(); }
            finally
            {
                ClipLaedt = false;

                // Den eigenen Hinweis selbst zurücknehmen: Nur einer der sechs Aufrufer
                // setzt danach eigenen Text, sonst bliebe „Lade KI-Modell …" stehen,
                // während das Lade-Symbol darunter längst weg ist.
                //
                // Der Vergleich räumt nur den eigenen Text weg — hat inzwischen jemand
                // anders etwas gesetzt, bleibt das stehen.
                if (SucheStatus == ClipLadeHinweis)
                {
                    SucheStatus = string.Empty;
                }
            }
        }

        /// <summary>
        /// Messzeile zum letzten Indexlauf: wie viel Zeit ins Laden von der Platte ging
        /// und wie viel ins Rechnen. Grundlage für die Frage, ob sich ein Überlappen von
        /// Laden und Rechnen lohnt — auf einer langsamen Platte sieht das anders aus als
        /// auf einer schnellen M.2.
        ///
        /// Leer, wenn nichts neu verarbeitet wurde (alle Bilder standen schon im Index).
        /// </summary>
        private string IndexMessung()
        {
            int bilder = _bildAnalyse.LetzteVerarbeiteteBilder;
            if (bilder <= 0)
            {
                return string.Empty;
            }

            double gesamt = _bildAnalyse.LetzteIndexDauer.TotalSeconds;
            double laden = _bildAnalyse.LetzteLadeDauer.TotalSeconds;
            double proBildMs = gesamt / bilder * 1000.0;
            double proSek = gesamt > 0.001 ? bilder / gesamt : 0;

            // „Laden" ist über alle Fäden aufsummiert und deshalb nicht mit der
            // Gesamtzeit verrechenbar – bei acht gleichzeitigen Bildern kann es
            // grösser sein als die Wanduhrzeit. Darum als eigener Wert ausgewiesen,
            // nicht als Anteil.
            return $"  |  Messung: {bilder} neu · {_bildAnalyse.LetzteParallelitaet} gleichzeitig · "
                 + $"gesamt {gesamt:F1} s · {proBildMs:F0} ms/Bild · {proSek:F1} Bilder/s · "
                 + $"Laden {laden:F1} s (Summe aller Fäden)";
        }

        /// <summary>Anzahl der indexierten Bilder, z. B. „1140 Bilder im Index".</summary>
        [ObservableProperty]
        public partial string IndexAnzahlText { get; set; } = "0 Bilder im Index";

        /// <summary>Ordner-Fortschritt, z. B. „indexiert 3/3 Ordner".</summary>
        [ObservableProperty]
        public partial string IndexOrdnerText { get; set; } = "indexiert 0/0 Ordner";



        /// <summary>Mindest-Ähnlichkeit der Suchtreffer in Prozent (0..100).</summary>
        [ObservableProperty]
        public partial double MindestAehnlichkeit { get; set; } = MindestAehnlichkeitStandard;

        /// <summary>Standardwert der Mindest-Ähnlichkeit in Prozent (Reset-Button).</summary>
        public const double MindestAehnlichkeitStandard = 23;

        /// <summary>Setzt die Mindest-Ähnlichkeit auf den Standardwert zurück.</summary>
        [RelayCommand]
        private void CommandExecuteMindestSchwelleZuruecksetzen()
            => MindestAehnlichkeit = MindestAehnlichkeitStandard;

        // Slider bewegt → gecachte Treffer neu filtern (ohne erneute Suche).
        // Nicht wenn gerade Schema-ähnlich-Treffer aktiv sind – die filtert ihr eigener Slider.
        partial void OnMindestAehnlichkeitChanged(double value)
        {
            if (!ErgebnisseSindSchemaAehnlich && _alleSuchTreffer.Count > 0)
                RenderSuchErgebnisse();
        }

        /// <summary>True während der Ordner indexiert wird.</summary>
        [ObservableProperty]
        // Sperrt die schweren Abgleiche, solange indexiert wird — Gegenstück zu der
        // Prüfung auf PrüfungLäuft in CanExecuteOrdnerIndexieren.
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteSuchenGleichesBildByteVergleichCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteSuchenUngefährGleichesBildCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderMiteinanderAufByteGleichheitPrüfenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderSHA256AbgleichPrüfenCommand))]
        // Und die Verschiebe-Befehle: Was während des Indexierens wegwandert, steht
        // hinterher falsch im gerade geschriebenen Index.
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderInsKeinFavVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsHauptVerzeichnisZuruckVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsKeinFavVerzeichnisVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsBesondersVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteBildInsKIFehlerVerschiebenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteVerschiebenZurückCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteFavSortierenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerEineEbeneHochCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteDoppelteAblegenCommand))]
        // Einzelordner und Ordnerbaum sperren sich gegenseitig.
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerIndexierenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerBaumIndexierenCommand))]
        public partial bool IndexLaeuft { get; set; }

        /// <summary>Fortschritt der Indexierung in Prozent (0..100).</summary>
        [ObservableProperty]
        public partial double IndexFortschritt { get; set; }

        /// <summary>Fortschritts-/Ergebnistext der Indexierung.</summary>
        [ObservableProperty]
        public partial string IndexFortschrittText { get; set; } = string.Empty;

        /// <summary>
        /// Ordner, an dem das Indexieren aller Ordner gerade arbeitet; sonst leer. Getrennt
        /// von <see cref="IndexFortschrittText"/>, damit Zähler und Restzeit bei
        /// wechselnd langen Ordnernamen an ihrem Platz bleiben.
        /// </summary>
        [ObservableProperty]
        public partial string IndexLaufOrdner { get; set; } = string.Empty;

        /// <summary>Filter-Kategorien (z. B. „Erkannt", „Ort" …).</summary>
        public ObservableCollection<string> FilterKategorien { get; } = new();

        [ObservableProperty]
        public partial string? SelectedFilterKategorie { get; set; }

        /// <summary>Mögliche Werte zur gewählten Kategorie (z. B. „flower").</summary>
        public ObservableCollection<string> FilterWerte { get; } = new();

        [ObservableProperty]
        public partial string? SelectedFilterWert { get; set; }

        private System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<string>> _tagOptionen = new();

        partial void OnSelectedFilterKategorieChanged(string? value)
        {
            FilterWerte.Clear();
            SelectedFilterWert = null;
            if (value != null && _tagOptionen.TryGetValue(value, out var werte))
            {
                foreach (var w in werte)
                    FilterWerte.Add(w);
            }
        }

        partial void OnSelectedFilterWertChanged(string? value)
        {
            if (string.IsNullOrEmpty(value) || string.IsNullOrEmpty(SelectedFilterKategorie))
                return;
            _filterLauf = FilterSucheAusfuehrenAsync(SelectedFilterKategorie, value);
        }

        /// <summary>
        /// Die Filtersuche ist kein Befehl. Damit eine andere Suche sie trotzdem ablösen
        /// kann (<see cref="BrichAndereSuchenAbAsync"/>), stehen ihr Lauf und ihr Abbruch hier.
        /// </summary>
        private Task? _filterLauf;
        private CancellationTokenSource? _filterAbbruch;

        private async Task FilterSucheAusfuehrenAsync(string kategorie, string wert)
        {
            string? pfad = SelectedBildchen?.BName;
            string? ordner = string.IsNullOrEmpty(pfad) ? null : Path.GetDirectoryName(pfad);
            if (string.IsNullOrEmpty(ordner))
            {
                return;
            }

            // Ein neuer Filterwert löst den vorigen Filterlauf ab. _filterLauf zeigt hier
            // noch auf ihn: Den neuen Lauf trägt der Aufrufer erst ein, wenn diese Methode
            // zum ersten Mal wartet.
            var vorigerLauf = _filterLauf;
            _filterAbbruch?.Cancel();
            var abbruch = new CancellationTokenSource();
            _filterAbbruch = abbruch;
            var token = abbruch.Token;

            await BrichAndereSuchenAbAsync(TrefferHerkunft.Filter);
            if (vorigerLauf is not null)
            {
                try
                {
                    await vorigerLauf;
                }
                catch
                {
                    // Ausstieg des vorigen Laufs — hier zählt nur, dass er fertig ist.
                }
            }

            if (token.IsCancellationRequested)
            {
                return;
            }

            SuchErgebnisse.Clear();
            LeereTrefferCache(TrefferHerkunft.Filter);
            string anzeige = $"{kategorie}: {wert}";
            SucheStatus = $"Filtere '{anzeige}'…";
            FilterLaeuft = true;
            try
            {
                var treffer = await _bildAnalyse.SucheNachFilterAsync(ordner, kategorie, wert);
                token.ThrowIfCancellationRequested();

                // Karteileichen des Index aussortieren (siehe NurVorhandene).
                treffer = treffer.Where(File.Exists).ToList();

                if (treffer.Count == 0)
                {
                    SucheStatus = $"Keine Bilder mit '{anzeige}' im Index.";
                    return;
                }

                _letzteFrage = anzeige;

                var ergebnisse = await Task.Run(() =>
                    treffer.Select(p => new SuchErgebnis
                    {
                        Path = p,
                        DateiName = Path.GetFileName(p),
                        ProzentText = "✓",
                        Thumb = LadeThumb(p)
                    }).ToList());
                token.ThrowIfCancellationRequested();

                await FuegeErgebnisseEinAsync(ergebnisse.Select(e => (e, 1f)).ToList(), token: token);

                SucheStatus = $"{treffer.Count} Bilder mit '{anzeige}'.";
                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            }
            catch (OperationCanceledException)
            {
                // Abgelöst — die neue Suche schreibt gleich ihre eigene Meldung. Ein
                // „abgebrochen" stünde nur einen Augenblick da, deshalb keins.
            }
            finally { FilterLaeuft = false; }
        }

        /// <summary>Zählt die Aufrufe; ein überholter trägt nichts mehr ein.</summary>
        private int _filterOptionenNr;

        /// <summary>
        /// Füllt die Filterliste aus dem Index des Ordners. Gelesen wird im Hintergrund:
        /// Dafür muss die ganze Indexdatei geladen werden, bei tausenden Bildern dauert
        /// das leicht eine Sekunde. Aufruf aus dem UI-Faden.
        /// </summary>
        private async Task AktualisiereFilterOptionenAsync()
        {
            int nr = ++_filterOptionenNr;
            string? pfad = SelectedBildchen?.BName;
            string? ordner = string.IsNullOrEmpty(pfad) ? null : Path.GetDirectoryName(pfad);
            if (string.IsNullOrEmpty(ordner))
            {
                return;
            }

            var optionen = await Task.Run(() => _bildAnalyse.LadeFilterOptionen(ordner));
            if (nr != _filterOptionenNr)
            {
                return;
            }

            _tagOptionen = optionen;
            FilterKategorien.Clear();
            foreach (var k in _tagOptionen.Keys)
            {
                FilterKategorien.Add(k);
            }

            if (FilterKategorien.Count > 0)
            {
                SelectedFilterKategorie = FilterKategorien[0];
            }
        }

        // Der unscheinbare Button ist nur klickbar, wenn ein Bild ausgewählt ist.
        private bool CanExecuteSuchleisteToggle() => SelectedBildchen != null;

        [RelayCommand(CanExecute = nameof(CanExecuteSuchleisteToggle))]
        private async Task CommandExecuteSuchleisteToggle()
        {
            IsSuchleisteOffen = !IsSuchleisteOffen;
            if (!IsSuchleisteOffen)
            {
                IsIndexPopoverOffen = false; // Popover mit der Leiste schließen
                return;
            }

            // Nebeneinander: Die Begriffe sollen nicht auf die Filterliste warten.
            var filterliste = AktualisiereFilterOptionenAsync();
            await AnalysiereAktuellesBildAsync();
            await filterliste;
        }

        /// <summary>
        /// Die Schnell-Liste füllt sich aus <c>AufgabenView</c>, also gefiltert. Ist die
        /// Ansicht leer, öffnete der Knopf ein leeres Kachelpanel.
        ///
        /// <c>IsBildListeOffen ||</c> ist kein Beiwerk, sondern die Falltür: Ohne diesen
        /// Teil bliebe ein bereits offenes Panel offen und der Knopf gesperrt, sobald ein
        /// Filter alles ausblendet — zumachen ginge dann nicht mehr.
        /// </summary>
        private bool CanExecuteBildListeToggle() =>
            IsBildListeOffen || (AufgabenView is not null && !AufgabenView.IsEmpty);

        /// <summary>Blendet die Schnell-Liste (alle Miniaturen im Popup) ein/aus.</summary>
        [RelayCommand(CanExecute = nameof(CanExecuteBildListeToggle))]
        private async Task CommandExecuteBildListeToggle()
        {
            IsBildListeOffen = !IsBildListeOffen;
            if (!IsBildListeOffen)
            {
                _bildListeCts?.Cancel(); // laufendes Befüllen abbrechen
                return;
            }

            await FuelleBildListeAsync();
        }

        /// <summary>
        /// Befüllt die Schnell-Liste: erst werden alle Kacheln leer angelegt (ein
        /// Layout-Durchgang, kein Reflow, sofort navigierbar), dann die Miniaturen im
        /// Hintergrund nachgeladen. Das Ergebnis wird gecacht – Wiederöffnen ist sofort
        /// da, solange sich die Bilderliste nicht geändert hat.
        /// </summary>
        private async Task FuelleBildListeAsync()
        {
            // Cache: unveränderte Liste nicht neu laden – nur zum aktuellen Bild markieren.
            // Wiederöffnen ist so sofort da, und die Ladephase passiert nur einmal.
            if (_bildListeGeladen && !_bildListeVeraltet)
            {
                MarkiereAktuellesBild();
                return;
            }

            _bildListeCts?.Cancel();
            _bildListeCts = new CancellationTokenSource();
            var token = _bildListeCts.Token;

            // Momentaufnahme in Ansichts-Reihenfolge (spiegelt verschobene/neue Bilder).
            var bilder = AufgabenView.Cast<MeinBildchen>().ToList();

            // 1) Kacheln anlegen und in Zeilen (feste Spaltenzahl) gruppieren.
            //    Die Liste virtualisiert zeilenweise -> nur sichtbare Zeilen werden erzeugt.
            var eintraege = bilder.Select(b => new Bildersuche.BildListeItem { Bild = b }).ToList();
            var zeilen = new ObservableCollection<System.Collections.Generic.IReadOnlyList<Bildersuche.BildListeItem>>();
            for (int i = 0; i < eintraege.Count; i += BildListeSpalten)
            {
                zeilen.Add(eintraege.GetRange(i, Math.Min(BildListeSpalten, eintraege.Count - i)));
            }
            BildListeZeilen = zeilen;
            _bildListeVorrang.Clear(); // Meldungen beziehen sich auf die alten Kacheln

            // 2) Aktuelles Bild markieren und Zielzeile setzen.
            MarkiereAktuellesBild();

            // 3) Was die Miniaturleiste schon dekodiert hat, liegt im gemeinsamen Cache und
            //    wird hier ohne Fadenwechsel übernommen. Nur der Rest geht in den
            //    Hintergrund — sonst liefe die Schleife samt Wartepausen auch über lauter
            //    Treffer, und der Ladebalken stünde, obwohl nichts zu laden ist.
            var fehlendeStellen = new System.Collections.Generic.List<int>();
            for (int i = 0; i < eintraege.Count; i++)
            {
                if (CLconverterStringZuKleinemImage.TryHoleAusCache(eintraege[i].Bild.BName, out var vorhanden))
                {
                    eintraege[i].Thumb = vorhanden;
                }
                else
                {
                    fehlendeStellen.Add(i);
                }
            }

            // Vom aktuellen Bild aus nach aussen laden: Das Panel springt zu dessen Zeile,
            // und auf einer langsamen Platte soll genau dort zuerst etwas erscheinen —
            // nicht erst, wenn alle Bilder davor durch sind.
            int aktuellStelle = Math.Max(0, bilder.IndexOf(SelectedBildchen!));
            var fehlend = fehlendeStellen
                .OrderBy(i => Math.Abs(i - aktuellStelle))
                .Select(i => eintraege[i])
                .ToList();

            if (fehlend.Count == 0)
            {
                _bildListeGeladen = true;
                _bildListeVeraltet = false;
                return;
            }

            // 4) Fehlende Miniaturen im Hintergrund nachladen und in die Kacheln setzen.
            //    Was das Panel gerade zeigt, kommt vor der Reihe dran (_bildListeVorrang).
            BildListeLaedt = true;
            try
            {
                const int batch = 24;
                var erledigt = new System.Collections.Generic.HashSet<Bildersuche.BildListeItem>();
                int naechster = 0;
                int geladen = 0;

                while (true)
                {
                    token.ThrowIfCancellationRequested();

                    Bildersuche.BildListeItem? eintrag = null;
                    while (eintrag is null && _bildListeVorrang.Count > 0)
                    {
                        var kandidat = _bildListeVorrang.Dequeue();
                        if (kandidat.Thumb is null && !erledigt.Contains(kandidat))
                        {
                            eintrag = kandidat;
                        }
                    }

                    while (eintrag is null && naechster < fehlend.Count)
                    {
                        var kandidat = fehlend[naechster++];
                        if (!erledigt.Contains(kandidat))
                        {
                            eintrag = kandidat;
                        }
                    }

                    if (eintrag is null)
                    {
                        break;
                    }

                    erledigt.Add(eintrag);
                    eintrag.Thumb = await Task.Run(() => LadeThumb(eintrag.Bild.BName), token);

                    if (++geladen % batch == 0)
                    {
                        await Task.Delay(1, token);
                    }
                }

                _bildListeGeladen = true;
                _bildListeVeraltet = false;
            }
            catch (OperationCanceledException)
            {
                // Popup geschlossen oder neu geöffnet – Cache bleibt „nicht geladen".
            }
            finally
            {
                BildListeLaedt = false;
            }
        }

        /// <summary>Markiert die Kachel des aktuellen Bildes und merkt sich deren Zeile zum Scrollen.</summary>
        private void MarkiereAktuellesBild()
        {
            AktuelleZeile = null;
            foreach (var zeile in BildListeZeilen)
            {
                foreach (var kachel in zeile)
                {
                    kachel.IsAktuell = kachel.Bild == SelectedBildchen;
                    if (kachel.IsAktuell)
                    {
                        AktuelleZeile = zeile;
                    }
                }
            }
        }

        /// <summary>Springt zum geklickten Bild und schließt die Schnell-Liste.</summary>
        [RelayCommand]
        private void CommandExecuteZuBildSpringen(MeinBildchen? bild)
        {
            if (bild == null)
            {
                return;
            }

            SelectedBildchen = bild;
            IsBildListeOffen = false;
        }

        /// <summary>
        /// Analysiert bei offenem Suchpanel das neu gewählte Bild. Erst wenn die Auswahl
        /// kurz stillsteht: Beim schnellen Blättern liefe sonst je Bild ein CLIP-Durchgang.
        /// </summary>
        private async void BegriffeNachführen()
        {
            if (!IsSuchleisteOffen)
            {
                return;
            }

            int meine = ++_nachführNr;
            await Task.Delay(300);

            // Inzwischen weitergeblättert oder Panel geschlossen.
            if (meine != _nachführNr || !IsSuchleisteOffen)
            {
                return;
            }

            // Ist das Bild schon analysiert (etwa nach einem Trefferklick), bleibt es dabei.
            string? pfad = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(pfad)
                || string.Equals(pfad, _letzterAnalysePfad, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            await AnalysiereAktuellesBildAsync();
        }

        /// <summary>Schickt das aktuell gewählte Bild durch CLIP und füllt <see cref="ErkannteBegriffe"/>.</summary>
        private async Task AnalysiereAktuellesBildAsync()
        {
            string? pfad = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(pfad) || !File.Exists(pfad))
            {
                AnalyseStatus = "Kein Bild ausgewählt.";
                ErkannteBegriffe.Clear();
                return;
            }

            int nr = ++_analyseNr;
            AnalyseLaeuft = true;
            _letzteBegriffe = System.Array.Empty<(string, float)>();
            _letzterAnalysePfad = pfad;
            ErkannteBegriffe.Clear();

            // Kleine Vorschau des analysierten Bildes laden. Sie ist zugleich die Probe,
            // ob die Datei überhaupt ein Bild ist: Findet der Decoder hier nichts, findet
            // er in CLIP ebenso wenig — nur fliegt es dort erst nach dem Laden der
            // Modelle und mit einer Meldung, die die Ursache nicht verrät.
            bool bildLesbar = true;
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(pfad);
                bmp.DecodePixelWidth = 72;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                bmp.Freeze();
                AnalyseBildVorschau = bmp;
            }
            catch { AnalyseBildVorschau = null; bildLesbar = false; }

            // Neues Vorschaubild → gehören die Treffer noch zu ihm?
            PruefeSuchFrageBild();

            try
            {
                if (!bildLesbar)
                {
                    AnalyseStatus = BildNichtLesbarText(pfad);
                    return;
                }

                await StelleClipBereitAsync();
                AnalyseStatus = "Analysiere…";
                var treffer = await _bildAnalyse.ErkenneAsync(pfad,
                    minRelevance: BildAnalyseService.ErkennungMindestScore,
                    topN: BildAnalyseService.ErkennungAnzahl);

                // Inzwischen weitergeblättert: Die neuere Analyse schreibt die Chips.
                if (nr != _analyseNr)
                {
                    return;
                }

                if (!_bildAnalyse.Bereit)
                {
                    AnalyseStatus = "CLIP-Modelle nicht gefunden (models-Ordner).";
                    return;
                }

                _letzteBegriffe = treffer;
                RenderBegriffe();

                AnalyseStatus = treffer.Count == 0
                    ? "Nichts erkannt."
                    : $"{treffer.Count} Begriffe erkannt.";
            }
            catch (System.NotSupportedException)
            {
                // Dieselbe Ursache wie oben, nur bei einer Datei, aus der die Vorschau
                // noch etwas machen konnte — die Rohmeldung des Decoders („keine passende
                // Imagingkomponente") sagt niemandem, dass die Datei kaputt ist.
                AnalyseStatus = BildNichtLesbarText(pfad);
            }
            catch (Exception ex)
            {
                AnalyseStatus = "Fehler bei der Analyse: " + ex.Message;
            }
            finally
            {
                if (nr == _analyseNr)
                {
                    AnalyseLaeuft = false;
                }
            }
        }

        /// <summary>
        /// Meldung für eine Datei, die eine Bildendung trägt, aber kein Bild ist.
        ///
        /// Häufigster Fall sind abgebrochene Downloads: In der Datei stehen dann ein paar
        /// Byte Fehlertext des Servers. Die Grösse gehört deshalb in die Meldung — sie
        /// verrät den Fall sofort, ohne dass jemand die Datei öffnen muss.
        /// </summary>
        private static string BildNichtLesbarText(string pfad)
        {
            long groesse = -1;
            try
            { groesse = new FileInfo(pfad).Length; }
            catch { }

            string menge = groesse < 0
                ? string.Empty
                : groesse < 1024
                    ? $" ({groesse} Byte)"
                    : $" ({groesse / 1024} KB)";

            return $"„{Path.GetFileName(pfad)}“ lässt sich nicht als Bild lesen{menge} – "
                   + "vermutlich ein abgebrochener Download. Die Analyse wurde übersprungen.";
        }

        /// <summary>
        /// Nicht indexieren, während ein Abgleich läuft.
        ///
        /// Beide belasten dieselbe Platte, und die gemeinsame Fortschrittsanzeige könnte
        /// nur einen von beiden zeigen — der andere liefe dann unsichtbar weiter. Die
        /// Prüfung auf <c>IndexLaeuft</c> sperrt den Knopf, solange ein Ordnerbaum
        /// indexiert wird (<c>CommandExecuteOrdnerBaumIndexieren</c>).
        /// </summary>
        private bool CanExecuteOrdnerIndexieren() => !PrüfungLäuft && !IndexLaeuft;

        [RelayCommand(CanExecute = nameof(CanExecuteOrdnerIndexieren), IncludeCancelCommand = true)]
        private async Task CommandExecuteOrdnerIndexieren(CancellationToken token)
        {
            string? pfad = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(pfad) || !File.Exists(pfad))
            {
                IndexFortschrittText = "Kein Bild ausgewählt.";
                return;
            }

            string? ordner = Path.GetDirectoryName(pfad);
            if (string.IsNullOrEmpty(ordner))
            {
                return;
            }

            IndexLaeuft = true;
            IndexFortschritt = 0;
            IndexFortschrittText = "Starte Indexierung…";
            BeginneIndexVerlauf(mitWasserzeichen: true);

            // Restzeit aus der bisherigen Geschwindigkeit (fertige/gesamt) hochrechnen.
            var uhr = System.Diagnostics.Stopwatch.StartNew();

            try
            {
                await StelleClipBereitAsync();

                var progress = new Progress<(int done, int total, string file)>(p =>
                {
                    IndexFortschritt = p.total > 0 ? 100.0 * p.done / p.total : 0;
                    IndexVerlaufClip.Stand(p.done);

                    int restSek = 0;
                    if (p.done > 0 && p.total > 0)
                    {
                        double proSek = p.done / Math.Max(uhr.Elapsed.TotalSeconds, 0.001);
                        restSek = (int)Math.Ceiling((p.total - p.done) / Math.Max(proSek, 0.001));
                    }
                    string restText = FormatiereRestzeit(restSek);
                    IndexFortschrittText = restText.Length > 0
                        ? $"Indexiere {p.done}/{p.total} – noch ~{restText}"
                        : $"Indexiere {p.done}/{p.total}…";
                });

                // Erst hier: Das Laden der Modelle gehört nicht in den Verlauf.
                IndexVerlaufClip.Starte();
                int anzahl = await _bildAnalyse.IndexiereOrdnerAsync(ordner, progress, token, IndexVerlaufClip.Sammler);
                IndexVerlaufClip.Beende(abgebrochen: false);

                if (!_bildAnalyse.Bereit)
                {
                    IndexFortschrittText = "CLIP-Modelle nicht gefunden (models-Ordner).";
                    return;
                }

                IndexAnzahlText = $"{anzahl} Bilder im Index";

                // Ordner ins Verzeichnis aufnehmen bzw. auffrischen. Grundlage für die
                // Suche über mehrere Ordner und für die Ordnerzahl in den Einstellungen.
                Bildersuche.IndexOrdnerVerzeichnis.Merke(ordner, anzahl);
                AktualisiereIndexOrdner();

                // Körperhaltungen für „Ähnliche Form" vorrechnen (YOLOX + RTMPose), damit die
                // Suche später nicht erst die Kandidaten von der Platte holen muss. Vor den
                // Wasserzeichen: Die werden oft abgebrochen, und der Abbruch soll diese
                // Phase nicht mitnehmen. Gerechnet wird nur, was noch fehlt — so holt ein
                // erneutes Indexieren auch ältere Ordner nach. Bricht man hier ab, bleibt
                // das Fertige gespeichert; den Rest bestimmt „Ähnliche Form" bei Bedarf.
                string haltungText = string.Empty;
                var haltungen = HaltungsDienst;
                if (await Task.Run(() => haltungen.Verfuegbar, token))
                {
                    IndexFortschritt = 0;
                    IndexFortschrittText = "Prüfe, welche Körperhaltungen noch fehlen…";
                    var hUhr = System.Diagnostics.Stopwatch.StartNew();

                    var hFortschritt = new Progress<(int Fertig, int Gesamt)>(p =>
                    {
                        IndexFortschritt = p.Gesamt > 0 ? 100.0 * p.Fertig / p.Gesamt : 0;
                        IndexVerlaufHaltung.Stand(p.Fertig);

                        int restSek = 0;
                        if (p.Fertig > 0 && p.Gesamt > 0)
                        {
                            double proSek = p.Fertig / Math.Max(hUhr.Elapsed.TotalSeconds, 0.001);
                            restSek = (int)Math.Ceiling((p.Gesamt - p.Fertig) / Math.Max(proSek, 0.001));
                        }

                        string restText = FormatiereRestzeit(restSek);
                        IndexFortschrittText = restText.Length > 0
                            ? $"Bestimme Körperhaltungen {p.Fertig}/{p.Gesamt} – noch ~{restText}"
                            : $"Bestimme Körperhaltungen {p.Fertig}/{p.Gesamt}…";
                    });

                    IndexVerlaufHaltung.Starte();
                    int neu = await Task.Run(() => haltungen.BestimmeOrdner(ordner, hFortschritt, token, IndexVerlaufHaltung.Sammler), token);
                    IndexVerlaufHaltung.Beende(abgebrochen: false);
                    if (neu > 0)
                    {
                        haltungText = $" Körperhaltung für {neu} Bild(er) bestimmt.";
                    }
                }
                else
                {
                    IndexSchrittEntfällt(IndexVerlaufHaltung);
                }

                // Im selben Durchgang auf Wasserzeichen prüfen (sichtbarer Aufdruck +
                // Metadaten-Markierungen). Eigener Fortschritt, damit die zweite Phase
                // nicht wie ein Hänger nach „100 %" aussieht.
                IndexFortschritt = 0;

                // Eigene Uhr für diese Phase. Die Uhr des Indexierens läuft seit dem
                // Start weiter; mit ihr gerechnet käme eine viel zu hohe Restzeit heraus,
                // weil die verstrichene Zeit das Indexieren enthält, die Stückzahl aber
                // nur die geprüften Bilder.
                var wzUhr = System.Diagnostics.Stopwatch.StartNew();

                var wzFortschritt = new Progress<(int Erledigt, int Gesamt)>(p =>
                {
                    IndexFortschritt = p.Gesamt > 0 ? 100.0 * p.Erledigt / p.Gesamt : 0;
                    IndexVerlaufWasserzeichen.Stand(p.Erledigt);

                    int restSek = 0;
                    if (p.Erledigt > 0 && p.Gesamt > 0)
                    {
                        double proSek = p.Erledigt / Math.Max(wzUhr.Elapsed.TotalSeconds, 0.001);
                        restSek = (int)Math.Ceiling((p.Gesamt - p.Erledigt) / Math.Max(proSek, 0.001));
                    }

                    string restText = FormatiereRestzeit(restSek);
                    IndexFortschrittText = restText.Length > 0
                        ? $"Prüfe auf bekannte Wasserzeichen {p.Erledigt}/{p.Gesamt} – noch ~{restText}"
                        : $"Prüfe auf bekannte Wasserzeichen {p.Erledigt}/{p.Gesamt}…";
                });

                IndexVerlaufWasserzeichen.Starte();
                await PruefeWasserzeichenAsync(ordner, wzFortschritt, token, IndexVerlaufWasserzeichen.Sammler);
                // Die Prüfung fängt ihren Abbruch selbst ab und kehrt normal zurück.
                IndexVerlaufWasserzeichen.Beende(token.IsCancellationRequested);

                IndexFortschritt = 100;

                // Ausgeräumte Karteileichen nur nennen, wenn es welche gab – sonst stünde
                // bei jedem Lauf eine „0 entfernt"-Meldung im Weg.
                //
                // Wortwahl mit Bedacht: Entfernt wird der Eintrag, nicht das Bild. Von
                // „Bildern" zu lesen, während etwas entfernt wird, erschreckt — dabei hat
                // das Programm keine einzige Datei angerührt.
                int aufgeraeumt = _bildAnalyse.LetzteAufgeraeumteEintraege;
                string aufraeumText = aufgeraeumt > 0
                    ? aufgeraeumt == 1
                        ? " 1 Eintrag aus dem Index entfernt (nicht mehr im Ordner)."
                        : $" {aufgeraeumt} Einträge aus dem Index entfernt (nicht mehr im Ordner)."
                    : string.Empty;

                // Mitkopierte Indexdatei: Ihre Einträge zeigen auf den Herkunftsordner. Liegt
                // das Bild hier unverändert, wird der Eintrag übernommen, sonst verworfen —
                // sonst stünde jedes Bild zweimal im Index. Beides gehört gesagt: sonst
                // wundert man sich über eine Zahl, die kleiner ist als die Datei vermuten
                // liess, oder über einen Lauf, der ohne Rechnen fertig war.
                int fremd = _bildAnalyse.LetzteFremdeEintraege;
                string fremdText = fremd > 0
                    ? fremd == 1
                        ? " 1 Eintrag gehörte zu einem anderen Ordner (mitkopierte Indexdatei) und wurde verworfen."
                        : $" {fremd} Einträge gehörten zu einem anderen Ordner (mitkopierte Indexdatei) und wurden verworfen."
                    : string.Empty;

                int übernommen = _bildAnalyse.LetzteUebernommeneEintraege;
                string übernommenText = übernommen > 0
                    ? übernommen == 1
                        ? " 1 Eintrag aus einem anderen Ordner oder Laufwerk übernommen (gleiches Bild)."
                        : $" {übernommen} Einträge aus einem anderen Ordner oder Laufwerk übernommen (gleiche Bilder)."
                    : string.Empty;

                // Kaputte Downloads (leer, Text statt Bild) nennen: Sonst fragt man sich,
                // warum die Bilderzahl nicht zum Ordner passt.
                int unlesbar = _bildAnalyse.LetzteUnlesbare;
                string unlesbarText = unlesbar > 0
                    ? unlesbar == 1
                        ? " 1 Datei ist kein lesbares Bild (leer oder beschädigt) und wird übersprungen."
                        : $" {unlesbar} Dateien sind keine lesbaren Bilder (leer oder beschädigt) und werden übersprungen."
                    : string.Empty;

                IndexFortschrittText =
                    $"Fertig: {anzahl} Bilder indexiert.{aufraeumText}{übernommenText}{fremdText}{unlesbarText}{haltungText} {WasserzeichenStatus}{IndexMessung()}";
                await AktualisiereFilterOptionenAsync();
                // Erzwungen: Der Ordner ist derselbe geblieben, nur die Indexdatei ist neu.
                PruefeAktuellerOrdnerIndiziert(erzwingen: true);   // Index existiert jetzt → „Schema-ähnlich" freischalten

                // Abgebrochen, aber trotzdem hier angekommen: Die Wasserzeichen-Prüfung fängt
                // ihren Abbruch selbst ab, damit das Indexieren als fertig gilt. Die
                // Wiederholung der Suche bekäme denselben abgebrochenen Token — sie leerte
                // die Trefferliste und bräche gleich darauf ab, die Treffer wären weg.
                // Stehen lassen: Sie zeigen auf vorhandene Bilder, nur neu indexierte fehlen.
                if (token.IsCancellationRequested)
                {
                    if (_alleSuchTreffer.Count > 0)
                    {
                        SucheStatus = "Index aktualisiert – Treffer noch vom vorigen Stand, für neue Bilder erneut suchen.";
                    }
                }
                else if (!string.IsNullOrWhiteSpace(SucheText) && _alleSuchTreffer.Count > 0)
                {
                    SucheStatus = "Index aktualisiert – Suche wird wiederholt…";
                    await CommandExecuteFreitextSuche(token);
                }
                else if (_alleSuchTreffer.Count > 0)
                {
                    SuchErgebnisse.Clear();
                    LeereTrefferCache();
                    SucheStatus = "Index aktualisiert – bitte erneut suchen/filtern.";
                }
            }
            catch (OperationCanceledException)
            {
                IndexFortschrittText = "Indexierung abgebrochen.";
            }
            catch (Exception ex)
            {
                IndexFortschrittText = "Fehler beim Indexieren: " + ex.Message;
            }
            finally
            {
                BeendeIndexVerlauf(token.IsCancellationRequested);
                IndexLaeuft = false;
            }
        }

        [RelayCommand]
        private void CommandExecuteFilterPopoverToggle()
        {
            IsIndexPopoverOffen = !IsIndexPopoverOffen;
        }

        /// <summary>
        /// Klappt die Filter-Karte über ihren eigenen Knopf in der Kopfzeile ein.
        /// </summary>
        [RelayCommand]
        private void CommandExecuteFilterPopoverSchliessen()
        {
            IsIndexPopoverOffen = false;
        }

        /// <summary>
        /// Klappt das Einstellungen-Feld am Zahnrad der Kopfleiste auf und zu. Ein Klick
        /// daneben schliesst es ebenfalls — das erledigt das Popup selbst und schreibt
        /// den Zustand über die Bindung zurück.
        /// </summary>
        [RelayCommand]
        private void CommandExecuteEinstellungenToggle()
        {
            IsEinstellungenOffen = !IsEinstellungenOffen;
        }

        [RelayCommand(IncludeCancelCommand = true)]
        private async Task CommandExecuteFreitextSuche(CancellationToken token)
        {
            string frage = (SucheText ?? string.Empty).Trim();
            if (frage.Length == 0)
            {
                return;
            }

            // Ab hier geht es um Ergebnisse – die Ordnerverwaltung wäre nur im Weg.
            SchliesseIndexOrdnerKarte();

            // Geladener Ordner, nicht der des gewählten Bildes — dieselbe Regel wie bei
            // CommandExecuteBegriffSuche, sonst durchsuchen Suchfeld und Chip-Rechtsklick
            // nach einem Verschieben in die Ablage zwei verschiedene Indexe.
            string? ordner = GeladenerOrdner() ?? Path.GetDirectoryName(SelectedBildchen?.BName);
            if (string.IsNullOrEmpty(ordner))
            {
                SucheStatus = "Kein Ordner – erst ein Bild wählen und indexieren.";
                return;
            }

            await BrichAndereSuchenAbAsync(TrefferHerkunft.Freitext);
            SuchErgebnisse.Clear();
            LeereTrefferCache(TrefferHerkunft.Freitext);
            CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            ErgebnisseSindSchemaAehnlich = false;   // andere Suche → Schema-Slider ausblenden

            // Linie am Suchfeld: erst Marquee (Dauer unbekannt), später echter Balken.
            SuchfeldFortschritt = 0;
            SuchfeldIndeterminate = true;

            try
            {
                await StelleClipBereitAsync();
                SucheStatus = $"Suche '{frage}'…";

                // Derselbe Suchbereich wie bei „Schema-ähnlich" (Chip im Suchfeld,
                // MNU_SuchbereichFeld). Im Einzelordner bleibt es beim geladenen Ordner von
                // oben; ErmittleSuchOrdner liefert sonst die übrigen dazu und muss im
                // UI-Faden laufen, nur die Indexprüfung geht an die Platte.
                var bekannteOrdner = Suchbereich == BereichOrdner
                    ? new System.Collections.Generic.List<string> { ordner }
                    : ErmittleSuchOrdner();
                var suchOrdner = await Task.Run(() => NurOrdnerMitIndex(bekannteOrdner), token);

                bool ueberMehrere = suchOrdner.Count > 1;

                var ordnerFortschritt = new Progress<(int Fertig, int Gesamt)>(p =>
                {
                    if (p.Gesamt > 1)
                    {
                        SuchfeldIndeterminate = false;
                        SuchfeldFortschritt = (int)(p.Fertig * 100.0 / p.Gesamt);
                        SucheStatus = $"Suche '{frage}' – Ordner {p.Fertig}/{p.Gesamt}…";
                    }
                });

                // Alle Top-Treffer holen (Schwelle 0); gefiltert wird lokal per Slider.
                var treffer = await _bildAnalyse.SucheAsync(
                    suchOrdner, frage, topN: 60, minSim: 0f, ordnerFortschritt, token);

                token.ThrowIfCancellationRequested();

                // Karteileichen des Index aussortieren (siehe NurVorhandene).
                treffer = NurVorhandene(treffer);

                if (treffer.Count == 0)
                {
                    SucheStatus = ueberMehrere
                        ? $"Keine Treffer in {suchOrdner.Count} indexierten Ordnern."
                        : "Keine Treffer – ist der Ordner schon indexiert?";
                    return;
                }

                _letzteFrage = frage;

                // Miniaturen einzeln laden, damit die Linie den langsamen Teil abbildet.
                // Nach dem Ordnerdurchlauf fängt sie dafür wieder bei null an.
                SuchfeldIndeterminate = false;
                SuchfeldFortschritt = 0;

                var ergebnisse = new System.Collections.Generic.List<(SuchErgebnis Erg, float Score)>(treffer.Count);

                for (int i = 0; i < treffer.Count; i++)
                {
                    token.ThrowIfCancellationRequested();

                    var t = treffer[i];
                    var thumb = await Task.Run(() => LadeThumb(t.Path), token);

                    ergebnisse.Add((new SuchErgebnis
                    {
                        Path = t.Path,
                        DateiName = Path.GetFileName(t.Path),
                        ProzentText = $"{t.Score * 100f:F0} %",
                        Thumb = thumb
                    }, t.Score));

                    SuchfeldFortschritt = (int)((i + 1) * 100.0 / treffer.Count);
                }

                // nurCache: Die Anzeige baut RenderSuchErgebnisse gleich darauf gefiltert
                // auf. Ungefiltert einzufügen liesse hier alle Rohtreffer aufblitzen.
                await FuegeErgebnisseEinAsync(ergebnisse, nurCache: true, token: token);

                RenderSuchErgebnisse();
            }
            catch (OperationCanceledException)
            {
                SucheStatus = $"Suche nach '{frage}' abgebrochen.";
            }
            catch (Exception ex)
            {
                SucheStatus = "Fehler bei der Suche: " + ex.Message;
            }
            finally
            {
                // Für den nächsten Lauf wieder unbestimmt starten.
                SuchfeldIndeterminate = true;
            }
        }

        /// <summary>
        /// Die unverstandenen Wörter, in Anführungszeichen und durch Komma getrennt.
        /// Leer, wenn jedes Wort ankam — daran hängt auch die Sichtbarkeit der Zeile.
        /// </summary>
        [ObservableProperty]
        public partial string SuchWortHinweisWoerter { get; set; } = string.Empty;

        /// <summary>Der erklärende Nachsatz hinter den Wörtern.</summary>
        [ObservableProperty]
        public partial string SuchWortHinweisText { get; set; } = string.Empty;

        /// <summary>
        /// Setzt den Hinweis über Wörter, mit denen die Suche nichts anfangen konnte.
        ///
        /// Gemeldet wird nur, was <b>weder</b> der Übersetzer <b>noch</b> das
        /// CLIP-Vokabular kennt — die Vorauswahl trifft <c>BildAnalyseService</c>. Wer
        /// gleich englisch tippt, löst den Hinweis deshalb nicht mehr aus.
        ///
        /// In zwei Eigenschaften geteilt, damit die Oberfläche die Wörter selbst farblich
        /// hervorheben kann — in einer durchgehend grauen Zeile gehen sie unter, und
        /// genau sie sind die Auskunft, auf die es ankommt.
        ///
        /// Nur für die Freitextsuche gedacht. Andere Suchwege (Schema, Serie, Dubletten)
        /// fragen den Übersetzer gar nicht; dort bliebe der Wert von der letzten
        /// Freitextsuche stehen und wäre irreführend. Deshalb leert
        /// <see cref="LeereTrefferCache"/> ihn zu Beginn jedes Suchlaufs.
        /// </summary>
        private void SetzeHinweisNichtUebersetzt()
        {
            var unbekannt = _bildAnalyse?.LetzteNichtUebersetzt;
            if (unbekannt is null || unbekannt.Count == 0)
            {
                SuchWortHinweisWoerter = string.Empty;
                SuchWortHinweisText = string.Empty;
                return;
            }

            SuchWortHinweisWoerter = string.Join(", ", unbekannt.Select(w => $"„{w}“"));

            // Ein Wort, das im Englischen genauso heisst — Sofa, Hotel, Taxi —, steht im
            // CLIP-Vokabular und wird gar nicht erst gemeldet. Die englische Wortliste
            // dafür liegt neben dem Modell.
            SuchWortHinweisText = unbekannt.Count == 1
                ? " versteht die Suche nicht — es trägt nichts zum Ergebnis bei."
                : " versteht die Suche nicht — sie tragen nichts zum Ergebnis bei.";
        }

        /// <summary>Gecachte Treffer nach der Mindest-Ähnlichkeit filtern und anzeigen.</summary>
        private void RenderSuchErgebnisse()
        {
            ErgebnisseSindSchemaAehnlich = false;   // Freitext-/Standardtreffer: Mindest-Slider filtert
            HatTrefferCache = _alleSuchTreffer.Count > 0;
            SuchErgebnisse.Clear();
            float min = (float)(MindestAehnlichkeit / 100.0);

            int gezeigt = 0;
            float bestScore = 0f;
            foreach (var (erg, score) in _alleSuchTreffer)
            {
                if (score > bestScore)
                {
                    bestScore = score;
                }

                if (score < min)
                {
                    continue;
                }

                SuchErgebnisse.Add(erg);
                gezeigt++;
            }

            string scoreHinweis = bestScore < 0.24f ? " · ⚠ Treffer unsicher, CLIP erkennt Fotos besser als Screenshots"
                                 : bestScore < 0.30f ? " · Treffer mäßig sicher"
                                 : " · gute Übereinstimmung";

            // Wörter melden, die der Übersetzer nicht kannte — in eigener Zeile.
            //
            // Ohne diesen Hinweis sieht ein leeres Ergebnis wie „solche Bilder gibt es
            // nicht" aus, obwohl in Wahrheit das Wort nie gesucht wurde: Unübersetztes
            // geht deutsch in den englischen Text-Encoder und trägt dort nichts bei.
            // „steine am strand" fand Bilder — aber allein wegen „at the beach".
            SetzeHinweisNichtUebersetzt();

            if (gezeigt == 0)
            {
                SucheStatus = $"Keine Treffer über {MindestAehnlichkeit:F0} % für '{_letzteFrage}'.";
            }
            else
            {
                SucheStatus = $"{gezeigt} Treffer für '{_letzteFrage}' (bester: {bestScore * 100f:F0} %){scoreHinweis}";
            }

            CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
        }

        /// <summary>
        /// Rechtsklick auf eine Trefferkachel: den Dateipfad in die Zwischenablage, in
        /// Anführungszeichen wie „Als Pfad kopieren" im Explorer — so übersteht er Leerzeichen
        /// und lässt sich mehrfach hintereinander einfügen.
        /// </summary>
        [RelayCommand]
        private void CommandExecuteTrefferPfadKopieren(string? pfad)
        {
            if (string.IsNullOrEmpty(pfad))
            {
                return;
            }

            try
            {
                System.Windows.Clipboard.SetText($"\"{pfad}\"");
                SucheStatus = $"Pfad kopiert: {pfad}";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // Zwischenablage gerade von einem anderen Programm belegt.
                SucheStatus = "Pfad nicht kopiert – die Zwischenablage ist gerade belegt, bitte noch einmal.";
            }
        }

        /// <summary>
        /// Räumt die Trefferfläche ab, wenn die Treffer nicht mehr gebraucht werden. Nur die
        /// Anzeige — an Bildern, Index und Bilderliste ändert sich nichts.
        ///
        /// Der Knopf steht in GRD_TrefferUebernehmenLeiste, und die ist nur sichtbar,
        /// solange eine Suchmeldung dasteht. Dann gibt es immer etwas abzuräumen, auch bei
        /// „keine Treffer" die Meldung selbst. Das Leeren der Meldung blendet die Leiste
        /// samt Knopf aus.
        ///
        /// Gesperrt nur, solange eine Suche die Fläche füllt: Sie liefe weiter und stellte
        /// ihre Treffer gleich wieder hinein. Abbrechen geht über ihren eigenen Knopf.
        /// </summary>
        private bool CanExecuteSuchtrefferLeeren() => !SerieSucheLaeuft;

        [RelayCommand(CanExecute = nameof(CanExecuteSuchtrefferLeeren))]
        private void CommandExecuteSuchtrefferLeeren()
        {
            SuchErgebnisse.Clear();
            LeereTrefferCache();
            ErgebnisseSindSchemaAehnlich = false;
            _letzteFrage = string.Empty;
            SucheStatus = string.Empty;
            CommandExecuteTrefferUebernehmenCommand.NotifyCanExecuteChanged();
        }

        // Nicht bei der Begriffsübersicht: Deren Kacheln stehen für Begriffe, ihre
        // Beispielbilder als Liste zu übernehmen ergäbe nichts. Und nicht, solange eine
        // Suche die Fläche noch füllt — übernommen würde ein halbes Ergebnis oder das
        // der vorigen Suche.
        private bool CanExecuteTrefferUebernehmen()
            => !SerieSucheLaeuft && SuchErgebnisse.Count > 0 && !SuchErgebnisse[0].IstBegriff;

        [RelayCommand(CanExecute = nameof(CanExecuteTrefferUebernehmen))]
        private void CommandExecuteTrefferUebernehmen()
        {
            if (SuchErgebnisse.Count == 0)
            {
                return;
            }

            // Nur die Treffer-Bilder in der Liste behalten (Reihenfolge = Ähnlichkeit).
            // Wiederherstellen über „Alle Bilder neu einlesen".
            //
            // Bewusst kein ToDictionary: Das wirft eine ArgumentException, sobald derselbe
            // Pfad zweimal in der Liste steht. Ein doppelter Eintrag ist zwar ein Fehler
            // an anderer Stelle, darf hier aber nicht zum Absturz führen — der erste
            // gewinnt, der zweite wird übergangen.
            var nachPfad = new System.Collections.Generic.Dictionary<string, MeinBildchen>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var b in ocAufgabens)
            {
                if (string.IsNullOrWhiteSpace(b.BName))
                {
                    continue;
                }

                if (!nachPfad.ContainsKey(b.BName))
                {
                    nachPfad[b.BName] = b;
                }
            }

            var behalten = new System.Collections.Generic.List<MeinBildchen>(SuchErgebnisse.Count);

            // Zusätzlich gegen Doppelungen sichern: Zwei Treffer können nach dem Abbilden
            // auf die Liste denselben Pfad tragen. Ohne diese Prüfung landeten sie beide
            // in ocAufgabens – und beim nächsten Übernehmen wäre der Pfad dann doppelt.
            var schonDrin = new System.Collections.Generic.HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (var treffer in SuchErgebnisse)
            {
                if (string.IsNullOrWhiteSpace(treffer.Path) || !schonDrin.Add(treffer.Path))
                {
                    continue;
                }

                if (nachPfad.TryGetValue(treffer.Path, out var vorhanden))
                {
                    // Schon geladen: Eintrag mitsamt seinen Markierungen übernehmen.
                    behalten.Add(vorhanden);
                }
                else if (File.Exists(treffer.Path))
                {
                    // Treffer aus einem anderen Ordner. Der Index umfasst mehrere Ordner,
                    // ocAufgabens aber immer nur den gerade geladenen. Ohne eigenen
                    // Eintrag fielen solche Treffer stillschweigend heraus, und nicht alle
                    // Bilder kämen in der Liste an.
                    behalten.Add(new MeinBildchen { BName = treffer.Path, BildFürLinks = false });
                }

                // Datei existiert nicht mehr (Index veraltet) → auslassen.
            }

            if (behalten.Count == 0)
            {
                return;
            }

            // Der Sammel-Befehl „alle ins kein_Fav" kann durch das Übernehmen unzulässig
            // werden, wenn Treffer aus mehreren Ordnern hereinkommen.
            CommandExecuteAlleBilderInsKeinFavVerschiebenCommand?.NotifyCanExecuteChanged();

            // Filter und Sortierung abschalten. Die übernommene Liste IST bereits das
            // Ergebnis, in der Reihenfolge der Ähnlichkeit — bestes Bild zuerst.
            //
            // Der Filter würde sie wieder auseinanderreissen, und die natürliche
            // Sortierung würde sie nach Dateinamen umstellen und damit die Rangfolge
            // vernichten. Beides wird beim Neu-Einlesen zurückgesetzt, die
            // Explorer-Reihenfolge im Normalbetrieb bleibt also erhalten.
            AufgabenView.Filter = null;
            AufgabenView.CustomSort = null;

            // Der geladene Ordner bleibt DropDateiName, die Liste zeigt aber ab jetzt
            // Bilder aus beliebigen Ordnern — „Ansicht aktualisieren" folgt dann dem
            // gezeigten Bild, der Rechtsklick führt hierher zurück.
            if (string.IsNullOrEmpty(AusgangsBildPfad) && !string.IsNullOrEmpty(DropDateiName))
            {
                AusgangsBildPfad = DropDateiName;
            }

            ListeIstUebernommen = true;

            ocAufgabens.Clear();
            foreach (var b in behalten)
            {
                ocAufgabens.Add(b);
            }

            if (ocAufgabens.Count > 0)
            {
                AufgabenView.MoveCurrentToFirst();
            }

            IsSuchleisteOffen = false; // Popup schließen, damit man die Liste sieht
        }

        [RelayCommand]
        private async Task CommandExecuteTrefferOeffnen(string? pfad)
        {
            if (string.IsNullOrEmpty(pfad))
            {
                return;
            }

            string name = Path.GetFileName(pfad);

            // Für den Verlauf von GRD_Vorschau: das Bild, von dem aus gesprungen wird.
            string? vonPfad = SelectedBildchen?.BName;
            try
            {
                // 1) Bild ist in der geladenen Liste → direkt auswählen.
                var item = OcAufgabens.FirstOrDefault(
                    b => string.Equals(b.BName, pfad, StringComparison.OrdinalIgnoreCase));
                if (item != null)
                {
                    _trefferOeffnenSchritt = $"analysiert {name}";
                    HebeFilterAufFallsAusgeblendet(item);
                    SelectedBildchen = item;
                    MerkeTrefferSprung(vonPfad, item.BName);
                    await AnalysiereAktuellesBildAsync();
                    return;
                }

                // 2) Nicht in der Liste (z. B. nach „In Liste übernehmen" eingedampft oder der
                //    ganze Ordner steckt nur im Index): Datei existiert noch → Ordner neu laden
                //    und das Bild auswählen, damit jeder Treffer anklickbar bleibt.
                if (File.Exists(pfad))
                {
                    // Trefferliste behalten – der Nutzer klickt sich gerade durch sie hindurch.
                    _trefferOeffnenSchritt = $"lädt den Ordner von {name}";
                    await OnFileDrop(new[] { pfad }, vomNutzer: false);
                    var wieder = OcAufgabens.FirstOrDefault(
                        b => string.Equals(b.BName, pfad, StringComparison.OrdinalIgnoreCase));
                    if (wieder != null)
                    {
                        _trefferOeffnenSchritt = $"analysiert {name}";
                        HebeFilterAufFallsAusgeblendet(wieder);
                        SelectedBildchen = wieder;
                        MerkeTrefferSprung(vonPfad, wieder.BName);
                        await AnalysiereAktuellesBildAsync();
                    }
                    return;
                }
            }
            finally
            {
                _trefferOeffnenSchritt = string.Empty;
            }

            // 3) Datei ist nicht mehr am Ort (verschoben/gelöscht) → Hinweis + toten Treffer entfernen.
            SucheStatus = $"Bild nicht mehr am Ort: {Path.GetFileName(pfad)} (verschoben/gelöscht).";
            var veraltet = SuchErgebnisse.FirstOrDefault(
                e => string.Equals(e.Path, pfad, StringComparison.OrdinalIgnoreCase));
            if (veraltet != null)
            {
                SuchErgebnisse.Remove(veraltet);
                _alleSuchTreffer.RemoveAll(t => string.Equals(t.Erg.Path, pfad, StringComparison.OrdinalIgnoreCase));
                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            }
        }

        /// <summary>
        /// Legt die Rohtreffer in den Cache und — ausser bei <paramref name="nurCache"/> —
        /// zugleich in die angezeigte Liste.
        ///
        /// <paramref name="nurCache"/> ist für Suchwege gedacht, die anschliessend
        /// <see cref="RenderSuchErgebnisse"/> rufen und die Liste dort <b>gefiltert</b>
        /// aufbauen. Ohne den Schalter erschienen bei ihnen erst alle Rohtreffer und
        /// wurden unmittelbar danach wieder entfernt: Lag keiner über der
        /// Mindest-Ähnlichkeit, blitzten sämtliche Bilder auf und waren wieder weg — als
        /// hätte die Suche ihre Treffer verloren.
        ///
        /// Für alle anderen Wege — Dubletten, Serie, OCR — bleibt es beim direkten
        /// Einfügen. Sie kennen keine Mindest-Ähnlichkeit, rufen
        /// <c>RenderSuchErgebnisse</c> nicht und hätten sonst gar keine Anzeige mehr.
        ///
        /// Der Cache bekommt in jedem Fall alles, auch die Treffer unter der Schwelle: An
        /// ihm hängt, dass ein Zurückziehen des Reglers ohne neuen Suchlauf auskommt.
        /// </summary>
        private async Task FuegeErgebnisseEinAsync(
            System.Collections.Generic.List<(SuchErgebnis Erg, float Score)> liste,
            bool nurCache = false,
            CancellationToken token = default)
        {
            const int batch = 8;
            for (int i = 0; i < liste.Count; i++)
            {
                // Zwischen den Häppchen kann eine neue Suche die Fläche geleert haben
                // (BrichAndereSuchenAbAsync) — dann nichts mehr hineinstellen.
                token.ThrowIfCancellationRequested();

                _alleSuchTreffer.Add(liste[i]);

                if (!nurCache)
                {
                    SuchErgebnisse.Add(liste[i].Erg);
                }

                if ((i + 1) % batch == 0)
                {
                    await Task.Delay(1);
                }
            }
        }

        /// <summary>Lädt eine kleine, eingefrorene Vorschau für einen Treffer.</summary>
        /// <summary>
        /// Gemeinsamer Cache mit der Miniaturleiste (beide 120px): schon geladene
        /// Thumbnails werden wiederverwendet, neue landen dort für die Leiste.
        ///
        /// Die Rechnung selbst steht in <see cref="MiniaturLader.Dekodiere"/> — sie war
        /// hier und im Konverter Zeile für Zeile dieselbe.
        /// </summary>
        private static ImageSource? LadeThumb(string pfad) => MiniaturLader.Dekodiere(pfad);

        private bool CanExecuteUebersicht() => AktuellerOrdnerIndiziert && !SerieSucheLaeuft;

        /// <summary>
        /// Begriffsübersicht: je CLIP-Begriff des Ordners eine Kachel mit Beispielbild und
        /// Häufigkeit, die häufigsten zuerst. Ein Klick auf eine Kachel sucht alle Bilder
        /// mit diesem Begriff (<see cref="CommandExecuteTrefferGewählt"/>) — erst sehen,
        /// was es gibt, dann zugreifen.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteUebersicht), IncludeCancelCommand = true)]
        private async Task CommandExecuteUebersicht(CancellationToken token)
        {
            string? pfad = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(pfad))
            {
                return;
            }

            // Geladener Ordner, nicht der des gewählten Bildes — dieselbe Regel wie bei
            // Dubletten und Schema-ähnlich, Begründung bei CanExecuteOrdnerEineEbeneHoch.
            string? ordner = GeladenerOrdner() ?? Path.GetDirectoryName(pfad);
            if (string.IsNullOrEmpty(ordner))
            {
                return;
            }

            await BrichAndereSuchenAbAsync(TrefferHerkunft.Übersicht);
            SucheStatus = "Begriffe des Ordners werden gezählt …";
            SerieFortschritt = 0;
            SerieIndeterminate = true;
            SerieSucheLaeuft = true;

            try
            {
                // Indexdatei und Beispielbilder kommen von der Platte — nicht im UI-Faden.
                string cache = Path.Combine(ordner, BildAnalyseService.CacheDateiName);
                var zählung = await Task.Run(() => ZähleBegriffe(cache), token);

                if (zählung is null)
                {
                    SucheStatus = "Kein Index vorhanden – erst den Ordner indexieren.";
                    return;
                }

                var (begriffe, bilder) = zählung.Value;
                if (bilder == 0)
                {
                    SucheStatus = "Index ist leer.";
                    return;
                }

                ErgebnisseSindSchemaAehnlich = false;   // Übersicht: nicht der Schema-Slider
                LeereTrefferCache(TrefferHerkunft.Übersicht);
                SuchErgebnisse.Clear();
                _letzteFrage = "";
                SerieIndeterminate = false;

                for (int i = 0; i < begriffe.Count; i++)
                {
                    token.ThrowIfCancellationRequested();

                    var (begriff, anzahl, beispiel) = begriffe[i];
                    var thumb = await Task.Run(() => LadeThumb(beispiel), token);

                    SuchErgebnisse.Add(new SuchErgebnis
                    {
                        Path = beispiel,
                        DateiName = BegriffeAufDeutsch ? BegriffUebersetzer.ZuDeutsch(begriff) : begriff,
                        ProzentText = $"{anzahl}×",
                        Thumb = thumb,
                        Begriff = begriff
                    });

                    SerieFortschritt = (int)((i + 1) * 100.0 / begriffe.Count);
                }

                SucheStatus = $"Übersicht: {begriffe.Count} Begriffe in {bilder} Bildern – "
                    + "eine Kachel zeigt alle Bilder mit ihrem Begriff.";
            }
            catch (OperationCanceledException)
            {
                SucheStatus = "Übersicht abgebrochen.";
            }
            finally
            {
                SerieSucheLaeuft = false;
                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            }
        }

        /// <summary>
        /// Zählt die Begriffe der Indexdatei und merkt je Begriff ein Beispielbild.
        /// <c>null</c>, wenn es die Datei nicht gibt.
        /// </summary>
        private static (System.Collections.Generic.List<(string Begriff, int Anzahl, string Beispiel)> Begriffe, int Bilder)?
            ZähleBegriffe(string cache)
        {
            if (!File.Exists(cache))
            {
                return null;
            }

            var index = new ImageMatching.Core.ImageIndex(new ImageMatching.Cnn.CnnDescriptor());
            index.Load(cache, nurAusDiesemOrdner: true);

            var stats = new System.Collections.Generic.Dictionary<string, (int Anzahl, string Beispiel)>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in index.Entries)
            {
                foreach (string concept in entry.Concepts)
                {
                    stats[concept] = stats.TryGetValue(concept, out var bisher)
                        ? (bisher.Anzahl + 1, bisher.Beispiel)
                        : (1, entry.Path);
                }
            }

            var begriffe = stats
                .OrderByDescending(kv => kv.Value.Anzahl)
                .Select(kv => (kv.Key, kv.Value.Anzahl, kv.Value.Beispiel))
                .ToList();

            return (begriffe, index.Count);
        }

        /// <summary>
        /// Klick auf eine Trefferkachel. Eine Kachel der Begriffsübersicht steht für alle
        /// Bilder mit ihrem Begriff und startet die Begriffsuche; jede andere öffnet ihr Bild.
        /// </summary>
        [RelayCommand]
        private void CommandExecuteTrefferGewählt(SuchErgebnis? treffer)
        {
            if (treffer is null)
            {
                return;
            }

            if (treffer.IstBegriff)
            {
                // Erst wenn die Übersicht fertig ist: Sonst schrieben beide Läufe zugleich
                // in die Trefferliste.
                var kachel = new ErkannterBegriff(treffer.Begriff!, treffer.DateiName, Score: null, BildPfad: null);
                if (!CommandExecuteUebersichtCommand.IsRunning
                    && CommandExecuteBegriffSucheCommand.CanExecute(kachel))
                {
                    CommandExecuteBegriffSucheCommand.Execute(kachel);
                }

                return;
            }

            // Ein asynchroner Befehl nimmt keinen zweiten Aufruf an, solange der erste läuft.
            // Ohne Meldung sähe das aus, als reagiere die Anwendung nicht mehr.
            if (CommandExecuteTrefferOeffnenCommand.IsRunning)
            {
                SucheStatus = $"Der vorige Klick ist noch nicht fertig ({_trefferOeffnenSchritt}) – dieser Klick wurde nicht ausgeführt.";
                return;
            }

            if (CommandExecuteTrefferOeffnenCommand.CanExecute(treffer.Path))
            {
                CommandExecuteTrefferOeffnenCommand.Execute(treffer.Path);
            }
        }

        /// <summary>Was der laufende Trefferklick gerade tut — für die Meldung, wenn ein weiterer Klick warten muss.</summary>
        private string _trefferOeffnenSchritt = string.Empty;

        /// <summary>
        /// Blendet der Dateinamen-Filter (TXB_DateinameFiltern) das Bild aus, wird er
        /// aufgehoben, und die Statuszeile sagt es. Die Treffer werden in der ungefilterten
        /// Sammlung gesucht, die drei Bilderlisten zeigen aber die gefilterte Ansicht: Ein
        /// ausgefiltertes Bild können sie nicht auswählen und schreiben ihre alte Auswahl
        /// über die Zweiwege-Bindung zurück. Der Klick liefe dann ins Leere — Grossbild und
        /// BRD_VorschauBild blieben beim vorigen Bild, als reagiere die Anwendung nicht.
        /// </summary>
        private void HebeFilterAufFallsAusgeblendet(MeinBildchen bild)
        {
            if (string.IsNullOrEmpty(FilterText) || AufgabenView.Contains(bild))
            {
                return;
            }

            string alt = FilterText;
            FilterText = string.Empty;
            SucheStatus = $"Dateinamen-Filter „{alt}“ aufgehoben – das angeklickte Bild war ausgeblendet.";
        }

        private bool CanExecuteDubletten()
        {
            return SelectedBildchen != null
                && !string.IsNullOrEmpty(SelectedBildchen.BName)
                && AktuellerOrdnerIndiziert   // vergleicht die Embeddings aus dem Index
                && !SerieSucheLaeuft;
        }

        [RelayCommand(CanExecute = nameof(CanExecuteDubletten), IncludeCancelCommand = true)]
        private async Task CommandExecuteDubletten(CancellationToken token)
        {
            string? bildPfad = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(bildPfad))
            {
                return;
            }

            // Massgeblich ist der geladene Ordner, nicht der des gewählten Bildes: Steht
            // die Auswahl auf einem verschobenen — roten — Eintrag, zeigt dessen Pfad nach
            // kein_Fav, wo keine Indexdatei liegt. Genau so nimmt man aber ein bereits
            // weggelegtes Bild als Anfrage, um seine übersehenen Geschwister zu finden.
            // Ausführliche Begründung bei CanExecuteOrdnerEineEbeneHoch.
            string? ordner = GeladenerOrdner() ?? Path.GetDirectoryName(bildPfad);
            if (string.IsNullOrEmpty(ordner))
            {
                return;
            }

            string cache = Path.Combine(ordner, BildAnalyseService.CacheDateiName);
            if (!File.Exists(cache))
            {
                SucheStatus = "Kein Index vorhanden – erst den Ordner indexieren.";
                return;
            }

            await BrichAndereSuchenAbAsync(TrefferHerkunft.Dubletten);
            SuchErgebnisse.Clear();
            LeereTrefferCache(TrefferHerkunft.Dubletten);
            CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            ErgebnisseSindSchemaAehnlich = false;   // andere Suche → Schema-Slider ausblenden
            SucheStatus = "Suche Dubletten im Ordner…";
            SerieFortschritt = 0;
            SerieIndeterminate = false;   // echter %-Balken mit Restzeit
            SerieSucheLaeuft = true;

            // Fortschritt + Restzeit aus dem Hintergrund-Thread per Dispatcher sicher
            // in die Statuszeile umleiten (wie bei der erweiterten Seriensuche).
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            var fortschritt = new Progress<(int Prozent, int RestSekunden)>(p =>
            {
                dispatcher.Invoke(() =>
                {
                    SerieFortschritt = p.Prozent;
                    SucheStatus = p.RestSekunden > 0
                        ? $"Suche Dubletten… {p.Prozent} % – noch ~{p.RestSekunden} s"
                        : $"Suche Dubletten… {p.Prozent} %";
                });
            });

            try
            {
                await StelleClipBereitAsync();

                var gruppen = await _bildAnalyse.FindeDublettenAsync(ordner, fortschritt, token);

                // Dieselben Karteileichen wie bei der erweiterten Serie. Bleibt von einer
                // Gruppe nur ein Bild übrig, ist es keine Dublette mehr und fliegt raus.
                gruppen = gruppen
                    .Select(NurVorhandene)
                    .Where(g => g.Count > 1)
                    .ToList();

                if (gruppen.Count == 0)
                {
                    SucheStatus = "Keine Dubletten gefunden – alle Bilder im Ordner sind verschieden.";
                    return;
                }

                _letzteFrage = "Dubletten";
                int anzahlBilder = await ZeigeDublettenAsync(gruppen, token);

                SucheStatus = $"{anzahlBilder} Dubletten in {gruppen.Count} Gruppen (≥ 98 % Ähnlichkeit).";
                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            }
            catch (OperationCanceledException)
            {
                SucheStatus = "Dublettensuche abgebrochen.";
            }
            catch (Exception ex)
            {
                SucheStatus = "Fehler bei Dublettensuche: " + ex.Message;
            }
            finally { SerieSucheLaeuft = false; }
        }

        /// <summary>
        /// Zeigt die Dubletten-Gruppen als flache Trefferliste: Gruppen nacheinander,
        /// je Bild „Gr. N · xx %". Thumbnails werden einzeln geladen (Fortschritt +
        /// Restzeit in der Statuszeile). Rückgabe: Anzahl angezeigter Bilder.
        /// </summary>
        private async Task<int> ZeigeDublettenAsync(
            System.Collections.Generic.IReadOnlyList<System.Collections.Generic.IReadOnlyList<(string Path, float Score)>> gruppen,
            CancellationToken token)
        {
            ErgebnisseSindSchemaAehnlich = false;   // Dublettentreffer: nicht der Schema-Slider
            SerieIndeterminate = false;   // ab jetzt echter Prozent-Fortschritt
            SerieFortschritt = 0;

            int gesamt = gruppen.Sum(g => g.Count);
            int fertig = 0;
            var uhr = System.Diagnostics.Stopwatch.StartNew();

            for (int g = 0; g < gruppen.Count; g++)
            {
                foreach (var t in gruppen[g])
                {
                    token.ThrowIfCancellationRequested();
                    var thumb = await Task.Run(() => LadeThumb(t.Path), token);

                    var erg = new SuchErgebnis
                    {
                        Path = t.Path,
                        DateiName = Path.GetFileName(t.Path),
                        ProzentText = $"Gr. {g + 1} · {t.Score * 100f:F0} %",
                        Thumb = thumb
                    };
                    _alleSuchTreffer.Add((erg, t.Score));
                    SuchErgebnisse.Add(erg);

                    fertig++;
                    SerieFortschritt = (int)(fertig * 100.0 / gesamt);
                    double proSek = fertig / Math.Max(uhr.Elapsed.TotalSeconds, 0.001);
                    int restSek = (int)Math.Ceiling((gesamt - fertig) / Math.Max(proSek, 0.001));
                    string restText = FormatiereRestzeit(restSek);
                    SucheStatus = restText.Length > 0
                        ? $"Lade Vorschaubilder… {fertig}/{gesamt} – noch ~{restText}"
                        : $"Lade Vorschaubilder… {fertig}/{gesamt}";
                }
            }
            return gesamt;
        }

        [RelayCommand]
        private void CommandExecuteQueryBild()
        {
            // TODO: Query-Bild wählen und ähnliche suchen
        }

        /// <summary>
        /// Schwelle der „Schema-ähnlich"-Suche (Bild-als-Anfrage) in Prozent, per
        /// Slider unter „Einstellungen" einstellbar. Bild→Bild-CLIP-Ähnlichkeit liegt
        /// hoch: Varianten desselben Motivs ~60–95 %, Fremdbilder darunter. Am Test
        /// eingemessen: echte Varianten bis ~75 %, darum Standard 74 % (knapp darunter,
        /// damit das bei „75 %" gerundete Grenzbild sicher drin bleibt).
        /// </summary>
        [ObservableProperty]
        public partial double SchemaAehnlichkeitProzent { get; set; } = SchemaAehnlichkeitStandard;

        /// <summary>Standardwert der Schema-Ähnlichkeit in Prozent (Reset-Button).</summary>
        public const double SchemaAehnlichkeitStandard = 74;

        /// <summary>Setzt die Schema-Ähnlichkeit auf den Standardwert zurück.</summary>
        [RelayCommand]
        private void CommandExecuteSchemaSchwelleZuruecksetzen() => SchemaAehnlichkeitProzent = AktuellerSchemaStandard;

        /// <summary>
        /// Schwelle von „Ähnliche Form" in Prozent, eigener Regler in BRD_FormSchwelle —
        /// unabhängig von <see cref="SchemaAehnlichkeitProzent"/>. Zeigt das gewählte Bild
        /// eine Person, ist es die Haltungs-Ähnlichkeit, sonst die Form-Ähnlichkeit ohne
        /// Farbe (roher Kosinus wie bei Schema-ähnlich).
        /// </summary>
        [ObservableProperty]
        public partial double FormAehnlichkeitProzent { get; set; } = FormAehnlichkeitStandard;

        /// <summary>
        /// Standardwert für „Ähnliche Form". Vom Schema-Standard übernommen, an Haltungen noch
        /// nicht eingemessen.
        /// </summary>
        public const double FormAehnlichkeitStandard = 74;

        /// <summary>Setzt die Schwelle von „Ähnliche Form“ auf den Standardwert zurück.</summary>
        [RelayCommand]
        private void CommandExecuteFormSchwelleZuruecksetzen() => FormAehnlichkeitProzent = FormAehnlichkeitStandard;

        // Form-Regler bewegt → nur Treffer von „Ähnliche Form“ neu filtern.
        partial void OnFormAehnlichkeitProzentChanged(double value)
        {
            if (_alleSuchTreffer.Count > 0 && ErgebnisseSindFormAehnlich)
                RenderSchemaAehnlich();
        }

        /// <summary>
        /// Gewicht des Rumpfs (Neigung und Blickrichtung) beim Haltungsvergleich von
        /// „Ähnliche Form", in Prozent des Grundgewichts. Regler SLD_FormGewichtRumpf.
        /// </summary>
        [ObservableProperty]
        public partial double FormGewichtRumpfProzent { get; set; } = FormGewichtStandard;

        /// <summary>Gewicht von Ober- und Unterarmen, in Prozent. Regler SLD_FormGewichtArme.</summary>
        [ObservableProperty]
        public partial double FormGewichtArmeProzent { get; set; } = FormGewichtArmeStandard;

        /// <summary>Gewicht von Ober- und Unterschenkeln, in Prozent. Regler SLD_FormGewichtBeine.</summary>
        [ObservableProperty]
        public partial double FormGewichtBeineProzent { get; set; } = FormGewichtBeineStandard;

        /// <summary>
        /// Wie stark zählt, dass die Figur an derselben Stelle des Bildes steht, in Prozent;
        /// 0 = gar nicht (Standard). Findet Vorlagenserien: derselbe Körper, ein anderer
        /// Kopf darauf. Regler SLD_FormGewichtBildstelle.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormWeitereReglerText), nameof(FormWeitereReglerVeraendert))]
        public partial double FormGewichtBildstelleProzent { get; set; }

        /// <summary>
        /// Wie stark zählt, dass die Figur von derselben Seite gesehen wird (Kopf links,
        /// Beine rechts — oder umgekehrt) statt als Spiegelbild, in Prozent; 0 = egal
        /// (Standard). Regler SLD_FormGewichtPerspektive.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormWeitereReglerText), nameof(FormWeitereReglerVeraendert))]
        public partial double FormGewichtPerspektiveProzent { get; set; }

        /// <summary>
        /// Wie stark zählt, dass die Figur aus demselben Winkel aufgenommen ist (von oben,
        /// gerade, von unten), in Prozent des Grundgewichts; 0 = egal. Regler
        /// SLD_FormGewichtWinkel.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormWeitereReglerText), nameof(FormWeitereReglerVeraendert))]
        public partial double FormGewichtWinkelProzent { get; set; } = FormGewichtStandard;

        /// <summary>
        /// Wie stark die Schema-Ähnlichkeit (Szene, Licht, Bildaufbau) in die
        /// Reihenfolge von „Ähnliche Form“ eingeht, in Prozent; 0 = nur die Haltung (Standard). Bringt
        /// Nachbarbilder derselben Szene zusammen. Regler SLD_FormGewichtSchema.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormWeitereReglerText), nameof(FormWeitereReglerVeraendert))]
        public partial double FormGewichtSchemaProzent { get; set; }

        /// <summary>Grundgewicht der drei Haltungsregler: 100 % = Vergleich wie ohne Regler. Standard für den Rumpf.</summary>
        public const double FormGewichtStandard = 100;

        /// <summary>
        /// Standard für die Arme: wenig, damit eine Figur gleiche Haltungen auch mit anderer
        /// Armlage findet.
        /// </summary>
        public const double FormGewichtArmeStandard = 20;

        /// <summary>Standard für die Beine: fast doppelt, die Beinstellung trennt die Haltungen am besten.</summary>
        public const double FormGewichtBeineStandard = 180;

        /// <summary>
        /// True, wenn die angezeigten Treffer von „Ähnliche Form“ nach Haltung geordnet sind — nur
        /// dann wirken die Gewichtsregler. Sonst sind sie gesperrt.
        /// </summary>
        [ObservableProperty]
        public partial bool FormNachHaltung { get; set; }

        /// <summary>
        /// Die Figur aus dem gewählten Bild, mit der „Ähnliche Form“ sucht, bei mehreren die
        /// Hauptfigur — für die Strichfigur neben den Gewichtsreglern (FIG_FormGewichte). Steht, sobald die Suche
        /// sie bestimmt hat, also schon während der Suche. Null ohne Haltung im Bild; dann
        /// zeichnet sie eine sitzende Figur. Gemeldet wird von Hand, wo <see cref="_formFrage"/>
        /// sich ändert.
        /// </summary>
        public Haltung? FormVergleichsfigur => _formFrage;

        /// <summary>
        /// True, wenn die selten gebrauchten Regler zu sehen sind (GRD_FormWeitereRegler):
        /// Perspektive, Aufnahmewinkel, Bildstelle, Gesamtbild.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(FormWeitereReglerText))]
        public partial bool IsFormWeitereReglerOffen { get; set; } = Einstellungen.FormWeitereReglerOffen;

        partial void OnIsFormWeitereReglerOffenChanged(bool value) => Einstellungen.FormWeitereReglerOffen = value;

        [RelayCommand]
        private void CommandExecuteFormWeitereReglerToggle() => IsFormWeitereReglerOffen = !IsFormWeitereReglerOffen;

        /// <summary>True, wenn einer der selten gebrauchten Regler nicht auf seinem Standard steht.</summary>
        public bool FormWeitereReglerVeraendert
            => FormGewichtPerspektiveProzent > 0 || FormGewichtWinkelProzent != FormGewichtStandard
            || FormGewichtBildstelleProzent > 0 || FormGewichtSchemaProzent > 0;

        /// <summary>
        /// Beschriftung der Klappzeile. Zugeklappt nennt sie die Regler beim Namen, sonst
        /// fände sie niemand; ist einer verstellt, stehen dort nur die verstellten mit ihrem
        /// Wert, damit ein zugeklappter Regler nicht unbemerkt mitzählt.
        /// </summary>
        public string FormWeitereReglerText
        {
            get
            {
                if (IsFormWeitereReglerOffen)
                {
                    return "Weitere Regler";
                }

                if (!FormWeitereReglerVeraendert)
                {
                    return "Perspektive, Winkel, Bildstelle, Gesamtbild";
                }

                var teile = new System.Collections.Generic.List<string>();
                if (FormGewichtPerspektiveProzent > 0)
                {
                    teile.Add($"Perspektive {FormGewichtPerspektiveProzent:F0} %");
                }

                if (FormGewichtWinkelProzent != FormGewichtStandard)
                {
                    teile.Add($"Winkel {FormGewichtWinkelProzent:F0} %");
                }

                if (FormGewichtBildstelleProzent > 0)
                {
                    teile.Add($"Bildstelle {FormGewichtBildstelleProzent:F0} %");
                }

                if (FormGewichtSchemaProzent > 0)
                {
                    teile.Add($"Gesamtbild {FormGewichtSchemaProzent:F0} %");
                }

                return string.Join(", ", teile);
            }
        }

        /// <summary>Setzt Rumpf, Arme, Beine und Aufnahmewinkel auf ihre Standardwerte zurück, Perspektive, Bildstelle und Schema auf 0.</summary>
        [RelayCommand]
        private void CommandExecuteFormGewichteZuruecksetzen()
        {
            FormGewichtRumpfProzent = FormGewichtStandard;
            FormGewichtArmeProzent = FormGewichtArmeStandard;
            FormGewichtBeineProzent = FormGewichtBeineStandard;
            FormGewichtPerspektiveProzent = 0;
            FormGewichtWinkelProzent = FormGewichtStandard;
            FormGewichtBildstelleProzent = 0;
            FormGewichtSchemaProzent = 0;
        }

        partial void OnFormGewichtSchemaProzentChanged(double value)
        {
            if (value > 0 && _formSchemaWerte is null && FormNachHaltung && !SerieSucheLaeuft)
                _ = LadeFormSchemaNachAsync();
            else
                FormGewichteGeaendert();
        }

        partial void OnFormGewichtRumpfProzentChanged(double value) => FormGewichteGeaendert();
        partial void OnFormGewichtArmeProzentChanged(double value) => FormGewichteGeaendert();
        partial void OnFormGewichtBeineProzentChanged(double value) => FormGewichteGeaendert();
        partial void OnFormGewichtBildstelleProzentChanged(double value) => FormGewichteGeaendert();
        partial void OnFormGewichtPerspektiveProzentChanged(double value) => FormGewichteGeaendert();
        partial void OnFormGewichtWinkelProzentChanged(double value) => FormGewichteGeaendert();

        private HaltungsGewichte AktuelleHaltungsGewichte => new(
            (float)(FormGewichtRumpfProzent / 100.0),
            (float)(FormGewichtArmeProzent / 100.0),
            (float)(FormGewichtBeineProzent / 100.0),
            (float)(FormGewichtBildstelleProzent / 100.0),
            (float)(FormGewichtPerspektiveProzent / 100.0),
            (float)(FormGewichtWinkelProzent / 100.0));

        // Während „Ähnliche Form“ noch lädt, nicht dazwischenfunken: Der Befehl bewertet am Ende
        // ohnehin mit den dann eingestellten Gewichten neu.
        private void FormGewichteGeaendert()
        {
            if (!SerieSucheLaeuft)
            {
                BewerteFormNeu();
            }
        }

        /// <summary>
        /// Bewertet den geladenen Treffersatz von „Ähnliche Form“ mit den aktuellen Gewichten neu,
        /// sortiert ihn um und zeigt ihn nach der Schwelle an. Die Körperpunkte liegen
        /// schon vor (<see cref="_formHaltungen"/>) — kein Netz, keine Miniatur wird
        /// neu geladen.
        /// </summary>
        private void BewerteFormNeu()
        {
            if (!FormNachHaltung || _formFrage is null || _formHaltungen is null || _alleSuchTreffer.Count == 0)
            {
                return;
            }

            var gewichte = AktuelleHaltungsGewichte;
            float schema = (float)(FormGewichtSchemaProzent / 100.0);
            var neu = _alleSuchTreffer
                .Select(t =>
                {
                    // Nur wenn alle Regler auf 0 stehen und der Kopf fehlt, bleibt nichts
                    // zu vergleichen — dann ans Ende statt herausfallen.
                    float score = BewerteFormKandidat(t.Erg.Path, gewichte, schema) ?? 0f;
                    var erg = new SuchErgebnis
                    {
                        Path = t.Erg.Path,
                        DateiName = t.Erg.DateiName,
                        ProzentText = $"{score * 100f:F0} %",
                        Thumb = t.Erg.Thumb
                    };
                    return (Erg: erg, Score: score);
                })
                .OrderByDescending(t => t.Score)   // stabil: Gleichstand behält die Reihenfolge
                                                   // ErgaenzeFormTrefferAsync kann mehr hineingelegt haben
                .Where((t, i) => i < FormHoechstzahl || _formEigene?.Contains(t.Erg.Path) == true)
                .ToList();

            _alleSuchTreffer.Clear();
            _alleSuchTreffer.AddRange(neu);
            RenderSchemaAehnlich();
        }

        /// <summary>
        /// Haltungs-Ähnlichkeit eines Kandidaten zu allen Figuren der Frage
        /// (<see cref="Haltung.Aehnlichkeit(System.Collections.Generic.IReadOnlyList{Haltung}, System.Collections.Generic.IReadOnlyList{Haltung}, HaltungsGewichte)"/>);
        /// das Anfragebild selbst hat 1. Null, wenn sich keine Haltung vergleichen lässt.
        ///
        /// Mit <paramref name="schema"/> über 0 fliesst die Schema-Ähnlichkeit ein
        /// (<see cref="_formSchemaWerte"/>): Nachbarbilder derselben Szene rücken
        /// zusammen. Ein Bild ohne Schema-Wert behält die reine Haltungs-Ähnlichkeit.
        /// </summary>
        private float? BewerteFormKandidat(string pfad, HaltungsGewichte gewichte, float schema)
        {
            if (string.Equals(pfad, _formFragePfad, StringComparison.OrdinalIgnoreCase))
            {
                return 1f;
            }

            float? beste = _formFragen is not null
                && _formHaltungen is not null
                && _formHaltungen.TryGetValue(pfad, out var personen)
                    ? Haltung.Aehnlichkeit(_formFragen, personen, gewichte)
                    : null;

            if (beste is float haltung && schema > 0 && _formSchemaWerte is { } werte
                && (werte.NachPfad.TryGetValue(pfad, out float wert)
                    || werte.NachName.TryGetValue(Path.GetFileName(pfad), out wert)))
            {
                float anteil = AnteilFormSchema * schema;
                return (haltung + anteil * wert) / (1 + anteil) - LiegtAbzug(pfad);
            }

            return beste - LiegtAbzug(pfad);
        }

        /// <summary>
        /// Abzug für ein Bild, auf dem jemand liegt, während die Figur der Anfrage steht, und
        /// umgekehrt. 0, solange die Werte nicht gelesen sind (<see cref="OrdneLiegendeEinAsync"/>).
        ///
        /// Umgekehrt nur, wenn die Anfrage deutlich liegt: Der Wert streut bei stehenden und
        /// sitzenden Figuren weit ins Minus, ein grösserer Abstand dorthin sagt nichts.
        /// </summary>
        private float LiegtAbzug(string pfad)
        {
            if (_formLiegtWerte is not { } werte || _formFragePfad is not { } frage
                || !werte.TryGetValue(frage, out float a) || !werte.TryGetValue(pfad, out float b))
            {
                return 0f;
            }

            float abstand = a >= LiegtDeutlichAb ? Math.Abs(b - a) : b - a;
            return LiegtHoechstabzug * Math.Clamp((abstand - LiegtGleichBis) / (LiegtVerschiedenAb - LiegtGleichBis), 0f, 1f);
        }

        /// <summary>Ab diesem Wert (<see cref="BildAnalyseService.LiegtWerteAsync"/>) liegt die Figur der Anfrage deutlich.</summary>
        private const float LiegtDeutlichAb = 0.03f;

        /// <summary>Bis zu diesem Abstand zur Anfrage kein Abzug, ab <see cref="LiegtVerschiedenAb"/> der volle.</summary>
        private const float LiegtGleichBis = 0.01f, LiegtVerschiedenAb = 0.05f;

        /// <summary>
        /// Voller Abzug. Die vordersten Treffer liegen meist nur 0,02–0,04 auseinander; das
        /// genügt, um ein Bild dahinter einzuordnen, ohne es aus der Liste zu nehmen.
        /// </summary>
        private const float LiegtHoechstabzug = 0.06f;

        /// <summary>Die Schwelle, die für die angezeigten Treffer gilt: „Ähnliche Form“ oder Schema-ähnlich.</summary>
        private double AktuelleTrefferSchwelleProzent => ErgebnisseSindFormAehnlich
            ? FormAehnlichkeitProzent
            : SchemaAehnlichkeitProzent;

        /// <summary>
        /// Untergrenze des geladenen Kandidatensatzes (= Slider-Minimum). Es werden
        /// alle Bilder ab dieser Ähnlichkeit geladen, damit der Schema-Slider die
        /// Anzeige live nach unten wie oben filtern kann, ohne neu zu suchen.
        /// </summary>
        private const float SchemaKandidatenFloor = 0.5f;

        #region Embedding-Kalibrierung (Stufe 1)

        /// <summary>
        /// Rohe CLIP-Embeddings vor dem Vergleich zentrieren und die stärksten
        /// Hauptkomponenten herausprojizieren (siehe <see cref="EmbeddingKalibrierung"/>).
        /// Standard aus, damit die am rohen Kosinus eingemessenen 74 % weiter gelten —
        /// zum Vergleichen bewusst umschalten.
        /// </summary>
        [ObservableProperty]
        public partial bool SchemaKalibrierungAktiv { get; set; }

        /// <summary>
        /// Wie viele Hauptkomponenten entfernt werden. 0 = nur zentrieren.
        /// 3 ist der übliche Ausgangswert; mehr entfernt zunehmend echtes Signal.
        /// </summary>
        [ObservableProperty]
        public partial int SchemaKalibrierungKomponenten { get; set; } = 3;

        /// <summary>
        /// Standardschwelle im kalibrierten Modus. Dort liegt die mittlere Ähnlichkeit
        /// bei 50 % (Kosinus 0), echte Treffer deutlich darüber — die 74 % vom rohen
        /// Kosinus sind hier bedeutungslos.
        /// </summary>
        public const double SchemaAehnlichkeitStandardKalibriert = 80;

        /// <summary>
        /// Der zum aktuellen Modus passende Standardwert (Reset-Button). „Ähnliche Form"
        /// rechnet immer auf der rohen Skala, auch wenn die Kalibrierung angekreuzt ist.
        /// </summary>
        private double AktuellerSchemaStandard => SchemaKalibrierungAktiv && !ErgebnisseSindFormAehnlich
            ? SchemaAehnlichkeitStandardKalibriert
            : SchemaAehnlichkeitStandard;

        // Moduswechsel: Skala ändert sich, also Schwelle auf den passenden Standard
        // stellen — sonst filtert der alte Wert im neuen Modus sinnlos.
        partial void OnSchemaKalibrierungAktivChanged(bool value)
        {
            SchemaAehnlichkeitProzent = AktuellerSchemaStandard;

            if (ErgebnisseSindSchemaAehnlich)
                SucheStatus = value
                    ? "Kalibrierung ein — Suche erneut ausführen, um sie anzuwenden."
                    : "Kalibrierung aus — Suche erneut ausführen.";
        }

        #endregion

        /// <summary>
        /// True, solange die angezeigten Treffer aus der „Schema-ähnlich"-Suche
        /// stammen – dann filtert der Schema-Slider live, sonst der Mindest-Ähnl.-Slider.
        /// Steuert zugleich, ob der Schema-Slider überhaupt eingeblendet wird (erst nach der Suche).
        /// </summary>
        [ObservableProperty]
        public partial bool ErgebnisseSindSchemaAehnlich { get; set; }

        /// <summary>
        /// True, wenn der Ordner des aktuell gewählten Bildes einen CLIP-Index besitzt.
        /// Voraussetzung für „Schema-ähnlich": ohne Index kann nicht gesucht werden, der
        /// Button ist dann deaktiviert. Wird bei Bildwechsel und nach dem Indexieren neu bestimmt.
        /// </summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteSchemaAehnlichCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAehnlicheFormCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteErweiterteSerieSucheCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteDublettenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteFavSortierenCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteUebersichtCommand))]
        public partial bool AktuellerOrdnerIndiziert { get; set; }

        /// <summary>
        /// Ein Bild ist gewählt, sein Ordner hat aber keinen CLIP-Index. Dann sind
        /// Schema-ähnlich, Ähnliche Form und Erw. Serie gesperrt, und ein grauer Knopf sagt
        /// nicht, warum. Hebt BTN_IndexOrdnerErstellen hervor und blendet darunter
        /// BRD_IndexFehltHinweis ein.
        /// </summary>
        public bool OrdnerBrauchtIndex =>
            !AktuellerOrdnerIndiziert && !string.IsNullOrEmpty(_zuletztGepruefterIndexOrdner);

        /// <summary>
        /// Text für BRD_IndexFehltHinweis. Läuft gerade ein Indexlauf, ist der Index-Knopf
        /// gesperrt — dann nicht zum Klicken auffordern, sondern sagen, worauf es wartet.
        /// </summary>
        public string OrdnerBrauchtIndexText => IndexLaeuft
            ? "Dieser Ordner hat noch keinen Index – Ähnliche Bilder, Ähnliche Form und Erw. Serie brauchen ihn. Gerade läuft ein Indexlauf: Gehört der Ordner dazu, werden die Knöpfe von selbst frei."
            : "Dieser Ordner hat noch keinen Index – Ähnliche Bilder, Ähnliche Form und Erw. Serie brauchen ihn.";

        /// <summary>
        /// Ordner, dessen Indexstand zuletzt bestimmt wurde. <c>null</c> heisst „keiner" —
        /// etwa vor dem ersten Bild oder nachdem der Ordner verschwunden ist.
        /// </summary>
        private string? _zuletztGepruefterIndexOrdner;

        /// <summary>
        /// Läuft bei jedem Bildwechsel: bestimmt den Indexstand des Ordners und zieht die
        /// bildbezogenen Anzeigen nach.
        ///
        /// Der Ordnerteil läuft nur bei einem Ordnerwechsel. Er kostet einen Gang ans
        /// Dateisystem, und der Aufruf hängt am Setter von <c>SelectedBildchen</c> — auf
        /// einem Netzlaufwerk wäre das eine Umlaufzeit je Pfeiltastendruck, für eine
        /// Antwort, die sich innerhalb eines Ordners nicht ändert. Dass die Indexdatei
        /// währenddessen auftaucht oder von Hand gelöscht wird, deckt
        /// <c>_indexWaechter</c> über <c>BeiIndexDateiAenderung</c> ab.
        ///
        /// Die Abkürzung gilt nur, solange dieser Wächter wirklich läuft. Netzlaufwerke
        /// und manche Wechseldatenträger lassen keine Überwachung zu; dort bleibt es bei
        /// der Prüfung zu jedem Bild, sonst fiele eine gelöschte Indexdatei überhaupt
        /// nicht mehr auf.
        ///
        /// Ein Ordnerwechsel ist keine Seltenheit: In einer Trefferliste stehen Bilder
        /// aus vielen Ordnern nebeneinander. Dort greift die Abkürzung nur, solange
        /// aufeinanderfolgende Treffer aus demselben Ordner stammen.
        /// </summary>
        /// <param name="erzwingen">
        /// True = den Ordnerteil auch bei gleichem Ordner ausführen. Nötig, wenn sich der
        /// Indexstand geändert hat, ohne dass das Bild gewechselt hat: direkt nach dem
        /// Indexieren und wenn der Wächter anschlägt.
        /// </param>
        private void PruefeAktuellerOrdnerIndiziert(bool erzwingen = false)
        {
            string? pfad = SelectedBildchen?.BName;
            string? ordner = string.IsNullOrEmpty(pfad) ? null : Path.GetDirectoryName(pfad);

            if (erzwingen
                || !_indexWaechter.IstAktiv
                || !string.Equals(ordner, _zuletztGepruefterIndexOrdner, StringComparison.OrdinalIgnoreCase))
            {
                _zuletztGepruefterIndexOrdner = ordner;

                AktuellerOrdnerIndiziert = !string.IsNullOrEmpty(ordner)
                    && File.Exists(Path.Combine(ordner, BildAnalyseService.CacheDateiName));

                // Eigens melden: Wechselt nur der Ordner (beide ohne Index), ändert sich
                // AktuellerOrdnerIndiziert nicht, der Hinweis gehört aber neu bestimmt.
                OnPropertyChanged(nameof(OrdnerBrauchtIndex));
                OnPropertyChanged(nameof(OrdnerBrauchtIndexText));

                // Gleich nachtragen, falls der Ordner noch nicht im Verzeichnis steht. So
                // füllt sich die Liste auch mit Ordnern, die vor dieser Funktion indexiert
                // wurden — es genügt, sie einmal zu öffnen.
                if (AktuellerOrdnerIndiziert)
                {
                    MerkeOrdnerFallsIndiziert(ordner);
                }

                // Diesen Ordner überwachen: Wird die Indexdatei von Hand gelöscht, merkt es
                // die Anwendung sonst erst beim nächsten Bildwechsel — und „Schema-ähnlich"
                // liefe bis dahin ins Leere.
                UeberwacheIndexDatei(ordner);
            }

            // Befund zum jetzt gewählten Bild in der Wasserzeichen-Karte nachziehen.
            // Diese Methode läuft bei jedem Bildwechsel, ist also der passende Ort.
            AktualisiereWasserzeichenBefundAnzeige();

            // Ebenso die Marke „fertig sortiert" und den Stand des gemeinsamen Profils.
            AktualisiereFavProfilAnzeige();

            // Und das Skelett, falls „Haltung zeigen" eingeschaltet ist — sonst stünde
            // das des vorigen Bildes da.
            if (HaltungZeigenAktiv)
            {
                _ = AktualisiereHaltungsBildAsync();
            }
        }

        // Schema-Slider bewegt → Kandidaten neu filtern (nur bei aktiven Schema-Treffern).
        //
        // Die FS-Sortierung benutzt denselben Regler, aber einen eigenen Renderer: Dort
        // ist die Zahl kein Ähnlichkeitsmass, sondern der Rang im Ordner, und die
        // Statuszeile muss etwas anderes sagen.
        partial void OnSchemaAehnlichkeitProzentChanged(double value)
        {
            if (_alleSuchTreffer.Count == 0)
                return;

            if (ErgebnisseSindFavSortierung)
                RenderFavSortierung();
            else if (ErgebnisseSindSchemaAehnlich && !ErgebnisseSindFormAehnlich)
                RenderSchemaAehnlich();
        }

        private bool CanExecuteSchemaAehnlich()
        {
            return SelectedBildchen != null
                && !string.IsNullOrEmpty(SelectedBildchen.BName)
                && AktuellerOrdnerIndiziert
                && !SerieSucheLaeuft;
        }


        /// <summary>
        /// „Schema-ähnlich": nimmt das gewählte Bild als Anfrage und findet über die
        /// gespeicherten CLIP-Embeddings die visuell ähnlichsten Bilder im selben
        /// Ordner (ähnlicher Bildaufbau / dasselbe Motiv). Löst die alte, grobe
        /// Perceptual-Hash-Suche („ungefähr gleiches Bild") sauberer ab. Die Treffer
        /// landen im Ergebnispanel; per „In Liste übernehmen" wird die Navigations-
        /// liste auf genau diese Bilder eingedampft.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteSchemaAehnlich), IncludeCancelCommand = true)]
        private async Task CommandExecuteSchemaAehnlich(CancellationToken token)
        {
            string? bildPfad = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(bildPfad))
            {
                return;
            }

            // Massgeblich ist der geladene Ordner, nicht der des gewählten Bildes: Steht
            // die Auswahl auf einem verschobenen — roten — Eintrag, zeigt dessen Pfad nach
            // kein_Fav, wo keine Indexdatei liegt. Genau so nimmt man aber ein bereits
            // weggelegtes Bild als Anfrage, um seine übersehenen Geschwister zu finden.
            // Ausführliche Begründung bei CanExecuteOrdnerEineEbeneHoch.
            string? ordner = GeladenerOrdner() ?? Path.GetDirectoryName(bildPfad);
            if (string.IsNullOrEmpty(ordner))
            {
                return;
            }

            string cache = Path.Combine(ordner, BildAnalyseService.CacheDateiName);
            if (!File.Exists(cache))
            {
                SucheStatus = "Kein Index vorhanden – erst den Ordner indexieren.";
                return;
            }

            await BrichAndereSuchenAbAsync(TrefferHerkunft.Schema);
            SuchErgebnisse.Clear();
            LeereTrefferCache(TrefferHerkunft.Schema);
            _suchFrageBild = bildPfad;
            CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            SchliesseIndexOrdnerKarte();   // Verwaltung schliessen, Ergebnisse übernehmen den Platz
            SucheStatus = $"Suche ähnliche Bilder zu '{Path.GetFileName(bildPfad)}'…";
            SerieFortschritt = 0;
            SerieIndeterminate = true;   // Marquee: Ähnlichkeitsberechnung läuft
            SerieSucheLaeuft = true;

            // Zeitmessung wie in der Drop-Strecke, aus demselben Grund: Ein Stocken des
            // Marquee-Balkens sagt nur, dass der UI-Faden hing, nicht wo. Beim ersten
            // Lauf nach dem Start sind die Verzeichniseinträge der Platte noch kalt, beim
            // zweiten nicht — der Unterschied steht damit schwarz auf weiss da.
            // Debug.WriteLine trägt [Conditional("DEBUG")]; im Release bleibt nur die
            // Stoppuhr übrig.
            var schemaUhr = Stopwatch.StartNew();
            long schemaMarke = 0;

            void SchemaTakt(string abschnitt)
            {
                long jetzt = schemaUhr.ElapsedMilliseconds;
                Debug.WriteLine($"[Schema] {abschnitt}: {jetzt - schemaMarke} ms");
                schemaMarke = jetzt;
            }

            try
            {
                await StelleClipBereitAsync();
                SchemaTakt("CLIP bereitstellen");

                // Bild als Anfrage: alle Bilder im Ordner nach Ähnlichkeit sortiert,
                // ab dem Slider-Minimum (breiter Kandidatensatz). Das Bild selbst ist
                // mit 100 % dabei. Angezeigt wird dann per Slider gefiltert.
                // Verschwundene Ordner erst hier aussortieren, nicht schon in
                // ErmittleSuchOrdner: Dort hinge die Prüfung an vier Beschriftungen im
                // UI-Faden. Für die Anzeige genügt der letzte bekannte Stand, für die
                // Suche nicht — an dieser Zahl hängt, ob der Einzelordner-Weg samt
                // Kalibrierung läuft oder der ordnerübergreifende, der auch Treffer
                // ausserhalb der geladenen Liste zulässt.
                //
                // Das Ermitteln selbst bleibt im UI-Faden — es liest die Auswahl und den
                // Droppfad, und die gehören ihm. Es kostet nichts mehr an der Platte.
                var bekannteOrdner = ErmittleSuchOrdner();
                var suchOrdner = await Task.Run(() => NurOrdnerMitIndex(bekannteOrdner), token);

                bool ueberMehrere = suchOrdner.Count > 1;

                SchemaTakt($"Suchordner ermitteln ({suchOrdner.Count})");

                System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer;

                if (ueberMehrere)
                {
                    var ordnerFortschritt = new Progress<(int Fertig, int Gesamt)>(p =>
                        SucheStatus = $"Durchsuche Ordner {p.Fertig}/{p.Gesamt}…");

                    treffer = await _bildAnalyse.SucheNachSerieInOrdnernAsync(
                        suchOrdner, bildPfad, topN: 200, minSim: SchemaKandidatenFloor,
                        ordnerFortschritt, token);
                }
                else
                {
                    // Einzelordner: unverändert der bisherige Weg, samt Kalibrierung.
                    treffer = await _bildAnalyse.SucheNachSerieAsync(
                        ordner, bildPfad, topN: 200, minSim: SchemaKandidatenFloor, token,
                        kalibrierKomponenten: SchemaKalibrierungAktiv ? SchemaKalibrierungKomponenten : -1);
                }

                SchemaTakt($"Ähnlichkeiten berechnen ({treffer.Count} roh)");

                treffer = await AufListeAbbildenAsync(treffer, nurAusListe: !ueberMehrere, token);

                SchemaTakt($"Auf Liste abbilden ({treffer.Count} übrig)");

                if (treffer.Count <= 1)
                {
                    ErgebnisseSindSchemaAehnlich = true;
                    SucheStatus = "Keine schema-ähnlichen Bilder gefunden.";
                    return;
                }

                _letzteFrage = "Ähnliche Bilder: " + Path.GetFileName(bildPfad);
                await LadeSchemaKandidatenAsync(treffer, token);

                SchemaTakt("Miniaturen laden");

                ErgebnisseSindSchemaAehnlich = true;
                RenderSchemaAehnlich();   // nach aktuellem Slider-Wert anzeigen
                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();

                SchemaTakt("Anzeigen");
            }
            catch (OperationCanceledException)
            {
                SucheStatus = "Suche nach ähnlichen Bildern abgebrochen.";
            }
            catch (Exception ex)
            {
                SucheStatus = "Fehler bei der Suche nach ähnlichen Bildern: " + ex.Message;
            }
            finally { SerieSucheLaeuft = false; }
        }

        /// <summary>
        /// True, solange die angezeigten Treffer von „Ähnliche Form" stammen. Steuert die
        /// Statuszeile in <see cref="RenderSchemaAehnlich"/> und die Beschriftung der
        /// Reglerkarte (BRD_SchemaSchwelle), die beide Suchen teilen; dort blendet sie
        /// auch die Kalibrierung aus, die hier nicht wirkt. Zurückgesetzt wird sie in
        /// <see cref="LeereTrefferCache"/>, also von jeder neuen Suche.
        /// </summary>
        [ObservableProperty]
        public partial bool ErgebnisseSindFormAehnlich { get; set; }

        /// <summary>True, wenn bei der letzten Form-Suche der Personenfilter gegriffen hat.</summary>
        private bool _formPersonenfilterAktiv;

        /// <summary>Wie viele Kandidaten der Personenfilter dabei herausgenommen hat.</summary>
        private int _formOhnePersonAusgeblendet;

        /// <summary>
        /// Personenfilter für „Ähnliche Form": Zeigt das Anfragebild sicher eine Person
        /// (<see cref="PersonenService.SicherePerson"/>), fallen Treffer heraus, auf denen
        /// <b>weder</b> CLIP (<see cref="BildAnalyseService.ClipKeinePersonUnter"/>) noch YOLOX
        /// (<see cref="PersonenService.KeinePersonUnter"/>) eine Person sieht — jedes allein
        /// trennt gezeichnete Figuren nicht von Landschaft und Tieren. Unbekanntes bleibt drin,
        /// ohne Modell fällt nichts heraus. YOLOX prüft nur, was CLIP verdächtigt; gemerkt in
        /// <see cref="PersonenService.CacheDateiName"/>.
        /// </summary>
        private async Task<System.Collections.Generic.IReadOnlyList<(string Path, float Score)>> FilterePersonenAsync(
            string anfrage,
            System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer,
            SuchAbschnitt abschnitt,
            CancellationToken token)
        {
            bool verfuegbar = await Task.Run(() => _personen.Verfuegbar, token);
            if (!verfuegbar || treffer.Count == 0)
            {
                return treffer;
            }

            SucheStatus = abschnitt.Kopf + "prüfe, ob das gewählte Bild eine Person zeigt…";
            var frage = await Task.Run(
                () => _personen.HoleSicherheit(new[] { anfrage }, null, token), token);

            if (!frage.TryGetValue(anfrage, out float frageSicherheit)
                || frageSicherheit < PersonenService.SicherePerson)
            {
                return treffer;
            }

            var uhr = Stopwatch.StartNew();
            var fortschritt = new Progress<(int Fertig, int Gesamt)>(p =>
            {
                SerieIndeterminate = false;
                SerieFortschritt = (int)abschnitt.Stelle((double)p.Fertig / Math.Max(1, p.Gesamt));

                double proSek = p.Fertig / Math.Max(uhr.Elapsed.TotalSeconds, 0.001);
                string rest = FormatiereRestzeit((int)Math.Ceiling((p.Gesamt - p.Fertig) / Math.Max(proSek, 0.001)));
                string was = $"{abschnitt.Kopf}prüfe Treffer auf Personen… {p.Fertig}/{p.Gesamt}";
                SucheStatus = rest.Length > 0 ? $"{was} – noch ~{rest}" : was;
            });

            // CLIPs Urteil kommt aus der Suche selbst. Die Pfade können seither auf den
            // aktuellen Ort umgebogen sein (AufListeAbbilden), daher ersatzweise über den Namen.
            var clipNachPfad = _bildAnalyse.LetzteClipPersonenwerte;
            var clipNachName = new System.Collections.Generic.Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            foreach (var (pfad, wert) in clipNachPfad)
            {
                clipNachName.TryAdd(Path.GetFileName(pfad), wert);
            }

            float? Clip(string pfad) =>
                clipNachPfad.TryGetValue(pfad, out float w) ? w
                : clipNachName.TryGetValue(Path.GetFileName(pfad), out float n) ? n
                : null;

            // Herausfallen kann nur, wen auch CLIP für personenlos hält — nur die prüft YOLOX.
            var verdaechtig = treffer
                .Where(t => !string.Equals(t.Path, anfrage, StringComparison.OrdinalIgnoreCase)
                            && Clip(t.Path) is float c && c < BildAnalyseService.ClipKeinePersonUnter)
                .Select(t => t.Path)
                .ToList();

            var sicherheit = verdaechtig.Count == 0
                ? new System.Collections.Generic.Dictionary<string, float>()
                : await Task.Run(() => _personen.HoleSicherheit(verdaechtig, fortschritt, token), token);

            // Unbekanntes (unlesbar, ohne CLIP-Wert) bleibt drin: lieber ein Fremdbild zu
            // viel als eine Figur zu wenig.
            var ergebnis = treffer
                .Where(t => !(sicherheit.TryGetValue(t.Path, out float s) && s < PersonenService.KeinePersonUnter))
                .ToList();

            _formPersonenfilterAktiv = true;
            _formOhnePersonAusgeblendet = treffer.Count - ergebnis.Count;
            return ergebnis;
        }

        /// <summary>True, solange die angezeigten Treffer von „Ähnliche Form" stammen (Statuszeile).</summary>
        private bool _ergebnisseSindFormNachHaltung;

        /// <summary>Wie viele Kandidaten bei „Ähnliche Form" ohne vergleichbare Haltung herausfielen.</summary>
        private int _formOhneHaltung;

        /// <summary>Das Ergebnis der letzten Anzeige nach Haltung, für die Statuszeile; ohne <see cref="_formOhneHaltung"/>.</summary>
        private string _formErgebnisText = string.Empty;

        /// <summary>Stellt das Ergebnis wieder in die Statuszeile, ohne die Trefferliste neu aufzubauen.</summary>
        private void ZeigeFormErgebnisText()
        {
            string ohne = _formOhneHaltung > 0
                ? $" – {_formOhneHaltung} ohne erkennbare Haltung ausgeblendet"
                : string.Empty;

            SucheStatus = _formErgebnisText + ohne;
        }

        /// <summary>Zählt die Läufe von „Ähnliche Form“; ein abgelöster fasst die Oberfläche nicht mehr an.</summary>
        private int _formLaufNr;

        /// <summary>Bricht die laufende Ergänzung ab, wenn ihre Treffer verworfen werden (<see cref="LeereTrefferCache"/>).</summary>
        private CancellationTokenSource? _formErgaenzungAbbruch;

        /// <summary>
        /// So viele der besten Haltungs-Treffer lädt „Ähnliche Form" als Miniatur.
        /// </summary>
        private const int FormHoechstzahl = 200;

        /// <summary>
        /// Warum „Ähnliche Form" nur nach Form ohne Farbe geordnet hat (keine Haltung im
        /// gewählten Bild, Modell fehlt); leer, wenn nach Haltung geordnet wurde.
        /// </summary>
        private string _formRueckfallGrund = string.Empty;

        /// <summary>Die Hauptfigur unter <see cref="_formFragen"/>, für die Strichfigur neben den Reglern.</summary>
        private Haltung? _formFrage;

        /// <summary>Alle Figuren des Anfragebilds, mit denen die letzte Suche nach Haltung verglichen hat — auch für das Neubewerten.</summary>
        private System.Collections.Generic.IReadOnlyList<Haltung>? _formFragen;

        /// <summary>So viele der besten Bilder aus dem Ordner des Anfragebilds bleiben immer in der Trefferliste.</summary>
        private const int FormEigeneHoechstzahl = 24;

        /// <summary>
        /// Die besten Bilder aus dem eigenen Ordner. Bei einer Suche über viele Ordner fänden
        /// sie sonst keinen Platz unter den ersten <see cref="FormHoechstzahl"/>, sobald der
        /// Bestand genug andere Bilder mit derselben Haltung enthält.
        /// </summary>
        private System.Collections.Generic.HashSet<string>? _formEigene;

        /// <summary>
        /// „Liegt statt steht“ für die geladenen Treffer und das Anfragebild
        /// (<see cref="BildAnalyseService.LiegtWerteAsync"/>); null, solange nicht gelesen.
        /// </summary>
        private System.Collections.Generic.Dictionary<string, float>? _formLiegtWerte;

        /// <summary>Pfad des Anfragebilds; es behält beim Neubewerten 100 %.</summary>
        private string? _formFragePfad;

        /// <summary>Körperpunkte der Kandidaten, damit die Gewichtsregler ohne neue Suche umsortieren.</summary>
        private System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<Haltung>>? _formHaltungen;

        /// <summary>Suchbereich der letzten Suche mit „Ähnliche Form“ nach Haltung — für das Nachladen der Schema-Werte.</summary>
        private System.Collections.Generic.IReadOnlyList<string>? _formSuchOrdner;

        /// <summary>
        /// Schema-Ähnlichkeit (CLIP mit Farbe, wie „Schema-ähnlich") jedes Bildes im
        /// Suchbereich zum Anfragebild, skaliert auf 0…1 (<see cref="HoleFormSchemaWerteAsync"/>);
        /// je Pfad und ersatzweise je Dateiname. Null, solange der Schema-Regler auf 0 stand.
        /// </summary>
        private (System.Collections.Generic.Dictionary<string, float> NachPfad, System.Collections.Generic.Dictionary<string, float> NachName)? _formSchemaWerte;

        /// <summary>True, solange die Schema-Werte nach einer fertigen Suche nachgeladen werden.</summary>
        private bool _formSchemaLaedt;

        /// <summary>Anteil der Schema-Ähnlichkeit bei 100 % — drei Viertel der Körperhaltung im Haltungsvergleich.</summary>
        private const float AnteilFormSchema = 0.30f;

        /// <summary>
        /// Schema-Werte für „Ähnliche Form“: der rohe CLIP-Kosinus zum Anfragebild über den
        /// ganzen Suchbereich, linear skaliert vom Median (0) bis zum ähnlichsten Bild (1). Der
        /// rohe Kosinus liegt je nach Anfragebild allgemein höher oder tiefer; so bedeutet der
        /// Regler bei jedem dasselbe.
        /// </summary>
        private async Task<(System.Collections.Generic.Dictionary<string, float> NachPfad, System.Collections.Generic.Dictionary<string, float> NachName)?> HoleFormSchemaWerteAsync(
            System.Collections.Generic.IReadOnlyList<string> ordner, string bildPfad, CancellationToken token,
            Func<IProgress<(int Fertig, int Gesamt)>>? fortschritt = null)
        {
            await StelleClipBereitAsync();
            var roh = await _bildAnalyse.SucheNachSerieInOrdnernAsync(
                ordner, bildPfad, topN: int.MaxValue, minSim: -1f, fortschritt: fortschritt?.Invoke(), abbruch: token);

            string frageName = Path.GetFileName(bildPfad);
            var andere = roh
                .Where(r => !string.Equals(Path.GetFileName(r.Path), frageName, StringComparison.OrdinalIgnoreCase))
                .ToList();
            if (andere.Count < 2)
            {
                return null;
            }

            // Absteigend sortiert geliefert.
            float hoechster = andere[0].Score;
            float median = andere[andere.Count / 2].Score;
            float spanne = Math.Max(hoechster - median, 1e-4f);

            var nachPfad = new System.Collections.Generic.Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            var nachName = new System.Collections.Generic.Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            foreach (var (pfad, wert) in andere)
            {
                float skaliert = Math.Clamp((wert - median) / spanne, 0f, 1f);
                nachPfad[pfad] = skaliert;
                nachName.TryAdd(Path.GetFileName(pfad), skaliert);
            }

            return (nachPfad, nachName);
        }

        /// <summary>
        /// Der Schema-Regler wurde nach der Suche aufgedreht: Werte einmal nachladen, dann
        /// neu bewerten. Gehören sie inzwischen zu einer anderen Suche, verfallen sie.
        /// </summary>
        private async Task LadeFormSchemaNachAsync()
        {
            if (_formSchemaLaedt || _formSuchOrdner is not { } ordner || _formFragePfad is not { } frage)
            {
                return;
            }

            _formSchemaLaedt = true;
            string vorher = SucheStatus;
            try
            {
                SucheStatus = "Ähnliche Form: lese die Ähnlichkeit des Gesamtbilds…";
                var werte = await HoleFormSchemaWerteAsync(ordner, frage, CancellationToken.None);
                if (!string.Equals(_formFragePfad, frage, StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                _formSchemaWerte = werte;
                SucheStatus = werte is null ? "Ähnliche Form: keine Werte fürs Gesamtbild im Index gefunden." : vorher;
            }
            catch (Exception ex)
            {
                SucheStatus = "Ähnliche Form: Werte fürs Gesamtbild nicht lesbar – " + ex.Message;
                return;
            }
            finally
            {
                _formSchemaLaedt = false;
            }

            if (!SerieSucheLaeuft)
            {
                BewerteFormNeu();
            }
        }

        /// <summary>
        /// „Ähnliche Form": Bilder mit ähnlicher Form zum gewählten Bild, bei Personen geordnet
        /// nach Körperhaltung.
        ///
        /// Mit Haltung im Bild: Vergleich nach <see cref="Haltung.Aehnlichkeit"/> mit allen
        /// gespeicherten Haltungen im Suchbereich
        /// (<see cref="HaltungsService.GespeicherteHaltungen"/>); die Prozentzahl ist dann die
        /// Haltungs-Ähnlichkeit. Dafür genügen die kleinen Haltungsdateien. Die vielfach
        /// grösseren Bildindexe liest das Programm erst, wenn die Treffer schon stehen, und
        /// nur dort, wo Treffer liegen (<see cref="OrdneLiegendeEinAsync"/>) oder Haltungen
        /// fehlen (<see cref="ErgaenzeFormTrefferAsync"/>).
        ///
        /// Ohne Haltung im Bild oder ohne Modelle: wie „Schema-ähnlich", aber ohne Farbe
        /// (<see cref="BildAnalyseService.SucheNachSerieInOrdnernAsync"/> mit <c>ohneFarbe</c>),
        /// samt <see cref="FilterePersonenAsync"/> — so findet der Knopf auch Tiere und
        /// Gegenstände. Immer über den Ordner-Weg, auch bei einem einzigen Ordner: Der kennt
        /// den Farbraum und findet das Anfragebild auch in kein_Fav.
        ///
        /// Gleichzeitige Läufe sind erlaubt, damit der Knopf während des Ergänzens eine neue
        /// Suche startet; das Toolkit bricht den alten Lauf dabei ab.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteSchemaAehnlich), IncludeCancelCommand = true, AllowConcurrentExecutions = true)]
        private async Task CommandExecuteAehnlicheForm(CancellationToken token)
        {
            string? bildPfad = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(bildPfad))
            {
                return;
            }

            int lauf = ++_formLaufNr;
            await BrichAndereSuchenAbAsync(TrefferHerkunft.Form);
            if (lauf != _formLaufNr)
            {
                return;
            }

            SuchErgebnisse.Clear();
            LeereTrefferCache(TrefferHerkunft.Form);
            FormErgaenzungLaeuft = false;
            _formErgebnisText = string.Empty;
            _suchFrageBild = bildPfad;
            ErgebnisseSindFormAehnlich = true;   // nach dem Leeren, das setzt sie zurück
            _ergebnisseSindFormNachHaltung = true;
            _formOhneHaltung = 0;
            _formRueckfallGrund = string.Empty;
            _formPersonenfilterAktiv = false;
            _formOhnePersonAusgeblendet = 0;
            CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            SchliesseIndexOrdnerKarte();
            SucheStatus = $"Ähnliche Form: suche zu '{Path.GetFileName(bildPfad)}'…";
            SerieFortschritt = 0;
            SerieIndeterminate = true;
            SerieSucheLaeuft = true;

            // Beide Wege brauchen CLIP erst spät; bis dahin ist es nebenher geladen.
            _ = _bildAnalyse.StelleSicherGeladenAsync();

            // Ein Balken für die ganze Suche: Jeder Schritt füllt seinen Abschnitt, und die
            // Statuszeile nennt „Schritt 2/5“. Finge der Balken je Schritt neu an, sähe jeder
            // volle Balken nach dem Ende der Suche aus. Der Kopf bleibt ohne Nummer, bis
            // feststeht, ob das Bild eine Haltung hat — davon hängt die Zahl der Schritte ab.
            var abschnitt = new SuchAbschnitt("Ähnliche Form: ", 0, 0);
            double teilBis = 0;
            void Schritt(string kopf, double bis)
            {
                abschnitt = new SuchAbschnitt(kopf, abschnitt.Bis, bis);
                teilBis = abschnitt.Von;
            }

            // Jede Phase meldet sich in der Statuszeile. Die Phasennummer hält verspätete
            // Fortschrittsmeldungen einer schon beendeten Phase davon ab, die Meldung der
            // nächsten zu überschreiben — Progress<T> stellt sie erst später zu.
            int phase = 0;
            void Status(string text)
            {
                phase++;
                SucheStatus = abschnitt.Kopf + text;
            }

            // teil: Bis zu welchem Anteil ihres Schritts die Phase den Balken füllt.
            Progress<(int Fertig, int Gesamt)> Fortschritt(string was, double teil)
            {
                Status(was + "…");
                int meine = phase;
                var strecke = abschnitt with { Von = teilBis, Bis = abschnitt.Stelle(teil) };
                teilBis = strecke.Bis;
                var uhr = Stopwatch.StartNew();
                return new Progress<(int Fertig, int Gesamt)>(p =>
                {
                    if (meine != phase || p.Gesamt <= 0)
                    {
                        return;
                    }

                    SerieIndeterminate = false;
                    // Mehrere Leser melden nicht streng der Reihe nach: nie rückwärts.
                    SerieFortschritt = Math.Max(SerieFortschritt, (int)strecke.Stelle((double)p.Fertig / p.Gesamt));
                    double proSek = p.Fertig / Math.Max(uhr.Elapsed.TotalSeconds, 0.001);
                    string rest = p.Fertig > 0
                        ? FormatiereRestzeit((int)Math.Ceiling((p.Gesamt - p.Fertig) / Math.Max(proSek, 0.001)))
                        : string.Empty;
                    string text = $"{strecke.Kopf}{was}… {p.Fertig}/{p.Gesamt}";
                    SucheStatus = rest.Length > 0 ? $"{text} – noch ~{rest}" : text;
                });
            }

            try
            {
                var dienst = HaltungsDienst;
                Haltung? frageHaltung = null;
                System.Collections.Generic.IReadOnlyList<Haltung> frageFiguren = Array.Empty<Haltung>();
                System.Collections.Generic.IReadOnlyList<Haltung>? fragePersonen = null;
                string rueckfall = "Ohne models\\rtmpose-m_body7.onnx und models\\yolox_s.onnx nur nach Form geordnet.";
                Status("lade die Haltungsmodelle…");
                if (await Task.Run(() => dienst.Verfuegbar, token))
                {
                    rueckfall = "Im gewählten Bild ist keine Körperhaltung erkennbar, daher nur nach Form geordnet.";
                    Status("bestimme die Haltung im gewählten Bild…");
                    var frage = await Task.Run(() => dienst.HoleHaltungen(new[] { bildPfad }, null, token), token);
                    if (frage.TryGetValue(bildPfad, out fragePersonen))
                    {
                        frageFiguren = FormFiguren(bildPfad, fragePersonen);
                    }

                    frageHaltung = WaehleFormFigur(frageFiguren);
                }

                // Sofort zeigen, nicht erst mit den Treffern: Die Strichfigur neben den
                // Gewichtsreglern steht so schon während der Suche. Ohne Haltung die Sitzfigur.
                _formFrage = frageHaltung;
                OnPropertyChanged(nameof(FormVergleichsfigur));

                var bekannteOrdner = ErmittleSuchOrdner();
                Status($"prüfe {bekannteOrdner.Count} Ordner auf einen Index…");
                var suchOrdner = await Task.Run(() => NurOrdnerMitIndex(bekannteOrdner), token);

                if (suchOrdner.Count == 0)
                {
                    SucheStatus = "Kein Index vorhanden – erst den Ordner indexieren.";
                    return;
                }

                bool ueberMehrere = suchOrdner.Count > 1;

                if (frageHaltung is null)
                {
                    await StelleClipBereitAsync();
                    Schritt("Schritt 1/3: ", 40);
                    var kandidaten = await _bildAnalyse.SucheNachSerieInOrdnernAsync(
                        suchOrdner, bildPfad, topN: 200, minSim: SchemaKandidatenFloor,
                        Fortschritt("suche Kandidaten, Ordner", 1), token, ohneFarbe: true);

                    Status($"prüfe {kandidaten.Count} Kandidaten auf der Platte…");
                    kandidaten = await AufListeAbbildenAsync(kandidaten, nurAusListe: !ueberMehrere, token);

                    // Keine Haltung zum Vergleichen: nach Form ohne Farbe, wie sie aus der
                    // Suche kommen. Vor den Miniaturen filtern — was herausfällt, muss nicht
                    // erst geladen werden.
                    _ergebnisseSindFormNachHaltung = false;
                    _formRueckfallGrund = rueckfall;
                    Schritt("Schritt 2/3: ", 60);
                    kandidaten = await FilterePersonenAsync(bildPfad, kandidaten, abschnitt, token);

                    if (kandidaten.Count <= 1)
                    {
                        ErgebnisseSindSchemaAehnlich = true;
                        SucheStatus = "Keine form-ähnlichen Bilder gefunden.";
                        return;
                    }

                    _letzteFrage = "Ähnliche Form: " + Path.GetFileName(bildPfad);
                    Schritt("Schritt 3/3: ", 100);
                    await LadeSchemaKandidatenAsync(kandidaten, token, abschnitt);

                    ErgebnisseSindSchemaAehnlich = true;
                    RenderSchemaAehnlich();
                    CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
                    return;
                }

                Schritt("Schritt 1/5: ", 30);
                var ordnerFortschritt = Fortschritt("lese gespeicherte Haltungen, Ordner", 1);
                var haltungen = await Task.Run(() => dienst.GespeicherteHaltungen(suchOrdner, ordnerFortschritt, token), token);

                // Das Anfragebild gehört immer dazu, auch wenn es in einer Ablage ohne
                // eigenen Index liegt.
                haltungen[bildPfad] = fragePersonen!;

                _formFrage = frageHaltung;
                _formFragen = frageFiguren;
                _formFragePfad = bildPfad;
                _formHaltungen = haltungen;
                _formSuchOrdner = suchOrdner;

                // Steht der Schema-Regler schon, zählt er auch für die Auswahl der besten
                // FormHoechstzahl — sonst sortiert er später nur unter diesen um.
                Schritt("Schritt 2/5: ", 40);
                float schema = (float)(FormGewichtSchemaProzent / 100.0);
                if (schema > 0)
                {
                    _formSchemaWerte = await HoleFormSchemaWerteAsync(
                        suchOrdner, bildPfad, token, () => Fortschritt("lese die Ähnlichkeit des Gesamtbilds, Ordner", 0.6));
                }

                // Welche Kandidaten vergleichbar sind, hängt nicht an den Gewichten (siehe
                // Haltung.Aehnlichkeit) — nur die Reihenfolge.
                var gewichte = AktuelleHaltungsGewichte;
                IProgress<(int Fertig, int Gesamt)> vergleichFortschritt = Fortschritt("vergleiche Haltungen", 1);
                int vergleichPhase = phase;
                var sortierHinweis = new Progress<int>(n =>
                {
                    if (phase == vergleichPhase)
                    {
                        Status($"sortiere {n} vergleichbare Bilder…");
                    }
                });
                var bewertet = await Task.Run(() =>
                {
                    var liste = new System.Collections.Generic.List<(string Path, float Score)>(haltungen.Count);
                    int gesamt = haltungen.Count, fertig = 0;
                    foreach (string pfad in haltungen.Keys)
                    {
                        token.ThrowIfCancellationRequested();
                        if (BewerteFormKandidat(pfad, gewichte, schema) is float wert)
                        {
                            liste.Add((pfad, wert));
                        }

                        if (++fertig % 500 == 0)
                        {
                            vergleichFortschritt.Report((fertig, gesamt));
                        }
                    }

                    ((IProgress<int>)sortierHinweis).Report(liste.Count);
                    liste.Sort((a, b) => b.Score.CompareTo(a.Score));
                    return liste;
                }, token);

                // Prüfen, ob die Dateien noch da sind, und wie die CLIP-Treffer auf die
                // Bildliste abbilden (Einzelordner: nur was in der Liste steht). Beides fragt je
                // Treffer die Platte, darum von oben in Blöcken, bis genug beisammen sind.
                // Ein dabei umgezogener Pfad bekommt die Haltung seines alten.
                Status("prüfe die besten Bilder auf der Platte…");
                var vorher = new System.Collections.Generic.List<(string Path, float Score)>();
                var treffer = new System.Collections.Generic.List<(string Path, float Score)>();
                for (int ab = 0; ab < bewertet.Count && treffer.Count < FormHoechstzahl; ab += FormHoechstzahl * 2)
                {
                    var block = bewertet.GetRange(ab, Math.Min(FormHoechstzahl * 2, bewertet.Count - ab));
                    vorher.AddRange(await Task.Run(() => dienst.NurGueltige(block, token), token));
                    var abgebildet = await AufListeAbbildenAsync(vorher, nurAusListe: !ueberMehrere, token);
                    treffer = abgebildet.Take(FormHoechstzahl).ToList();
                }

                if (ueberMehrere)
                {
                    var eigene = bewertet
                        .Where(t => string.Equals(Path.GetDirectoryName(t.Path), suchOrdner[0], StringComparison.OrdinalIgnoreCase))
                        .Take(FormEigeneHoechstzahl)
                        .ToList();
                    eigene = await Task.Run(() => dienst.NurGueltige(eigene, token), token);
                    vorher.AddRange(eigene);
                    var eigeneAbgebildet = await AufListeAbbildenAsync(eigene, nurAusListe: false, token);
                    _formEigene = eigeneAbgebildet.Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);

                    // Hinten anhängen genügt für die Reihenfolge: Was unter den ersten fehlt,
                    // hat einen kleineren Wert als alle dort.
                    var schonDa = treffer.Select(t => t.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
                    treffer.AddRange(eigeneAbgebildet.Where(t => !schonDa.Contains(t.Path)));
                }

                var nachName = vorher
                    .GroupBy(t => Path.GetFileName(t.Path), StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First().Path, StringComparer.OrdinalIgnoreCase);
                foreach (var (pfad, _) in treffer)
                {
                    if (!haltungen.ContainsKey(pfad)
                        && nachName.TryGetValue(Path.GetFileName(pfad), out string? alt)
                        && haltungen.TryGetValue(alt, out var personenAlt))
                    {
                        haltungen[pfad] = personenAlt;
                    }
                }

                _formErgebnisText = "Ähnliche Form: keine Kandidaten mit vergleichbarer Haltung.";
                _letzteFrage = "Ähnliche Form: " + Path.GetFileName(bildPfad);
                FormNachHaltung = true;
                Schritt("Schritt 3/5: ", 65);
                Status("lade Miniaturen…");
                await LadeSchemaKandidatenAsync(treffer, token, abschnitt);

                ErgebnisseSindSchemaAehnlich = true;

                // Statt nur anzuzeigen neu bewerten: Wurde während des Ladens an den
                // Gewichten gedreht, gilt jetzt die neue Einstellung — auch ein erst jetzt
                // aufgedrehter Schema-Regler.
                if (FormGewichtSchemaProzent > 0 && _formSchemaWerte is null)
                {
                    _formSchemaWerte = await HoleFormSchemaWerteAsync(
                        suchOrdner, bildPfad, token, () => Fortschritt("lese die Ähnlichkeit des Gesamtbilds, Ordner", 1));
                }

                BewerteFormNeu();
                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();

                using var abbruch = CancellationTokenSource.CreateLinkedTokenSource(token);
                // Schon beim Abbrechen, nicht erst beim Aussteigen: Eine Meldung, die noch
                // unterwegs ist, stünde sonst in der gerade geleerten Statuszeile.
                using var stumm = abbruch.Token.Register(() => phase++);
                _formErgaenzungAbbruch = abbruch;
                FormErgaenzungLaeuft = true;
                SerieSucheLaeuft = false;
                try
                {
                    // Zuerst die vordersten Treffer, die gerade zu sehen sind, danach der Rest.
                    Schritt("Treffer da, Schritt 4/5: ", 85);
                    await OrdneLiegendeEinAsync(bildPfad, LiegtZuerst, 0.4, Fortschritt, abbruch.Token);
                    await OrdneLiegendeEinAsync(bildPfad, int.MaxValue, 1, Fortschritt, abbruch.Token);

                    Schritt("Treffer da, Schritt 5/5: ", 100);
                    await ErgaenzeFormTrefferAsync(
                        dienst, suchOrdner, bildPfad, haltungen, nurAusListe: !ueberMehrere, Fortschritt, abbruch.Token);

                    // Noch einmal für die Bilder, die gerade dazugekommen sind.
                    await OrdneLiegendeEinAsync(bildPfad, int.MaxValue, 1, Fortschritt, abbruch.Token);
                }
                catch (OperationCanceledException)
                {
                    // Die gezeigten Treffer bleiben gültig. Sind sie schon verworfen oder
                    // läuft die nächste Suche, gehört die Statuszeile nicht mehr hierher.
                    if (lauf == _formLaufNr && ReferenceEquals(_formHaltungen, haltungen))
                    {
                        ZeigeFormErgebnisText();
                    }
                }
                finally
                {
                    if (ReferenceEquals(_formErgaenzungAbbruch, abbruch))
                    {
                        _formErgaenzungAbbruch = null;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                if (lauf == _formLaufNr)
                {
                    SucheStatus = "„Ähnliche Form“ abgebrochen.";
                }
            }
            catch (Exception ex)
            {
                if (lauf == _formLaufNr)
                {
                    SucheStatus = "Fehler bei „Ähnliche Form“: " + ex.Message;
                }
            }
            finally
            {
                // Noch zugestellte Fortschrittsmeldungen dürfen die Schlussmeldung nicht überschreiben.
                phase++;
                if (lauf == _formLaufNr)
                {
                    SerieSucheLaeuft = false;
                    FormErgaenzungLaeuft = false;
                }
            }
        }

        /// <summary>
        /// Ein Abschnitt des Fortschrittsbalkens (Prozent) für einen Schritt einer mehrstufigen
        /// Suche, mit dem Kopf ihrer Statuszeile, z. B. „Schritt 2/5: “.
        /// </summary>
        private readonly record struct SuchAbschnitt(string Kopf, double Von, double Bis)
        {
            /// <summary>Balkenstand, wenn der Anteil <paramref name="anteil"/> (0…1) des Abschnitts erledigt ist.</summary>
            public double Stelle(double anteil) => Von + (Bis - Von) * Math.Clamp(anteil, 0, 1);
        }

        /// <summary>So viele der vordersten Treffer prüft „Ähnliche Form“ zuerst auf „liegt“.</summary>
        private const int LiegtZuerst = 30;

        /// <summary>
        /// Trennt Liegende von Stehenden unter den schon gezeigten Treffern von „Ähnliche Form“
        /// (<see cref="LiegtAbzug"/>). Erst nach dem Anzeigen, weil dafür die grossen Bildindexe
        /// der Trefferordner zu lesen sind. Liest nur, was noch fehlt.
        /// </summary>
        /// <param name="anzahl">Nur die ersten so vielen Treffer.</param>
        /// <param name="teil">Bis zu welchem Anteil des Schritts der Balken dabei läuft.</param>
        private async Task OrdneLiegendeEinAsync(
            string bildPfad,
            int anzahl,
            double teil,
            Func<string, double, Progress<(int Fertig, int Gesamt)>> fortschritt,
            CancellationToken token)
        {
            var bekannt = _formLiegtWerte;
            var fehlen = _alleSuchTreffer.Take(anzahl).Select(t => t.Erg.Path)
                .Append(bildPfad)
                .Where(p => bekannt?.ContainsKey(p) != true)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (fehlen.Count == 0)
            {
                return;
            }

            await StelleClipBereitAsync();
            token.ThrowIfCancellationRequested();

            var gelesen = await _bildAnalyse.LiegtWerteAsync(
                fehlen, fortschritt("trenne Liegende von Stehenden, Ordner", teil), token);
            token.ThrowIfCancellationRequested();

            var werte = new System.Collections.Generic.Dictionary<string, float>(gelesen, StringComparer.OrdinalIgnoreCase);
            foreach (var (pfad, wert) in bekannt ?? new())
            {
                werte[pfad] = wert;
            }

            _formLiegtWerte = werte;

            if (gelesen.Keys.Any(p => LiegtAbzug(p) > 0))
            {
                BewerteFormNeu();
            }
            else
            {
                ZeigeFormErgebnisText();
            }
        }

        /// <summary>
        /// Zweiter Teil von „Ähnliche Form“, wenn die Treffer aus den gespeicherten Haltungen
        /// schon stehen: sucht in den Ordnern mit Lücken über CLIP die ähnlichsten Bilder,
        /// bestimmt deren fehlende Haltungen und reiht ein, was unter die besten
        /// <see cref="FormHoechstzahl"/> kommt. Die Haltungen werden gespeichert, die Lücken
        /// schrumpfen also mit jeder Suche; nach dem Indexieren gibt es keine mehr.
        /// </summary>
        private async Task ErgaenzeFormTrefferAsync(
            HaltungsService dienst,
            System.Collections.Generic.IReadOnlyList<string> suchOrdner,
            string bildPfad,
            System.Collections.Generic.Dictionary<string, System.Collections.Generic.IReadOnlyList<Haltung>> haltungen,
            bool nurAusListe,
            Func<string, double, Progress<(int Fertig, int Gesamt)>> fortschritt,
            CancellationToken token)
        {
            var lueckenFortschritt = fortschritt("suche Ordner mit fehlenden Haltungen", 0.4);
            var luecken = await Task.Run(() => dienst.OrdnerMitLuecken(suchOrdner, lueckenFortschritt, token), token);
            token.ThrowIfCancellationRequested();
            if (luecken.Count == 0)
            {
                ZeigeFormErgebnisText();
                return;
            }

            // Der erste Suchordner bleibt dabei: Er ist die Heimat des Anfragebilds.
            var ordner = suchOrdner.Where((o, i) => i == 0 || luecken.Contains(o)).ToList();
            var ordnerFortschritt = fortschritt("suche Bilder mit fehlender Haltung, Ordner", 0.7);
            await StelleClipBereitAsync();
            token.ThrowIfCancellationRequested();

            var kandidaten = await _bildAnalyse.SucheNachSerieInOrdnernAsync(
                ordner, bildPfad, topN: 200, minSim: SchemaKandidatenFloor,
                ordnerFortschritt, token, ohneFarbe: true);
            kandidaten = await AufListeAbbildenAsync(kandidaten, nurAusListe, token);
            token.ThrowIfCancellationRequested();

            // Gerechnet wird nur, was fehlt oder nicht mehr zur Datei passt.
            var pfade = kandidaten.Select(k => k.Path).ToList();
            var bildFortschritt = fortschritt("ergänze fehlende Haltungen", 0.95);
            var bestimmt = await Task.Run(() => dienst.HoleHaltungen(pfade, bildFortschritt, token), token);
            token.ThrowIfCancellationRequested();

            // Im UI-Faden: Hier lesen auch die Gewichtsregler.
            foreach (var (pfad, personen) in bestimmt)
            {
                haltungen[pfad] = personen;
            }

            var gewichte = AktuelleHaltungsGewichte;
            float schema = (float)(FormGewichtSchemaProzent / 100.0);
            float grenze = _alleSuchTreffer.Count >= FormHoechstzahl ? _alleSuchTreffer[FormHoechstzahl - 1].Score : float.MinValue;

            _formOhneHaltung = kandidaten.Count(k => BewerteFormKandidat(k.Path, gewichte, schema) is null);
            var schonDa = new System.Collections.Generic.HashSet<string>(
                _alleSuchTreffer.Select(t => t.Erg.Path), StringComparer.OrdinalIgnoreCase);
            var dazu = pfade
                .Where(p => !schonDa.Contains(p))
                .Select(p => (Path: p, Score: BewerteFormKandidat(p, gewichte, schema) ?? float.MinValue))
                .Where(t => t.Score > grenze)
                .OrderByDescending(t => t.Score)
                .ToList();

            var geladen = new System.Collections.Generic.List<(SuchErgebnis Erg, float Score)>(dazu.Count);
            var vorauslader = ErzeugeVorauslader(dazu, token);
            foreach (var (pfad, wert) in dazu)
            {
                var thumb = await vorauslader();
                token.ThrowIfCancellationRequested();
                geladen.Add((new SuchErgebnis
                {
                    Path = pfad,
                    DateiName = Path.GetFileName(pfad),
                    ProzentText = $"{wert * 100f:F0} %",
                    Thumb = thumb
                }, wert));
            }

            if (geladen.Count == 0)
            {
                ZeigeFormErgebnisText();
                return;
            }

            _alleSuchTreffer.AddRange(geladen);
            BewerteFormNeu();
        }

        /// <summary>
        /// Lädt die Thumbnails des Kandidatensatzes einzeln in <see cref="_alleSuchTreffer"/>
        /// (Fortschritt + Restzeit in der Statuszeile). Die Anzeige selbst übernimmt
        /// danach <see cref="RenderSchemaAehnlich"/> nach dem Slider-Wert.
        /// </summary>
        /// <summary>
        /// Baut einen Vorauslader für Trefferminiaturen.
        ///
        /// Der zurückgegebene Aufruf liefert die Miniaturen **in der Reihenfolge der
        /// Trefferliste**, dekodiert aber bis zu <see cref="Environment.ProcessorCount"/>
        /// Bilder im Voraus. Damit bleibt die Anzeige fortlaufend und sortiert, während
        /// die Kerne ausgelastet werden.
        ///
        /// Absichtlich kein <c>Parallel.ForEach</c>: Das würde die Reihenfolge aufgeben,
        /// und genau die ist hier die Zusage an den Nutzer — bestes Bild zuerst.
        /// </summary>
        private Func<Task<ImageSource?>> ErzeugeVorauslader(
            System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer,
            CancellationToken token)
        {
            int fenster = Math.Max(1, Environment.ProcessorCount);
            var laufend = new System.Collections.Generic.Queue<Task<ImageSource?>>(fenster);
            int naechster = 0;

            void Nachfuellen()
            {
                while (laufend.Count < fenster && naechster < treffer.Count)
                {
                    string pfad = treffer[naechster++].Path;
                    laufend.Enqueue(Task.Run(() => LadeThumb(pfad), token));
                }
            }

            Nachfuellen();

            return async () =>
            {
                if (laufend.Count == 0)
                {
                    return null;
                }

                var fertig = laufend.Dequeue();
                Nachfuellen();   // Lücke sofort wieder auffüllen, damit nie ein Kern leerläuft
                return await fertig;
            };
        }

        /// <summary>
        /// Wirft aus einer Liste von Suchordnern die weg, die keine Indexdatei (mehr)
        /// haben. Der erste Eintrag bleibt in jedem Fall stehen: Dort liegt das
        /// Anfragebild, und <see cref="BildAnalyseService.SucheNachSerieInOrdnernAsync"/>
        /// nimmt ihn als Heimat, wenn der Ordner des Bildes selbst keinen Index hat.
        ///
        /// Nur in einem Hintergrundfaden zu rufen — jeder Eintrag kostet einen Gang ans
        /// Dateisystem, und der kann auf einer schlafenden Platte dauern.
        /// </summary>
        private static System.Collections.Generic.List<string> NurOrdnerMitIndex(
            System.Collections.Generic.List<string> ordner)
        {
            if (ordner.Count <= 1)
            {
                return ordner;
            }

            // Zu viert, in unveränderter Reihenfolge: Jede Frage wartet nur auf die Platte.
            return ordner
                .AsParallel().AsOrdered().WithDegreeOfParallelism(4)
                .Where((o, i) => i == 0 || File.Exists(Path.Combine(o, BildAnalyseService.CacheDateiName)))
                .ToList();
        }

        /// <summary>
        /// Bildet Index-Treffer auf die aktuelle Bildliste ab.
        ///
        /// Der Index kennt die Pfade vom Zeitpunkt des Indexierens. Diese App verschiebt
        /// Bilder aber – nach <c>kein_Fav</c> etwa –, und dabei bleibt der Eintrag in
        /// <c>ocAufgabens</c> erhalten, bekommt jedoch den neuen Pfad. Index und Liste
        /// laufen also mit jedem Verschieben weiter auseinander.
        ///
        /// Deshalb hier drei Fälle:
        /// 1. Pfad steht so in der Liste → unverändert übernehmen.
        /// 2. Pfad nicht, aber der Dateiname → das Bild wurde verschoben; der Treffer
        ///    bekommt den aktuellen Pfad und bleibt damit anklickbar.
        /// 3. Weder noch → die Datei ist fort. Weglassen, sonst erscheint sie als
        ///    schwarzes, leeres Kästchen in den Ergebnissen.
        /// </summary>
        /// <param name="nurAusListe">
        /// True bei einer Suche im Einzelordner: Dann darf nur bestehen, was auch in der
        /// Liste steht — bisheriges Verhalten. Bei einer Suche über mehrere Ordner wäre
        /// das falsch, denn <c>ocAufgabens</c> enthält immer nur einen Ordner; es fielen
        /// sonst fast alle Treffer heraus. Dort genügt, dass die Datei existiert.
        /// </param>
        private System.Collections.Generic.IReadOnlyList<(string Path, float Score)> AufListeAbbilden(
            System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer,
            bool nurAusListe = true)
        {
            var (nachPfad, nachName) = SpiegleBildListe();
            return AufListeAbbilden(treffer, nachPfad, nachName, nurAusListe);
        }

        /// <summary>
        /// Wie oben, nur mit dem Warten auf die Platte in einem Hintergrundfaden.
        ///
        /// Die drei Fälle unten fragen je Treffer, ob eine Datei noch da ist. Bei einer
        /// Suche über mehrere Ordner sind das bis zu 200 Fragen an Verzeichnisse, die
        /// gerade erst zum ersten Mal angefasst werden — im UI-Faden steht das Fenster
        /// solange still. Nur der Spiegel der Bildliste bleibt hier: <c>ocAufgabens</c>
        /// gehört dem UI-Faden und darf von nirgendwo sonst gelesen werden.
        /// </summary>
        private async Task<System.Collections.Generic.IReadOnlyList<(string Path, float Score)>> AufListeAbbildenAsync(
            System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer,
            bool nurAusListe,
            CancellationToken token)
        {
            var (nachPfad, nachName) = SpiegleBildListe();

            return await Task.Run(
                () => AufListeAbbilden(treffer, nachPfad, nachName, nurAusListe), token);
        }

        /// <summary>
        /// Zieht aus <c>ocAufgabens</c> zwei Nachschlagewerke: die Pfade, und je
        /// Dateiname den aktuellen Pfad. Nur im UI-Faden zu rufen.
        /// </summary>
        private (System.Collections.Generic.HashSet<string> NachPfad,
                 System.Collections.Generic.Dictionary<string, string> NachName) SpiegleBildListe()
        {
            var nachPfad = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var nachName = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            foreach (var bild in ocAufgabens)
            {
                if (string.IsNullOrWhiteSpace(bild.BName))
                {
                    continue;
                }

                nachPfad.Add(bild.BName);

                string name = Path.GetFileName(bild.BName);
                if (!nachName.ContainsKey(name))
                {
                    nachName[name] = bild.BName;
                }
            }

            return (nachPfad, nachName);
        }

        /// <summary>
        /// Der eigentliche Abgleich — ohne Zugriff auf die Ansicht, damit er auch in
        /// einem Hintergrundfaden laufen kann.
        /// </summary>
        private static System.Collections.Generic.IReadOnlyList<(string Path, float Score)> AufListeAbbilden(
            System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer,
            System.Collections.Generic.HashSet<string> nachPfad,
            System.Collections.Generic.Dictionary<string, string> nachName,
            bool nurAusListe)
        {
            var ergebnis = new System.Collections.Generic.List<(string Path, float Score)>(treffer.Count);

            // Das Abbilden kann zwei Treffer auf denselben Pfad führen – etwa wenn der
            // Index sowohl den alten Pfad als auch den in kein_Fav kennt. Der bessere
            // Wert steht wegen der Sortierung zuerst, der zweite wird übergangen.
            var schonDrin = new System.Collections.Generic.HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var t in treffer)
            {
                if (nachPfad.Contains(t.Path))
                {
                    if (schonDrin.Add(t.Path))
                    {
                        ergebnis.Add(t);
                    }
                }
                else if (nachName.TryGetValue(Path.GetFileName(t.Path), out string? neuerPfad)
                         && File.Exists(neuerPfad)
                         && schonDrin.Add(neuerPfad))
                {
                    ergebnis.Add((neuerPfad, t.Score));
                }
                else if (!nurAusListe && File.Exists(t.Path) && schonDrin.Add(t.Path))
                {
                    // Treffer aus einem anderen Ordner – bei ordnerübergreifender Suche
                    // der Normalfall und kein Grund, ihn zu verwerfen.
                    ergebnis.Add(t);
                }
            }

            return ergebnis;
        }

        /// <summary>
        /// Wirft Treffer weg, deren Datei es nicht mehr gibt.
        ///
        /// Nötig überall dort, wo Trefferlisten unmittelbar aus dem Index kommen und
        /// nicht durch <see cref="AufListeAbbilden"/> laufen: Der Index räumt gelöschte
        /// Dateien nicht aus, und ein toter Treffer erscheint in der Ergebnisleiste als
        /// schwarzes Kästchen — anklickbar, aber ohne Bild dahinter.
        /// </summary>
        private static System.Collections.Generic.IReadOnlyList<(string Path, float Score)> NurVorhandene(
            System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer)
        {
            var ergebnis = new System.Collections.Generic.List<(string Path, float Score)>(treffer.Count);

            foreach (var t in treffer)
            {
                if (File.Exists(t.Path))
                {
                    ergebnis.Add(t);
                }
            }

            return ergebnis;
        }

        private async Task LadeSchemaKandidatenAsync(
            System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer, CancellationToken token,
            SuchAbschnitt? schritt = null)
        {
            // Ohne Angabe gehört der ganze Balken den Miniaturen.
            var abschnitt = schritt ?? new SuchAbschnitt(string.Empty, 0, 100);
            SerieIndeterminate = false;   // ab jetzt echter Prozent-Fortschritt
            SerieFortschritt = (int)abschnitt.Von;

            // Wie bei der Seriensuche schon während des Ladens anzeigen: Der Kandidatensatz
            // ist absteigend sortiert, die Bilder über der Schwelle kommen also zuerst. Ohne
            // das erscheint das erste Bild erst, wenn alle bis zu 200 Kandidaten geladen sind
            // – auf einer HDD dauert das spürbar lange. Der Rest wird weiter geladen, damit
            // der Schema-Regler danach ohne neue Suche nach unten filtern kann.
            SuchErgebnisse.Clear();
            ErgebnisseSindSchemaAehnlich = true;   // Regler sofort einblenden
            float schwelle = (float)(AktuelleTrefferSchwelleProzent / 100.0);

            int gesamt = treffer.Count;
            int angezeigt = 0;
            var uhr = System.Diagnostics.Stopwatch.StartNew();

            // Vorausladen mit fester Fenstergrösse.
            //
            // Bis zu ProcessorCount Dekodierungen laufen gleichzeitig, abgewartet wird
            // aber streng der Reihe nach.
            //
            // Die Reihenfolge ist hier kein Schönheitsfehler, sondern die Zusage: Der
            // Kandidatensatz ist absteigend sortiert, die besten Treffer sollen zuerst
            // erscheinen. Ein einfaches Parallel.ForEach würde sie durcheinanderwürfeln.
            var vorauslader = ErzeugeVorauslader(treffer, token);

            for (int i = 0; i < gesamt; i++)
            {
                token.ThrowIfCancellationRequested();
                var t = treffer[i];
                var thumb = await vorauslader();

                var erg = new SuchErgebnis
                {
                    Path = t.Path,
                    DateiName = Path.GetFileName(t.Path),
                    ProzentText = $"{t.Score * 100f:F0} %",
                    Thumb = thumb
                };
                _alleSuchTreffer.Add((erg, t.Score));
                HatTrefferCache = true;

                if (t.Score >= schwelle)
                {
                    SuchErgebnisse.Add(erg);
                    angezeigt++;
                }

                int fertig = i + 1;
                SerieFortschritt = (int)abschnitt.Stelle((double)fertig / gesamt);
                double proSek = fertig / Math.Max(uhr.Elapsed.TotalSeconds, 0.001);
                int restSek = (int)Math.Ceiling((gesamt - fertig) / Math.Max(proSek, 0.001));

                // Sobald die Schwelle unterschritten ist, laufen nur noch Kandidaten für
                // den Regler ein – das ehrlich benennen, sonst wirkt es wie Stillstand.
                string was = t.Score >= schwelle
                    ? $"{abschnitt.Kopf}Lade Treffer… {angezeigt} angezeigt"
                    : $"{abschnitt.Kopf}Lade Reserve für den Regler… {fertig}/{gesamt}";

                string restText = FormatiereRestzeit(restSek);
                SucheStatus = restText.Length > 0 ? $"{was} – noch ~{restText}" : was;
            }
        }

        /// <summary>
        /// Zeigt aus dem geladenen Kandidatensatz (<see cref="_alleSuchTreffer"/>, absteigend
        /// sortiert) nur die Bilder ab der Schema-Slider-Schwelle. Wird beim Suchen und bei
        /// jeder Slider-Bewegung aufgerufen – ohne erneute Suche.
        /// </summary>
        private void RenderSchemaAehnlich()
        {
            HatTrefferCache = _alleSuchTreffer.Count > 0;
            SuchErgebnisse.Clear();
            double schwelleProzent = AktuelleTrefferSchwelleProzent;
            float min = (float)(schwelleProzent / 100.0);

            int gezeigt = 0;
            float niedrigster = 0f;
            float hoechsterVerworfen = -1f;
            foreach (var (erg, score) in _alleSuchTreffer)
            {
                if (score < min)
                {
                    // Liste ist absteigend → der erste Verworfene ist der höchste.
                    if (hoechsterVerworfen < 0f)
                    {
                        hoechsterVerworfen = score;
                    }

                    continue;
                }

                SuchErgebnisse.Add(erg);
                niedrigster = score;   // Liste ist absteigend → letzter Treffer = niedrigster
                gezeigt++;
            }

            // Abstand zwischen letztem Treffer und erstem verworfenen Bild. Je grösser
            // die Lücke, desto sauberer trennt die Schwelle — die Kennzahl zum Vergleich
            // von rohem und kalibriertem Modus.
            string luecke = gezeigt > 1 && hoechsterVerworfen >= 0f
                ? $", Lücke {(niedrigster - hoechsterVerworfen) * 100f:F0} Pkt."
                : string.Empty;

            string modus = SchemaKalibrierungAktiv
                ? $" [kalibriert, {SchemaKalibrierungKomponenten} PC]"
                : " [roh]";

            if (_ergebnisseSindFormNachHaltung)
            {
                _formErgebnisText = gezeigt <= 1
                    ? $"Keine Bilder mit ähnlicher Haltung ≥ {schwelleProzent:F0} %."
                    : $"{gezeigt} Bilder nach Haltung (≥ {schwelleProzent:F0} %, niedrigster {niedrigster * 100f:F0} %{luecke}).";
                ZeigeFormErgebnisText();

                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
                return;
            }

            // „Ähnliche Form" teilt die Trefferanzeige, hat aber einen eigenen Regler und
            // rechnet ohne Kalibrierung — der Modus-Hinweis oben gälte dort nicht.
            if (ErgebnisseSindFormAehnlich)
            {
                string art = _formPersonenfilterAktiv
                    ? $" [ohne Farbe, nur mit Person – {_formOhnePersonAusgeblendet} ohne Person ausgeblendet]"
                    : " [ohne Farbe]";

                if (_formRueckfallGrund.Length > 0)
                {
                    art += " " + _formRueckfallGrund;
                }

                SucheStatus = gezeigt <= 1
                    ? $"Keine form-ähnlichen Bilder ≥ {schwelleProzent:F0} %.{art}"
                    : $"{gezeigt} form-ähnliche Bilder (≥ {schwelleProzent:F0} %, niedrigster {niedrigster * 100f:F0} %{luecke}).{art}";

                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
                return;
            }

            SucheStatus = gezeigt <= 1
                ? $"Keine schema-ähnlichen Bilder ≥ {SchemaAehnlichkeitProzent:F0} %.{modus}"
                : $"{gezeigt} schema-ähnliche Bilder (≥ {SchemaAehnlichkeitProzent:F0} %, niedrigster {niedrigster * 100f:F0} %{luecke}).{modus}";

            CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
        }

        private bool CanExecuteErweiterteSerieSuche()
        {
            return SelectedBildchen != null
                && !string.IsNullOrEmpty(SelectedBildchen.BName)
                && AktuellerOrdnerIndiziert   // arbeitet ebenfalls auf dem Index
                && !SerieSucheLaeuft;
        }

        [RelayCommand(CanExecute = nameof(CanExecuteErweiterteSerieSuche), IncludeCancelCommand = true)]
        private async Task CommandExecuteErweiterteSerieSuche(CancellationToken token)
        {
            string? bildPfad = SelectedBildchen?.BName;
            if (string.IsNullOrEmpty(bildPfad))
            {
                return;
            }

            string? ordner = Path.GetDirectoryName(bildPfad);
            if (string.IsNullOrEmpty(ordner))
            {
                return;
            }

            await BrichAndereSuchenAbAsync(TrefferHerkunft.Serie);
            SuchErgebnisse.Clear();
            LeereTrefferCache(TrefferHerkunft.Serie);
            _suchFrageBild = bildPfad;
            CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            ErgebnisseSindSchemaAehnlich = false;   // andere Suche → Schema-Slider ausblenden
            SchliesseIndexOrdnerKarte();
            SucheStatus = $"Erweiterte Seriensuche für '{Path.GetFileName(bildPfad)}'…";
            SerieFortschritt = 0;
            SerieIndeterminate = false;   // echter %-Balken mit Restzeit
            SerieSucheLaeuft = true;

            // Meldet Prozent + geschätzte Restzeit aus der BFS-Schleife live in die
            // Statuszeile – dort schaut man beim Suchen hin. Der Report kommt aus dem
            // Hintergrund-Thread; per Dispatcher sicher auf den UI-Thread umgeleitet
            // (sonst wirft das Setzen von SucheStatus eine stille Cross-Thread-Exception).
            string basisName = Path.GetFileName(bildPfad);
            var dispatcher = System.Windows.Application.Current.Dispatcher;
            var fortschritt = new Progress<(int Prozent, int RestSekunden)>(p =>
            {
                dispatcher.Invoke(() =>
                {
                    SerieFortschritt = p.Prozent;
                    SucheStatus = p.RestSekunden > 0
                        ? $"Erweiterte Seriensuche für '{basisName}'… {p.Prozent} % – noch ~{p.RestSekunden} s"
                        : $"Erweiterte Seriensuche für '{basisName}'… {p.Prozent} %";
                });
            });

            try
            {
                await StelleClipBereitAsync();

                var treffer = await _bildAnalyse.SucheNachErweiterterSerieAsync(
                    ordner, bildPfad, minSim: 0.85f, fortschritt, token);

                // Karteileichen des Index aussortieren. Der Index behält Einträge zu
                // gelöschten oder weggeschobenen Dateien; ungefiltert standen sie hier
                // als schwarze, leere Kästchen zwischen den Treffern.
                treffer = NurVorhandene(treffer);

                if (treffer.Count <= 1)
                {
                    SucheStatus = "Keine erweiterte Serie gefunden – keine Kette visuell ähnlicher Bilder.";
                    return;
                }

                _letzteFrage = "Erweiterte Serie: " + Path.GetFileName(bildPfad);
                await ZeigeSerieTrefferAsync(treffer, token);

                SucheStatus = $"{treffer.Count} Bilder in erweiterter Serie (Kettensuche ≥ 85 %).";
                CommandExecuteTrefferUebernehmenCommand?.NotifyCanExecuteChanged();
            }
            catch (OperationCanceledException)
            {
                SucheStatus = "Erweiterte Seriensuche abgebrochen.";
            }
            catch (Exception ex)
            {
                SucheStatus = "Fehler bei erweiterter Seriensuche: " + ex.Message;
            }
            finally { SerieSucheLaeuft = false; }
        }

        /// <summary>
        /// Lädt die Thumbnails der Treffer nacheinander und fügt sie einzeln ein.
        /// Dabei zählt SerieFortschritt hoch und die Statuszeile zeigt „i/N … noch ~Xs".
        /// Diese Ladephase ist beim ersten Durchlauf der eigentlich lange, sichtbare
        /// Teil (jedes Bild muss dekodiert werden), daher liegt die Restzeit hier.
        /// </summary>
        private async Task ZeigeSerieTrefferAsync(
            System.Collections.Generic.IReadOnlyList<(string Path, float Score)> treffer, CancellationToken token)
        {
            ErgebnisseSindSchemaAehnlich = false;   // Serientreffer: nicht der Schema-Slider
            SerieIndeterminate = false;   // ab jetzt echter Prozent-Fortschritt
            SerieFortschritt = 0;

            int gesamt = treffer.Count;
            var uhr = System.Diagnostics.Stopwatch.StartNew();

            // Vorausladen wie bei den Schema-Kandidaten: mehrere Dekodierungen
            // gleichzeitig, abgewartet der Reihe nach – die Sortierung nach Ähnlichkeit
            // bleibt erhalten.
            var vorauslader = ErzeugeVorauslader(treffer, token);

            for (int i = 0; i < gesamt; i++)
            {
                token.ThrowIfCancellationRequested();
                var t = treffer[i];
                var thumb = await vorauslader();

                var erg = new SuchErgebnis
                {
                    Path = t.Path,
                    DateiName = Path.GetFileName(t.Path),
                    ProzentText = $"{t.Score * 100f:F0} %",
                    Thumb = thumb
                };
                _alleSuchTreffer.Add((erg, t.Score));
                SuchErgebnisse.Add(erg);

                int fertig = i + 1;
                SerieFortschritt = (int)(fertig * 100.0 / gesamt);

                // Restzeit aus bisheriger Ladegeschwindigkeit hochrechnen.
                double proSek = fertig / Math.Max(uhr.Elapsed.TotalSeconds, 0.001);
                int restSek = (int)Math.Ceiling((gesamt - fertig) / Math.Max(proSek, 0.001));
                string restText = FormatiereRestzeit(restSek);
                SucheStatus = restText.Length > 0
                    ? $"Lade Vorschaubilder… {fertig}/{gesamt} – noch ~{restText}"
                    : $"Lade Vorschaubilder… {fertig}/{gesamt}";
            }
        }

        #endregion

        #region Command Image Maximieren Toggle

        [RelayCommand]
        private void CommandExecuteImageMaximierenToggle()
        {
            IsImageMaximiert = !IsImageMaximiert;
        }

        #endregion

        #region Command Alle Bilder neu einlesen

        private bool CanExecuteCommandAlleBilderNeuEinlesen()
        {
            if (PrüfungLäuft)
            { return false; }

            return OcAufgabens.Any(x => x.BildFürLinks) || (AlterDropCount != OcAufgabens.Count);
        }

        [RelayCommand(CanExecute = nameof(CanExecuteCommandAlleBilderNeuEinlesen))]
        private async Task CommandExecuteAlleBilderNeuEinlesen()
        {
            // Pfad des zuletzt gewählten Bildes merken – nach dem Neu-Einlesen wieder auswählen.
            string? zuvorGewaehlt = SelectedBildchen?.BName;

            try
            {
                PrüfungLäuft = true;

                // Filter und Sortierung wieder scharf schalten. „In Liste übernehmen"
                // hatte beide abgeschaltet, damit die Trefferliste in ihrer Rangfolge
                // stehen bleibt. Ab hier gilt wieder die Explorer-Reihenfolge.
                //
                // Beim Filter zuweisen statt +=, sonst hinge das Prädikat nach jedem
                // Einlesen ein weiteres Mal daran.
                AufgabenView.Filter = PersonViewSource_Filter;
                AufgabenView.CustomSort = new NaturalStringComparer();

                // Vom zuletzt gewählten Bild ausgehen, nicht vom ursprünglich abgelegten.
                //
                // OnFileDrop zeigt den übergebenen Pfad sofort an und wählt ihn danach
                // aus. Mit DropDateiName sähe man beim Aktualisieren also kurz das alte
                // Drop-Bild aufblitzen und erst danach das Bild, bei dem man steht.
                //
                // Nur, wenn die Datei noch existiert und im selben Ordner liegt: Ein
                // bereits nach kein_Fav verschobenes Bild würde sonst den Unterordner
                // einlesen statt den eigentlichen.
                //
                // Ausnahme übernommene Trefferliste: Sie mischt Bilder aus vielen Ordnern,
                // und wer sich durch sie geklickt hat, steht beim gezeigten Bild — dessen
                // Ordner wird eingelesen, auch ein kein_Fav. Zurück zum ersten Ordner geht
                // über den Rechtsklick (CommandExecuteZurueckZumAusgangsordner).
                string startPfad = DropDateiName;

                if (!string.IsNullOrEmpty(zuvorGewaehlt)
                    && File.Exists(zuvorGewaehlt)
                    && (ListeIstUebernommen
                        || string.Equals(
                            Path.GetDirectoryName(zuvorGewaehlt),
                            Path.GetDirectoryName(DropDateiName),
                            StringComparison.OrdinalIgnoreCase)))
                {
                    startPfad = zuvorGewaehlt;
                }

                // OnFileDrop(string[] filepaths) neu initialisieren, um die Bilder neu einzulesen
                var dateien = new string[] { startPfad };

                // Derselbe Ordner wird neu eingelesen – Trefferliste bleibt gültig.
                await OnFileDrop(dateien, vomNutzer: false);
            }
            catch (Exception ex)
            {
                // Zweite Sicherung hinter der Ordnerprüfung in OnFileDrop.
                //
                // Dieser Befehl ist ein AsyncRelayCommand: Was hier hochkommt, wirft der
                // Befehl auf dem Oberflächen-Faden erneut, und weil die Anwendung keinen
                // DispatcherUnhandledException-Behandler hat, endet der Prozess. Beim
                // Neu-Einlesen sind Dateifehler aber der Normalfall — der Ordner liegt
                // auf einer Platte, die jemand anders gerade verändert. Ein Satz in der
                // Statuszeile ist die richtige Antwort darauf, kein Abbruch.
                LabelDropContent = "Neu-Einlesen fehlgeschlagen: " + ex.Message;
            }
            finally
            {
                PrüfungLäuft = false;
            }

            // Zuletzt gewähltes Bild wieder auswählen. OnFileDrop legt neue MeinBildchen-
            // Instanzen an, daher über den Pfad (BName) suchen statt über die Referenz.
            // Das Setzen von SelectedBildchen aktualisiert Anzeige und zentriert die Miniatur.
            var wieder = string.IsNullOrEmpty(zuvorGewaehlt)
                ? null
                : OcAufgabens.FirstOrDefault(
                    b => string.Equals(b.BName, zuvorGewaehlt, StringComparison.OrdinalIgnoreCase));

            if (wieder != null)
            {
                SelectedBildchen = wieder;
            }
            else if (OcAufgabens.Count > 0)
            {
                // Das zuletzt gewählte Bild ist nicht mehr da – etwa weil es gerade
                // verschoben wurde. Dann auf das erste Bild gehen, statt die Auswahl
                // stehen zu lassen: Sie zeigte sonst auf einen Eintrag, den es in der
                // neu eingelesenen Liste nicht mehr gibt.
                AufgabenView.MoveCurrentToFirst();
            }
        }

        /// <summary>
        /// Das zuletzt abgelegte oder angefahrene Bild — und damit der Anker für den
        /// geladenen Ordner (<c>GeladenerOrdner</c>).
        ///
        /// Das Notify ist keine Zierde: An diesem Ordner hängt, ob
        /// <c>BTN_OrdnerEineEbeneHoch</c> anklickbar ist. Ohne die Meldung wurde der Knopf
        /// nur dann neu bewertet, wenn nebenbei <c>PrüfungLäuft</c> umsprang — er hing an
        /// einem Ladevorgang statt an seiner eigenen Bedingung.
        /// </summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteOrdnerEineEbeneHochCommand))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteZurueckZumAusgangsordnerCommand))]
        public partial string DropDateiName { get; set; }

        [ObservableProperty]
        public partial int AlterDropCount { get; set; }

        /// <summary>
        /// True, solange die Liste aus „In Liste übernehmen" stammt und Bilder aus
        /// beliebigen Ordnern mischt. Dann zeigt das gewählte Bild oft einen anderen Ordner
        /// als <see cref="DropDateiName"/>, und „Ansicht aktualisieren" folgt dem Bild.
        /// Jedes Einlesen eines Ordners setzt es zurück.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AktualisierenHinweis))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteZurueckZumAusgangsordnerCommand))]
        public partial bool ListeIstUebernommen { get; set; }

        /// <summary>
        /// Das Bild, von dem aus man sich über Suchtreffer fortbewegt hat: gesetzt beim
        /// ersten „In Liste übernehmen" oder beim ersten Treffer, der einen anderen Ordner
        /// öffnet. Ein eigener Drop ist ein neuer Ausgangspunkt und leert es, ebenso der
        /// Rückweg selbst. Leer = kein Rückweg.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(AktualisierenHinweis))]
        [NotifyPropertyChangedFor(nameof(ZurueckZumAusgangsordnerText))]
        [NotifyPropertyChangedFor(nameof(AusgangsOrdner))]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteZurueckZumAusgangsordnerCommand))]
        public partial string AusgangsBildPfad { get; set; } = string.Empty;

        /// <summary>Ordner von <see cref="AusgangsBildPfad"/>, leer ohne Rückweg — Tooltip des Menüpunkts.</summary>
        public string AusgangsOrdner => string.IsNullOrEmpty(AusgangsBildPfad)
            ? string.Empty
            : Path.GetDirectoryName(AusgangsBildPfad) ?? string.Empty;

        /// <summary>Beschriftung des Rechtsklick-Eintrags an BTN_BilderAktualisieren.</summary>
        public string ZurueckZumAusgangsordnerText => string.IsNullOrEmpty(AusgangsOrdner)
            ? "Zurück zum Ausgangsordner"
            : $"Zurück zu „{Path.GetFileName(AusgangsOrdner)}“";

        /// <summary>Tooltip von BTN_BilderAktualisieren: was ein Klick einliest, und ob es einen Rückweg gibt.</summary>
        public string AktualisierenHinweis
        {
            get
            {
                string text = ListeIstUebernommen
                    ? "Ordner des gezeigten Bildes einlesen – die übernommene Trefferliste wird verlassen"
                    : "Alle Bilder neu einlesen";

                return string.IsNullOrEmpty(AusgangsOrdner)
                    ? text
                    : $"{text}\nRechtsklick: zurück zu „{Path.GetFileName(AusgangsOrdner)}“";
            }
        }

        // Nur wenn er woandershin führt: Im Ausgangsordner selbst, mit voller Liste,
        // wäre er ein zweites „Ansicht aktualisieren".
        private bool CanExecuteZurueckZumAusgangsordner()
            => !string.IsNullOrEmpty(AusgangsBildPfad)
               && (ListeIstUebernommen
                   || !string.Equals(AusgangsOrdner, GeladenerOrdner(), StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Rechtsklick auf BTN_BilderAktualisieren: zurück in den Ordner, von dem aus man
        /// sich über Suchtreffer fortbewegt hat (<see cref="AusgangsBildPfad"/>), mit dem
        /// Ausgangsbild gewählt. Die Trefferliste bleibt stehen.
        /// </summary>
        [RelayCommand(CanExecute = nameof(CanExecuteZurueckZumAusgangsordner))]
        private async Task CommandExecuteZurueckZumAusgangsordner()
        {
            if (PrüfungLäuft)
            {
                return;
            }

            string ziel = AusgangsBildPfad;
            try
            {
                PrüfungLäuft = true;

                // Wie beim Neu-Einlesen: Filter und Explorer-Reihenfolge wieder scharf.
                AufgabenView.Filter = PersonViewSource_Filter;
                AufgabenView.CustomSort = new NaturalStringComparer();

                await OnFileDrop(new[] { ziel }, vomNutzer: false);
            }
            catch (Exception ex)
            {
                // Begründung wie bei CommandExecuteAlleBilderNeuEinlesen: Statuszeile statt Absturz.
                LabelDropContent = "Zurück zum Ausgangsordner fehlgeschlagen: " + ex.Message;
            }
            finally
            {
                PrüfungLäuft = false;

                // Angekommen: Ab hier ist das wieder der Ausgangspunkt, kein Rückweg mehr.
                AusgangsBildPfad = string.Empty;
            }
        }

        #endregion

        #region Command Ordner der Anwendung öffnen
        private bool CanExecuteCommandOrdnerDerAnwendungÖffnen()
        {
            return true;
        }
        [RelayCommand(CanExecute = nameof(CanExecuteCommandOrdnerDerAnwendungÖffnen))]
        private void CommandExecuteOrdnerDerAnwendungÖffnen()
        {
            //  string anwendungsOrdner = AppDomain.CurrentDomain.BaseDirectory;
            try
            {
                //if (Directory.Exists(anwendungsOrdner))
                //{
                //    Process.Start(new ProcessStartInfo
                //    {
                //        FileName = anwendungsOrdner,
                //        UseShellExecute = true,
                //        Verb = "open"
                //    });
                //}


                string exePath = Environment.ProcessPath!;
                string exeDir = Path.GetDirectoryName(exePath)!;

                Process.Start(new ProcessStartInfo
                {
                    FileName = exeDir,
                    UseShellExecute = true
                });

            }
            catch
            {
                // bewusst ignoriert (oder Logging) 
            }


        #endregion
        }
    }
}





