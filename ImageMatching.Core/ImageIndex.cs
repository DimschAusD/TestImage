using System.Collections.Concurrent;
using System.Text.Json;

namespace ImageMatching.Core;

/// <summary>Ein gespeicherter Fingerabdruck samt Datei-Metadaten (für den Cache).</summary>
public sealed class IndexEntry
{
    public string Path { get; set; } = "";
    public long FileSize { get; set; }
    public long LastWriteTicks { get; set; }
    public float[] Descriptor { get; set; } = Array.Empty<float>();

    /// <summary>Perceptual Hash (dHash) für schnelle Dubletten-Erkennung.</summary>
    public ulong Hash { get; set; }

    /// <summary>Automatisch vergebene Schlagworte (Kategorie → Wert), sofern getaggt.</summary>
    public Dictionary<string, string> Tags { get; set; } = new();

    /// <summary>Offen erkannte Begriffe (open vocabulary), sofern beschrieben.</summary>
    public List<string> Concepts { get; set; } = new();
}

/// <summary>Ein Suchtreffer: Pfad und Ähnlichkeit zum Query-Bild.</summary>
public sealed class SearchResult
{
    public string Path { get; init; } = "";

    /// <summary>Ähnlichkeit 0..1.</summary>
    public float Similarity { get; init; }

    /// <summary>Ähnlichkeit in Prozent (0..100).</summary>
    public float Percent => Similarity * 100f;

    /// <summary>Schlagworte des Treffers (Kategorie → Wert), sofern vorhanden.</summary>
    public IReadOnlyDictionary<string, string> Tags { get; init; } = new Dictionary<string, string>();

    /// <summary>Offen erkannte Begriffe des Treffers.</summary>
    public IReadOnlyList<string> Concepts { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Verwaltet die Fingerabdrücke vieler Bilder, speichert sie in einer Cache-
/// Datei und liefert zu einem Query-Bild die ähnlichsten Treffer.
///
/// Das verwendete Verfahren (Kontur oder CLIP) steckt hinter dem austauschbaren
/// <see cref="IImageDescriptor"/>; Index und Abfrage bleiben davon unberührt.
/// Das Laden der Bilddaten wird als Delegat übergeben (<c>Func&lt;string,RgbImage&gt;</c>),
/// damit die Bibliothek unabhängig von einem konkreten Bild-Framework bleibt.
/// </summary>
public sealed class ImageIndex
{
    private readonly Dictionary<string, IndexEntry> _entries =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Dateien, die sich nicht als Bild laden liessen (leer, abgebrochener Download, Text
    /// statt Bild), mit Grösse und Änderungszeit zum Zeitpunkt des Scheiterns. Sie werden
    /// übersprungen, bis sich eines von beiden ändert. Schlüssel ist der volle Pfad, unter
    /// <see cref="_eintragSperre"/> zu benutzen.
    /// </summary>
    private readonly Dictionary<string, (long Groesse, long Ticks)> _unlesbar =
        new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Wie viele Dateien des Ordners als unlesbar gemerkt sind.</summary>
    public int Unlesbare
    {
        get
        {
            lock (_eintragSperre)
                return _unlesbar.Count;
        }
    }

    private readonly IImageDescriptor _descriptor;
    private readonly IImageTagger? _tagger;
    private readonly IConceptTagger? _conceptTagger;

    /// <summary>Cache-Format-Version. Erhöhen, wenn sich das Format/die Pipeline ändert – alte Caches werden dann verworfen.</summary>
    private const int CacheVersion = 2;

    /// <summary>
    /// Was indexiert wird. Muss jede Endung enthalten, die die Anwendung als Bild lädt:
    /// Eine fehlende Endung fällt nicht auf, das Bild bleibt nur für jede Indexsuche unsichtbar.
    /// </summary>
    private static readonly string[] Extensions =
        { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".tif", ".tiff", ".webp" };

    /// <summary>
    /// True, wenn <see cref="IndexFolder"/> diese Datei aufnimmt. Für Aufrufer, die vorab
    /// wissen müssen, ob ein Ordner etwas zu indexieren hat — über dieselbe Liste, sonst
    /// meldete ein Abgleich Bilder als fehlend, die der Index nie aufnimmt, oder übersähe
    /// welche, die er aufnimmt.
    /// </summary>
    public static bool IstIndexBild(ReadOnlySpan<char> dateiName)
    {
        ReadOnlySpan<char> endung = Path.GetExtension(dateiName);
        foreach (string e in Extensions)
        {
            if (endung.Equals(e, StringComparison.OrdinalIgnoreCase))
                return true;
        }

        return false;
    }

    /// <summary>
    /// Wie viel ein <see cref="IndexFolder"/>-Lauf (nicht rekursiv) am Cache ändern würde:
    /// Bilder ohne Eintrag, Bilder mit anderer Grösse oder Änderungszeit, und Einträge
    /// dieses Ordners, deren Bild nicht mehr da ist. 0 heisst: Der Index ist vollständig.
    ///
    /// Gelesen werden nur Pfad, Grösse und Zeit — die Merkmalsvektoren überspringt der
    /// Leser, ohne sie anzulegen. Fehlt der Cache, ist er unlesbar oder in alter Fassung,
    /// zählt jedes Bild, denn dann baut <see cref="Load"/> ihn ohnehin neu auf.
    /// </summary>
    /// <param name="bilder">Die Bilder direkt im Ordner des Caches mit Grösse und Änderungszeit (UTC-Ticks).</param>
    public static int ZaehleAbweichungen(string cachePfad, IReadOnlyList<(string Pfad, long Groesse, long Ticks)> bilder)
    {
        CacheKopf? cache;
        string? ordner;
        try
        {
            ordner = Path.GetDirectoryName(Path.GetFullPath(cachePfad));
            using FileStream fs = File.OpenRead(cachePfad);
            cache = JsonSerializer.Deserialize<CacheKopf>(fs);
        }
        catch
        {
            return Math.Max(1, bilder.Count);
        }

        if (cache is null || cache.Version != CacheVersion)
            return Math.Max(1, bilder.Count);

        // Nur Einträge genau dieses Ordners; Unterordner indexiert ein Lauf hier nicht.
        var eintraege = new Dictionary<string, EintragKopf>(StringComparer.OrdinalIgnoreCase);
        List<EintragKopf>? fremde = null;
        foreach (EintragKopf e in cache.Entries)
        {
            if (string.Equals(Path.GetDirectoryName(e.Path), ordner, StringComparison.OrdinalIgnoreCase))
                eintraege[e.Path] = e;
            else
                (fremde ??= new()).Add(e);
        }

        // Fremde Einträge zählen, wenn Load sie übernehmen würde: gleicher Name, gleiche
        // Grösse, gleiche Zeit — siehe UebernimmFremde. Die übrigen verwirft Load, sie
        // zählen auch hier nicht.
        if (fremde is not null)
        {
            var nachName = new Dictionary<string, (string Pfad, long Groesse, long Ticks)>(StringComparer.OrdinalIgnoreCase);
            foreach (var b in bilder)
                nachName[Path.GetFileName(b.Pfad)] = b;

            foreach (EintragKopf e in fremde)
            {
                if (nachName.TryGetValue(Path.GetFileName(e.Path), out var b)
                    && b.Groesse == e.FileSize
                    && b.Ticks == e.LastWriteTicks)
                {
                    eintraege.TryAdd(b.Pfad, e);
                }
            }
        }

        // Unlesbare zählen nicht, solange sie unverändert sind — sonst gälte ein Ordner
        // mit einem kaputten Download nie als fertig.
        var unlesbar = new Dictionary<string, UnlesbarEintrag>(StringComparer.OrdinalIgnoreCase);
        foreach (UnlesbarEintrag u in cache.Unlesbar ?? new())
        {
            if (ordner is not null && !string.IsNullOrEmpty(u.Datei))
                unlesbar[Path.Combine(ordner, u.Datei)] = u;
        }

        int abweichend = 0;
        foreach (var b in bilder)
        {
            if (eintraege.Remove(b.Pfad, out EintragKopf? e)
                && e.FileSize == b.Groesse
                && e.LastWriteTicks == b.Ticks)
            {
                continue;
            }

            if (unlesbar.Remove(b.Pfad, out UnlesbarEintrag? u)
                && u.FileSize == b.Groesse
                && u.LastWriteTicks == b.Ticks)
            {
                continue;
            }

            abweichend++;
        }

        // Was übrig ist, hat kein Bild mehr: gelöscht, verschoben oder umbenannt.
        return abweichend + eintraege.Count + unlesbar.Count;
    }

    /// <param name="descriptor">Das Fingerabdruck-Verfahren (Kontur oder CLIP).</param>
    /// <param name="tagger">Optional: vergibt beim Indexieren Schlagworte (nur mit CLIP sinnvoll).</param>
    /// <param name="conceptTagger">Optional: offene Bildbeschreibung (nur mit CLIP sinnvoll).</param>
    public ImageIndex(IImageDescriptor descriptor, IImageTagger? tagger = null, IConceptTagger? conceptTagger = null)
    {
        _descriptor = descriptor;
        _tagger = tagger;
        _conceptTagger = conceptTagger;
    }

    public int Count => _entries.Count;
    public IReadOnlyCollection<IndexEntry> Entries => _entries.Values;

    /// <summary>
    /// Wie viele Karteileichen der letzte <see cref="IndexFolder"/>-Lauf ausgeräumt hat
    /// — Einträge zu Dateien, die es nicht mehr gibt. Nur zur Rückmeldung.
    /// </summary>
    public int EntfernteEintraege { get; private set; }

    /// <summary>
    /// Wie viele Bilder der letzte <see cref="IndexFolder"/>-Lauf übergangen hat, ohne sie
    /// als unlesbar zu merken — etwa weil das Laufwerk mittendrin weg war. Sie fehlen im
    /// Index, ein weiterer Lauf holt sie nach.
    /// </summary>
    public int Uebersprungene { get; private set; }

    /// <summary>
    /// Wie viele Einträge der letzte <see cref="Load"/> verworfen hat, weil sie zu einem
    /// anderen Ordner gehören und ihr Bild hier nicht liegt. Nur zur Rückmeldung;
    /// gefiltert wird ausschliesslich mit <c>nurAusDiesemOrdner</c>.
    /// </summary>
    public int FremdeEintraege { get; private set; }

    /// <summary>
    /// Wie viele fremde Einträge der letzte <see cref="Load"/> auf diesen Ordner
    /// umgeschrieben hat (kopierter Ordner, anderer Laufwerksbuchstabe). Nur zur Rückmeldung.
    /// </summary>
    public int UebernommeneEintraege { get; private set; }

    /// <summary>Schützt <see cref="_entries"/>, wenn mehrere Bilder gleichzeitig laufen.</summary>
    private readonly object _eintragSperre = new();

    /// <summary>
    /// Indexiert alle Bilder eines Ordners. Bereits bekannte und unveränderte
    /// Bilder (gleiche Größe und Änderungszeit) werden übersprungen, sodass ein
    /// erneuter Lauf nur neue/geänderte Dateien berechnet.
    /// </summary>
    /// <param name="maxParallel">
    /// Wie viele Bilder gleichzeitig verarbeitet werden. Vorgabe 1 – also genau das
    /// bisherige Verhalten, damit bestehende Aufrufer unberührt bleiben.
    ///
    /// Höhere Werte lohnen sich deutlich: Der weitaus grösste Posten ist die
    /// Beschreibung durch das neuronale Netz, und die skaliert über die Kerne. Auf
    /// einem 4-Kerner gemessen: 1,96-facher Durchsatz bei 8 gleichzeitig.
    ///
    /// Bedingung ist ein <see cref="IImageDescriptor"/>, dessen
    /// <c>Describe</c> nebenläufig aufgerufen werden darf. Für den CLIP-Beschreiber
    /// trifft das zu (ONNX Runtime erlaubt gleichzeitige Läufe auf einer Sitzung).
    /// Wer sich dessen bei seiner Umsetzung nicht sicher ist, lässt die Vorgabe stehen.
    /// </param>
    public void IndexFolder(
        string folder,
        Func<string, RgbImage> loader,
        bool recursive = true,
        IProgress<(int done, int total, string file)>? progress = null,
        CancellationToken cancel = default,
        int maxParallel = 1)
    {
        SearchOption option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = Directory.EnumerateFiles(folder, "*.*", option)
            .Where(f => Extensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
            .ToList();

        EntfernteEintraege = EntferneVerschwundene();

        int done = 0;
        int uebersprungen = 0;

        void Verarbeite(string file)
        {
            if (cancel.IsCancellationRequested)
                return; // Abbruch: bereits Indexiertes bleibt erhalten (später fortsetzbar)

            int fertig = Interlocked.Increment(ref done);
            progress?.Report((fertig, files.Count, file));

            try
            {
                var info = new FileInfo(file);

                long groesse = info.Length;
                long ticks = info.LastWriteTimeUtc.Ticks;

                lock (_eintragSperre)
                {
                    if (_entries.TryGetValue(file, out IndexEntry? existing)
                        && existing.FileSize == groesse
                        && existing.LastWriteTicks == ticks)
                    {
                        return; // unverändert -> Embedding aus dem Cache behalten
                    }

                    if (_unlesbar.TryGetValue(file, out var u) && u.Groesse == groesse && u.Ticks == ticks)
                        return; // unverändert unlesbar -> nicht jedes Mal neu versuchen
                }

                // Laden und Rechnen bewusst ausserhalb der Sperre: Das ist der
                // langsame Teil, und genau der soll gleichzeitig laufen.
                //
                // Nur ein Scheitern beim Laden macht die Datei unlesbar. Versagt das
                // Beschreiben, liegt es am Netz, nicht am Bild — sonst stünde bei einem
                // Modellfehler der ganze Ordner als unlesbar da.
                RgbImage img;
                try
                {
                    img = loader(file);
                }
                catch (Exception ex) when (UnlesbareDatei.AmInhaltGescheitert(ex, file, groesse, ticks))
                {
                    lock (_eintragSperre)
                        _unlesbar[file] = (groesse, ticks);
                    return;
                }

                var eintrag = new IndexEntry
                {
                    Path = file,
                    FileSize = groesse,
                    LastWriteTicks = ticks,
                    Descriptor = _descriptor.Describe(img),
                    Hash = PerceptualHash.Compute(img.ToGray()) // Dubletten immer über Kontur/Grau
                };

                lock (_eintragSperre)
                {
                    _entries[file] = eintrag;
                    _unlesbar.Remove(file);
                }
            }
            catch (OperationCanceledException)
            {
                // Abbruch während des Ladens: kein Fehler am Bild.
            }
            catch
            {
                // Nicht lesbare Dateien überspringen.
                Interlocked.Increment(ref uebersprungen);
            }
        }

        if (maxParallel <= 1)
        {
            foreach (string file in files)
            {
                if (cancel.IsCancellationRequested)
                    break;

                Verarbeite(file);
            }
        }
        else
        {
            // Der Abbruch wird bewusst nicht an ParallelOptions gegeben: Sonst würde
            // eine Ausnahme fliegen. Stattdessen steigt jeder Durchlauf für sich aus,
            // und das bereits Indexierte bleibt erhalten – wie im Einzelbetrieb.
            //
            // Die Dateien werden einzeln der Reihe nach ausgegeben. Eine Liste zerlegte
            // Parallel.ForEach sonst in weit auseinanderliegende Abschnitte, je Faden
            // einen, und der Lesekopf einer Drehplatte spränge quer durch den Ordner —
            // umso weiter, je mehr Bilder darin liegen.
            Parallel.ForEach(
                Partitioner.Create(files, EnumerablePartitionerOptions.NoBuffering),
                new ParallelOptions { MaxDegreeOfParallelism = maxParallel },
                Verarbeite);
        }

        Uebersprungene = uebersprungen;

        // Tags mit aktuellem Tagger/Schwelle auffrischen – auch für übersprungene,
        // unveränderte Bilder. Nutzt das bereits gespeicherte Embedding, daher
        // ohne erneutes Laden/Einbetten (nur Skalarprodukte, sehr schnell).
        RetagAll();
    }

    /// <summary>
    /// Räumt Einträge aus, deren Datei es nicht mehr gibt — gelöscht, umbenannt oder in
    /// einen anderen Ordner verschoben. Ohne das wüchse der Cache immer weiter und
    /// <see cref="Count"/> nennte eine Zahl, die es so nicht mehr gibt.
    ///
    /// Zwei Vorsichtsmassnahmen:
    /// <list type="bullet">
    /// <item>Geprüft wird gegen die Datei selbst, nicht gegen die eingesammelte
    /// Dateiliste. Ein abgebrochener Lauf räumt deshalb nichts Falsches aus, und
    /// Einträge aus Unterordnern bleiben auch bei einem nicht-rekursiven Lauf stehen.</item>
    /// <item>Liegt der Ordner eines Eintrags gar nicht (mehr) vor — abgezogenes
    /// Wechsellaufwerk, getrennte Netzfreigabe —, bleibt der Eintrag unangetastet.
    /// Sonst löschte ein Lauf ohne verbundenes Laufwerk den halben Index weg.</item>
    /// </list>
    /// </summary>
    /// <returns>Anzahl der entfernten Einträge.</returns>
    private int EntferneVerschwundene()
    {
        var verschwunden = new List<string>();

        lock (_eintragSperre)
        {
            foreach (string pfad in _entries.Keys)
            {
                string? ordner = System.IO.Path.GetDirectoryName(pfad);
                if (string.IsNullOrEmpty(ordner) || !Directory.Exists(ordner))
                    continue;

                if (!File.Exists(pfad))
                    verschwunden.Add(pfad);
            }

            foreach (string pfad in verschwunden)
                _entries.Remove(pfad);

            // Gemerkte unlesbare Dateien nach derselben Regel; sie zählen nicht als
            // entfernte Einträge, es waren nie welche.
            var weg = _unlesbar.Keys
                .Where(p => System.IO.Path.GetDirectoryName(p) is { Length: > 0 } o
                            && Directory.Exists(o)
                            && !File.Exists(p))
                .ToList();
            foreach (string pfad in weg)
                _unlesbar.Remove(pfad);
        }

        return verschwunden.Count;
    }

    /// <summary>
    /// Berechnet die Tags aller Einträge aus ihren gespeicherten Embeddings neu.
    /// Wirkt sofort mit der aktuellen Schwelle des Taggers – ohne Bildzugriff.
    /// Ohne Tagger (z. B. Kontur-Verfahren) passiert nichts.
    /// </summary>
    public void RetagAll()
    {
        if (_tagger is null && _conceptTagger is null) return;
        foreach (IndexEntry e in _entries.Values)
        {
            if (_tagger is not null)
                e.Tags = new Dictionary<string, string>(_tagger.Tag(e.Descriptor));
            if (_conceptTagger is not null)
                e.Concepts = _conceptTagger.Describe(e.Descriptor).ToList();
        }
    }

    /// <summary>Alle vorkommenden erkannten Begriffe (sortiert) – für die Filter-Auswahl.</summary>
    public IReadOnlyList<string> ConceptOptions()
        => _entries.Values
            .SelectMany(e => e.Concepts)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(c => c, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Alle Bilder, deren erkannte Begriffe <paramref name="concept"/> enthalten.</summary>
    public IReadOnlyList<IndexEntry> FilterByConcept(string concept)
        => _entries.Values
            .Where(e => e.Concepts.Contains(concept, StringComparer.OrdinalIgnoreCase))
            .ToList();

    /// <summary>Liefert die ähnlichsten Bilder zu einem Query-Bild, absteigend sortiert.</summary>
    public IReadOnlyList<SearchResult> Query(RgbImage query, int topN = 30, float minSimilarity = 0f)
    {
        float[] qd = _descriptor.Describe(query);
        return _entries.Values
            .Select(e => new SearchResult
            {
                Path = e.Path,
                Similarity = _descriptor.Similarity(qd, e.Descriptor),
                Tags = e.Tags,
                Concepts = e.Concepts
            })
            .Where(r => r.Similarity >= minSimilarity)
            .OrderByDescending(r => r.Similarity)
            .Take(topN)
            .ToList();
    }

    /// <summary>
    /// Gruppiert fast identische Bilder (Duplikate/Serien) anhand ihres
    /// Perceptual Hash. Zwei Bilder gehören zur selben Gruppe, wenn ihre
    /// Hamming-Distanz &lt;= <paramref name="maxDistance"/> ist (0 = exakt gleich,
    /// bis ~5 = praktisch gleich). Nur Gruppen mit mehr als einem Bild werden
    /// zurückgegeben, die größten zuerst.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<IndexEntry>> FindDuplicateGroups(int maxDistance = 5)
    {
        var list = _entries.Values.ToList();
        int n = list.Count;

        // Union-Find: alle ähnlich genug liegenden Bilder verschmelzen.
        var parent = new int[n];
        for (int i = 0; i < n; i++) parent[i] = i;

        int Find(int i)
        {
            while (parent[i] != i) { parent[i] = parent[parent[i]]; i = parent[i]; }
            return i;
        }

        for (int i = 0; i < n; i++)
            for (int j = i + 1; j < n; j++)
                if (PerceptualHash.HammingDistance(list[i].Hash, list[j].Hash) <= maxDistance)
                    parent[Find(i)] = Find(j);

        var groups = new Dictionary<int, List<IndexEntry>>();
        for (int i = 0; i < n; i++)
        {
            int root = Find(i);
            if (!groups.TryGetValue(root, out List<IndexEntry>? g))
                groups[root] = g = new List<IndexEntry>();
            g.Add(list[i]);
        }

        return groups.Values
            .Where(g => g.Count > 1)
            .OrderByDescending(g => g.Count)
            .ToList();
    }

    /// <summary>
    /// Liefert die ähnlichsten Bilder zu einem fertigen Merkmalsvektor
    /// (z. B. einem CLIP-Text-Embedding für die Freitextsuche). Vergleich über
    /// dieselbe Ähnlichkeitsfunktion des aktiven Deskriptors.
    /// </summary>
    public IReadOnlyList<SearchResult> QueryByVector(float[] queryVector, int topN = 40, float minSimilarity = 0f)
    {
        return _entries.Values
            .Select(e => new SearchResult
            {
                Path = e.Path,
                Similarity = _descriptor.Similarity(queryVector, e.Descriptor),
                Tags = e.Tags,
                Concepts = e.Concepts
            })
            .Where(r => r.Similarity >= minSimilarity)
            .OrderByDescending(r => r.Similarity)
            .Take(topN)
            .ToList();
    }

    /// <summary>
    /// Liefert alle vorkommenden Tag-Werte je Kategorie (Kategorie → sortierte
    /// Werteliste) – zum Befüllen der Filter-Auswahl.
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<string>> TagOptions()
    {
        var acc = new Dictionary<string, SortedSet<string>>();
        foreach (IndexEntry e in _entries.Values)
            foreach (KeyValuePair<string, string> kv in e.Tags)
            {
                if (!acc.TryGetValue(kv.Key, out SortedSet<string>? set))
                    acc[kv.Key] = set = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                set.Add(kv.Value);
            }

        return acc.ToDictionary(
            k => k.Key,
            k => (IReadOnlyList<string>)k.Value.ToList());
    }

    /// <summary>Alle Bilder, deren Tag in <paramref name="category"/> gleich <paramref name="value"/> ist.</summary>
    public IReadOnlyList<IndexEntry> FilterByTag(string category, string value)
        => _entries.Values
            .Where(e => e.Tags.TryGetValue(category, out string? v)
                        && string.Equals(v, value, StringComparison.OrdinalIgnoreCase))
            .ToList();

    public void Save(string path)
    {
        // Unlesbare relativ zur Cache-Datei, anders als die Einträge: So gelten sie auch
        // in einem kopierten Ordner oder unter anderem Laufwerksbuchstaben ohne Umweg.
        // Ältere Fassungen kennen das Feld nicht und überlesen es.
        List<UnlesbarEintrag>? unlesbar = null;
        lock (_eintragSperre)
        {
            if (_unlesbar.Count > 0)
            {
                string ordner = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
                unlesbar = _unlesbar
                    .Select(kv => new UnlesbarEintrag
                    {
                        Datei = Path.GetRelativePath(ordner, kv.Key),
                        FileSize = kv.Value.Groesse,
                        LastWriteTicks = kv.Value.Ticks,
                    })
                    .ToList();
            }
        }

        // Erst daneben schreiben, dann tauschen: Verschwindet das Laufwerk mitten im
        // Schreiben, bleibt der alte Index heil statt halb überschrieben.
        string neu = path + ".neu";
        try
        {
            using (FileStream fs = File.Create(neu))
                JsonSerializer.Serialize(fs, new CacheFile { Version = CacheVersion, Entries = _entries.Values.ToList(), Unlesbar = unlesbar });
            File.Move(neu, path, overwrite: true);
        }
        catch
        {
            try { File.Delete(neu); } catch { }
            throw;
        }
    }

    /// <param name="nurAusDiesemOrdner">
    /// Verwirft beim Laden alle Einträge, deren Datei nicht unterhalb des Ordners liegt,
    /// in dem die Cache-Datei selbst steht.
    ///
    /// Nötig, weil im Cache absolute Pfade stehen: Wird ein Bilderordner samt Cache-Datei
    /// an eine andere Stelle kopiert, beschreiben deren Einträge weiterhin die Dateien am
    /// Herkunftsort. Ein Indexlauf am neuen Ort legt daneben Einträge mit den neuen Pfaden
    /// an — jedes Bild steht dann zweimal im Index und erscheint in jeder Suche doppelt.
    /// Ausgeräumt wird das nicht: <see cref="EntferneVerschwundene"/> lässt Einträge stehen,
    /// deren Datei am Herkunftsort noch liegt, und rührt einen fehlenden Ordner absichtlich
    /// nicht an.
    ///
    /// Verworfen wird nur, was sich nicht übernehmen lässt: Liegt das Bild mit gleichem
    /// Namen, gleicher Grösse und gleicher Zeit hier, wird der Eintrag auf diesen Ordner
    /// umgeschrieben (<see cref="UebernimmFremde"/>). So bleibt ein kopierter Ordner oder
    /// eine Platte unter anderem Laufwerksbuchstaben indexiert, und doppelt steht trotzdem
    /// nichts im Index, weil der alte Pfad ersetzt und nicht ergänzt wird.
    ///
    /// Vorgabe <c>false</c>, also unverändertes Verhalten: Wer die Cache-Datei bewusst
    /// ausserhalb der Bilder ablegt, verlöre sonst mit einem Schlag den ganzen Index.
    /// </param>
    public void Load(string path, bool nurAusDiesemOrdner = false)
    {
        _entries.Clear();
        lock (_eintragSperre)
            _unlesbar.Clear();
        FremdeEintraege = 0;
        UebernommeneEintraege = 0;
        if (!File.Exists(path)) return;

        string? wurzel = null;
        if (nurAusDiesemOrdner)
        {
            try
            {
                wurzel = Path.GetDirectoryName(Path.GetFullPath(path));
            }
            catch
            {
                wurzel = null;   // unbrauchbarer Pfad -> lieber gar nicht filtern
            }
        }

        try
        {
            using FileStream fs = File.OpenRead(path);
            CacheFile? cache = JsonSerializer.Deserialize<CacheFile>(fs);
            if (cache is null || cache.Version != CacheVersion)
                return; // veraltetes Format/Version -> Index neu aufbauen

            List<IndexEntry>? fremde = null;
            foreach (IndexEntry e in cache.Entries)
            {
                if (wurzel is not null && !LiegtUnterhalb(e.Path, wurzel))
                {
                    (fremde ??= new()).Add(e);
                    continue;
                }

                _entries[e.Path] = e;
            }

            if (cache.Unlesbar is { Count: > 0 })
            {
                string ordner = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
                lock (_eintragSperre)
                {
                    foreach (UnlesbarEintrag u in cache.Unlesbar)
                    {
                        if (!string.IsNullOrEmpty(u.Datei))
                            _unlesbar[Path.GetFullPath(Path.Combine(ordner, u.Datei))] = (u.FileSize, u.LastWriteTicks);
                    }
                }
            }

            // Erst nach den eigenen: Ein eigener Eintrag zum selben Bild hat Vorrang.
            if (fremde is not null)
                UebernimmFremde(fremde, wurzel!);
        }
        catch
        {
            // beschädigter oder alter Cache -> einfach neu aufbauen
        }
    }

    private static readonly EnumerationOptions NurDieserOrdner = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
    };

    /// <summary>
    /// Schreibt fremde Einträge auf <paramref name="wurzel"/> um, wenn dort ein Bild mit
    /// gleichem Namen, gleicher Grösse und gleicher Änderungszeit liegt — dann ist es
    /// dasselbe Bild, und der Merkmalsvektor gehört zum Inhalt, nicht zum Pfad. Der
    /// Explorer behält beim Kopieren die Änderungszeit bei. Der Ordner wird dafür einmal
    /// aufgelistet, nicht je Eintrag nachgefragt.
    /// </summary>
    private void UebernimmFremde(List<IndexEntry> fremde, string wurzel)
    {
        var dateien = new Dictionary<string, FileInfo>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (FileInfo f in new DirectoryInfo(wurzel).EnumerateFiles("*", NurDieserOrdner))
                dateien[f.Name] = f;
        }
        catch
        {
            // Ordner nicht lesbar: verwerfen wie bisher.
        }

        foreach (IndexEntry e in fremde)
        {
            if (dateien.TryGetValue(Path.GetFileName(e.Path), out FileInfo? f)
                && f.Length == e.FileSize
                && f.LastWriteTimeUtc.Ticks == e.LastWriteTicks
                && !_entries.ContainsKey(f.FullName))
            {
                e.Path = f.FullName;
                _entries[e.Path] = e;
                UebernommeneEintraege++;
            }
            else
            {
                FremdeEintraege++;
            }
        }
    }

    /// <summary>
    /// Liegt die Datei im Ordner <paramref name="wurzel"/> oder darunter? Verglichen wird
    /// über die vollständigen Pfade, damit auch <c>..</c> und Kurzformen greifen.
    /// </summary>
    private static bool LiegtUnterhalb(string datei, string wurzel)
    {
        try
        {
            string voll = Path.GetFullPath(datei);
            string praefix = wurzel.TrimEnd(Path.DirectorySeparatorChar)
                             + Path.DirectorySeparatorChar;

            return voll.StartsWith(praefix, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    private sealed class CacheFile
    {
        public int Version { get; set; }
        public List<IndexEntry> Entries { get; set; } = new();

        /// <summary>Unlesbare Dateien; fehlt, solange es keine gibt.</summary>
        [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        public List<UnlesbarEintrag>? Unlesbar { get; set; }
    }

    /// <summary>Dieselbe Datei wie <see cref="CacheFile"/>, nur das für den Abgleich Nötige.</summary>
    private sealed class CacheKopf
    {
        public int Version { get; set; }
        public List<EintragKopf> Entries { get; set; } = new();
        public List<UnlesbarEintrag>? Unlesbar { get; set; }
    }

    /// <summary>Eine unlesbare Datei, mit Pfad relativ zum Ordner der Cache-Datei.</summary>
    private sealed class UnlesbarEintrag
    {
        public string Datei { get; set; } = "";
        public long FileSize { get; set; }
        public long LastWriteTicks { get; set; }
    }

    private sealed class EintragKopf
    {
        public string Path { get; set; } = "";
        public long FileSize { get; set; }
        public long LastWriteTicks { get; set; }
    }
}
