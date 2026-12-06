using ImageMatching.Core;

namespace ImageMatching.Cnn;

/// <summary>
/// Offene („open-vocabulary") Bildbeschreibung: statt fester Kategorien wird
/// das Bild-Embedding gegen eine große Wortliste verglichen und die am besten
/// passenden Begriffe zurückgegeben. So erscheinen auch Inhalte wie „flower",
/// die keine feste Tag-Kategorie sind – im Gegensatz zum <see cref="ZeroShotTagger"/>.
/// </summary>
public sealed class OpenVocabTagger : IConceptTagger
{
    private readonly (string Word, float[] Emb)[] _concepts;

    /// <summary>Mindest-Ähnlichkeit (Kosinus), damit ein Begriff angezeigt wird.</summary>
    public float MinRelevance { get; set; }

    /// <summary>Wie viele Begriffe die Interface-Variante <see cref="Describe(float[])"/> höchstens liefert.</summary>
    public int TopN { get; set; } = 8;

    public OpenVocabTagger(ClipTextEncoder text, IEnumerable<string> concepts, float minRelevance = 0.2f)
    {
        MinRelevance = minRelevance;
        _concepts = concepts
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select(w => (w, text.Embed($"a photo of {w}"))) // Prompt-Vorlage hilft CLIP
            .ToArray();
    }

    /// <summary>Interface-Variante: nur die Begriffe (bis <see cref="TopN"/>).</summary>
    public IReadOnlyList<string> Describe(float[] imageEmbedding)
        => DescribeScored(imageEmbedding, TopN).Select(x => x.Word).ToList();

    /// <summary>Liefert die am besten passenden Begriffe mit Score (absteigend), über der Schwelle.</summary>
    public IReadOnlyList<(string Word, float Score)> DescribeScored(float[] imageEmbedding, int topN = 8)
        => DescribeScored(imageEmbedding, topN, MinRelevance);

    /// <summary>
    /// Wie <see cref="DescribeScored(float[], int)"/>, aber mit eigener Schwelle.
    /// <see cref="MinRelevance"/> bleibt unberührt: Derselbe Tagger beschriftet auch
    /// den Index, und dessen Schwelle darf nicht von der letzten Einzelanalyse abhängen.
    /// </summary>
    public IReadOnlyList<(string Word, float Score)> DescribeScored(float[] imageEmbedding, int topN, float minRelevance)
    {
        return _concepts
            .Select(c => (c.Word, Score: Dot(imageEmbedding, c.Emb)))
            .Where(x => x.Score >= minRelevance)
            .OrderByDescending(x => x.Score)
            .Take(topN)
            .ToList();
    }

    /// <summary>
    /// Score von <paramref name="word"/>, wenn <see cref="DescribeScored(float[], int, float)"/>
    /// mit denselben Werten den Begriff liefern würde, sonst <c>null</c>. Rechnet alle
    /// Begriffe nur dann durch, wenn der gesuchte selbst die Schwelle schafft.
    /// </summary>
    public float? ScoreFallsGenannt(float[] imageEmbedding, string word, int topN, float minRelevance)
    {
        int i = Array.FindIndex(_concepts, c => string.Equals(c.Word, word, StringComparison.OrdinalIgnoreCase));
        if (i < 0)
        {
            return null;
        }

        float score = Dot(imageEmbedding, _concepts[i].Emb);
        if (score < minRelevance)
        {
            return null;
        }

        int besser = 0;
        foreach (var c in _concepts)
        {
            if (Dot(imageEmbedding, c.Emb) > score && ++besser >= topN)
            {
                return null;
            }
        }
        return score;
    }

    /// <summary>
    /// Score und Platz (ab 1) von <paramref name="word"/> unter allen Begriffen;
    /// <c>null</c>, wenn das Wort nicht in der Begriffsliste steht.
    /// </summary>
    public (float Score, int Rang)? Bewerte(float[] imageEmbedding, string word)
    {
        int i = Array.FindIndex(_concepts, c => string.Equals(c.Word, word, StringComparison.OrdinalIgnoreCase));
        if (i < 0)
        {
            return null;
        }

        float score = Dot(imageEmbedding, _concepts[i].Emb);
        int rang = 1 + _concepts.Count(c => Dot(imageEmbedding, c.Emb) > score);
        return (score, rang);
    }

    /// <summary>
    /// Skalarprodukt in SIMD-Breite. Die Begriffssuche rechnet es je Indexbild für die
    /// ganze Begriffsliste, deshalb lohnt sich das auch im Debug-Lauf. Die Summe entsteht
    /// in anderer Reihenfolge als skalar; die Abweichung liegt bei 1e-7.
    /// </summary>
    private static float Dot(float[] a, float[] b)
    {
        var va = System.Runtime.InteropServices.MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(a);
        var vb = System.Runtime.InteropServices.MemoryMarshal.Cast<float, System.Numerics.Vector<float>>(b);

        var summe = System.Numerics.Vector<float>.Zero;
        for (int i = 0; i < va.Length; i++) summe += va[i] * vb[i];

        float s = System.Numerics.Vector.Sum(summe);
        for (int i = va.Length * System.Numerics.Vector<float>.Count; i < a.Length; i++) s += a[i] * b[i];
        return s;
    }
}
