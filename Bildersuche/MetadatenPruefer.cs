using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Windows.Media.Imaging;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Sucht nach Urheber- und Herkunftsmarkierungen, die man dem Bild nicht ansieht:
    /// EXIF-Felder (Autor, Copyright, Software), XMP-Blöcke und C2PA/Content-Credentials.
    ///
    /// Abgrenzung: Das sind Markierungen in den <b>Dateimetadaten</b>. Wasserzeichen, die
    /// in die Pixel selbst eingerechnet sind (SynthID, Digimarc, Stable-Diffusion-Watermark),
    /// lassen sich damit nicht finden — dafür müsste man das jeweilige Verfahren kennen.
    /// </summary>
    internal static class MetadatenPruefer
    {
        /// <summary>Gefundene Hinweise, leer wenn die Datei metadatenfrei ist.</summary>
        internal static IReadOnlyList<string> Pruefe(string pfad)
            => Pruefe(() => File.OpenRead(pfad));

        /// <summary>Wie <see cref="Pruefe(string)"/>, aus der schon gelesenen Datei.</summary>
        internal static IReadOnlyList<string> Pruefe(byte[] daten)
            => Pruefe(() => new MemoryStream(daten, writable: false));

        private static IReadOnlyList<string> Pruefe(Func<Stream> oeffne)
        {
            var hinweise = new List<string>();

            LiesBitmapMetadaten(oeffne, hinweise);
            SucheC2paSegment(oeffne, hinweise);

            return hinweise;
        }

        /// <summary>EXIF- und XMP-Felder über die WPF-Bilddekoder auslesen.</summary>
        private static void LiesBitmapMetadaten(Func<Stream> oeffne, List<string> hinweise)
        {
            try
            {
                using var fs = oeffne();
                var frames = BitmapFrame.Create(
                    fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.None);

                if (frames.Metadata is not BitmapMetadata meta)
                    return;

                if (HatText(() => meta.Author?.FirstOrDefault()))
                    hinweise.Add("Autor: " + Lesbar(meta.Author!.First()));

                if (HatText(() => meta.Copyright))
                    hinweise.Add("Copyright: " + Lesbar(meta.Copyright!));

                if (HatText(() => meta.ApplicationName))
                    hinweise.Add("Software: " + Lesbar(meta.ApplicationName!));

                if (HatText(() => meta.Title))
                    hinweise.Add("Titel: " + Lesbar(meta.Title!));

                if (HatText(() => meta.Comment))
                    hinweise.Add(BeschreibeKommentar(meta.Comment!));

                // XMP wird u. a. von Lightroom/Photoshop und für Rechteangaben genutzt.
                if (Vorhanden(meta, "/xmp"))
                    hinweise.Add("XMP-Block vorhanden");

                // IPTC: klassische Agentur-/Rechtefelder.
                if (Vorhanden(meta, "/app13/irb/8bimiptc/iptc"))
                    hinweise.Add("IPTC-Block vorhanden");
            }
            catch
            {
                // Unlesbare oder untypische Datei – kein Hinweis, kein Fehler.
            }
        }

        /// <summary>
        /// C2PA („Content Credentials") liegt als JUMBF-Container im APP11-Segment.
        /// Das erkennen die WPF-Dekoder nicht, deshalb der direkte Blick in die Segmente.
        /// </summary>
        private static void SucheC2paSegment(Func<Stream> oeffne, List<string> hinweise)
        {
            try
            {
                using var fs = oeffne();

                // Nur der Kopfbereich ist interessant; C2PA steht vor den Bilddaten.
                int laenge = (int)Math.Min(fs.Length, 512 * 1024);
                var puffer = new byte[laenge];
                if (fs.Read(puffer, 0, laenge) <= 0)
                    return;

                if (EnthaeltZeichenfolge(puffer, "jumb") && EnthaeltZeichenfolge(puffer, "c2pa"))
                    hinweise.Add("C2PA-Herkunftsnachweis vorhanden");
            }
            catch
            {
                // ignorieren
            }
        }

        private static bool EnthaeltZeichenfolge(byte[] daten, string text)
        {
            var muster = System.Text.Encoding.ASCII.GetBytes(text);

            for (int i = 0; i <= daten.Length - muster.Length; i++)
            {
                bool passt = true;
                for (int j = 0; j < muster.Length; j++)
                {
                    if (daten[i + j] != muster[j]) { passt = false; break; }
                }

                if (passt)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Was die EXIF-Angaben über Lage und Grösse des Bildes sagen, neben den echten
        /// Pixelmassen. <see cref="Lesbar"/> ist false, wenn das Format hier keine
        /// EXIF-Abfrage erlaubt oder die Datei nicht zu öffnen war — dann kein Urteil.
        /// </summary>
        internal readonly record struct ExifLage(
            bool Lesbar, int? Drehwert, int? ExifBreite, int? ExifHöhe, int PixelBreite, int PixelHöhe);

        /// <summary>
        /// Liest Drehwert (Tag 274) und die EXIF-Masse (40962/40963).
        ///
        /// Nur JPEG und TIFF: Dort liegen die Felder an festen Pfaden, die der WPF-Dekoder
        /// kennt. PNG, GIF und WebP tragen EXIF selten und anders verpackt — eine Abfrage
        /// ins Leere sähe dort aus wie „keine Drehung", und das wäre ein Urteil ohne Befund.
        ///
        /// BitmapCacheOption.None: Gelesen werden nur Kopf und Metadaten, keine Pixel.
        /// </summary>
        internal static ExifLage LiesExifLage(string pfad)
        {
            try
            {
                using var fs = File.OpenRead(pfad);
                var frame = BitmapFrame.Create(
                    fs, BitmapCreateOptions.PreservePixelFormat | BitmapCreateOptions.IgnoreColorProfile,
                    BitmapCacheOption.None);

                int pixelBreite = frame.PixelWidth;
                int pixelHöhe = frame.PixelHeight;

                // Ohne Metadatenblock gibt es auch keine Drehung — die Anzeige stimmt.
                if (frame.Metadata is not BitmapMetadata meta)
                {
                    string endung = Path.GetExtension(pfad).ToLowerInvariant();
                    bool jpegOderTiff = endung is ".jpg" or ".jpeg" or ".jfif" or ".tif" or ".tiff";
                    return new ExifLage(jpegOderTiff, null, null, null, pixelBreite, pixelHöhe);
                }

                if (LiesExifFelder(meta) is not { } felder)
                {
                    return new ExifLage(false, null, null, null, pixelBreite, pixelHöhe);
                }

                return new ExifLage(true, felder.Drehwert, felder.Breite, felder.Höhe, pixelBreite, pixelHöhe);
            }
            catch
            {
                // Unlesbar — darüber urteilt das Feld D, nicht dieses.
                return new ExifLage(false, null, null, null, 0, 0);
            }
        }

        /// <summary>Drehwert und EXIF-Masse, jeweils null, wenn nicht eingetragen.</summary>
        internal readonly record struct ExifFelder(int? Drehwert, int? Breite, int? Höhe);

        /// <summary>
        /// Die Abfragen selbst — gemeinsam für die Prüf-Ampel und BRD_Bildinfo, damit
        /// beide dasselbe sehen. null, wenn das Format keine EXIF-Abfrage erlaubt.
        /// </summary>
        internal static ExifFelder? LiesExifFelder(BitmapMetadata meta)
        {
            string? wurzel;

            try
            {
                wurzel = meta.Format switch
                {
                    "jpg" => "/app1/ifd",
                    "tiff" => "/ifd",
                    _ => null
                };
            }
            catch
            {
                return null;
            }

            if (wurzel is null)
            {
                return null;
            }

            return new ExifFelder(
                LiesZahl(meta, wurzel + "/{ushort=274}"),
                LiesZahl(meta, wurzel + "/exif/{ushort=40962}"),
                LiesZahl(meta, wurzel + "/exif/{ushort=40963}"));
        }

        /// <summary>
        /// Wie das Bild laut Drehwert zur richtigen Ansicht gedreht oder gespiegelt wird.
        /// Leer bei einem Wert ausserhalb von 1 bis 8.
        /// </summary>
        internal static string BeschreibeDrehwert(int drehwert) => drehwert switch
        {
            1 => "aufrecht",
            2 => "waagrecht gespiegelt",
            3 => "um 180° gedreht",
            4 => "senkrecht gespiegelt",
            5 => "waagrecht gespiegelt und um 90° gegen den Uhrzeigersinn gedreht",
            6 => "um 90° im Uhrzeigersinn gedreht",
            7 => "waagrecht gespiegelt und um 90° im Uhrzeigersinn gedreht",
            8 => "um 90° gegen den Uhrzeigersinn gedreht",
            _ => string.Empty
        };

        /// <summary>
        /// Abweichung, bis zu der EXIF- und Pixelmasse als gleich gelten. JPEG rechnet in
        /// Blöcken bis 16 Pixel, und manche Kameras tragen die aufgefüllte Grösse ein.
        /// </summary>
        internal const int ExifMassToleranz = 16;

        /// <summary>
        /// EXIF-Masse passen zu den Pixeln. Vertauscht gilt ebenfalls als passend: Manche
        /// Programme tragen die Masse nach der Drehung ein, andere davor.
        /// </summary>
        internal static bool ExifMassePassen(int exifBreite, int exifHöhe, int pixelBreite, int pixelHöhe)
            => (Math.Abs(exifBreite - pixelBreite) <= ExifMassToleranz && Math.Abs(exifHöhe - pixelHöhe) <= ExifMassToleranz)
            || (Math.Abs(exifBreite - pixelHöhe) <= ExifMassToleranz && Math.Abs(exifHöhe - pixelBreite) <= ExifMassToleranz);

        /// <summary>EXIF-Zahlen kommen je nach Schreiber als ushort, uint oder int.</summary>
        private static int? LiesZahl(BitmapMetadata meta, string abfrage)
        {
            try
            {
                return meta.GetQuery(abfrage) switch
                {
                    ushort u => u,
                    short s => s,
                    uint u when u <= int.MaxValue => (int)u,
                    int i => i,
                    _ => null
                };
            }
            catch
            {
                return null;
            }
        }

        private static bool HatText(Func<string?> lese)
        {
            try { return !string.IsNullOrWhiteSpace(lese()); }
            catch { return false; }
        }

        private static bool Vorhanden(BitmapMetadata meta, string abfrage)
        {
            try { return meta.GetQuery(abfrage) != null; }
            catch { return false; }
        }

        /// <summary>
        /// Beschreibt das Kommentarfeld, statt es abzuschreiben.
        ///
        /// Bildgeneratoren legen dort ihre kompletten Parameter ab – als JSON (SwarmUI,
        /// ComfyUI) oder als Fliesstext (Automatic1111). Angeschnitten gelesen stand in
        /// der Karte dann Quelltext zwischen lauter Klartext-Angaben wie „Autor: …".
        /// Gemeldet wird deshalb, <b>was</b> dort liegt und von welchem Programm.
        /// </summary>
        private static string BeschreibeKommentar(string wert)
        {
            wert = MetadatenKlartext.BytesRichten(wert);
            string erzeuger = ErkenneErzeuger(wert);

            if (erzeuger.Length == 0)
                return "Kommentar: " + Lesbar(wert);

            string modell = LiesModell(wert);

            return modell.Length == 0
                ? $"KI-Generierungsdaten im Kommentar ({erzeuger})"
                : $"KI-Generierungsdaten im Kommentar ({erzeuger}) – Modell: {Kuerze(modell, 40)}";
        }

        /// <summary>
        /// Erkennt das erzeugende Programm an seinen Kennfeldern. Leer, wenn der
        /// Kommentar ein gewöhnlicher Kommentar ist.
        /// </summary>
        private static string ErkenneErzeuger(string wert)
        {
            if (wert.Contains("sui_image_params", StringComparison.OrdinalIgnoreCase))
                return "SwarmUI";

            // Vor ComfyUI: Civitai schreibt dessen Aufbau, erkennbar an den eigenen Kennungen.
            if (wert.Contains("\"resource-stack\"", StringComparison.OrdinalIgnoreCase)
                || wert.Contains(":civitai:", StringComparison.OrdinalIgnoreCase))
                return "Civitai";

            if (wert.Contains("\"class_type\"", StringComparison.OrdinalIgnoreCase)
                || wert.Contains("\"workflow\"", StringComparison.OrdinalIgnoreCase))
                return "ComfyUI";

            if (wert.Contains("Negative prompt:", StringComparison.OrdinalIgnoreCase)
                || (wert.Contains("Steps:", StringComparison.OrdinalIgnoreCase)
                    && wert.Contains("Sampler:", StringComparison.OrdinalIgnoreCase)))
                return "Automatic1111";

            // Unbekanntes Werkzeug, aber eindeutig Generierungsdaten: JSON mit Prompt.
            if (wert.TrimStart().StartsWith('{')
                && wert.Contains("\"prompt\"", StringComparison.OrdinalIgnoreCase))
                return "Bildgenerator";

            return string.Empty;
        }

        /// <summary>
        /// Holt den Modellnamen aus den JSON-Parametern – die einzige Angabe daraus, die
        /// beim Sichten wirklich etwas beiträgt. Fehlt sie oder ist der Kommentar kein
        /// JSON, bleibt es beim blossen Programmnamen.
        /// </summary>
        private static string LiesModell(string wert)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(wert);

                var wurzel = doc.RootElement;
                if (wurzel.ValueKind != System.Text.Json.JsonValueKind.Object)
                    return string.Empty;

                if (wurzel.TryGetProperty("sui_image_params", out var parameter)
                    && parameter.ValueKind == System.Text.Json.JsonValueKind.Object)
                    wurzel = parameter;

                if (wurzel.TryGetProperty("model", out var modell)
                    && modell.ValueKind == System.Text.Json.JsonValueKind.String)
                    return modell.GetString() ?? string.Empty;
            }
            catch
            {
                // Kein oder beschädigtes JSON – dann eben ohne Modellnamen.
            }

            return string.Empty;
        }

        /// <summary>Der übersetzte Wert, sonst der Wert selbst, beides gekürzt.</summary>
        private static string Lesbar(string wert)
        {
            wert = MetadatenKlartext.BytesRichten(wert);
            return MetadatenKlartext.Deute(wert) is { } klartext ? Kuerze(klartext, 90) : Kuerze(wert);
        }

        /// <summary>
        /// Übersetzt einen gespeicherten Hinweis nachträglich, damit ältere Befunde lesbar
        /// werden, ohne dass alle Bilder neu geprüft werden müssen. Gibt es nichts zu
        /// übersetzen, kommt er unverändert zurück.
        /// </summary>
        internal static string UebersetzeHinweis(string hinweis)
        {
            int trenner = hinweis.IndexOf(": ", StringComparison.Ordinal);
            if (trenner <= 0)
                return hinweis;

            string feld = hinweis[..trenner];
            string wert = hinweis[(trenner + 2)..];
            string gerichtet = MetadatenKlartext.BytesRichten(wert);

            if (feld == "Kommentar" && ErkenneErzeuger(gerichtet).Length > 0)
                return BeschreibeKommentar(gerichtet);

            if (feld is not ("Autor" or "Copyright" or "Software" or "Titel" or "Kommentar"))
                return hinweis;

            return gerichtet != wert || MetadatenKlartext.Deute(wert) is not null
                ? $"{feld}: {Lesbar(wert)}"
                : hinweis;
        }

        /// <summary>
        /// Kürzt und legt den Wert auf eine Zeile. Ohne das Zusammenziehen sprengte ein
        /// mehrzeiliger Eintrag die Liste, in der sonst je Zeile eine Markierung steht.
        /// </summary>
        private static string Kuerze(string wert, int max = 60)
        {
            wert = System.Text.RegularExpressions.Regex.Replace(wert, @"\s+", " ").Trim();
            return wert.Length <= max ? wert : wert[..max] + "…";
        }
    }
}
