using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using ImageMatching.Cnn;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Körperhaltung der Personen auf einem Bild: 17 Körperpunkte je Person, gesetzt mit
    /// <see cref="RtmPoseErkenner"/> in den Rahmen, die <see cref="PersonenService"/> findet.
    /// Gebraucht von „Ähnliche Form", der die Kandidaten bei Personen nach Haltung ordnet.
    ///
    /// Gespeichert werden die Punkte selbst, nicht die daraus gerechneten Winkel — so lässt
    /// sich der Vergleich ändern, ohne die Bilder erneut durchs Netz zu schicken. Ablage je
    /// Ordner in <see cref="CacheDateiName"/>; ein Eintrag gilt, solange Grösse und
    /// Änderungszeit der Datei gleich sind.
    ///
    /// Freiwillig wie YOLOX: Fehlt <c>models\rtmpose-m_body7.onnx</c> oder der
    /// Personen-Erkenner, ist <see cref="Verfuegbar"/> false. Ebenso freiwillig ist
    /// <c>models\rtmpose-l_body7.onnx</c> für die zweite Stufe (<see cref="BrauchtGrossesModell"/>);
    /// ohne sie bleibt es bei RTMPose-m. Mit dem Haltungs-Plugin
    /// (<see cref="HaltungsPluginDienst"/>) setzt RTMPose-l jede Figur, in einem einzigen
    /// Durchlauf (<see cref="Pruefe"/>).
    /// </summary>
    public sealed class HaltungsService : IDisposable
    {
        public const string CacheDateiName = ".bildhaltung.json";
        private const string ModellDatei = "rtmpose-m_body7.onnx";

        /// <summary>RTMPose-l mit 288×384 Eingang — gut viermal so lange je Figur wie m.</summary>
        private const string ModellDateiGross = "rtmpose-l_body7.onnx";

        /// <summary>
        /// Höchstens so viele Personen je Bild, die grössten zuerst (<see cref="WaehleFiguren"/>).
        /// Hintergrundfiguren hält <see cref="MindestFlaecheZurHauptfigur"/> ohnehin heraus.
        /// </summary>
        private const int PersonenJeBild = 6;

        /// <summary>Rahmen darunter sind meist Bruchstücke (Hand, Hintergrundfigur).</summary>
        private const float MindestRahmen = 0.4f;

        /// <summary>
        /// Rahmen unter diesem Anteil an der Fläche der grössten Figur sind Nebenfiguren
        /// im Hintergrund. Nach Fläche, nicht nach Sicherheit: Winzige Hintergrundfiguren
        /// erkennt YOLOX oft sicherer als eine stilisierte Hauptfigur.
        /// </summary>
        private const float MindestFlaecheZurHauptfigur = 0.15f;

        /// <summary>
        /// Liegt ein Rahmen zu mehr als diesem Teil seiner Fläche in einem schon gewählten,
        /// ist er ein Ausschnitt derselben Figur (etwa der Oberkörper allein) — die
        /// Überlappungsprüfung von YOLOX lässt solche Teilrahmen durch, weil sie viel
        /// kleiner sind als der ganze.
        /// </summary>
        private const float HoechstensUeberdeckt = 0.7f;

        /// <summary>Ab hier gilt ein Körperpunkt als gesehen. Am Bestand: sichtbare Glieder 0,5…1, verdeckte 0,1…0,3.</summary>
        public const float PunktSichtbar = 0.35f;

        /// <summary>
        /// Ohne YOLOX-Rahmen ab <see cref="MindestRahmen"/> muss RTMPose so viele der 12
        /// Körperpunkte sicher sehen. Weniger liefert oft Skelette, die zwei Figuren vermischen.
        /// </summary>
        private const int MindestPunkteOhneRahmen = 6;

        /// <summary>
        /// Ein schwächerer YOLOX-Rahmen ab hier (bis <see cref="MindestRahmen"/>) gilt, wenn
        /// RTMPose darin <see cref="MindestPunkteOhneRahmen"/> Punkte sicher sieht — vor dem
        /// ganzen Bild. Gleich der Rahmenschwelle von <see cref="PersonenService"/>.
        /// </summary>
        private const float SchwacherRahmenAb = 0.25f;

        private const int SpeichernAlle = 25;

        private readonly PersonenService _personen;
        private readonly object _sperre = new();
        private RtmPoseErkenner? _erkenner;
        private bool _geladenVersucht;

        /// <summary>Zweite Sitzung mit einem Rechenfaden je Aufruf, für viele Bilder gleichzeitig. Erst bei Bedarf geladen.</summary>
        private RtmPoseErkenner? _erkennerReihe;

        /// <summary>RTMPose-l für die zweite Stufe; null, wenn die Datei fehlt. Die Reihen-Sitzung wie bei m.</summary>
        private RtmPoseErkenner? _erkennerGross;
        private RtmPoseErkenner? _erkennerGrossReihe;

        /// <summary>
        /// Die Sitzung für einen Aufruf — Begründung bei
        /// <c>PersonenService.HoleErkenner</c>, dort für YOLOX.
        /// </summary>
        private RtmPoseErkenner HoleErkenner(bool reihe)
        {
            lock (_sperre)
            {
                if (!reihe)
                    return _erkenner!;

                if (_erkennerReihe is null)
                {
                    string? pfad = BildAnalyseService.FindeModell(ModellDatei);
                    try { _erkennerReihe = pfad is null ? _erkenner! : new RtmPoseErkenner(pfad, rechenFaeden: 1); }
                    catch { _erkennerReihe = _erkenner!; }
                }

                return _erkennerReihe;
            }
        }

        /// <summary>Wie <see cref="HoleErkenner"/>, für RTMPose-l; null ohne dessen Modelldatei.</summary>
        private RtmPoseErkenner? HoleGrossenErkenner(bool reihe)
        {
            lock (_sperre)
            {
                if (!reihe || _erkennerGross is null)
                    return _erkennerGross;

                if (_erkennerGrossReihe is null)
                {
                    string? pfad = BildAnalyseService.FindeModell(ModellDateiGross);
                    try { _erkennerGrossReihe = pfad is null ? _erkennerGross : new RtmPoseErkenner(pfad, rechenFaeden: 1); }
                    catch { _erkennerGrossReihe = _erkennerGross; }
                }

                return _erkennerGrossReihe;
            }
        }

        private readonly Dictionary<string, Dictionary<string, HaltungsEintrag>> _ordner =
            new(StringComparer.OrdinalIgnoreCase);

        public HaltungsService(PersonenService personen) => _personen = personen;

        /// <summary>True, wenn Pose-Modell und Personen-Erkenner da und ladbar sind.</summary>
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
                            try { _erkenner = new RtmPoseErkenner(pfad); }
                            catch { _erkenner = null; }
                        }

                        string? pfadGross = BildAnalyseService.FindeModell(ModellDateiGross);
                        if (_erkenner is not null && pfadGross is not null)
                        {
                            try { _erkennerGross = new RtmPoseErkenner(pfadGross); }
                            catch { _erkennerGross = null; }
                        }
                    }

                    if (_erkenner is null)
                        return false;
                }

                return _personen.Verfuegbar;
            }
        }

        /// <summary>
        /// Haltungen je Bild für alle angefragten Pfade. Ein Bild ohne erkannte Person
        /// liefert eine leere Liste, ein unlesbares fehlt. Nur im Hintergrund zu rufen.
        /// </summary>
        /// <param name="fortschritt">Meldet (geprüft, zu prüfen) — nur für neu gerechnete Bilder.</param>
        /// <param name="speichern">
        /// False = nichts schreiben, nur vormerken; geschrieben wird mit
        /// <see cref="SpeichereOffene"/>. Für die Anzeige eines einzelnen Bildes: Schreiben
        /// heisst hier die ganze Begleitdatei des Ordners neu anlegen, und läuft gerade die
        /// Haltungsphase des Indexierens, wartet es zudem auf deren Schreibvorgang.
        /// </param>
        public Dictionary<string, IReadOnlyList<Haltung>> HoleHaltungen(
            IReadOnlyList<string> pfade,
            IProgress<(int Fertig, int Gesamt)>? fortschritt,
            CancellationToken abbruch,
            bool speichern = true)
            => HoleHaltungen(pfade, fortschritt, abbruch, out _, speichern, nachholen: false);

        /// <param name="neuBestimmt">Wie viele Bilder dabei neu gerechnet wurden.</param>
        /// <param name="nachholen">
        /// True rechnet auch Einträge neu, denen RTMPose-l fehlt (<see cref="FehltGrossesModell"/>).
        /// Nur für die Phase beim Indexieren; eine Suche soll darauf nicht warten.
        /// </param>
        private Dictionary<string, IReadOnlyList<Haltung>> HoleHaltungen(
            IReadOnlyList<string> pfade,
            IProgress<(int Fertig, int Gesamt)>? fortschritt,
            CancellationToken abbruch,
            out int neuBestimmt,
            bool speichern,
            bool nachholen,
            BildmassSammler? masse = null)
        {
            neuBestimmt = 0;
            var antwort = new Dictionary<string, IReadOnlyList<Haltung>>(StringComparer.OrdinalIgnoreCase);
            if (!Verfuegbar)
                return antwort;

            var geaendert = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Vorhanden = gültiger Eintrag ohne Bildmasse (von vor der Randprüfung): Die
            // Körperpunkte bleiben, nur der Dateikopf wird nachgelesen. Das gehört mit in
            // die gemeldete Arbeit — Tausende Dateiköpfe auf einer langsamen Platte dauern,
            // und ohne Meldung stünde der Balken so lange bei 0.
            var offen = new List<(string Pfad, FileInfo Info, HaltungsEintrag? Vorhanden)>();
            foreach (string pfad in pfade.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                // Der Vorlauf liest je Bild den Dateikopf und dauert auf einer langsamen
                // Platte merklich — ohne diese Prüfung liefe er nach dem Abbrechen zu Ende.
                abbruch.ThrowIfCancellationRequested();

                var info = new FileInfo(pfad);
                if (!info.Exists)
                    continue;

                var eintrag = Finde(info);
                if (eintrag is null || (nachholen && FehltGrossesModell(eintrag)))
                    offen.Add((pfad, info, null));
                else if (eintrag.Unlesbar)
                    continue; // kein Bild, bis sich die Datei ändert — siehe MerkeUnlesbar
                else if (eintrag.Breite <= 0)
                    offen.Add((pfad, info, eintrag));
                else
                    antwort[pfad] = ZuHaltungen(eintrag);
            }

            // Die teuren zuerst: So schätzt die Restzeit anfangs eher zu hoch als zu
            // niedrig, und das schnelle Nachlesen am Ende holt auf.
            offen = offen.OrderBy(o => o.Vorhanden is not null).ToList();

            // Ein Bild (etwa „Haltung zeigen"): alle Kerne für dieses eine, normale Priorität.
            // Mehrere: ein Rechenfaden je Bild und gesenkte Priorität, damit ein Klick
            // dazwischen Vorrang hat; die Phase selbst wird dadurch nicht langsamer.
            bool reihe = offen.Count(o => o.Vorhanden is null) > 1;

            // Mehrere Bilder gleichzeitig, wie beim Indexieren: Die Netze rechnen den
            // grössten Teil, und ONNX Runtime erlaubt gleichzeitige Aufrufe derselben Sitzung.
            var sammelSperre = new object();
            int fertig = 0;
            int neuGerechnet = 0;
            try
            {
                // Einzeln der Reihe nach ausgegeben, siehe ImageIndex.IndexFolder.
                Parallel.ForEach(
                    Partitioner.Create(offen, EnumerablePartitionerOptions.NoBuffering),
                    new ParallelOptions
                    {
                        MaxDegreeOfParallelism = Math.Max(1, Environment.ProcessorCount),
                        CancellationToken = abbruch,
                    },
                    o =>
                    {
                        bool neu = o.Vorhanden is null;

                        // Beim Blättern mit „Haltung zeigen" kann das Bild seit dem Vorlauf
                        // schon bestimmt sein — dann nicht noch einmal rechnen.
                        var inzwischen = reihe && neu ? Finde(o.Info) : null;
                        if (inzwischen is { Unlesbar: true } || (nachholen && inzwischen is not null && FehltGrossesModell(inzwischen)))
                            inzwischen = null;

                        // Nur das Rechnen läuft gesenkt, nicht das Sammeln und Speichern
                        // danach — die halten Sperren, auf die ein Klick warten könnte.
                        HaltungsEintrag? eintrag;
                        Dateimass mass = default;
                        var prioritaet = Thread.CurrentThread.Priority;
                        if (reihe)
                            Thread.CurrentThread.Priority = ThreadPriority.BelowNormal;
                        try
                        {
                            eintrag = inzwischen
                                ?? (neu ? Pruefe(o.Pfad, o.Info, reihe, abbruch: abbruch, gelesen: m => mass = m) : o.Vorhanden);
                        }
                        finally
                        {
                            if (reihe)
                                Thread.CurrentThread.Priority = prioritaet;
                        }

                        // Auch ein frisch vermerktes unlesbares Bild gehört gespeichert, sonst
                        // versuchte es der nächste Lauf wieder.
                        bool zuSpeichern = neu
                            ? eintrag is not null || Finde(o.Info) is { Unlesbar: true }
                            : ErgaenzeSeiten(o.Pfad, o.Vorhanden!);

                        bool zwischenSpeichern;
                        lock (sammelSperre)
                        {
                            if (eintrag is not null)
                                antwort[o.Pfad] = ZuHaltungen(eintrag, frisch: neu && inzwischen is null);
                            if (zuSpeichern)
                                geaendert.Add(o.Info.DirectoryName!);
                            if (neu)
                                neuGerechnet++;

                            // Zusammen mit dem Fortschritt, damit im Verlauf Tempo und Grösse
                            // desselben Bildes an derselben Stelle stehen.
                            if (eintrag is not null)
                                masse?.Melde(mass, eintrag.Personen.Count);

                            fertig++;
                            fortschritt?.Report((fertig, offen.Count));
                            zwischenSpeichern = speichern && fertig % SpeichernAlle == 0;
                        }

                        if (zwischenSpeichern)
                            SpeichereZwischenstand(geaendert, sammelSperre);
                    });
            }
            catch (AggregateException ae) when (ae.InnerExceptions.All(e => e is OperationCanceledException))
            {
                throw new OperationCanceledException(abbruch);
            }
            finally
            {
                // Auch beim Abbruch: Was schon bestimmt ist, bleibt gespeichert — oder
                // vorgemerkt, wenn der Aufrufer selbst speichert.
                if (speichern)
                {
                    SpeichereZwischenstand(geaendert, sammelSperre);
                }
                else
                {
                    lock (_sperre)
                    {
                        _offen.UnionWith(geaendert);
                    }
                }
            }

            neuBestimmt = neuGerechnet;
            return antwort;
        }

        /// <summary>
        /// Haltungen für alle Bilder eines Ordners, soweit sie noch fehlen — die Phase nach
        /// dem Indexieren. Liefert die Zahl der neu bestimmten Bilder.
        /// </summary>
        /// <param name="masse">Zählt Grösse und Figuren der neu gerechneten Bilder mit, für den Verlauf.</param>
        public int BestimmeOrdner(
            string ordner,
            IProgress<(int Fertig, int Gesamt)>? fortschritt,
            CancellationToken abbruch,
            BildmassSammler? masse = null)
        {
            HoleHaltungen(WasserzeichenService.SammleBilder(ordner), fortschritt, abbruch, out int neu, speichern: true, nachholen: true, masse);
            return neu;
        }

        /// <summary>
        /// Wie viele Bilder eines Ordners <see cref="BestimmeOrdner"/> noch bearbeiten würde:
        /// ohne Eintrag, mit anderer Grösse oder Änderungszeit, ohne Bildmasse, oder ohne
        /// RTMPose-l, wo es noch fehlt (<see cref="FehltGrossesModell"/>). Dieselbe
        /// Regel wie <see cref="Finde"/> und dieselben Endungen wie
        /// <see cref="WasserzeichenService.SammleBilder"/> — sonst gälte ein Ordner nie als
        /// fertig. Rechnet nichts, liest nur die Begleitdatei. Nur im Hintergrund zu rufen.
        /// </summary>
        /// <param name="bilder">Die Bilder direkt in einem Ordner, mit Grösse und Änderungszeit (UTC-Ticks).</param>
        public int ZaehleFehlende(IReadOnlyList<(string Pfad, long Groesse, long Ticks)> bilder)
        {
            if (bilder.Count == 0)
                return 0;

            // Der Ordnerschlüssel wie bei Finde: FileInfo.DirectoryName, also ohne Schrägstrich am Ende.
            string? ordner = Path.GetDirectoryName(bilder[0].Pfad);
            if (string.IsNullOrEmpty(ordner))
                return 0;

            int fehlend = 0;
            lock (_sperre)
            {
                var map = HoleOrdner(ordner);
                foreach (var b in bilder)
                {
                    string name = Path.GetFileName(b.Pfad);
                    if (!WasserzeichenService.IstSammelBild(name))
                        continue;

                    if (map.TryGetValue(name, out var e)
                        && e.Groesse == b.Groesse
                        && e.Geaendert == b.Ticks
                        && (e.Breite > 0 || e.Unlesbar)
                        && !FehltGrossesModell(e))
                        continue;

                    fehlend++;
                }
            }

            return fehlend;
        }

        /// <summary>
        /// Alle schon gespeicherten Haltungen dieser Ordner mit mindestens einer Figur, allein
        /// aus den Begleitdateien. Ob das Bild noch da und unverändert ist, bleibt offen —
        /// dafür <see cref="NurGueltige"/>. Alle Ordner aufzulisten dauert auf einer
        /// USB-Platte ein Mehrfaches des Lesens, gebraucht wird die Antwort aber nur für die
        /// besten Treffer. Nur im Hintergrund zu rufen.
        /// </summary>
        public Dictionary<string, IReadOnlyList<Haltung>> GespeicherteHaltungen(
            IEnumerable<string> ordnerListe, IProgress<(int Fertig, int Gesamt)>? fortschritt, CancellationToken abbruch)
        {
            var antwort = new Dictionary<string, IReadOnlyList<Haltung>>(StringComparer.OrdinalIgnoreCase);
            JeOrdner(ordnerListe, fortschritt, abbruch, ordner =>
            {
                List<HaltungsEintrag> eintraege;
                lock (_sperre)
                {
                    eintraege = HoleOrdner(ordner).Values.Where(e => e.Personen.Count > 0).ToList();
                }

                var gefunden = eintraege.ConvertAll(e => (Pfad: Path.Combine(ordner, e.Datei), Personen: ZuHaltungen(e)));
                lock (antwort)
                {
                    foreach (var (pfad, personen) in gefunden)
                        antwort[pfad] = personen;
                }
            });
            return antwort;
        }

        /// <summary>
        /// Lässt von den Treffern nur die übrig, deren gespeicherte Haltung noch zur Datei
        /// passt (vorhanden, Grösse und Änderungszeit gleich). Die Reihenfolge bleibt.
        /// </summary>
        public List<(string Path, float Score)> NurGueltige(IReadOnlyList<(string Path, float Score)> treffer, CancellationToken abbruch)
            => treffer
                .AsParallel().AsOrdered().WithDegreeOfParallelism(PlattenLeser).WithCancellation(abbruch)
                .Where(t => new FileInfo(t.Path) is { Exists: true } info && Finde(info) is not null)
                .ToList();

        /// <summary>
        /// Die Ordner, in denen mindestens einem Bild noch ein gültiger Eintrag fehlt — nach
        /// derselben Regel wie <see cref="ZaehleFehlende"/>, nur ohne die Frage nach RTMPose-l.
        /// Listet jeden Ordner auf. Nur im Hintergrund zu rufen.
        /// </summary>
        public HashSet<string> OrdnerMitLuecken(
            IEnumerable<string> ordnerListe, IProgress<(int Fertig, int Gesamt)>? fortschritt, CancellationToken abbruch)
        {
            var antwort = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            JeOrdner(ordnerListe, fortschritt, abbruch, ordner =>
            {
                try
                {
                    foreach (var info in new DirectoryInfo(ordner).EnumerateFiles())
                    {
                        if (!WasserzeichenService.IstSammelBild(info.Name)
                            || Finde(info, ordner) is { } e && (e.Breite > 0 || e.Unlesbar))
                            continue;

                        lock (antwort)
                        {
                            antwort.Add(ordner);
                        }

                        return;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
                {
                    // Ordner nicht lesbar: übergehen.
                }
            });
            return antwort;
        }

        /// <summary>
        /// So viele Ordner gleichzeitig. Die Zeit geht fast ganz auf das Warten auf die Platte;
        /// vier Leser holen aus ihr spürbar mehr heraus als einer, acht nicht mehr als vier.
        /// </summary>
        private const int PlattenLeser = 4;

        /// <summary>Ruft <paramref name="arbeit"/> für jeden Ordner, dessen Begleitdatei dann schon geladen ist.</summary>
        private void JeOrdner(
            IEnumerable<string> ordnerListe, IProgress<(int Fertig, int Gesamt)>? fortschritt, CancellationToken abbruch, Action<string> arbeit)
        {
            var alle = ordnerListe.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var meldeSperre = new object();
            int fertig = 0;
            Parallel.ForEach(
                Partitioner.Create(alle, EnumerablePartitionerOptions.NoBuffering),
                new ParallelOptions { MaxDegreeOfParallelism = PlattenLeser, CancellationToken = abbruch },
                ordner =>
                {
                    LadeOrdnerVoraus(ordner);
                    arbeit(ordner);
                    lock (meldeSperre)
                    {
                        fortschritt?.Report((++fertig, alle.Count));
                    }
                });
        }

        /// <param name="frisch">True, wenn der Eintrag eben erst durchs Netz gerechnet wurde, nicht aus der Begleitdatei stammt.</param>
        private static List<Haltung> ZuHaltungen(HaltungsEintrag eintrag, bool frisch = false)
        {
            float breite, hoehe;
            lock (eintrag)
            {
                breite = eintrag.Breite;
                hoehe = eintrag.Hoehe;
            }

            return eintrag.Personen
                .Select((p, i) => Haltung.AusGespeichert(p, breite, hoehe,
                    i < eintrag.Tiere.Count ? eintrag.Tiere[i] : null,
                    i < eintrag.Gesprungen.Count ? eintrag.Gesprungen[i].Select(g => (g.Punkt, g.Sprung)).ToList() : null,
                    i < eintrag.Modelle.Count && eintrag.Modelle[i] == "l", frisch))
                .ToList();
        }

        /// <summary>Trägt die Bildmasse aus dem Dateikopf nach; false, wenn er nicht lesbar ist.</summary>
        private static bool ErgaenzeSeiten(string pfad, HaltungsEintrag eintrag)
        {
            var (b, h) = WpfImaging.LiesAbmessungen(pfad);
            if (b <= 0 || h <= 0)
                return false;

            float bezug = Math.Max(b, h);
            lock (eintrag)
            {
                eintrag.Breite = MathF.Round(b / bezug, 4);
                eintrag.Hoehe = MathF.Round(h / bezug, 4);
            }

            return true;
        }

        /// <summary>Nur ein Faden schreibt gleichzeitig — sonst stiessen sich zwei an derselben „.neu"-Datei.</summary>
        private readonly object _speicherSperre = new();

        /// <summary>
        /// Ordner mit Haltungen aus Aufrufen ohne Speichern, und solche, deren Schreiben
        /// scheiterte. Nur unter <see cref="_sperre"/>.
        /// </summary>
        private readonly HashSet<string> _offen = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Schreibt, was <see cref="HoleHaltungen"/> mit <c>speichern: false</c> bestimmt
        /// hat, samt den dabei geprüften Personenrahmen. Ist nichts vorgemerkt, schreibt es
        /// nichts — auch nicht die Personenrahmen, die gerade die Haltungsphase des
        /// Indexierens sammelt; die schreibt sie selbst.
        /// </summary>
        public void SpeichereOffene()
        {
            lock (_speicherSperre)
            {
                List<string> ordner;
                lock (_sperre)
                {
                    ordner = _offen.ToList();
                    _offen.Clear();
                }

                if (ordner.Count == 0)
                    return;

                SpeichereAlle(ordner);
                _personen.SpeichereOffene();
            }
        }

        private void SpeichereZwischenstand(HashSet<string> geaendert, object sammelSperre)
        {
            lock (_speicherSperre)
            {
                List<string> ordner;
                lock (sammelSperre)
                {
                    ordner = geaendert.ToList();
                    geaendert.Clear();
                }

                // Auch das Vorgemerkte: Darunter ist, was beim letzten Mal nicht zu
                // schreiben war, weil das Laufwerk weg war.
                lock (_sperre)
                {
                    ordner = ordner.Union(_offen, StringComparer.OrdinalIgnoreCase).ToList();
                    _offen.Clear();
                }

                SpeichereAlle(ordner);
                _personen.SpeichereOffene();
            }
        }

        /// <summary>True, wenn neben m auch RTMPose-l geladen ist.</summary>
        public bool GrossesModellVerfuegbar
        {
            get
            {
                if (!Verfuegbar)
                    return false;
                lock (_sperre)
                {
                    return _erkennerGross is not null;
                }
            }
        }

        /// <summary>
        /// Setzt alle Figuren des Bildes mit RTMPose-l neu, auch die, bei denen m sicher war —
        /// für „Mit RTMPose-l messen", wenn m etwa die Beine einer abgeschnittenen Figur
        /// verloren hat. Das Ergebnis ersetzt den gespeicherten Eintrag; geschrieben wird mit
        /// <see cref="SpeichereOffene"/>. Null, wenn das Bild nicht lesbar ist oder l fehlt.
        /// </summary>
        public IReadOnlyList<Haltung>? MissMitRtmPoseL(string pfad, CancellationToken abbruch)
        {
            if (!GrossesModellVerfuegbar)
                return null;

            var info = new FileInfo(pfad);
            if (!info.Exists)
                return null;

            abbruch.ThrowIfCancellationRequested();
            var eintrag = Pruefe(pfad, info, reihe: false, alleMitRtmPoseL: true);
            abbruch.ThrowIfCancellationRequested();
            if (eintrag is null)
                return null;

            lock (_sperre)
            {
                _offen.Add(info.DirectoryName!);
            }

            return ZuHaltungen(eintrag, frisch: true);
        }

        /// <param name="alleMitRtmPoseL">Jede Figur mit RTMPose-l setzen, nicht nur die unsicheren (<see cref="BrauchtGrossesModell"/>).</param>
        /// <param name="abbruch">
        /// Vor jeder Netzrechnung geprüft. Ein Bild mit mehreren Figuren durchläuft bis zu
        /// einige Dutzend Rechnungen — in der Reihenrechnung mit einem Faden und gesenkter Priorität. Ohne
        /// Prüfung hier wartete ein Abbruch, bis alle gerade laufenden Bilder fertig sind.
        /// </param>
        /// <param name="gelesen">Bekommt im Reihenlauf Abmessung und Grösse der Datei, sobald sie gelesen ist.</param>
        private HaltungsEintrag? Pruefe(
            string pfad,
            FileInfo info,
            bool reihe,
            bool alleMitRtmPoseL = false,
            CancellationToken abbruch = default,
            Action<Dateimass>? gelesen = null)
        {
            // Vor jeder Netzrechnung: abgebrochen? Und im Reihenlauf dem angesehenen Bild den Vortritt lassen.
            void Haltepunkt()
            {
                abbruch.ThrowIfCancellationRequested();
                if (reihe)
                    KlickVorfahrt.Warte(abbruch);
            }

            ImageMatching.Core.RgbImage bild;
            try
            {
                // Im Reihenlauf liest nur ein Faden zugleich von der Platte; ein einzelnes
                // Bild auf Klick stellt sich dort nicht an.
                if (reihe)
                {
                    bild = WpfImaging.LoadRgbNacheinander(pfad, 640, abbruch, out var mass);
                    gelesen?.Invoke(mass);
                }
                else
                {
                    bild = WpfImaging.LoadRgb(pfad, 640);
                }
            }
            catch (Exception ex)
            {
                // info stammt von vor dem Laden: Grösse und Zeit sind die des gescheiterten Stands.
                if (!abbruch.IsCancellationRequested
                    && ImageMatching.Core.UnlesbareDatei.AmInhaltGescheitert(ex, pfad, info.Length, info.LastWriteTimeUtc.Ticks))
                {
                    MerkeUnlesbar(info);
                }

                return null;
            }

            Haltepunkt();
            var rahmen = _personen.HoleRahmen(pfad, bild, reihe);
            if (rahmen is null)
                return null;

            var auswahl = WaehleFiguren(rahmen);

            // Findet YOLOX nichts, das ganze Bild als Rahmen nehmen: Die Figur füllt im
            // Bestand meist fast das ganze Bild, und RTMPose setzt die Punkte dort auch bei
            // stilisierten Figuren, die YOLOX übersieht. Damit ein Bild
            // ohne Person keine erfundene Haltung bekommt, gilt das nur bei genug
            // gesehenen Körperpunkten. Davor kommt der stärkste schwächere Rahmen
            // (SchwacherRahmenAb) dran, mit derselben Punktprüfung. Es gilt der erste, der besteht.
            bool mitPunktpruefung = auswahl.Count == 0;
            if (mitPunktpruefung)
            {
                auswahl.AddRange(rahmen.Where(r => r.Sicherheit >= SchwacherRahmenAb)
                                       .OrderByDescending(r => r.Sicherheit)
                                       .Take(1));
                auswahl.Add(new PersonenFund(0, 0, 1, 1, 0));
            }

            // Gleichzeitige Aufrufe derselben ONNX-Sitzung sind erlaubt — nur den Verweis
            // unter der Sperre holen, gerechnet wird ohne.
            var erkenner = HoleErkenner(reihe);

            // Mit Plugin setzt RTMPose-l jede Figur, und zwar einmal, ohne Spiegelprobe. An 208
            // von Hand korrigierten Figuren lagen so 87 Körperpunkte daneben, mit m und
            // Spiegelprobe 144; l ein zweites Mal im Spiegelbild brachte nichts mehr. Die
            // Spiegelprobe soll vor allem erfundene Beine finden, und die erkennt das
            // Beinmodell. m prüft dann nur noch, ob ein Rahmen zwei Figuren enthält und ob ohne
            // sicheren Rahmen eine Figur da ist: Die Schwellen dafür sind an m gemessen.
            // Fehlt die Datei von l, bleibt es bei m mit Spiegelprobe.
            var gross = HoleGrossenErkenner(reihe);
            bool nurGross = gross is not null && !alleMitRtmPoseL && HaltungsPluginDienst.IstVerfuegbar;

            var figuren = new List<(PersonenFund Rahmen, Koerperpunkt[] Punkte, bool VonGross)>();
            foreach (var r in auswahl)
            {
                Haltepunkt();
                Koerperpunkt[] punkte;
                bool vonGross = nurGross && !mitPunktpruefung;
                try
                {
                    punkte = SetzeIn(vonGross ? gross! : erkenner, bild, r);
                }
                catch
                {
                    continue;
                }

                if (mitPunktpruefung && punkte.Skip(5).Count(p => p.Sicherheit >= PunktSichtbar) < MindestPunkteOhneRahmen)
                    continue;

                figuren.Add((r, punkte, vonGross));
                if (mitPunktpruefung)
                    break;
            }

            // Erst wenn alle Rahmen ihr Skelett haben: Eine Hälfte darf keine Figur sein,
            // die YOLOX schon mit eigenem Rahmen gefunden hat.
            if (!mitPunktpruefung)
            {
                for (int i = figuren.Count - 1; i >= 0; i--)
                {
                    Haltepunkt();
                    if (TeileDoppelfigur(erkenner, bild, figuren[i].Rahmen) is not { } paar)
                        continue;

                    var andere = figuren.Where((_, k) => k != i).Select(f => f.Punkte).ToList();
                    if (andere.Any(a => GleicherKopf(a, paar.Links.Item2) || GleicherKopf(a, paar.Rechts.Item2)))
                        continue;

                    figuren[i] = (paar.Links.Item1, paar.Links.Item2, false);
                    figuren.Insert(i + 1, (paar.Rechts.Item1, paar.Rechts.Item2, false));
                }
            }

            var gezaehlt = figuren.Take(PersonenJeBild).ToList();
            var gesprungen = new List<List<SprungPunkt>>();
            var modelle = new List<string?>();
            ImageMatching.Core.RgbImage? gespiegelt = null;
            for (int i = 0; i < gezaehlt.Count; i++)
            {
                Haltepunkt();
                if (nurGross)
                {
                    // Noch von m sind hier nur geteilte Doppelfiguren und Figuren ohne sicheren Rahmen.
                    string herkunft = "l";
                    if (!gezaehlt[i].VonGross)
                    {
                        try { gezaehlt[i] = (gezaehlt[i].Rahmen, SetzeIn(gross!, bild, gezaehlt[i].Rahmen), true); }
                        catch { herkunft = "m"; }
                    }

                    gesprungen.Add(new List<SprungPunkt>());
                    modelle.Add(herkunft);
                    continue;
                }

                gespiegelt ??= Spiegle(bild);
                var (geprueft, sprung) = Spiegelprobe(erkenner, bild, gespiegelt, gezaehlt[i].Rahmen, gezaehlt[i].Punkte);
                string? modell = null;

                if (gross is not null && (alleMitRtmPoseL || BrauchtGrossesModell(gezaehlt[i].Punkte, sprung)))
                {
                    Haltepunkt();
                    try
                    {
                        var punkteGross = SetzeIn(gross, bild, gezaehlt[i].Rahmen);
                        (geprueft, sprung) = Spiegelprobe(gross, bild, gespiegelt, gezaehlt[i].Rahmen, punkteGross);
                        modell = "l";
                    }
                    catch
                    {
                        // Dann bleibt es beim Ergebnis von m.
                    }
                }

                gezaehlt[i] = (gezaehlt[i].Rahmen, geprueft, modell is not null);
                gesprungen.Add(sprung);
                modelle.Add(modell);
            }

            var personen = new List<List<float>>();
            var tiere = new List<string?>();
            var rahmenListe = new List<float[]>();
            foreach (var (r, punkte, _) in gezaehlt)
            {
                // Auf die längere Bildseite bezogen: unabhängig von der Ladegrösse, und
                // das Seitenverhältnis bleibt erhalten — sonst stimmten die Winkel nicht.
                float bezug = Math.Max(bild.Width, bild.Height);
                var flach = new List<float>(RtmPoseErkenner.Punktzahl * 3);
                foreach (var p in punkte)
                {
                    flach.Add(MathF.Round(p.X / bezug, 4));
                    flach.Add(MathF.Round(p.Y / bezug, 4));
                    flach.Add(MathF.Round(p.Sicherheit, 3));
                }

                personen.Add(flach);
                tiere.Add(r.Tier);
                rahmenListe.Add(new[] { MathF.Round(r.X, 4), MathF.Round(r.Y, 4), MathF.Round(r.Breite, 4), MathF.Round(r.Hoehe, 4) });
            }

            var eintrag = new HaltungsEintrag
            {
                Datei = info.Name,
                Groesse = info.Length,
                Geaendert = info.LastWriteTimeUtc.Ticks,
                Breite = MathF.Round(bild.Width / (float)Math.Max(bild.Width, bild.Height), 4),
                Hoehe = MathF.Round(bild.Height / (float)Math.Max(bild.Width, bild.Height), 4),
                Personen = personen,
                Tiere = tiere,
                Rahmen = rahmenListe,
                Gesprungen = gesprungen,
                Modelle = modelle,
            };

            lock (_sperre)
            {
                HoleOrdner(info.DirectoryName!)[info.Name] = eintrag;
            }

            return eintrag;
        }

        /// <summary>
        /// Ab diesem Sprung zwischen Bild und Spiegelbild, in Rumpflängen, gilt ein Punkt als
        /// geraten; echte Punkte springen typisch um 0,02–0,03.
        /// </summary>
        private const float SpiegelSprungAb = 0.25f;

        /// <summary>Unter dieser mittleren Sicherheit der 12 Körperpunkte gilt eine Figur von RTMPose-m als unsicher.</summary>
        private const float GrossesModellUnter = 0.55f;

        /// <summary>
        /// Zweite Stufe: RTMPose-m setzt jede Figur zuerst; springt dabei ein Punkt in der
        /// Spiegelprobe oder ist m im Mittel unsicher (<see cref="GrossesModellUnter"/>), setzt
        /// RTMPose-l sie neu, und dessen Punkte gelten. l sieht die Figur mit der anderthalbfachen
        /// Eingangsauflösung und erfindet seltener Glieder — etwa Beine einer Figur, die im
        /// Wasser sitzt. Die Regel ruft l bei rund der Hälfte der Figuren. Mit Haltungs-Plugin
        /// gilt sie nicht, dort setzt l jede Figur (<see cref="Pruefe"/>).
        /// </summary>
        private static bool BrauchtGrossesModell(Koerperpunkt[] punkte, List<SprungPunkt> gesprungen)
        {
            if (gesprungen.Count > 0)
                return true;

            float summe = 0;
            for (int k = 5; k < RtmPoseErkenner.Punktzahl; k++)
                summe += punkte[k].Sicherheit;
            return summe / (RtmPoseErkenner.Punktzahl - 5) < GrossesModellUnter;
        }

        /// <summary>
        /// Hat RTMPose-m in diesem Eintrag eine Figur allein gesetzt? Solche Einträge rechnet
        /// die Haltungsphase mit RTMPose-l nach, auch wenn m sicher war: Sonst vergliche
        /// „Ähnliche Form" Linien aus zwei Modellen, und ein neu indexierter Ordner behielte
        /// die ungenaueren. Figuren, an denen l gescheitert ist, tragen „m" und bleiben. Nur
        /// mit Plugin, und nur, wenn l da ist — sonst fehlte es nach jedem Lauf wieder.
        /// </summary>
        private bool FehltGrossesModell(HaltungsEintrag eintrag)
        {
            for (int i = 0; i < eintrag.Personen.Count; i++)
            {
                if (i < eintrag.Modelle.Count && eintrag.Modelle[i] is not null)
                    continue;

                return HaltungsPluginDienst.IstVerfuegbar && GrossesModellVerfuegbar;
            }

            return false;
        }

        /// <summary>COCO-Punkt → derselbe Punkt der anderen Körperseite.</summary>
        private static readonly int[] SeitenTausch = { 0, 2, 1, 4, 3, 6, 5, 8, 7, 10, 9, 12, 11, 14, 13, 16, 15 };

        /// <summary>Das Bild waagrecht gespiegelt.</summary>
        private static ImageMatching.Core.RgbImage Spiegle(ImageMatching.Core.RgbImage bild)
        {
            int w = bild.Width, h = bild.Height;
            var quelle = bild.Pixels;
            var ziel = new byte[quelle.Length];
            for (int y = 0; y < h; y++)
            {
                int zeile = y * w * 3;
                for (int x = 0; x < w; x++)
                    Buffer.BlockCopy(quelle, zeile + x * 3, ziel, zeile + (w - 1 - x) * 3, 3);
            }

            return new ImageMatching.Core.RgbImage(w, h, ziel);
        }

        /// <summary>
        /// Spiegelprobe: RTMPose setzt die Figur ein zweites Mal im gespiegelten Bild. Was es
        /// sieht, landet dort an derselben Stelle; was es rät, meist woanders — besonders
        /// Beine, die der Bildausschnitt nicht mehr deutlich zeigt.
        ///
        /// Ab <see cref="SpiegelSprungAb"/> Rumpflängen Abstand bleibt der Punkt, wie er war,
        /// und wird als gesprungen gemeldet; <see cref="Haltung"/> zählt ihn dann als nicht
        /// gesehen. Darunter gilt die Mitte beider Lagen — das glättet das Zittern des
        /// Modells. Die Sicherheit bleibt die des ersten Durchlaufs. Bezug ist die
        /// Rumpflänge, ohne sicheren Rumpf ein Drittel der Rahmenhöhe. Der Kopf (Punkte 0–4)
        /// bleibt unberührt.
        /// </summary>
        private static (Koerperpunkt[] Punkte, List<SprungPunkt> Gesprungen) Spiegelprobe(
            RtmPoseErkenner erkenner, ImageMatching.Core.RgbImage bild, ImageMatching.Core.RgbImage gespiegelt,
            PersonenFund r, Koerperpunkt[] punkte)
        {
            var gesprungen = new List<SprungPunkt>();
            Koerperpunkt[] spiegel;
            try
            {
                spiegel = SetzeIn(erkenner, gespiegelt, r with { X = 1 - r.X - r.Breite });
            }
            catch
            {
                return (punkte, gesprungen);
            }

            float bezug;
            if (punkte[5].Sicherheit >= PunktSichtbar && punkte[6].Sicherheit >= PunktSichtbar
                && punkte[11].Sicherheit >= PunktSichtbar && punkte[12].Sicherheit >= PunktSichtbar)
            {
                float dx = (punkte[5].X + punkte[6].X - punkte[11].X - punkte[12].X) / 2;
                float dy = (punkte[5].Y + punkte[6].Y - punkte[11].Y - punkte[12].Y) / 2;
                bezug = MathF.Sqrt(dx * dx + dy * dy);
            }
            else
            {
                bezug = r.Hoehe * bild.Height / 3f;
            }

            bezug = Math.Max(bezug, 1f);

            var ergebnis = (Koerperpunkt[])punkte.Clone();
            for (int k = 5; k < punkte.Length && k < spiegel.Length; k++)
            {
                var g = spiegel[SeitenTausch[k]];
                float gx = bild.Width - 1 - g.X, gy = g.Y;
                float dx = punkte[k].X - gx, dy = punkte[k].Y - gy;
                float sprung = MathF.Sqrt(dx * dx + dy * dy) / bezug;

                if (punkte[k].Sicherheit >= PunktSichtbar && sprung >= SpiegelSprungAb)
                    gesprungen.Add(new SprungPunkt { Punkt = k, Sprung = MathF.Round(sprung, 2) });
                else
                    ergebnis[k] = new Koerperpunkt((punkte[k].X + gx) / 2, (punkte[k].Y + gy) / 2, punkte[k].Sicherheit);
            }

            return (ergebnis, gesprungen);
        }

        /// <summary>Körperpunkte im Rahmen <paramref name="r"/> (relativ zur Bildgrösse).</summary>
        private static Koerperpunkt[] SetzeIn(RtmPoseErkenner erkenner, ImageMatching.Core.RgbImage bild, PersonenFund r)
            => erkenner.Setze(bild,
                r.X * bild.Width, r.Y * bild.Height,
                (r.X + r.Breite) * bild.Width, (r.Y + r.Hoehe) * bild.Height);

        /// <summary>Erst ab diesem Verhältnis Breite zu Höhe (in Bildpunkten) wird ein Rahmen auf zwei Figuren geprüft.</summary>
        private const float DoppelfigurAbBreite = 0.55f;

        /// <summary>Jede Hälfte reicht über die Mitte hinaus: Umarmte Figuren greifen ineinander.</summary>
        private const float TeilAnteil = 0.6f;

        /// <summary>Nase und ein Auge müssen so sicher sein — ein „Kopf" im Beinbereich bleibt darunter.</summary>
        private const float KopfSicher = 0.5f;

        /// <summary>
        /// Mindestabstand der beiden Schultermitten, in Rahmenbreiten. Einen Abstand der
        /// Köpfe zu verlangen, wäre falsch: Paare stehen oft Stirn an Stirn oder küssen
        /// sich, ihre Nasen liegen dann 0–0,05 Rahmenbreiten auseinander.
        /// </summary>
        private const float SchulterAbstand = 0.2f;

        /// <summary>Stärker geneigt gilt ein Halbskelett als liegend — bei liegenden Einzelfiguren rät die Beinhälfte einen Körper.</summary>
        private const float HoechsteNeigungGrad = 45f;

        /// <summary>
        /// Zwei Figuren in einem Rahmen trennen. YOLOX umfasst eng stehende oder umarmte
        /// Figuren oft mit einem einzigen Rahmen, auch im Rohausgang ist keine einzelne
        /// dabei. RTMPose setzt darin ein Mischskelett: Kopf von der einen, Schultern
        /// verteilt auf beide.
        ///
        /// Geprüft wird darum ein breiter Rahmen in seiner linken und rechten Hälfte (je
        /// <see cref="TeilAnteil"/>). Zwei Figuren sind es, wenn beide Hälften einen sicheren
        /// Kopf über ihren Schultern zeigen, aufrecht stehen und ihre Schultermitten
        /// deutlich auseinanderliegen. Liefert sonst null — dann gilt der ganze Rahmen.
        /// Liegende und sehr eng stehende Paare behalten den gemeinsamen Rahmen.
        /// </summary>
        private static ((PersonenFund, Koerperpunkt[]) Links, (PersonenFund, Koerperpunkt[]) Rechts)? TeileDoppelfigur(
            RtmPoseErkenner erkenner, ImageMatching.Core.RgbImage bild, PersonenFund r)
        {
            if (r.Breite * bild.Width < DoppelfigurAbBreite * r.Hoehe * bild.Height)
                return null;

            var links = r with { Breite = r.Breite * TeilAnteil };
            var rechts = r with { X = r.X + r.Breite * (1 - TeilAnteil), Breite = r.Breite * TeilAnteil };

            Koerperpunkt[] pl, pr;
            try
            {
                pl = SetzeIn(erkenner, bild, links);
                pr = SetzeIn(erkenner, bild, rechts);
            }
            catch
            {
                return null;
            }

            if (!Aufrecht(pl, bild) || !Aufrecht(pr, bild))
                return null;

            float schultern = MathF.Abs((pl[5].X + pl[6].X) / 2 - (pr[5].X + pr[6].X) / 2);
            if (schultern < SchulterAbstand * r.Breite * bild.Width)
                return null;

            return ((links, pl), (rechts, pr));
        }

        /// <summary>
        /// Zeigen zwei Skelette denselben Kopf? Ja, wenn beide Nasen sicher sind und näher
        /// beieinander liegen als der grössere der beiden Augenabstände.
        /// </summary>
        private static bool GleicherKopf(Koerperpunkt[] a, Koerperpunkt[] b)
        {
            if (a[0].Sicherheit < KopfSicher || b[0].Sicherheit < KopfSicher)
                return false;

            float augen = Math.Max(MathF.Abs(a[1].X - a[2].X), MathF.Abs(b[1].X - b[2].X));
            float dx = a[0].X - b[0].X, dy = a[0].Y - b[0].Y;
            return dx * dx + dy * dy < augen * augen;
        }

        /// <summary>
        /// Sicherer Kopf über beiden gesehenen Schultern, Rumpf (Hüftmitte → Schultermitte)
        /// weniger als <see cref="HoechsteNeigungGrad"/> aus der Senkrechten. Punkte in
        /// Bildpunkten, die Neigung damit unverzerrt.
        /// </summary>
        private static bool Aufrecht(Koerperpunkt[] p, ImageMatching.Core.RgbImage bild)
        {
            if (p[0].Sicherheit < KopfSicher || Math.Max(p[1].Sicherheit, p[2].Sicherheit) < KopfSicher)
                return false;
            if (p[5].Sicherheit < PunktSichtbar || p[6].Sicherheit < PunktSichtbar)
                return false;

            float schulterX = (p[5].X + p[6].X) / 2, schulterY = (p[5].Y + p[6].Y) / 2;
            if (p[0].Y >= schulterY)
                return false;

            float dx = schulterX - (p[11].X + p[12].X) / 2, dy = schulterY - (p[11].Y + p[12].Y) / 2;
            return MathF.Atan2(MathF.Abs(dx), -dy) * 180f / MathF.PI < HoechsteNeigungGrad;
        }

        /// <summary>
        /// Die Figuren, deren Haltung bestimmt wird: nach Fläche geordnet, nicht nach
        /// Sicherheit — die Hauptfigur ist die grösste. Nebenfiguren
        /// (<see cref="MindestFlaecheZurHauptfigur"/>) und Teilrahmen derselben Figur
        /// (<see cref="HoechstensUeberdeckt"/>) fallen weg.
        /// </summary>
        private static List<PersonenFund> WaehleFiguren(IEnumerable<PersonenFund> rahmen)
        {
            var kandidaten = rahmen.Where(r => r.Sicherheit >= MindestRahmen)
                                   .OrderByDescending(r => r.Breite * r.Hoehe)
                                   .ToList();

            var auswahl = new List<PersonenFund>();
            if (kandidaten.Count == 0)
                return auswahl;

            float groesste = kandidaten[0].Breite * kandidaten[0].Hoehe;
            foreach (var r in kandidaten)
            {
                if (auswahl.Count >= PersonenJeBild)
                    break;

                // Absteigend geordnet: Ab hier sind alle weiteren noch kleiner.
                if (r.Breite * r.Hoehe < groesste * MindestFlaecheZurHauptfigur)
                    break;

                if (auswahl.Any(a => Ueberdeckung(r, a) > HoechstensUeberdeckt))
                    continue;

                auswahl.Add(r);
            }

            return auswahl;
        }

        /// <summary>Welcher Teil der Fläche von <paramref name="teil"/> in <paramref name="ganz"/> liegt (0…1).</summary>
        private static float Ueberdeckung(PersonenFund teil, PersonenFund ganz)
        {
            float b = Math.Min(teil.X + teil.Breite, ganz.X + ganz.Breite) - Math.Max(teil.X, ganz.X);
            float h = Math.Min(teil.Y + teil.Hoehe, ganz.Y + ganz.Hoehe) - Math.Max(teil.Y, ganz.Y);
            if (b <= 0 || h <= 0)
                return 0;

            return b * h / Math.Max(teil.Breite * teil.Hoehe, 1e-6f);
        }

        /// <summary>
        /// Vermerkt eine Datei, die sich nicht als Bild laden liess (leer, abgebrochener
        /// Download). Bis sich Grösse oder Zeit ändern, überspringen Lauf und Abgleich sie;
        /// sonst gälte ihr Ordner nie als fertig, und jeder Lauf versuchte sie erneut.
        /// Ältere Fassungen kennen den Vermerk nicht und sehen einen Eintrag ohne Personen
        /// und ohne Bildmasse — für sie bleibt die Datei fehlend wie bisher.
        /// </summary>
        private void MerkeUnlesbar(FileInfo info)
        {
            var eintrag = new HaltungsEintrag
            {
                Datei = info.Name,
                Groesse = info.Length,
                Geaendert = info.LastWriteTimeUtc.Ticks,
                Unlesbar = true,
            };

            lock (_sperre)
            {
                HoleOrdner(info.DirectoryName!)[info.Name] = eintrag;
            }
        }

        private HaltungsEintrag? Finde(FileInfo info) => Finde(info, info.DirectoryName!);

        private HaltungsEintrag? Finde(FileInfo info, string ordner)
        {
            lock (_sperre)
            {
                return HoleOrdner(ordner).TryGetValue(info.Name, out var e)
                       && e.Groesse == info.Length
                       && e.Geaendert == info.LastWriteTimeUtc.Ticks
                    ? e
                    : null;
            }
        }

        /// <summary>Nur unter <see cref="_sperre"/>.</summary>
        private Dictionary<string, HaltungsEintrag> HoleOrdner(string ordner)
        {
            if (_ordner.TryGetValue(ordner, out var map))
                return map;

            map = LiesOrdner(ordner);
            if (map is null)
                return new Dictionary<string, HaltungsEintrag>(StringComparer.OrdinalIgnoreCase);

            _ordner[ordner] = map;
            return map;
        }

        /// <summary>
        /// Liest die Begleitdatei eines Ordners ausserhalb der Sperre ein, damit mehrere
        /// Ordner gleichzeitig laden und ein Klick nicht auf die Platte wartet. Hat
        /// inzwischen ein anderer Faden den Ordner geladen, gilt dessen Stand: Er kann schon
        /// neue Haltungen enthalten.
        /// </summary>
        private void LadeOrdnerVoraus(string ordner)
        {
            lock (_sperre)
            {
                if (_ordner.ContainsKey(ordner))
                    return;
            }

            var map = LiesOrdner(ordner);
            if (map is null)
                return;

            lock (_sperre)
            {
                _ordner.TryAdd(ordner, map);
            }
        }

        /// <summary>
        /// Null, wenn der Ordner gerade nicht zu lesen ist (Laufwerk weg). Das darf nicht als
        /// „keine Haltungen" in den Speicher: Ist das Laufwerk zurück, überschriebe das
        /// nächste Speichern die volle Begleitdatei mit der leeren Fassung.
        /// </summary>
        private static Dictionary<string, HaltungsEintrag>? LiesOrdner(string ordner)
        {
            var map = new Dictionary<string, HaltungsEintrag>(StringComparer.OrdinalIgnoreCase);
            try
            {
                string pfad = Path.Combine(ordner, CacheDateiName);
                if (File.Exists(pfad))
                {
                    using var fs = File.OpenRead(pfad);
                    var datei = JsonSerializer.Deserialize<HaltungsDatei>(fs);
                    // Ältere Fassungen ohne Spiegelprobe: alles neu bestimmen. Die
                    // Personenrahmen liegen in der eigenen Datei und bleiben.
                    if (datei?.Eintraege is not null && datei.Version == DateiFassung)
                        foreach (var e in datei.Eintraege)
                            map[e.Datei] = e;
                }
                else if (!Directory.Exists(ordner))
                {
                    return null;
                }
            }
            catch (IOException)
            {
                return null;
            }
            catch
            {
                // Beschädigte Datei → wie „noch nicht geprüft".
            }

            return map;
        }

        private void SpeichereAlle(IEnumerable<string> ordnerListe)
        {
            foreach (string ordner in ordnerListe)
            {
                List<HaltungsEintrag> eintraege;
                lock (_sperre)
                {
                    // Nie eingelesen heisst: nichts zu schreiben.
                    if (!_ordner.TryGetValue(ordner, out var map))
                        continue;

                    eintraege = map.Values.ToList();
                }

                string ziel = Path.Combine(ordner, CacheDateiName);
                string neu = ziel + ".neu";
                try
                {
                    using (var fs = File.Create(neu))
                        JsonSerializer.Serialize(fs, new HaltungsDatei { Eintraege = eintraege });
                    File.Move(neu, ziel, overwrite: true);
                }
                catch
                {
                    try { File.Delete(neu); } catch { }

                    // Beim nächsten Speichern noch einmal. Im Speicher gelten die Bilder als
                    // erledigt, kein weiterer Lauf rechnete oder schriebe sie sonst.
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

                if (!ReferenceEquals(_erkennerGrossReihe, _erkennerGross))
                    _erkennerGrossReihe?.Dispose();
                _erkennerGrossReihe = null;
                _erkennerGross?.Dispose();
                _erkennerGross = null;
            }
        }

        // Fassung der Begleitdatei: bei jeder Änderung an Erkennung oder Format hochzählen.
        private const int DateiFassung = 11;

        private sealed class HaltungsDatei
        {
            public int Version { get; set; } = DateiFassung;
            public List<HaltungsEintrag> Eintraege { get; set; } = new();
        }

        private sealed class HaltungsEintrag
        {
            public string Datei { get; set; } = "";
            public long Groesse { get; set; }
            public long Geaendert { get; set; }

            /// <summary>
            /// Bildbreite und -höhe bezogen auf die längere Seite (eine davon ist 1), für die
            /// Randprüfung in <see cref="Haltung"/>. 0 bei Einträgen älterer Fassungen — dann aus
            /// dem Dateikopf nachgetragen (<see cref="ErgaenzeSeiten"/>).
            /// </summary>
            public float Breite { get; set; }
            public float Hoehe { get; set; }

            /// <summary>
            /// Die Datei liess sich nicht als Bild laden (<see cref="MerkeUnlesbar"/>). Dann
            /// ohne Personen und ohne Bildmasse. Nur geschrieben, wenn gesetzt.
            /// </summary>
            [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
            public bool Unlesbar { get; set; }

            /// <summary>Je Person 17 × (x, y, Sicherheit), x und y bezogen auf die längere Bildseite.</summary>
            public List<List<float>> Personen { get; set; } = new();

            /// <summary>
            /// Parallel zu <see cref="Personen"/>: die COCO-Tierklasse, wenn YOLOX in diesem
            /// Rahmen eher ein Tier sah (<see cref="PersonenFund.Tier"/>), sonst null.
            /// </summary>
            public List<string?> Tiere { get; set; } = new();

            /// <summary>
            /// Parallel zu <see cref="Personen"/>: der Rahmen der Figur (x, y, Breite, Höhe
            /// relativ zur Bildgrösse); beim Ersatzrahmen „ganzes Bild" (0, 0, 1, 1).
            /// </summary>
            public List<float[]> Rahmen { get; set; } = new();

            /// <summary>
            /// Parallel zu <see cref="Personen"/>: die Punkte, die bei der Spiegelprobe
            /// gesprungen sind (<see cref="Spiegelprobe"/>).
            /// </summary>
            public List<List<SprungPunkt>> Gesprungen { get; set; } = new();

            /// <summary>
            /// Parallel zu <see cref="Personen"/>: „l", wenn die Punkte von RTMPose-l stammen
            /// „m", wenn l an der Figur scheiterte, sonst null (RTMPose-m).
            /// </summary>
            public List<string?> Modelle { get; set; } = new();
        }

        private sealed class SprungPunkt
        {
            /// <summary>COCO-Index des Körperpunkts.</summary>
            public int Punkt { get; set; }

            /// <summary>Abstand zwischen Bild und Spiegelbild, in Rumpflängen.</summary>
            public float Sprung { get; set; }
        }
    }

    /// <summary>
    /// Wie stark Rumpf (samt Blickrichtung), Arme und Beine in
    /// <see cref="Haltung.Aehnlichkeit(Haltung, Haltung, HaltungsGewichte)"/> eingehen —
    /// Faktoren auf die festen Grundgewichte, 1 = unverändert, 0 = zählt nicht. Der Kopf
    /// und die Körperhaltung (steht, sitzt, kniet, Knie angezogen, liegt) bleiben fest.
    /// Beispiel: Arme auf 0, und eine sitzende Figur mit den Armen vor dem Körper findet
    /// dieselbe Sitzhaltung mit hängenden oder erhobenen Armen.
    ///
    /// <paramref name="Bildstelle"/> ist kein Faktor auf ein Grundgewicht, sondern schaltet
    /// eine eigene Stufe zu (0 = aus): Wie genau die Figur an derselben Stelle des Bildes
    /// steht — siehe <see cref="Haltung"/>, BildstelleGleich. Ebenso
    /// <paramref name="Perspektive"/>: ob die Figur von derselben Seite gesehen wird und
    /// nicht als Spiegelbild — siehe SeiteGleich.
    ///
    /// <paramref name="Winkel"/> ist wieder ein Faktor auf ein Grundgewicht: ob die Figur
    /// von oben, gerade oder von unten aufgenommen ist — siehe AufnahmewinkelGleich.
    /// </summary>
    public readonly record struct HaltungsGewichte(
        float Rumpf, float Arme, float Beine, float Bildstelle = 0f, float Perspektive = 0f, float Winkel = 1f)
    {
        public static HaltungsGewichte Standard => new(1f, 1f, 1f);
    }

    /// <summary>
    /// Die Haltung einer Person, verglichen über die Richtung ihrer Glieder.
    ///
    /// Zehn Strecken: Rumpf (Hüftmitte → Schultermitte), Kopf (Schultermitte → Nase), je
    /// Seite Ober- und Unterarm, Ober- und Unterschenkel. Verglichen wird ihre Richtung im
    /// Bild, nicht relativ zum Rumpf — eine liegende Figur ist eine andere Haltung als eine
    /// stehende. Dazu die Länge im Verhältnis zum Rumpf: Ein Oberschenkel, der auf den
    /// Betrachter zeigt (frontal sitzend), ist kurz, auch wenn seine Richtung der eines
    /// stehenden Beins gleicht.
    ///
    /// Zwei Eigengewichtungen fangen unsichere Strecken ab: Eine zum Betrachter hin
    /// verkürzte Strecke zählt mehr über ihre Länge als über ihre Richtung
    /// (<see cref="RichtungVollAb"/>), und ein knapp gesehener Punkt zählt anteilig statt
    /// ganz oder gar nicht (<see cref="SichtUnten"/>).
    ///
    /// Eine Strecke, die nur auf einem der beiden Bilder zu sehen ist, zählt halb als
    /// Fehler: So trennt sich ein Brustbild von einer ganzen Figur. Verglichen wird auch
    /// gespiegelt — links und rechts getauscht —, es gilt das bessere.
    ///
    /// Dazu die Blickrichtung (<see cref="Blickrichtung"/>): Eine Rückenansicht hat
    /// dieselben Gliedrichtungen wie das Spiegelbild einer Vorderansicht, über die
    /// Spiegelung allein wären beide gleich. Gemessen: Zu einer sitzenden Figur von hinten
    /// kämen sonst frontal sitzende Figuren vor die Rückenansichten.
    /// </summary>
    public sealed class Haltung
    {
        private readonly float[] _x = new float[17];
        private readonly float[] _y = new float[17];
        private readonly float[] _s = new float[17];

        private readonly List<int> _amRandVerworfen = new();

        /// <summary>Knie, an denen der Oberschenkel aus dem Bild läuft — siehe <see cref="VerwirfGestauchteBeine"/>.</summary>
        private readonly bool[] _amRandAbgeschnitten = new bool[17];

        /// <summary>Bildmasse bezogen auf die längere Seite; 0 = unbekannt.</summary>
        private float _breite, _hoehe;

        private Haltung() { }

        /// <summary>
        /// COCO-Tierklasse („dog", „bird" …), wenn YOLOX in diesem Rahmen eher ein Tier sah;
        /// null bei einer Person. Das Skelett gilt trotzdem — nur ist es keine Person.
        /// </summary>
        public string? Tier { get; private init; }

        /// <summary>True, wenn RTMPose-l die Punkte gesetzt hat, sonst RTMPose-m.</summary>
        public bool VonRtmPoseL { get; private init; }

        /// <summary>
        /// True, wenn die Punkte bei diesem Abruf durchs Netz gerechnet wurden; false, wenn sie
        /// aus der Begleitdatei <see cref="HaltungsService.CacheDateiName"/> stammen.
        /// </summary>
        public bool FrischGemessen { get; private init; }

        /// <param name="breite">Bildbreite bezogen auf die längere Seite; 0 = unbekannt, dann keine Randprüfung.</param>
        /// <param name="hoehe">Bildhöhe ebenso.</param>
        /// <param name="tier">Siehe <see cref="Tier"/>.</param>
        /// <param name="gesprungen">Siehe <see cref="Gesprungen"/>.</param>
        /// <param name="vonRtmPoseL">Siehe <see cref="VonRtmPoseL"/>.</param>
        /// <param name="frischGemessen">Siehe <see cref="FrischGemessen"/>.</param>
        internal static Haltung AusGespeichert(List<float> flach, float breite, float hoehe, string? tier = null,
            IReadOnlyList<(int Punkt, float Sprung)>? gesprungen = null, bool vonRtmPoseL = false, bool frischGemessen = false)
        {
            var h = new Haltung { Tier = tier, VonRtmPoseL = vonRtmPoseL, FrischGemessen = frischGemessen };
            for (int k = 0; k < 17 && k * 3 + 2 < flach.Count; k++)
            {
                h._x[k] = flach[k * 3];
                h._y[k] = flach[k * 3 + 1];
                h._s[k] = flach[k * 3 + 2];
            }

            // Zuerst, denn das Beinmodell braucht die Sicherheiten, wie RTMPose sie geliefert
            // hat. Hier und nicht beim Rechnen der Punkte: So gilt es auch für Haltungen, die
            // schon in der Begleitdatei stehen, und dort bleiben die rohen Werte.
            float[]? beineAusserhalb = breite > 0 && hoehe > 0
                ? HaltungsPluginDienst.BeineAusserhalb(flach, breite, hoehe)
                : null;

            // Vor der Randprüfung: Ein gesprungener Punkt ist schon nicht gesehen und
            // erscheint nicht ein zweites Mal unter den am Rand verworfenen.
            if (gesprungen is not null)
                foreach (var g in gesprungen)
                    if (g.Punkt is >= 0 and < 17)
                    {
                        h._s[g.Punkt] = 0;
                        h._gesprungen.Add(g);
                    }

            h._breite = breite;
            h._hoehe = hoehe;
            if (breite > 0 && hoehe > 0)
                h.VerwirfGestauchteBeine(breite, hoehe);
            if (beineAusserhalb is not null)
            {
                h._beineAusserhalb = beineAusserhalb;
                h.VerwirfBeineAusserhalb(beineAusserhalb, breite, hoehe);
            }

            return h;
        }

        /// <summary>
        /// Körperpunkte, die <see cref="VerwirfGestauchteBeine"/> als erfunden verworfen hat
        /// (Sicherheit auf 0 gesetzt) — für die Anzeige in „Haltung zeigen".
        /// </summary>
        public IReadOnlyList<int> AmRandVerworfen => _amRandVerworfen;

        private readonly List<int> _ausserhalbVerworfen = new();

        /// <summary>
        /// Knie und Knöchel, die laut Haltungs-Plugin ausserhalb des Bildes liegen
        /// (<see cref="VerwirfBeineAusserhalb"/>). Sie zählen als nicht gesehen.
        /// </summary>
        public IReadOnlyList<int> AusserhalbVerworfen => _ausserhalbVerworfen;

        /// <summary>Antwort des Haltungs-Plugins zu dieser Figur; null, wenn es nicht geprüft hat.</summary>
        private float[]? _beineAusserhalb;

        /// <summary>True, wenn das Haltungs-Plugin Knie und Knöchel dieser Figur geprüft hat.</summary>
        public bool BeineVomPluginGeprueft => _beineAusserhalb is not null;

        /// <summary>
        /// Hält das Haltungs-Plugin Knie oder Knöchel <paramref name="k"/> für ausserhalb des
        /// Bildes? Anders als <see cref="AusserhalbVerworfen"/> auch dann, wenn der Punkt schon
        /// aus einem anderen Grund nicht zählt, etwa weil RTMPose selbst unsicher war.
        /// </summary>
        public bool LautPluginAusserhalb(int k) => k is >= 13 and <= 16 && _beineAusserhalb?[k - 13] > 0.5f;

        /// <summary>
        /// Läuft der Oberschenkel zu Knie <paramref name="knie"/> aus dem Bild, und taugt seine
        /// Richtung wenigstens zum Anzeigen? Schliesst anders als <see cref="AmRandAbgeschnitten"/>
        /// auch Knie ein, bei denen RTMPose selbst unsicher war. Deren Richtung liegt öfter
        /// deutlich daneben, darum nur für „Haltung zeigen“ und nicht für den Vergleich.
        /// </summary>
        public bool OberschenkelLaeuftHinaus(int knie)
        {
            if (knie is not (13 or 14))
                return false;
            if (_amRandAbgeschnitten[knie])
                return true;

            return LautPluginAusserhalb(knie)
                   && !_amRandVerworfen.Contains(knie)
                   && !_ausserhalbVerworfen.Contains(knie)
                   && !_gesprungen.Any(g => g.Punkt == knie)
                   && !KnieErfunden(knie - 2, knie, _breite, _hoehe);
        }

        private readonly List<(int Punkt, float Sprung)> _gesprungen = new();

        /// <summary>
        /// Körperpunkte, die bei der Spiegelprobe (<see cref="HaltungsService"/>) gesprungen
        /// sind, mit dem Sprung in Rumpflängen. Sie zählen als nicht gesehen.
        /// </summary>
        public IReadOnlyList<(int Punkt, float Sprung)> Gesprungen => _gesprungen;

        /// <summary>Ein Knie so nah am Bildrand (Anteil der jeweiligen Bildseite) kann dort abgeschnitten sein.</summary>
        private const float RandBand = 0.12f;

        /// <summary>Kürzere Unterschenkel (in Rumpflängen) gelten am Rand als gestaucht — rund 35 % der Volllänge.</summary>
        private const float UnterschenkelGestaucht = 0.29f;

        /// <summary>Kürzere Oberschenkel gelten dann ebenfalls als gestaucht — rund 60 % der Volllänge.</summary>
        private const float OberschenkelGestaucht = 0.49f;

        /// <summary>
        /// RTMPose setzt immer alle 17 Punkte in den Rahmen. Ist die Figur am Bildrand
        /// abgeschnitten (Nahaufnahme bis zur Hüfte), erfindet es die fehlenden Beine und
        /// staucht sie an den Rand, mit Sicherheiten bis 0,7 — stehende und sitzende
        /// Nahaufnahmen sähen dadurch gleich aus.
        ///
        /// Erkennungszeichen: Das Knie liegt im Randstreifen, und der Unterschenkel ist viel
        /// zu kurz. Dann ist der Knöchel erfunden. Ein Knie mitten im Bild, ein
        /// Unterschenkel normaler Länge (stehend bis zum unteren Rand) bleiben unberührt.
        /// Verworfene Punkte zählen als nicht gesehen.
        ///
        /// Ist auch der Oberschenkel zu kurz, läuft er aus dem Bild: Das Knie sitzt dann
        /// irgendwo am Rand, aber die Richtung vom Hüftpunkt dorthin folgt dem sichtbaren
        /// Stück. Das Knie bleibt darum stehen und wird als abgeschnitten markiert — der
        /// Oberschenkel zählt im Vergleich nur mit seiner Richtung
        /// (<see cref="AbgeschnittenSichtbar"/>). Ganz verworfen sähe eine stehende
        /// Nahaufnahme beinlos aus, und jedes Kandidatenbild mit Beinen bekäme denselben
        /// halben Fehler, ob die Figur stand oder mit angewinkelten Beinen sass. Ausnahme:
        /// Endet das Bild schon an der Hüfte, ist auch das Knie erfunden
        /// (<see cref="KnieErfunden"/>).
        ///
        /// Der YOLOX-Rahmen taugt nicht als Gegenprobe („abgeschnitten nur, wo der Rahmen den
        /// Bildrand berührt"): Bei abgeschnittenen Figuren endet er oft deutlich vor dem Bildrand.
        /// </summary>
        private void VerwirfGestauchteBeine(float breite, float hoehe)
        {
            if (!Strecke(0, false, out _, out float rumpf) || rumpf < 1e-4f)
                return;

            foreach (var (huefte, knie, knoechel) in new[] { (11, 13, 15), (12, 14, 16) })
            {
                if (_s[knie] < SichtUnten || !AmRand(knie, breite, hoehe))
                    continue;

                if (Abstand(knie, knoechel) / rumpf >= UnterschenkelGestaucht)
                    continue;

                Verwirf(knoechel, _amRandVerworfen);
                if (Abstand(huefte, knie) / rumpf < OberschenkelGestaucht)
                {
                    if (KnieErfunden(huefte, knie, breite, hoehe))
                        Verwirf(knie, _amRandVerworfen);
                    else
                        _amRandAbgeschnitten[knie] = true;
                }
            }
        }

        /// <summary>
        /// Wie <see cref="VerwirfGestauchteBeine"/>, aber nach dem gelernten Beinmodell des
        /// Plugins. Das findet auch erfundene Beine, die nicht gestaucht am Rand liegen. Beide
        /// Regeln zusammen waren genauer als jede allein.
        ///
        /// Auch hier bleibt ein Knie ausserhalb stehen und zählt nur mit der Richtung des
        /// Oberschenkels: Die trifft RTMPose bei abgeschnittenen Beinen gut (Median 5° daneben).
        /// </summary>
        /// <param name="ausserhalb">Aus <see cref="HaltungsPluginDienst.BeineAusserhalb"/>.</param>
        private void VerwirfBeineAusserhalb(float[] ausserhalb, float breite, float hoehe)
        {
            for (int seite = 0; seite < 2; seite++)
            {
                int huefte = 11 + seite, knie = 13 + seite, knoechel = 15 + seite;
                if (ausserhalb[2 + seite] > 0.5f)
                    Verwirf(knoechel, _ausserhalbVerworfen);

                if (ausserhalb[seite] <= 0.5f || _s[knie] < SichtUnten)
                    continue;

                if (KnieErfunden(huefte, knie, breite, hoehe))
                    Verwirf(knie, _ausserhalbVerworfen);
                else
                    _amRandAbgeschnitten[knie] = true;
            }
        }

        /// <summary>Ab diesem Kosinus zeigt der Oberschenkel zum Rand hin (höchstens 60° daneben).</summary>
        private const float ZeigtZumRandAb = 0.5f;

        /// <summary>
        /// Ein Oberschenkel, der aus dem Bild läuft, zeigt auf den Rand zu. Liegt die Hüfte
        /// schon im selben Randstreifen wie das Knie und der Oberschenkel läuft daran entlang
        /// oder zurück ins Bild, ist das Bild über der Hüfte zu Ende: Das Knie ist dann
        /// ebenso erfunden wie der Knöchel. Typisch bei Brustbildern — RTMPose legt Hüften
        /// und Knie nebeneinander an den unteren Rand. Liegt die Hüfte weiter innen (sitzend,
        /// bis zum Knie im Bild), bleibt das Knie stehen.
        /// </summary>
        private bool KnieErfunden(int huefte, int knie, float breite, float hoehe)
        {
            float laenge = Abstand(huefte, knie);
            if (laenge < 1e-4f)
                return true;

            float dx = (_x[knie] - _x[huefte]) / laenge, dy = (_y[knie] - _y[huefte]) / laenge;
            var hueftSeiten = Randseiten(huefte, breite, hoehe).ToList();
            foreach (var (nx, ny) in Randseiten(knie, breite, hoehe))
            {
                if (hueftSeiten.Contains((nx, ny)) && dx * nx + dy * ny < ZeigtZumRandAb)
                    return true;
            }

            return false;
        }

        /// <summary>Die Bildseiten, in deren Randstreifen Punkt <paramref name="k"/> liegt, als Richtung nach aussen.</summary>
        private IEnumerable<(float Nx, float Ny)> Randseiten(int k, float breite, float hoehe)
        {
            if (_x[k] < RandBand * breite) yield return (-1f, 0f);
            if (breite - _x[k] < RandBand * breite) yield return (1f, 0f);
            if (_y[k] < RandBand * hoehe) yield return (0f, -1f);
            if (hoehe - _y[k] < RandBand * hoehe) yield return (0f, 1f);
        }

        /// <summary>
        /// Läuft der Oberschenkel an Knie <paramref name="k"/> aus dem Bild
        /// (<see cref="VerwirfGestauchteBeine"/>, <see cref="VerwirfBeineAusserhalb"/>)?
        /// </summary>
        public bool AmRandAbgeschnitten(int k) => k is >= 0 and < 17 && _amRandAbgeschnitten[k];

        /// <summary>
        /// Bei einer am Bildrand abgeschnittenen Strecke <paramref name="nr"/>: wie viel von
        /// ihr zu sehen ist (0…1, bezogen auf die Grenze <see cref="RichtungVollAb"/> der
        /// Volllänge). Ihre Länge sagt nichts, ihre Richtung gilt — ein kurzer Stummel aber
        /// nur zu seinem Anteil. Null, wenn die Strecke nicht abgeschnitten ist.
        /// </summary>
        public float? AbgeschnittenSichtbar(int nr, bool spiegeln = false)
        {
            if (nr < 1 || nr >= Strecken.Length)
                return null;

            int nach = Strecken[nr].Nach;
            if (nach < 0 || !_amRandAbgeschnitten[spiegeln ? Gespiegelt(nach) : nach])
                return null;

            if (!Strecke(0, false, out _, out float rumpf) || rumpf < 1e-4f)
                return 0f;

            Strecke(nr, spiegeln, out _, out float laenge);
            return Math.Clamp(laenge / rumpf / (Strecken[nr].Volllaenge * RichtungVollAb), 0f, 1f);
        }

        /// <summary>Liegt Punkt <paramref name="k"/> im Randstreifen einer der vier Bildseiten?</summary>
        private bool AmRand(int k, float breite, float hoehe)
        {
            bool links = _x[k] < RandBand * breite, rechts = breite - _x[k] < RandBand * breite;
            bool oben = _y[k] < RandBand * hoehe, unten = hoehe - _y[k] < RandBand * hoehe;
            return links || rechts || oben || unten;
        }

        private float Abstand(int a, int b)
            => MathF.Sqrt((_x[a] - _x[b]) * (_x[a] - _x[b]) + (_y[a] - _y[b]) * (_y[a] - _y[b]));

        private void Verwirf(int k, List<int> grund)
        {
            if (_s[k] <= 0)
                return;

            _s[k] = 0;
            grund.Add(k);
        }

        /// <summary>
        /// Körperpunkt <paramref name="k"/> (COCO-Reihenfolge, siehe <see cref="RtmPoseErkenner"/>):
        /// Lage bezogen auf die längere Bildseite (0…1) und Sicherheit.
        /// </summary>
        public (float X, float Y, float Sicherheit) Koerperpunkt(int k) => (_x[k], _y[k], _s[k]);

        /// <summary>Anzahl gesehener Körperpunkte ohne Gesicht (Schultern abwärts, höchstens 12).</summary>
        public int SichtbareKoerperpunkte
        {
            get
            {
                int n = 0;
                for (int k = 5; k < 17; k++)
                    if (_s[k] >= HaltungsService.PunktSichtbar)
                        n++;
                return n;
            }
        }

        // Punkt −1 = Schultermitte, −2 = Hüftmitte.
        //
        // Volllaenge: Länge der Strecke im Verhältnis zum Rumpf, wenn sie nicht zum
        // Betrachter hin verkürzt ist (75. Perzentil am Bestand). Beim Rumpf unbenutzt.
        private static readonly (int Von, int Nach, float Gewicht, float Volllaenge)[] Strecken =
        {
            (-2, -1, 2.0f, 1f),      // Rumpf
            (-1, 0, 0.5f, 0.39f),    // Kopf
            (5, 7, 1.0f, 0.64f), (7, 9, 0.75f, 0.52f),       // Arm links
            (6, 8, 1.0f, 0.64f), (8, 10, 0.75f, 0.52f),      // Arm rechts
            (11, 13, 1.5f, 0.82f), (13, 15, 1.0f, 0.82f),    // Bein links
            (12, 14, 1.5f, 0.82f), (14, 16, 1.0f, 0.82f),    // Bein rechts
        };

        /// <summary>Anzeigenamen der <see cref="Strecken"/>, gleiche Reihenfolge.</summary>
        public static IReadOnlyList<string> StreckenNamen { get; } = new[]
        {
            "Rumpf", "Kopf",
            "Oberarm links", "Unterarm links", "Oberarm rechts", "Unterarm rechts",
            "Oberschenkel links", "Unterschenkel links", "Oberschenkel rechts", "Unterschenkel rechts",
        };

        /// <summary>
        /// COCO-Punkte der Strecke <paramref name="nr"/>; Schulter- und Hüftmitte als ihre
        /// beiden Seitenpunkte.
        /// </summary>
        public static int[] StreckenPunkte(int nr)
        {
            var punkte = new List<int>();
            foreach (int k in new[] { Strecken[nr].Von, Strecken[nr].Nach })
            {
                if (k == -1)
                    punkte.AddRange(new[] { 5, 6 });
                else if (k == -2)
                    punkte.AddRange(new[] { 11, 12 });
                else
                    punkte.Add(k);
            }

            return punkte.ToArray();
        }

        /// <summary>
        /// Länge der Strecke <paramref name="nr"/> (Index in <see cref="StreckenNamen"/>)
        /// in Rumpflängen und bezogen auf die Grenze, ab der ihre Richtung im Vergleich voll
        /// zählt (<see cref="RichtungVollAb"/>). Unter 1 ist sie zum Betrachter hin
        /// verkürzt. Null, wenn Strecke oder Rumpf nicht gesehen sind oder die Strecke am
        /// Bildrand abgeschnitten ist (dann ist ihre Länge unbekannt).
        /// </summary>
        public (float Rumpflaengen, float Vertrauen)? StreckenVerkuerzung(int nr)
        {
            if (nr < 1 || nr >= Strecken.Length
                || AbgeschnittenSichtbar(nr) is not null
                || !Strecke(0, false, out _, out float rumpf) || rumpf < 1e-4f
                || !Strecke(nr, false, out _, out float laenge))
                return null;

            float rl = laenge / rumpf;
            return (rl, rl / (Strecken[nr].Volllaenge * RichtungVollAb));
        }

        /// <summary>
        /// Ab diesem Anteil der <c>Volllaenge</c> gilt die Richtung einer Strecke voll;
        /// darunter zählt sie linear weniger und die Länge entsprechend mehr. Ein
        /// Oberschenkel, der fast auf den Betrachter zeigt, ist im Bild ein paar Pixel lang
        /// — seine Richtung ist dann Zufall, seine Kürze dagegen die eigentliche Aussage.
        /// </summary>
        private const float RichtungVollAb = 0.5f;

        /// <summary>
        /// Weiche Sichtbarkeit: Unter <see cref="SichtUnten"/> gilt ein Punkt als nicht
        /// gesehen, ab <see cref="SichtOben"/> als gesehen, dazwischen anteilig. Mit der harten
        /// Grenze <see cref="HaltungsService.PunktSichtbar"/> gälte dasselbe knapp sichtbare
        /// Bein auf einem Bild als erkannt und auf dem nächsten als fehlend.
        /// </summary>
        private const float SichtUnten = 0.2f, SichtOben = 0.5f;

        private static float Anwesenheit(float sicherheit)
            => Math.Clamp((sicherheit - SichtUnten) / (SichtOben - SichtUnten), 0f, 1f);

        /// <summary>Weiche Sichtbarkeit eines Punkts (0…1); bei Schulter- und Hüftmitte die schwächere Seite.</summary>
        private float PunktAnwesenheit(int k, bool spiegeln)
        {
            if (k < 0)
            {
                int a = k == -1 ? 5 : 11;
                return Math.Min(PunktAnwesenheit(a, spiegeln), PunktAnwesenheit(a + 1, spiegeln));
            }

            return Anwesenheit(_s[spiegeln ? Gespiegelt(k) : k]);
        }

        /// <summary>Weiche Sichtbarkeit einer Strecke: das schwächere Ende.</summary>
        private float StreckenAnwesenheit(int nr, bool spiegeln)
        {
            var (von, nach, _, _) = Strecken[nr];
            return Math.Min(PunktAnwesenheit(von, spiegeln), PunktAnwesenheit(nach, spiegeln));
        }

        /// <summary>Punktnummer nach dem Tausch von links und rechts.</summary>
        private static int Gespiegelt(int k) => k switch
        {
            <= 0 => k,
            _ => k % 2 == 1 ? k + 1 : k - 1,
        };

        private bool Punkt(int k, bool spiegeln, out float x, out float y)
        {
            if (k < 0)
            {
                int a = k == -1 ? 5 : 11;
                bool ok = Punkt(a, spiegeln, out float x1, out float y1) & Punkt(a + 1, spiegeln, out float x2, out float y2);
                x = (x1 + x2) / 2;
                y = (y1 + y2) / 2;
                return ok;
            }

            int i = spiegeln ? Gespiegelt(k) : k;
            x = spiegeln ? -_x[i] : _x[i];
            y = _y[i];
            return _s[i] >= HaltungsService.PunktSichtbar;
        }

        private bool Strecke(int nr, bool spiegeln, out float winkel, out float laenge)
        {
            var (von, nach, _, _) = Strecken[nr];
            bool ok = Punkt(von, spiegeln, out float x0, out float y0) & Punkt(nach, spiegeln, out float x1, out float y1);
            winkel = MathF.Atan2(y1 - y0, x1 - x0);
            laenge = MathF.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            return ok;
        }

        /// <summary>
        /// Ähnlichkeit 0…1 (1 = gleiche Haltung), oder null, wenn weniger als drei Strecken
        /// auf beiden Bildern zu sehen sind — dann lässt sich nichts sagen.
        /// </summary>
        public static float? Aehnlichkeit(Haltung a, Haltung b)
            => Aehnlichkeit(a, b, HaltungsGewichte.Standard);

        /// <summary>
        /// Wie <see cref="Aehnlichkeit(Haltung, Haltung)"/>, mit eigener Gewichtung von Rumpf,
        /// Armen und Beinen. Die Mindestzahl gemeinsamer Strecken zählt ungewichtet: Sie
        /// sagt, ob die Erkennung genug hergibt, nicht, worauf es beim Vergleich ankommt.
        /// So bleibt die Menge vergleichbarer Bilder beim Verstellen der Gewichte gleich.
        ///
        /// Zeigt die Anfrage <paramref name="a"/> die Richtung der Oberschenkel
        /// (<see cref="Hueftwinkel"/>) und der Kandidat <paramref name="b"/> nicht, ist er
        /// nicht vergleichbar: Ob er steht oder sitzt, bleibt offen. Halb gewertet würde
        /// eine an den Oberschenkeln abgeschnittene stehende Figur mitten zwischen die
        /// sitzenden rücken.
        /// </summary>
        public static float? Aehnlichkeit(Haltung a, Haltung b, HaltungsGewichte gewichte)
        {
            if (a.Hueftwinkel() is not null && b.Hueftwinkel() is null)
                return null;

            float? gerade = Vergleiche(a, b, spiegeln: false, gewichte);
            float? gespiegelt = Vergleiche(a, b, spiegeln: true, gewichte);
            float? fein = gerade is null ? gespiegelt
                : gespiegelt is null ? gerade
                : Math.Max(gerade.Value, gespiegelt.Value);

            return fein is float f ? Stufenwertung(a, b, f, SeiteGleich(gerade, gespiegelt), gewichte) : null;
        }

        /// <summary>So viel zählt eine Figur der Anfrage, zu der das andere Bild kein Gegenstück zeigt.</summary>
        private const float OhneGegenstueck = 0.3f;

        /// <summary>
        /// Ähnlichkeit eines Bildes zu allen Figuren der Anfrage: Jede bekommt ihr eigenes
        /// Gegenstück (keine Figur des Bildes zählt doppelt), es gilt die Zuordnung mit der
        /// höchsten Summe und davon das Mittel. Eine Figur ohne Gegenstück zählt mit
        /// <see cref="OhneGegenstueck"/>: Ein Bild mit nur einer passenden Figur kommt so
        /// hinter die Bilder, auf denen alle passen, fällt aber nicht heraus — oft ist die
        /// zweite Person nur nicht erkannt. Weitere Figuren im Bild stören nicht.
        ///
        /// Bei einer einzigen Figur ist das die Ähnlichkeit zur ähnlichsten im Bild. Null,
        /// wenn sich keine vergleichen lässt.
        /// </summary>
        public static float? Aehnlichkeit(IReadOnlyList<Haltung> anfrage, IReadOnlyList<Haltung> bild, HaltungsGewichte gewichte)
        {
            if (anfrage.Count == 1)
            {
                float? beste = null;
                foreach (var figur in bild)
                    if (Aehnlichkeit(anfrage[0], figur, gewichte) is float w && (beste is null || w > beste))
                        beste = w;
                return beste;
            }

            var werte = new float?[anfrage.Count, bild.Count];
            bool vergleichbar = false;
            for (int i = 0; i < anfrage.Count; i++)
                for (int k = 0; k < bild.Count; k++)
                    vergleichbar |= (werte[i, k] = Aehnlichkeit(anfrage[i], bild[k], gewichte)) is not null;

            return vergleichbar ? BesteZuordnung(werte, 0, 0) / anfrage.Count : null;
        }

        /// <summary>Höchste Summe ab Figur <paramref name="i"/>; <paramref name="vergeben"/> = Bitmaske der schon zugeordneten Figuren des Bildes.</summary>
        private static float BesteZuordnung(float?[,] werte, int i, int vergeben)
        {
            if (i == werte.GetLength(0))
                return 0f;

            float beste = OhneGegenstueck + BesteZuordnung(werte, i + 1, vergeben);
            for (int k = 0; k < werte.GetLength(1); k++)
                if ((vergeben & (1 << k)) == 0 && werte[i, k] is float w)
                    beste = MathF.Max(beste, w + BesteZuordnung(werte, i + 1, vergeben | (1 << k)));
            return beste;
        }

        /// <summary>
        /// So weit muss der gerade Feinvergleich vor dem gespiegelten liegen (oder dahinter),
        /// damit die Seite sicher gleich (oder sicher vertauscht) gilt; frontal gesehene
        /// Figuren liegen um 0.
        /// </summary>
        private const float SeiteSicherAb = 0.10f;

        /// <summary>
        /// Wird die Figur von derselben Seite gesehen? Kopf links und Beine rechts im Bild ist
        /// eine andere Perspektive als das Spiegelbild, auch wenn die Haltung gleich ist. Der
        /// übrige Vergleich nimmt immer das Bessere aus gerade und gespiegelt; hier zählt,
        /// welches besser war: 1 = gerade sicher besser, 0 = gespiegelt sicher besser, 0,5 =
        /// unentschieden (frontal). Null, wenn eine der beiden Richtungen nichts hergibt.
        /// Von oben oder von unten beurteilt <see cref="AufnahmewinkelGleich"/>; weder CLIP
        /// („from below" gegen „from above") noch Kopf- gegen Beinlänge trennen das.
        /// </summary>
        private static float? SeiteGleich(float? gerade, float? gespiegelt)
            => gerade is float g && gespiegelt is float s
                ? Math.Clamp(0.5f + (g - s) / (2 * SeiteSicherAb), 0f, 1f)
                : null;

        /// <summary>Faktor aus <paramref name="g"/> für Strecke <paramref name="nr"/> (Reihenfolge wie in <see cref="Strecken"/>).</summary>
        private static float Faktor(int nr, HaltungsGewichte g) => nr switch
        {
            0 => g.Rumpf,
            1 => 1f,          // Kopf
            <= 5 => g.Arme,
            _ => g.Beine,
        };

        private static float? Vergleiche(Haltung a, Haltung b, bool spiegeln, HaltungsGewichte faktoren)
        {
            bool rumpfA = a.Strecke(0, false, out _, out float rumpfLaengeA) && rumpfLaengeA > 1e-4f;
            bool rumpfB = b.Strecke(0, spiegeln, out _, out float rumpfLaengeB) && rumpfLaengeB > 1e-4f;

            float summe = 0, gewichte = 0;
            int gemeinsam = 0;

            for (int nr = 0; nr < Strecken.Length; nr++)
            {
                float gewicht = Strecken[nr].Gewicht * Faktor(nr, faktoren);

                // Hart gezählt nur für die Mindestzahl gemeinsamer Strecken — so bleibt die
                // Menge vergleichbarer Bilder dieselbe wie mit harter Sichtbarkeit.
                bool sa = a.Strecke(nr, false, out float wa, out float la);
                bool sb = b.Strecke(nr, spiegeln, out float wb, out float lb);
                if (sa && sb)
                    gemeinsam++;

                // Gewertet wird weich: Der auf beiden Bildern gesehene Anteil wird
                // verglichen, der nur auf einem gesehene zählt als halber Fehler. Bei voller
                // Sicherheit auf beiden Seiten ist das genau der harte Vergleich.
                float pa = a.StreckenAnwesenheit(nr, false);
                float pb = b.StreckenAnwesenheit(nr, spiegeln);

                // Am Bildrand abgeschnitten: zählt nur zum sichtbaren Anteil, und nur die Richtung.
                float? abgeschnittenA = a.AbgeschnittenSichtbar(nr, false);
                float? abgeschnittenB = b.AbgeschnittenSichtbar(nr, spiegeln);
                pa *= abgeschnittenA ?? 1f;
                pb *= abgeschnittenB ?? 1f;
                bool nurRichtung = abgeschnittenA is not null || abgeschnittenB is not null;

                float beide = Math.Min(pa, pb);
                float einseitig = Math.Abs(pa - pb);
                if (beide + einseitig <= 0)
                    continue;

                float wert = 0.5f;
                if (beide > 0)
                {
                    float d = MathF.Abs(wa - wb);
                    if (d > MathF.PI)
                        d = 2 * MathF.PI - d;
                    float richtung = 1 - d / MathF.PI;

                    if (nr > 0 && rumpfA && rumpfB && !nurRichtung)
                    {
                        float voll = Strecken[nr].Volllaenge;
                        float ra = la / rumpfLaengeA, rb = lb / rumpfLaengeB;

                        // Längenunterschied auf die Volllänge bezogen, nicht auf die längere
                        // der beiden: Zwei verkürzte Oberschenkel (0,1 und 0,2) sind sich
                        // ähnlich, das Verhältnis 1:2 behauptete das Gegenteil.
                        float laenge = 1 - Math.Min(1f, MathF.Abs(ra - rb) / Math.Max(Math.Max(ra, rb), voll));

                        // Ist die Strecke auf einem der Bilder verkürzt, zählt ihre Richtung
                        // weniger und die Länge mehr.
                        float vertrauen = Math.Clamp(Math.Min(ra, rb) / (voll * RichtungVollAb), 0f, 1f);
                        float richtungsAnteil = 0.75f * vertrauen;
                        wert = richtungsAnteil * richtung + (1 - richtungsAnteil) * laenge;
                    }
                    else
                    {
                        wert = richtung;
                    }
                }

                summe += gewicht * (beide * wert + einseitig * 0.5f);
                gewichte += gewicht * (beide + einseitig);
            }

            // Blickrichtung — ändert sich beim Spiegeln nicht, daher ungespiegelt. Sie wird
            // aus Schultern und Hüften gemessen und gehört damit zum Rumpf.
            if (a.Blickrichtung() is float ba && b.Blickrichtung() is float bb)
            {
                float blick = BlickGewicht * faktoren.Rumpf;
                summe += blick * (1 - MathF.Abs(ba - bb) / 2);
                gewichte += blick;
            }

            return gemeinsam < 3 || gewichte <= 0 ? null : summe / gewichte;
        }

        /// <summary>So viel wie der Rumpf: Vorder- oder Rückenansicht ist ein Grundzug der Haltung.</summary>
        private const float BlickGewicht = 2.0f;

        /// <summary>
        /// +1 = von vorn, −1 = von hinten, um 0 = von der Seite; null, wenn weder Schultern
        /// noch Hüften beidseitig zu sehen sind.
        ///
        /// Von vorn liegt die linke Körperseite rechts im Bild, von hinten links. Gemessen
        /// wird, wie weit linke und rechte Schulter bzw. Hüfte waagrecht auseinanderliegen,
        /// bezogen auf die Rumpflänge (ohne Rumpf auf die Kopf-Schulter-Strecke). Beim
        /// Spiegeln (x umgedreht, links und rechts getauscht) bleibt der Wert gleich.
        /// </summary>
        public float? Blickrichtung()
        {
            float abstand = 0;
            int paare = 0;
            foreach (int links in new[] { 5, 11 })
            {
                int rechts = links + 1;
                if (_s[links] >= HaltungsService.PunktSichtbar && _s[rechts] >= HaltungsService.PunktSichtbar)
                {
                    abstand += _x[links] - _x[rechts];
                    paare++;
                }
            }

            if (paare == 0)
                return null;

            float bezug = 0;
            if (Strecke(0, false, out _, out float rumpf))
                bezug = rumpf;
            else if (Strecke(1, false, out _, out float kopf))
                bezug = kopf * 2;

            if (bezug < 1e-4f)
                return null;

            return Math.Clamp(abstand / paare / bezug * 2, -1f, 1f);
        }

        // ── Stufenwertung ──────────────────────────────────────────────────────────
        //
        // Der Strecken-Vergleich (Vergleiche) allein liefert für fast alle stehenden Figuren
        // 0,8–0,9 und mischt sitzende dazwischen. Darum zählen grobe Merkmale vorweg, in
        // dieser Rangfolge:
        //   1. Körperhaltung (KoerperhaltungGleich): steht, sitzt, kniet, Knie angezogen,
        //      liegt. Fest, ohne Regler — eine sitzende Figur bleibt eine sitzende, wohin
        //      sie auch blickt und was ihre Arme tun.
        //   2. Armlage als Klasse (hängt, angewinkelt, Hand oben, seitlich weg, an den
        //      Beinen; Regler Arme), Ansicht (von vorn, seitlich, von hinten; Regler Rumpf),
        //      Beine je Seite (Regler Beine) — Winkel wären bei jedem Bild andere
        //   3. Bildausschnitt (wie weit das Bild die Figur zeigt)
        //   4. der Strecken-Vergleich als Feinsortierung
        //   5. die Punktlage (PunktlageGleich), so schwer wie 1 bis 4 zusammen
        //   6. der Aufnahmewinkel (AufnahmewinkelGleich) und ob die Arme zu sehen oder
        //      verdeckt sind (ArmeVerdecktGleich)
        // Die Körperhaltung wiegt mehr als Arme, Ansicht und Beine bei 100 % zusammen
        // (0,40 gegen 0,15 + 0,12 + 0,10): Eine andere Haltung holt keine noch so gleiche
        // Armlage auf. Der Feinvergleich streut um rund 0,1, mal seinem Anteil 0,13 sind
        // das 0,013 — weniger als eine halbe Armklasse (0,5 × 0,15 = 0,075).
        //
        // Die Stufen 1 bis 3 haben breite Toleranzen. In einem einzelnen Ordner genügt das;
        // über den ganzen Bestand erreichen Hunderte Bilder fast den vollen Wert, auch solche
        // mit sichtbar anderer Beinstellung. Unter ihnen ordnet die Punktlage, die keine
        // Toleranz kennt. Allein taugt sie nicht: Sie verwechselt Haltungen, die sich nur in
        // einem Gelenk deutlich unterscheiden.
        //
        // Flach im Bild sehen manche Haltungen gleich aus, die es nicht sind: Von den Füssen
        // her aufgenommen liegt eine Figur auf dem Rücken genauso senkrecht im Bild wie eine
        // stehende. Das trennen nur die Grössen (was näher ist, ist grösser) und die Hände
        // hinter dem Rücken — die sechste Stufe.

        private const float AnteilHaltung = 0.40f;
        private const float AnteilArme = 0.15f;
        private const float AnteilAnsicht = 0.12f;
        private const float AnteilBeine = 0.10f;
        private const float AnteilAusschnitt = 0.10f;
        private const float AnteilFein = 0.13f;
        private const float AnteilPunktlage = 1.00f;

        /// <summary>Bei Aufnahmewinkel 100 %: rund ein Fünftel des Gesamtwerts.</summary>
        private const float AnteilWinkel = 0.55f;

        /// <summary>Bei Arme 100 %; der Regler wirkt mit der Wurzel, wie in der Punktlage.</summary>
        private const float AnteilVerdeckt = 0.60f;

        /// <summary>
        /// Gesamtwert aus Stufen und Feinvergleich <paramref name="fein"/>. Die Regler wirken
        /// auch hier: Rumpf auf die Ansicht (sie wird aus Schultern und Hüften gemessen),
        /// Beine auf die Beinlage je Seite, Arme auf die Armlage, Winkel auf den
        /// Aufnahmewinkel. Körperhaltung und
        /// Bildausschnitt bleiben fest. Eine Stufe, die sich auf der Anfrage nicht messen
        /// lässt, fällt heraus.
        /// </summary>
        private static float Stufenwertung(Haltung a, Haltung b, float fein, float? seite, HaltungsGewichte g)
        {
            float summe = AnteilFein * fein, gewicht = AnteilFein;

            void Dazu(float? wert, float anteil)
            {
                if (wert is float w && anteil > 0)
                {
                    summe += anteil * w;
                    gewicht += anteil;
                }
            }

            Dazu(KoerperhaltungGleich(a, b), AnteilHaltung);
            Dazu(AnsichtGleich(a, b), AnteilAnsicht * g.Rumpf);
            Dazu(AusschnittGleich(a, b), AnteilAusschnitt);
            Dazu(BeineGleich(a, b), AnteilBeine * g.Beine);
            Dazu(ArmeGleich(a, b), AnteilArme * g.Arme);
            Dazu(PunktlageGleich(a, b, g), AnteilPunktlage);
            Dazu(AufnahmewinkelGleich(a, b), AnteilWinkel * g.Winkel);
            Dazu(ArmeVerdecktGleich(a, b), AnteilVerdeckt * MathF.Sqrt(g.Arme));
            if (g.Bildstelle > 0)
                Dazu(BildstelleGleich(a, b), AnteilBildstelle * g.Bildstelle);
            if (g.Perspektive > 0)
                Dazu(seite, AnteilPerspektive * g.Perspektive);
            return 1 - (1 - summe / gewicht) * AbstandsSkala;
        }

        /// <summary>
        /// Staucht den Abstand zu 1. Die Punktlage kennt keine Toleranz und drückt alle Werte;
        /// so bleibt die Schwelle auf der Skala, auf der auch die Form ohne Farbe rechnet. Die
        /// Reihenfolge ändert sich dadurch nicht.
        /// </summary>
        private const float AbstandsSkala = 0.72f;

        /// <summary>Anteil der Perspektiven-Stufe bei 100 %: rund ein Viertel des Gesamtwerts, wie die Bildstelle.</summary>
        private const float AnteilPerspektive = 0.85f;

        /// <summary>Anteil der Bildstellen-Stufe bei 100 %: rund ein Viertel des Gesamtwerts.</summary>
        private const float AnteilBildstelle = 0.85f;

        /// <summary>Ab diesem Abstand (Rumpflängen) gilt ein Körperpunkt als ganz woanders.</summary>
        private const float PunktlageVerschiedenAb = 0.8f;

        /// <summary>Fehler eines Punkts, den nur eine der beiden Figuren zeigt.</summary>
        private const float PunktlageEinseitig = 0.3f;

        /// <summary>
        /// So lang (Rumpflängen) wird ein Oberschenkel angesetzt, der aus dem Bild läuft: Von
        /// ihm ist nur die Richtung bekannt.
        /// </summary>
        private const float OberschenkelAngenommen = 0.7f;

        /// <summary>
        /// Punktlage bezogen auf die Hüftmitte, in Rumpflängen; null ohne Rumpf. Beim ersten
        /// Vergleich berechnet und behalten, denn eine Suche vergleicht jede Figur des Bestands.
        /// </summary>
        private (float X, float Y)[]? _punktlage;
        private bool _punktlageBerechnet;

        private (float X, float Y)[]? Punktlage()
        {
            if (_punktlageBerechnet)
                return _punktlage;

            (float X, float Y)[]? lage = null;
            if (Rumpfachse() is { } r)
            {
                float hx = r.X + r.Ux * r.Laenge, hy = r.Y + r.Uy * r.Laenge;
                lage = new (float X, float Y)[17];
                for (int k = 0; k < 17; k++)
                    lage[k] = ((_x[k] - hx) / r.Laenge, (_y[k] - hy) / r.Laenge);

                for (int knie = 13; knie <= 14; knie++)
                {
                    if (!_amRandAbgeschnitten[knie])
                        continue;

                    var huefte = lage[knie - 2];
                    float dx = lage[knie].X - huefte.X, dy = lage[knie].Y - huefte.Y;
                    float laenge = MathF.Sqrt(dx * dx + dy * dy);
                    if (laenge > 1e-3f)
                        lage[knie] = (huefte.X + dx / laenge * OberschenkelAngenommen, huefte.Y + dy / laenge * OberschenkelAngenommen);
                }
            }

            _punktlage = lage;
            _punktlageBerechnet = true;
            return lage;
        }

        /// <summary>
        /// Liegen die Körperpunkte an derselben Stelle, gemessen von der Hüftmitte aus in
        /// Rumpflängen? Mittlerer Abstand über alle Punkte, gerade und gespiegelt; es gilt das
        /// bessere. Anders als die übrigen Stufen ohne Toleranz.
        ///
        /// Die Regler für Arme und Beine wirken mit der Wurzel: Bei 20 % zählen die Arme noch
        /// so viel, dass unter gleich guten Bildern die mit gleicher Armlage vorn stehen; bei
        /// 0 % zählen sie nicht.
        ///
        /// Null, wenn die Anfrage keinen Rumpf zeigt; 0,5, wenn nur der Kandidat keinen zeigt.
        /// </summary>
        private static float? PunktlageGleich(Haltung a, Haltung b, HaltungsGewichte g)
        {
            if (a.Punktlage() is not { } la)
                return null;
            if (b.Punktlage() is not { } lb)
                return 0.5f;

            float arme = MathF.Sqrt(g.Arme), beine = MathF.Sqrt(g.Beine), rumpf = 0.5f * MathF.Sqrt(g.Rumpf);
            float beste = -1;
            foreach (bool spiegeln in new[] { false, true })
            {
                float summe = 0, gewichte = 0;
                for (int k = 0; k < 17; k++)
                {
                    if (k is >= 1 and <= 4)   // Augen und Ohren: die Nase genügt für den Kopf
                        continue;

                    int kb = spiegeln ? Gespiegelt(k) : k;
                    bool sa = a._s[k] >= HaltungsService.PunktSichtbar, sb = b._s[kb] >= HaltungsService.PunktSichtbar;
                    if (!sa && !sb)
                        continue;

                    float fehler = PunktlageEinseitig;
                    if (sa && sb)
                    {
                        float dx = la[k].X - (spiegeln ? -lb[kb].X : lb[kb].X), dy = la[k].Y - lb[kb].Y;
                        fehler = MathF.Min(1f, MathF.Sqrt(dx * dx + dy * dy) / PunktlageVerschiedenAb);
                    }

                    float gewicht = k switch
                    {
                        0 => 0.5f,
                        5 or 6 or 11 or 12 => rumpf,
                        <= 10 => arme,
                        _ => beine,
                    };
                    summe += gewicht * fehler;
                    gewichte += gewicht;
                }

                if (gewichte > 0)
                    beste = MathF.Max(beste, 1 - summe / gewichte);
            }

            return beste < 0 ? null : beste;
        }

        /// <summary>Kopflinien im Verhältnis 1 : 2 gelten als ganz verschieden.</summary>
        private const float KopflinieVerschiedenAb = 2f;

        /// <summary>Unterscheiden sich die Verhältnisse von Schultern zu Hüften um diesen Faktor, gelten sie als ganz verschieden.</summary>
        private const float SchulterHuefteVerschiedenAb = 1.6f;

        /// <summary>
        /// Schmaler (Rumpflängen) sind Schultern oder Hüften von der Seite gesehen; ihr
        /// Verhältnis sagt dann nichts über den Aufnahmewinkel.
        /// </summary>
        private const float SchulternFrontalAb = 0.35f, HueftenFrontalAb = 0.2f;

        private (float? Kopflinie, float? SchulterZuHuefte) _winkelmasse;
        private bool _winkelmasseBerechnet;

        /// <summary>
        /// Zwei Masse für den Aufnahmewinkel. Die Kopflinie ist der Weg Ohr – Auge – Nase –
        /// Auge – Ohr in Rumpflängen: Von oben aufgenommen ist der Kopf nah und gross und der
        /// Rumpf verkürzt, von unten umgekehrt. Dazu die Schulterbreite geteilt durch die
        /// Hüftbreite, aus demselben Grund. Gemessen an einer Serie von oben: Kopflinie
        /// 0,8–1,0, Schultern 2,0–2,2 Hüftbreiten; frontal aufgenommen um 0,5 und 1,6; auf dem
        /// Rücken liegend, von den Füssen her, 0,6–0,8 und 1,3–1,4.
        ///
        /// Null ohne Rumpf, die Kopflinie auch ohne die fünf Kopfpunkte, das Verhältnis auch
        /// bei einer von der Seite gesehenen Figur. Einmal berechnet und behalten, wie
        /// <see cref="Punktlage"/>.
        /// </summary>
        private (float? Kopflinie, float? SchulterZuHuefte) Winkelmasse()
        {
            if (_winkelmasseBerechnet)
                return _winkelmasse;

            (float? Kopflinie, float? SchulterZuHuefte) masse = (null, null);
            if (Rumpfachse() is { } r)
            {
                float Abstand(int i, int k)
                    => MathF.Sqrt((_x[i] - _x[k]) * (_x[i] - _x[k]) + (_y[i] - _y[k]) * (_y[i] - _y[k])) / r.Laenge;

                bool kopf = true;
                for (int k = 0; k <= 4; k++)
                    kopf &= _s[k] >= HaltungsService.PunktSichtbar;
                if (kopf)
                    masse.Kopflinie = MathF.Max(0.05f, Abstand(3, 1) + Abstand(1, 0) + Abstand(0, 2) + Abstand(2, 4));

                float schultern = Abstand(5, 6), hueften = Abstand(11, 12);
                if (schultern > SchulternFrontalAb && hueften > HueftenFrontalAb)
                    masse.SchulterZuHuefte = schultern / hueften;
            }

            _winkelmasse = masse;
            _winkelmasseBerechnet = true;
            return masse;
        }

        /// <summary>
        /// Aus demselben Winkel aufgenommen (von oben, gerade, von unten)? Vergleicht die
        /// beiden Masse aus <see cref="Winkelmasse"/>, je als Verhältnis. Beim Spiegeln ändern
        /// sie sich nicht. Null, wenn die Anfrage keines von beiden hergibt.
        /// </summary>
        private static float? AufnahmewinkelGleich(Haltung a, Haltung b)
        {
            static float? Verhaeltnis(float? x, float? y, float verschiedenAb)
                => x is not float va ? null
                    : y is not float vb ? 0.5f
                    : 1 - MathF.Min(1f, MathF.Abs(MathF.Log(va / vb)) / MathF.Log(verschiedenAb));

            var ma = a.Winkelmasse();
            var mb = b.Winkelmasse();
            return Mittelwert(
                (Verhaeltnis(ma.Kopflinie, mb.Kopflinie, KopflinieVerschiedenAb), 1f),
                (Verhaeltnis(ma.SchulterZuHuefte, mb.SchulterZuHuefte, SchulterHuefteVerschiedenAb), 1f));
        }

        /// <summary>
        /// Unter dieser Sicherheit ist ein Ellbogen oder eine Hand eher verdeckt als zu sehen.
        /// Gemessen an von Hand geprüften Figuren. <see cref="HaltungsService.PunktSichtbar"/>
        /// liegt dafür zu tief: RTMPose setzt auch verdeckte Punkte und gibt ihnen meist mehr.
        /// </summary>
        private const float EllbogenVerdecktUnter = 0.76f, HandVerdecktUnter = 0.60f;

        /// <summary>So breit ist der Übergang zwischen verdeckt und zu sehen um diese Grenzen.</summary>
        private const float VerdecktUebergang = 0.3f;

        /// <summary>Ist Ellbogen oder Hand <paramref name="k"/> zu sehen (1), verdeckt oder nicht im Bild (0)?</summary>
        private float ArmpunktZuSehen(int k)
            => Math.Clamp((_s[k] - (k <= 8 ? EllbogenVerdecktUnter : HandVerdecktUnter)) / VerdecktUebergang + 0.5f, 0f, 1f);

        /// <summary>
        /// Sind dieselben Ellbogen und Hände zu sehen oder verdeckt? Trennt Hände vor dem
        /// Körper von Händen hinter dem Rücken, die RTMPose an dieselbe Stelle setzt. Gerade
        /// und gespiegelt; es gilt das bessere.
        /// </summary>
        private static float? ArmeVerdecktGleich(Haltung a, Haltung b)
        {
            float gerade = 0, gespiegelt = 0;
            for (int k = 7; k <= 10; k++)
            {
                float zuSehen = a.ArmpunktZuSehen(k);
                gerade += MathF.Abs(zuSehen - b.ArmpunktZuSehen(k));
                gespiegelt += MathF.Abs(zuSehen - b.ArmpunktZuSehen(Gespiegelt(k)));
            }

            return 1 - MathF.Min(gerade, gespiegelt) / 4;
        }

        /// <summary>Mittlerer Abstand (Anteil der längeren Bildseite), bis zu dem die Bildstelle als gleich gilt.</summary>
        private const float BildstelleGleichBis = 0.015f;

        /// <summary>Ab diesem mittleren Abstand gilt die Bildstelle als verschieden.</summary>
        private const float BildstelleVerschiedenAb = 0.05f;

        /// <summary>So viele der Bildstellen-Punkte muss die Anfrage zeigen, sonst fällt die Stufe heraus.</summary>
        private const int MindestPunkteBildstelle = 4;

        /// <summary>
        /// Schultern, Ellbogen, Hände, Hüften (COCO 5–12). Die Beine nicht: Eine Vorlage
        /// verdeckt sie oft (Wasser, Bildrand), und dort geratene Punkte streuen — mit
        /// ihnen rückt ein fremdes Bild mitten in die Serie.
        /// </summary>
        private const int LetzterBildstellenPunkt = 12;

        /// <summary>
        /// Steht die Figur an derselben Stelle des Bildes, in derselben Grösse? Das trennt
        /// eine Vorlagenserie — derselbe Körper, ein anderer Kopf darauf — von Bildern, die
        /// nur dieselbe Haltung zeigen. Die übrigen Stufen vergleichen Richtungen und sehen
        /// den Unterschied nicht.
        ///
        /// Verglichen wird der mittlere Abstand der Punkte bis
        /// <see cref="LetzterBildstellenPunkt"/>, bezogen auf die längere Bildseite, auch
        /// gespiegelt; es gilt das bessere. Je Bildseite gerechnet, verzerrt die Breite die
        /// Abstände, und ein fremdes Bild rückt an die Serie heran.
        ///
        /// Null, wenn die Anfrage selbst zu wenige Punkte zeigt oder ihre Bildmasse fehlen;
        /// 0, wenn der Kandidat zu wenige derselben Punkte zeigt — dann steht dort keine
        /// gleiche Figur.
        /// </summary>
        private static float? BildstelleGleich(Haltung a, Haltung b)
        {
            if (a._breite <= 0 || a._hoehe <= 0
                || Enumerable.Range(5, LetzterBildstellenPunkt - 4).Count(k => a._s[k] >= HaltungsService.PunktSichtbar) < MindestPunkteBildstelle)
                return null;

            if (b._breite <= 0 || b._hoehe <= 0)
                return 0f;

            float? gerade = Bildstellenabstand(a, b, spiegeln: false);
            float? gespiegelt = Bildstellenabstand(a, b, spiegeln: true);
            float? abstand = gerade is null ? gespiegelt
                : gespiegelt is null ? gerade
                : Math.Min(gerade.Value, gespiegelt.Value);

            return abstand is float d
                ? 1 - Math.Clamp((d - BildstelleGleichBis) / (BildstelleVerschiedenAb - BildstelleGleichBis), 0f, 1f)
                : 0f;
        }

        private static float? Bildstellenabstand(Haltung a, Haltung b, bool spiegeln)
        {
            float summe = 0;
            int n = 0;
            for (int k = 5; k <= LetzterBildstellenPunkt; k++)
            {
                int kb = spiegeln ? Gespiegelt(k) : k;
                if (a._s[k] < HaltungsService.PunktSichtbar || b._s[kb] < HaltungsService.PunktSichtbar)
                    continue;

                float ax = a._x[k], ay = a._y[k];
                float bx = b._x[kb], by = b._y[kb];
                if (spiegeln)
                    bx = b._breite - bx;

                summe += MathF.Sqrt((ax - bx) * (ax - bx) + (ay - by) * (ay - by));
                n++;
            }

            return n >= MindestPunkteBildstelle ? summe / n : null;
        }

        /// <summary>Blickrichtungen bis 0,3 auseinander gelten als gleich (von vorn / leicht seitlich); ab 1,0 als verschieden.</summary>
        private static float? AnsichtGleich(Haltung a, Haltung b)
            => a.Blickrichtung() is float x && b.Blickrichtung() is float y
                ? 1 - Math.Clamp((MathF.Abs(x - y) - 0.3f) / 0.7f, 0f, 1f)
                : null;

        /// <summary>Ab 0,8 Rumpflängen Unterschied im Ausschnitt (etwa „bis Oberschenkel" gegen „bis Knie") zählt er als verschieden.</summary>
        private static float? AusschnittGleich(Haltung a, Haltung b)
            => a.Bildausschnitt() is float x && b.Bildausschnitt() is float y
                ? 1 - Math.Clamp(MathF.Abs(x - y) / 0.8f, 0f, 1f)
                : null;

        /// <summary>
        /// Hüftwinkel bis 15° auseinander gelten als gleich, ab 55° als verschieden.
        /// Gemessen: stehende Figuren 0–30°, eine sitzende mit angewinkelten Beinen 57–61°.
        /// </summary>
        private const float HueftwinkelGleichBis = 15f, HueftwinkelVerschiedenAb = 55f;

        /// <summary>Kniewinkel bis 20° auseinander gelten als gleich, ab 70° als verschieden (gestreckt / angewinkelt / ganz gebeugt).</summary>
        private const float KniewinkelGleichBis = 20f, KniewinkelVerschiedenAb = 70f;

        /// <summary>Rumpfneigung bis 20° auseinander gilt als gleich, ab 60° als verschieden (aufrecht / zurückgelehnt / liegend).</summary>
        private const float RumpfneigungGleichBis = 20f, RumpfneigungVerschiedenAb = 60f;

        /// <summary>
        /// Vergleicht einen Winkel der Anfrage <paramref name="x"/> mit dem des Kandidaten
        /// <paramref name="y"/>: 1 bis <paramref name="gleichBis"/> Grad Unterschied, 0 ab
        /// <paramref name="verschiedenAb"/>, dazwischen linear. Null, wenn die Anfrage den
        /// Winkel nicht hergibt (fällt heraus); 0,5, wenn nur der Kandidat ihn nicht hergibt —
        /// wie eine nur einseitig gesehene Strecke. Sonst rückte ein Brustbild ohne Beine an
        /// eine sitzende Figur heran, weil sich mangels Beinen nichts Abweichendes fände.
        /// </summary>
        private static float? WinkelGleich(float? x, float? y, float gleichBis, float verschiedenAb)
        {
            if (x is not float wa)
                return null;
            if (y is not float wb)
                return 0.5f;

            return 1 - Math.Clamp((MathF.Abs(wa - wb) - gleichBis) / (verschiedenAb - gleichBis), 0f, 1f);
        }

        /// <summary>Gewichtetes Mittel der vorhandenen Teilwerte; null, wenn keiner da ist.</summary>
        private static float? Mittelwert(params (float? Wert, float Gewicht)[] teile)
        {
            float summe = 0, gewicht = 0;
            foreach (var (wert, g) in teile)
            {
                if (wert is float w)
                {
                    summe += g * w;
                    gewicht += g;
                }
            }

            return gewicht > 0 ? summe / gewicht : null;
        }

        /// <summary>
        /// Gleiche Körperhaltung? Drei Grössen, unabhängig von Blickrichtung und Armen:
        /// Rumpfneigung im Bild (aufrecht, zurückgelehnt, liegend), Hüftwinkel (Oberschenkel
        /// gegen den Rumpf: steht um 0°, sitzt um 90°, Knie zur Brust ab 120°) und
        /// Kniewinkel (gestreckt 0°, angewinkelt um 90°, ganz gebeugt ab 130°), je über die
        /// gesehenen Seiten gemittelt. Der Hüftwinkel zählt anderthalbfach: Er allein
        /// trennt schon Stehen von Sitzen.
        ///
        /// Gewertet wird von der Anfrage <paramref name="a"/> aus (<see cref="WinkelGleich"/>).
        /// Null, wenn sie keine der drei Grössen hergibt.
        /// </summary>
        private static float? KoerperhaltungGleich(Haltung a, Haltung b)
            => Mittelwert(
                (WinkelGleich(a.Rumpfneigung(), b.Rumpfneigung(), RumpfneigungGleichBis, RumpfneigungVerschiedenAb), 1f),
                (WinkelGleich(a.Hueftwinkel(), b.Hueftwinkel(), HueftwinkelGleichBis, HueftwinkelVerschiedenAb), 1.5f),
                (WinkelGleich(a.Kniewinkel(), b.Kniewinkel(), KniewinkelGleichBis, KniewinkelVerschiedenAb), 1f));

        /// <summary>
        /// Beine je Seite: Hüft- und Kniewinkel links mit links und rechts mit rechts, auch
        /// über Kreuz (gespiegelt); es gilt das bessere. Trennt, was die Körperhaltung als
        /// Mittel beider Seiten gleich sieht — ein Bein angezogen und eines gestreckt gegen
        /// beide halb angewinkelt.
        /// </summary>
        private static float? BeineGleich(Haltung a, Haltung b)
        {
            float? Seite(int i, int k) => Mittelwert(
                (WinkelGleich(a.HueftwinkelSeite(i), b.HueftwinkelSeite(k), HueftwinkelGleichBis, HueftwinkelVerschiedenAb), 1f),
                (WinkelGleich(a.KniewinkelSeite(i), b.KniewinkelSeite(k), KniewinkelGleichBis, KniewinkelVerschiedenAb), 1f));

            float? gerade = Mittelwert((Seite(0, 0), 1f), (Seite(1, 1), 1f));
            float? gekreuzt = Mittelwert((Seite(0, 1), 1f), (Seite(1, 0), 1f));
            return gerade is null ? gekreuzt : gekreuzt is null ? gerade : MathF.Max(gerade.Value, gekreuzt.Value);
        }

        /// <summary>Beide Arme nach Klasse verglichen, auch über Kreuz (gespiegelt); es gilt das bessere.</summary>
        private static float? ArmeGleich(Haltung a, Haltung b)
        {
            var la = a.ArmLagen();
            var lb = b.ArmLagen();

            float? Paar(int i, int k) => la[i] == ArmLage.Unbekannt || lb[k] == ArmLage.Unbekannt
                ? null
                : ArmLagenGleich(la[i], lb[k]);

            float? Mittel(float? u, float? v) => u is null ? v : v is null ? u : (u + v) / 2;

            float? gerade = Mittel(Paar(0, 0), Paar(1, 1));
            float? gekreuzt = Mittel(Paar(0, 1), Paar(1, 0));
            return gerade is null ? gekreuzt : gekreuzt is null ? gerade : MathF.Max(gerade.Value, gekreuzt.Value);
        }

        /// <summary>
        /// Gleiche Klasse 1, benachbarte 0,5 (hängt–angewinkelt–Hand oben–seitlich weg), sonst 0.
        /// „An den Beinen" steht neben der Kette: Nachbar von hängt und angewinkelt.
        /// </summary>
        private static float ArmLagenGleich(ArmLage x, ArmLage y)
        {
            if (x == y)
                return 1f;

            if (x == ArmLage.AmBein || y == ArmLage.AmBein)
                return (x == ArmLage.AmBein ? y : x) is ArmLage.Haengt or ArmLage.Angewinkelt ? 0.5f : 0f;

            return Math.Abs((int)x - (int)y) == 1 ? 0.5f : 0f;
        }

        /// <summary>Rumpfachse: Schultermitte, Einheitsrichtung zur Hüftmitte, Rumpflänge. Null ohne Schultern und Hüften.</summary>
        private (float X, float Y, float Ux, float Uy, float Laenge)? Rumpfachse()
        {
            if (!Punkt(-1, false, out float sx, out float sy) || !Punkt(-2, false, out float hx, out float hy))
                return null;

            float dx = hx - sx, dy = hy - sy, laenge = MathF.Sqrt(dx * dx + dy * dy);
            return laenge < 1e-4f ? null : (sx, sy, dx / laenge, dy / laenge, laenge);
        }

        /// <summary>
        /// Wie weit das Bild die Figur zeigt: Abstand von der Schultermitte entlang der
        /// Rumpfachse bis zum Bildrand, in Rumpflängen, höchstens 3 (ganze Figur). Rund 1 =
        /// bis zur Hüfte, 1,4 = Mitte Oberschenkel, 1,8 = Knie, ab 2,6 die Füsse. Null ohne
        /// Bildmasse oder Rumpf.
        /// </summary>
        public float? Bildausschnitt()
        {
            if (_breite <= 0 || _hoehe <= 0 || Rumpfachse() is not { } r)
                return null;
            if (r.X < 0 || r.X > _breite || r.Y < 0 || r.Y > _hoehe)
                return null;

            float t = float.MaxValue;
            if (r.Ux > 1e-4f) t = MathF.Min(t, (_breite - r.X) / r.Ux);
            if (r.Ux < -1e-4f) t = MathF.Min(t, -r.X / r.Ux);
            if (r.Uy > 1e-4f) t = MathF.Min(t, (_hoehe - r.Y) / r.Uy);
            if (r.Uy < -1e-4f) t = MathF.Min(t, -r.Y / r.Uy);
            return MathF.Min(t / r.Laenge, 3f);
        }

        /// <summary>
        /// Mittlerer Winkel der Oberschenkel gegen die Rumpfachse in Grad, über die
        /// gesehenen Seiten (<see cref="HueftwinkelSeite"/>). 0 = Bein setzt den Rumpf
        /// gerade fort (steht), um 90 = sitzt, ab 120 = Knie zur Brust.
        /// </summary>
        public float? Hueftwinkel() => Seitenmittel(HueftwinkelSeite(0), HueftwinkelSeite(1));

        /// <summary>Mittlerer Kniewinkel über die gesehenen Seiten (<see cref="KniewinkelSeite"/>).</summary>
        public float? Kniewinkel() => Seitenmittel(KniewinkelSeite(0), KniewinkelSeite(1));

        private static float? Seitenmittel(float? links, float? rechts)
            => links is null ? rechts : rechts is null ? links : (links + rechts) / 2;

        /// <summary>
        /// Kürzer als so viele Rumpflängen zeigt ein Oberschenkel oder Unterschenkel zum
        /// Betrachter hin — die Hälfte der Volllänge, wie <see cref="RichtungVollAb"/>.
        /// </summary>
        private const float BeinVerkuerztUnter = 0.82f * RichtungVollAb;

        /// <summary>
        /// Winkel des Oberschenkels gegen die Rumpfachse in Grad, Seite 0 = links, 1 = rechts
        /// (COCO). 0 = Bein setzt den Rumpf gerade fort.
        ///
        /// Ein zum Betrachter hin verkürzter Oberschenkel (frontal sitzend) ist im Bild ein
        /// paar Pixel lang, seine Richtung Zufall. Gerechnet wird darum mit mindestens
        /// <see cref="BeinVerkuerztUnter"/> als Länge: Das Stück, das im Bild entlang des
        /// Rumpfs läuft, geteilt durch diese Länge — der Rest zeigt aus dem Bild heraus. So
        /// kommt ein frontal sitzender Oberschenkel auf 60° und mehr statt auf einen
        /// beliebigen Winkel. Am Rand abgeschnittene Knie zählen mit ihrer Richtung.
        /// </summary>
        public float? HueftwinkelSeite(int seite)
        {
            int huefte = 11 + seite, knie = 13 + seite;
            if (Rumpfachse() is not { } r
                || !Punkt(huefte, false, out float hx, out float hy)
                || !Punkt(knie, false, out float kx, out float ky))
                return null;

            float dx = kx - hx, dy = ky - hy;
            float laenge = MathF.Sqrt(dx * dx + dy * dy);
            if (!_amRandAbgeschnitten[knie])
                laenge = MathF.Max(laenge, BeinVerkuerztUnter * r.Laenge);
            if (laenge < 1e-6f)
                return null;

            return MathF.Acos(Math.Clamp((dx * r.Ux + dy * r.Uy) / laenge, -1f, 1f)) * 180f / MathF.PI;
        }

        /// <summary>
        /// Beugung im Knie in Grad, Seite 0 = links, 1 = rechts (COCO): 0 = gestreckt, um 90 =
        /// angewinkelt, ab 130 = ganz gebeugt (hockt, Knie angezogen, sitzt auf den Fersen).
        /// Null, wenn Hüfte, Knie oder Knöchel fehlen, das Knie am Rand abgeschnitten ist oder
        /// eine der beiden Strecken zum Betrachter hin verkürzt ist — dann sagt der Winkel
        /// im Bild nichts über den echten.
        /// </summary>
        public float? KniewinkelSeite(int seite)
        {
            int huefte = 11 + seite, knie = 13 + seite, knoechel = 15 + seite;
            if (_amRandAbgeschnitten[knie]
                || Rumpfachse() is not { } r
                || !Punkt(huefte, false, out float hx, out float hy)
                || !Punkt(knie, false, out float kx, out float ky)
                || !Punkt(knoechel, false, out float fx, out float fy))
                return null;

            float ox = kx - hx, oy = ky - hy, ux = fx - kx, uy = fy - ky;
            float lo = MathF.Sqrt(ox * ox + oy * oy), lu = MathF.Sqrt(ux * ux + uy * uy);
            float kurz = BeinVerkuerztUnter * r.Laenge;
            if (lo < kurz || lu < kurz)
                return null;

            return Winkel(ux, uy, ox / lo, oy / lo);
        }

        /// <summary>
        /// Neigung des Rumpfs gegen die Senkrechte im Bild in Grad: 0 = aufrecht (Schultern
        /// über den Hüften), um 35 = zurückgelehnt, 90 = waagrecht (liegt), 180 = kopfüber.
        /// Links und rechts geneigt zählen gleich. Null ohne Schultern und Hüften.
        /// </summary>
        public float? Rumpfneigung()
            => Rumpfachse() is { } r ? MathF.Acos(Math.Clamp(r.Uy, -1f, 1f)) * 180f / MathF.PI : null;

        /// <summary>
        /// Kurzname der Körperhaltung für die Anzeige, aus <see cref="Rumpfneigung"/>,
        /// <see cref="Hueftwinkel"/> und <see cref="Kniewinkel"/>; null ohne Hüftwinkel.
        /// Der Vergleich rechnet mit den Winkeln selbst, nicht mit diesem Namen.
        /// </summary>
        public string? Koerperhaltung()
        {
            if (Hueftwinkel() is not float huefte)
                return null;

            float? knie = Kniewinkel();
            string grund = huefte switch
            {
                >= 110 when knie is null or >= 100 => "Knie angezogen",
                >= 50 when knie is < 45 => "sitzt mit gestreckten Beinen",
                >= 50 => "sitzt",
                _ when knie is >= 60 => "kniet",
                _ => "steht",
            };

            return Rumpfneigung() is >= 60 and < 125 ? "liegt, " + grund.Replace("steht", "gestreckt") : grund;
        }

        /// <summary>Näher (in Rumpflängen) an Knie oder Unterschenkel liegt eine Hand „an den Beinen".</summary>
        private const float HandAmBeinBis = 0.35f;

        /// <summary>
        /// Ab diesem Hüftwinkel sind die Beine so weit angezogen, dass eine Hand am Knie
        /// etwas über die Haltung sagt. Stehend liegt jede hängende Hand neben dem
        /// Oberschenkel und wäre sonst „an den Beinen".
        /// </summary>
        private const float AmBeinAbHueftwinkel = 60f;

        /// <summary>Liegt der Punkt (<paramref name="px"/>, <paramref name="py"/>) an einem Knie oder Unterschenkel?</summary>
        private bool AmBein(float px, float py, float rumpf)
        {
            foreach (var (knie, knoechel) in new[] { (13, 15), (14, 16) })
            {
                if (_amRandAbgeschnitten[knie] || !Punkt(knie, false, out float kx, out float ky))
                    continue;

                float fx = kx, fy = ky;
                if (Punkt(knoechel, false, out float x, out float y))
                    (fx, fy) = (x, y);

                if (AbstandZurStrecke(px, py, kx, ky, fx, fy) < HandAmBeinBis * rumpf)
                    return true;
            }

            return false;
        }

        /// <summary>Abstand des Punkts P von der Strecke A–B (bei A = B vom Punkt A).</summary>
        private static float AbstandZurStrecke(float px, float py, float ax, float ay, float bx, float by)
        {
            float dx = bx - ax, dy = by - ay, l2 = dx * dx + dy * dy;
            float t = l2 < 1e-12f ? 0f : Math.Clamp(((px - ax) * dx + (py - ay) * dy) / l2, 0f, 1f);
            float qx = ax + t * dx - px, qy = ay + t * dy - py;
            return MathF.Sqrt(qx * qx + qy * qy);
        }

        /// <summary>
        /// Ab diesem Winkel des Oberarms gegen die Rumpfachse ist der Arm seitlich weg;
        /// darunter entscheidet der Unterarm.
        /// </summary>
        private const float OberarmSeitlichAb = 60f;

        /// <summary>Ab diesem Winkel des Unterarms gegen die Rumpfachse ist der Arm angewinkelt; darunter hängt er.</summary>
        private const float UnterarmAngewinkeltAb = 45f;

        /// <summary>
        /// Liegt die Hand höher als so viele Rumpflängen unter der Schultermitte, ist sie
        /// „oben". Gemessen: ein erhobener Ball 0,0, eine Hand vor der Brust 0,4, hängende
        /// Arme 0,9–1,1.
        /// </summary>
        private const float HandObenBis = 0.15f;

        /// <summary>
        /// Armlage links und rechts (COCO-Seiten), aus der Lage zur Rumpfachse. Bei
        /// angezogenen Beinen geht „an den Beinen" (Hand an Knie oder Unterschenkel) vor:
        /// Arme um die Knie geschlungen liegen sonst je nach Blickwinkel unter angewinkelt
        /// oder seitlich weg.
        /// </summary>
        public ArmLage[] ArmLagen()
        {
            var lagen = new[] { ArmLage.Unbekannt, ArmLage.Unbekannt };
            if (Rumpfachse() is not { } r)
                return lagen;

            bool beineAngezogen = Hueftwinkel() is >= AmBeinAbHueftwinkel;

            int i = 0;
            foreach (var (schulter, ellbogen, hand) in new[] { (5, 7, 9), (6, 8, 10) })
            {
                int seite = i++;
                if (!Punkt(schulter, false, out float sx, out float sy) || !Punkt(ellbogen, false, out float ex, out float ey))
                    continue;

                bool handGesehen = Punkt(hand, false, out float hx, out float hy);
                if (handGesehen && beineAngezogen && AmBein(hx, hy, r.Laenge))
                {
                    lagen[seite] = ArmLage.AmBein;
                    continue;
                }

                if (Winkel(ex - sx, ey - sy, r.Ux, r.Uy) >= OberarmSeitlichAb)
                {
                    lagen[seite] = ArmLage.SeitlichWeg;
                    continue;
                }

                if (!handGesehen)
                    continue;

                float tiefe = ((hx - r.X) * r.Ux + (hy - r.Y) * r.Uy) / r.Laenge;
                lagen[seite] = tiefe < HandObenBis ? ArmLage.HandOben
                    : Winkel(hx - ex, hy - ey, r.Ux, r.Uy) < UnterarmAngewinkeltAb ? ArmLage.Haengt
                    : ArmLage.Angewinkelt;
            }

            return lagen;
        }

        /// <summary>Winkel in Grad (0…180) zwischen (<paramref name="dx"/>, <paramref name="dy"/>) und der Einheitsrichtung (<paramref name="ux"/>, <paramref name="uy"/>).</summary>
        private static float Winkel(float dx, float dy, float ux, float uy)
        {
            float laenge = MathF.Sqrt(dx * dx + dy * dy);
            if (laenge < 1e-6f)
                return 0f;

            return MathF.Acos(Math.Clamp((dx * ux + dy * uy) / laenge, -1f, 1f)) * 180f / MathF.PI;
        }
    }

    /// <summary>Grobe Lage eines Arms für die Stufenwertung; die Zahlen geben die Nachbarschaft an.</summary>
    public enum ArmLage
    {
        Unbekannt = -1,
        Haengt = 0,
        Angewinkelt = 1,
        HandOben = 2,
        SeitlichWeg = 3,

        /// <summary>Hand an Knie oder Unterschenkel bei angezogenen Beinen; neben der Kette, Nachbar von hängt und angewinkelt.</summary>
        AmBein = 10,
    }
}
