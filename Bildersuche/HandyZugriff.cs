using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using ComIStream = System.Runtime.InteropServices.ComTypes.IStream;

namespace TestImage.Bildersuche
{
    /// <summary>
    /// Zugriff auf Ordner, die nur in der Windows-Shell existieren — vor allem ein per
    /// USB angeschlossenes Handy („Dieser PC\Mein Handy\Interner gemeinsamer
    /// Speicher\…").
    ///
    /// Ein Android-Handy meldet sich über MTP an, nicht als Laufwerk. Es hat keinen
    /// Laufwerksbuchstaben, und System.IO sieht es nicht. Die Shell kennt das Gerät
    /// dagegen als gewöhnlichen Ordnerbaum aus IShellItems. Darüber wird hier
    /// aufgelistet, als Datenstrom gelesen und gelöscht.
    ///
    /// <b>Adressiert wird über Anker und Namen</b>, nicht über die Shell-Adresse eines
    /// Ordners: Unterhalb des Geräts lassen sich die Adressen („…\SID-{10001,,…}\{6AFA…}")
    /// nicht wieder öffnen — SHCreateItemFromParsingName meldet E_INVALIDARG, gemessen
    /// am Testgerät (Android). Das Gerät selbst lässt sich öffnen. Gespeichert wird deshalb
    /// dessen Adresse (<see cref="OrdnerWahl.Anker"/>) und darunter der Weg aus
    /// Ordnernamen.
    ///
    /// Alle Zugriffe auf Geräte-Elemente laufen in einem eigenen STA-Faden
    /// (<see cref="StaFaden"/>): Die Shell-Objekte des Geräts sind für einen
    /// Single-Threaded-Apartment gebaut und bleiben dort während einer
    /// <see cref="Sitzung"/> geöffnet.
    /// </summary>
    internal static class HandyZugriff
    {
        /// <summary>Eine Datei auf dem Gerät, so wie die Auflistung sie liefert.</summary>
        /// <param name="RelativerPfad">Pfad unterhalb des gewählten Ordners, mit „\" getrennt.</param>
        /// <param name="Grösse">Bytes, −1 wenn das Gerät keine Grösse nennt.</param>
        internal sealed record GeräteDatei(string RelativerPfad, long Grösse, DateTime GeändertUtc);

        /// <summary>Ergebnis der Ordnerwahl.</summary>
        /// <param name="Dateisystempfad">Gewöhnlicher Ordner (C:\…, \\server\…), sonst null.</param>
        /// <param name="Anker">Shell-Adresse des nächsten wieder öffnbaren Vorfahren — beim Handy das Gerät.</param>
        /// <param name="Segmente">Ordnernamen vom Anker bis zum gewählten Ordner.</param>
        /// <param name="Anzeige">Lesbarer Pfad wie im Explorer, z. B. „Dieser PC\Mein Handy\…".</param>
        internal sealed record OrdnerWahl(string? Dateisystempfad, string Anker, string[] Segmente, string Anzeige);

        #region Ordnerwahl

        /// <summary>
        /// Ordnerdialog, der auch Geräte-Ordner annimmt.
        ///
        /// Der OpenFolderDialog von WPF lässt nur Ordner mit Dateisystempfad zu — ein
        /// Handy-Ordner lässt sich darin zwar ansteuern, aber nicht auswählen. Hier
        /// derselbe Windows-Dialog ohne diese Beschränkung (ohne FOS_FORCEFILESYSTEM,
        /// mit FOS_ALLNONSTORAGEITEMS).
        ///
        /// Muss im UI-Faden laufen: Der Dialog ist modal zum Fenster.
        /// </summary>
        /// <param name="startOrdner">Dateisystempfad, in dem der Dialog öffnet; darf fehlen.</param>
        /// <returns>null bei Abbruch.</returns>
        internal static OrdnerWahl? WähleOrdner(IntPtr besitzer, string titel, string? startOrdner)
        {
            var dialog = (IFileOpenDialog)Activator.CreateInstance(
                Type.GetTypeFromCLSID(ClsidFileOpenDialog, throwOnError: true)!)!;

            IShellItem? ergebnis = null;
            try
            {
                dialog.GetOptions(out uint optionen);
                optionen &= ~FOS_FORCEFILESYSTEM;
                optionen |= FOS_PICKFOLDERS | FOS_ALLNONSTORAGEITEMS | FOS_PATHMUSTEXIST | FOS_NOCHANGEDIR;
                dialog.SetOptions(optionen);
                dialog.SetTitle(titel);

                if (!string.IsNullOrWhiteSpace(startOrdner) && ErzeugeElement(startOrdner) is IShellItem start)
                {
                    try { dialog.SetFolder(start); }
                    catch { /* Startordner ist nur Bequemlichkeit */ }
                    finally { Marshal.ReleaseComObject(start); }
                }

                int hr = dialog.Show(besitzer);
                if (hr == ERROR_CANCELLED_HR)
                    return null;
                if (hr < 0)
                    Marshal.ThrowExceptionForHR(hr);

                dialog.GetResult(out ergebnis);

                string anzeige = Anzeigename(ergebnis, SIGDN_DESKTOPABSOLUTEEDITING)
                                 ?? Anzeigename(ergebnis, SIGDN_NORMALDISPLAY)
                                 ?? string.Empty;
                string? dateisystem = Anzeigename(ergebnis, SIGDN_FILESYSPATH);

                if (!string.IsNullOrWhiteSpace(dateisystem))
                    return new OrdnerWahl(dateisystem, dateisystem, Array.Empty<string>(), anzeige);

                var (anker, segmente) = BestimmeAnker(ergebnis);
                return anker is null ? null : new OrdnerWahl(null, anker, segmente, anzeige);
            }
            finally
            {
                if (ergebnis is not null)
                    Marshal.ReleaseComObject(ergebnis);
                Marshal.ReleaseComObject(dialog);
            }
        }

        /// <summary>
        /// Steigt vom gewählten Ordner nach oben, bis ein Vorfahr kommt, dessen Adresse
        /// sich wieder öffnen lässt. Die Namen auf dem Weg dorthin sind die Segmente.
        /// </summary>
        private static (string? Anker, string[] Segmente) BestimmeAnker(IShellItem gewählt)
        {
            var segmente = new List<string>();
            IShellItem aktuell = gewählt;
            bool eigenes = false;

            try
            {
                for (int stufe = 0; stufe < 64; stufe++)
                {
                    string? adresse = Anzeigename(aktuell, SIGDN_DESKTOPABSOLUTEPARSING);
                    if (adresse is not null && ErzeugeElement(adresse) is IShellItem probe)
                    {
                        Marshal.ReleaseComObject(probe);
                        segmente.Reverse();
                        return (adresse, segmente.ToArray());
                    }

                    segmente.Add(Anzeigename(aktuell, SIGDN_NORMALDISPLAY) ?? string.Empty);

                    aktuell.GetParent(out IShellItem eltern);
                    if (eigenes)
                        Marshal.ReleaseComObject(aktuell);
                    aktuell = eltern;
                    eigenes = true;
                }
            }
            catch
            {
                // Oberhalb des Desktops gibt es keinen Elternordner mehr.
            }
            finally
            {
                if (eigenes)
                    Marshal.ReleaseComObject(aktuell);
            }

            return (null, Array.Empty<string>());
        }

        #endregion

        #region Sitzung

        /// <summary>
        /// Ein geöffneter Geräte-Ordner für die Dauer eines Laufs (Abgleich oder
        /// Löschlauf). Hält den eigenen STA-Faden und die dort aufgelisteten Elemente;
        /// jede Datei wird über ihren relativen Pfad aus der letzten Auflistung
        /// angesprochen.
        /// </summary>
        internal sealed class Sitzung : IDisposable
        {
            private readonly StaFaden _faden = new();
            private readonly string _anker;
            private readonly string[] _segmente;
            private readonly Dictionary<string, IShellItem> _dateien = new(StringComparer.OrdinalIgnoreCase);

            internal Sitzung(string anker, string[] segmente)
            {
                _anker = anker;
                _segmente = segmente;
            }

            /// <summary>
            /// Listet die Dateien des Ordners, auf Wunsch samt Unterordnern. Liefert
            /// null, wenn der Ordner nicht erreichbar ist (Handy abgezogen, gesperrt
            /// oder nicht auf „Dateiübertragung" gestellt).
            /// </summary>
            internal Task<List<GeräteDatei>?> ListeDateienAsync(
                bool mitUnterordnern, Action<int>? gefunden, CancellationToken token)
                => _faden.Ausführen(() =>
                {
                    GibDateienFrei();

                    if (ÖffneOrdner() is not IShellItem ordner)
                        return null;

                    var liste = new List<GeräteDatei>();
                    try
                    {
                        Sammle(ordner, string.Empty, mitUnterordnern, liste, gefunden, token);
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(ordner);
                    }

                    return (List<GeräteDatei>?)liste;
                });

            private void Sammle(IShellItem ordner, string relativ, bool mitUnterordnern,
                                List<GeräteDatei> liste, Action<int>? gefunden, CancellationToken token)
            {
                foreach (var kind in Kinder(ordner))
                {
                    bool behalten = false;
                    try
                    {
                        token.ThrowIfCancellationRequested();

                        kind.GetAttributes(SFGAO_FOLDER | SFGAO_STREAM, out uint attribute);
                        string name = Dateiname(kind);
                        if (name.Length == 0)
                            continue;

                        string relativerPfad = relativ.Length == 0 ? name : relativ + "\\" + name;

                        // Auf dem Gerät tragen Ordner kein SFGAO_STREAM, Dateien schon.
                        // Gefragt wird nach dem Strom: Ein Archiv (ZIP) meldet sich in der
                        // Shell zusätzlich als Ordner, ist hier aber eine Datei.
                        if ((attribute & SFGAO_STREAM) == 0 && (attribute & SFGAO_FOLDER) != 0)
                        {
                            if (mitUnterordnern)
                                Sammle(kind, relativerPfad, true, liste, gefunden, token);
                            continue;
                        }

                        var (grösse, geändert) = GrösseUndDatum(kind);
                        liste.Add(new GeräteDatei(relativerPfad, grösse, geändert));
                        _dateien[relativerPfad] = kind;
                        behalten = true;
                        gefunden?.Invoke(liste.Count);
                    }
                    finally
                    {
                        if (!behalten)
                            Marshal.ReleaseComObject(kind);
                    }
                }
            }

            /// <summary>
            /// Kopiert eine Datei aus der letzten Auflistung byteweise in eine lokale
            /// Datei. Geschrieben wird erst unter einem Zwischennamen; ein abgebrochener
            /// Lauf hinterlässt so keine halbe Datei, die später als vollständige Kopie
            /// durchginge.
            /// </summary>
            internal Task<long> KopiereAsync(string relativerPfad, string zielDatei, DateTime geändertUtc,
                                             Action<long>? bytesGelesen, CancellationToken token)
                => _faden.Ausführen(() =>
                {
                    var element = Element(relativerPfad);
                    string zwischen = zielDatei + ".teil";
                    long summe = 0;

                    try
                    {
                        Guid bhid = BHID_Stream;
                        Guid iid = IID_IStream;
                        element.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out IntPtr zeiger);

                        var strom = (ComIStream)Marshal.GetObjectForIUnknown(zeiger);
                        Marshal.Release(zeiger);

                        try
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(zielDatei)!);

                            var puffer = new byte[256 * 1024];
                            IntPtr gelesenZeiger = Marshal.AllocCoTaskMem(sizeof(int));

                            try
                            {
                                using var ziel = new FileStream(zwischen, FileMode.Create, FileAccess.Write, FileShare.None);

                                while (true)
                                {
                                    token.ThrowIfCancellationRequested();

                                    strom.Read(puffer, puffer.Length, gelesenZeiger);
                                    int gelesen = Marshal.ReadInt32(gelesenZeiger);
                                    if (gelesen <= 0)
                                        break;

                                    ziel.Write(puffer, 0, gelesen);
                                    summe += gelesen;
                                    bytesGelesen?.Invoke(gelesen);
                                }
                            }
                            finally
                            {
                                Marshal.FreeCoTaskMem(gelesenZeiger);
                            }

                            if (geändertUtc > DateTime.MinValue)
                                File.SetLastWriteTimeUtc(zwischen, geändertUtc);

                            File.Move(zwischen, zielDatei, overwrite: true);
                        }
                        finally
                        {
                            Marshal.ReleaseComObject(strom);
                        }
                    }
                    catch
                    {
                        try { File.Delete(zwischen); } catch { /* Rest räumt der nächste Abgleich weg */ }
                        throw;
                    }

                    return summe;
                });

            /// <summary>
            /// Löscht eine Datei aus der letzten Auflistung auf dem Gerät. Endgültig: Ein
            /// MTP-Gerät führt keinen Papierkorb, den die Shell ansprechen könnte.
            ///
            /// Ohne jeden Dialog (FOF_SILENT, FOF_NOCONFIRMATION, FOF_NOERRORUI) — die
            /// Rückfrage hat die Anwendung vorher selbst gestellt, und ein Fehler soll als
            /// Ausnahme zurückkommen, nicht als Fenster, das den Lauf anhält.
            /// </summary>
            internal Task LöscheEndgültigAsync(string relativerPfad)
                => _faden.Ausführen(() =>
                {
                    var element = Element(relativerPfad);

                    var operation = (IFileOperation)Activator.CreateInstance(
                        Type.GetTypeFromCLSID(ClsidFileOperation, throwOnError: true)!)!;

                    try
                    {
                        operation.SetOperationFlags(FOF_SILENT | FOF_NOCONFIRMATION | FOF_NOERRORUI | FOF_NO_CONNECTED_ELEMENTS);
                        operation.DeleteItem(element, IntPtr.Zero);

                        int hr = operation.PerformOperations();
                        if (hr < 0)
                            Marshal.ThrowExceptionForHR(hr);

                        operation.GetAnyOperationsAborted(out bool abgebrochen);
                        if (abgebrochen)
                            throw new IOException("Das Löschen auf dem Gerät wurde abgebrochen.");
                    }
                    finally
                    {
                        Marshal.ReleaseComObject(operation);
                    }

                    _dateien.Remove(relativerPfad);
                    Marshal.ReleaseComObject(element);
                });

            private IShellItem Element(string relativerPfad)
                => _dateien.TryGetValue(relativerPfad, out var element)
                    ? element
                    : throw new FileNotFoundException("Datei liegt nicht mehr auf dem Gerät.", relativerPfad);

            /// <summary>Vom Anker aus Name für Name hinunter zum gewählten Ordner.</summary>
            private IShellItem? ÖffneOrdner()
            {
                if (ErzeugeElement(_anker) is not IShellItem aktuell)
                    return null;

                foreach (string segment in _segmente)
                {
                    IShellItem? treffer = null;

                    foreach (var kind in Kinder(aktuell))
                    {
                        if (treffer is null
                            && string.Equals(Anzeigename(kind, SIGDN_NORMALDISPLAY), segment, StringComparison.OrdinalIgnoreCase))
                        {
                            treffer = kind;
                        }
                        else
                        {
                            Marshal.ReleaseComObject(kind);
                        }
                    }

                    Marshal.ReleaseComObject(aktuell);

                    if (treffer is null)
                        return null;

                    aktuell = treffer;
                }

                return aktuell;
            }

            private void GibDateienFrei()
            {
                foreach (var element in _dateien.Values)
                    Marshal.ReleaseComObject(element);
                _dateien.Clear();
            }

            public void Dispose()
            {
                _faden.Ausführen(GibDateienFrei);
                _faden.Dispose();
            }
        }

        #endregion

        #region Hilfen

        private static IShellItem? ErzeugeElement(string adresse)
        {
            Guid iid = typeof(IShellItem).GUID;
            int hr = SHCreateItemFromParsingName(adresse, IntPtr.Zero, ref iid, out IShellItem element);
            return hr < 0 ? null : element;
        }

        private static IEnumerable<IShellItem> Kinder(IShellItem ordner)
        {
            Guid bhid = BHID_EnumItems;
            Guid iid = typeof(IEnumShellItems).GUID;

            IEnumShellItems liste;
            try
            {
                ordner.BindToHandler(IntPtr.Zero, ref bhid, ref iid, out IntPtr zeiger);
                liste = (IEnumShellItems)Marshal.GetObjectForIUnknown(zeiger);
                Marshal.Release(zeiger);
            }
            catch
            {
                yield break;
            }

            try
            {
                while (liste.Next(1, out IShellItem? kind, out uint geholt) == 0 && geholt == 1 && kind is not null)
                    yield return kind;
            }
            finally
            {
                Marshal.ReleaseComObject(liste);
            }
        }

        private static string? Anzeigename(IShellItem element, uint sigdn)
        {
            try
            {
                element.GetDisplayName(sigdn, out IntPtr zeiger);
                try { return Marshal.PtrToStringUni(zeiger); }
                finally { Marshal.FreeCoTaskMem(zeiger); }
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Dateiname samt Endung. Nicht der Anzeigename: Der lässt die Endung weg,
        /// wenn im Explorer „Dateinamenerweiterungen" ausgeschaltet ist — dann hiesse
        /// die Kopie „Screenshot_…" statt „Screenshot_….png", und die Dublettensuche
        /// (Bilder nach Endung) übersähe sie.
        /// </summary>
        private static string Dateiname(IShellItem element)
        {
            if (element is IShellItem2 element2)
            {
                var schlüssel = PKEY_FileName;
                if (element2.GetString(ref schlüssel, out string? name) >= 0 && !string.IsNullOrEmpty(name))
                    return name;
            }

            return Anzeigename(element, SIGDN_PARENTRELATIVEEDITING)
                   ?? Anzeigename(element, SIGDN_NORMALDISPLAY)
                   ?? string.Empty;
        }

        private static (long Grösse, DateTime GeändertUtc) GrösseUndDatum(IShellItem element)
        {
            long grösse = -1;
            DateTime geändert = DateTime.MinValue;

            if (element is IShellItem2 element2)
            {
                var schlüsselGrösse = PKEY_Size;
                if (element2.GetUInt64(ref schlüsselGrösse, out ulong g) >= 0)
                    grösse = (long)g;

                var schlüsselDatum = PKEY_DateModified;
                if (element2.GetFileTime(ref schlüsselDatum, out long zeit) >= 0 && zeit > 0)
                    geändert = DateTime.FromFileTimeUtc(zeit);
            }

            return (grösse, geändert);
        }

        #endregion

        #region STA-Faden

        /// <summary>
        /// Ein eigener Faden im Single-Threaded-Apartment, der Aufträge nacheinander
        /// abarbeitet. Die Shell-Elemente einer <see cref="Sitzung"/> gehören diesem
        /// Faden und werden nur hier angefasst.
        /// </summary>
        internal sealed class StaFaden : IDisposable
        {
            private readonly BlockingCollection<Action> _aufträge = new();

            internal StaFaden()
            {
                var faden = new Thread(() =>
                {
                    foreach (var auftrag in _aufträge.GetConsumingEnumerable())
                        auftrag();
                })
                {
                    IsBackground = true,
                    Name = "Handy (STA)"
                };
                faden.SetApartmentState(ApartmentState.STA);
                faden.Start();
            }

            internal Task<T> Ausführen<T>(Func<T> arbeit)
            {
                var erledigt = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);

                _aufträge.Add(() =>
                {
                    try { erledigt.SetResult(arbeit()); }
                    catch (OperationCanceledException ex) { erledigt.SetCanceled(ex.CancellationToken); }
                    catch (Exception ex) { erledigt.SetException(ex); }
                });

                return erledigt.Task;
            }

            internal Task Ausführen(Action arbeit) => Ausführen(() => { arbeit(); return true; });

            public void Dispose() => _aufträge.CompleteAdding();
        }

        #endregion

        #region COM

        private static readonly Guid ClsidFileOpenDialog = new("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7");
        private static readonly Guid ClsidFileOperation = new("3ad05575-8857-4850-9277-11b85bdb8e09");
        private static readonly Guid BHID_EnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
        private static readonly Guid BHID_Stream = new("1cebb3ab-7c10-499a-a417-92ca16c4cb83");
        private static readonly Guid IID_IStream = new("0000000c-0000-0000-C000-000000000046");

        private const uint FOS_NOCHANGEDIR = 0x00000008;
        private const uint FOS_PICKFOLDERS = 0x00000020;
        private const uint FOS_FORCEFILESYSTEM = 0x00000040;
        private const uint FOS_ALLNONSTORAGEITEMS = 0x00000080;
        private const uint FOS_PATHMUSTEXIST = 0x00000800;

        private const uint SIGDN_NORMALDISPLAY = 0x00000000;
        private const uint SIGDN_PARENTRELATIVEEDITING = 0x80031001;
        private const uint SIGDN_DESKTOPABSOLUTEPARSING = 0x80028000;
        private const uint SIGDN_DESKTOPABSOLUTEEDITING = 0x8004c000;
        private const uint SIGDN_FILESYSPATH = 0x80058000;

        private const uint SFGAO_STREAM = 0x00400000;
        private const uint SFGAO_FOLDER = 0x20000000;

        private const uint FOF_SILENT = 0x0004;
        private const uint FOF_NOCONFIRMATION = 0x0010;
        private const uint FOF_NOERRORUI = 0x0400;
        private const uint FOF_NO_CONNECTED_ELEMENTS = 0x2000;

        private const int ERROR_CANCELLED_HR = unchecked((int)0x800704C7);

        [StructLayout(LayoutKind.Sequential)]
        private struct PROPERTYKEY
        {
            public Guid fmtid;
            public uint pid;

            public PROPERTYKEY(string fmtid, uint pid)
            {
                this.fmtid = new Guid(fmtid);
                this.pid = pid;
            }
        }

        private static readonly PROPERTYKEY PKEY_Size = new("B725F130-47EF-101A-A5F1-02608C9EEBAC", 12);
        private static readonly PROPERTYKEY PKEY_DateModified = new("B725F130-47EF-101A-A5F1-02608C9EEBAC", 14);
        private static readonly PROPERTYKEY PKEY_FileName = new("41CF5AE0-F75A-4806-BD87-59C7D9248EB9", 100);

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

        [ComImport, Guid("7e9fb0d3-919f-4307-ab2e-9b1860310c93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem2
        {
            // IShellItem
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, out IntPtr ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);

            // IShellItem2
            [PreserveSig] int GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetPropertyStoreWithCreateObject(int flags, IntPtr punkCreateObject, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetPropertyStoreForKeys(IntPtr rgKeys, uint cKeys, int flags, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int GetPropertyDescriptionList(ref PROPERTYKEY keyType, ref Guid riid, out IntPtr ppv);
            [PreserveSig] int Update(IntPtr pbc);
            [PreserveSig] int GetProperty(ref PROPERTYKEY key, IntPtr ppropvar);
            [PreserveSig] int GetCLSID(ref PROPERTYKEY key, out Guid pclsid);
            [PreserveSig] int GetFileTime(ref PROPERTYKEY key, out long pft);
            [PreserveSig] int GetInt32(ref PROPERTYKEY key, out int pi);
            [PreserveSig] int GetString(ref PROPERTYKEY key, [MarshalAs(UnmanagedType.LPWStr)] out string? ppsz);
            [PreserveSig] int GetUInt32(ref PROPERTYKEY key, out uint pui);
            [PreserveSig] int GetUInt64(ref PROPERTYKEY key, out ulong pull);
            [PreserveSig] int GetBool(ref PROPERTYKEY key, out int pf);
        }

        [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IEnumShellItems
        {
            [PreserveSig] int Next(uint celt, out IShellItem? rgelt, out uint pceltFetched);
            [PreserveSig] int Skip(uint celt);
            [PreserveSig] int Reset();
            [PreserveSig] int Clone(out IEnumShellItems ppenum);
        }

        [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOperation
        {
            void Advise(IntPtr pfops, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOperationFlags(uint dwOperationFlags);
            void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string pszMessage);
            void SetProgressDialog(IntPtr popd);
            void SetProperties(IntPtr pproparray);
            void SetOwnerWindow(IntPtr hwndOwner);
            void ApplyPropertiesToItem(IShellItem psiItem);
            void ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems);
            void RenameItem(IShellItem psiItem, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName, IntPtr pfopsItem);
            void RenameItems([MarshalAs(UnmanagedType.IUnknown)] object pUnkItems, [MarshalAs(UnmanagedType.LPWStr)] string pszNewName);
            void MoveItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszNewName, IntPtr pfopsItem);
            void MoveItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems, IShellItem psiDestinationFolder);
            void CopyItem(IShellItem psiItem, IShellItem psiDestinationFolder, [MarshalAs(UnmanagedType.LPWStr)] string? pszCopyName, IntPtr pfopsItem);
            void CopyItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems, IShellItem psiDestinationFolder);
            void DeleteItem(IShellItem psiItem, IntPtr pfopsItem);
            void DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object punkItems);
            void NewItem(IShellItem psiDestinationFolder, uint dwFileAttributes, [MarshalAs(UnmanagedType.LPWStr)] string pszName, [MarshalAs(UnmanagedType.LPWStr)] string? pszTemplateName, IntPtr pfopsItem);
            [PreserveSig] int PerformOperations();
            void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool pfAnyOperationsAborted);
        }

        [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            // IModalWindow
            [PreserveSig] int Show(IntPtr parent);

            // IFileDialog
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName(out IntPtr pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);

            // IFileOpenDialog
            void GetResults(out IntPtr ppenum);
            void GetSelectedItems(out IntPtr ppsai);
        }

        #endregion
    }
}
