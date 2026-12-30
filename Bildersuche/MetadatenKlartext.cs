using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Übersetzt Metadatenwerte, die nach Zeichensalat aussehen: vertauschte Bytes, Text in
    /// Base64, Base32 oder Hex, digitale Signaturen und Samsung-Firmwarenummern.
    ///
    /// Reine Textarbeit ohne Dateizugriff. So lässt sie sich auch auf gespeicherte Befunde
    /// anwenden, ohne die Bilder noch einmal zu lesen.
    /// </summary>
    internal static class MetadatenKlartext
    {
        /// <summary>Kürzere Werte bleiben, wie sie sind: Ein Name könnte zufällig dekodierbar sein.</summary>
        private const int MindestLaenge = 16;

        /// <summary>Die Bedeutung des Werts, oder null, wenn hier nichts zu übersetzen ist.</summary>
        internal static string? Deute(string wert)
        {
            wert = wert.Trim();

            // Bildgeneratoren unterschreiben ihre Bilder so. Dahinter stehen
            // Zufallsbytes, die nur der Aussteller mit seinem Schlüssel prüfen kann.
            if (Regex.IsMatch(wert, @"^Signature:\s*[A-Za-z0-9+/]{16,}"))
                return "Digitale Signatur, kein lesbarer Text";

            return DeuteSamsung(wert) ?? Dekodiere(wert);
        }

        /// <summary>
        /// Dreht Text zurück, dessen UTF-16-Bytes vertauscht gelesen wurden. Civitai schreibt
        /// den EXIF-Kommentar in der anderen Bytefolge als den Rest der Datei; aus <c>{</c>
        /// (007B) wird so das Zeichen 7B00, und englischer Text sieht chinesisch aus.
        /// Anderer Text kommt unverändert zurück.
        /// </summary>
        internal static string BytesRichten(string wert)
        {
            int vertauscht = wert.Count(c => c > 0xFF && IstAscii(Tausche(c)));
            if (vertauscht < 4 || vertauscht < wert.Length * 0.8)
                return wert;

            return string.Concat(wert.Select(c => c > 0xFF && c != '…' ? Tausche(c) : c));
        }

        private static char Tausche(char c) => (char)((c >> 8) | ((c & 0xFF) << 8));

        private static bool IstAscii(char c) => c is >= ' ' and <= '~' or '\n' or '\r' or '\t';

        /// <summary>
        /// Samsung-Handys tragen unter „Software" ihre Firmware ein, etwa
        /// <c>Android XX1A.250101.001.A123BXXU1AYC1</c>: Modell A123B, Region XX, dann
        /// Art, Bootloader und Hauptfassung, zuletzt Jahr (A = 2001), Monat (A = Januar) und Zähler.
        /// </summary>
        private static string? DeuteSamsung(string wert)
        {
            var m = Regex.Match(wert, @"^Android\s.*\.([A-Z]\d{3,4}[A-Z0-9]?)[A-Z]{2,3}[SU][0-9A-Z][A-Z]([A-Z])([A-L])[0-9A-Z]$");
            if (!m.Success)
                return null;

            int jahr = 2001 + (m.Groups[2].Value[0] - 'A');
            string monat = CultureInfo.GetCultureInfo("de-DE").DateTimeFormat.GetMonthName(m.Groups[3].Value[0] - 'A' + 1);
            return $"Samsung-Handy SM-{m.Groups[1].Value}, Firmware {monat} {jahr}";
        }

        /// <summary>
        /// Base32, Hex und Base64 der Reihe nach, das engste Alphabet zuerst. Es zählt nur,
        /// was lesbaren Text ergibt: Ein gewöhnliches Wort oder eine Kennnummer liefert
        /// beim Dekodieren Zufallsbytes und bleibt damit stehen.
        /// </summary>
        private static string? Dekodiere(string wert)
        {
            // Gespeicherte Befunde sind gekürzt; ihr Anfang lässt sich trotzdem lesen.
            bool gekuerzt = wert.EndsWith('…');
            string code = gekuerzt ? wert[..^1] : wert;
            if (code.Length < MindestLaenge)
                return null;

            string kern = code.TrimEnd('=');
            string rest = gekuerzt ? "…" : string.Empty;

            if (Regex.IsMatch(kern, "^[A-Z2-7]+$") && AlsText(AusBase32(kern)) is { } b32)
                return $"{b32}{rest} (aus Base32 übersetzt)";

            // Nur Ziffern wäre eher eine Nummer: 41, 52, 61 … ergäben zufällig Buchstaben.
            if (Regex.IsMatch(kern, "^[0-9A-Fa-f]+$") && kern.Any(char.IsLetter)
                && AlsText(Convert.FromHexString(kern[..(kern.Length / 2 * 2)])) is { } hex)
                return $"{hex}{rest} (aus Hex übersetzt)";

            if (Regex.IsMatch(kern, "^[A-Za-z0-9+/_-]+$") && AlsText(AusBase64(kern)) is { } b64)
                return $"{b64}{rest} (aus Base64 übersetzt)";

            return null;
        }

        private static byte[] AusBase64(string kern)
        {
            kern = kern.Replace('-', '+').Replace('_', '/');

            // Ein einzelnes überzähliges Zeichen trägt kein ganzes Byte.
            if (kern.Length % 4 == 1)
                kern = kern[..^1];

            return Convert.FromBase64String(kern.PadRight((kern.Length + 3) / 4 * 4, '='));
        }

        private static byte[] AusBase32(string kern)
        {
            var bytes = new byte[kern.Length * 5 / 8];
            int puffer = 0, bits = 0, n = 0;
            foreach (char c in kern)
            {
                puffer = (puffer << 5) | (c >= 'A' ? c - 'A' : c - '2' + 26);
                bits += 5;
                if (bits < 8)
                    continue;

                bits -= 8;
                bytes[n++] = (byte)(puffer >> bits);
                puffer &= (1 << bits) - 1;
            }

            return bytes;
        }

        /// <summary>Die Bytes als Text, oder null, wenn sie keiner sind (Steuerzeichen, kein UTF-8, kaum Buchstaben).</summary>
        private static string? AlsText(byte[] bytes)
        {
            // Bei gekürzten Werten kann das letzte Zeichen angeschnitten sein.
            int ende = bytes.Length;
            while (ende > 0 && bytes.Length - ende < 3 && bytes[ende - 1] >= 0x80)
                ende--;

            string? text = Lies(bytes, bytes.Length) ?? Lies(bytes, ende);
            if (text is null || text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
                return null;

            return text.Count(char.IsLetter) >= text.Length / 2 ? text.Trim() : null;
        }

        private static string? Lies(byte[] bytes, int laenge)
        {
            try { return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes, 0, laenge); }
            catch (DecoderFallbackException) { return null; }
        }
    }
}
