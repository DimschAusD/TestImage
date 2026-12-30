using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using System;

namespace TestImage
{
    /// <summary>
    /// Eine Anzeige für alle langlaufenden Vorgänge.
    ///
    /// Abgleiche (Byte/SHA/Grau), Indexieren und Wasserzeichen-Lernen melden alle hierher;
    /// eigene Fortschrittsanzeigen je Vorgang gibt es nicht.
    ///
    /// <b>Diese Klasse ändert an den Vorgängen selbst nichts.</b> Sie liest nur die
    /// vorhandenen Eigenschaften und fasst sie zusammen. Damit kann nichts von dem
    /// verlorengehen, was die einzelnen Befehle tun.
    ///
    /// Dass immer nur <i>ein</i> Vorgang laufen kann, sichern die CanExecute-Prüfungen
    /// der schweren Befehle: <c>PrüfungLäuft</c> sperrt das Indexieren, <c>IndexLaeuft</c>
    /// sperrt die Abgleiche. Ohne diese Sperre müsste hier entschieden werden, welcher
    /// von zwei gleichzeitigen Vorgängen angezeigt wird — und der andere liefe unsichtbar
    /// weiter.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>
        /// <c>PrüfungLäuft</c>, aber ohne das blosse Anzeigen eines Bildes.
        ///
        /// Der Schalter bedeutet zweierlei. Die langen Vorgänge setzen ihn — Byte- und
        /// SHA-Abgleich, Grau-Abgleich, Verschieben aller Bilder. <b>Das Laden des
        /// gerade gewählten Bildes setzt ihn aber auch</b>, in beiden Zweigen von
        /// <c>CommandExecuteKleinesBildGrossesBildLaden</c>.
        ///
        /// Ohne diese Unterscheidung blitzte der Fortschrittsstreifen in der Kopfleiste
        /// bei jedem Pfeildruck auf, mit „Prüfe Bilder …" und laufender Schraffur — für
        /// einen Vorgang von Millisekunden, der seine eigene Anzeige hat:
        /// <c>PGB_BildLadenStufen</c> neben der Ampel.
        ///
        /// Der Streifen ist für das gedacht, was dauert und was man abbrechen können soll.
        /// </summary>
        private bool PruefungOhneBildladen =>
            PrüfungLäuft && !CommandExecuteKleinesBildGrossesBildLadenCommand.IsRunning;

        /// <summary>True, solange irgendein langlaufender Vorgang arbeitet.</summary>
        public bool AufgabeLäuft => IndexLaeuft || PruefungOhneBildladen || WasserzeichenAufgabeLäuft || IsKopierenLäuft;

        /// <summary>
        /// Für das Taskleisten-Symbol: alles aus <see cref="AufgabeLäuft"/>, dazu die
        /// Dubletten-Vorgänge (Ordner einlesen, Suche, Papierkorb).
        ///
        /// Eigene Eigenschaft statt die Dubletten in <see cref="AufgabeLäuft"/> zu
        /// nehmen: Daran hängen auch der Warte-Ring, das Fensterwackeln und die Sperre
        /// von „Meldung schliessen" — eine lange Suche im Netz hätte den Ring über dem
        /// Bild stundenlang laufen lassen und ihn damit als Blockade-Anzeige entwertet.
        /// </summary>
        public bool TaskleisteLäuft => AufgabeLäuft || IsDublettenAufgabeLäuft;

        /// <summary>
        /// Fortschritt für das Taskleisten-Symbol in Prozent. Ein Vorgang aus
        /// <see cref="AufgabeLäuft"/> hat Vorrang, sonst der Dubletten-Vorgang. Dessen
        /// Maximum wechselt (Promille bei der Suche, Stückzahl beim Einlesen und
        /// Löschen); unbestimmt heisst 0, dann läuft die Schraffur.
        /// </summary>
        public double TaskleisteFortschritt =>
            AufgabeLäuft ? AufgabeFortschritt
            : !IsDublettenAufgabeLäuft || DublettenFortschrittUnbestimmt || DublettenFortschrittMax <= 0 ? 0
            : 100.0 * DublettenFortschritt / DublettenFortschrittMax;

        /// <summary>
        /// Es wird auf etwas gewartet — anders als bei <see cref="AufgabeLäuft"/> zählt
        /// hier das Laden des Bildes mit.
        ///
        /// Dass die beiden sich unterscheiden, ist Absicht. Der Fortschrittsstreifen der
        /// Kopfleiste zeigt nur, was dauert und was man abbrechen kann; nähme er das
        /// Bildladen dazu, blitzte er bei jedem Pfeildruck auf (Begründung bei
        /// <see cref="PruefungOhneBildladen"/>). Die Vollbildansicht hat aber weder diesen
        /// Streifen noch <c>PGB_BildLadenStufen</c> — dort steht das Bild auf einer
        /// langsamen Platte kommentarlos still, und genau dafür ist der Warte-Indikator da.
        ///
        /// Vom Bildladen zählt nur, was man am Bild merkt: <see cref="BildWartenSichtbar"/>
        /// statt des ganzen Ladebefehls. Bewertung, Kantendichte und Dateiprüfung laufen
        /// nach dem scharfen Bild weiter und hielten den Indikator sonst über einem
        /// fertigen Bild am Laufen.
        /// </summary>
        public bool WartenLäuft =>
            AufgabeLäuft
            || BildWartenSichtbar
            || OrdnerEinlesenLäuft
            || OriginalBildLädt;

        /// <summary>
        /// True, solange ein abgelegter Ordner eingelesen wird (<c>OnFileDrop</c>).
        ///
        /// Der Vorgang hatte bis dahin keine Anzeige: Er setzt weder <c>PrüfungLäuft</c>
        /// noch <c>IndexLaeuft</c>, läuft aber je nach Laufwerk ein bis zwei Sekunden.
        /// Zu sehen war in dieser Zeit nichts als das alte Bild — auf einem Netz- oder
        /// Wechsellaufwerk sah das aus, als sei die Ablage ins Leere gegangen.
        ///
        /// Bewusst nicht in <see cref="AufgabeLäuft"/>: Der Fortschrittsstreifen der
        /// Kopfleiste zeigt nur, was man abbrechen kann, und das Einlesen kann man
        /// nicht abbrechen. Es gehört zum Warten, nicht zu den Aufgaben.
        /// </summary>
        [ObservableProperty]
        public partial bool OrdnerEinlesenLäuft { get; set; }

        partial void OnOrdnerEinlesenLäuftChanged(bool value) =>
            OnPropertyChanged(nameof(WartenLäuft));

        /// <summary>
        /// Hängt <see cref="WartenLäuft"/> an das Bildladen. Aufruf aus dem Konstruktor.
        ///
        /// <c>IsRunning</c> meldet sich am Befehl selbst, nicht am ViewModel — ohne dieses
        /// Weiterreichen erführe die Oberfläche nie, dass ein Ladevorgang begonnen oder
        /// geendet hat.
        /// </summary>
        private void WarteAnzeigeAnkoppeln()
        {
            CommandExecuteKleinesBildGrossesBildLadenCommand.PropertyChanged += (_, e) =>
            {
                // Leerer Name heisst „alles hat sich geändert" – dann gilt es auch hier.
                if (string.IsNullOrEmpty(e.PropertyName)
                    || e.PropertyName == nameof(IAsyncRelayCommand.IsRunning))
                {
                    OnPropertyChanged(nameof(WartenLäuft));

                    // Die Pfeile fragen IsRunning ab (PruefungOhneBildladen). Ein
                    // veralteter Lauf endet, ohne PrüfungLäuft anzufassen — ohne diese
                    // Meldung blieben die Knöpfe auf dem alten Stand.
                    CommandExecuteBildLinksCommand.NotifyCanExecuteChanged();
                    CommandExecuteBildNachRechtsCommand.NotifyCanExecuteChanged();
                }
            };
        }

        /// <summary>Fortschritt des laufenden Vorgangs in Prozent, 0 … 100.</summary>
        public double AufgabeFortschritt
        {
            get
            {
                if (IndexLaeuft)
                {
                    return IndexFortschritt;
                }

                if (WasserzeichenAufgabeLäuft)
                {
                    return WasserzeichenFortschritt;
                }

                // Eine Quelle für alle Prüfbefehle: Jede Prüfung meldet an
                // PercentageValueVerschieben.
                if (PruefungOhneBildladen)
                {
                    return PercentageValueVerschieben;
                }

                // Zuletzt: Das Kopieren liest nur und sperrt deshalb nichts. Startet
                // daneben ein anderer Vorgang, zeigt die Leiste solange den.
                return IsKopierenLäuft ? KopierFortschritt : 0;
            }
        }

        /// <summary>
        /// True, solange es keinen zählbaren Fortschritt gibt — in der Anlaufphase des
        /// Indexierens, in der CLIP seine Modelle lädt, und bis zur ersten Stückmeldung
        /// der übrigen Vorgänge. Der Balken läuft dann als Schraffur durch, statt bei
        /// null zu stehen und wie ein Hänger auszusehen.
        ///
        /// Ausnahmen je Vorgang gibt es hier keine: Auch das Wasserzeichen-Lernen meldet
        /// Zählbares (<see cref="WasserzeichenFortschritt"/>) und läuft über dieselbe Regel.
        /// </summary>
        public bool AufgabeUnbestimmt => AufgabeLäuft && AufgabeFortschritt <= 0;

        /// <summary>Statustext des laufenden Vorgangs.</summary>
        public string AufgabeText
        {
            get
            {
                if (IndexLaeuft)
                {
                    // Einzeilig und abgeschnitten: Der Ordner steht hinten, damit ein langer
                    // Name die Restzeit nicht verdrängt.
                    return IndexLaufOrdner.Length > 0
                        ? $"{IndexFortschrittText} – {IndexLaufOrdner}"
                        : IndexFortschrittText;
                }

                if (WasserzeichenAufgabeLäuft)
                {
                    return WasserzeichenStatus;
                }

                if (PruefungOhneBildladen)
                {
                    // Keine Zahl nennen, solange keine da ist. Text und Balken müssen
                    // beide aus AufgabeFortschritt lesen — greift der Text auf eine
                    // andere Quelle (ProzentAbgleich, PercentageValueVerschieben),
                    // läuft der Balken als Schraffur, während daneben „0 %" steht.
                    return AufgabeUnbestimmt
                        ? "Prüfe Bilder …"
                        : $"Prüfe Bilder … {AufgabeFortschritt:F0} %";
                }

                return IsKopierenLäuft ? KopierText : string.Empty;
            }
        }

        /// <summary>
        /// True, wenn der laufende Vorgang abgebrochen werden kann. Alle langlaufenden
        /// Befehle sind mit <c>IncludeCancelCommand</c> gebaut, das trifft also zu —
        /// die Eigenschaft blendet den Knopf aber sauber aus, wenn nichts läuft.
        /// </summary>
        public bool AufgabeAbbrechbar => AufgabeLäuft && FindeAbbruch() is not null;

        private bool CanExecuteAufgabeAbbrechen() => AufgabeLäuft;

        /// <summary>Bricht den gerade laufenden Vorgang ab, welcher es auch sei.</summary>
        [RelayCommand(CanExecute = nameof(CanExecuteAufgabeAbbrechen))]
        private void CommandExecuteAufgabeAbbrechen()
        {
            var abbruch = FindeAbbruch();
            if (abbruch is not null && abbruch.CanExecute(null))
            {
                abbruch.Execute(null);
            }
        }

        /// <summary>
        /// Sucht den Abbrechen-Befehl des laufenden Vorgangs.
        ///
        /// Gefragt wird nach <c>IsRunning</c> des jeweiligen Befehls, nicht nach den
        /// Zustandsschaltern: <c>PrüfungLäuft</c> wird von einem knappen Dutzend Befehle
        /// gesetzt, und nur der tatsächlich laufende darf abgebrochen werden.
        /// </summary>
        private System.Windows.Input.ICommand? FindeAbbruch()
        {
            if (CommandExecuteOrdnerIndexierenCommand.IsRunning)
            {
                return CommandExecuteOrdnerIndexierenCancelCommand;
            }

            if (CommandExecuteOrdnerBaumIndexierenCommand.IsRunning)
            {
                return CommandExecuteOrdnerBaumIndexierenCancelCommand;
            }

            if (CommandExecuteWasserzeichenMaskeLernenCommand.IsRunning)
            {
                return CommandExecuteWasserzeichenMaskeLernenCancelCommand;
            }

            if (CommandExecuteSuchenGleichesBildByteVergleichCommand.IsRunning)
            {
                return CommandExecuteSuchenGleichesBildByteVergleichCancelCommand;
            }

            if (CommandExecuteAlleBilderMiteinanderAufByteGleichheitPrüfenCommand.IsRunning)
            {
                return CommandExecuteAlleBilderMiteinanderAufByteGleichheitPrüfenCancelCommand;
            }

            if (CommandExecuteAlleBilderSHA256AbgleichPrüfenCommand.IsRunning)
            {
                return CommandExecuteAlleBilderSHA256AbgleichPrüfenCancelCommand;
            }

            if (CommandExecuteSuchenUngefährGleichesBildCommand.IsRunning)
            {
                return CommandExecuteSuchenUngefährGleichesBildCancelCommand;
            }

            if (CommandExecuteAlleBilderInsKeinFavVerschiebenCommand.IsRunning)
            {
                return CommandExecuteAlleBilderInsKeinFavVerschiebenCancelCommand;
            }

            if (CommandExecuteDoppelteAblegenCommand.IsRunning)
            {
                return CommandExecuteDoppelteAblegenCancelCommand;
            }

            // Zuletzt, in derselben Rangfolge wie Text und Balken: Abgebrochen wird, was
            // die Leiste gerade zeigt.
            if (CommandExecuteAlleBilderKopierenNachCommand.IsRunning)
            {
                return CommandExecuteAlleBilderKopierenNachCancelCommand;
            }

            return null;
        }

        /// <summary>
        /// Meldet der Oberfläche, dass sich die zusammengefassten Werte geändert haben.
        /// Wird aus den <c>On…Changed</c>-Haken der Quelleigenschaften gerufen.
        /// </summary>
        private void MeldeAufgabeGeaendert()
        {
            OnPropertyChanged(nameof(AufgabeLäuft));
            OnPropertyChanged(nameof(WartenLäuft));
            OnPropertyChanged(nameof(AufgabeFortschritt));
            OnPropertyChanged(nameof(AufgabeUnbestimmt));
            OnPropertyChanged(nameof(AufgabeText));
            OnPropertyChanged(nameof(AufgabeAbbrechbar));
            MeldeTaskleisteGeaendert();
            CommandExecuteAufgabeAbbrechenCommand.NotifyCanExecuteChanged();
        }

        private void MeldeTaskleisteGeaendert()
        {
            OnPropertyChanged(nameof(TaskleisteLäuft));
            OnPropertyChanged(nameof(TaskleisteFortschritt));
            AktualisiereWachHalten();
        }

        /// <summary>
        /// Zwei Schalter auf dieselbe Eigenschaft: MNI_WindowsWachHalten im Rechtsklickmenü
        /// des Index-Knopfs, direkt unter „Ordner samt Unterordnern indexieren", und
        /// CHK_WindowsWachHalten in den Einstellungen (BTN_Einstellungen). Bleibt über den
        /// Neustart hinaus stehen.
        /// </summary>
        [ObservableProperty]
        public partial bool WindowsWachHalten { get; set; } = Einstellungen.WindowsWachHalten;

        partial void OnWindowsWachHaltenChanged(bool value)
        {
            Einstellungen.WindowsWachHalten = value;

            // Auch mitten in einem Lauf: Ausschalten gibt Windows sofort frei.
            AktualisiereWachHalten();
        }

        /// <summary>
        /// Windows wach halten, solange irgendein langer Vorgang läuft — dieselbe Bedingung
        /// wie das Taskleisten-Symbol, also auch die Dubletten-Vorgänge — sofern
        /// <see cref="WindowsWachHalten"/> an ist. Begründung bei <see cref="WachHalter"/>.
        ///
        /// Kommt die Meldung aus einem Hintergrundfaden, wird in den UI-Faden umgeleitet und
        /// der Zustand dort frisch gelesen, nicht der Wert von damals mitgegeben: Sonst
        /// könnte ein verspätetes „läuft" ein schon gemeldetes „fertig" überholen, und
        /// Windows bliebe wach.
        /// </summary>
        private void AktualisiereWachHalten()
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            if (dispatcher is not null && !dispatcher.CheckAccess())
            {
                dispatcher.BeginInvoke(new Action(AktualisiereWachHalten));
                return;
            }

            WachHalter.Setze(WindowsWachHalten && TaskleisteLäuft);
        }

        partial void OnPrüfungLäuftChanged(bool value) => MeldeAufgabeGeaendert();
        partial void OnIndexLaeuftChanged(bool value)
        {
            OnPropertyChanged(nameof(OrdnerBrauchtIndexText));
            MeldeAufgabeGeaendert();
        }
        partial void OnIndexFortschrittChanged(double value) => MeldeAufgabeGeaendert();
        partial void OnIndexFortschrittTextChanged(string value) => MeldeAufgabeGeaendert();
        partial void OnIndexLaufOrdnerChanged(string value) => MeldeAufgabeGeaendert();
        partial void OnPercentageValueVerschiebenChanged(double value) => MeldeAufgabeGeaendert();
        partial void OnWasserzeichenAufgabeLäuftChanged(bool value)
        {
            OnPropertyChanged(nameof(WasserzeichenUnbestimmt));
            MeldeAufgabeGeaendert();
        }
        partial void OnWasserzeichenStatusChanged(string value) => MeldeAufgabeGeaendert();
        partial void OnIsDublettenAufgabeLäuftChanged(bool value) => MeldeTaskleisteGeaendert();
        partial void OnDublettenFortschrittChanged(int value) => MeldeTaskleisteGeaendert();
        partial void OnDublettenFortschrittMaxChanged(int value) => MeldeTaskleisteGeaendert();
        partial void OnDublettenFortschrittUnbestimmtChanged(bool value) => MeldeTaskleisteGeaendert();
    }
}
