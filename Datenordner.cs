using System;
using System.Collections.Generic;
using System.IO;

namespace TestImage
{
    /// <summary>
    /// Ordner „Daten" neben der <c>TestImage.exe</c> für alles, was die Anwendung auf
    /// diesem Rechner lernt und sich merkt: Einstellungen, bekannte Indexordner,
    /// Wasserzeichen-Muster, Fav-Profile, Handyspiegel, Fehlerprotokoll.
    ///
    /// Ein Ordner statt loser Dateien neben der exe: Im Ausgabeordner eines Builds liegen
    /// Programm und Daten sonst durcheinander, und wer den Ausgabeordner als Paket
    /// verteilt, müsste jede Datei einzeln herausnehmen. So ist es ein Ordner. Bewusst
    /// neben der Anwendung und nicht unter den lokalen Anwendungsdaten: Die Anwendung ist
    /// portabel und hinterlässt ausserhalb ihres eigenen Ordners nichts.
    ///
    /// Der Name hängt nicht am Produktnamen — eine Umbenennung der Anwendung lässt die
    /// Daten an ihrem Platz.
    ///
    /// <b>Umzug älterer Stände.</b> Liegt eine Datei noch am alten Ort direkt neben der
    /// exe und im Datenordner noch nicht, wird sie beim ersten Zugriff hinübergeschoben.
    /// Auf demselben Laufwerk ist das ein Umbenennen, auch beim grossen Handyspiegel.
    /// Gelingt der Umzug nicht (Datei gesperrt, Ordner schreibgeschützt), bleibt es beim
    /// alten Ort — die Anwendung arbeitet dann weiter wie bisher, statt die Daten zu
    /// verlieren.
    /// </summary>
    internal static class Datenordner
    {
        internal const string Name = "Daten";

        private static readonly string Anwendungsordner = AppContext.BaseDirectory;

        internal static string Pfad { get; } = Path.Combine(Anwendungsordner, Name);

        private static readonly Dictionary<string, string> _bekannt = new(StringComparer.OrdinalIgnoreCase);
        private static readonly object _sperre = new();

        /// <summary>Pfad einer Datei im Datenordner; zieht sie beim ersten Zugriff vom alten Ort um.</summary>
        internal static string Datei(string name) => Ermittle(name, istOrdner: false);

        /// <summary>Pfad eines Unterordners im Datenordner; zieht ihn beim ersten Zugriff vom alten Ort um.</summary>
        internal static string Ordner(string name) => Ermittle(name, istOrdner: true);

        private static string Ermittle(string name, bool istOrdner)
        {
            lock (_sperre)
            {
                if (_bekannt.TryGetValue(name, out string? pfad))
                    return pfad;

                pfad = Umziehen(name, istOrdner);
                _bekannt[name] = pfad;
                return pfad;
            }
        }

        private static string Umziehen(string name, bool istOrdner)
        {
            string neu = Path.Combine(Pfad, name);
            string alt = Path.Combine(Anwendungsordner, name);

            try
            {
                Directory.CreateDirectory(Pfad);

                bool altDa = istOrdner ? Directory.Exists(alt) : File.Exists(alt);
                bool neuDa = istOrdner ? Directory.Exists(neu) : File.Exists(neu);

                // Liegt beides da, gilt der Datenordner; der alte Stand bleibt unangetastet liegen.
                if (altDa && !neuDa)
                {
                    if (istOrdner)
                        Directory.Move(alt, neu);
                    else
                        File.Move(alt, neu);
                }

                return neu;
            }
            catch
            {
                // Umzug misslungen: Liegt der alte Stand noch da, mit ihm weiterarbeiten.
                bool altDa = istOrdner ? Directory.Exists(alt) : File.Exists(alt);
                return altDa ? alt : neu;
            }
        }
    }
}
