using System.Windows.Media;

namespace TestImage.Bildersuche
{
    /// <summary>Ein Suchtreffer der Freitextsuche: Bild, Ähnlichkeit, Pfad.</summary>
    public sealed class SuchErgebnis
    {
        public string Path { get; init; } = "";
        public string DateiName { get; init; } = "";
        public string ProzentText { get; init; } = "";
        public ImageSource? Thumb { get; init; }

        /// <summary>
        /// Englischer CLIP-Begriff, nur bei Kacheln der Begriffsübersicht. Eine solche
        /// Kachel steht für alle Bilder mit diesem Begriff, nicht für ihr Beispielbild.
        /// </summary>
        public string? Begriff { get; init; }

        public bool IstBegriff => Begriff is not null;

        /// <summary>Tooltip der Kachel: bei einem Begriff, was ein Klick tut.</summary>
        public string KachelHinweis => IstBegriff ? $"Alle Bilder mit „{DateiName}“ anzeigen" : DateiName;
    }
}
