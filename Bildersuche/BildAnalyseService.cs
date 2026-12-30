using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using ImageMatching.Cnn;
using ImageMatching.Core;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Kapselt die CLIP-Analyse eines einzelnen Bildes: lädt das Vision-Modell
    /// und den Text-Encoder faul (einmalig, im Hintergrund) und liefert zu einem
    /// Bild die am besten passenden Begriffe („open vocabulary").
    /// </summary>
    public sealed class BildAnalyseService : IDisposable
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly GermanQueryTranslator _uebersetzer = new(BegriffUebersetzer.DeutschNachEnglisch);

        /// <summary>
        /// Wörter der letzten Suchanfrage, für die es keine Übersetzung gab <b>und</b> die
        /// der Text-Encoder auch nicht selbst kennt.
        ///
        /// Sie gehen unübersetzt in den englischen Text-Encoder und tragen dort nichts
        /// bei. Die Oberfläche nennt sie in der Statuszeile — sonst sieht ein leeres
        /// Ergebnis aus wie „das Bild gibt es nicht", obwohl in Wahrheit das Wort fehlte.
        ///
        /// Wer gleich englisch tippt, wird hier nicht mehr gemeldet: „flower" fehlt im
        /// Übersetzer, ist aber genau das, was CLIP erwartet. Gemessen an einer Stichprobe
        /// deutscher Begriffe geht dabei nichts verloren — die deutschen Wörter, die es
        /// ins CLIP-Vokabular geschafft haben, deckt der Übersetzer ohnehin ab und sie
        /// kommen hier gar nicht erst an.
        /// </summary>
        public IReadOnlyList<string> LetzteNichtUebersetzt { get; private set; } = Array.Empty<string>();
        private CnnDescriptor? _cnn;
        private ClipTextEncoder? _text;
        private OpenVocabTagger? _tagger;
        private ZeroShotTagger? _zeroShot;
        private bool _versucht;

        /// <summary>True, sobald Vision-Modell + Text-Encoder + Tagger bereitstehen.</summary>
        public bool Bereit => _cnn is { IsPlaceholder: false } && _tagger is not null;

        /// <summary>
        /// Lädt die Modelle einmalig. Gibt false zurück, wenn keine echten
        /// Modelldateien gefunden wurden (dann bleibt der Dienst ohne Funktion).
        /// </summary>
        public async Task<bool> StelleSicherGeladenAsync()
        {
            if (Bereit) return true;

            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                if (Bereit) return true;
                if (_versucht && _tagger is null) return false; // schon einmal erfolglos versucht
                _versucht = true;

                await Task.Run(() =>
                {
                    string? vision = FindeModell("clip-vit-b32-vision.onnx");
                    (string model, string vocab, string merges)? text = FindeTextDateien();
                    if (vision is null || text is null) return;

                    _cnn = new CnnDescriptor(vision);
                    if (_cnn.IsPlaceholder) return; // Modell nicht ladbar

                    _text = new ClipTextEncoder(text.Value.model, text.Value.vocab, text.Value.merges);
                    _zeroShot = new ZeroShotTagger(_text, BuildCategories(), minRelevance: 0.20f);
                    _tagger = new OpenVocabTagger(_text, Concepts, minRelevance: 0.20f);
                }).ConfigureAwait(false);

                return Bereit;
            }
            finally
            {
                _gate.Release();
            }
        }

        /// <summary>
        /// Erkennt die passendsten Begriffe zu einer Bilddatei. Liefert eine leere
        /// Liste, wenn die Modelle fehlen oder nichts über der Schwelle liegt.
        /// </summary>
        public async Task<IReadOnlyList<(string Word, float Score)>> ErkenneAsync(
            string bildPfad, float minRelevance, int topN = 12)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false)) return Array.Empty<(string, float)>();
            if (string.IsNullOrEmpty(bildPfad) || !File.Exists(bildPfad)) return Array.Empty<(string, float)>();

            return await Task.Run(() =>
            {
                var rgb = WpfImaging.LoadRgb(bildPfad);
                float[] emb = _cnn!.Describe(rgb);
                return _tagger!.DescribeScored(emb, topN, minRelevance);
            }).ConfigureAwait(false);
        }

        /// <summary>Untergrenze der Einzelanalyse; darüber filtert erst der Schwellenregler.</summary>
        public const float ErkennungMindestScore = 0.10f;

        /// <summary>So viele Begriffe liefert die Einzelanalyse höchstens.</summary>
        public const int ErkennungAnzahl = 20;

        /// <summary>
        /// Berechnet eine Heatmap (Ähnlichkeits-Grid) für einen Begriff auf einem Bild.
        /// Das Bild wird in gridSize×gridSize Kacheln aufgeteilt, jede einzeln durch CLIP
        /// geschickt und mit dem Text-Embedding des Begriffs verglichen.
        /// Rückgabe: float[row,col] mit Werten 0..1.
        /// </summary>
        public async Task<float[,]?> HeatmapAsync(string bildPfad, string begriffEnglisch, int gridSize = 4)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false)) return null;
            if (_text is null) return null;
            if (string.IsNullOrEmpty(bildPfad) || !File.Exists(bildPfad)) return null;

            return await Task.Run(() =>
            {
                var rgb = WpfImaging.LoadRgb(bildPfad);
                float[] textVec = _text.Embed($"a photo of a {begriffEnglisch}");
                var scores = new float[gridSize, gridSize];

                int cropW = rgb.Width / gridSize;
                int cropH = rgb.Height / gridSize;
                if (cropW < 4 || cropH < 4) return null;

                for (int row = 0; row < gridSize; row++)
                {
                    for (int col = 0; col < gridSize; col++)
                    {
                        int x0 = col * cropW;
                        int y0 = row * cropH;
                        var cropPixels = new byte[cropW * cropH * 3];
                        for (int y = 0; y < cropH; y++)
                        {
                            int srcOff = ((y0 + y) * rgb.Width + x0) * 3;
                            int dstOff = y * cropW * 3;
                            Array.Copy(rgb.Pixels, srcOff, cropPixels, dstOff, cropW * 3);
                        }
                        var crop = new RgbImage(cropW, cropH, cropPixels);
                        float[] emb = _cnn!.Describe(crop);
                        scores[row, col] = _cnn.Similarity(emb, textVec);
                    }
                }
                return scores;
            }).ConfigureAwait(false);
        }

        /// <summary>Name der Cache-Datei je Ordner (CLIP-Embeddings).</summary>
        public const string CacheDateiName = ".bildindex.clip.json";

        /// <summary>
        /// Freitextsuche in den Indexen der angegebenen Ordner: deutsche Anfrage →
        /// Englisch → CLIP-Text-Embedding → Vergleich mit den Bild-Embeddings.
        /// Liefert die ähnlichsten Pfade mit Score, über alle Ordner zusammen die besten
        /// <paramref name="topN"/> (leer, wenn keiner indexiert ist).
        ///
        /// Die Werte mehrerer Ordner lassen sich ohne Umrechnung mischen: Es ist der rohe
        /// Kosinus zwischen Text und Bild, ohne ordnerweise Kalibrierung — 31 % in einem
        /// Ordner bedeuten dasselbe wie 31 % im anderen.
        /// </summary>
        /// <param name="ordner">Zu durchsuchende Ordner. Fehlende und solche ohne Index werden übersprungen.</param>
        /// <param name="fortschritt">Meldet (fertige Ordner, Gesamtzahl).</param>
        public async Task<IReadOnlyList<(string Path, float Score)>> SucheAsync(
            IReadOnlyList<string> ordner, string frageDeutsch, int topN = 40, float minSim = 0f,
            IProgress<(int Fertig, int Gesamt)>? fortschritt = null,
            CancellationToken abbruch = default)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false))
                return Array.Empty<(string, float)>();
            if (_text is null || string.IsNullOrWhiteSpace(frageDeutsch) ||
                ordner is null || ordner.Count == 0)
                return Array.Empty<(string, float)>();

            return await Task.Run<IReadOnlyList<(string Path, float Score)>>(() =>
            {
                string englisch = _uebersetzer.Translate(frageDeutsch, out var unbekannt);

                // Nur melden, was CLIP auch wirklich nichts sagt. Ein Wort mit eigenem
                // Token im Vokabular geht unübersetzt durch und trifft trotzdem — das
                // gilt für englische Eingaben ebenso wie für Wörter, die in beiden
                // Sprachen gleich heissen (Sofa, Hotel, Taxi).
                LetzteNichtUebersetzt = unbekannt
                    .Where(w => !_text.KenntGanzesWort(w))
                    .ToArray();

                // Dieselbe Vorlage wie der OpenVocabTagger ("a photo of {w}"), auch für ein
                // einzelnes Wort. Mit "a photo of a car" läge der Score ein paar Zehntel
                // neben dem des Chips "Auto" — ein Bild, das der Chip knapp über der
                // Schwelle findet, fiele hier knapp darunter, und Suchfeld und Chip
                // lieferten für dasselbe Wort verschiedene Treffer.
                int wordCount = englisch.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;
                string clipQuery = wordCount <= 3 ? $"a photo of {englisch}"
                                 : englisch;
                float[] vec = _text.Embed(clipQuery);

                // Je Ordner die besten topN, danach über alle zusammen noch einmal: Was
                // in seinem Ordner nicht unter die besten topN kommt, kann es insgesamt
                // auch nicht.
                var treffer = new List<(string Path, float Score)>();
                int fertig = 0;

                foreach (string o in ordner)
                {
                    abbruch.ThrowIfCancellationRequested();

                    string cache = Path.Combine(o, CacheDateiName);
                    if (Directory.Exists(o) && File.Exists(cache))
                    {
                        var index = new ImageIndex(_cnn!);
                        index.Load(cache, nurAusDiesemOrdner: true);
                        treffer.AddRange(index.QueryByVector(vec, topN, minSim)
                            .Select(r => (r.Path, r.Similarity)));
                    }

                    fortschritt?.Report((++fertig, ordner.Count));
                }

                return treffer
                    .OrderByDescending(t => t.Score)
                    .Take(topN)
                    .ToList();
            }, abbruch).ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<string>> SucheNachFilterAsync(string ordner, string kategorie, string wert)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false)) return Array.Empty<string>();
            if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner))
                return Array.Empty<string>();

            return await Task.Run(() =>
            {
                var index = new ImageIndex(_cnn!);
                index.Load(Path.Combine(ordner, CacheDateiName), nurAusDiesemOrdner: true);
                if (index.Count == 0) return Array.Empty<string>();

                var treffer = string.Equals(kategorie, "Erkannt", StringComparison.OrdinalIgnoreCase)
                    ? index.FilterByConcept(wert)
                    : index.FilterByTag(kategorie, wert);

                return treffer.Select(e => e.Path).ToArray();
            }).ConfigureAwait(false);
        }

        public async Task<IReadOnlyList<string>> SucheNachKonzeptAsync(string ordner, string konzeptEnglisch)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false)) return Array.Empty<string>();
            if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner))
                return Array.Empty<string>();

            return await Task.Run(() =>
            {
                var index = new ImageIndex(_cnn!);
                index.Load(Path.Combine(ordner, CacheDateiName), nurAusDiesemOrdner: true);
                if (index.Count == 0) return Array.Empty<string>();

                return index.FilterByConcept(konzeptEnglisch)
                    .Select(e => e.Path)
                    .ToArray();
            }).ConfigureAwait(false);
        }

        /// <summary>
        /// Alle Bilder der Ordner, bei denen die Einzelanalyse den Begriff als Chip
        /// zeigen würde: unter den ersten <see cref="ErkennungAnzahl"/> Begriffen und
        /// mindestens <paramref name="schwelle"/>. Gerechnet wird mit den Embeddings des
        /// Index, nicht mit seinen gespeicherten Begriffen — die enthalten nur die ersten
        /// acht je Bild, und ein Chip auf Platz neun fände sein eigenes Bild nicht.
        /// Sortiert nach Score, das deutlichste Bild zuerst — über alle Ordner zusammen,
        /// denn der Score wird je Bild gegen das Vokabular bestimmt und hängt nicht vom
        /// Ordner ab.
        ///
        /// Zu <paramref name="bildPfad"/> (dem Bild des Chips) steht im Ergebnis, ob und
        /// wie der Index es kennt — fehlt es in den Treffern, sagt das den Grund.
        /// </summary>
        /// <param name="ordner">Zu durchsuchende Ordner. Fehlende und solche ohne Index werden übersprungen.</param>
        /// <param name="fortschritt">Meldet (fertige Ordner, Gesamtzahl).</param>
        public async Task<BegriffSuchErgebnis> SucheNachErkanntemBegriffAsync(
            IReadOnlyList<string> ordner, string konzeptEnglisch, float schwelle, string? bildPfad,
            IProgress<(int Fertig, int Gesamt)>? fortschritt = null,
            CancellationToken abbruch = default)
        {
            var leer = new BegriffSuchErgebnis(Array.Empty<string>(), 0, null);
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false)) return leer;
            if (ordner is null || ordner.Count == 0)
                return leer;

            float untergrenze = Math.Max(schwelle, ErkennungMindestScore);

            // Eigener Faden statt Thread-Pool: Läuft nebenher ein Indexieren, belegt
            // dessen Parallel.ForEach alle Pool-Fäden, und ein Task.Run wartete, bis der
            // Pool einen weiteren nachschiebt — derselbe Grund wie bei der Haltung.
            return await Task.Factory.StartNew(() =>
            {
                var treffer = new List<(string Path, float Score)>();
                int indexBilder = 0;
                (float Score, int Rang)? bildImIndex = null;
                int fertig = 0;

                foreach (string o in ordner)
                {
                    abbruch.ThrowIfCancellationRequested();

                    string cache = Path.Combine(o, CacheDateiName);
                    if (Directory.Exists(o) && File.Exists(cache))
                    {
                        var index = new ImageIndex(_cnn!);
                        index.Load(cache, nurAusDiesemOrdner: true);
                        indexBilder += index.Count;

                        foreach (var e in index.Entries)
                        {
                            // Auch innerhalb eines Ordners: Ein neuer Rechtsklick bricht
                            // diesen Lauf ab, und ein grosser Ordner soll ihn nicht aufhalten.
                            abbruch.ThrowIfCancellationRequested();

                            if (_tagger!.ScoreFallsGenannt(e.Descriptor, konzeptEnglisch, ErkennungAnzahl, untergrenze) is float s)
                                treffer.Add((e.Path, s));
                        }

                        if (bildImIndex is null && !string.IsNullOrEmpty(bildPfad))
                        {
                            var eigenes = index.Entries.FirstOrDefault(e => string.Equals(e.Path, bildPfad, StringComparison.OrdinalIgnoreCase));
                            if (eigenes is not null)
                                bildImIndex = _tagger!.Bewerte(eigenes.Descriptor, konzeptEnglisch) ?? (0f, 0);
                        }
                    }

                    fortschritt?.Report((++fertig, ordner.Count));
                }

                var pfade = treffer
                    .OrderByDescending(t => t.Score)
                    .Select(t => t.Path)
                    .ToArray();

                return new BegriffSuchErgebnis(pfade, indexBilder, bildImIndex);
            }, abbruch, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(false);
        }

        /// <summary>
        /// Ergebnis von <see cref="SucheNachErkanntemBegriffAsync"/>.
        /// </summary>
        /// <param name="Pfade">Die Treffer, deutlichstes Bild zuerst.</param>
        /// <param name="IndexBilder">Bilder in den Indexen aller durchsuchten Ordner; 0 = kein Index.</param>
        /// <param name="BildImIndex">Score und Platz des Chip-Bildes laut Index; <c>null</c>, wenn der Index es nicht kennt.</param>
        public sealed record BegriffSuchErgebnis(
            IReadOnlyList<string> Pfade, int IndexBilder, (float Score, int Rang)? BildImIndex);

        /// <summary>
        /// Anker-Schwelle der erweiterten Seriensuche: ein Kettenglied muss zusätzlich
        /// zum direkten Vorgänger (≥ minSim) auch dem Startbild noch ≥ dieser Schwelle
        /// ähneln. Verhindert, dass die Kette wegdriftet und Fremdbilder einsammelt.
        /// </summary>
        private const float AnkerSchwelle = 0.70f;

        /// <summary>
        /// Erweiterte Seriensuche (Kettensuche): startet beim ausgewählten Bild
        /// und folgt transitiv allen Nachbarn mit ≥ minSim. Bild A→B→C→D bilden
        /// eine Kette, auch wenn A und D nichts gemeinsam haben – solange jedes Glied
        /// dem Startbild noch mindestens <see cref="AnkerSchwelle"/> ähnelt.
        /// </summary>
        public async Task<IReadOnlyList<(string Path, float Score)>> SucheNachErweiterterSerieAsync(
            string ordner, string bildPfad, float minSim = 0.85f,
            IProgress<(int Prozent, int RestSekunden)>? fortschritt = null,
            CancellationToken abbruch = default)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false))
                return Array.Empty<(string, float)>();
            if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner))
                return Array.Empty<(string, float)>();

            return await Task.Run<IReadOnlyList<(string Path, float Score)>>(() =>
            {
                var index = new ImageIndex(_cnn!);
                index.Load(Path.Combine(ordner, CacheDateiName), nurAusDiesemOrdner: true);
                if (index.Count == 0) return Array.Empty<(string, float)>();

                abbruch.ThrowIfCancellationRequested();

                var lookup = new Dictionary<string, IndexEntry>(StringComparer.OrdinalIgnoreCase);
                foreach (var e in index.Entries)
                    lookup[e.Path] = e;

                if (!lookup.TryGetValue(bildPfad, out var start) || start.Descriptor.Length == 0)
                    return Array.Empty<(string, float)>();

                var besucht = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { bildPfad };
                var queue = new Queue<IndexEntry>();
                queue.Enqueue(start);
                var ergebnis = new List<(string Path, float Score)> { (bildPfad, 1f) };

                int gesamt = lookup.Count;
                long vergleiche = 0;          // gemachte Ähnlichkeits-Vergleiche
                long letzteMeldung = 0;
                var uhr = System.Diagnostics.Stopwatch.StartNew();

                while (queue.Count > 0)
                {
                    abbruch.ThrowIfCancellationRequested();
                    var aktuell = queue.Dequeue();
                    foreach (var kandidat in lookup.Values)
                    {
                        if (besucht.Contains(kandidat.Path))
                            continue;
                        float sim = _cnn!.Similarity(aktuell.Descriptor, kandidat.Descriptor);
                        vergleiche++;
                        if (sim >= minSim)
                        {
                            // Anker: muss auch dem Startbild noch ähneln, sonst driftet
                            // die Kette weg und sammelt Fremdbilder ein.
                            float simZumStart = _cnn.Similarity(start.Descriptor, kandidat.Descriptor);
                            if (simZumStart >= AnkerSchwelle)
                            {
                                besucht.Add(kandidat.Path);
                                ergebnis.Add((kandidat.Path, sim));
                                queue.Enqueue(kandidat);
                            }
                        }

                        // ~alle 2000 Vergleiche Fortschritt + Restzeit hochrechnen.
                        // Schätzung: jedes gefundene Bild wird noch gegen alle geprüft,
                        // also geschätzte Gesamt-Vergleiche = gefundene × alle Bilder.
                        if (fortschritt != null && vergleiche - letzteMeldung >= 2000)
                        {
                            letzteMeldung = vergleiche;
                            long geschaetzt = (long)besucht.Count * gesamt;
                            if (geschaetzt < vergleiche) geschaetzt = vergleiche;

                            int prozent = (int)(100.0 * vergleiche / geschaetzt);
                            if (prozent > 99) prozent = 99;   // 100 erst wenn fertig

                            double proSek = vergleiche / Math.Max(uhr.Elapsed.TotalSeconds, 0.001);
                            int restSek = (int)Math.Ceiling((geschaetzt - vergleiche) / Math.Max(proSek, 1));

                            fortschritt.Report((prozent, restSek));
                        }
                    }
                }

                fortschritt?.Report((100, 0));
                return ergebnis;
            }, abbruch).ConfigureAwait(false);
        }

        /// <summary>
        /// Seriensuche: holt das gespeicherte CLIP-Embedding des Bildes aus dem
        /// Index und sucht alle visuell ähnlichen Bilder im selben Ordner.
        /// </summary>
        /// <param name="kalibrierKomponenten">
        /// −1 = aus (roher CLIP-Kosinus). Ab 0 werden die Embeddings vor dem
        /// Vergleich zentriert und so viele Hauptkomponenten herausprojiziert
        /// (siehe <see cref="EmbeddingKalibrierung"/>). Die Ähnlichkeitsskala ist dann
        /// eine andere — <paramref name="minSim"/> muss dafür passend gewählt sein.
        /// </param>
        /// <summary>
        /// Der Index-Eintrag zum Anfragebild — erst über den Pfad, ersatzweise über den
        /// Dateinamen.
        ///
        /// Der Index hält die Pfade vom Zeitpunkt des Indexierens fest. Diese Anwendung
        /// verschiebt Bilder aber nach <c>kein_Fav</c> und Geschwisterordner, und genau ein
        /// solches, bereits weggelegtes Bild nimmt man als Anfrage, um die übersehenen
        /// Geschwister zu finden. Über den Pfad allein war es nicht auffindbar, der Lauf
        /// endete ohne Treffer — ohne erkennbaren Grund, denn das Bild lag ja sichtbar in
        /// der Miniaturleiste.
        ///
        /// Der Rückfall über den Dateinamen ist hier gefahrlos: Der Index ist mit
        /// <c>nurAusDiesemOrdner</c> geladen, umfasst also einen einzigen Ordner, und
        /// darin sind Dateinamen eindeutig.
        /// </summary>
        private static IndexEntry? FindeAnfrage(ImageIndex index, string bildPfad)
        {
            var treffer = index.Entries
                .FirstOrDefault(e => string.Equals(e.Path, bildPfad, StringComparison.OrdinalIgnoreCase));

            if (treffer is not null)
            {
                return treffer;
            }

            string name = Path.GetFileName(bildPfad);
            return index.Entries.FirstOrDefault(
                e => string.Equals(Path.GetFileName(e.Path), name, StringComparison.OrdinalIgnoreCase));
        }

        public async Task<IReadOnlyList<(string Path, float Score)>> SucheNachSerieAsync(
            string ordner, string bildPfad, int topN = 80, float minSim = 0.85f,
            CancellationToken abbruch = default, int kalibrierKomponenten = -1)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false))
                return Array.Empty<(string, float)>();
            if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner))
                return Array.Empty<(string, float)>();

            return await Task.Run<IReadOnlyList<(string Path, float Score)>>(() =>
            {
                var index = new ImageIndex(_cnn!);
                index.Load(Path.Combine(ordner, CacheDateiName), nurAusDiesemOrdner: true);
                if (index.Count == 0) return Array.Empty<(string, float)>();

                abbruch.ThrowIfCancellationRequested();

                var entry = FindeAnfrage(index, bildPfad);
                if (entry is null || entry.Descriptor.Length == 0)
                    return Array.Empty<(string, float)>();

                var treffer = new List<(string Path, float Score)>();

                // Kalibrierter Weg: Mittelvektor und stärkste Hauptkomponenten aus dem
                // gesamten Ordner-Index gewinnen, dann darauf vergleichen.
                EmbeddingKalibrierung? kalibrierung = null;
                if (kalibrierKomponenten >= 0)
                {
                    var gueltige = index.Entries
                        .Where(e => e.Descriptor.Length > 0)
                        .Select(e => e.Descriptor)
                        .ToList();

                    kalibrierung = EmbeddingKalibrierung.Erstelle(gueltige, kalibrierKomponenten, abbruch);
                }

                if (kalibrierung is not null)
                {
                    var frageVektor = kalibrierung.Anwenden(entry.Descriptor);

                    foreach (var k in index.Entries)
                    {
                        abbruch.ThrowIfCancellationRequested();
                        if (k.Descriptor.Length == 0) continue;

                        float sim = EmbeddingKalibrierung.Aehnlichkeit(
                            frageVektor, kalibrierung.Anwenden(k.Descriptor));

                        if (sim >= minSim)
                            treffer.Add((k.Path, sim));
                    }
                }
                else
                {
                    foreach (var k in index.Entries)
                    {
                        abbruch.ThrowIfCancellationRequested();
                        if (k.Descriptor.Length == 0) continue;
                        float sim = _cnn!.Similarity(entry.Descriptor, k.Descriptor);
                        if (sim >= minSim)
                            treffer.Add((k.Path, sim));
                    }
                }

                treffer.Sort((a, b) => b.Score.CompareTo(a.Score));
                if (treffer.Count > topN)
                    treffer.RemoveRange(topN, treffer.Count - topN);

                return treffer;
            }, abbruch).ConfigureAwait(false);
        }

        /// <summary>
        /// Wie <see cref="SucheNachSerieAsync"/>, aber über mehrere Ordner.
        ///
        /// Das Anfragebild muss im Index **seines eigenen** Ordners stehen — von dort
        /// kommt die Beschreibung. Verglichen wird sie danach gegen die Indexe aller
        /// angegebenen Ordner.
        ///
        /// <b>Ohne Kalibrierung.</b> Sie gewinnt Mittelvektor und Hauptkomponenten aus
        /// einem Ordner-Index; über mehrere Ordner hinweg wäre nicht definiert, welcher
        /// Bestand die Bezugsgrösse liefert — ein gemeinsamer Bezug über alle Ordner
        /// wäre etwas anderes als der ordnerweise, und die eingemessenen Schwellen
        /// gälten nicht mehr. Deshalb hier bewusst der schlichte Kosinus-Vergleich.
        /// </summary>
        /// <param name="ordner">Zu durchsuchende Ordner. Fehlende werden übersprungen.</param>
        /// <param name="fortschritt">Meldet (fertige Ordner, Gesamtzahl).</param>
        /// <param name="ohneFarbe">
        /// True = „Ähnliche Form": Vor dem Vergleich werden aus beiden Vektoren die
        /// Farbrichtungen herausgerechnet — aus dem Text (<see cref="HoleFarbRaum"/>) und
        /// aus den durchsuchten Bildern selbst (<see cref="ErweitereUmBildFarben"/>). Damit zählt
        /// eine rothaarige Figur in Blau genauso wie eine blonde in Grün, solange Motiv
        /// und Aufbau passen. Die Skala bleibt die des rohen Kosinus, der Schema-Regler
        /// gilt also unverändert.
        /// </param>
        public async Task<IReadOnlyList<(string Path, float Score)>> SucheNachSerieInOrdnernAsync(
            IReadOnlyList<string> ordner, string bildPfad, int topN = 200, float minSim = 0.5f,
            IProgress<(int Fertig, int Gesamt)>? fortschritt = null,
            CancellationToken abbruch = default, bool ohneFarbe = false)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false))
                return Array.Empty<(string, float)>();
            if (ordner is null || ordner.Count == 0 || string.IsNullOrEmpty(bildPfad))
                return Array.Empty<(string, float)>();

            string? heimatOrdner = Path.GetDirectoryName(bildPfad);

            // Liegt das Anfragebild in einer Ablage — der Fall, wenn man ein bereits
            // weggelegtes Bild als Anfrage nimmt —, hat sein Ordner keine Indexdatei. Dann
            // gilt der erste Suchordner: Die Aufrufer stellen die Heimat dort an den Anfang.
            if (string.IsNullOrEmpty(heimatOrdner)
                || !File.Exists(Path.Combine(heimatOrdner, CacheDateiName)))
            {
                heimatOrdner = ordner[0];
            }

            if (string.IsNullOrEmpty(heimatOrdner))
                return Array.Empty<(string, float)>();

            return await Task.Run<IReadOnlyList<(string Path, float Score)>>(() =>
            {
                // 1) Beschreibung des Anfragebildes aus seinem eigenen Ordner holen.
                var heimat = new ImageIndex(_cnn!);
                heimat.Load(Path.Combine(heimatOrdner, CacheDateiName), nurAusDiesemOrdner: true);

                // Über Pfad, ersatzweise über den Dateinamen — Begründung bei FindeAnfrage.
                var frage = FindeAnfrage(heimat, bildPfad);

                if (frage is null || frage.Descriptor.Length == 0)
                    return Array.Empty<(string, float)>();

                // 2) Gegen jeden Ordner vergleichen.
                var treffer = new List<(string Path, float Score)>();
                int fertig = 0;

                if (ohneFarbe)
                {
                    // Ohne Textmodell gibt es keinen Farbraum — dann lieber gar nicht
                    // suchen als still mit Farbe, sonst hiesse der Knopf anders, als er
                    // rechnet.
                    float[][]? textRaum = HoleFarbRaum();
                    if (textRaum is null)
                        return Array.Empty<(string, float)>();

                    // Erst alles laden, dann vergleichen: Die Farbrichtungen der Bilder
                    // (ErweitereUmBildFarben) brauchen sämtliche Vektoren der Suche.
                    // Mehrere Leser, aber in der Reihenfolge der Ordner abgelegt, damit
                    // jeder Lauf dieselben Farbrichtungen und Treffer ergibt.
                    var jeOrdner = new List<IndexEntry>?[ordner.Count];
                    Parallel.For(0, ordner.Count, new ParallelOptions { MaxDegreeOfParallelism = IndexLeser, CancellationToken = abbruch }, i =>
                    {
                        string cache = Path.Combine(ordner[i], CacheDateiName);
                        if (File.Exists(cache))
                        {
                            var index = new ImageIndex(_cnn!);
                            index.Load(cache, nurAusDiesemOrdner: true);
                            jeOrdner[i] = index.Entries.Where(e => e.Descriptor.Length > 0).ToList();
                        }

                        fortschritt?.Report((Interlocked.Increment(ref fertig), ordner.Count));
                    });
                    var alle = jeOrdner.Where(l => l is not null).SelectMany(l => l!).ToList();

                    float[][] farbRaum = ErweitereUmBildFarben(
                        textRaum, alle.Select(e => e.Descriptor).ToList(), abbruch);

                    float[] frageVektor = OhneFarbe(frage.Descriptor, farbRaum);
                    var (personJa, personNein) = HolePersonenTexte();
                    var personenwerte = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);

                    for (int i = 0; i < alle.Count; i++)
                    {
                        if ((i & 255) == 0)
                            abbruch.ThrowIfCancellationRequested();

                        var k = alle[i];
                        float sim = _cnn!.Similarity(frageVektor, OhneFarbe(k.Descriptor, farbRaum));
                        if (sim >= minSim)
                        {
                            treffer.Add((k.Path, sim));

                            // Am rohen Vektor, nicht am farblosen — CLIPs Urteil über das ganze Bild.
                            personenwerte[k.Path] = Skalar(k.Descriptor, personJa) - Skalar(k.Descriptor, personNein);
                        }
                    }

                    LetzteClipPersonenwerte = personenwerte;
                }
                else
                {
                    foreach (string o in ordner)
                    {
                        abbruch.ThrowIfCancellationRequested();

                        string cache = Path.Combine(o, CacheDateiName);
                        if (Directory.Exists(o) && File.Exists(cache))
                        {
                            var index = new ImageIndex(_cnn!);
                            index.Load(cache, nurAusDiesemOrdner: true);

                            foreach (var k in index.Entries)
                            {
                                if (k.Descriptor.Length == 0) continue;

                                float sim = _cnn!.Similarity(frage.Descriptor, k.Descriptor);
                                if (sim >= minSim)
                                    treffer.Add((k.Path, sim));
                            }
                        }

                        fortschritt?.Report((++fertig, ordner.Count));
                    }
                }

                // Derselbe Pfad kann in zwei Indexen stehen – etwa wenn ein Ordner und
                // sein Unterordner beide indexiert sind. Der bessere Wert gewinnt.
                var beste = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
                foreach (var (pfad, wert) in treffer)
                {
                    if (!beste.TryGetValue(pfad, out float alt) || wert > alt)
                        beste[pfad] = wert;
                }

                var ergebnis = beste.Select(p => (Path: p.Key, Score: p.Value)).ToList();
                ergebnis.Sort((a, b) => b.Score.CompareTo(a.Score));

                if (ergebnis.Count > topN)
                    ergebnis.RemoveRange(topN, ergebnis.Count - topN);

                return ergebnis;
            }, abbruch).ConfigureAwait(false);
        }

        /// <summary>
        /// Farbwörter für den Farbraum. Blond steht dabei, weil es bei Haaren die
        /// häufigste Farbe ist, die sonst keines der Grundwörter trifft.
        /// </summary>
        private static readonly string[] FarbWoerter =
        {
            "red", "orange", "yellow", "green", "blue", "purple", "pink",
            "brown", "black", "white", "gray", "blonde",
        };

        /// <summary>
        /// Drei Stellen, an denen Farbe ein Bild bestimmt: das Bild als Ganzes, die Haare
        /// und die Kleidung. Bei gezeichneten Figuren sind Haar- und Kleidungsfarbe genau
        /// das, woran „dieselbe Figur" hängt — die sollen bei „Ähnliche Form" nicht zählen.
        /// </summary>
        private static readonly string[] FarbVorlagen =
        {
            "a {0} picture",
            "a person with {0} hair",
            "a person wearing {0} clothes",
        };

        private float[][]? _farbRaum;
        private readonly object _farbRaumSperre = new();

        /// <summary>
        /// Die Richtungen im CLIP-Raum, in denen sich nur die Farbe ändert —
        /// orthonormiert, einmal berechnet und danach behalten.
        ///
        /// Je Vorlage werden die Textvektoren aller Farbwörter gebildet und ihr
        /// Mittel abgezogen. Was übrig bleibt, ist der Unterschied zwischen den Farben;
        /// der gemeinsame Teil („eine Person mit … Haaren") hebt sich auf. Diese
        /// Unterschiede, über alle Vorlagen nach Gram-Schmidt orthonormiert, spannen
        /// den Farbraum auf — höchstens 33 der 512 Richtungen.
        ///
        /// Die Richtungen stammen aus dem Textteil von CLIP, verglichen werden
        /// Bildvektoren. Beide liegen im selben Raum, aber nicht deckungsgleich; der
        /// Farbanteil der Bilder wird damit verringert, nicht restlos getilgt.
        ///
        /// Null, wenn das Textmodell fehlt.
        /// </summary>
        private float[][]? HoleFarbRaum()
        {
            lock (_farbRaumSperre)
            {
                if (_farbRaum is not null)
                    return _farbRaum;

                if (_text is null)
                    return null;

                var basis = new List<float[]>();

                foreach (string vorlage in FarbVorlagen)
                {
                    foreach (var zentriert in HoleZentrierteFarbTexte(vorlage))
                    {
                        int dim = zentriert.Length;
                        var richtung = new double[dim];
                        for (int d = 0; d < dim; d++) richtung[d] = zentriert[d];

                        // Gram-Schmidt: schon erfasste Richtungen abziehen. Was danach
                        // kaum noch Länge hat, war von den bisherigen abhängig (je
                        // Vorlage ist die letzte Farbe durch das Mittel festgelegt).
                        foreach (var u in basis)
                        {
                            double s = 0;
                            for (int d = 0; d < dim; d++) s += richtung[d] * u[d];
                            for (int d = 0; d < dim; d++) richtung[d] -= s * u[d];
                        }

                        double norm = 0;
                        for (int d = 0; d < dim; d++) norm += richtung[d] * richtung[d];
                        norm = Math.Sqrt(norm);
                        if (norm < 1e-3)
                            continue;

                        var einheit = new float[dim];
                        for (int d = 0; d < dim; d++) einheit[d] = (float)(richtung[d] / norm);
                        basis.Add(einheit);
                    }
                }

                _farbRaum = basis.ToArray();
                return _farbRaum;
            }
        }

        private readonly Dictionary<string, float[][]> _farbTexte = new();

        /// <summary>
        /// Unter diesem Wert sieht CLIP keine Person: Ähnlichkeit zu „a picture of a person"
        /// minus die zu „a picture with no people". Allein trennt das nicht — erst zusammen
        /// mit <see cref="PersonenService.KeinePersonUnter"/>.
        /// </summary>
        public const float ClipKeinePersonUnter = 0.015f;

        /// <summary>
        /// CLIPs Personenwert je Treffer der letzten „Ähnliche Form"-Suche, Schlüssel ist der
        /// Pfad aus dem Index. Für den Personenfilter, der sonst die Vektoren neu laden müsste.
        /// </summary>
        public IReadOnlyDictionary<string, float> LetzteClipPersonenwerte { get; private set; }
            = new Dictionary<string, float>();

        private float[]? _personJa, _personNein;

        /// <summary>Die beiden Textvektoren für den Personenwert, einmal berechnet.</summary>
        private (float[] Ja, float[] Nein) HolePersonenTexte()
        {
            lock (_farbRaumSperre)
            {
                _personJa ??= _text!.Embed("a picture of a person");
                _personNein ??= _text!.Embed("a picture with no people");
                return (_personJa, _personNein);
            }
        }

        private static readonly string[] LiegtVorlagen =
        {
            "a woman lying on a bed", "a person lying on her back", "lying down, view from her feet",
        };

        private static readonly string[] StehtVorlagen =
        {
            "a woman standing", "a person standing upright", "a standing pose",
        };

        private float[]? _liegtRichtung;

        /// <summary>Mittel der Vorlagen für „liegt“ minus Mittel der Vorlagen für „steht“, einmal berechnet.</summary>
        private float[] HoleLiegtRichtung()
        {
            lock (_farbRaumSperre)
            {
                if (_liegtRichtung is not null)
                    return _liegtRichtung;

                float[]? summe = null;
                foreach (var (vorlagen, vorzeichen) in new[] { (LiegtVorlagen, 1f), (StehtVorlagen, -1f) })
                    foreach (string vorlage in vorlagen)
                    {
                        float[] text = _text!.Embed(vorlage);
                        summe ??= new float[text.Length];
                        for (int d = 0; d < text.Length; d++)
                            summe[d] += vorzeichen * text[d] / vorlagen.Length;
                    }

                return _liegtRichtung = summe!;
            }
        }

        /// <summary>So viele Bildindexe lesen <see cref="LiegtWerteAsync"/> und die Suche ohne Farbe gleichzeitig; mehr bringen auf einer USB-Platte nichts.</summary>
        private const int IndexLeser = 4;

        /// <summary>
        /// Schon gelesene Werte je Bildindex, nach Dateiname. Bleibt bis zum Programmende: Von
        /// kalter Platte dauert ein grosser Bildindex Sekunden, und bei der nächsten Suche
        /// liegen die Treffer oft in denselben Ordnern.
        /// </summary>
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Dictionary<string, float>> _liegtJeIndex
            = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>„Liegt statt steht“ für jedes Bild eines Bildindex, nach Dateiname.</summary>
        private Dictionary<string, float> LiegtWerteDesIndex(string cache, float[] richtung)
        {
            // Nach dem Neuindizieren gilt der alte Stand nicht mehr.
            string schluessel = cache + "|" + File.GetLastWriteTimeUtc(cache).Ticks;
            return _liegtJeIndex.GetOrAdd(schluessel, _ =>
            {
                // Über den Dateinamen: Der Index hält die Pfade vom Zeitpunkt des Indexierens
                // fest. Darum auch ohne nurAusDiesemOrdner: Das listet bei fremden Pfaden (anderer
                // Laufwerksbuchstabe) den ganzen Ordner auf und verdoppelt so die Lesezeit.
                var index = new ImageIndex(_cnn!);
                index.Load(cache);

                var werte = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
                foreach (var eintrag in index.Entries)
                    if (eintrag.Descriptor.Length > 0)
                        werte[Path.GetFileName(eintrag.Path)] = Skalar(eintrag.Descriptor, richtung);
                return werte;
            });
        }

        /// <summary>
        /// Wie sehr CLIP jedes Bild für „liegt“ statt „steht“ hält, aus den gespeicherten
        /// Bildvektoren. Gemessen: Figuren mit waagrechtem Rumpf um +0,034, ganze stehende
        /// Figuren um −0,027. Die Körperpunkte allein geben das nicht her: Von den Füssen her
        /// aufgenommen steht eine liegende Figur senkrecht im Bild.
        ///
        /// Gelesen werden nur die Indexe der Ordner, in denen die Bilder liegen; bei einer
        /// Ablage ohne eigenen Index der des Ordners darüber. Bilder ohne Vektor fehlen im
        /// Ergebnis.
        /// </summary>
        public async Task<Dictionary<string, float>> LiegtWerteAsync(
            IReadOnlyCollection<string> pfade, IProgress<(int Fertig, int Gesamt)>? fortschritt, CancellationToken abbruch)
        {
            var werte = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            if (pfade.Count == 0 || !await StelleSicherGeladenAsync().ConfigureAwait(false))
                return werte;

            return await Task.Run(() =>
            {
                float[] richtung = HoleLiegtRichtung();
                var ordner = pfade.GroupBy(p => Path.GetDirectoryName(p) ?? string.Empty, StringComparer.OrdinalIgnoreCase).ToList();
                int fertig = 0;

                Parallel.ForEach(ordner, new ParallelOptions { MaxDegreeOfParallelism = IndexLeser, CancellationToken = abbruch }, gruppe =>
                {
                    string cache = Path.Combine(gruppe.Key, CacheDateiName);
                    if (!File.Exists(cache) && Path.GetDirectoryName(gruppe.Key) is { Length: > 0 } darueber)
                        cache = Path.Combine(darueber, CacheDateiName);

                    if (File.Exists(cache))
                    {
                        var gelesen = LiegtWerteDesIndex(cache, richtung);
                        foreach (string pfad in gruppe)
                            if (gelesen.TryGetValue(Path.GetFileName(pfad), out float wert))
                                lock (werte)
                                    werte[pfad] = wert;
                    }

                    fortschritt?.Report((Interlocked.Increment(ref fertig), ordner.Count));
                });

                return werte;
            }, abbruch).ConfigureAwait(false);
        }

        private static float Skalar(float[] a, float[] b)
        {
            if (a.Length != b.Length)
                return 0f;

            float s = 0;
            for (int d = 0; d < a.Length; d++) s += a[d] * b[d];
            return s;
        }

        /// <summary>
        /// Die Textvektoren einer Vorlage für alle <see cref="FarbWoerter"/>, um ihr
        /// gemeinsames Mittel verschoben. Übrig bleibt je Farbe nur, was sie von den
        /// anderen Farben unterscheidet. Einmal je Vorlage berechnet. Nur unter
        /// <see cref="_farbRaumSperre"/> zu rufen, mit geladenem Textmodell.
        /// </summary>
        private float[][] HoleZentrierteFarbTexte(string vorlage)
        {
            if (_farbTexte.TryGetValue(vorlage, out var fertig))
                return fertig;

            var vektoren = FarbWoerter
                .Select(f => _text!.Embed(string.Format(vorlage, f)))
                .ToList();

            int dim = vektoren[0].Length;
            var mittel = new double[dim];
            foreach (var v in vektoren)
                for (int d = 0; d < dim; d++) mittel[d] += v[d];
            for (int d = 0; d < dim; d++) mittel[d] /= vektoren.Count;

            var zentriert = vektoren
                .Select(v =>
                {
                    var z = new float[dim];
                    for (int d = 0; d < dim; d++) z[d] = (float)(v[d] - mittel[d]);
                    return z;
                })
                .ToArray();

            _farbTexte[vorlage] = zentriert;
            return zentriert;
        }

        /// <summary>
        /// Vorlagen für die Farbrichtungen aus den Bildern. „a {0} picture" fehlt mit
        /// Absicht: Die grünsten Bilder sind meist Wald und Wiese, die blauesten Himmel
        /// und Meer — deren Richtung trüge das Motiv mit, und „ohne Farbe" nähme dann
        /// Landschaft heraus. Bei Haar und Kleidung sind die Vergleichsbilder dagegen
        /// durchweg Figuren; was sie unterscheidet, ist die Farbe.
        /// </summary>
        private static readonly string[] BildFarbVorlagen =
        {
            "a person with {0} hair",
            "a person wearing {0} clothes",
        };

        /// <summary>
        /// Unterhalb dieser Bildzahl bleibt es beim Farbraum aus dem Text: Bei
        /// <see cref="BildFarbAnteil"/> fielen sonst auf jede Farbe nur eine Handvoll
        /// Bilder, und deren Mittel wäre eher ein Zufallsbild als eine Farbe.
        /// </summary>
        private const int BildFarbenMindestzahl = 60;

        /// <summary>Welcher Anteil der Bilder je Farbe gemittelt wird (5 %, mindestens 5, höchstens 200).</summary>
        private const double BildFarbAnteil = 0.05;

        /// <summary>
        /// Höchstens so viele Farbrichtungen aus den Bildern. Jede weitere drückt gleiche
        /// Haar- und Kleiderfarbe, nimmt aber auch Motiv mit (weniger Treffer mit Person) —
        /// Farbe und Motiv lassen sich in CLIP nicht sauber trennen, 8 ist der Mittelweg.
        /// </summary>
        private const int BildFarbHöchstzahl = 8;

        /// <summary>
        /// Ergänzt den Farbraum aus dem Text um Farbrichtungen, die aus den Bildern
        /// der Suche selbst stammen.
        ///
        /// <b>Warum:</b> Die Textrichtungen liegen im selben CLIP-Raum wie die
        /// Bildvektoren, aber versetzt. Mit ihnen allein bliebe der Unterschied zu
        /// „Schema-ähnlich" bei Bildern gering. Richtungen aus den Bildern treffen das,
        /// worin sich die Bilder tatsächlich farblich unterscheiden.
        ///
        /// <b>Wie, je Vorlage:</b>
        /// 1. Jede Farbe wertet jedes Bild mit ihrem zentrierten Textvektor: Wie viel
        ///    mehr spricht das Bild für „rote Haare" als für Haare im Durchschnitt?
        /// 2. Die am höchsten gewerteten Bilder je Farbe werden gemittelt.
        /// 3. Jedes Farbmittel minus das Mittel aller Farbmittel ist eine Farbrichtung
        ///    im Bildraum — der Vergleich läuft also Figur gegen Figur, nicht Figur
        ///    gegen Landschaft.
        /// 4. Aus den Richtungen beider Vorlagen werden gierig die kräftigsten gewählt,
        ///    höchstens <see cref="BildFarbHöchstzahl"/>: jeweils die, die nach Abzug
        ///    alles schon Erfassten am längsten bleibt.
        ///
        /// Gilt nur für diese eine Suche, weil es von den durchsuchten Ordnern abhängt.
        /// Am Index ändert sich nichts.
        /// </summary>
        private float[][] ErweitereUmBildFarben(
            float[][] textRaum, IReadOnlyList<float[]> bilder, CancellationToken abbruch)
        {
            if (bilder.Count < BildFarbenMindestzahl)
                return textRaum;

            int dim = textRaum.Length > 0 ? textRaum[0].Length : bilder[0].Length;
            int k = Math.Clamp((int)(bilder.Count * BildFarbAnteil), 5, 200);

            var kandidaten = new List<double[]>();
            var wertung = new float[bilder.Count];
            var reihenfolge = new int[bilder.Count];

            foreach (string vorlage in BildFarbVorlagen)
            {
                float[][] farbTexte;
                lock (_farbRaumSperre)
                {
                    farbTexte = HoleZentrierteFarbTexte(vorlage);
                }

                // Schritt 1 und 2: je Farbe das Mittel ihrer deutlichsten Bilder.
                var farbMittel = new List<double[]>(farbTexte.Length);
                foreach (var farbe in farbTexte)
                {
                    abbruch.ThrowIfCancellationRequested();

                    for (int i = 0; i < bilder.Count; i++)
                    {
                        var b = bilder[i];
                        float s = 0;
                        if (b.Length == dim)
                            for (int d = 0; d < dim; d++) s += b[d] * farbe[d];
                        wertung[i] = s;
                        reihenfolge[i] = i;
                    }

                    Array.Sort(wertung, reihenfolge);   // aufsteigend → die besten stehen hinten

                    var mittel = new double[dim];
                    int gezaehlt = 0;
                    for (int j = bilder.Count - 1; j >= 0 && gezaehlt < k; j--)
                    {
                        var b = bilder[reihenfolge[j]];
                        if (b.Length != dim) continue;
                        for (int d = 0; d < dim; d++) mittel[d] += b[d];
                        gezaehlt++;
                    }

                    if (gezaehlt == 0) continue;
                    for (int d = 0; d < dim; d++) mittel[d] /= gezaehlt;
                    farbMittel.Add(mittel);
                }

                if (farbMittel.Count < 2) continue;

                // Schritt 3: gegen das Mittel aller Farben dieser Vorlage.
                var gesamt = new double[dim];
                foreach (var m in farbMittel)
                    for (int d = 0; d < dim; d++) gesamt[d] += m[d];
                for (int d = 0; d < dim; d++) gesamt[d] /= farbMittel.Count;

                foreach (var m in farbMittel)
                {
                    var richtung = new double[dim];
                    for (int d = 0; d < dim; d++) richtung[d] = m[d] - gesamt[d];
                    kandidaten.Add(richtung);
                }
            }

            // Schritt 4: gierig die kräftigsten Richtungen nehmen — jeweils die, die nach
            // Abzug alles schon Erfassten (Text und bereits gewählte) am längsten bleibt.
            // Haar und Kleidung konkurrieren dabei, keine Vorlage hat Vorrang.
            var basis = new List<float[]>(textRaum);
            for (int runde = 0; runde < BildFarbHöchstzahl; runde++)
            {
                abbruch.ThrowIfCancellationRequested();

                double[]? beste = null;
                double besteLaenge = 0;

                foreach (var kandidat in kandidaten)
                {
                    var rest = (double[])kandidat.Clone();
                    foreach (var u in basis)
                    {
                        double s = 0;
                        for (int d = 0; d < dim; d++) s += rest[d] * u[d];
                        for (int d = 0; d < dim; d++) rest[d] -= s * u[d];
                    }

                    double laenge = Math.Sqrt(rest.Sum(x => x * x));
                    if (laenge > besteLaenge)
                    {
                        besteLaenge = laenge;
                        beste = rest;
                    }
                }

                if (beste is null || besteLaenge < 1e-9)
                    break;

                var einheit = new float[dim];
                for (int d = 0; d < dim; d++) einheit[d] = (float)(beste[d] / besteLaenge);
                basis.Add(einheit);
            }

            System.Diagnostics.Debug.WriteLine($"[Form] Farbraum: {textRaum.Length} aus Text + {basis.Count - textRaum.Length} aus {bilder.Count} Bildern (je Farbe {k})");
            return basis.ToArray();
        }

        /// <summary>
        /// Rechnet den Farbraum aus einem Bildvektor heraus und normiert neu. Liefert
        /// eine neue Kopie — der Vektor im Index darf nicht verändert werden.
        /// </summary>
        private static float[] OhneFarbe(float[] roh, float[][] farbRaum)
        {
            int dim = roh.Length;
            var v = new double[dim];
            for (int d = 0; d < dim; d++) v[d] = roh[d];

            foreach (var u in farbRaum)
            {
                if (u.Length != dim) continue;
                double s = 0;
                for (int d = 0; d < dim; d++) s += v[d] * u[d];
                for (int d = 0; d < dim; d++) v[d] -= s * u[d];
            }

            double norm = 0;
            for (int d = 0; d < dim; d++) norm += v[d] * v[d];
            norm = Math.Sqrt(norm);

            var ergebnis = new float[dim];
            if (norm > 1e-9)
                for (int d = 0; d < dim; d++) ergebnis[d] = (float)(v[d] / norm);

            return ergebnis;
        }

        /// <summary>
        /// Schwelle, ab der zwei Bilder als Dublette (praktisch identisch) gelten.
        /// Echte Duplikate/Neuspeicherungen liegen bei ≈ 0,98–1,00; bloße Varianten
        /// deutlich darunter (≈ 0,85–0,90) und fallen so bewusst nicht mit hinein.
        /// </summary>
        private const float DublettenSchwelle = 0.98f;

        /// <summary>
        /// Findet Dubletten-Gruppen im Ordner: Bilder, deren CLIP-Embeddings sich
        /// mit ≥ <see cref="DublettenSchwelle"/> ähneln, werden per Union-Find zu
        /// Gruppen zusammengefasst (A≈B, B≈C ⇒ eine Gruppe). Nur Gruppen ab zwei
        /// Bildern kommen zurück, größte zuerst; je Bild die Ähnlichkeit zum ersten
        /// Bild der Gruppe (Repräsentant), dieses selbst mit 1,0.
        /// Meldet Fortschritt + geschätzte Restzeit und ist abbrechbar.
        /// </summary>
        public async Task<IReadOnlyList<IReadOnlyList<(string Path, float Score)>>> FindeDublettenAsync(
            string ordner,
            IProgress<(int Prozent, int RestSekunden)>? fortschritt = null,
            CancellationToken abbruch = default)
        {
            if (!await StelleSicherGeladenAsync().ConfigureAwait(false))
                return Array.Empty<IReadOnlyList<(string, float)>>();
            if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner))
                return Array.Empty<IReadOnlyList<(string, float)>>();

            return await Task.Run<IReadOnlyList<IReadOnlyList<(string Path, float Score)>>>(() =>
            {
                var index = new ImageIndex(_cnn!);
                index.Load(Path.Combine(ordner, CacheDateiName), nurAusDiesemOrdner: true);
                if (index.Count == 0) return Array.Empty<IReadOnlyList<(string, float)>>();

                abbruch.ThrowIfCancellationRequested();

                // Nur Einträge mit gültigem Descriptor.
                var eintraege = index.Entries.Where(e => e.Descriptor.Length > 0).ToList();
                int n = eintraege.Count;
                if (n < 2) return Array.Empty<IReadOnlyList<(string, float)>>();

                // Union-Find über den „quasi-identisch"-Graphen.
                var parent = new int[n];
                for (int i = 0; i < n; i++) parent[i] = i;
                int Find(int x) { while (parent[x] != x) { parent[x] = parent[parent[x]]; x = parent[x]; } return x; }
                void Union(int a, int b) { int ra = Find(a), rb = Find(b); if (ra != rb) parent[ra] = rb; }

                long gesamtVergleiche = (long)n * (n - 1) / 2;
                long vergleiche = 0, letzteMeldung = 0;
                var uhr = System.Diagnostics.Stopwatch.StartNew();

                for (int i = 0; i < n; i++)
                {
                    abbruch.ThrowIfCancellationRequested();
                    for (int j = i + 1; j < n; j++)
                    {
                        float sim = _cnn!.Similarity(eintraege[i].Descriptor, eintraege[j].Descriptor);
                        vergleiche++;
                        if (sim >= DublettenSchwelle) Union(i, j);

                        // ~alle 5000 Vergleiche Fortschritt + Restzeit hochrechnen.
                        if (fortschritt != null && vergleiche - letzteMeldung >= 5000)
                        {
                            letzteMeldung = vergleiche;
                            int prozent = (int)(100.0 * vergleiche / gesamtVergleiche);
                            if (prozent > 99) prozent = 99;   // 100 erst wenn fertig
                            double proSek = vergleiche / Math.Max(uhr.Elapsed.TotalSeconds, 0.001);
                            int restSek = (int)Math.Ceiling((gesamtVergleiche - vergleiche) / Math.Max(proSek, 1));
                            fortschritt.Report((prozent, restSek));
                        }
                    }
                }

                // Gruppen einsammeln (Wurzel → Mitglieder-Indizes).
                var gruppenMap = new Dictionary<int, List<int>>();
                for (int i = 0; i < n; i++)
                {
                    int r = Find(i);
                    if (!gruppenMap.TryGetValue(r, out var mitglieder)) { mitglieder = new(); gruppenMap[r] = mitglieder; }
                    mitglieder.Add(i);
                }

                var gruppen = new List<IReadOnlyList<(string Path, float Score)>>();
                foreach (var mitglieder in gruppenMap.Values)
                {
                    if (mitglieder.Count < 2) continue;   // Singletons sind keine Dubletten
                    var repr = eintraege[mitglieder[0]];
                    var eintraegeGruppe = mitglieder
                        .Select(idx => (Path: eintraege[idx].Path,
                                        Score: idx == mitglieder[0]
                                            ? 1f
                                            : _cnn!.Similarity(repr.Descriptor, eintraege[idx].Descriptor)))
                        .OrderByDescending(t => t.Score)
                        .ToList();
                    gruppen.Add(eintraegeGruppe);
                }

                // Größte Gruppen zuerst.
                gruppen.Sort((a, b) => b.Count.CompareTo(a.Count));
                fortschritt?.Report((100, 0));
                return gruppen;
            }, abbruch).ConfigureAwait(false);
        }

        /// <summary>
        /// Indexiert nur die Bilder direkt im angegebenen Ordner (nicht rekursiv),
        /// berechnet die CLIP-Embeddings und speichert die JSON-Cache-Datei im
        /// selben Ordner. Meldet den Fortschritt (fertig/gesamt/Datei).
        /// Rückgabe: Anzahl der Bilder im Index (0, falls Modelle fehlen).
        /// </summary>
        /// <param name="masse">Zählt die Grösse der geladenen Bilder mit, für den Verlauf.</param>
        public async Task<int> IndexiereOrdnerAsync(
            string ordner,
            IProgress<(int done, int total, string file)>? progress = null,
            CancellationToken cancel = default,
            BildmassSammler? masse = null)
        {
            LetzteVerarbeiteteBilder = 0;
            LetzteUebersprungene = 0;

            if (!await StelleSicherGeladenAsync().ConfigureAwait(false)) return 0;
            if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner)) return 0;

            return await Task.Run(() =>
            {
                // Messung: Wie viel Zeit geht ins Laden von der Platte, wie viel ins
                // Rechnen? Der Ladevorgang läuft ohnehin über diese Rückruffunktion,
                // deshalb genügt es, sie zu umschliessen – ImageIndex im Grundprojekt
                // bleibt dafür unangetastet.
                var gesamtUhr = System.Diagnostics.Stopwatch.StartNew();
                long ladeTicks = 0;
                int verarbeitet = 0;

                // Mehrere Bilder gleichzeitig. Der grösste Posten ist die Beschreibung
                // durch das neuronale Netz, und die skaliert über die Kerne – auf einem
                // 4-Kerner gemessen fast der doppelte Durchsatz, auf einer Maschine mit
                // 16 Kernen entsprechend mehr.
                //
                // Die Voreinstellungen von ONNX Runtime bleiben dabei unangetastet: Die
                // Messung hat gezeigt, dass ein Begrenzen der Threads je Einzelinferenz
                // das Ergebnis durchweg verschlechtert.
                int grad = Math.Max(1, Environment.ProcessorCount);

                var index = new ImageIndex(_cnn!, tagger: _zeroShot, conceptTagger: _tagger);
                string cache = Path.Combine(ordner, CacheDateiName);
                index.Load(cache, nurAusDiesemOrdner: true);

                // Direkt nach dem Laden ablesen: Ein Indexlauf ändert diese Werte nicht mehr.
                LetzteFremdeEintraege = index.FremdeEintraege;
                LetzteUebernommeneEintraege = index.UebernommeneEintraege;

                index.IndexFolder(ordner, p =>
                {
                    long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                    try
                    {
                        var bild = WpfImaging.LoadRgbNacheinander(p, 512, cancel, out var mass);

                        // Hier und nicht nach dem Netz: ImageIndex meldet den Fortschritt
                        // beim Beginn eines Bildes, Tempo und Grösse gehören so zusammen.
                        masse?.Melde(mass);

                        // Noch einmal vor dem Netz, das gleich danach rechnet: Dessen
                        // Hilfsfäden nähmen einem angesehenen Bild sonst die Kerne weg.
                        KlickVorfahrt.Warte(cancel);
                        return bild;
                    }
                    finally
                    {
                        // Interlocked statt Stopwatch: Der Lader läuft jetzt auf mehreren
                        // Fäden, eine gemeinsame Stoppuhr wäre dabei nicht verlässlich.
                        System.Threading.Interlocked.Add(
                            ref ladeTicks, System.Diagnostics.Stopwatch.GetTimestamp() - t0);
                        System.Threading.Interlocked.Increment(ref verarbeitet);
                    }
                }, recursive: false, progress: progress, cancel: cancel, maxParallel: grad);

                LetzteUebersprungene = index.Uebersprungene;
                index.Save(cache);

                gesamtUhr.Stop();
                LetzteIndexDauer = gesamtUhr.Elapsed;
                LetzteLadeDauer = TimeSpan.FromSeconds(
                    (double)ladeTicks / System.Diagnostics.Stopwatch.Frequency);
                LetzteVerarbeiteteBilder = verarbeitet;
                LetzteParallelitaet = grad;
                LetzteAufgeraeumteEintraege = index.EntfernteEintraege;
                LetzteUnlesbare = index.Unlesbare;

                return index.Count;
            }, cancel).ConfigureAwait(false);
        }

        #region Messwerte des letzten Indexlaufs

        /// <summary>
        /// Gesamtdauer des letzten Indexlaufs. Nur zur Beurteilung, wo die Zeit hingeht —
        /// die Werte steuern nichts.
        /// </summary>
        public TimeSpan LetzteIndexDauer { get; private set; }

        /// <summary>
        /// Im Laden und Dekodieren der Bilddateien verbracht — <b>aufsummiert über alle
        /// Fäden</b>. Läuft mehr als ein Bild gleichzeitig, kann dieser Wert grösser sein
        /// als <see cref="LetzteIndexDauer"/>; er ist dann keine Wanduhrzeit mehr.
        /// </summary>
        public TimeSpan LetzteLadeDauer { get; private set; }

        /// <summary>Wie viele Bilder beim letzten Lauf gleichzeitig verarbeitet wurden.</summary>
        public int LetzteParallelitaet { get; private set; }

        /// <summary>
        /// Beim letzten Lauf ausgeräumte Karteileichen — Einträge zu Dateien, die
        /// gelöscht oder weggeschoben wurden. Steuert nichts, wird nur gemeldet.
        /// </summary>
        public int LetzteAufgeraeumteEintraege { get; private set; }

        /// <summary>
        /// Beim letzten Lauf verworfene Fremdeinträge — Einträge, die zu einem anderen
        /// Ordner gehören. So etwas steckt in einer mitkopierten Indexdatei; ohne das
        /// Aussortieren stünde jedes Bild zweimal im Index (alter und neuer Pfad) und
        /// erschiene in jeder Suche doppelt.
        /// </summary>
        public int LetzteFremdeEintraege { get; private set; }

        /// <summary>
        /// Beim letzten Lauf auf diesen Ordner umgeschriebene Fremdeinträge — das Bild lag
        /// hier mit gleichem Namen, gleicher Grösse und Zeit (kopierter Ordner, anderer
        /// Laufwerksbuchstabe). Sie mussten nicht neu berechnet werden.
        /// </summary>
        public int LetzteUebernommeneEintraege { get; private set; }

        /// <summary>
        /// Dateien des Ordners, die sich nicht als Bild laden lassen (leer, abgebrochener
        /// Download). Sie werden übersprungen, bis sie sich ändern.
        /// </summary>
        public int LetzteUnlesbare { get; private set; }

        /// <summary>
        /// Beim letzten Lauf übergangene Bilder, die noch im Index fehlen, siehe
        /// <see cref="ImageIndex.Uebersprungene"/>.
        /// </summary>
        public int LetzteUebersprungene { get; private set; }

        /// <summary>
        /// Tatsächlich neu verarbeitete Bilder. Unveränderte Dateien überspringt der
        /// Index; ohne diese Zahl wären die Zeiten nicht einzuordnen.
        /// </summary>
        public int LetzteVerarbeiteteBilder { get; private set; }

        #endregion

        /// <summary>
        /// Liest den Index eines Ordners und liefert die Filter-Optionen:
        /// Kategorie → sortierte Werteliste. Concepts kommen als Pseudo-Kategorie "Erkannt".
        /// </summary>
        public Dictionary<string, IReadOnlyList<string>> LadeFilterOptionen(string ordner)
        {
            string cache = Path.Combine(ordner, CacheDateiName);
            if (!File.Exists(cache)) return new();

            var index = new ImageIndex(_cnn ?? new CnnDescriptor());
            index.Load(cache, nurAusDiesemOrdner: true);
            var opts = new Dictionary<string, IReadOnlyList<string>>(index.TagOptions());
            var concepts = index.ConceptOptions();
            if (concepts.Count > 0) opts["Erkannt"] = concepts;
            return opts;
        }

        private static IEnumerable<TagCategory> BuildCategories() => new[]
        {
            new TagCategory { Name = "Ort", Labels = new()
                { ["innen"] = "a photo taken indoors", ["außen"] = "a photo taken outdoors" } },
            new TagCategory { Name = "Haarfarbe", Labels = new()
                { ["schwarz"] = "a person with black hair", ["blond"] = "a person with blonde hair",
                  ["braun"] = "a person with brown hair", ["rot"] = "a person with red hair" } },
            new TagCategory { Name = "Personen", Labels = new()
                { ["keine"] = "a photo with no people", ["eine"] = "a photo of a single person", ["mehrere"] = "a photo of a group of people" } },
            new TagCategory { Name = "Ausschnitt", Labels = new()
                { ["Nahaufnahme"] = "a close-up portrait of a face", ["Ganzkörper"] = "a full body shot of a person" } },
        };

        /// <summary>Sucht eine Modelldatei in „models" bzw. „BildKonturBerechnen/models" aufwärts.</summary>
        internal static string? FindeModell(string dateiName)
        {
            string? env = Environment.GetEnvironmentVariable("CLIP_ONNX");
            if (!string.IsNullOrEmpty(env) && File.Exists(env) &&
                string.Equals(Path.GetFileName(env), dateiName, StringComparison.OrdinalIgnoreCase))
                return env;

            foreach (string root in new[] { AppContext.BaseDirectory, Directory.GetCurrentDirectory() })
            {
                var dir = new DirectoryInfo(root);
                for (int i = 0; i < 8 && dir is not null; i++, dir = dir.Parent)
                {
                    string a = Path.Combine(dir.FullName, "models", dateiName);
                    if (File.Exists(a)) return a;
                    string b = Path.Combine(dir.FullName, "BildKonturBerechnen", "models", dateiName);
                    if (File.Exists(b)) return b;
                }
            }
            return null;
        }

        private static (string model, string vocab, string merges)? FindeTextDateien()
        {
            string? m = FindeModell("clip-text.onnx");
            string? v = FindeModell("clip-vocab.json");
            string? g = FindeModell("clip-merges.txt");
            return (m is not null && v is not null && g is not null) ? (m, v, g) : null;
        }

        public void Dispose()
        {
            _cnn?.Dispose();
            _text?.Dispose();
        }

        /// <summary>Wortliste für die offene Bildbeschreibung (aus BildKonturBerechnen übernommen).</summary>
        private static readonly string[] Concepts =
        {
            "flower", "tree", "forest", "mountain", "beach", "ocean", "lake", "river", "sky",
            "clouds", "sunset", "sunrise", "night", "snow", "rain", "water", "fire", "grass",
            "garden", "field", "waterfall", "island", "desert", "cave", "rainbow", "star", "moon",
            "city", "street", "building", "house", "room", "bedroom", "kitchen", "castle", "temple",
            "church", "school", "library", "office", "bridge", "train", "spaceship", "battlefield",
            "person", "girl", "boy", "man", "woman", "child", "baby", "group", "crowd", "couple",
            "face", "portrait", "soldier", "knight", "warrior", "king", "queen", "angel", "demon",
            "robot", "ninja", "samurai", "witch", "monster",
            "animal", "dog", "cat", "bird", "horse", "fish", "dragon", "wolf", "fox", "rabbit",
            "tiger", "lion", "bear", "butterfly", "snake", "owl",
            "car", "boat", "ship", "airplane", "sword", "gun", "knife", "shield", "book", "food",
            "cake", "coffee", "guitar", "piano", "camera", "umbrella", "phone", "clock", "mirror",
            "candle", "flag", "key", "treasure", "magic", "throne",
            "dress", "shirt", "uniform", "armor", "bikini", "swimsuit", "kimono", "hat", "glasses",
            "mask", "crown", "cape", "gloves", "boots",
            "red", "blue", "green", "yellow", "black", "white", "brown", "blonde", "gray", "pink",
            "purple", "orange",
            "close-up", "full body", "silhouette", "reflection", "landscape", "colorful",
            "fighting", "running", "flying", "sitting", "standing", "smiling", "sleeping",
            "swimming", "dancing",
            "fog", "mist", "storm", "lightning", "volcano", "jungle", "swamp", "meadow", "cliff",
            "valley", "hill", "canyon", "glacier", "cherry blossom", "autumn leaves", "starry sky",
            "moonlight", "aurora", "space", "planet", "galaxy", "underwater", "coral reef", "sand",
            "rock", "path", "road", "flower field",
            "bathroom", "living room", "classroom", "hallway", "balcony", "rooftop", "staircase",
            "tower", "lighthouse", "windmill", "ruins", "shrine", "cathedral", "market", "shop",
            "cafe", "restaurant", "bar", "hospital", "station", "airport", "harbor", "factory",
            "laboratory", "dungeon", "arena", "stage", "playground", "tent", "campfire", "hot spring",
            "pool", "aquarium", "museum",
            "teenager", "elderly", "twins", "family", "student", "teacher", "nurse", "doctor", "chef",
            "police officer", "firefighter", "pilot", "sailor", "maid", "butler", "priest", "nun",
            "monk", "wizard", "mage", "hunter", "assassin", "thief", "pirate", "cowboy", "vampire",
            "ghost", "zombie", "skeleton", "mermaid", "fairy", "elf", "orc", "giant", "alien",
            "cyborg", "mecha", "superhero", "villain", "goddess", "prince", "princess",
            "eyes", "tears", "blush", "wings", "horns", "tail", "cat ears", "fangs", "halo", "tattoo",
            "scar", "muscles", "long hair", "short hair", "ponytail", "twintails", "braid", "beard",
            "freckles",
            "jacket", "coat", "sweater", "hoodie", "skirt", "shorts", "pants", "jeans", "stockings",
            "scarf", "tie", "belt", "backpack", "necklace", "earrings", "ring", "sunglasses",
            "headphones", "veil", "apron", "robe", "suit", "wedding dress", "school uniform",
            "military uniform", "cloak", "high heels", "helmet", "tiara", "cap",
            "laptop", "computer", "television", "microphone", "pen", "paintbrush", "notebook",
            "newspaper", "map", "compass", "telescope", "hourglass", "lantern", "torch", "chandelier",
            "fireplace", "ladder", "rope", "chain", "cage", "barrel", "box", "basket", "vase",
            "bottle", "cup", "glass", "plate", "bowl", "teapot", "chair", "table", "desk", "bed",
            "sofa", "shelf", "painting", "poster", "banner", "sign", "statue", "fountain", "bench",
            "window", "door", "wall", "fence", "stairs", "balloon", "kite", "teddy bear", "doll",
            "bicycle", "motorcycle", "bus", "truck", "tank", "helicopter", "rocket", "submarine",
            "sailboat", "carriage", "tram", "ufo",
            "bow", "arrow", "spear", "axe", "dagger", "hammer", "staff", "wand", "cannon", "rifle",
            "pistol", "katana", "scythe", "whip", "magic circle", "portal", "crystal", "orb", "scroll",
            "potion", "treasure chest", "gold", "coins", "gem",
            "dolphin", "whale", "shark", "octopus", "jellyfish", "crab", "turtle", "frog", "lizard",
            "dinosaur", "elephant", "giraffe", "zebra", "monkey", "panda", "penguin", "eagle", "crow",
            "dove", "parrot", "peacock", "swan", "duck", "chicken", "cow", "pig", "sheep", "deer",
            "squirrel", "bat", "spider", "bee", "dragonfly", "unicorn", "phoenix",
            "fruit", "apple", "strawberry", "grapes", "watermelon", "cherry", "lemon", "vegetable",
            "tomato", "pumpkin", "mushroom", "corn", "bread", "sandwich", "burger", "pizza", "pasta",
            "noodles", "ramen", "sushi", "rice", "soup", "salad", "cookie", "donut", "ice cream",
            "chocolate", "candy", "pancake", "egg", "tea", "milk", "juice", "wine", "beer", "cocktail",
            "rose", "tulip", "sunflower", "lotus", "lily", "daisy", "cactus", "bamboo", "palm tree",
            "pine tree", "maple leaf", "lavender", "ivy",
            "cute", "cool", "elegant", "scary", "dark", "bright", "pastel", "neon", "glowing",
            "sparkles", "magical", "futuristic", "cyberpunk", "steampunk", "medieval", "ancient",
            "modern", "vintage", "gothic", "fantasy", "sci-fi", "horror", "dreamy", "cozy",
            "wide shot", "aerial view", "from behind", "from below", "side profile", "shadow",
            "blurry background", "bokeh", "symmetry", "black and white", "sepia", "panorama", "macro",
            "group photo", "selfie",
            "happy", "sad", "angry", "crying", "laughing", "surprised", "scared", "shy", "serious",
            "confused", "sleepy", "excited", "embarrassed", "determined", "calm",
        };
    }
}
