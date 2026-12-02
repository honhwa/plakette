// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.Json.Nodes;
using Plakette.Core.Resources;
using Plakette.Core.Settings.Policies;

namespace Plakette.Services.Options;

/// <summary>
/// Prüft, ob Vorgaben und Richtlinien des Rechners nur ein Administrator ändern kann (SEC-009): Ordner und Datei müssen
/// unter Windows Administratoren, SYSTEM oder TrustedInstaller gehören und dürfen keinem anderen Konto Schreib-, Anlege-,
/// Lösch- oder Rechteänderungsrechte geben; unter Linux und macOS darf weder die Gruppe noch jeder andere schreiben, und
/// der laufende Benutzer (wenn nicht root) darf es auch nicht. Sonst gilt die Datei nicht und es gibt eine Warnung.
/// </summary>
/// <remarks>
/// Grenze: Unter Windows zählt nur der Besitzer Administratoren/SYSTEM/TrustedInstaller; gehört die Datei einem einzelnen
/// Administrator-Konto (selten, nur ohne erhöhte Rechte angelegt), gilt sie als unsicher. Unter Linux/macOS wird der
/// Besitzer nicht gelesen: Eine Datei, die dem Benutzer gehört, aber keine Schreibrechte hat, erkennt die Prüfung nur,
/// wenn auch der Ordner sie schützt (der Ordner darf für den Benutzer nicht beschreibbar sein).
/// </remarks>
internal static partial class MachineFileTrust
{
    // Rechte, mit denen ein Konto den Inhalt ändern, die Datei löschen bzw. ersetzen oder sich Rechte verschaffen kann
    private const int WriteMask = 0x0002 /* WriteData/AddFile */ | 0x0004 /* AppendData/AddSubdirectory */ | 0x0040 /* DeleteChild */
        | 0x0001_0000 /* DELETE */ | 0x0004_0000 /* WRITE_DAC */ | 0x0008_0000 /* WRITE_OWNER */ | 0x0200_0000 /* MAXIMUM_ALLOWED */
        | 0x1000_0000 /* GENERIC_ALL */ | 0x4000_0000 /* GENERIC_WRITE */;

    private const string TrustedInstaller = "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";

    private static readonly HashSet<string> TrustedSids = new(StringComparer.OrdinalIgnoreCase)
    {
        "S-1-5-32-544", // Administratoren
        "S-1-5-18",     // SYSTEM
        TrustedInstaller,
    };

    /// <summary>
    /// Ist die Sicherheitsbeschreibung (SDDL mit Besitzer und DACL) nur für Administratoren beschreibbar? Vererbbare
    /// Einträge, die nur für Kinder gelten, zählen nicht (die Kinder werden selbst geprüft). Null = sicher, sonst der Grund
    /// (Konto bzw. Besitzer, unübersetzt für die Meldung).
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static string? WindowsProblem(string sddl)
    {
        var descriptor = new RawSecurityDescriptor(sddl);
        if (descriptor.Owner is not { } owner || !TrustedSids.Contains(owner.Value)) return Account(descriptor.Owner);
        // Keine DACL = jeder darf alles
        if (descriptor.DiscretionaryAcl is not { } acl) return "Everyone";
        foreach (var ace in acl)
        {
            if (ace is not QualifiedAce known || known.AceQualifier != AceQualifier.AccessAllowed) continue;
            if ((ace.AceFlags & AceFlags.InheritOnly) != 0) continue;
            if ((known.AccessMask & WriteMask) == 0) continue;
            if (TrustedSids.Contains(known.SecurityIdentifier.Value)) continue;
            return Account(known.SecurityIdentifier);
        }
        return null;
    }

    /// <summary>
    /// Unter Linux/macOS: Darf die Gruppe oder jeder andere schreiben (<paramref name="mode"/>), oder darf es der laufende
    /// Benutzer (<paramref name="currentUserCanWrite"/>, außer root)? Null = sicher, sonst der Grund.
    /// </summary>
    public static string? UnixProblem(UnixFileMode mode, bool currentUserCanWrite, bool isRoot)
    {
        if ((mode & (UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) != 0)
            return "mode " + Convert.ToString((int)mode & 0x1FF, 8).PadLeft(3, '0');
        if (currentUserCanWrite && !isRoot) return Environment.UserName;
        return null;
    }

    /// <summary>
    /// Prüft Ordner und Datei (die Datei nur, wenn es sie gibt). Null = sicher (oder es gibt die Datei nicht), sonst die
    /// übersetzte Warnung.
    /// </summary>
    public static string? Problem(string file)
    {
        try
        {
            if (!File.Exists(file)) return null;
            var folder = Path.GetDirectoryName(Path.GetFullPath(file))!;
            string? problem = OperatingSystem.IsWindows()
                ? WindowsProblem(new DirectoryInfo(folder).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
                        .GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Access))
                    ?? WindowsProblem(new FileInfo(file).GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access)
                        .GetSecurityDescriptorSddlForm(AccessControlSections.Owner | AccessControlSections.Access))
                : UnixPathProblem(folder) ?? UnixPathProblem(file);
            return problem is null ? null : string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Policy_Unprotected, file, problem);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
            or ArgumentException or PlatformNotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            // Lassen sich die Rechte nicht lesen, gilt die Datei nicht
            return string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Policy_Unprotected, file, ex.GetType().Name);
        }
    }

    [UnsupportedOSPlatform("windows")]
    private static string? UnixPathProblem(string path)
    {
        var mode = File.GetUnixFileMode(path);
        bool isRoot = GetEffectiveUserId() == 0;
        bool canWrite = Access(path, 2) == 0;
        return UnixProblem(mode, canWrite, isRoot);
    }

    [SupportedOSPlatform("windows")]
    private static string Account(SecurityIdentifier? sid)
    {
        if (sid is null) return "?";
        try { return sid.Translate(typeof(NTAccount)).Value; }
        catch (Exception ex) when (ex is not OutOfMemoryException) { return sid.Value; }
    }

    [LibraryImport("libc", EntryPoint = "access", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int Access(string path, int mode);

    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint GetEffectiveUserId();
}

/// <summary>
/// Eine Datei mit Vorgaben bzw. Richtlinien des Rechners, die nur gilt, wenn nur Administratoren sie ändern können
/// (<see cref="MachineFileTrust"/>); sonst wird sie übergangen und als Problem gemeldet.
/// </summary>
internal sealed class ProtectedFileSettingsSource(string path, Func<string, string?>? check = null) : ISettingsSource
{
    private readonly JsonFileSettingsSource _inner = new(path);
    private readonly Func<string, string?> _check = check ?? MachineFileTrust.Problem;

    /// <inheritdoc/>
    public string Name => _inner.Name;

    /// <inheritdoc/>
    public JsonObject? Read(out string? problem)
    {
        if (_check(Name) is { } unsafeRights)
        {
            problem = unsafeRights;
            return null;
        }
        return _inner.Read(out problem);
    }
}
