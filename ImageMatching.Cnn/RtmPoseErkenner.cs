using ImageMatching.Core;
using Microsoft.ML.OnnxRuntime;
using Microsoft.ML.OnnxRuntime.Tensors;

namespace ImageMatching.Cnn;

/// <summary>Ein Körperpunkt: Lage in Bildpunkten des übergebenen Bildes und Sicherheit.</summary>
public readonly record struct Koerperpunkt(float X, float Y, float Sicherheit);

/// <summary>
/// Setzt die 17 COCO-Körperpunkte einer Person mit RTMPose (OpenMMLab, Apache-2.0), body7-
/// Gewichte: RTMPose-m mit 192×256 Eingang oder RTMPose-l mit 288×384 — die Grösse liest
/// der Erkenner aus dem Modell. Arbeitet von oben nach unten: Den Rahmen der Person
/// liefert vorher ein Erkenner wie <see cref="YoloxPersonenErkenner"/>.
///
/// Reihenfolge der Punkte: 0 Nase, 1/2 Auge l/r, 3/4 Ohr l/r, 5/6 Schulter l/r,
/// 7/8 Ellbogen l/r, 9/10 Handgelenk l/r, 11/12 Hüfte l/r, 13/14 Knie l/r,
/// 15/16 Knöchel l/r — „links" aus Sicht der Person.
///
/// Eingabe des Netzes: R, G, B, normiert mit dem ImageNet-Mittel und der
/// ImageNet-Streuung. Der Rahmen wird um ein Viertel vergrössert und auf das
/// Seitenverhältnis 3:4 gebracht, dann wird dieser Ausschnitt hineinskaliert; was
/// über den Bildrand ragt, ist schwarz.
///
/// Ausgabe (SimCC): je Punkt eine Verteilung über die doppelte Eingangsbreite und
/// -höhe, also halbe Bildpunkte des Eingangs. Die Lage ist das Maximum, die Sicherheit
/// das Mittel der beiden Maxima — wie im Paket von OpenMMLab vorgesehen, ohne Softmax.
/// </summary>
public sealed class RtmPoseErkenner : IDisposable
{
    public const int Punktzahl = 17;

    /// <summary>Eingang von RTMPose-m; gilt, wenn das Modell keine feste Grösse nennt.</summary>
    private const int StandardBreite = 192;
    private const int StandardHoehe = 256;

    /// <summary>Eingangsgrösse des geladenen Modells.</summary>
    public int Breite { get; }
    public int Hoehe { get; }
    private const float Rand = 1.25f;
    private const float Teilung = 2f;

    private static readonly float[] Mittel = { 123.675f, 116.28f, 103.53f };
    private static readonly float[] Streuung = { 58.395f, 57.12f, 57.375f };

    private readonly InferenceSession _session;
    private readonly string _eingang;

    /// <param name="rechenFaeden">
    /// 0 = ONNX Runtime verteilt einen Aufruf selbst auf die Kerne (schnellste Antwort für
    /// ein einzelnes Bild). 1 = jeder Aufruf rechnet nur im Faden des Aufrufers — für
    /// viele Bilder gleichzeitig, deren Fäden sich dann auch in der Priorität senken lassen.
    /// </param>
    public RtmPoseErkenner(string modellPfad, int rechenFaeden = 0)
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

        // Form [Stapel, 3, Höhe, Breite]; der Stapel ist offen (-1), Höhe und Breite stehen fest.
        var form = _session.InputMetadata[_eingang].Dimensions;
        bool fest = form.Length == 4 && form[2] > 0 && form[3] > 0;
        Hoehe = fest ? form[2] : StandardHoehe;
        Breite = fest ? form[3] : StandardBreite;
    }

    /// <summary>
    /// Die 17 Punkte der Person im Rahmen (in Bildpunkten von <paramref name="bild"/>).
    /// </summary>
    public Koerperpunkt[] Setze(RgbImage bild, float x0, float y0, float x1, float y1)
    {
        float cx = (x0 + x1) / 2, cy = (y0 + y1) / 2;
        float sw = (x1 - x0) * Rand, sh = (y1 - y0) * Rand;
        float seitenverhaeltnis = (float)Breite / Hoehe;
        if (sw > sh * seitenverhaeltnis)
            sh = sw / seitenverhaeltnis;
        else
            sw = sh * seitenverhaeltnis;

        // Ein Eingangspunkt entspricht so vielen Bildpunkten (in beiden Richtungen gleich).
        float massstab = sw / Breite;

        var tensor = new DenseTensor<float>(new[] { 1, 3, Hoehe, Breite });
        var puffer = tensor.Buffer.Span;
        int ebene = Breite * Hoehe;
        var px = bild.Pixels;
        int bw = bild.Width, bh = bild.Height;

        for (int v = 0; v < Hoehe; v++)
        {
            float sy = cy + (v + 0.5f - Hoehe / 2f) * massstab - 0.5f;
            for (int u = 0; u < Breite; u++)
            {
                float sx = cx + (u + 0.5f - Breite / 2f) * massstab - 0.5f;
                int z = v * Breite + u;

                // Bilinear; ausserhalb des Bildes schwarz.
                float r = 0, g = 0, b = 0;
                int ix = (int)MathF.Floor(sx), iy = (int)MathF.Floor(sy);
                float fx = sx - ix, fy = sy - iy;
                for (int dy = 0; dy <= 1; dy++)
                {
                    int yy = iy + dy;
                    if (yy < 0 || yy >= bh)
                        continue;
                    float wy = dy == 0 ? 1 - fy : fy;
                    for (int dx = 0; dx <= 1; dx++)
                    {
                        int xx = ix + dx;
                        if (xx < 0 || xx >= bw)
                            continue;
                        float w = wy * (dx == 0 ? 1 - fx : fx);
                        int q = (yy * bw + xx) * 3;
                        r += w * px[q];
                        g += w * px[q + 1];
                        b += w * px[q + 2];
                    }
                }

                puffer[z] = (r - Mittel[0]) / Streuung[0];
                puffer[ebene + z] = (g - Mittel[1]) / Streuung[1];
                puffer[2 * ebene + z] = (b - Mittel[2]) / Streuung[2];
            }
        }

        using var ergebnis = _session.Run(new[] { NamedOnnxValue.CreateFromTensor(_eingang, tensor) });
        var ausX = ergebnis.First(e => e.Name == "simcc_x").AsTensor<float>();
        var ausY = ergebnis.First(e => e.Name == "simcc_y").AsTensor<float>();
        int nx = ausX.Dimensions[2], ny = ausY.Dimensions[2];

        var punkte = new Koerperpunkt[Punktzahl];
        for (int k = 0; k < Punktzahl; k++)
        {
            int bestX = 0; float maxX = float.MinValue;
            for (int i = 0; i < nx; i++)
            {
                float w = ausX[0, k, i];
                if (w > maxX) { maxX = w; bestX = i; }
            }

            int bestY = 0; float maxY = float.MinValue;
            for (int i = 0; i < ny; i++)
            {
                float w = ausY[0, k, i];
                if (w > maxY) { maxY = w; bestY = i; }
            }

            float ex = bestX / Teilung, ey = bestY / Teilung;
            punkte[k] = new Koerperpunkt(
                cx + (ex - Breite / 2f) * massstab,
                cy + (ey - Hoehe / 2f) * massstab,
                0.5f * (maxX + maxY));
        }

        return punkte;
    }

    public void Dispose() => _session.Dispose();
}
