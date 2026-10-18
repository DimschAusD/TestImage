using System;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace TestImage.Ansichten
{
    /// <summary>
    /// Normalansicht (Bearbeitungsmodus, IsImageMaximiert = false). Erbt den DataContext
    /// vom Host (MainWindow) und teilt sich das AufgabeViewModel. Enthält die aus MainWindow
    /// verschobenen Handler für Bildanzeige, Drag/Drop, Mausrad-Scroll und Popup-Platzierung.
    /// </summary>
    public partial class NormalAnsicht : UserControl
    {
        /// <summary>
        /// Eine Kachel der Bildleiste hat eine andere Datei zugewiesen bekommen.
        ///
        /// Feuert bei der ersten Erzeugung und — anders als <c>Loaded</c> — auch beim
        /// Recycling, wo die Kachel bestehen bleibt und nur ihren DataContext wechselt.
        ///
        /// Der alte Auftrag wird abgemeldet: Beim Ziehen der Bildlaufleiste laufen sonst
        /// Dutzende Anforderungen für Bilder auf, die längst wieder aus dem Sichtfenster
        /// gescrollt sind, und blockieren die, die gerade zu sehen sind.
        /// </summary>
        private void Miniatur_DataContextChanged(object sender, DependencyPropertyChangedEventArgs e)
        {
            MiniaturLader.Abmelden(e.OldValue as MeinBildchen);
            MiniaturLader.Anfordern(e.NewValue as MeinBildchen);
        }

        public NormalAnsicht()
        {
            InitializeComponent();

            Loaded += (_, _) =>
            {
                // Schnell-Listen-Popup rechtsbündig über der Miniaturleiste platzieren.
                POP_BildListe.CustomPopupPlacementCallback = BildListePopup_Platzierung;

                // Sanftes Einblenden bei jedem Bildwechsel.
                if (DataContext is AufgabeViewModel vm)
                    vm.PropertyChanged += OnVmPropertyChanged;

                EinsZuEinsAnwenden();
            };

            // Beim Zurückkehren aus dem Bildmodus das aktuelle Bild wieder zentrieren.
            //
            // Solange diese Ansicht eingeklappt ist, überspringt das Zentrier-Verhalten
            // jede Auswahländerung — die unsichtbare Leiste hat weder Sichtfenster noch
            // erzeugte Behälter. Im Vollbild kann man aber blättern und Bilder
            // verschieben; die Leiste steht danach irgendwo. Ohne diesen Aufruf bliebe
            // sie dort stehen. Die Vollbildansicht macht es umgekehrt genauso.
            Listbox_MiniaturBilder.IsVisibleChanged += (_, e) =>
            {
                if (e.NewValue is true)
                {
                    HorizontalListBoxBehavior.CenterNow(Listbox_MiniaturBilder);
                    MiniaturenNachfordern();
                }
            };

            // Miniaturen nachfordern: beim Scrollen und bei jeder Änderung der Liste.
            //
            // DataContextChanged an der Kachel allein reichte nicht — ohne Scrollen blieben
            // die Kacheln leer. Warum es dort ausfällt, weiss ich nicht abschliessend;
            // diese Nachforderung macht die Frage gegenstandslos, weil sie billig und
            // beliebig oft wiederholbar ist.
            Listbox_MiniaturBilder.AddHandler(
                ScrollViewer.ScrollChangedEvent,
                new ScrollChangedEventHandler((_, _) => MiniaturenNachfordern()));

            if (Listbox_MiniaturBilder.Items is INotifyCollectionChanged beobachtbar)
            {
                beobachtbar.CollectionChanged += (_, _) => MiniaturenNachfordern();
            }
        }

        private bool _nachforderungSteht;

        /// <summary>
        /// Stösst das Nachfordern der sichtbaren Miniaturen an — gesammelt, nicht je
        /// Ereignis.
        ///
        /// Beim Einlesen eines Ordners kommen tausende Änderungsmeldungen; ohne das Sammeln
        /// liefe die Schleife tausendfach. Und <c>Background</c> statt sofort, weil die
        /// Behälter erst nach dem Layout existieren — vorher fände die Schleife nichts.
        /// </summary>
        private void MiniaturenNachfordern()
        {
            if (_nachforderungSteht)
            {
                return;
            }

            _nachforderungSteht = true;

            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    _nachforderungSteht = false;
                    MiniaturLader.FordereSichtbareAn(Listbox_MiniaturBilder);
                }),
                DispatcherPriority.Background);
        }

        /// <summary>
        /// Platziert das Schnell-Listen-Popup oberhalb der Miniaturleiste und
        /// bündig mit deren rechter Kante (rechte Popup-Kante = rechte Leisten-Kante).
        /// </summary>
        private System.Windows.Controls.Primitives.CustomPopupPlacement[] BildListePopup_Platzierung(
            Size popupSize, Size zielSize, Point offset)
        {
            double x = zielSize.Width - popupSize.Width; // rechtsbündig
            double y = -popupSize.Height;                // oberhalb der Leiste
            return new[]
            {
                new System.Windows.Controls.Primitives.CustomPopupPlacement(
                    new Point(x, y),
                    System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)
            };
        }

        private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(AufgabeViewModel.DisplayImage))
                EinblendenBild();

            if (e.PropertyName == nameof(AufgabeViewModel.ImageStretch))
                EinsZuEinsAnwenden();

            // Neues Bild bei gleicher Kachelgrösse: SizeChanged bleibt aus, also hier.
            if (e.PropertyName is nameof(AufgabeViewModel.AnzeigeBild)
                or nameof(AufgabeViewModel.DisplayImage)
                or nameof(AufgabeViewModel.OriginalImageWidth))
                MassstabNachLayout();

            if (e.PropertyName == nameof(AufgabeViewModel.IsSuchleisteOffen))
                ZeigeSuchfenster((sender as AufgabeViewModel)?.IsSuchleisteOffen == true);
        }

        #region Werkzeugfenster Bildersuche

        /// <summary>
        /// Ein einziges Fenster für die ganze Sitzung. Beim Schliessen wird es nur
        /// versteckt, damit Grösse und Position erhalten bleiben.
        /// </summary>
        private IndexSuchFenster? _suchFenster;

        /// <summary>
        /// Öffnet oder versteckt das Werkzeugfenster mit der Bildersuche.
        ///
        /// Fensterverwaltung gehört nicht ins ViewModel — das weiss nichts von Fenstern.
        /// Es setzt nur <c>IsSuchleisteOffen</c>, und die Ansicht reagiert darauf.
        /// </summary>
        private void ZeigeSuchfenster(bool zeigen)
        {
            if (!zeigen)
            {
                _suchFenster?.Hide();
                return;
            }

            if (_suchFenster is null)
            {
                var besitzer = Window.GetWindow(this);

                _suchFenster = new IndexSuchFenster
                {
                    Owner = besitzer,

                    // Ein Fenster erbt den DataContext nicht vom Besitzer – hier
                    // ausdrücklich weiterreichen, damit das Panel dasselbe ViewModel sieht.
                    DataContext = DataContext
                };

                // Beim Beenden der Anwendung wirklich schliessen, sonst bliebe das
                // abgefangene Schliessen hängen und die Anwendung liefe weiter.
                if (besitzer is not null)
                {
                    besitzer.Closing += (_, _) =>
                    {
                        if (_suchFenster is null) return;
                        _suchFenster.DarfEndgueltigSchliessen = true;
                        _suchFenster.Close();
                    };
                }
            }

            _suchFenster.Show();

            if (_suchFenster.WindowState == WindowState.Minimized)
                _suchFenster.WindowState = WindowState.Normal;

            _suchFenster.Activate();
        }

        #endregion

        /// <summary>
        /// Senkrechtes Wackeln des Bildes – Rückmeldung, wenn das Verschieben nach unten
        /// gerade nicht geht. Gleiche Bewegung wie das waagerechte Wackeln der
        /// Vollbildansicht; der Transform dafür sitzt bereits auf <c>imgCurrent</c>.
        /// </summary>
        public void ShakeImageSenkrecht(bool nachUnten)
        {
            double d = nachUnten ? 1 : -1;
            var anim = new DoubleAnimationUsingKeyFrames();
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(d * 14, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(55))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(d * -10, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(d * 7, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(185))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(d * -4, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(245))));
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(300))));
            imgShakeTransform.BeginAnimation(TranslateTransform.YProperty, anim);
        }

        /// <summary>Blendet das aktuelle Bild bei jedem Bildwechsel sanft ein.</summary>
        private void EinblendenBild()
        {
            imgCurrent.BeginAnimation(UIElement.OpacityProperty, null);
            imgCurrent.Opacity = 0;

            var einblenden = new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(250))
            {
                EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut }
            };
            imgCurrent.BeginAnimation(UIElement.OpacityProperty, einblenden);
        }

        private bool _massstabSteht;

        /// <summary>
        /// Rechnet den Massstab neu, sobald das Layout steht. Unmittelbar nach dem
        /// Bildwechsel trüge <c>ActualWidth</c> noch die Grösse des alten Bildes.
        /// </summary>
        private void MassstabNachLayout()
        {
            if (_massstabSteht)
                return;

            _massstabSteht = true;
            Dispatcher.BeginInvoke(
                new Action(() =>
                {
                    _massstabSteht = false;
                    MassstabZeigen();
                }),
                DispatcherPriority.Loaded);
        }

        /// <summary>
        /// Anzeige-Massstab: Bildschirmpunkte je Bildpunkt der <i>Datei</i>.
        ///
        /// Eine Zahl statt zweier: Bei Stretch.Uniform sind beide Achsen gleich skaliert.
        /// „ScaleX: 0,42, ScaleY: 0,42" nannte denselben Wert zweimal und las sich wie
        /// Debug-Ausgabe.
        ///
        /// <b>Bezug ist die Originalbreite, nicht <c>PixelWidth</c> des Quellbilds.</b>
        /// Angezeigt wird nie die Datei selbst, sondern eine verkleinerte Fassung: zuerst
        /// die 100-Pixel-Vorschau, dann ein auf Bildschirmgrösse dekodiertes Bild. Gegen
        /// deren Breite gerechnet, stand bei der Vorschau etwa „1150 %", und weil das
        /// grosse Bild danach meist dieselbe Kachelgrösse ergibt, feuerte SizeChanged
        /// nicht mehr — die falsche Zahl blieb stehen. Gerade beim ersten Bild nach einem
        /// Abwurf, das als Vorschau vorausgeschickt wird. Und ein grosses Foto, auf
        /// 2560 Punkte dekodiert, erschien mehr als doppelt so gross, wie es ist.
        ///
        /// <b>Mal Bildschirmskalierung:</b> <c>ActualWidth</c> zählt geräteunabhängige
        /// Einheiten. Bei 125 % sind das 1,25 Bildschirmpunkte je Einheit; ohne den Faktor
        /// stünde „80 %", wo jeder Bildpunkt genau einen Bildschirmpunkt belegt.
        /// </summary>
        /// <summary>
        /// In Originalgrösse einen Bildpunkt auf genau einen Bildschirmpunkt legen.
        ///
        /// Stretch.None zeichnet ein Bild mit 96 dpi in geräteunabhängigen Einheiten — bei
        /// 125 % Windows-Skalierung also um 1,25 vergrössert, und „Originalgrösse" wäre
        /// unscharf aufgeblasen. Die LayoutTransform nimmt den Faktor zurück; der
        /// ScrollViewer rechnet sie in seine Bildlaufleisten ein. Eingepasst bleibt sie
        /// neutral, dort füllt das Bild ohnehin die Fläche.
        /// </summary>
        private void EinsZuEinsAnwenden()
        {
            double skalierung = VisualTreeHelper.GetDpi(imgCurrent).DpiScaleX;
            bool original = (DataContext as AufgabeViewModel)?.ImageStretch == Stretch.None;

            imgCurrent.LayoutTransform = original && Math.Abs(skalierung - 1.0) > 0.001
                ? new ScaleTransform(1.0 / skalierung, 1.0 / skalierung)
                : Transform.Identity;

            MassstabNachLayout();
        }

        /// <summary>Fenster auf einen Monitor mit anderer Skalierung gezogen.</summary>
        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi)
        {
            base.OnDpiChanged(oldDpi, newDpi);
            EinsZuEinsAnwenden();
        }

        private void MassstabZeigen()
        {
            // ActualWidth ist die Breite vor der LayoutTransform aus EinsZuEinsAnwenden.
            double breite = imgCurrent.ActualWidth
                * ((imgCurrent.LayoutTransform as ScaleTransform)?.ScaleX ?? 1.0);
            int original = (DataContext as AufgabeViewModel)?.OriginalImageWidth ?? -1;

            if (imgCurrent.Source is null || breite <= 0 || original <= 0)
            {
                TXT_Bildmassstab.Text = "—";
                return;
            }

            double bildschirmpunkte = breite * VisualTreeHelper.GetDpi(imgCurrent).DpiScaleX;
            TXT_Bildmassstab.Text = $"{bildschirmpunkte / original * 100:F0} %";
        }

        private void imgCurrent_SizeChanged(object sender, SizeChangedEventArgs e)
        {
            MassstabZeigen();

            scdd.ScrollToHorizontalOffset(0);
            scdd.ScrollToVerticalOffset(0);
            _scrollZielH = 0;
            _scrollZielV = 0;
        }

        /// <summary>
        /// Erster Klick irgendwo in der Ansicht blendet die Meldungskarte aus.
        ///
        /// Die Karte meldet den Ausgang des letzten Drops — etwa dass ein stehender Filter
        /// das abgelegte Bild versteckt. Sie blieb danach stehen, bis irgendein Vorgang
        /// ihren Text überschrieb, und stand damit oft noch da, wenn längst weitergearbeitet
        /// wurde. Wer klickt, hat sie gelesen.
        ///
        /// Preview, damit es auch dann greift, wenn das angeklickte Element das Ereignis
        /// selbst verbraucht — Knöpfe tun das. Läuft gerade ein Vorgang, hält CanExecute im
        /// ViewModel dagegen: Dann trägt die Karte Restzeit und Durchsatz.
        /// </summary>
        private void Ansicht_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (DataContext is AufgabeViewModel vm
                && vm.CommandExecuteMeldungSchliessenCommand.CanExecute(null))
            {
                vm.CommandExecuteMeldungSchliessenCommand.Execute(null);
            }
        }

        private void scdd_DragEnter(object sender, DragEventArgs e)
        {
            // Bild aus der eigenen Miniaturleiste: kein Ablage-Hinweis, es soll nach draussen.
            if (FileDragDropHelper.IstEigenerZug(e))
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
                return;
            }

            if (e.Data.GetDataPresent(DataFormats.FileDrop))
            {
                BRD_DropOverlay.Visibility = Visibility.Visible;
                e.Effects = DragDropEffects.Copy;
                e.Handled = true;
            }
        }

        private void scdd_DragLeave(object sender, DragEventArgs e)
        {
            BRD_DropOverlay.Visibility = Visibility.Collapsed;
        }

        private void scdd_Drop(object sender, DragEventArgs e)
        {
            BRD_DropOverlay.Visibility = Visibility.Collapsed;
        }

        #region Miniatur herausziehen

        private Point? _ziehStart;
        private MeinBildchen? _ziehBild;

        /// <summary>
        /// Merkt sich, welche Miniatur gegriffen wurde. Gezogen wird erst in
        /// <see cref="Miniatur_Ziehen"/>, wenn die Maus weit genug gewandert ist — ein
        /// gewöhnlicher Klick wählt nur aus wie bisher.
        ///
        /// Nur über einer Kachel: Ohne diese Prüfung würde ein Zug an der Bildlaufleiste
        /// das ausgewählte Bild mitnehmen.
        /// </summary>
        private void Miniatur_ZiehenStart(object sender, MouseButtonEventArgs e)
        {
            var kachel = e.OriginalSource is DependencyObject quelle
                ? ItemsControl.ContainerFromElement(Listbox_MiniaturBilder, quelle) as ListBoxItem
                : null;

            _ziehBild = kachel?.DataContext as MeinBildchen;
            _ziehStart = _ziehBild is null ? null : e.GetPosition(Listbox_MiniaturBilder);
        }

        /// <summary>
        /// Zieht die gegriffene Miniatur als Datei aus der Anwendung heraus — in den
        /// Explorer, ein Mailprogramm, einen Browser, ein Bildprogramm.
        ///
        /// <b>Nur kopieren, nie verschieben.</b> Erlaubte man Move, nähme der Explorer die
        /// Datei beim Ablegen auf demselben Laufwerk aus dem Ordner — dort ist Verschieben
        /// seine Vorgabe —, und die Liste zeigte ein Bild, das es nicht mehr gibt. Wegräumen läuft über die
        /// eigenen Ablagen.
        ///
        /// Das Kennzeichen <see cref="FileDragDropHelper.EigenerZugFormat"/> sorgt dafür,
        /// dass ein Abwurf auf die eigene Bildfläche nichts neu einliest.
        /// </summary>
        private void Miniatur_Ziehen(object sender, MouseEventArgs e)
        {
            if (_ziehStart is not Point start || _ziehBild is null)
            {
                return;
            }

            if (e.LeftButton != MouseButtonState.Pressed)
            {
                _ziehStart = null;
                _ziehBild = null;
                return;
            }

            Vector weg = e.GetPosition(Listbox_MiniaturBilder) - start;
            if (Math.Abs(weg.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(weg.Y) < SystemParameters.MinimumVerticalDragDistance)
            {
                return;
            }

            var bild = _ziehBild;
            _ziehStart = null;
            _ziehBild = null;

            // Ein einzelner Plattenzugriff auf eine ausdrückliche Geste hin. Ohne ihn
            // bekäme die fremde Anwendung einen Pfad ins Leere, wenn die Datei inzwischen
            // verschoben wurde.
            if (string.IsNullOrEmpty(bild.BName) || !System.IO.File.Exists(bild.BName))
            {
                return;
            }

            var daten = new DataObject(DataFormats.FileDrop, new[] { bild.BName });
            daten.SetData(FileDragDropHelper.EigenerZugFormat, true);

            DragDrop.DoDragDrop(Listbox_MiniaturBilder, daten, DragDropEffects.Copy);
        }

        #endregion

        private double _scrollZielH;
        private double _scrollZielV;
        private bool _scrollLäuft;

        private void Scdd_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            var sv = (ScrollViewer)sender;
            if (sv.HorizontalScrollBarVisibility == ScrollBarVisibility.Disabled)
                return;

            double viewW = sv.ViewportWidth;
            double viewH = sv.ViewportHeight;
            if (viewW <= 0 || viewH <= 0) return;

            Point maus = e.GetPosition(sv);
            double dx = maus.X - viewW / 2.0;
            double dy = maus.Y - viewH / 2.0;

            double absDx = Math.Abs(dx);
            double absDy = Math.Abs(dy);
            double summe = absDx + absDy;
            if (summe < 1) summe = 1;

            double anteilH = absDx / summe;
            double anteilV = absDy / summe;

            double stärke = -e.Delta * 0.8;

            if (!_scrollLäuft)
            {
                _scrollZielH = sv.HorizontalOffset;
                _scrollZielV = sv.VerticalOffset;
            }

            _scrollZielH += stärke * anteilH * Math.Sign(dx);
            _scrollZielV += stärke * anteilV * Math.Sign(dy);

            double maxH = sv.ScrollableWidth;
            double maxV = sv.ScrollableHeight;
            _scrollZielH = Math.Max(0, Math.Min(_scrollZielH, maxH));
            _scrollZielV = Math.Max(0, Math.Min(_scrollZielV, maxV));

            if (!_scrollLäuft)
            {
                _scrollLäuft = true;
                CompositionTarget.Rendering += SmoothScroll_Tick;
            }

            e.Handled = true;
        }

        private void SmoothScroll_Tick(object? sender, EventArgs e)
        {
            const double lerp = 0.18;
            const double schwelle = 0.5;

            double aktH = scdd.HorizontalOffset;
            double aktV = scdd.VerticalOffset;

            double neuH = aktH + (_scrollZielH - aktH) * lerp;
            double neuV = aktV + (_scrollZielV - aktV) * lerp;

            scdd.ScrollToHorizontalOffset(neuH);
            scdd.ScrollToVerticalOffset(neuV);

            if (Math.Abs(_scrollZielH - neuH) < schwelle &&
                Math.Abs(_scrollZielV - neuV) < schwelle)
            {
                scdd.ScrollToHorizontalOffset(_scrollZielH);
                scdd.ScrollToVerticalOffset(_scrollZielV);
                CompositionTarget.Rendering -= SmoothScroll_Tick;
                _scrollLäuft = false;
            }
        }
    }
}
