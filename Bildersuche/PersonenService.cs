using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using ImageMatching.Cnn;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Weiss, ob auf einem Bild Personen sind, und merkt es sich.
    ///
    /// Gerechnet wird mit <see cref="YoloxPersonenErkenner"/>; die Befunde landen je Ordner in
    /// <see cref="CacheDateiName"/>, neben den anderen Begleitdateien. Ein Eintrag gilt, solange
    /// Grösse und Änderungszeit der Datei gleich sind — sonst wird neu gerechnet.
    ///
    /// Geprüft wird nur auf Anfrage, Bild für Bild: „Ähnliche Form" fragt nach seinen bis zu
    /// 200 Kandidaten, nicht nach dem ganzen Ordner. Beim ersten Mal kostet das um eine halbe
    /// Sekunde je Bild, danach steht es in der Datei.
    ///
    /// Das Modell ist freiwillig. Fehlt <c>models\yolox_s.onnx</c>, ist <see cref="Verfuegbar"/>
    /// false und alles andere läuft ohne Personenprüfung.
    /// </summary>
    public sealed class PersonenService : IDisposable
    {
        public const string CacheDateiName = ".bildpersonen.json";
        private const string ModellDatei = "yolox_s.onnx";

        /// <summary>Ab hier zählt ein Fund als Person im Bild — gemessen: kaum Fehlalarme.</summary>
        public const float SicherePerson = 0.5f;

        /// <summary>
        /// Unter dieser Sicherheit sieht YOLOX keine Person. Allein reicht das nicht für
        /// „ohne Person" — gezeichnete Figuren liegen teils noch tiefer. Erst zusammen mit CLIP
        /// (<see cref="BildAnalyseService.ClipKeinePersonUnter"/>) trennt das.
        /// </summary>
        public const float KeinePersonUnter = 0.07f;

        /// <summary>
        /// So tief wird gesucht, damit auch der Höchstwert schwacher Funde bekannt ist —
        /// <see cref="KeinePersonUnter"/> liegt weit unter der üblichen Schwelle.
        /// </summary>
        private const float Suchschwelle = 0.005f;

        /// <summary>Rahmen werden erst ab hier gespeichert; darunter sind es keine brauchbaren Umrisse.</summary>
        private const float Rahmenschwelle = 0.25f;

        /// <summary>So oft wird zwischengespeichert, damit ein Abbruch nichts verwirft.</summary>
        private const int SpeichernAlle = 25;

        private readonly object _sperre = new();
        private YoloxPersonenErkenner? _erkenner;
        private bool _geladenVersucht;

        /// <summary>
        /// Zweite Sitzung mit einem Rechenfaden je Aufruf, für viele Bilder gleichzeitig
        /// (<see cref="HoleRahmen"/> mit <c>reihe: true</c>). Erst bei Bedarf geladen.
        /// </summary>
        private YoloxPersonenErkenner? _erkennerReihe;

        /// <summary>
        /// Die Sitzung für einen Aufruf: die Standard-Sitzung für ein einzelnes Bild (schnellste
        /// Antwort), die Ein-Faden-Sitzung für viele Bilder gleichzeitig — nur deren Faden lässt
        /// sich in der Priorität senken, die Hilfsfäden der Standard-Sitzung gehören ONNX Runtime.
        /// </summary>
        private YoloxPersonenErkenner HoleErkenner(bool reihe)
        {
            lock (_sperre)
            {
                if (!reihe)
                    return _erkenner!;

                if (_erkennerReihe is null)
                {
                    string? pfad = BildAnalyseService.FindeModell(ModellDatei);
                    try { _erkennerReihe = pfad is null ? _erkenner! : new YoloxPersonenErkenner(pfad, rechenFaeden: 1); }
                    catch { _erkennerReihe = _erkenner!; }
                }

                return _erkennerReihe;
            }
        }

        /// <summary>Je Ordner die geladenen Befunde, Schlüssel ist der Dateiname.</summary>
        private readonly Dictionary<string, Dictionary<string, PersonenEintrag>> _ordner =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>True, wenn das Modell da und ladbar ist. Lädt es beim ersten Aufruf.</summary>
        public bool Verfuegbar
        {
            get
            {
                lock (_sperre)
                {
                    if (!_geladenVersucht)
                    {
                        _geladenVersucht = true;
                        string? pfad = BildAnalyseService.FindeModell(ModellDatei);
                        if (pfad is not null)
                        {
                            try { _erkenner = new YoloxPersonenErkenner(pfad); }
                            catch { _erkenner = null; }
                        }
                    }

                    return _erkenner is not null;
                }
            }
        }

        /// <summary>
        /// Höchste Personen-Sicherheit je Bild, für alle angefragten Pfade. Was noch nicht
        /// geprüft ist, wird jetzt geprüft und gespeichert; nicht lesbare Bilder fehlen in
        /// der Antwort. Nur im Hintergrund zu rufen.
        /// </summary>
        /// <param name="fortschritt">Meldet (geprüft, zu prüfen) — nur für tatsächlich neu gerechnete Bilder.</param>
        public Dictionary<string, float> HoleSicherheit(
            IReadOnlyList<string> pfade,
            IProgress<(int Fertig, int Gesamt)>? fortschritt,
            CancellationToken abbruch)
        {
            var antwort = new Dictionary<string, float>(StringComparer.OrdinalIgnoreCase);
            if (!Verfuegbar)
                return antwort;

            var offen = new List<(string Pfad, FileInfo Info)>();
            foreach (string pfad in pfade.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var info = new FileInfo(pfad);
                if (!info.Exists)
                    continue;

                var eintrag = Finde(info);
                if (eintrag is not null)
                    antwort[pfad] = eintrag.Hoechste;
                else
                    offen.Add((pfad, info));
            }

            var geaendert = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                for (int i = 0; i < offen.Count; i++)
                {
                    abbruch.ThrowIfCancellationRequested();
                    var (pfad, info) = offen[i];

                    float? hoechste = Pruefe(pfad, info);
                    if (hoechste is not null)
                    {
                        antwort[pfad] = hoechste.Value;
                        geaendert.Add(info.DirectoryName!);
                    }

                    fortschritt?.Report((i + 1, offen.Count));

                    if ((i + 1) % SpeichernAlle == 0)
                    {
                        SpeichereAlle(geaendert);
                        geaendert.Clear();
                    }
                }
            }
            finally
            {
                // Auch beim Abbruch: Was schon geprüft ist, bleibt gespeichert.
                SpeichereAlle(geaendert);
            }

            return antwort;
        }

        /// <summary>
        /// Die gespeicherten Personenrahmen eines Bildes (ab <see cref="Rahmenschwelle"/>),
        /// relativ zur Bildgrösse. Ist das Bild noch nicht geprüft, wird es jetzt mit
        /// <paramref name="bild"/> geprüft — das muss dieselbe Datei sein, auf höchstens 640
        /// Punkte verkleinert. Der Befund wird erst mit <see cref="SpeichereOffene"/>
        /// geschrieben. Null, wenn das Modell fehlt. Nur im Hintergrund zu rufen.
        /// </summary>
        /// <param name="reihe">True, wenn der Aufrufer viele Bilder gleichzeitig prüft (siehe <see cref="HoleErkenner"/>).</param>
        public IReadOnlyList<PersonenFund>? HoleRahmen(string pfad, ImageMatching.Core.RgbImage bild, bool reihe = false)
        {
            if (!Verfuegbar)
                return null;

            var info = new FileInfo(pfad);
            if (!info.Exists)
                return null;

            var eintrag = Finde(info);
            if (eintrag is null)
            {
                if (Pruefe(pfad, info, bild, reihe) is null)
                    return null;

                lock (_sperre)
                {
                    _offen.Add(info.DirectoryName!);
                }

                eintrag = Finde(info);
            }

            return eintrag?.Personen
                .Select(r => new PersonenFund(r.X, r.Y, r.Breite, r.Hoehe, r.Sicherheit, r.Tier))
                .ToList();
        }

        /// <summary>Schreibt, was <see cref="HoleRahmen"/> neu geprüft hat.</summary>
        public void SpeichereOffene()
        {
            List<string> ordner;
            lock (_sperre)
            {
                ordner = _offen.ToList();
                _offen.Clear();
            }

            SpeichereAlle(ordner);
        }

        /// <summary>
        /// Ordner mit neu geprüften, noch nicht geschriebenen Befunden aus
        /// <see cref="HoleRahmen"/>, und solche, deren Schreiben scheiterte.
        /// </summary>
        private readonly HashSet<string> _offen = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Prüft ein Bild, legt den Befund in den Speicher seines Ordners und liefert die
        /// höchste Personen-Sicherheit. Null, wenn das Bild nicht lesbar ist — der Aufrufer
        /// behandelt es dann wie „unbekannt".
        /// </summary>
        private float? Pruefe(string pfad, FileInfo info, ImageMatching.Core.RgbImage? geladen = null, bool reihe = false)
        {
            IReadOnlyList<PersonenFund> funde;
            try
            {
                var bild = geladen ?? WpfImaging.LoadRgb(pfad, 640);

                // Gleichzeitige Aufrufe derselben ONNX-Sitzung sind erlaubt — nur den
                // Verweis unter der Sperre holen, damit „Ähnliche Form" und die Phase nach dem
                // Indexieren mehrere Bilder zugleich prüfen können.
                var erkenner = HoleErkenner(reihe);

                funde = erkenner.Erkenne(bild, Suchschwelle);
            }
            catch
            {
                return null;
            }

            // Ein Tierporträt zählt nicht als Person — weder für „sicher eine Person" noch
            // gegen „keine Person". Sein Rahmen bleibt trotzdem: Die Haltung zeigt das Skelett.
            float hoechste = funde.Where(f => f.Tier is null).Select(f => f.Sicherheit).DefaultIfEmpty(0f).Max();

            var eintrag = new PersonenEintrag
            {
                Datei = info.Name,
                Groesse = info.Length,
                Geaendert = info.LastWriteTimeUtc.Ticks,
                Hoechste = hoechste,
                Personen = funde.Where(f => f.Sicherheit >= Rahmenschwelle).Select(f => new PersonenRahmen
                {
                    X = f.X, Y = f.Y, Breite = f.Breite, Hoehe = f.Hoehe, Sicherheit = f.Sicherheit, Tier = f.Tier,
                }).ToList(),
            };

            lock (_sperre)
            {
                HoleOrdner(info.DirectoryName!)[info.Name] = eintrag;
            }

            return hoechste;
        }

        private PersonenEintrag? Finde(FileInfo info)
        {
            lock (_sperre)
            {
                var ordner = HoleOrdner(info.DirectoryName!);
                return ordner.TryGetValue(info.Name, out var e)
                       && e.Groesse == info.Length
                       && e.Geaendert == info.LastWriteTimeUtc.Ticks
                    ? e
                    : null;
            }
        }

        /// <summary>Befunde eines Ordners, beim ersten Zugriff von der Platte. Nur unter <see cref="_sperre"/>.</summary>
        private Dictionary<string, PersonenEintrag> HoleOrdner(string ordner)
        {
            if (_ordner.TryGetValue(ordner, out var map))
                return map;

            map = new Dictionary<string, PersonenEintrag>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string pfad = Path.Combine(ordner, CacheDateiName);
                if (File.Exists(pfad))
                {
                    using var fs = File.OpenRead(pfad);
                    var datei = JsonSerializer.Deserialize<PersonenDatei>(fs);

                    // Fassung 1 kannte nur Funde ab 0,25, keinen Höchstwert darunter; Fassung 2
                    // zählte Tierporträts als Person — neu rechnen.
                    if (datei?.Eintraege is not null && datei.Version >= DateiFassung)
                        foreach (var e in datei.Eintraege)
                            map[e.Datei] = e;
                }
                else if (!Directory.Exists(ordner))
                {
                    // Laufwerk weg: nicht als „nichts geprüft" merken, sonst überschriebe das
                    // nächste Speichern die volle Begleitdatei mit der leeren Fassung.
                    return map;
                }
            }
            catch (IOException)
            {
                // Gerade nicht zu lesen: aus demselben Grund nicht merken.
                map.Clear();
                return map;
            }
            catch
            {
                // Beschädigte Datei → wie „noch nicht geprüft".
            }

            _ordner[ordner] = map;
            return map;
        }

        private void SpeichereAlle(IEnumerable<string> ordnerListe)
        {
            foreach (string ordner in ordnerListe)
            {
                List<PersonenEintrag> eintraege;
                lock (_sperre)
                {
                    // Nie eingelesen heisst: nichts zu schreiben.
                    if (!_ordner.TryGetValue(ordner, out var map))
                        continue;

                    eintraege = map.Values.ToList();
                }

                // Erst daneben schreiben, dann tauschen: Ein Abbruch mitten im Schreiben
                // hinterliesse sonst eine halbe Datei.
                string ziel = Path.Combine(ordner, CacheDateiName);
                string neu = ziel + ".neu";
                try
                {
                    using (var fs = File.Create(neu))
                        JsonSerializer.Serialize(fs, new PersonenDatei { Eintraege = eintraege });
                    File.Move(neu, ziel, overwrite: true);
                }
                catch
                {
                    // Schreibgeschützter Ordner oder Laufwerk weg — beim nächsten Speichern
                    // noch einmal; gelingt es bis zum Beenden nicht, wird neu gerechnet.
                    try { File.Delete(neu); } catch { }

                    lock (_sperre)
                    {
                        _offen.Add(ordner);
                    }
                }
            }
        }

        public void Dispose()
        {
            lock (_sperre)
            {
                if (!ReferenceEquals(_erkennerReihe, _erkenner))
                    _erkennerReihe?.Dispose();
                _erkennerReihe = null;
                _erkenner?.Dispose();
                _erkenner = null;
            }
        }

        private const int DateiFassung = 3;

        private sealed class PersonenDatei
        {
            public int Version { get; set; } = DateiFassung;
            public List<PersonenEintrag> Eintraege { get; set; } = new();
        }

        private sealed class PersonenEintrag
        {
            public string Datei { get; set; } = "";
            public long Groesse { get; set; }
            public long Geaendert { get; set; }

            /// <summary>Höchste Personen-Sicherheit, auch unterhalb der gespeicherten Rahmen.</summary>
            public float Hoechste { get; set; }

            public List<PersonenRahmen> Personen { get; set; } = new();
        }

        /// <summary>Rahmen relativ zur Bildgrösse — gebraucht später auch für Ausschnitt und Skelett.</summary>
        private sealed class PersonenRahmen
        {
            public float X { get; set; }
            public float Y { get; set; }
            public float Breite { get; set; }
            public float Hoehe { get; set; }
            public float Sicherheit { get; set; }

            /// <summary>COCO-Tierklasse, wenn der Rahmen eher ein Tier zeigt; sonst null.</summary>
            public string? Tier { get; set; }
        }
    }
}
