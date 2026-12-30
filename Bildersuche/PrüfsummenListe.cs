using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Textliste mit den Prüfsummen eines Ordners: der Sollzustand, gegen den später
    /// geprüft wird.
    ///
    /// Gelesen werden Listen mit SHA1 und mit CRC32, in zwei Formen: als Blöcke mit
    /// Feldnamen (so schreibt sie dieses Programm) und mit einer Datei je Zeile, Prüfsumme
    /// vorn oder hinten, wie in .sfv- und .sha1-Dateien. Pfade dürfen fehlen.
    /// </summary>
    internal sealed class PrüfsummenListe
    {
        /// <param name="Pfad">Voller Pfad beim Anlegen, notfalls nur der Dateiname.</param>
        /// <param name="Sha1">40 Hex-Ziffern ohne Trennstriche, sonst null.</param>
        /// <param name="Crc32">8 Hex-Ziffern, sonst null.</param>
        /// <param name="Größe">-1, wenn sie nicht in der Liste steht.</param>
        internal sealed record Eintrag(
            string Pfad, string? Sha1, string? Crc32, long Größe, DateTime? Geändert)
        {
            /// <summary>Beim Anlegen der Liste liess sich die Datei nicht lesen.</summary>
            internal bool WarNichtLesbar { get; init; }

            internal string Name => Path.GetFileName(Pfad);

            /// <summary>Die Liste nennt keinen Ordner. Die Datei kann auch in einem Unterordner liegen.</summary>
            internal bool IstNurName => Name.Length == Pfad.Length;
        }

        private const string Trennlinie = "==================================================";

        /// <summary>SHA1 einer leeren Datei.</summary>
        private const string Sha1Leer = "DA39A3EE5E6B4B0D3255BFEF95601890AFD80709";

        private const string Zeitformat = "dd.MM.yyyy HH:mm:ss";

        private const string NichtLesbar = "nicht lesbar";
        private const string EinOrdner = "nur dieser Ordner";

        private static readonly CultureInfo Deutsch = CultureInfo.GetCultureInfo("de-DE");

        internal List<Eintrag> Einträge { get; } = new();

        /// <summary>Ordner, für den die Liste angelegt wurde. Null, wenn er nicht darin steht.</summary>
        internal string? Ordner { get; private set; }

        /// <summary>Die Liste sagt nichts über Unterordner. Dateien darin sind für sie nicht neu.</summary>
        internal bool NurDieserOrdner { get; private set; }

        #region Lesen

        internal static PrüfsummenListe Lies(string datei)
        {
            var liste = new PrüfsummenListe();
            var gesehen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string>? felder = null;

            // Ohne Ordner kann derselbe Name mehrere Dateien meinen. Doppelt ist er erst,
            // wenn auch die Prüfsumme gleich ist.
            void Ergänze(Eintrag eintrag)
            {
                if (gesehen.Add(eintrag.IstNurName
                        ? $"{eintrag.Pfad}|{eintrag.Sha1}|{eintrag.Crc32}"
                        : eintrag.Pfad))
                {
                    liste.Einträge.Add(eintrag);
                }
            }

            void Übernimm()
            {
                if (felder is not null && AusFeldern(felder) is { } eintrag)
                    Ergänze(eintrag);

                felder = null;
            }

            string[] zeilen = LiesText(datei).Split('\n');

            foreach (string zeile in zeilen)
            {
                if (zeile.StartsWith("=====", StringComparison.Ordinal))
                {
                    Übernimm();
                    continue;
                }

                int trenner = zeile.IndexOf(':');
                if (trenner <= 0)
                    continue;

                string feld = zeile[..trenner].Trim();
                string wert = zeile[(trenner + 1)..].Trim();

                if (feld == "Dateiname")
                {
                    Übernimm();
                    felder = new Dictionary<string, string>(StringComparer.Ordinal);
                }

                if (felder is not null)
                    felder[feld] = wert;
                else if (feld == "Ordner" && wert.Length > 0)
                    liste.Ordner = Path.TrimEndingDirectorySeparator(wert);
                else if (feld == "Umfang")
                    liste.NurDieserOrdner = wert == EinOrdner;
            }

            Übernimm();

            if (liste.Einträge.Count == 0)
            {
                foreach (string zeile in zeilen)
                {
                    if (AusZeile(zeile.Trim()) is { } eintrag)
                        Ergänze(eintrag);
                }
            }

            return liste;
        }

        private const string Prüfsumme = "[0-9A-F]{40}|[0-9A-F]{2}(?:-[0-9A-F]{2}){19}|[0-9A-F]{8}";

        private static readonly Regex SummeHinten = new(
            $@"^(?<name>.+?)[\s:;=,|*]+(?:0x)?(?<summe>{Prüfsumme})$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SummeVorn = new(
            $@"^(?:0x)?(?<summe>{Prüfsumme})[\s:;=,|*]+(?<name>.+)$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly char[] VerboteneZeichen = Path.GetInvalidPathChars().Concat("<>\"?*|").ToArray();

        /// <summary>
        /// Eine Datei je Zeile. Verlangt wird ein Name mit Erweiterung, sonst würde aus
        /// gewöhnlichem Text mit einem Datum darin eine Prüfsummenliste.
        /// </summary>
        private static Eintrag? AusZeile(string zeile)
        {
            // Kommentarzeile in .sfv-Dateien.
            if (zeile.Length == 0 || zeile[0] == ';')
                return null;

            var treffer = SummeHinten.Match(zeile);
            if (!treffer.Success)
                treffer = SummeVorn.Match(zeile);
            if (!treffer.Success)
                return null;

            string name = treffer.Groups["name"].Value.Trim().Trim('"').Replace('/', '\\');
            if (name.StartsWith(".\\", StringComparison.Ordinal))
                name = name[2..];

            string endung = Path.GetExtension(name);
            if (endung.Length is < 2 or > 12 || endung.Contains(' ') || name.IndexOfAny(VerboteneZeichen) >= 0)
                return null;

            string summe = treffer.Groups["summe"].Value;
            return new Eintrag(name, Hex(summe, 40), Hex(summe, 8), -1, null);
        }

        /// <summary>
        /// UTF-8, und wenn der Inhalt dafür ungültig ist, die alte Windows-Kodierung. Falsch
        /// gelesene Umlaute in Pfaden liessen vorhandene Dateien als fehlend gelten.
        /// </summary>
        private static string LiesText(string datei)
        {
            byte[] inhalt = File.ReadAllBytes(datei);

            try
            {
                using var leser = new StreamReader(
                    new MemoryStream(inhalt), new UTF8Encoding(false, throwOnInvalidBytes: true));
                return leser.ReadToEnd();
            }
            catch (DecoderFallbackException)
            {
                return Encoding.Latin1.GetString(inhalt);
            }
        }

        private static Eintrag? AusFeldern(Dictionary<string, string> felder)
        {
            string pfad = felder.GetValueOrDefault("Vollständ. Pfad") is { Length: > 0 } voll
                ? voll
                : felder["Dateiname"];

            if (pfad.Length == 0)
                return null;

            long größe = long.TryParse(
                felder.GetValueOrDefault("Größe")?.Replace(".", string.Empty),
                NumberStyles.None, CultureInfo.InvariantCulture, out long g) ? g : -1;

            DateTime? geändert = DateTime.TryParseExact(
                felder.GetValueOrDefault("Geändert"), Zeitformat, Deutsch,
                DateTimeStyles.None, out var zeit) ? zeit : null;

            // Ältere Listen führen leere Dateien mit lauter Nullen statt mit deren SHA1.
            // Bei jeder anderen Grösse sind Nullen kein Sollwert.
            string? sha1 = Hex(felder.GetValueOrDefault("SHA1") ?? felder.GetValueOrDefault("SHA-1"), 40);
            if (sha1 is not null && sha1.All(z => z == '0'))
                sha1 = größe == 0 ? Sha1Leer : null;

            return new Eintrag(
                pfad,
                sha1,
                Hex(felder.GetValueOrDefault("CRC32") ?? felder.GetValueOrDefault("CRC"), 8),
                größe,
                geändert)
            {
                WarNichtLesbar = felder.GetValueOrDefault("SHA1") == NichtLesbar
            };
        }

        private static string? Hex(string? text, int stellen)
        {
            string wert = text?.Replace("-", string.Empty).ToUpperInvariant() ?? string.Empty;
            return wert.Length == stellen && wert.All(char.IsAsciiHexDigit) ? wert : null;
        }

        #endregion

        #region Schreiben

        /// <param name="sha1">Null, wenn die Datei nicht lesbar war.</param>
        internal static void SchreibeEintrag(
            TextWriter ziel, string pfad, string? sha1, long größe, DateTime geändert, TimeSpan dauer)
        {
            string name = Path.GetFileName(pfad);
            bool imNamen = sha1 is not null
                           && name.Replace("-", string.Empty).Contains(sha1, StringComparison.OrdinalIgnoreCase);

            string anzeige = sha1 is null
                ? NichtLesbar
                : string.Join('-', sha1.Chunk(2).Select(paar => new string(paar)));

            ziel.WriteLine(Trennlinie);
            ziel.WriteLine($"Dateiname         : {name}");
            ziel.WriteLine($"SHA1              : {anzeige}");
            ziel.WriteLine($"Größe             : {größe.ToString("N0", Deutsch)}");
            ziel.WriteLine($"Geändert          : {geändert.ToString(Zeitformat, Deutsch)}");
            ziel.WriteLine("Identisch         : ");
            ziel.WriteLine($"Erweiterung       : {Path.GetExtension(name)}");
            ziel.WriteLine($"SHA1 imNam (z/n)  : {imNamen}");
            ziel.WriteLine($"Berechnungszeit   : {Dauer(dauer)} HH:MM:SS,MS");
            ziel.WriteLine($"Vollständ. Pfad   : {pfad}");
            ziel.WriteLine(Trennlinie);
            ziel.WriteLine();
        }

        internal static void SchreibeFuss(
            TextWriter ziel, string ordner, int dateien, long bytes, TimeSpan dauer, bool nurDieserOrdner)
        {
            string Geteilt(int stufen) => (bytes / Math.Pow(1024, stufen)).ToString("N2", Deutsch);

            ziel.WriteLine($"Wir haben : {DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)}");
            ziel.WriteLine($"Ordner    : {ordner}");
            if (nurDieserOrdner)
                ziel.WriteLine($"Umfang    : {EinOrdner}");
            ziel.WriteLine($"Dateien   : {dateien}");
            ziel.WriteLine($"Gs. Größe : {bytes} Byte");
            ziel.WriteLine($"       KB : {Geteilt(1)}");
            ziel.WriteLine($"       MB : {Geteilt(2)}");
            ziel.WriteLine($"       GB : {Geteilt(3)}");
            ziel.WriteLine($"       TB : {Geteilt(4)}");
            ziel.WriteLine($"Ber.Zeit  : {Dauer(dauer)}");
            ziel.WriteLine();
            ziel.WriteLine(":SHA1 imNam (z/n) = SHA1 im Namen enthalten ja/nein");
            ziel.WriteLine(":Geändert = LastWriteTime = letzte mal geschrieben");
        }

        private static string Dauer(TimeSpan dauer)
            => $"{(int)dauer.TotalHours:00}:{dauer.Minutes:00}:{dauer.Seconds:00}.{dauer.Milliseconds / 10:00}";

        #endregion
    }
}
