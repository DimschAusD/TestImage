namespace TestImage.Bildersuche
{
    /// <summary>Abmessung und Grösse einer Bilddatei, wie sie auf der Platte liegt.</summary>
    /// <param name="Pixel">Breite mal Höhe; 0, wenn der Dateikopf sie nicht hergab.</param>
    /// <param name="Bytes">Dateigrösse.</param>
    public readonly record struct Dateimass(long Pixel, long Bytes);

    /// <summary>
    /// Zählt in einem Schritt des Indexierens mit, wie gross die bearbeiteten Bilder sind und
    /// wie viele Figuren sie enthalten. Der Verlauf stellt das unter das Tempo, damit man
    /// sieht, ob grosse Bilder der Grund für einen Einbruch waren.
    ///
    /// Kostet je Bild eine Addition unter einer Sperre: Die Masse fallen beim Laden ohnehin
    /// an, gelesen wird dafür nichts. Übersprungene und unlesbare Bilder zählen nicht.
    /// </summary>
    public sealed class BildmassSammler
    {
        private readonly object _sperre = new();
        private Summe _summe;

        /// <summary>Aufsummiert seit Beginn; der Schnitt eines Zeitraums ist die Differenz zweier Stände.</summary>
        public readonly record struct Summe(int Bilder, long Pixel, long Bytes, long Figuren);

        public Summe Stand
        {
            get
            {
                lock (_sperre)
                    return _summe;
            }
        }

        /// <summary>Ein Bild ist bearbeitet. Aus jedem Faden zu rufen.</summary>
        public void Melde(Dateimass mass, int figuren = 0)
        {
            if (mass.Pixel <= 0)
                return;

            lock (_sperre)
            {
                _summe = new Summe(
                    _summe.Bilder + 1,
                    _summe.Pixel + mass.Pixel,
                    _summe.Bytes + mass.Bytes,
                    _summe.Figuren + figuren);
            }
        }
    }
}
