using ImageMatching.Core;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ImageMatching.Cnn;

/// <summary>
/// Eine gefundene Person: Rahmen relativ zur Bildgrösse (0…1) und Sicherheit (0…1).
/// <paramref name="Tier"/> ist die COCO-Klasse („dog", „bird" …), wenn derselbe Rahmen
/// eher ein Tier zeigt (siehe <see cref="YoloxPersonenErkenner.TierStattPerson"/>), sonst null.
/// </summary>
public sealed record PersonenFund(float X, float Y, float Breite, float Hoehe, float Sicherheit, string? Tier = null);

/// <summary>
/// Findet Personen im Bild mit YOLOX-S (Megvii, Apache-2.0; ONNX aus dem offiziellen
/// Release 0.1.1rc0). Das Netz kennt die 80 COCO-Klassen; gesucht wird Klasse 0,
/// „Person". Die Tierklassen dienen nur dazu, Tierporträts nicht als Person zu melden.
///
/// Eingabe des Netzes: 640×640, Kanäle B, G, R, Werte 0…255 ohne Normierung. Das Bild
/// sitzt oben links, der Rest ist mit Grau 114 aufgefüllt — so wie YOLOX trainiert wurde.
///
/// Ausgabe: 8400 Vorschläge auf drei Rastern (Schrittweite 8, 16, 32). Je Vorschlag
/// Mittelpunkt und Grösse relativ zur Rasterzelle, die Objektwahrscheinlichkeit und 80
/// Klassenwahrscheinlichkeiten. Die Sicherheit für „Person" ist Objekt × Klasse 0.
///
/// Auf Fotos trainiert: Auf Zeichnungen stimmen gefundene Rahmen, stark stilisierte
/// Figuren (Tierohren, liegend, Fantasiewesen) verpasst es oft.
/// </summary>
public sealed class YoloxPersonenErkenner : IDisposable
{
    private const int Groesse = 640;
    private const byte Fuellgrau = 114;

    /// <summary>Zwei Rahmen mit mehr Überdeckung gelten als dieselbe Person.</summary>
    private const float UeberdeckungGleich = 0.45f;

    /// <summary>COCO-Klassen 14 bis 23: bird, cat, dog, horse, sheep, cow, elephant, bear, zebra, giraffe.</summary>
    private static readonly string[] Tierklassen =
        { "bird", "cat", "dog", "horse", "sheep", "cow", "elephant", "bear", "zebra", "giraffe" };

    private const int ErsteTierklasse = 14;

    /// <summary>
    /// Ein Personenrahmen zeigt eher ein Tier, wenn ein Tierrahmen ihn fast deckungsgleich
    /// überlagert (<see cref="TierUeberdeckung"/>) und mindestens diesen Anteil seiner
    /// Sicherheit erreicht. YOLOX meldet bei einem Tierporträt dieselbe Fläche oft als beides.
    /// </summary>
    public const float TierStattPerson = 0.6f;

    /// <summary>Überdeckung (IoU), ab der Tier- und Personenrahmen als dieselbe Fläche gelten. Gemessen: 0,93–0,99.</summary>
    private const float TierUeberdeckung = 0.8f;

    private readonly InferenceSession _session;
    private readonly string _eingang;

    /// <param name="rechenFaeden">
    /// 0 = ONNX Runtime verteilt einen Aufruf selbst auf die Kerne (schnellste Antwort für
    /// ein einzelnes Bild). 1 = jeder Aufruf rechnet nur im Faden des Aufrufers — für
    /// viele Bilder gleichzeitig, deren Fäden sich dann auch in der Priorität senken lassen.
    /// </param>
    public YoloxPersonenErkenner(string modellPfad, int rechenFaeden = 0)
    {
        if (rechenFaeden > 0)
        {
            using var optionen = new SessionOptions { IntraOpNumThreads = rechenFaeden };
            _session = new InferenceSession(modellPfad, optionen);
        }
        else
        {
            _session = new InferenceSession(modellPfad);
        }

        _eingang = _session.InputMetadata.Keys.First();
    }

    /// <summary>
    /// Alle Personen ab <paramref name="mindestSicherheit"/>, die sicherste zuerst.
    /// Das Bild sollte auf höchstens 640 Punkte Kantenlänge verkleinert sein; grössere
    /// werden hier nicht nochmals verkleinert, sondern beschnitten.
    /// </summary>
    public IReadOnlyList<PersonenFund> Erkenne(RgbImage bild, float mindestSicherheit = 0.25f)
    {
        int w = Math.Min(bild.Width, Groesse);
        int h = Math.Min(bild.Height, Groesse);

        var tensor = new DenseTensor<float>(new[] { 1, 3, Groesse, Groesse });
        var puffer = tensor.Buffer.Span;
        puffer.Fill(Fuellgrau);

        int ebene = Groesse * Groesse;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int q = (y * bild.Width + x) * 3;   // R, G, B
                int z = y * Groesse + x;
                puffer[z] = bild.Pixels[q + 2];             // B
                puffer[ebene + z] = bild.Pixels[q + 1];     // G
                puffer[2 * ebene + z] = bild.Pixels[q];     // R
            }
        }

        using var ergebnis = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(_eingang, tensor) });
        var aus = ergebnis.First().AsTensor<float>();

        var kandidaten = new List<PersonenFund>();
        var tierKandidaten = new List<PersonenFund>();
        int i = 0;
        foreach (int schritt in new[] { 8, 16, 32 })
        {
            int zellen = Groesse / schritt;
            for (int gy = 0; gy < zellen; gy++)
            {
                for (int gx = 0; gx < zellen; gx++, i++)
                {
                    float objekt = aus[0, i, 4];
                    float sicherheit = objekt * aus[0, i, 5];

                    int tierklasse = 0;
                    float tier = 0;
                    for (int k = 0; k < Tierklassen.Length; k++)
                    {
                        float v = objekt * aus[0, i, 5 + ErsteTierklasse + k];
                        if (v > tier)
                        {
                            tier = v;
                            tierklasse = k;
                        }
                    }

                    if (sicherheit < mindestSicherheit && tier < mindestSicherheit)
                        continue;

                    float cx = (aus[0, i, 0] + gx) * schritt;
                    float cy = (aus[0, i, 1] + gy) * schritt;
                    float bw = MathF.Exp(aus[0, i, 2]) * schritt;
                    float bh = MathF.Exp(aus[0, i, 3]) * schritt;

                    // Auf das Bild beschränken und relativ zu seiner Grösse angeben —
                    // so bleibt der Rahmen gültig, egal in welcher Grösse man es lädt.
                    float x0 = Math.Clamp(cx - bw / 2, 0, w), y0 = Math.Clamp(cy - bh / 2, 0, h);
                    float x1 = Math.Clamp(cx + bw / 2, 0, w), y1 = Math.Clamp(cy + bh / 2, 0, h);
                    if (x1 <= x0 || y1 <= y0)
                        continue;

                    if (sicherheit >= mindestSicherheit)
                        kandidaten.Add(new PersonenFund(x0 / w, y0 / h, (x1 - x0) / w, (y1 - y0) / h, sicherheit));
                    if (tier >= mindestSicherheit)
                        tierKandidaten.Add(new PersonenFund(x0 / w, y0 / h, (x1 - x0) / w, (y1 - y0) / h, tier, Tierklassen[tierklasse]));
                }
            }
        }

        var tiere = Zusammenfassen(tierKandidaten);

        // Eine Person, auf der deckungsgleich ein fast ebenso sicheres Tier liegt, ist das Tier.
        return Zusammenfassen(kandidaten)
            .Select(p => tiere
                .Where(t => t.Sicherheit >= TierStattPerson * p.Sicherheit && Ueberdeckung(t, p) >= TierUeberdeckung)
                .OrderByDescending(t => t.Sicherheit)
                .FirstOrDefault() is { } t
                    ? p with { Tier = t.Tier }
                    : p)
            .ToList();
    }

    /// <summary>Dasselbe Objekt wird auf mehreren Rastern gemeldet — nur den sichersten Rahmen behalten.</summary>
    private static List<PersonenFund> Zusammenfassen(IEnumerable<PersonenFund> kandidaten)
    {
        var behalten = new List<PersonenFund>();
        foreach (var k in kandidaten.OrderByDescending(k => k.Sicherheit))
        {
            if (!behalten.Any(b => Ueberdeckung(b, k) > UeberdeckungGleich))
                behalten.Add(k);
        }

        return behalten;
    }

    private static float Ueberdeckung(PersonenFund a, PersonenFund b)
    {
        float x0 = Math.Max(a.X, b.X), y0 = Math.Max(a.Y, b.Y);
        float x1 = Math.Min(a.X + a.Breite, b.X + b.Breite), y1 = Math.Min(a.Y + a.Hoehe, b.Y + b.Hoehe);
        float schnitt = Math.Max(0, x1 - x0) * Math.Max(0, y1 - y0);
        float vereint = a.Breite * a.Hoehe + b.Breite * b.Hoehe - schnitt;
        return vereint <= 0 ? 0 : schnitt / vereint;
    }

    public void Dispose() => _session.Dispose();
}
