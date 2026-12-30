using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace TestImage
{
    /// <summary>
    /// IFileDragDropTarget Interface
    /// </summary>
    public interface IFileDragDropTarget
    {
        // https://stackoverflow.com/questions/5916154/how-to-handle-drag-drop-without-violating-mvvm-principals
        /*void*/  Task OnFileDrop(string[] filepaths);
    }

    /// <summary>
    /// FileDragDropHelper
    /// </summary>
    public static class FileDragDropHelper
    {
        /// <summary>
        /// Kennzeichen eines Zugs, der aus der eigenen Miniaturleiste kommt.
        ///
        /// Herausgezogen wird ein Bild, um es in einer anderen Anwendung abzulegen. Landet
        /// es dabei versehentlich auf der eigenen Bildfläche, liefe sonst dasselbe wie bei
        /// einem Abwurf aus dem Explorer: Der Ordner würde neu eingelesen. Am Kennzeichen
        /// erkennen die eigenen Ablageflächen den Zug und lehnen ihn ab.
        /// </summary>
        internal const string EigenerZugFormat = "TestImage.MiniaturZug";

        /// <summary>True, wenn der Zug aus der eigenen Miniaturleiste stammt.</summary>
        internal static bool IstEigenerZug(DragEventArgs e)
        {
            try
            {
                return e.Data.GetDataPresent(EigenerZugFormat);
            }
            catch
            {
                return false;
            }
        }

        public static bool GetIsFileDragDropEnabled(DependencyObject obj)
        {
            return (bool)obj?.GetValue(IsFileDragDropEnabledProperty);
        }

        public static void SetIsFileDragDropEnabled(DependencyObject obj, bool value)
        {
            obj?.SetValue(IsFileDragDropEnabledProperty, value);
        }

        public static bool GetFileDragDropTarget(DependencyObject obj)
        {
            return (bool)obj?.GetValue(FileDragDropTargetProperty);
        }

        public static void SetFileDragDropTarget(DependencyObject obj, bool value)
        {
            obj?.SetValue(FileDragDropTargetProperty, value);
        }

        public static readonly DependencyProperty IsFileDragDropEnabledProperty =
                DependencyProperty.RegisterAttached("IsFileDragDropEnabled", typeof(bool), typeof(FileDragDropHelper), new PropertyMetadata(OnFileDragDropEnabled));

        public static readonly DependencyProperty FileDragDropTargetProperty =
                DependencyProperty.RegisterAttached("FileDragDropTarget", typeof(object), typeof(FileDragDropHelper), null);

        private static void OnFileDragDropEnabled(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            if (e.NewValue == e.OldValue) return;

            // FrameworkElement, nicht Control: An einem Image oder Grid hängte sich der
            // Handler sonst wortlos nicht an — die Ablage war dort tot, ohne Hinweis.
            var element = d as FrameworkElement;
            if (element != null)
            {
                element.Drop += OnDrop;
                element.DragOver += BeimEigenenZugAblehnen;
            }
        }

        /// <summary>Zeigt beim eigenen Zug das Verbotszeichen statt des Kopier-Zeigers.</summary>
        private static void BeimEigenenZugAblehnen(object sender, DragEventArgs e)
        {
            if (IstEigenerZug(e))
            {
                e.Effects = DragDropEffects.None;
                e.Handled = true;
            }
        }

        private static void OnDrop(object _sender, DragEventArgs _dragEventArgs)
        {
            if (IstEigenerZug(_dragEventArgs))
            {
                return;
            }

            var dataContext = ((FrameworkElement)_sender).DataContext;
            if (!(dataContext is IFileDragDropTarget filesDropped))
            {
                if (dataContext != null)
                {
                    System.Diagnostics.Trace.TraceError($"Binding error, '{dataContext.GetType().Name}' doesn't implement '{nameof(IFileDragDropTarget)}'.");
                }

                return;
            }

            if (!_dragEventArgs.Data.GetDataPresent(DataFormats.FileDrop))
            {
                return;
            }

            if (_dragEventArgs.Data.GetData(DataFormats.FileDrop) is string[] files)
            {
                filesDropped.OnFileDrop(files);

                // Nachgereicht: Während dieser Rückmeldung hängt der Explorer noch am Zug.
                var fläche = (FrameworkElement)_sender;
                fläche.Dispatcher.BeginInvoke(
                    () => FensterVordergrund.Hole(Window.GetWindow(fläche)),
                    System.Windows.Threading.DispatcherPriority.Input);
            }
        }
    }
}
