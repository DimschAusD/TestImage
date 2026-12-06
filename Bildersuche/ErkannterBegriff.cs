namespace TestImage.Bildersuche
{
    /// <summary>
    /// Ein Begriff zum Anklicken: ein Chip der Einzelanalyse oder eine Kachel der
    /// Begriffsübersicht. Trägt sein englisches CLIP-Wort selbst, denn der deutsche
    /// Anzeigetext führt nicht eindeutig zurück („Schild" ist shield und sign).
    /// </summary>
    /// <param name="Wort">Englischer CLIP-Begriff.</param>
    /// <param name="Anzeige">Angezeigter Name (deutsch oder englisch).</param>
    /// <param name="Score">Score im analysierten Bild; <c>null</c> bei einer Übersichtskachel.</param>
    /// <param name="BildPfad">Das analysierte Bild, zu dem der Chip gehört; <c>null</c> bei einer Kachel.</param>
    public sealed record ErkannterBegriff(string Wort, string Anzeige, float? Score, string? BildPfad)
    {
        /// <summary>Chip-Text, z. B. „Vampir  27 %". Die Chips binden direkt darauf.</summary>
        public override string ToString()
            => Score is float s ? $"{Anzeige}  {s * 100f:F0} %" : Anzeige;
    }
}
