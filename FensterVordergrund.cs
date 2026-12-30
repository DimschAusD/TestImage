using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace TestImage
{
    /// <summary>
    /// Holt ein Fenster nach vorn und gibt ihm die Tastatur — nach einem Drop aus dem
    /// Explorer. Der bleibt sonst das aktive Fenster, und Blättern mit den Pfeiltasten
    /// ginge erst nach einem Klick in die Anwendung.
    /// </summary>
    internal static class FensterVordergrund
    {
        internal static void Hole(Window? fenster)
        {
            if (fenster is not { IsVisible: true })
                return;

            fenster.Activate();

            IntPtr griff = new WindowInteropHelper(fenster).Handle;
            IntPtr vorn = GetForegroundWindow();
            if (vorn == griff || vorn == IntPtr.Zero)
                return;

            // Windows lässt ein Programm im Hintergrund nicht ohne Weiteres nach vorn; dann
            // blinkt nur das Taskleisten-Symbol. Teilt sich der eigene Faden kurz die
            // Eingabe mit dem des vorderen Fensters, gilt er als berechtigt.
            uint vordererFaden = GetWindowThreadProcessId(vorn, IntPtr.Zero);
            uint eigenerFaden = GetCurrentThreadId();
            if (vordererFaden == eigenerFaden || !AttachThreadInput(eigenerFaden, vordererFaden, true))
                return;

            try
            {
                fenster.Activate();
            }
            finally
            {
                AttachThreadInput(eigenerFaden, vordererFaden, false);
            }
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr fenster, IntPtr prozess);

        [DllImport("kernel32.dll")]
        private static extern uint GetCurrentThreadId();

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AttachThreadInput(uint faden, uint anFaden, [MarshalAs(UnmanagedType.Bool)] bool verbinden);
    }
}
