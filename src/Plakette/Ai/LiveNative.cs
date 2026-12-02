// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace Plakette.Ai;

/// <summary>
/// Die Systemaufrufe der Live-Verbindung (Spezifikation 0.3 §7 C10, SEC-040): Benutzer (SID bzw. UID), die Prozesse an beiden
/// Enden einer Named Pipe (Win32 <c>GetNamedPipeClientProcessId</c>, <c>GetNamedPipeServerProcessId</c>,
/// <c>GetNamedPipeClientComputerName</c>, <c>ProcessIdToSessionId</c>, <c>QueryFullProcessImageName</c>) und die
/// Anmeldedaten der Gegenseite eines Unix-Sockets (Linux <c>SO_PEERCRED</c>, macOS <c>LOCAL_PEERCRED</c>/<c>LOCAL_PEERPID</c>).
/// Nur hier gibt es P/Invoke der Live-Verbindung; Plakette.Core bleibt ohne Systemaufrufe.
/// </summary>
internal static partial class LiveNative
{
    // Win32: Fehler „Die Pipe ist lokal“ von GetNamedPipeClientComputerName für Clients auf diesem Rechner
    private const int ErrorPipeLocal = 229;
    private const uint ProcessQueryLimitedInformation = 0x1000;

    /// <summary>Der Benutzer dieses Prozesses: unter Windows die SID, sonst die effektive UID.</summary>
    public static string CurrentUser() => OperatingSystem.IsWindows()
        ? CurrentSid().Value
        : EffectiveUserId().ToString(CultureInfo.InvariantCulture);

    /// <summary>Die SID des Benutzers dieses Prozesses (<c>WindowsIdentity.GetCurrent().User</c>, nicht der Besitzer).</summary>
    [SupportedOSPlatform("windows")]
    public static SecurityIdentifier CurrentSid()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return identity.User ?? throw new InvalidOperationException(nameof(WindowsIdentity.User));
    }

    /// <summary>Die effektive UID dieses Prozesses (Linux/macOS).</summary>
    [UnsupportedOSPlatform("windows")]
    public static uint EffectiveUserId() => GetEffectiveUserId();

    /// <summary>Läuft der Prozess noch?</summary>
    public static bool IsRunning(int pid)
    {
        if (pid <= 0) return false;
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    // ================= Windows: Named Pipes =================

    /// <summary>Prozess des Clients einer verbundenen Pipe; null, wenn das System ihn nicht nennt.</summary>
    [SupportedOSPlatform("windows")]
    public static int? ClientProcessId(SafePipeHandle pipe) => GetNamedPipeClientProcessId(pipe, out var pid) ? (int)pid : null;

    /// <summary>Prozess des Servers einer verbundenen Pipe; null, wenn das System ihn nicht nennt.</summary>
    [SupportedOSPlatform("windows")]
    public static int? ServerProcessId(SafePipeHandle pipe) => GetNamedPipeServerProcessId(pipe, out var pid) ? (int)pid : null;

    /// <summary>
    /// Ist der Client auf diesem Rechner? <c>GetNamedPipeClientComputerName</c> nennt nur bei Clients über das Netz einen
    /// Rechner; für lokale Clients scheitert er mit „Die Pipe ist lokal“. Jedes andere Ergebnis gilt als fremd.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static bool IsClientLocal(SafePipeHandle pipe)
    {
        var buffer = new char[256];
        if (GetNamedPipeClientComputerName(pipe, buffer, (uint)(buffer.Length * sizeof(char)))) return false;
        return Marshal.GetLastPInvokeError() == ErrorPipeLocal;
    }

    /// <summary>Die Sitzung (Terminalserver) eines Prozesses; null, wenn unbekannt.</summary>
    [SupportedOSPlatform("windows")]
    public static int? SessionOf(int pid) => ProcessIdToSessionId((uint)pid, out var session) ? (int)session : null;

    /// <summary>Der volle Pfad des Programms eines Prozesses; null, wenn er sich nicht lesen lässt.</summary>
    [SupportedOSPlatform("windows")]
    public static string? ProcessPath(int pid)
    {
        var handle = OpenProcess(ProcessQueryLimitedInformation, false, (uint)pid);
        if (handle == 0) return null;
        try
        {
            var buffer = new char[32768];
            uint length = (uint)buffer.Length;
            return QueryFullProcessImageName(handle, 0, buffer, ref length) ? new string(buffer, 0, (int)length) : null;
        }
        finally
        {
            CloseHandle(handle);
        }
    }

    /// <summary>
    /// Ist der Prozess <paramref name="pid"/> dasselbe Programm wie dieser (gleicher voller Pfad der Exe)? Unter Windows über
    /// <see cref="ProcessPath"/>; ohne lesbaren Pfad nein.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static bool IsSameProgram(int pid)
    {
        var own = Environment.ProcessPath;
        var other = ProcessPath(pid);
        if (string.IsNullOrEmpty(own) || string.IsNullOrEmpty(other)) return false;
        try
        {
            return string.Equals(Path.GetFullPath(own), Path.GetFullPath(other), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    // ================= Linux/macOS: Unix-Sockets =================

    /// <summary>
    /// Prozess und UID der Gegenseite eines verbundenen Unix-Sockets: Linux <c>SO_PEERCRED</c> (<c>struct ucred</c>), macOS
    /// <c>LOCAL_PEERCRED</c> (<c>struct xucred</c>) und <c>LOCAL_PEERPID</c>. null, wenn das System sie nicht nennt.
    /// </summary>
    [UnsupportedOSPlatform("windows")]
    public static (int? Pid, uint? Uid) PeerCredentials(Socket socket)
    {
        ArgumentNullException.ThrowIfNull(socket);
        try
        {
            if (OperatingSystem.IsMacOS())
            {
                // <sys/un.h>: SOL_LOCAL 0, LOCAL_PEERCRED 0x001, LOCAL_PEERPID 0x002; xucred: cr_version, cr_uid, …
                Span<byte> cred = stackalloc byte[76];
                int read = socket.GetRawSocketOption(0, 0x001, cred);
                uint? uid = read >= 8 ? BinaryPrimitives.ReadUInt32LittleEndian(cred[4..]) : null;
                Span<byte> pidBytes = stackalloc byte[4];
                int? pid = socket.GetRawSocketOption(0, 0x002, pidBytes) >= 4 ? BinaryPrimitives.ReadInt32LittleEndian(pidBytes) : null;
                return (pid, uid);
            }
            // <sys/socket.h> (Linux): SOL_SOCKET 1, SO_PEERCRED 17; ucred: pid, uid, gid
            Span<byte> ucred = stackalloc byte[12];
            if (socket.GetRawSocketOption(1, 17, ucred) < 12) return (null, null);
            return (BinaryPrimitives.ReadInt32LittleEndian(ucred), BinaryPrimitives.ReadUInt32LittleEndian(ucred[4..]));
        }
        catch (SocketException)
        {
            return (null, null);
        }
    }

    // ================= Aufrufe =================

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out uint clientProcessId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out uint serverProcessId);

    [LibraryImport("kernel32.dll", EntryPoint = "GetNamedPipeClientComputerNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetNamedPipeClientComputerName(SafePipeHandle pipe, [Out] char[] clientComputerName, uint clientComputerNameLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ProcessIdToSessionId(uint processId, out uint sessionId);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint desiredAccess, [MarshalAs(UnmanagedType.Bool)] bool inheritHandle, uint processId);

    [LibraryImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryFullProcessImageName(nint process, uint flags, [Out] char[] exeName, ref uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint GetEffectiveUserId();
}
