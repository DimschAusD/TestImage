using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace TestImage
{
    /// <summary>
    /// „Alle kopieren nach …" im Rechtsklickmenü der Miniaturleiste (CTM_MiniaturBilder).
    ///
    /// „Alle" heisst: was die Leiste zeigt. Ein gesetzter Filter zählt mit, weggelegte
    /// (rote) Bilder gehören dazu. Die Originale bleiben, wo sie sind, und im Ziel wird
    /// nie etwas überschrieben.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>
        /// Eigenes Flag statt <c>PrüfungLäuft</c>: Das setzt auch jedes Bildladen, und zwar
        /// am Ende auf false. Beim Weiterblättern während des Kopierens verschwände sonst
        /// die Fortschrittsanzeige samt Abbrechen, obwohl noch kopiert wird.
        /// </summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(CommandExecuteAlleBilderKopierenNachCommand))]
        public partial bool IsKopierenLäuft { get; set; }

        /// <summary>Fortschritt des Kopierens in Prozent, 0 … 100.</summary>
        [ObservableProperty]
        public partial double KopierFortschritt { get; set; }

        /// <summary>Text neben dem Balken, etwa „Kopiere Bilder … 12 von 80".</summary>
        [ObservableProperty]
        public partial string KopierText { get; set; } = string.Empty;

        partial void OnIsKopierenLäuftChanged(bool value) => MeldeAufgabeGeaendert();
        partial void OnKopierFortschrittChanged(double value) => MeldeAufgabeGeaendert();
        partial void OnKopierTextChanged(string value) => MeldeAufgabeGeaendert();

        /// <summary>Zuletzt gewähltes Ziel dieser Sitzung — dort beginnt der nächste Dialog.</summary>
        private string? _letztesKopierZiel;

        private bool CanExecuteAlleBilderKopierenNach()
            => !IsKopierenLäuft && OcAufgabens.Count > 0;

        [RelayCommand(CanExecute = nameof(CanExecuteAlleBilderKopierenNach), IncludeCancelCommand = true)]
        private async Task CommandExecuteAlleBilderKopierenNach(CancellationToken token)
        {
            // Momentaufnahme: Wer während des Kopierens filtert oder einen anderen Ordner
            // öffnet, ändert damit nicht, was kopiert wird.
            var bilder = AufgabenView.Cast<MeinBildchen>()
                .Where(b => !string.IsNullOrEmpty(b.BName))
                .ToList();

            if (bilder.Count == 0)
            {
                LabelDropContent = "Die Leiste zeigt gerade kein Bild – es gibt nichts zu kopieren.";
                return;
            }

            var dlg = new Microsoft.Win32.OpenFolderDialog
            {
                Title = $"{AnzahlBilder(bilder.Count)} kopieren nach – Zielordner wählen",
                InitialDirectory = _letztesKopierZiel ?? GeladenerOrdner() ?? string.Empty
            };

            if (dlg.ShowDialog() != true)
            {
                return;
            }

            string ziel = dlg.FolderName;
            _letztesKopierZiel = ziel;

            string meldung = string.Empty;
            var ergebnis = new KopierErgebnis();

            KopierFortschritt = 0;
            KopierText = $"Kopiere Bilder … 0 von {bilder.Count}";
            IsKopierenLäuft = true;

            var fortschritt = new Progress<int>(erledigt =>
            {
                KopierText = $"Kopiere Bilder … {erledigt} von {bilder.Count}";
                KopierFortschritt = 100.0 * erledigt / bilder.Count;
            });

            try
            {
                await Task.Run(() => KopiereBilderAsync(bilder, ziel, ergebnis, fortschritt, token), token);
                meldung = KopierMeldung(ergebnis, ziel);
            }
            catch (OperationCanceledException)
            {
                meldung = $"Kopieren abgebrochen – {AnzahlBilder(ergebnis.Kopiert)} schon nach „{ziel}“ kopiert.";
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                meldung = $"Kopieren nach „{ziel}“ angehalten, {AnzahlBilder(ergebnis.Kopiert)} kopiert: {ex.Message}";
            }
            finally
            {
                // Erst das Flag, dann die Meldung: Solange eine Aufgabe läuft, lässt sich
                // die Meldungskarte nicht schliessen.
                IsKopierenLäuft = false;
                KopierFortschritt = 0;
                KopierText = string.Empty;
                LabelDropContent = meldung;
            }
        }

        private static string AnzahlBilder(int anzahl) => anzahl == 1 ? "1 Bild" : $"{anzahl} Bilder";

        private static string KopierMeldung(KopierErgebnis e, string ziel)
        {
            string meldung = $"{AnzahlBilder(e.Kopiert)} nach „{ziel}“ kopiert.";

            if (e.Umbenannt > 0)
            {
                meldung += $" {e.Umbenannt} davon mit Nummer im Namen, weil dort schon ein anderes Bild so heisst.";
            }

            if (e.SchonDa > 0)
            {
                meldung += $" {e.SchonDa} lagen dort schon und wurden ausgelassen.";
            }

            if (e.Fehler > 0)
            {
                meldung += $" {e.Fehler} nicht kopiert (gesperrt, gelöscht oder kein Zugriff).";
            }

            return meldung;
        }

        /// <summary>Zählerstände eines Laufs. Eigene Klasse, damit sie auch nach einem Abbruch noch dastehen.</summary>
        internal sealed class KopierErgebnis
        {
            public int Kopiert;
            public int Umbenannt;
            public int SchonDa;
            public int Fehler;
        }

        /// <summary>
        /// Kopiert der Reihe nach. Läuft im Hintergrund und meldet höchstens alle 100 ms:
        /// Viele kleine Dateien überschwemmten die Oberfläche sonst mit Meldungen.
        ///
        /// Ein einzelnes Bild, das sich nicht kopieren lässt, hält den Lauf nicht auf. Ein
        /// volles Ziel schon — dort scheiterte jedes weitere genauso.
        /// </summary>
        internal static async Task KopiereBilderAsync(
            IReadOnlyList<MeinBildchen> bilder, string ziel, KopierErgebnis ergebnis,
            IProgress<int> fortschritt, CancellationToken token)
        {
            var takt = Stopwatch.StartNew();

            for (int i = 0; i < bilder.Count; i++)
            {
                token.ThrowIfCancellationRequested();

                // Den Pfad erst jetzt lesen: Wer währenddessen weiter aussortiert, hat das
                // Bild inzwischen vielleicht verschoben.
                string quelle = bilder[i].BName;

                try
                {
                    string? zielDatei = await FreierZielnameAsync(quelle, ziel, token);

                    if (zielDatei is null)
                    {
                        ergebnis.SchonDa++;
                    }
                    else
                    {
                        File.Copy(quelle, zielDatei, overwrite: false);
                        ergebnis.Kopiert++;

                        if (!string.Equals(Path.GetFileName(zielDatei), Path.GetFileName(quelle), StringComparison.OrdinalIgnoreCase))
                        {
                            ergebnis.Umbenannt++;
                        }
                    }
                }
                catch (Exception ex) when ((ex is IOException && !IstZielVoll(ex)) || ex is UnauthorizedAccessException)
                {
                    ergebnis.Fehler++;
                }

                if (takt.ElapsedMilliseconds >= 100)
                {
                    fortschritt.Report(i + 1);
                    takt.Restart();
                }
            }
        }

        /// <summary>
        /// Unter welchem Namen die Datei im Ziel landet: ihrem eigenen, oder „Name (2)",
        /// wenn dort schon ein anderes Bild so heisst. <c>null</c>, wenn genau dieses Bild
        /// schon da liegt — auch dann, wenn Quelle und Ziel derselbe Ordner sind.
        ///
        /// Verglichen wird der Inhalt, nicht nur die Grösse: Beim zweiten Lauf ins selbe
        /// Ziel soll nichts doppelt ankommen, aber auch kein anderes Bild wegfallen.
        /// </summary>
        private static async Task<string?> FreierZielnameAsync(string quelle, string ziel, CancellationToken token)
        {
            string name = Path.GetFileNameWithoutExtension(quelle);
            string endung = Path.GetExtension(quelle);
            string kandidat = Path.Combine(ziel, name + endung);
            string? prüfwertQuelle = null;

            for (int nummer = 2; File.Exists(kandidat); nummer++)
            {
                if (string.Equals(Path.GetFullPath(kandidat), Path.GetFullPath(quelle), StringComparison.OrdinalIgnoreCase))
                {
                    return null;
                }

                if (new FileInfo(kandidat).Length == new FileInfo(quelle).Length)
                {
                    prüfwertQuelle ??= await MieneServices.GetFileHashSHA256Async(quelle, token);

                    if (prüfwertQuelle == await MieneServices.GetFileHashSHA256Async(kandidat, token))
                    {
                        return null;
                    }
                }

                kandidat = Path.Combine(ziel, $"{name} ({nummer}){endung}");
            }

            return kandidat;
        }

        /// <summary>ERROR_DISK_FULL oder ERROR_HANDLE_DISK_FULL.</summary>
        private static bool IstZielVoll(Exception ex) => (ex.HResult & 0xFFFF) is 112 or 39;
    }
}
