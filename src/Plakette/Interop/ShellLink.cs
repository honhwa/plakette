// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;

namespace Plakette.Interop;

/// <summary>
/// Windows-Verknüpfungen (<c>.lnk</c>) über das Shell-Objekt <c>ShellLink</c> mit <c>IShellLinkW</c> und <c>IPersistFile</c>
/// (Win32-Dokumentation „IShellLinkW interface (shobjidl_core.h)“, „IPersistFile interface (objidl.h)“). COM über den
/// Quellgenerator (<c>GeneratedComInterface</c>), ohne eingebaute COM-Interop.
/// </summary>
[SupportedOSPlatform("windows")]
internal static partial class ShellLink
{
    private static readonly Guid ShellLinkClass = new("00021401-0000-0000-C000-000000000046");
    private const uint ClassContextInProcServer = 1;
    private const uint ComMultithreaded = 0;
    private const int ChangedMode = unchecked((int)0x80010106);
    private const int MaxPath = 32768;
    private static readonly StrategyBasedComWrappers Wrappers = new();

    /// <summary>Was in einer Verknüpfung steht.</summary>
    /// <param name="Target">Das Programm (voller Pfad).</param>
    /// <param name="Arguments">Die Argumente als eine Befehlszeile.</param>
    /// <param name="WorkingDirectory">Arbeitsordner.</param>
    /// <param name="Description">Beschreibung (Tooltip im Explorer).</param>
    /// <param name="IconPath">Datei mit dem Symbol (Programm oder <c>.ico</c>).</param>
    internal sealed record Contents(string Target, string Arguments, string WorkingDirectory, string Description, string IconPath);

    /// <summary>Schreibt die Verknüpfung nach <paramref name="path"/> (überschreibt eine vorhandene).</summary>
    /// <exception cref="COMException">Die Shell hat die Verknüpfung abgelehnt.</exception>
    public static void Save(string path, Contents contents)
    {
        ArgumentNullException.ThrowIfNull(contents);
        WithLink(link =>
        {
            link.SetPath(contents.Target);
            link.SetArguments(contents.Arguments);
            link.SetWorkingDirectory(contents.WorkingDirectory);
            link.SetDescription(contents.Description);
            link.SetIconLocation(contents.IconPath, 0);
            ((IPersistFile)link).Save(path, true);
            return 0;
        });
    }

    /// <summary>Liest eine Verknüpfung (Tests, Prüfung nach dem Schreiben).</summary>
    public static Contents Load(string path) => WithLink(link =>
    {
        ((IPersistFile)link).Load(path, 0);
        nint buffer = Marshal.AllocHGlobal(MaxPath * sizeof(char));
        try
        {
            string Read(Action<nint> get)
            {
                Marshal.WriteInt16(buffer, 0);
                get(buffer);
                return Marshal.PtrToStringUni(buffer) ?? "";
            }
            int icon = 0;
            return new Contents(
                Read(b => link.GetPath(b, MaxPath, 0, 0)),
                Read(b => link.GetArguments(b, MaxPath)),
                Read(b => link.GetWorkingDirectory(b, MaxPath)),
                Read(b => link.GetDescription(b, MaxPath)),
                Read(b => link.GetIconLocation(b, MaxPath, out icon)));
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    });

    private static T WithLink<T>(Func<IShellLinkW, T> use)
    {
        // Der Thread braucht COM; ein schon gewähltes Modell (STA der Oberfläche) bleibt
        int init = CoInitializeEx(0, ComMultithreaded);
        bool uninit = init >= 0;
        if (init < 0 && init != ChangedMode) Marshal.ThrowExceptionForHR(init);
        try
        {
            var iid = typeof(IShellLinkW).GUID;
            int hr = CoCreateInstance(ShellLinkClass, 0, ClassContextInProcServer, iid, out nint unknown);
            Marshal.ThrowExceptionForHR(hr);
            try
            {
                var link = (IShellLinkW)Wrappers.GetOrCreateObjectForComInstance(unknown, CreateObjectFlags.UniqueInstance);
                try
                {
                    return use(link);
                }
                finally
                {
                    ((ComObject)(object)link).FinalRelease();
                }
            }
            finally
            {
                Marshal.Release(unknown);
            }
        }
        finally
        {
            if (uninit) CoUninitialize();
        }
    }

    [LibraryImport("ole32.dll")]
    private static partial int CoCreateInstance(in Guid classId, nint outer, uint context, in Guid interfaceId, out nint instance);

    [LibraryImport("ole32.dll")]
    private static partial int CoInitializeEx(nint reserved, uint model);

    [LibraryImport("ole32.dll")]
    private static partial void CoUninitialize();

    /// <summary><c>IShellLinkW</c> in der Reihenfolge der Vtable (shobjidl_core.h).</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    internal partial interface IShellLinkW
    {
        /// <summary>Pfad des Ziels in einen Puffer.</summary>
        void GetPath(nint file, int length, nint findData, uint flags);

        /// <summary>Ziel als Elementliste (nicht genutzt).</summary>
        void GetIDList(out nint list);

        /// <summary>Ziel als Elementliste setzen (nicht genutzt).</summary>
        void SetIDList(nint list);

        /// <summary>Beschreibung in einen Puffer.</summary>
        void GetDescription(nint name, int length);

        /// <summary>Beschreibung setzen.</summary>
        void SetDescription(string name);

        /// <summary>Arbeitsordner in einen Puffer.</summary>
        void GetWorkingDirectory(nint directory, int length);

        /// <summary>Arbeitsordner setzen.</summary>
        void SetWorkingDirectory(string directory);

        /// <summary>Argumente in einen Puffer.</summary>
        void GetArguments(nint arguments, int length);

        /// <summary>Argumente setzen.</summary>
        void SetArguments(string arguments);

        /// <summary>Tastenkürzel (nicht genutzt).</summary>
        void GetHotkey(out ushort hotkey);

        /// <summary>Tastenkürzel setzen (nicht genutzt).</summary>
        void SetHotkey(ushort hotkey);

        /// <summary>Fensterzustand beim Start (nicht genutzt).</summary>
        void GetShowCmd(out int show);

        /// <summary>Fensterzustand setzen (nicht genutzt).</summary>
        void SetShowCmd(int show);

        /// <summary>Symbol in einen Puffer.</summary>
        void GetIconLocation(nint iconPath, int length, out int index);

        /// <summary>Symbol setzen.</summary>
        void SetIconLocation(string iconPath, int index);

        /// <summary>Relativer Pfad (nicht genutzt).</summary>
        void SetRelativePath(string relativePath, uint reserved);

        /// <summary>Ziel suchen (nicht genutzt).</summary>
        void Resolve(nint window, uint flags);

        /// <summary>Pfad des Ziels setzen.</summary>
        void SetPath(string file);
    }

    /// <summary><c>IPersistFile</c> samt der Methode von <c>IPersist</c> (objidl.h).</summary>
    [GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    internal partial interface IPersistFile
    {
        /// <summary>Klasse des Objekts (IPersist).</summary>
        void GetClassID(out Guid classId);

        /// <summary>Ungespeicherte Änderungen (S_OK/S_FALSE).</summary>
        [PreserveSig]
        int IsDirty();

        /// <summary>Aus einer Datei laden.</summary>
        void Load(string fileName, uint mode);

        /// <summary>In eine Datei speichern.</summary>
        void Save(string fileName, [MarshalAs(UnmanagedType.Bool)] bool remember);

        /// <summary>Speichern abgeschlossen.</summary>
        void SaveCompleted(string fileName);

        /// <summary>Aktuelle Datei (nicht genutzt).</summary>
        void GetCurFile(out nint fileName);
    }
}
