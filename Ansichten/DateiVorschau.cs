using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TestImage.Bildersuche;

namespace TestImage.Ansichten
{
    /// <summary>
    /// Kleine Vorschau einer Datei in einer Listenzeile: <c>DateiVorschau.Datei</c> an ein
    /// <see cref="Image"/> binden, das Bild kommt im Hintergrund nach. Ohne Vorschau bleibt
    /// <see cref="Image.Source"/> null — die Ansicht zeigt dann das Dateisymbol.
    ///
    /// Bilder packt die Anwendung selbst aus. Für alles andere (Videos, PDF …) wird
    /// Windows nach dem Vorschaubild gefragt, das auch der Explorer zeigt; was dort keines
    /// hat, hat hier auch keines.
    ///
    /// <b>Nicht als Konverter:</b> Der liefe im UI-Faden, und jedes Bild kostet einen
    /// Plattenzugriff samt Auspacken. Geladen wird nur, was als Zeile erzeugt ist; verlässt
    /// eine Zeile das Sichtfenster, fällt ihr Auftrag weg.
    /// </summary>
    public static class DateiVorschau
    {
        /// <summary>Kantenlänge in Bildpunkten. Reicht für 40 Einheiten bei 200 % Skalierung.</summary>
        private const int Kante = 96;

        /// <summary>Zwei Fäden: Ein langsames Video hält so nicht alle anderen Zeilen auf.</summary>
        private const int MaxFäden = 2;

        /// <summary>Höchstzahl gemerkter Vorschaubilder, bei Hochformat je rund 60 KB.</summary>
        private const int MaxGemerkt = 500;

        private static readonly object _tor = new();

        /// <summary>Offene Aufträge, der jüngste zuerst: Bedient wird, was jetzt zu sehen ist.</summary>
        private static readonly List<(Image Ziel, string Datei)> _aufträge = new();

        /// <summary>Fertige Vorschaubilder; null steht für „hat keine Vorschau“.</summary>
        private static readonly Dictionary<string, ImageSource?> _gemerkt = new(StringComparer.OrdinalIgnoreCase);
        private static readonly Queue<string> _reihenfolge = new();

        private static int _fäden;

        /// <summary>Zählt mit <see cref="Leeren"/> hoch; ein älterer Ladevorgang merkt sich nichts mehr.</summary>
        private static int _stand;

        #region Angehängte Eigenschaften

        public static readonly DependencyProperty DateiProperty = DependencyProperty.RegisterAttached(
            "Datei", typeof(string), typeof(DateiVorschau), new PropertyMetadata(null, DateiGeändert));

        public static string? GetDatei(DependencyObject o) => (string?)o.GetValue(DateiProperty);

        public static void SetDatei(DependencyObject o, string? wert) => o.SetValue(DateiProperty, wert);

        /// <summary>
        /// Die Datei ist selbst ein Bild. Bei allen anderen setzt die Ansicht das
        /// Dateisymbol in die Ecke, sonst sähe ein Video aus wie ein Foto.
        /// </summary>
        public static readonly DependencyProperty IstBildProperty = DependencyProperty.RegisterAttached(
            "IstBild", typeof(bool), typeof(DateiVorschau), new PropertyMetadata(false));

        public static bool GetIstBild(DependencyObject o) => (bool)o.GetValue(IstBildProperty);

        public static void SetIstBild(DependencyObject o, bool wert) => o.SetValue(IstBildProperty, wert);

        private static void DateiGeändert(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (d is not Image bild)
                return;

            // Zeilen werden wiederverwendet: alter Auftrag und altes Bild gehören zur
            // vorigen Datei.
            Abmelden(bild);
            bild.Source = null;
            SetIstBild(bild, IstBilddatei(e.NewValue as string));

            bild.Loaded -= Geladen;
            bild.Unloaded -= Entladen;
            bild.Loaded += Geladen;
            bild.Unloaded += Entladen;

            if (bild.IsLoaded || DesignerProperties.GetIsInDesignMode(bild))
                Anfordern(bild);
        }

        private static void Geladen(object sender, RoutedEventArgs e)
        {
            if (sender is Image { Source: null } bild)
                Anfordern(bild);
        }

        private static void Entladen(object sender, RoutedEventArgs e) => Abmelden((Image)sender);

        #endregion

        /// <summary>
        /// Vergisst alle Vorschaubilder. Nötig, wenn sich Dateien unter gleichem Pfad
        /// geändert haben können — gemerkt wird nur nach Pfad.
        /// </summary>
        internal static void Leeren()
        {
            lock (_tor)
            {
                _stand++;
                _gemerkt.Clear();
                _reihenfolge.Clear();
            }
        }

        private static bool IstBilddatei(string? datei)
            => !string.IsNullOrEmpty(datei)
               && ByteDublettenService.Bildendungen.Contains(Path.GetExtension(datei).ToLowerInvariant());

        private static void Abmelden(Image bild)
        {
            lock (_tor)
                _aufträge.RemoveAll(a => ReferenceEquals(a.Ziel, bild));
        }

        private static void Anfordern(Image bild)
        {
            if (GetDatei(bild) is not { Length: > 0 } datei)
                return;

            // Die Dateien der Entwurfsdaten gibt es nicht — ein gezeichnetes Bild zeigt,
            // wo die Vorschau sitzt.
            if (DesignerProperties.GetIsInDesignMode(bild))
            {
                if (IstBilddatei(datei))
                    bild.Source = Entwurfsbild;
                return;
            }

            lock (_tor)
            {
                if (_gemerkt.TryGetValue(datei, out var vorhanden))
                {
                    bild.Source = vorhanden;
                    return;
                }

                _aufträge.RemoveAll(a => ReferenceEquals(a.Ziel, bild));
                _aufträge.Add((bild, datei));

                if (_fäden >= MaxFäden)
                    return;

                _fäden++;
            }

            // Eigener STA-Faden statt Threadpool: Die Vorschau-Erweiterungen der Shell
            // sind für ein Single-Threaded-Apartment gebaut.
            var faden = new Thread(Arbeite) { IsBackground = true, Name = "Dateivorschau" };
            faden.SetApartmentState(ApartmentState.STA);
            faden.Start();
        }

        private static void Arbeite()
        {
            while (true)
            {
                Image ziel;
                string datei;
                int stand;
                ImageSource? vorschau;
                bool bekannt;

                lock (_tor)
                {
                    int letzter = _aufträge.Count - 1;
                    if (letzter < 0)
                    {
                        _fäden--;
                        return;
                    }

                    (ziel, datei) = _aufträge[letzter];
                    _aufträge.RemoveAt(letzter);
                    stand = _stand;
                    bekannt = _gemerkt.TryGetValue(datei, out vorschau);
                }

                if (!bekannt)
                {
                    vorschau = IstBilddatei(datei) ? LadeBild(datei) : LadeVonWindows(datei);

                    lock (_tor)
                    {
                        if (stand == _stand && _gemerkt.TryAdd(datei, vorschau))
                        {
                            _reihenfolge.Enqueue(datei);
                            if (_reihenfolge.Count > MaxGemerkt)
                                _gemerkt.Remove(_reihenfolge.Dequeue());
                        }
                    }
                }

                if (vorschau is null)
                    continue;

                ziel.Dispatcher.BeginInvoke(() =>
                {
                    // Die Zeile kann inzwischen eine andere Datei zeigen.
                    if (string.Equals(GetDatei(ziel), datei, StringComparison.OrdinalIgnoreCase))
                        ziel.Source = vorschau;
                });
            }
        }

        private static ImageSource? LadeBild(string datei)
        {
            try
            {
                // FileShare.Delete: Die Vorschau darf einem Löschlauf nicht im Weg stehen.
                using var strom = new FileStream(datei, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);

                var bild = new BitmapImage();
                bild.BeginInit();
                bild.CacheOption = BitmapCacheOption.OnLoad;
                bild.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
                bild.DecodePixelWidth = Kante;
                bild.StreamSource = strom;
                bild.EndInit();
                bild.Freeze();
                return bild;
            }
            catch
            {
                return null;   // beschädigt, gesperrt oder weg: Dateisymbol
            }
        }

        private static ImageSource? LadeVonWindows(string datei)
        {
            IShellItemImageFactory? quelle = null;
            IntPtr bitmap = IntPtr.Zero;

            try
            {
                if (!File.Exists(datei))
                    return null;

                Guid iid = typeof(IShellItemImageFactory).GUID;
                if (SHCreateItemFromParsingName(datei, IntPtr.Zero, ref iid, out quelle) < 0 || quelle is null)
                    return null;

                // Nur echte Vorschaubilder; das Symbol der Dateiart hat die Zeile schon.
                if (quelle.GetImage(new SIZE { cx = Kante, cy = Kante }, SIIGBF_THUMBNAILONLY, out bitmap) < 0
                    || bitmap == IntPtr.Zero)
                    return null;

                var bild = Imaging.CreateBitmapSourceFromHBitmap(
                    bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bild.Freeze();
                return bild;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (bitmap != IntPtr.Zero)
                    DeleteObject(bitmap);
                if (quelle is not null)
                    Marshal.ReleaseComObject(quelle);
            }
        }

        #region Entwurfsbild

        private static ImageSource? _entwurfsbild;

        private static ImageSource Entwurfsbild => _entwurfsbild ??= ErzeugeEntwurfsbild();

        private static ImageSource ErzeugeEntwurfsbild()
        {
            static GeometryDrawing Fläche(string form, byte r, byte g, byte b)
                => new(new SolidColorBrush(Color.FromRgb(r, g, b)), null, Geometry.Parse(form));

            var gruppe = new DrawingGroup();
            gruppe.Children.Add(Fläche("M0,0 H40 V28 H0 Z", 0xDC, 0xE6, 0xEA));
            gruppe.Children.Add(Fläche("M27,8 A4,4 0 1 1 35,8 A4,4 0 1 1 27,8 Z", 0xF2, 0xD0, 0x8A));
            gruppe.Children.Add(Fläche("M0,28 L13,10 L24,28 Z", 0x8F, 0xA8, 0x9A));
            gruppe.Children.Add(Fläche("M14,28 L27,16 L40,28 Z", 0x6F, 0x8C, 0x7D));

            var bild = new DrawingImage(gruppe);
            bild.Freeze();
            return bild;
        }

        #endregion

        #region Shell

        private const int SIIGBF_THUMBNAILONLY = 0x08;

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(
            string pszPath, IntPtr pbc, ref Guid riid, out IShellItemImageFactory? ppv);

        [DllImport("gdi32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DeleteObject(IntPtr hObject);

        #endregion
    }
}
