namespace ImageMatching.Core;

/// <summary>
/// Entscheidet, ob ein Bild an seinem Inhalt gescheitert ist — leere Datei, abgebrochener
/// Download, Text statt Bild — und deshalb gemerkt werden darf, bis es sich ändert.
///
/// Gemerkt wird nur, was beim nächsten Versuch genauso scheitern würde. Nicht dazu gehören
/// ein Abbruch, fehlender Speicher, fehlende Rechte und eine Datei, die während des
/// Ladens verschwand oder sich änderte (abgezogenes Laufwerk, Datei wird noch
/// geschrieben). Unterschieden wird am Zustand der Datei, nicht an der Art der Ausnahme:
/// Welche Ausnahme ein kaputtes Bild auslöst, hängt vom Decoder ab.
/// </summary>
public static class UnlesbareDatei
{
    /// <param name="groesse">Grösse der Datei vor dem Laden.</param>
    /// <param name="ticks">Änderungszeit (UTC-Ticks) vor dem Laden.</param>
    public static bool AmInhaltGescheitert(Exception ex, string pfad, long groesse, long ticks)
    {
        if (ex is OperationCanceledException or OutOfMemoryException or UnauthorizedAccessException)
            return false;

        if (IstGeraeteFehler(ex))
            return false;

        try
        {
            var jetzt = new FileInfo(pfad);
            return jetzt.Exists
                   && jetzt.Length == groesse
                   && jetzt.LastWriteTimeUtc.Ticks == ticks;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Das Laufwerk hat versagt, nicht die Datei. Der Zustand der Datei verrät das nicht:
    /// Meldet sich eine USB-Platte nach einem Aussetzer sofort zurück, stimmen Grösse und
    /// Zeit wieder, und ein gesundes Bild gälte als kaputt.
    /// </summary>
    private static bool IstGeraeteFehler(Exception ex)
        => ex is IOException
           && (ex.HResult & 0xFFFF0000) == 0x80070000
           && (ex.HResult & 0xFFFF) is
               21       // ERROR_NOT_READY
               or 31    // ERROR_GEN_FAILURE
               or 55    // ERROR_DEV_NOT_EXIST
               or 433   // ERROR_NO_SUCH_DEVICE
               or 483   // ERROR_DEVICE_HARDWARE_ERROR
               or 1117  // ERROR_IO_DEVICE
               or 1167; // ERROR_DEVICE_NOT_CONNECTED
}
