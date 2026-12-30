using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TestImage.Bildersuche;

namespace TestImage
{
    /// <summary>
    /// Dubletten-Ordner auf einem per USB angeschlossenen Handy.
    ///
    /// Gewählt wird über denselben „Wählen …"-Knopf; der Dialog nimmt dafür auch
    /// Geräte-Ordner an. Die Ansicht arbeitet dann mit einem lokalen Spiegel
    /// (<see cref="HandySpiegel"/>), der vor jedem Einlesen und jeder Suche mit dem
    /// Handy abgeglichen wird. Gelöscht wird auf dem Handy selbst.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>True, wenn der Dubletten-Ordner ein Handy-Spiegel ist.</summary>
        [ObservableProperty]
        public partial bool IstDublettenOrdnerHandy { get; set; }

        /// <summary>
        /// Ordner auf dem Handy, wie der Explorer ihn nennt („Dieser PC\Mein Handy\…").
        /// Leer, wenn der Dubletten-Ordner kein Handy-Spiegel ist. Im Pfadfeld steht
        /// der Spiegel auf dem PC; diese Zeile sagt, wo tatsächlich gelöscht wird.
        /// </summary>
        [ObservableProperty]
        public partial string DublettenHandyAnzeige { get; set; } = string.Empty;

        /// <summary>
        /// Gerade wird vom Handy kopiert — Schritt 1, vor dem eigentlichen Einlesen oder
        /// Vergleichen. Färbt den Balken um und treibt den eigenen Verlauf.
        /// </summary>
        [ObservableProperty]
        public partial bool IsHandyKopierenAktiv { get; set; }

        /// <summary>Zum laufenden oder letzten Lauf gehört ein Verlauf des Kopierens.</summary>
        [ObservableProperty]
        public partial bool IsHandyKopierVerlaufVorhanden { get; set; }

        /// <summary>
        /// Kopierrate in MB/s. Getrennt von <see cref="DublettenLeserate"/>: Das Kabel ist
        /// weit langsamer als die Platte, in einem gemeinsamen Verlauf läge das Kopieren
        /// flach auf der Nulllinie.
        /// </summary>
        [ObservableProperty]
        public partial double HandyKopierRate { get; set; }

        /// <summary>Überschrift des Kopierverlaufs; nach dem Kopieren mit Menge, Dauer und Mittelwert.</summary>
        [ObservableProperty]
        public partial string HandyKopierTitel { get; set; } = KopierTitel;

        private const string KopierTitel = "1 · Vom Handy kopieren";

        #region Speicherplatz der Handykopien

        /// <summary>Es liegen Handykopien auf dem PC. Gilt für alle Handy-Ordner, nicht nur für den gewählten.</summary>
        [ObservableProperty]
        public partial bool IsHandyKopienVorhanden { get; set; }

        /// <summary>Belegter Platz aller Handykopien, z. B. „8,66 GB".</summary>
        [ObservableProperty]
        public partial string HandyKopienGroesse { get; set; } = string.Empty;

        /// <summary>Freier Platz daneben, z. B. „· auf C: noch 36,80 GB frei". Leer, wenn nicht feststellbar.</summary>
        [ObservableProperty]
        public partial string HandyKopienFrei { get; set; } = string.Empty;

        [ObservableProperty]
        public partial string HandyKopienTooltip { get; set; } = string.Empty;

        /// <summary>Zählt hoch je Messung; eine überholte Messung verwirft damit ihr Ergebnis.</summary>
        private int _handyKopienStand;

        /// <summary>
        /// Misst den Platz der Handykopien neu, im Hintergrund. Nötig beim Öffnen der Ansicht
        /// und nach allem, was Kopien anlegt oder wegräumt.
        /// </summary>
        private async void MissHandyKopien()
        {
            int stand = ++_handyKopienStand;
            var platz = await Task.Run(HandySpiegel.MissPlatz);

            if (stand != _handyKopienStand)
                return;

            HandyKopienGroesse = GroesseText(platz.Bytes);
            HandyKopienFrei = platz.FreiBytes >= 0
                ? $"· auf {HandySpiegel.Laufwerk} noch {GroesseText(platz.FreiBytes)} frei"
                : string.Empty;
            HandyKopienTooltip =
                (platz.Dateien == 1 ? "1 Datei" : $"{platz.Dateien} Dateien") + " in " + HandySpiegel.Wurzel
                + "\n\nVerglichen wird auf dem PC, deshalb liegt dort eine Kopie jeder Handy-Datei."
                + "\nSie bleibt liegen, damit beim nächsten Mal nur Neues kopiert wird."
                + "\n\nPlatz gebraucht? Der Ordner lässt sich im Explorer löschen, auf dem Handy ändert das nichts."
                + "\nVorsicht nur bei Dateien, die auf dem Handy schon weg sind: Dann ist das hier die letzte Kopie."
                + "\nFrei wird der Platz erst, wenn auch der Papierkorb geleert ist.";
            IsHandyKopienVorhanden = platz.Dateien > 0;
        }

        /// <summary>Zeigt den Ordner aller Handykopien im Explorer.</summary>
        [RelayCommand]
        private void CommandExecuteHandyKopienZeigen()
        {
            try
            {
                Process.Start(new ProcessStartInfo(HandySpiegel.Wurzel) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                DublettenStatus = "Ordner mit den Handykopien lässt sich nicht öffnen: " + ex.Message;
            }
        }

        #endregion

        private void BeginneHandyKopierVerlauf()
        {
            HandyKopierRate = 0;
            HandyKopierTitel = KopierTitel;
            IsHandyKopierVerlaufVorhanden = true;
            IsHandyKopierenAktiv = true;

            // Ein früherer Verlauf des Vergleichs gehört nicht zu diesem Lauf.
            IsDublettenVergleichVerlaufVorhanden = false;
            IsLoeschVerlaufVorhanden = false;
            IsDublettenLeserateVorhanden = false;
            IsDublettenLeserateSichtbar = true;
        }

        private void BeendeHandyKopierVerlauf(long bytes, TimeSpan dauer)
        {
            if (!IsHandyKopierenAktiv)
                return;

            IsHandyKopierenAktiv = false;

            string zeit = dauer.TotalMinutes >= 1
                ? $"{(int)dauer.TotalMinutes}:{dauer.Seconds:00} min"
                : $"{dauer.TotalSeconds:0} s";

            // Unter einer Sekunde ist die Rate reines Rauschen.
            if (bytes > 0 && dauer.TotalSeconds >= 1)
                HandyKopierTitel = $"{KopierTitel} – {GroesseText(bytes)} in {zeit}, "
                                   + $"im Schnitt {bytes / 1024.0 / 1024.0 / dauer.TotalSeconds:0} MB/s";
        }

        private void AktualisiereHandyZustand()
        {
            var beschreibung = HandySpiegel.LiesBeschreibung(DublettenOrdner);
            IstDublettenOrdnerHandy = beschreibung is not null;
            DublettenHandyAnzeige = beschreibung?.Anzeige ?? string.Empty;
        }

        /// <summary>
        /// Ordnerdialog für den Dubletten-Ordner. Nimmt neben gewöhnlichen Ordnern auch
        /// einen Ordner auf dem Handy an („Dieser PC\Mein Handy\…") und richtet dafür
        /// den Spiegel ein.
        /// </summary>
        /// <returns>Der einzutragende Ordner, null bei Abbruch.</returns>
        private string? WähleDublettenOrdner()
        {
            var besitzer = Application.Current?.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                           ?? Application.Current?.MainWindow;
            IntPtr fenster = besitzer is null ? IntPtr.Zero : new WindowInteropHelper(besitzer).Handle;

            HandyZugriff.OrdnerWahl? wahl;
            try
            {
                wahl = HandyZugriff.WähleOrdner(
                    fenster,
                    "Dubletten-Ordner wählen — hieraus wird gelöscht (auch auf einem per USB angeschlossenen Handy)",
                    IstDublettenOrdnerHandy ? null : OrdnerOderLeer(DublettenOrdner) ?? AktuellerBildOrdner());
            }
            catch (Exception ex)
            {
                DublettenStatus = "Ordnerauswahl fehlgeschlagen: " + ex.Message;
                return null;
            }

            if (wahl is null)
                return null;

            if (wahl.Dateisystempfad is not null)
                return wahl.Dateisystempfad;

            try
            {
                return HandySpiegel.Einrichten(wahl);
            }
            catch (Exception ex)
            {
                DublettenStatus = "Handy-Ordner konnte nicht übernommen werden: " + ex.Message;
                return null;
            }
        }

        /// <summary>
        /// Gleicht den Handy-Spiegel ab, bevor eingelesen oder gesucht wird. Meldet über
        /// Status und Balken der Ansicht.
        /// </summary>
        /// <returns>
        /// False, wenn das Handy nicht erreichbar war oder abgebrochen wurde; der Status
        /// nennt dann den Grund.
        /// </returns>
        private async Task<bool> GleicheHandySpiegelAbAsync(string ordner, CancellationToken token)
        {
            var uhr = Stopwatch.StartNew();
            var kopierUhr = new Stopwatch();
            bool alleDateitypen = DublettenAlleDateitypen;
            HandySpiegel.AbgleichStand stand = default;

            var fortschritt = new Progress<HandySpiegel.AbgleichStand>(p =>
            {
                stand = p;
                DublettenStatus = p.Grund.Length == 0 ? p.Text : $"{p.Text} — {p.Grund}";
                DublettenEinlesenHinweis = p.Text;

                if (p.Promille is not int promille)
                {
                    DublettenFortschrittUnbestimmt = true;
                    return;
                }

                if (!kopierUhr.IsRunning)
                {
                    kopierUhr.Start();
                    BeginneHandyKopierVerlauf();

                    // Kopien können jetzt unter gleichem Pfad ausgetauscht werden.
                    Ansichten.DateiVorschau.Leeren();
                    DublettenStatusAuskunft =
                        "Verglichen wird auf dem PC, deshalb werden fehlende Dateien zuerst vom Handy kopiert."
                        + (alleDateitypen
                            ? "\n„Alle Dateitypen“ ist eingeschaltet — deshalb auch Videos, Apps, Archive und Dokumente."
                            : string.Empty)
                        + "\nWas schon auf dem PC liegt, wird nicht noch einmal kopiert.";
                }

                HandyKopierRate = p.MbProSekunde ?? 0;

                DublettenFortschrittUnbestimmt = false;
                DublettenFortschrittMax = 1000;
                DublettenFortschritt = promille;
                DublettenRestzeit = SchaetzeRestzeit(kopierUhr.Elapsed, promille, 1000);
            });

            try
            {
                var (kopiert, gesamt) = await HandySpiegel.AbgleichenAsync(
                    ordner, DublettenMitUnterordnern, alleDateitypen, fortschritt, token);

                Debug.WriteLine($"[Handy] Abgleich: {kopiert} von {gesamt} kopiert, {uhr.ElapsedMilliseconds} ms");
                return true;
            }
            catch (HandyNichtErreichbarException ex)
            {
                DublettenStatus = ex.Message;
                return false;
            }
            catch (HandyKopiePasstNichtException ex)
            {
                DublettenStatus = ex.Message;
                return false;
            }
            catch (OperationCanceledException)
            {
                // Hier statt beim Aufrufer: Nur hier steht fest, wie viel schon da ist.
                DublettenStatus = stand.ZuKopieren == 0
                    ? "Abgebrochen — es wurde nichts vom Handy kopiert."
                    : $"Kopieren abgebrochen — {stand.Kopiert} von {stand.ZuKopieren} Dateien sind auf dem PC. "
                      + "Beim nächsten Einlesen oder Suchen geht es mit dem Rest weiter.";
                return false;
            }
            finally
            {
                BeendeHandyKopierVerlauf(stand.Bytes, kopierUhr.Elapsed);
                MissHandyKopien();
                DublettenStatusAuskunft = null;
                DublettenRestzeit = string.Empty;
                DublettenFortschritt = 0;
                DublettenFortschrittUnbestimmt = true;
            }
        }

        /// <summary>
        /// Löschlauf für einen Handy-Spiegel: Original auf dem Handy endgültig weg, die
        /// Spiegelkopie in den Papierkorb. Eigene Rückfrage, weil die des gewöhnlichen
        /// Löschens „in den Papierkorb verschieben" verspräche — für das Handy stimmt
        /// das nicht.
        /// </summary>
        private async Task LöscheAufDemHandyAsync(
            List<Bildersuche.ByteDublettenTreffer> zuLoeschen, string spiegelOrdner,
            string namensWarnung, CancellationToken token)
        {
            string anzeige = HandySpiegel.LiesBeschreibung(spiegelOrdner)?.Anzeige ?? spiegelOrdner;

            var antwort = MessageBox.Show(
                $"{zuLoeschen.Count} Dublette(n) auf dem Handy löschen?\n\n"
                + anzeige + "\n\n"
                + "ACHTUNG — auf dem Handy gibt es keinen Papierkorb:\n"
                + "Dort sind die Dateien sofort weg.\n"
                + "Als Sicherung kommt die Kopie jeder Datei vom PC in den Papierkorb.\n\n"
                + $"Es werden {DublettenMarkierteGroesseText} frei.\n"
                + "Der Referenzbestand bleibt unangetastet."
                + namensWarnung + "\n\n"
                + "Zurückholen geht so: Papierkorb auf dem Desktop öffnen, die Dateien\n"
                + "markieren, Rechtsklick, „Wiederherstellen\" — sie landen im Spiegelordner\n"
                + spiegelOrdner + "\n"
                + "Von dort zieht man sie im Explorer zurück aufs Handy.",
                "Byte-Duplikate auf dem Handy löschen",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning,
                MessageBoxResult.No);

            if (antwort != MessageBoxResult.Yes)
                return;

            IsDublettenAufgabeLäuft = true;
            DublettenFortschritt = 0;
            DublettenFortschrittMax = zuLoeschen.Count;
            DublettenFortschrittUnbestimmt = true;
            DublettenRestzeit = string.Empty;
            DublettenStatus = "Handy wird gelesen …";

            int erledigt = 0;
            int weg = 0;
            int fehler = 0;
            int verändert = 0;
            var uhr = Stopwatch.StartNew();

            try
            {
                using var sitzung = await HandySpiegel.LöschSitzung.ÖffnenAsync(spiegelOrdner, token);

                DublettenFortschrittUnbestimmt = false;
                DublettenStatus = $"Wird auf dem Handy gelöscht … 0 von {zuLoeschen.Count}";

                // Erst jetzt: Das Lesen des Handys davor stünde im Verlauf als Nulllinie.
                BeginneLöschVerlauf();

                foreach (var treffer in zuLoeschen)
                {
                    token.ThrowIfCancellationRequested();

                    try
                    {
                        // Sicherheitsnetz wie beim gewöhnlichen Löschen: nie ohne Gegenstück.
                        if (!System.IO.File.Exists(treffer.ReferenzDatei))
                        {
                            fehler++;
                        }
                        else
                        {
                            await sitzung.LöscheAsync(treffer.DublettenDatei);
                            treffer.IstGeloescht = true;
                            treffer.IstMarkiert = false;
                            weg++;
                            _löschAnzahl++;
                        }
                    }
                    catch (OperationCanceledException)
                    {
                        throw;
                    }
                    catch (System.IO.FileNotFoundException)
                    {
                        fehler++;
                    }
                    catch (System.IO.IOException ex) when (ex is not HandyNichtErreichbarException)
                    {
                        fehler++;
                        verändert++;
                    }
                    catch
                    {
                        fehler++;
                    }

                    DublettenFortschritt = ++erledigt;
                    DublettenStatus = $"Wird auf dem Handy gelöscht … {erledigt} von {zuLoeschen.Count}" + LöschRateZusatz();
                    DublettenRestzeit = SchaetzeRestzeit(uhr.Elapsed, erledigt, zuLoeschen.Count);
                }

                string gründe = verändert == 0
                    ? "Referenzdatei fehlt oder Datei nicht mehr auf dem Handy"
                    : $"{verändert} davon auf dem Handy seit dem Kopieren verändert oder gesperrt — Suche wiederholen";

                DublettenStatus = (fehler == 0
                    ? $"{weg} Dublette(n) auf dem Handy gelöscht, die Kopien liegen im Papierkorb."
                    : $"{weg} auf dem Handy gelöscht, {fehler} übersprungen ({gründe}).")
                    + LöschSchnittZusatz();
            }
            catch (HandyNichtErreichbarException ex)
            {
                DublettenStatus = (weg > 0 ? $"{weg} Dublette(n) gelöscht, dann abgebrochen. " : string.Empty) + ex.Message;
            }
            catch (OperationCanceledException)
            {
                DublettenStatus = $"Abgebrochen — {weg} Dublette(n) bereits auf dem Handy gelöscht.";
            }
            catch (Exception ex)
            {
                DublettenStatus = (weg > 0 ? $"{weg} Dublette(n) gelöscht, dann " : string.Empty)
                                  + "Fehler beim Löschen auf dem Handy: " + ex.Message;
            }
            finally
            {
                BeendeLöschVerlauf();
                DublettenRestzeit = string.Empty;
                DublettenFortschritt = 0;
                DublettenFortschrittUnbestimmt = false;
                MeldeMarkierungGeaendert();
                AktualisiereÜbersichtsZähler();
                IsDublettenAufgabeLäuft = false;

                if (weg > 0)
                    LeereGleichstand();

                PruefeDublettenOrdnerLeer();
                MissHandyKopien();
            }
        }
    }
}
