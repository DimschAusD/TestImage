using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.Input;

namespace TestImage
{
    /// <summary>
    /// Doppelte ablegen: Von jeder Gruppe byte-gleicher Dateien bleibt die jüngste stehen,
    /// die älteren wandern in den Unterordner „Doppelt".
    ///
    /// <b>Warum die jüngste bleibt.</b> So hat es der Nutzer festgelegt. „Alter" heisst
    /// hier Erstellzeit der Datei an ihrem Ort: Eine Kopie erbt die Änderungszeit des
    /// Originals, bekommt aber eine eigene Erstellzeit — nur daran lassen sich zwei
    /// byte-gleiche Dateien überhaupt zeitlich unterscheiden. Bei gleicher Erstellzeit
    /// entscheidet die Änderungszeit, danach der Name.
    ///
    /// <b>Eigenständig.</b> Der Befehl rechnet die Prüfwerte selbst, statt auf das Ergebnis
    /// von „Doppelte im ganzen Ordner finden" zu bauen. Zwischen beiden kann von Hand
    /// gelöscht oder verschoben worden sein; ein gemerktes Ergebnis wäre dann veraltet.
    /// Nach dem Finden ist die Liste ohnehin auf die Doppelten geschrumpft — das Rechnen
    /// kostet dann kaum etwas. Auf einem ganzen Ordner tut er beides in einem Zug.
    ///
    /// Verschoben wird wie bei „alle ins kein_Fav": Das Bild bleibt in der Liste und
    /// wird als weggelegt markiert (rot); ↑ holt es aus der Ablage zurück.
    /// </summary>
    public partial class AufgabeViewModel
    {
        /// <summary>Name der Ablage für ältere Doppel, wie in <see cref="AussortiertOrdner"/>.</summary>
        private const string DoppeltOrdner = "Doppelt";

        private bool CanExecuteDoppelteAblegen()
            => OcAufgabens.Count > 1 && !PrüfungLäuft && !IndexLaeuft;

        [RelayCommand(CanExecute = nameof(CanExecuteDoppelteAblegen), IncludeCancelCommand = true)]
        private async Task CommandExecuteDoppelteAblegen(CancellationToken token)
        {
            var sw = Stopwatch.StartNew();
            string ergebnis = string.Empty;

            try
            {
                PrüfungLäuft = true;
                ergebnis = await MeTa_DoppelteAblegenAsync(token);
            }
            catch (OperationCanceledException)
            {
                ergebnis = "Doppelte ablegen abgebrochen — schon Verschobenes bleibt in „Doppelt“.";
            }
            catch (Exception ex)
            {
                Debug.WriteLine(ex);
                ergebnis = "Doppelte ablegen: " + ex.Message;
            }
            finally
            {
                PrüfungLäuft = false;
                PercentageValueVerschieben = 0.0;
                LabelDropContent = ergebnis + "  (" + sw.Elapsed.TotalSeconds.ToString("F2") + " Sek)";
                AufgabenView.Refresh();
                UpdateAlleBilderVerschoben();
            }
        }

        /// <returns>Die Meldung für die Statuszeile.</returns>
        private async Task<string> MeTa_DoppelteAblegenAsync(CancellationToken token)
        {
            DateTime started = DateTime.Now;
            IProgress<CLProgressStückzahl> fortschritt = new Progress<CLProgressStückzahl>(p =>
            {
                PercentageValueVerschieben = p.Percent;
                LabelDropContent = "Rest " + p.Restzeit + "  ( " + p.StückPerSecond.ToString("F0") + " Stk/Sek )";
            });

            // Nur, was noch nicht weggelegt ist und auf der Platte liegt. Bereits rote
            // Bilder liegen schon in einer Ablage — sie gehören nicht noch einmal sortiert.
            var kandidaten = OcAufgabens
                .Where(b => !b.BildFürLinks && !string.IsNullOrEmpty(b.BName) && File.Exists(b.BName))
                .ToList();

            // ---------- Prüfwerte ----------
            var prüfwerte = new ConcurrentDictionary<MeinBildchen, string>();
            int erledigt = 0;
            int gesamt = kandidaten.Count * 2;   // Rechnen und Verschieben als je eine Hälfte

            await Parallel.ForEachAsync(
                kandidaten,
                new ParallelOptions { MaxDegreeOfParallelism = MultiByteParallelGleichheit ? Environment.ProcessorCount : 1, CancellationToken = token },
                async (bild, ct) =>
                {
                    try
                    {
                        prüfwerte[bild] = await MieneServices.GetFileHashSHA256Async(bild.BName, ct);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        // Gesperrt oder inzwischen weg: kein Prüfwert, also in keiner Gruppe.
                    }

                    fortschritt.Report(new CLProgressStückzahl(started, gesamt, Interlocked.Increment(ref erledigt), false));
                });

            // ---------- Gruppen: jüngste bleibt, ältere gehen ----------
            var namensfolge = new NaturalStringComparer();

            var gruppen = prüfwerte
                .GroupBy(p => p.Value, p => p.Key)
                .Where(g => g.Count() > 1)
                .Select(g => g
                    .OrderByDescending(b => File.GetCreationTimeUtc(b.BName))
                    .ThenByDescending(b => File.GetLastWriteTimeUtc(b.BName))
                    .ThenBy(b => b.BName, namensfolge)
                    .ToList())
                .ToList();

            if (gruppen.Count == 0)
            {
                return "Keine Doppelten gefunden — nichts verschoben.";
            }

            var älter = gruppen.SelectMany(g => g.Skip(1)).ToList();
            erledigt = kandidaten.Count;
            gesamt = kandidaten.Count + älter.Count;

            int verschoben = 0;
            var übersprungen = new List<string>();

            foreach (var bild in älter)
            {
                token.ThrowIfCancellationRequested();

                string quelle = bild.BName;
                string? zielOrdner = DoppeltZielFür(quelle);

                if (zielOrdner is null)
                {
                    // Liegt schon in „Doppelt" — dort ist es bereits richtig abgelegt.
                    fortschritt.Report(new CLProgressStückzahl(started, gesamt, ++erledigt, false));
                    continue;
                }

                string ziel = Path.Combine(zielOrdner, Path.GetFileName(quelle));

                // Nichts überschreiben: Ein gleichnamiges Bild in „Doppelt" ist ein anderes.
                if (File.Exists(ziel))
                {
                    übersprungen.Add(quelle);
                    fortschritt.Report(new CLProgressStückzahl(started, gesamt, ++erledigt, false));
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(zielOrdner);
                    await MieneServices.CopyAndDeleteFileAsync(quelle, ziel, token);

                    // Nur bei Erfolg das Modell ändern, wie bei „alle ins kein_Fav".
                    bild.BName = ziel;
                    bild.BildFürLinks = true;
                    verschoben++;
                    OnPropertyChanged(nameof(CountBildchenFürLinks));
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    übersprungen.Add(quelle);
                }

                fortschritt.Report(new CLProgressStückzahl(started, gesamt, ++erledigt, false));
            }

            string meldung = $"{verschoben} ältere Doppel aus {gruppen.Count} Gruppen nach „Doppelt“ verschoben, die jüngste Datei jeder Gruppe bleibt.";

            if (übersprungen.Count > 0)
            {
                meldung += $" {übersprungen.Count} nicht verschoben (gesperrt oder gleichnamige Datei in „Doppelt“).";
            }

            return meldung;
        }

        /// <summary>
        /// Der „Doppelt"-Ordner zu einer Datei: neben ihr im Künstlerordner. Liegt sie in
        /// einer der Ablagen (kein_Fav, KI_Fehler …), dann neben dieser Ablage, nicht darin —
        /// sonst entstünde „kein_Fav\Doppelt". <c>null</c>, wenn sie schon in „Doppelt" liegt.
        /// </summary>
        private static string? DoppeltZielFür(string datei)
        {
            string? ordner = Path.GetDirectoryName(datei);
            if (string.IsNullOrEmpty(ordner))
            {
                return null;
            }

            string ordnerName = Path.GetFileName(ordner);

            if (string.Equals(ordnerName, DoppeltOrdner, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            if (AussortiertOrdner.Contains(ordnerName, StringComparer.OrdinalIgnoreCase))
            {
                string? künstlerOrdner = Path.GetDirectoryName(ordner);
                return string.IsNullOrEmpty(künstlerOrdner) ? null : Path.Combine(künstlerOrdner, DoppeltOrdner);
            }

            return Path.Combine(ordner, DoppeltOrdner);
        }
    }
}
