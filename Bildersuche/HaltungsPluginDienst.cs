using System;
using System.Collections.Generic;
#if HALTUNG_PLUGIN
using System.IO;
using HaltungsVertrag;
#endif

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Zugang zum freiwilligen Haltungs-Plugin: Es sagt, ob Knie und Knöchel ausserhalb des
    /// Bildes liegen, RTMPose sie dort also nur erfunden hat.
    ///
    /// Mit Plugin setzt beim Indexieren RTMPose-l jede Figur in einem Durchlauf, ohne
    /// Spiegelprobe (<see cref="HaltungsService"/>). Ohne Plugin setzt RTMPose-m die Punkte
    /// und RTMPose-l nur die unsicheren Figuren neu.
    ///
    /// Die zwei DLLs liegen nicht im Repo. Fehlen sie, setzt TestImage.csproj
    /// <c>HALTUNG_PLUGIN</c> nicht, und <see cref="IstVerfuegbar"/> ist false; die
    /// Aufrufstellen brauchen kein <c>#if</c>. Näheres in <c>lib\LIESMICH.md</c>.
    /// </summary>
    internal static class HaltungsPluginDienst
    {
#if HALTUNG_PLUGIN
        private static readonly Lazy<IHaltungsPlugin?> Plugin =
            new(() => PluginLader.Lade(Path.Combine(AppContext.BaseDirectory, "Plugins")));

        internal static bool IstVerfuegbar => Plugin.Value is not null;

        /// <summary>Fassung und Lernstand für die Anzeige; leer ohne Plugin.</summary>
        internal static string Fassung => Plugin.Value?.Fassung ?? string.Empty;

        /// <summary>
        /// Wahrscheinlichkeit 0…1, ausserhalb des Bildes zu liegen: Knie links, Knie rechts,
        /// Knöchel links, Knöchel rechts. Null ohne Plugin.
        /// </summary>
        /// <param name="punkte">17 × (x, y, Sicherheit), unverändert von RTMPose — darauf ist das Modell gelernt.</param>
        /// <param name="breite">Bildbreite im selben Mass wie x.</param>
        /// <param name="hoehe">Bildhöhe im selben Mass wie y.</param>
        internal static float[]? BeineAusserhalb(List<float> punkte, float breite, float hoehe)
            => Plugin.Value?.BeineAusserhalb(punkte.ToArray(), breite, hoehe);
#else
        internal static bool IstVerfuegbar => false;

        internal static string Fassung => string.Empty;

        internal static float[]? BeineAusserhalb(List<float> punkte, float breite, float hoehe) => null;
#endif
    }
}
