using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Legt Dateien und Ordner in den Papierkorb — und löscht nie still endgültig,
    /// wenn der Papierkorb versprochen war.
    ///
    /// Nicht über Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile mit
    /// <c>RecycleOption.SendToRecycleBin</c>: Darunter liegt SHFileOperation mit
    /// FOF_NOCONFIRMATION. Kann Windows ein Element nicht in den Papierkorb legen, fragt
    /// es „endgültig löschen?" und beantwortet das selbst mit Ja. Das trifft Dateien,
    /// die grösser sind als der Papierkorb des Laufwerks, Laufwerke, auf denen der
    /// Papierkorb abgeschaltet ist („Dateien sofort löschen"), und — wenn das Manifest
    /// longPathAware enthält — alles über 260 Zeichen. Kein Fehler, kein Hinweis; die
    /// Datei ist einfach weg.
    ///
    /// Deshalb IFileOperation, mit einem Beobachter dazwischen: Vor
    /// jedem Element sagt Windows in PreDeleteItem, ob es in den Papierkorb wandert
    /// (TSF_DELETE_RECYCLE_IF_POSSIBLE). Fehlt das Zeichen und ist endgültiges Löschen
    /// nicht erlaubt, bricht der Beobachter ab — ohne Dialog, das Element bleibt liegen.
    ///
    /// Pfade über 260 Zeichen kann die Shell nur über die 8.3-Kurznamen in den Papierkorb
    /// legen. Viele Laufwerke führen keine; für sie gibt es <see cref="ÜberKurzenPfad"/>.
    /// </summary>
    internal static class Papierkorb
    {
        /// <summary>
        /// Verschiebt <paramref name="pfad"/> (Datei oder Ordner) in den Papierkorb.
        /// </summary>
        /// <param name="endgültigErlaubt">
        /// true nur dort, wo der Nutzer dem endgültigen Löschen schon zugestimmt hat
        /// (Laufwerk ohne Papierkorb, siehe PapierkorbWarnung). Sonst wird ein Element,
        /// das nicht in den Papierkorb passt, nicht angefasst.
        /// </param>
        /// <exception cref="PapierkorbVerweigertException">
        /// Windows hätte endgültig gelöscht; nichts ist passiert.
        /// </exception>
        internal static void Wegräumen(string pfad, bool endgültigErlaubt)
        {
            string voll = Path.GetFullPath(pfad);

            if (voll.Length < ShellGrenze)
            {
                WegräumenMitShell(voll, endgültigErlaubt);
                return;
            }

            // Ohne Papierkorb bringt die Shell bei langen Pfaden nichts ein ausser ihren
            // eigenen Fehlerdialogen.
            if (endgültigErlaubt)
            {
                EndgültigLöschen(voll);
                return;
            }

            try
            {
                WegräumenMitShell(voll, endgültigErlaubt: false);
            }
            catch (Exception ex) when (
                ex is PapierkorbVerweigertException or COMException or ArgumentException
                    or FileNotFoundException or DirectoryNotFoundException or PathTooLongException
                && (File.Exists(voll) || Directory.Exists(voll)))
            {
                ÜberKurzenPfad(voll);
            }
        }

        /// <summary>Ab dieser Länge (MAX_PATH) braucht die Shell Kurznamen.</summary>
        private const int ShellGrenze = 260;

        /// <summary>
        /// Legt ein Element in den Papierkorb, dessen Pfad der Shell zu lang ist: Es wird
        /// in den nächsten Ordner darüber umbenannt, dessen Pfad kurz genug ist, von dort
        /// weggeräumt, und der Papierkorb bekommt den echten Herkunftspfad eingetragen.
        /// „Wiederherstellen" führt dadurch an den alten Ort.
        ///
        /// Ob es in den Papierkorb passt, entscheidet weiterhin Windows. Sagt es nein,
        /// wird zurückbenannt und die Verweigerung gemeldet.
        /// </summary>
        private static void ÜberKurzenPfad(string voll)
        {
            string endung = File.Exists(voll) ? Path.GetExtension(voll) : string.Empty;
            if (endung.Length > 20)
                endung = string.Empty;

            string name = $"~Papierkorb_{Guid.NewGuid():N}{endung}";

            string? ordner = Path.GetDirectoryName(voll);
            while (ordner is not null && ordner.Length + 1 + name.Length >= ShellGrenze)
                ordner = Path.GetDirectoryName(ordner);

            if (ordner is null)
                throw new PapierkorbVerweigertException(voll);

            string kurz = Path.Combine(ordner, name);
            Umbenennen(voll, kurz);

            string? imPapierkorb;
            try
            {
                imPapierkorb = WegräumenMitShell(kurz, endgültigErlaubt: false);
            }
            catch (Exception ex)
            {
                if (File.Exists(kurz) || Directory.Exists(kurz))
                    Zurückbenennen(kurz, voll);

                if (ex is PapierkorbVerweigertException)
                    throw new PapierkorbVerweigertException(voll);

                throw;
            }

            TrageHerkunftEin(imPapierkorb, voll);
        }

        /// <summary>
        /// Benennt um, ohne je zu kopieren: File.Move wiche über eine Laufwerksgrenze
        /// (eingehängter Datenträger im Pfad) still auf Kopieren und Löschen aus.
        /// </summary>
        private static void Umbenennen(string von, string nach)
        {
            if (!MoveFileExW(MitPräfix(von), MitPräfix(nach), 0))
                Marshal.ThrowExceptionForHR(Marshal.GetHRForLastWin32Error());
        }

        /// <summary>Mehrere Anläufe, weil ein Virenscanner die Datei kurz halten kann.</summary>
        private static void Zurückbenennen(string kurz, string voll)
        {
            for (int versuch = 1; ; versuch++)
            {
                try
                {
                    Umbenennen(kurz, voll);
                    return;
                }
                catch (Exception) when (versuch < 10)
                {
                    Thread.Sleep(200);
                }
            }
        }

        /// <summary>
        /// Schreibt den Herkunftspfad in die Begleitdatei des Papierkorbs. Zu jedem
        /// Element <c>$Rxxxxxx</c> liegt dort eine <c>$Ixxxxxx</c>: Version (2), Grösse,
        /// Löschzeit (je 8 Byte), Zeichenzahl (4 Byte), Pfad in UTF-16 mit Schlussnull.
        /// Lange Pfade stehen darin mit <c>\\?\</c>, wie Windows es selbst tut.
        ///
        /// Misslingt das, liegt das Element trotzdem sicher im Papierkorb, nur unter dem
        /// Zwischennamen. Deshalb keine Ausnahme.
        /// </summary>
        private static void TrageHerkunftEin(string? imPapierkorb, string herkunft)
        {
            try
            {
                string name = Path.GetFileName(imPapierkorb) ?? string.Empty;
                if (!name.StartsWith("$R", StringComparison.OrdinalIgnoreCase))
                    return;

                string begleiter = Path.Combine(Path.GetDirectoryName(imPapierkorb)!, "$I" + name.Substring(2));

                // Öffnen statt neu anlegen: Anlegen scheitert an versteckten Dateien.
                using var strom = new FileStream(begleiter, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
                using var leser = new BinaryReader(strom);
                if (leser.ReadInt64() != 2)
                    return;

                string pfad = MitPräfix(herkunft) + "\0";
                strom.Position = 24;
                strom.Write(BitConverter.GetBytes(pfad.Length));
                strom.Write(Encoding.Unicode.GetBytes(pfad));
                strom.SetLength(strom.Position);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Debug.WriteLine($"[Papierkorb] Herkunft nicht eingetragen: {ex.Message}");
            }
        }

        /// <summary>
        /// Löscht am Papierkorb vorbei. Ordner von unten nach oben und nie rekursiv:
        /// Taucht darin doch noch eine Datei auf, scheitert es, statt sie mitzunehmen.
        /// </summary>
        private static void EndgültigLöschen(string voll)
        {
            if (!Directory.Exists(voll))
            {
                var attribute = File.GetAttributes(voll);
                if ((attribute & FileAttributes.ReadOnly) != 0)
                    File.SetAttributes(voll, attribute & ~FileAttributes.ReadOnly);

                File.Delete(voll);
                return;
            }

            // Verknüpfte Ordner nur selbst entfernen, nicht hineinsteigen.
            if (new DirectoryInfo(voll).LinkTarget is null)
            {
                foreach (string unter in Directory.GetDirectories(voll))
                    EndgültigLöschen(unter);
            }

            Directory.Delete(voll, recursive: false);
        }

        private static string MitPräfix(string pfad)
            => pfad.StartsWith(@"\\?\", StringComparison.Ordinal) ? pfad
               : pfad.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + pfad.Substring(2)
               : @"\\?\" + pfad;

        /// <returns>Pfad des Elements im Papierkorb, sofern Windows ihn nennt.</returns>
        private static string? WegräumenMitShell(string voll, bool endgültigErlaubt)
        {
            Guid iidShellItem = typeof(IShellItem).GUID;
            int hr = SHCreateItemFromParsingName(voll, IntPtr.Zero, ref iidShellItem, out IShellItem element);
            if (hr < 0)
                Marshal.ThrowExceptionForHR(hr);

            var operation = (IFileOperation)Activator.CreateInstance(
                Type.GetTypeFromCLSID(ClsidFileOperation, throwOnError: true)!)!;

            try
            {
                // Dieselben Schalter wie zuvor bei UIOption.OnlyErrorDialogs (keine
                // Fortschrittsanzeige, keine Rückfragen, Fehlerdialoge bleiben), dazu
                // ausdrücklich der Papierkorb.
                operation.SetOperationFlags(
                    FOF_SILENT | FOF_NOCONFIRMATION | FOF_ALLOWUNDO
                    | FOF_NO_CONNECTED_ELEMENTS | FOFX_RECYCLEONDELETE);

                var beobachter = new Beobachter(endgültigErlaubt);
                operation.DeleteItem(element, beobachter);

                hr = operation.PerformOperations();

                if (beobachter.HatVerweigert)
                    throw new PapierkorbVerweigertException(voll);

                if (hr < 0)
                    Marshal.ThrowExceptionForHR(hr);

                operation.GetAnyOperationsAborted(out bool abgebrochen);
                if (abgebrochen)
                    throw new IOException($"Das Löschen wurde abgebrochen: {voll}");

                return beobachter.ImPapierkorb;
            }
            finally
            {
                Marshal.ReleaseComObject(operation);
                Marshal.ReleaseComObject(element);
            }
        }

        #region COM

        private static readonly Guid ClsidFileOperation = new("3ad05575-8857-4850-9277-11b85bdb8e09");

        private const uint FOF_SILENT = 0x0004;
        private const uint FOF_NOCONFIRMATION = 0x0010;
        private const uint FOF_ALLOWUNDO = 0x0040;
        private const uint FOF_NO_CONNECTED_ELEMENTS = 0x2000;
        private const uint FOFX_RECYCLEONDELETE = 0x00080000;

        /// <summary>PreDeleteItem: Das Element wandert in den Papierkorb.</summary>
        private const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x0080;

        private const int S_OK = 0;
        private const int E_ABORT = unchecked((int)0x80004004);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int SHCreateItemFromParsingName(
            string pszPath, IntPtr pbc, ref Guid riid, out IShellItem ppv);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool MoveFileExW(string lpExistingFileName, string lpNewFileName, uint dwFlags);

        /// <summary>GetDisplayName: Pfad im Dateisystem.</summary>
        private const uint SIGDN_FILESYSPATH = 0x80058000;

        [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation
        {
            void Advise(IFileOperationProgressSink pfops, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOperationFlags(uint dwOperationFlags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
            void SetProgressDialog(IntPtr popd);
            void SetProperties(IntPtr pproparray);
            void SetOwnerWindow(IntPtr hwndOwner);
            void ApplyPropertiesToItem(IShellItem psiItem);
            void ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems);
            void RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IFileOperationProgressSink? pfopsItem);
            void RenameItems([MarshalAs(UnmanagedType.IUnknown)] object pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            void MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, IFileOperationProgressSink? pfopsItem);
            void MoveItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems, IShellItem psiDestinationFolder);
            void CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszCopyName, IFileOperationProgressSink? pfopsItem);
            void CopyItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems, IShellItem psiDestinationFolder);
            void DeleteItem(IShellItem psiItem, IFileOperationProgressSink? pfopsItem);
            void DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems);
            void NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string? pszTemplateName, IFileOperationProgressSink? pfopsItem);

            // Liefert den HRESULT zurück, statt zu werfen: Ein vom Beobachter
            // verweigertes Element soll als solches gemeldet werden, nicht als
            // „Vorgang abgebrochen".
            [PreserveSig] int PerformOperations();

            void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool pfAnyOperationsAborted);
        }

        [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperationProgressSink
        {
            [PreserveSig] int StartOperations();
            [PreserveSig] int FinishOperations(int hrResult);
            [PreserveSig] int PreRenameItem(uint dwFlags, IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            [PreserveSig] int PostRenameItem(uint dwFlags, IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, int hrRename, IShellItem psiNewlyCreated);
            [PreserveSig] int PreMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            [PreserveSig] int PostMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, int hrMove, IShellItem psiNewlyCreated);
            [PreserveSig] int PreCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            [PreserveSig] int PostCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, int hrCopy, IShellItem psiNewlyCreated);
            [PreserveSig] int PreDeleteItem(uint dwFlags, IShellItem psiItem);
            [PreserveSig] int PostDeleteItem(uint dwFlags, IShellItem psiItem, int hrDelete, IShellItem? psiNewlyCreated);
            [PreserveSig] int PreNewItem(uint dwFlags, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            [PreserveSig] int PostNewItem(uint dwFlags, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, [MarshalAs(UnmanagedType.LPWStr)] string pszTemplateName, uint dwFileAttributes, int hrNew, IShellItem psiNewItem);
            [PreserveSig] int UpdateProgress(uint iWorkTotal, uint iWorkSoFar);
            [PreserveSig] int ResetTimer();
            [PreserveSig] int PauseTimer();
            [PreserveSig] int ResumeTimer();
        }

        /// <summary>
        /// Hält das Löschen an, sobald Windows ein Element nicht in den Papierkorb legen
        /// würde. Bei einem leeren Ordner kommt PreDeleteItem für jeden Unterordner
        /// einzeln; schon einer ohne Papierkorb hält alles an.
        /// </summary>
        private sealed class Beobachter : IFileOperationProgressSink
        {
            private readonly bool _endgültigErlaubt;

            public Beobachter(bool endgültigErlaubt) => _endgültigErlaubt = endgültigErlaubt;

            public bool HatVerweigert { get; private set; }

            public int PreDeleteItem(uint dwFlags, IShellItem psiItem)
            {
                if (_endgültigErlaubt || (dwFlags & TSF_DELETE_RECYCLE_IF_POSSIBLE) != 0)
                    return S_OK;

                HatVerweigert = true;
                return E_ABORT;
            }

            /// <summary>Wo das zuletzt weggeräumte Element im Papierkorb liegt.</summary>
            public string? ImPapierkorb { get; private set; }

            public int PostDeleteItem(uint dwFlags, IShellItem psiItem, int hrDelete, IShellItem? psiNewlyCreated)
            {
                if (hrDelete < 0 || psiNewlyCreated is null)
                    return S_OK;

                // Eine Ausnahme liefe hier in die Shell hinein.
                try
                {
                    psiNewlyCreated.GetDisplayName(SIGDN_FILESYSPATH, out IntPtr text);
                    ImPapierkorb = Marshal.PtrToStringUni(text);
                    Marshal.FreeCoTaskMem(text);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"[Papierkorb] Ablageort nicht lesbar: {ex.Message}");
                }

                return S_OK;
            }

            public int StartOperations() => S_OK;
            public int FinishOperations(int hrResult) => S_OK;
            public int PreRenameItem(uint dwFlags, IShellItem psiItem, string pszNewName) => S_OK;
            public int PostRenameItem(uint dwFlags, IShellItem psiItem, string pszNewName, int hrRename, IShellItem psiNewlyCreated) => S_OK;
            public int PreMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName) => S_OK;
            public int PostMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName, int hrMove, IShellItem psiNewlyCreated) => S_OK;
            public int PreCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName) => S_OK;
            public int PostCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName, int hrCopy, IShellItem psiNewlyCreated) => S_OK;
            public int PreNewItem(uint dwFlags, IShellItem psiDestinationFolder, string pszNewName) => S_OK;
            public int PostNewItem(uint dwFlags, IShellItem psiDestinationFolder, string pszNewName, string pszTemplateName, uint dwFileAttributes, int hrNew, IShellItem psiNewItem) => S_OK;
            public int UpdateProgress(uint iWorkTotal, uint iWorkSoFar) => S_OK;
            public int ResetTimer() => S_OK;
            public int PauseTimer() => S_OK;
            public int ResumeTimer() => S_OK;
        }

        #endregion
    }

    /// <summary>
    /// Windows hätte das Element endgültig gelöscht statt in den Papierkorb gelegt;
    /// es wurde deshalb nicht angefasst.
    /// </summary>
    internal sealed class PapierkorbVerweigertException : IOException
    {
        public PapierkorbVerweigertException(string pfad)
            : base($"Passt nicht in den Papierkorb und bleibt liegen: {pfad}")
        {
            Pfad = pfad;
        }

        public string Pfad { get; }
    }
}
