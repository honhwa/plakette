// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Plakette.Core.Resources;

namespace Plakette.Platform.Windows;

/// <summary>Zustand des Windows-Druckdienstes („Druckwarteschlange“, Dienst <c>Spooler</c>) aus Sicht von Plakette.</summary>
internal enum SpoolerState
{
    /// <summary>Nicht feststellbar (z. B. keine Leserechte am Dienst-Manager): Plakette sendet wie bisher.</summary>
    Unknown,

    /// <summary>Der Dienst läuft.</summary>
    Running,

    /// <summary>Der Dienst läuft nicht (beendet, startet gerade, hält an oder ist angehalten).</summary>
    NotRunning,
}

/// <summary>
/// Spezifikation 0.3 §7 C16a Nr. 2: Prüft vor dem Senden an eine Systemwarteschlange, ob der Druckdienst läuft, und
/// übersetzt die RPC-Fehler eines abgestürzten Dienstes in eine klare Meldung. Stürzt der Dienst ab, startet Windows ihn
/// neu und druckt offene Aufträge erneut; nach mehreren Abstürzen bleibt er aus, und jeder Aufruf der Spooler-API scheitert
/// mit „Der RPC-Server ist nicht verfügbar“ (1722). Plakette fasst den Dienst nie an (kein Starten, Beenden oder Löschen von
/// Aufträgen) – es fragt nur seinen Zustand ab (<c>SERVICE_QUERY_STATUS</c>, das darf jeder Benutzer).
/// </summary>
internal static partial class SpoolerService
{
    /// <summary>Name des Druckdienstes im Dienst-Manager.</summary>
    internal const string ServiceName = "Spooler";

    // ---------- Fehlercodes der RPC-Verbindung zum Druckdienst ----------
    internal const int RPC_S_SERVER_UNAVAILABLE = 1722;
    internal const int RPC_S_CALL_FAILED = 1726;
    internal const int RPC_S_CALL_FAILED_DNE = 1727;
    internal const int EPT_S_NOT_REGISTERED = 1753;

    // ---------- Dienst-Manager ----------
    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const uint SERVICE_RUNNING = 0x00000004;

    /// <summary>Der Zustand des Druckdienstes; <see cref="SpoolerState.Unknown"/>, wenn der Dienst-Manager nichts sagt.</summary>
    internal static SpoolerState Query()
    {
        nint manager = OpenSCManager(null, null, SC_MANAGER_CONNECT);
        if (manager == 0)
        {
            Trace.TraceWarning($"Plakette: Dienst-Manager nicht geöffnet, Fehler {Marshal.GetLastPInvokeError()} – Zustand des Druckdienstes unbekannt");
            return SpoolerState.Unknown;
        }
        try
        {
            nint service = OpenService(manager, ServiceName, SERVICE_QUERY_STATUS);
            if (service == 0)
            {
                Trace.TraceWarning($"Plakette: Druckdienst nicht geöffnet, Fehler {Marshal.GetLastPInvokeError()} – Zustand unbekannt");
                return SpoolerState.Unknown;
            }
            try
            {
                if (!QueryServiceStatus(service, out var status))
                {
                    Trace.TraceWarning($"Plakette: Zustand des Druckdienstes nicht lesbar, Fehler {Marshal.GetLastPInvokeError()}");
                    return SpoolerState.Unknown;
                }
                return status.dwCurrentState == SERVICE_RUNNING ? SpoolerState.Running : SpoolerState.NotRunning;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    /// <summary>
    /// Ist <paramref name="error"/> (Win32-Fehlercode eines Spooler-Aufrufs) ein Zeichen dafür, dass der Druckdienst nicht
    /// läuft oder während des Aufrufs abgestürzt ist? 1722 (Server nicht verfügbar), 1726/1727 (Aufruf gescheitert),
    /// 1753 (kein Endpunkt).
    /// </summary>
    internal static bool IsServiceDown(int error) =>
        error is RPC_S_SERVER_UNAVAILABLE or RPC_S_CALL_FAILED or RPC_S_CALL_FAILED_DNE or EPT_S_NOT_REGISTERED;

    /// <summary>Die Meldung „Druckdienst läuft nicht“ mit dem Ordner der offenen Aufträge.</summary>
    internal static string NotRunningMessage() =>
        string.Format(CultureInfo.CurrentCulture, PrinterStrings.Spooler_ServiceNotRunning, SpoolFolder());

    /// <summary>Die Ausnahme „Druckdienst läuft nicht“ (Senden bzw. Rasterdruck).</summary>
    internal static IOException NotRunning() => new(NotRunningMessage());

    /// <summary>Wirft <see cref="NotRunning"/>, wenn <paramref name="probe"/> meldet, dass der Druckdienst nicht läuft.</summary>
    /// <exception cref="IOException">Der Druckdienst läuft nicht.</exception>
    internal static void EnsureRunning(Func<SpoolerState> probe)
    {
        if (probe() == SpoolerState.NotRunning)
        {
            Trace.TraceWarning("Plakette: Druckdienst läuft nicht – nichts gesendet");
            throw NotRunning();
        }
    }

    /// <summary>
    /// Der Ordner, in dem Windows die offenen Aufträge aufbewahrt (<c>%SystemRoot%\System32\spool\PRINTERS</c>); nach einem
    /// Neustart des Dienstes druckt Windows sie erneut.
    /// </summary>
    internal static string SpoolFolder() => Path.Combine(Environment.SystemDirectory, "spool", "PRINTERS");

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "OpenSCManagerW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [LibraryImport("advapi32.dll", EntryPoint = "OpenServiceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint OpenService(nint manager, string serviceName, uint desiredAccess);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryServiceStatus(nint service, out SERVICE_STATUS status);

    [LibraryImport("advapi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseServiceHandle(nint handle);
}
