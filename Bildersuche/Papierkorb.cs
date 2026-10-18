using System;
using System.IO;
using System.Runtime.InteropServices;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Legt Dateien und Ordner in den Papierkorb — und löscht nie still endgültig,
    /// wenn der Papierkorb versprochen war.
    ///
    /// Vorher lief das über Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile mit
    /// <c>RecycleOption.SendToRecycleBin</c>. Darunter liegt SHFileOperation mit
    /// FOF_NOCONFIRMATION: Kann Windows ein Element nicht in den Papierkorb legen, fragt
    /// es „endgültig löschen?" und beantwortet das selbst mit Ja. Das trifft Dateien,
    /// die grösser sind als der Papierkorb des Laufwerks, Laufwerke, auf denen der
    /// Papierkorb abgeschaltet ist („Dateien sofort löschen"), und — solange das
    /// Manifest longPathAware enthielt — alles über 260 Zeichen. Kein Fehler, kein
    /// Hinweis; die Datei war einfach weg.
    ///
    /// Hier läuft dasselbe über IFileOperation, mit einem Beobachter dazwischen: Vor
    /// jedem Element sagt Windows in PreDeleteItem, ob es in den Papierkorb wandert
    /// (TSF_DELETE_RECYCLE_IF_POSSIBLE). Fehlt das Zeichen und ist endgültiges Löschen
    /// nicht erlaubt, bricht der Beobachter ab — ohne Dialog, das Element bleibt liegen.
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
            [PreserveSig] int PostDeleteItem(uint dwFlags, IShellItem psiItem, int hrDelete, IShellItem psiNewlyCreated);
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

            public int StartOperations() => S_OK;
            public int FinishOperations(int hrResult) => S_OK;
            public int PreRenameItem(uint dwFlags, IShellItem psiItem, string pszNewName) => S_OK;
            public int PostRenameItem(uint dwFlags, IShellItem psiItem, string pszNewName, int hrRename, IShellItem psiNewlyCreated) => S_OK;
            public int PreMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName) => S_OK;
            public int PostMoveItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName, int hrMove, IShellItem psiNewlyCreated) => S_OK;
            public int PreCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName) => S_OK;
            public int PostCopyItem(uint dwFlags, IShellItem psiItem, IShellItem psiDestinationFolder, string pszNewName, int hrCopy, IShellItem psiNewlyCreated) => S_OK;
            public int PostDeleteItem(uint dwFlags, IShellItem psiItem, int hrDelete, IShellItem psiNewlyCreated) => S_OK;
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
