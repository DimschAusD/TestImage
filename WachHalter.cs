using System;
using System.Runtime.InteropServices;

namespace TestImage
{
    /// <summary>
    /// Hält Windows wach, solange ein langer Vorgang läuft.
    ///
    /// Geht Windows während eines Indexlaufs in den Energiesparmodus, kann eine externe
    /// USB-Platte danach verschwunden sein und erst nach Abziehen und Wiederanstecken
    /// zurückkommen — mitten in einer Schreibphase.
    ///
    /// Abschaltbar über MNI_WindowsWachHalten, aber von Haus aus an: Einen Schalter, den man
    /// erst einschalten muss, vergisst man genau vor dem langen Lauf, für den er gedacht
    /// ist. Verhindert wird nur das <i>selbsttätige</i> Einschlafen nach der eingestellten
    /// Leerlaufzeit. Der Bildschirm darf weiter ausgehen,
    /// und von Hand (Startmenü, Laptopdeckel) lässt sich Windows weiterhin schlafen legen.
    ///
    /// Nur im UI-Faden zu rufen: Windows bindet den Zustand an den rufenden Faden, und der
    /// UI-Faden lebt so lange wie die Anwendung. Endet sie, gibt Windows den Zustand von
    /// selbst frei.
    /// </summary>
    internal static class WachHalter
    {
        [Flags]
        private enum Ausführungszustand : uint
        {
            /// <summary>ES_SYSTEM_REQUIRED: kein Energiesparmodus wegen Leerlauf.</summary>
            SystemNötig = 0x00000001,

            /// <summary>ES_CONTINUOUS: gilt bis zum nächsten Aufruf, nicht nur einmalig.</summary>
            Dauerhaft = 0x80000000,
        }

        [DllImport("kernel32.dll")]
        private static extern Ausführungszustand SetThreadExecutionState(Ausführungszustand zustand);

        private static bool _wach;

        /// <summary>Setzt den Zustand; ein unveränderter Wert kostet nichts.</summary>
        internal static void Setze(bool wach)
        {
            if (wach == _wach)
            {
                return;
            }

            _wach = wach;
            SetThreadExecutionState(wach
                ? Ausführungszustand.Dauerhaft | Ausführungszustand.SystemNötig
                : Ausführungszustand.Dauerhaft);
        }

        /// <summary>
        /// Hält Windows wach, solange der rufende Faden lebt. Für Läufe mit eigenem Faden:
        /// Sie kommen damit dem Zustand des UI-Fadens nicht in die Quere.
        /// </summary>
        internal static void HalteFadenWach()
            => SetThreadExecutionState(Ausführungszustand.Dauerhaft | Ausführungszustand.SystemNötig);
    }
}
