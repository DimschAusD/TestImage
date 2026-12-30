using System;
using System.Threading;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Vorfahrt für das Bild, das gerade angesehen wird: Solange dafür gerechnet wird,
    /// beginnen die Reihenläufe (CLIP-Index, Körperhaltungen, Wasserzeichen) nichts Neues.
    /// Was sie schon rechnen, läuft zu Ende, danach warten sie.
    ///
    /// Eine gesenkte Fadenpriorität allein reicht nicht: Beim CLIP-Index rechnen die
    /// Hilfsfäden von ONNX Runtime, und deren Priorität lässt sich nicht senken. Ein Bild
    /// unter „Haltung zeigen" brauchte neben dem CLIP-Lauf vier- bis achtmal so lange.
    /// </summary>
    internal static class KlickVorfahrt
    {
        private static readonly object _tor = new();
        private static readonly ManualResetEventSlim _frei = new(initialState: true);
        private static int _belegt;

        /// <summary>
        /// Hält die Reihenläufe an, bis das Ergebnis freigegeben wird. Im rechnenden Faden
        /// mit <c>using</c> rufen, damit auch ein Abbruch oder Fehler wieder freigibt.
        /// </summary>
        internal static IDisposable Nimm()
        {
            lock (_tor)
            {
                _belegt++;
                _frei.Reset();
            }

            return new Freigabe();
        }

        /// <summary>
        /// Für die Reihenläufe: wartet, solange ein angesehenes Bild rechnet. Nie mit einer
        /// gehaltenen Sperre rufen — braucht das angesehene Bild sie, warteten beide ewig.
        /// </summary>
        internal static void Warte(CancellationToken abbruch) => _frei.Wait(abbruch);

        private sealed class Freigabe : IDisposable
        {
            private int _erledigt;

            public void Dispose()
            {
                if (Interlocked.Exchange(ref _erledigt, 1) != 0)
                    return;

                lock (_tor)
                {
                    if (--_belegt == 0)
                        _frei.Set();
                }
            }
        }
    }
}
