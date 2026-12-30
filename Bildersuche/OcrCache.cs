using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace TestImage.Bildersuche
{
    /// <summary>Der erkannte Text eines Bildes samt Merkmalen zum Erkennen von Änderungen.</summary>
    internal sealed class OcrEintrag
    {
        public string Pfad { get; set; } = string.Empty;

        /// <summary>Dateigrösse und Änderungszeit — ändert sich eines, ist der Text veraltet.</summary>
        public long Dateigroesse { get; set; }

        public long AenderungTicks { get; set; }

        /// <summary>Der erkannte Text. Leer heisst: erkannt, aber kein Text im Bild.</summary>
        public string Text { get; set; } = string.Empty;

        /// <summary>Sprache, in der erkannt wurde — für den Fall, dass sie später wechselt.</summary>
        public string Sprache { get; set; } = string.Empty;

        /// <summary>
        /// Wie weit das Plugin für schräge Zeilen beteiligt war:
        /// <list type="bullet">
        /// <item><b>0</b> — nicht; im Text steht allein, was die Windows-OCR im ganzen Bild fand.</item>
        /// <item><b>1</b> — nur helle Schrift auf dunklem Grund (frühere Fassung, wird neu gelesen).</item>
        /// <item><b>2</b> — beide Schriftarten, die Zeilen von der Windows-OCR gelesen (Plugin vor 0.0.3, wird neu gelesen).</item>
        /// <item><b>3</b> — beide Schriftarten, die Zeilen vom Plugin selbst gelesen, Scheinzeilen verworfen (Plugin 0.0.4).</item>
        /// <item><b>4</b> — dazu die Leserichtung je Zeile (keine auf dem Kopf stehenden Wörter mehr) und beide Schriftfarben in einem Lauf (ab 0.0.5). Das ist der heutige Stand.</item>
        /// </list>
        ///
        /// <b>Deshalb keine neue Dateiversion:</b> Einträge aus früheren Läufen haben
        /// das Feld nicht, und ein fehlendes Feld liest System.Text.Json als <c>0</c> —
        /// sie werden also nachgelesen, sobald man mit Plugin liest. Ein Versionssprung
        /// hätte dagegen den gesamten schon gelesenen Text verworfen.
        ///
        /// Eine Zahl und kein Kennzeichen je Schriftart: Die Stufen bauen aufeinander
        /// auf, und <see cref="OcrCache.IstAktuell"/> muss nur „mindestens so weit"
        /// fragen. Käme später eine dritte Ebene hinzu, wäre das eine 3.
        /// </summary>
        public int SchraegStufe { get; set; }
    }

    /// <summary>
    /// Erkannter Text je Bildordner, abgelegt als <c>.bildocr.json</c> im Ordner selbst —
    /// genau wie der CLIP-Index daneben. Damit wandert er mit, wenn der Bilderordner
    /// verschoben wird, und muss nicht neu erkannt werden.
    ///
    /// <b>Der Inhalt liegt derzeit im Klartext.</b> Wer Bildschirmfotos mit Kennwörtern
    /// oder Adressen in seiner Sammlung hat, hat sie danach ein zweites Mal lesbar auf
    /// der Platte. Eine Verschlüsselung ist vorgesehen, aber noch nicht gebaut — deshalb
    /// trägt die Datei eine Version: Eine verschlüsselte Fassung bekommt eine neue, und
    /// alte Klartext-Dateien werden dann nicht mehr gelesen, sondern neu erzeugt.
    /// </summary>
    internal sealed class OcrCache
    {
        internal const string DateiName = ".bildocr.json";

        /// <summary>
        /// Erhöhen, wenn sich das Format ändert — etwa beim Umstieg auf Verschlüsselung.
        /// Ältere Dateien werden dann verworfen statt falsch gelesen.
        /// </summary>
        private const int Version = 1;

        private readonly Dictionary<string, OcrEintrag> _eintraege =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Anzahl der gespeicherten Einträge.</summary>
        internal int Anzahl => _eintraege.Count;

        internal static string PfadFuerOrdner(string ordner) => Path.Combine(ordner, DateiName);

        /// <summary>
        /// Lädt den Cache eines Ordners. Fehlt die Datei, ist sie beschädigt oder trägt
        /// eine andere Version, bleibt der Cache einfach leer — dann wird neu erkannt.
        /// </summary>
        internal void Laden(string ordner)
        {
            _eintraege.Clear();

            string pfad = PfadFuerOrdner(ordner);
            if (!File.Exists(pfad))
            {
                return;
            }

            try
            {
                using FileStream fs = File.OpenRead(pfad);
                CacheDatei? datei = JsonSerializer.Deserialize<CacheDatei>(fs);
                if (datei is null || datei.Version != Version)
                {
                    return;
                }

                // Nach Dateiname auf diesen Ordner bezogen: Die Datei wandert mit, wenn der
                // Bilderordner kopiert wird oder die Platte einen anderen Laufwerksbuchstaben
                // bekommt, die Pfade darin zeigen dann noch auf den alten Ort. Ob es dasselbe
                // Bild ist, sichert IstAktuell über Grösse und Änderungszeit ab. Ein Eintrag
                // mit dem richtigen Pfad hat Vorrang vor einem umgeschriebenen.
                foreach (OcrEintrag e in datei.Eintraege)
                {
                    string hier = Path.Combine(ordner, Path.GetFileName(e.Pfad));
                    if (string.Equals(hier, e.Pfad, StringComparison.OrdinalIgnoreCase))
                    {
                        _eintraege[hier] = e;
                    }
                    else if (_eintraege.TryAdd(hier, e))
                    {
                        e.Pfad = hier;
                    }
                }
            }
            catch (Exception)
            {
                // Beschädigt oder alt — wie ein leerer Cache behandeln.
            }
        }

        /// <summary>
        /// Schreibt den Cache. Gibt <c>false</c> zurück, wenn der Ordner schreibgeschützt
        /// ist oder die Datei gesperrt war — das ist kein Grund, den Lauf abzubrechen.
        /// </summary>
        internal bool Speichern(string ordner)
        {
            try
            {
                string pfad = PfadFuerOrdner(ordner);

                // Bewusst NICHT versteckt — wie .bildindex.clip.json daneben.
                //
                // Die sichtbare Datei ist das Zeichen dafür, dass dieser Ordner gelesen
                // wurde; man sieht es beim Durchblättern im Explorer ohne nachzusehen.
                //
                // Versteckt ginge es auch technisch nicht: File.Create scheitert an einer
                // versteckten Datei mit UnauthorizedAccessException. Nur das allererste
                // Speichern gelänge, jedes weitere fiele still in den catch-Zweig, und der
                // Cache bliebe für immer auf dem Stand des ersten Speicherns.
                using (FileStream fs = File.Create(pfad))
                {
                    JsonSerializer.Serialize(fs, new CacheDatei
                    {
                        Version = Version,
                        Eintraege = _eintraege.Values.ToList()
                    });
                }

                return true;
            }
            catch (IOException)
            {
                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return false;
            }
        }

        /// <summary>
        /// True, wenn für diese Datei bereits ein Text vorliegt, der zu ihrem aktuellen
        /// Stand passt. Grösse und Änderungszeit müssen übereinstimmen — sonst wurde das
        /// Bild seither bearbeitet und der Text ist hinfällig.
        /// </summary>
        /// <param name="bildPfad">Die Bilddatei.</param>
        /// <param name="mitSchraeg">
        /// True, wenn nur ein Text zählt, in dem auch die schrägen Zeilen des Plugins
        /// stehen — beide Schriftarten, also <see cref="OcrEintrag.SchraegStufe"/>
        /// mindestens <see cref="SchraegStufeVoll"/>. Ein älterer Eintrag darunter gilt
        /// dann als veraltet und wird neu gelesen — sonst bliebe nach dem Ankreuzen in
        /// einem längst gelesenen Ordner alles, wie es war.
        /// </param>
        internal bool IstAktuell(string bildPfad, bool mitSchraeg = false)
        {
            if (!_eintraege.TryGetValue(bildPfad, out OcrEintrag? e))
            {
                return false;
            }

            if (mitSchraeg && e.SchraegStufe < SchraegStufeVoll)
            {
                return false;
            }

            try
            {
                var info = new FileInfo(bildPfad);
                return info.Exists
                    && info.Length == e.Dateigroesse
                    && info.LastWriteTimeUtc.Ticks == e.AenderungTicks;
            }
            catch (Exception)
            {
                return false;
            }
        }

        /// <summary>Der gespeicherte Text, oder <c>null</c>, wenn keiner vorliegt.</summary>
        internal string? Hole(string bildPfad) =>
            _eintraege.TryGetValue(bildPfad, out OcrEintrag? e) ? e.Text : null;

        /// <summary>
        /// Stufe, die ein Text erreicht, in dem die schrägen Zeilen beider Schriftarten
        /// stehen, vom Plugin selbst gelesen. An einer Stelle festgelegt, damit Schreiben
        /// und Prüfen nicht auseinanderlaufen können. Ändert eine neue Plugin-Fassung
        /// den gelesenen Text, hier hochzählen — dann wird mit Kreuzchen neu gelesen.
        /// </summary>
        internal const int SchraegStufeVoll = 7;

        /// <summary>Nimmt einen erkannten Text auf. Ein vorhandener Eintrag wird ersetzt.</summary>
        /// <param name="schraegStufe">
        /// Wie weit das Plugin beteiligt war — siehe <see cref="OcrEintrag.SchraegStufe"/>.
        /// </param>
        internal void Setze(string bildPfad, string text, string sprache, int schraegStufe = 0)
        {
            try
            {
                var info = new FileInfo(bildPfad);

                _eintraege[bildPfad] = new OcrEintrag
                {
                    Pfad = bildPfad,
                    Dateigroesse = info.Length,
                    AenderungTicks = info.LastWriteTimeUtc.Ticks,
                    Text = text,
                    Sprache = sprache,
                    SchraegStufe = schraegStufe
                };
            }
            catch (Exception)
            {
                // Datei verschwunden zwischen Erkennung und Ablage — Eintrag entfällt.
            }
        }

        /// <summary>
        /// Alle Bilder, deren erkannter Text die Zeichenfolge enthält. Ohne Rücksicht auf
        /// Gross- und Kleinschreibung, weil OCR sie ohnehin nicht verlässlich trifft.
        /// </summary>
        internal IReadOnlyList<string> Suche(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                return Array.Empty<string>();
            }

            return _eintraege.Values
                .Where(e => e.Text.Contains(text, StringComparison.OrdinalIgnoreCase))
                .Select(e => e.Pfad)
                .ToList();
        }

        /// <summary>Wirft Einträge weg, deren Datei es nicht mehr gibt.</summary>
        internal int EntferneVerwaiste()
        {
            var weg = _eintraege.Keys.Where(p => !File.Exists(p)).ToList();
            foreach (string p in weg)
            {
                _eintraege.Remove(p);
            }

            return weg.Count;
        }

        private sealed class CacheDatei
        {
            public int Version { get; set; }
            public List<OcrEintrag> Eintraege { get; set; } = new();
        }
    }
}
