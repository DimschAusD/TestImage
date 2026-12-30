using System;
using System.IO;
using System.Text.Json;

namespace TestImage
{
    /// <summary>
    /// Die wenigen Schalter, die eine Sitzung überdauern sollen.
    ///
    /// Aufgebaut wie <see cref="Bildersuche.IndexOrdnerVerzeichnis"/>: eine kleine
    /// JSON-Datei im <see cref="Datenordner"/>, im Speicher gehalten und beim Ändern
    /// geschrieben. Sie beschreibt, wie dieser Rechner bedient wird, und hat bei den
    /// Bildern nichts verloren — beim Verschieben eines Bilderordners soll sie nicht
    /// mitwandern.
    ///
    /// Alles andere bleibt bewusst draussen: Schwellen und Filter gehören zum
    /// jeweiligen Suchlauf und sollen beim nächsten Start wieder auf ihrem Standard
    /// stehen.
    /// </summary>
    internal static class Einstellungen
    {
        internal const string DateiName = "einstellungen.json";

        private static Inhalt? _inhalt;

        internal static string Pfad => Datenordner.Datei(DateiName);

        /// <summary>
        /// Was in der Datei steht. Eigene Klasse, damit die Namen der JSON-Felder von
        /// den Eigenschaften des ViewModels unabhängig bleiben.
        /// </summary>
        internal sealed class Inhalt
        {
            public bool SortierenWieExplorer { get; set; }

            public bool ErklärungEingeklappt { get; set; }

            public bool OrdnerKarteEingeklappt { get; set; }

            public bool FormWeitereReglerOffen { get; set; }

            public bool ClipVorladen { get; set; }

            /// <summary>Vorgabe an: Fehlt das Feld in einer älteren Datei, bleibt dieser Wert.</summary>
            public bool WindowsWachHalten { get; set; } = true;
        }

        /// <summary>
        /// Windows während langer Vorgänge nicht von selbst einschlafen lassen. Gehört zum
        /// Rechner: ob dort eine externe Platte hängt, die das Einschlafen nicht verträgt.
        /// </summary>
        internal static bool WindowsWachHalten
        {
            get => Hole().WindowsWachHalten;
            set
            {
                var inhalt = Hole();
                if (inhalt.WindowsWachHalten == value)
                {
                    return;
                }

                inhalt.WindowsWachHalten = value;
                Speichere();
            }
        }

        /// <summary>
        /// CLIP gleich nach dem ersten angezeigten Bild im Hintergrund laden statt beim
        /// ersten Gebrauch. Gehört zum Rechner: ob sich der Speicher lohnt, hängt an ihm.
        /// </summary>
        internal static bool ClipVorladen
        {
            get => Hole().ClipVorladen;
            set
            {
                var inhalt = Hole();
                if (inhalt.ClipVorladen == value)
                {
                    return;
                }

                inhalt.ClipVorladen = value;
                Speichere();
            }
        }

        /// <summary>
        /// True = Namen sortieren wie der Windows-Explorer, False = wie der
        /// SpeedCommander. Schreiben speichert sofort; ein unveränderter Wert rührt die
        /// Datei nicht an.
        /// </summary>
        internal static bool SortierenWieExplorer
        {
            get => Hole().SortierenWieExplorer;
            set
            {
                var inhalt = Hole();
                if (inhalt.SortierenWieExplorer == value)
                {
                    return;
                }

                inhalt.SortierenWieExplorer = value;
                Speichere();
            }
        }

        /// <summary>
        /// Erklärfeld im Eigenschaften-Feld eingeklappt. Wer die Bedienung kennt, klappt
        /// es einmal zu und will es beim nächsten Start nicht wieder offen vorfinden.
        /// </summary>
        internal static bool ErklärungEingeklappt
        {
            get => Hole().ErklärungEingeklappt;
            set
            {
                var inhalt = Hole();
                if (inhalt.ErklärungEingeklappt == value)
                {
                    return;
                }

                inhalt.ErklärungEingeklappt = value;
                Speichere();
            }
        }

        /// <summary>
        /// Ordner-Karte der Dubletten-Ansicht eingeklappt. Wer immer dieselben Ordner
        /// vergleicht, braucht die Karte nicht offen und will den Platz für die Liste.
        /// </summary>
        internal static bool OrdnerKarteEingeklappt
        {
            get => Hole().OrdnerKarteEingeklappt;
            set
            {
                var inhalt = Hole();
                if (inhalt.OrdnerKarteEingeklappt == value)
                {
                    return;
                }

                inhalt.OrdnerKarteEingeklappt = value;
                Speichere();
            }
        }

        /// <summary>
        /// Die selten gebrauchten Regler von „Ähnliche Form“ aufgeklappt
        /// (BTN_FormWeitereRegler). Nur ob sie zu sehen sind; ihre Werte beginnen bei jedem
        /// Start auf dem Standard.
        /// </summary>
        internal static bool FormWeitereReglerOffen
        {
            get => Hole().FormWeitereReglerOffen;
            set
            {
                var inhalt = Hole();
                if (inhalt.FormWeitereReglerOffen == value)
                {
                    return;
                }

                inhalt.FormWeitereReglerOffen = value;
                Speichere();
            }
        }

        private static Inhalt Hole()
        {
            if (_inhalt is not null)
            {
                return _inhalt;
            }

            _inhalt = new Inhalt();

            try
            {
                if (!File.Exists(Pfad))
                {
                    return _inhalt;
                }

                using var fs = File.OpenRead(Pfad);
                var daten = JsonSerializer.Deserialize<Inhalt>(fs);

                if (daten is not null)
                {
                    _inhalt = daten;
                }
            }
            catch
            {
                // beschädigte Datei → wie „noch nie etwas eingestellt" behandeln
            }

            return _inhalt;
        }

        private static void Speichere()
        {
            try
            {
                using var fs = File.Create(Pfad);
                JsonSerializer.Serialize(fs, _inhalt);
            }
            catch
            {
                // schreibgeschützter Programmordner – dann gilt es nur für diese Sitzung
            }
        }
    }
}
