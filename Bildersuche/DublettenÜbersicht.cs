using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;

namespace TestImage.Bildersuche
{
    /// <summary>Wie eine Datei in der Übersicht dasteht.</summary>
    public enum ÜbersichtsZustand
    {
        /// <summary>Liegt im Dubletten-Ordner und hat ein Gegenstück im Bestand.</summary>
        Vorhanden,

        /// <summary>
        /// Liegt nur im Bestand — im selben Bestandsordner wie mindestens ein Treffer.
        /// Das sind die Lücken: Folge 7 bis 12, wenn 1 bis 6 schon kopiert sind.
        /// </summary>
        FehltHier,

        /// <summary>Liegt nur im Dubletten-Ordner, ohne Gegenstück. Bleibt beim Löschen liegen.</summary>
        NurHier
    }

    /// <summary>
    /// Kopf einer Gruppe: ein Ordner im Bestand („Serie A — 6 von 12 hier") oder, für
    /// Dateien ohne Gegenstück, ein Ordner auf der Löschseite.
    /// </summary>
    public sealed partial class ÜbersichtsGruppe : ObservableObject
    {
        public string Titel { get; init; } = string.Empty;

        /// <summary>Voller Ordnerpfad, für den Tooltip.</summary>
        public string Pfad { get; init; } = string.Empty;

        /// <summary>True = Gruppe aus dem Bestand mit Treffern; false = Dateien ohne Gegenstück.</summary>
        public bool IstBestandsordner { get; init; }

        /// <summary>Die Zeilen der Gruppe in Anzeigereihenfolge — zugleich die Kästchen im Kopf.</summary>
        public List<ÜbersichtsZeile> Zeilen { get; } = new();

        /// <summary>
        /// Nur Bestandsordner haben Lücken. Keine Obergrenze mehr: Die Leiste hält ihre
        /// Breite und macht bei vielen Dateien aus den Kästchen Streifen (KästchenLeiste).
        /// Ohne Lücke keine Leiste — ein durchgehend grüner Balken liest sich wie ein
        /// Fortschrittsbalken bei 100 %, und es bleibt offen, 100 % wovon.
        /// </summary>
        public bool KästchenSichtbar => IstBestandsordner && Zeilen.Count > 0 && !IstVollständig;

        /// <summary>An Stelle der Leiste: „keine Lücke".</summary>
        public bool VollständigSichtbar => IstBestandsordner && IstVollständig;

        /// <summary>
        /// Jede Zeile liegt hier und keine ist gelöscht. Wird mit dem Untertitel neu
        /// bestimmt; nach einem Löschlauf kehrt die Leiste deshalb mit grauen Feldern zurück.
        /// </summary>
        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(KästchenSichtbar))]
        [NotifyPropertyChangedFor(nameof(VollständigSichtbar))]
        public partial bool IstVollständig { get; set; }

        /// <summary>
        /// „6 von 12 hier · 1,4 GB". Kein fester Text: Nach einem Löschlauf zählt
        /// <see cref="AktualisiereUntertitel"/> neu, ohne die Liste neu aufzubauen —
        /// das liesse die Bildlaufleiste nach oben springen.
        /// </summary>
        [ObservableProperty]
        public partial string Untertitel { get; set; } = string.Empty;

        public void AktualisiereUntertitel()
        {
            if (!IstBestandsordner)
            {
                // Der Ordner heisst oft wie sein Gegenstück im Bestand („Serie A" auf
                // beiden Seiten). Der Untertitel sagt deshalb ausdrücklich, welche Seite
                // das ist.
                Untertitel = Zeilen.Count == 1
                    ? "1 Datei nur hier, ohne Gegenstück im Bestand"
                    : $"{Zeilen.Count} Dateien nur hier, ohne Gegenstück im Bestand";
                return;
            }

            // Gezählt wird je Bestandsdatei, nicht je Zeile: Zwei Kopien derselben
            // Folge machen aus „6 von 12" nicht „7 von 12".
            var hier = Zeilen
                .Where(z => z.Treffer is { IstGeloescht: false })
                .ToList();

            int bestandHier = hier
                .Select(z => z.Treffer!.ReferenzDatei)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            int bestandGesamt = Zeilen
                .Select(z => z.Treffer?.ReferenzDatei ?? z.Pfad)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            int gelöscht = Zeilen.Count(z => z.Treffer is { IstGeloescht: true });

            IstVollständig = Zeilen.All(z => z.Zustand == ÜbersichtsZustand.Vorhanden
                                             && z.Treffer is { IstGeloescht: false });

            long bytes = hier.Sum(z => z.Treffer!.GroesseBytes);

            Untertitel = $"{bestandHier} von {bestandGesamt} hier"
                         + (bytes > 0 ? $" · {LesbareGroesse(bytes)}" : string.Empty)
                         + (gelöscht > 0 ? $" · {gelöscht} gelöscht" : string.Empty);
        }

        private static string LesbareGroesse(long bytes) => bytes >= 1024L * 1024 * 1024
            ? $"{bytes / 1024.0 / 1024.0 / 1024.0:0.0} GB"
            : bytes >= 1024 * 1024
                ? $"{bytes / 1024.0 / 1024.0:0.0} MB"
                : $"{bytes / 1024.0:0} KB";
    }

    /// <summary>Eine Zeile der Übersicht.</summary>
    public sealed class ÜbersichtsZeile
    {
        public ÜbersichtsGruppe Gruppe { get; init; } = null!;

        public ÜbersichtsZustand Zustand { get; init; }

        /// <summary>Der Treffer dahinter — nur bei <see cref="ÜbersichtsZustand.Vorhanden"/>.</summary>
        public ByteDublettenTreffer? Treffer { get; init; }

        /// <summary>
        /// Die Datei, die diese Zeile meint: bei „vorhanden" und „nur hier" die auf der
        /// Löschseite, bei „fehlt hier" die im Bestand.
        /// </summary>
        public string Pfad { get; init; } = string.Empty;

        public string Name => Path.GetFileName(Pfad);

        /// <summary>Grauer Zusatz hinter dem Namen; leer, wenn es nichts anzumerken gibt.</summary>
        public string Hinweis { get; init; } = string.Empty;

        /// <summary>Nur „nur hier": Die Datei war gesperrt und wurde gar nicht verglichen.</summary>
        public bool IstGesperrt { get; init; }

        public string GroesseText => Treffer?.GroesseText ?? string.Empty;

        public string Tooltip => Zustand switch
        {
            ÜbersichtsZustand.Vorhanden => $"{Treffer!.DublettenDatei}\nim Bestand: {Treffer.ReferenzDatei}",
            ÜbersichtsZustand.FehltHier => $"Fehlt hier, liegt im Bestand:\n{Pfad}",
            _ => Pfad
        };
    }

    /// <summary>
    /// Baut aus einem Suchlauf die Übersicht: je Bestandsordner mit Treffern alle seine
    /// Dateien, ob hier vorhanden oder nicht, und danach, was hier ohne Gegenstück liegt.
    ///
    /// Die fehlenden Dateien kommen nur aus Bestandsordnern, in denen mindestens ein
    /// Treffer liegt. Ein Referenzordner wie „C:\Bilder" mit zehntausend Dateien
    /// liefert so nicht zehntausend „fehlt hier"-Zeilen, sondern genau die Lücken der
    /// Serien, von denen schon etwas kopiert ist.
    ///
    /// Kein Plattenzugriff: Beide Dateilisten hat der Suchlauf schon gesammelt.
    /// </summary>
    internal static class DublettenÜbersicht
    {
        internal static List<ÜbersichtsGruppe> Erstelle(
            IReadOnlyList<ByteDublettenTreffer> treffer,
            IReadOnlyList<string> alleKandidaten,
            IReadOnlyList<string> alleReferenzen,
            IReadOnlyCollection<string> nichtLesbar,
            IComparer<string> namensVergleich)
        {
            var vergleich = StringComparer.OrdinalIgnoreCase;
            var gruppen = new List<ÜbersichtsGruppe>();

            // --- Bestandsordner mit Treffern ---
            var trefferJeReferenz = treffer
                .Where(t => t.IstBestaetigt)
                .GroupBy(t => t.ReferenzDatei, vergleich)
                .ToDictionary(g => g.Key, g => g.ToList(), vergleich);

            var bestandsordner = new HashSet<string>(
                trefferJeReferenz.Keys.Select(OrdnerVon), vergleich);

            // Alle Bestandsdateien dieser Ordner — auch die Gegenstücke selbst, falls
            // eines nicht in der Liste stünde.
            var dateienJeOrdner = new Dictionary<string, HashSet<string>>(vergleich);

            foreach (string datei in alleReferenzen.Concat(trefferJeReferenz.Keys))
            {
                string ordner = OrdnerVon(datei);
                if (!bestandsordner.Contains(ordner))
                    continue;

                if (!dateienJeOrdner.TryGetValue(ordner, out var menge))
                    dateienJeOrdner[ordner] = menge = new HashSet<string>(vergleich);

                menge.Add(datei);
            }

            foreach (string ordner in dateienJeOrdner.Keys.OrderBy(o => o, namensVergleich))
            {
                var gruppe = new ÜbersichtsGruppe
                {
                    Titel = OrdnerName(ordner),
                    Pfad = ordner,
                    IstBestandsordner = true
                };

                foreach (string referenz in dateienJeOrdner[ordner]
                             .OrderBy(d => Path.GetFileName(d), namensVergleich))
                {
                    if (!trefferJeReferenz.TryGetValue(referenz, out var kopien))
                    {
                        gruppe.Zeilen.Add(new ÜbersichtsZeile
                        {
                            Gruppe = gruppe,
                            Zustand = ÜbersichtsZustand.FehltHier,
                            Pfad = referenz,
                            // Kurz: Sechs Lücken untereinander lesen sich sonst wie ein
                            // Textblock. Wo die Datei liegt, sagt der Tooltip.
                            Hinweis = "fehlt hier"
                        });
                        continue;
                    }

                    foreach (var t in kopien.OrderBy(k => k.DublettenDateiName, namensVergleich))
                    {
                        gruppe.Zeilen.Add(new ÜbersichtsZeile
                        {
                            Gruppe = gruppe,
                            Zustand = ÜbersichtsZustand.Vorhanden,
                            Treffer = t,
                            Pfad = t.DublettenDatei,
                            Hinweis = HinweisVorhanden(t)
                        });
                    }
                }

                gruppe.AktualisiereUntertitel();
                gruppen.Add(gruppe);
            }

            // --- Löschseite ohne Gegenstück ---
            var getroffen = new HashSet<string>(treffer.Select(t => t.DublettenDatei), vergleich);
            var gesperrt = new HashSet<string>(nichtLesbar, vergleich);

            foreach (var ordnerGruppe in alleKandidaten
                         .Where(k => !getroffen.Contains(k))
                         .GroupBy(OrdnerVon, vergleich)
                         .OrderBy(g => g.Key, namensVergleich))
            {
                var gruppe = new ÜbersichtsGruppe
                {
                    Titel = OrdnerName(ordnerGruppe.Key),
                    Pfad = ordnerGruppe.Key,
                    IstBestandsordner = false
                };

                foreach (string datei in ordnerGruppe.OrderBy(d => Path.GetFileName(d), namensVergleich))
                {
                    bool istGesperrt = gesperrt.Contains(datei);

                    gruppe.Zeilen.Add(new ÜbersichtsZeile
                    {
                        Gruppe = gruppe,
                        Zustand = ÜbersichtsZustand.NurHier,
                        Pfad = datei,
                        IstGesperrt = istGesperrt,

                        // Gesperrt heisst ungeprüft, nicht „ohne Gegenstück" — genau
                        // so steht es auch in der Statuszeile nach der Suche.
                        Hinweis = istGesperrt
                            ? "gesperrt, nicht geprüft"
                            : "kein Gegenstück, bleibt liegen"
                    });
                }

                gruppe.AktualisiereUntertitel();
                gruppen.Add(gruppe);
            }

            return gruppen;
        }

        /// <summary>Flache, gruppierte Ansicht für die ListBox.</summary>
        internal static ListCollectionView AlsAnsicht(IEnumerable<ÜbersichtsGruppe> gruppen)
        {
            var ansicht = new ListCollectionView(gruppen.SelectMany(g => g.Zeilen).ToList());
            ansicht.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ÜbersichtsZeile.Gruppe)));
            return ansicht;
        }

        /// <summary>
        /// Der abweichende Name gehört dazu: Sortiert wird nach dem Bestand, und eine
        /// „Kopie (2)" zwischen Folge 3 und 4 sähe sonst wie ein Sortierfehler aus.
        /// </summary>
        private static string HinweisVorhanden(ByteDublettenTreffer t)
        {
            var teile = new List<string>();

            if (!string.Equals(t.DublettenDateiName, t.ReferenzDateiName, StringComparison.OrdinalIgnoreCase))
                teile.Add($"im Bestand: {t.ReferenzDateiName}");

            if (t.PruefungHinweis.Length > 0)
                teile.Add(t.PruefungHinweis);

            return string.Join(" · ", teile);
        }

        private static string OrdnerVon(string datei) => Path.GetDirectoryName(datei) ?? string.Empty;

        private static string OrdnerName(string ordner)
        {
            string name = Path.GetFileName(ordner.TrimEnd(Path.DirectorySeparatorChar));
            return name.Length > 0 ? name : ordner;
        }
    }

    /// <summary>
    /// Beispieldaten für den XAML-Designer (nur über d: eingebunden). Gruppiert wie zur
    /// Laufzeit, damit Köpfe, Kästchen und alle drei Zeilenzustände sichtbar sind.
    /// </summary>
    public sealed class DublettenÜbersichtDesignDaten : ListCollectionView
    {
        public DublettenÜbersichtDesignDaten()
            : base(Erzeuge())
        {
            GroupDescriptions.Add(new PropertyGroupDescription(nameof(ÜbersichtsZeile.Gruppe)));
        }

        private static System.Collections.IList Erzeuge()
        {
            const string bestand = @"D:\Serien\Serie A";
            const string hier = @"C:\Downloads\Serie A";

            var treffer = Enumerable.Range(1, 6)
                .Select(n => new ByteDublettenTreffer
                {
                    DublettenDatei = $@"{hier}\Folge {n}.mkv",
                    ReferenzDatei = $@"{bestand}\Folge {n}.mkv",
                    GroesseBytes = 230_000_000 + n * 1_500_000,
                    IstGeloescht = n == 2,
                    IstMarkiert = n != 2
                })
                .ToList();

            var referenzen = Enumerable.Range(1, 12).Select(n => $@"{bestand}\Folge {n}.mkv").ToList();
            var kandidaten = treffer.Select(t => t.DublettenDatei).Append($@"{hier}\Making-of.mkv").ToList();

            var gruppen = DublettenÜbersicht.Erstelle(
                treffer, kandidaten, referenzen, Array.Empty<string>(), new NaturalStringComparer(Sortierweise.WindowsExplorer));

            return gruppen.SelectMany(g => g.Zeilen).ToList();
        }
    }
}
