// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.RegularExpressions;
using Plakette.Core.Resources;

namespace Plakette.Core.Security;

/// <summary>Was ein Pfad ist, nachdem <see cref="PathGuard.Classify"/> ihn aufgelöst hat.</summary>
public enum PathKind
{
    /// <summary>Eine Datei auf diesem Rechner.</summary>
    Local,
    /// <summary>Auf einem anderen Rechner (UNC, Netzlaufwerk, Verweis dorthin): Zugriff kann Anmeldedaten (NTLM) senden.</summary>
    Remote,
    /// <summary>Ein Gerät oder ein Pfad, der keine gewöhnliche Datei ist (CON, \\.\COM1, /dev/zero …): nie lesen.</summary>
    Device,
}

/// <summary>Ergebnis von <see cref="PathGuard.Classify"/>.</summary>
/// <param name="Kind">Art des Pfads.</param>
/// <param name="Target">Bei <see cref="PathKind.Remote"/> der Rechner („\\server“, ohne Freigabe; kleingeschrieben) bzw. das
/// Netzlaufwerk („Z:“), wenn sein Ziel unbekannt ist; sonst der Pfad selbst.</param>
public readonly record struct PathVerdict(PathKind Kind, string Target)
{
    /// <summary>Ein lokaler Pfad.</summary>
    public bool IsLocal => Kind == PathKind.Local;
}

/// <summary>Wie Plakette mit Dateien auf anderen Rechnern umgeht, die ein Dokument nennt (Einstellung <c>files.remote</c>).</summary>
public enum RemoteFileAccess
{
    /// <summary>Nur nach Bestätigung (je Rechner und Sitzung) oder wenn der Rechner vertrauenswürdig ist.</summary>
    Ask,
    /// <summary>Immer öffnen (nur für vertrauenswürdige Umgebungen).</summary>
    Allow,
    /// <summary>Nie öffnen, auch nicht nach Rückfrage (außer vertrauenswürdige Rechner).</summary>
    Deny,
}

/// <summary>
/// Der zentrale Wächter für Dateizugriffe aus fremden Dokumenten (Bilder, „Mit Datei verknüpfen“, Datenquellen,
/// Formularaktionen): erkennt Pfade auf anderen Rechnern – UNC („\\server\freigabe“), DOS-Gerätepfade („\\.\UNC\…“,
/// „\\?\UNC\…“, „\\?\GLOBALROOT\Device\Mup\…“), „file://server/…“, WebDAV („\\server@SSL\…“), Netzlaufwerke, auf
/// Netzfreigaben umgeleitete Laufwerke (subst) und Verzeichnisverbindungen bzw. symbolische Verknüpfungen dorthin – und
/// Gerätepfade, und entscheidet nach Einstellung, Bestätigung und Bereich (<see cref="LocalOnly"/>), ob gelesen werden darf.
/// </summary>
/// <remarks>
/// Schon das Prüfen, ob eine Datei auf einem anderen Rechner existiert, baut eine SMB-Verbindung auf und sendet den
/// NetNTLM-Hash des Benutzers. Deshalb fragen alle Leser von Dokumentdaten zuerst <see cref="Denial"/> – vor jedem
/// <c>File.Exists</c>. Lokale Pfade werden bis zum Ziel aller Verknüpfungen aufgelöst (höchstens <see cref="MaxLinkDepth"/>
/// Sprünge); ein Pfad, der sich nicht sicher auflösen lässt, gilt als entfernt. Grenze: Unter Linux und macOS erkennt der
/// Wächter Netzlaufwerke an der Art des Dateisystems ihres Einhängepunkts (cifs, nfs, smbfs …), FUSE-Laufwerke nicht.
/// </remarks>
public static partial class PathGuard
{
    /// <summary>Höchstzahl aufgelöster Verknüpfungen in einem Pfad.</summary>
    public const int MaxLinkDepth = 32;

    private static readonly AsyncLocal<int> LocalOnlyDepth = new();
    private static readonly AsyncLocal<int> TrustedDepth = new();
    // C8: Bereich der KI-Werkzeuge (Spezifikation 0.3 §6.8)
    private static readonly AsyncLocal<int> TrustedHostsOnlyDepth = new();
    private static readonly ConcurrentDictionary<string, byte> Confirmed = new(StringComparer.OrdinalIgnoreCase);
    private static volatile string[] _trustedHosts = [];
    private static (DateTime Time, DriveInfo[] Drives)? _mounts;

    /// <summary>
    /// Ziel eines Laufwerksbuchstabens (Tests); null = das der Plattform (<see cref="Platform.IPathResolver"/>, unter
    /// Windows QueryDosDevice, z. B. „\??\UNC\server\freigabe“ bei subst auf eine Freigabe).
    /// </summary>
    public static Func<char, string?>? DriveTarget { get; set; }

    /// <summary>Die Einstellung <c>files.remote</c> des laufenden Programms (ab Werk: nachfragen).</summary>
    public static RemoteFileAccess Mode { get; private set; } = RemoteFileAccess.Ask;

    /// <summary>Wird gemeldet, wenn ein Zugriff auf einen anderen Rechner gesperrt wurde (Ziel); die Oberfläche kann dann fragen.</summary>
    public static event EventHandler<string>? Blocked;

    /// <summary>Übernimmt Einstellung und vertrauenswürdige Rechner (<c>files.trustedHosts</c>, z. B. „fileserver“ oder „\\fileserver“).</summary>
    public static void Configure(RemoteFileAccess mode, IEnumerable<string>? trustedHosts)
    {
        Mode = mode;
        _trustedHosts = (trustedHosts ?? []).Select(NormalizeTarget).Where(h => h.Length > 2).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    /// <summary>Der Benutzer hat Zugriffe auf <paramref name="target"/> (Rechner aus <see cref="PathVerdict.Target"/>) für diese Sitzung bestätigt.</summary>
    public static void Confirm(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        Confirmed[NormalizeTarget(target)] = 0;
    }

    /// <summary>Wurde <paramref name="target"/> bestätigt oder ist er vertrauenswürdig?</summary>
    public static bool IsConfirmed(string target)
    {
        var t = NormalizeTarget(target);
        return Confirmed.ContainsKey(t) || _trustedHosts.Contains(t, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Nur für Tests: vergisst alle Bestätigungen und setzt die Einstellung zurück.</summary>
    internal static void ResetForTests()
    {
        Confirmed.Clear();
        Configure(RemoteFileAccess.Ask, null);
    }

    /// <summary>
    /// Bereich, in dem nie auf andere Rechner zugegriffen wird – auch nicht auf bestätigte oder vertrauenswürdige (Vorschaubilder
    /// der Startseite, Bibliotheks-Vorschau): Zugriffe ohne Zutun des Benutzers dürfen keine Anmeldedaten senden.
    /// </summary>
    public static IDisposable LocalOnly()
    {
        LocalOnlyDepth.Value++;
        return new Scope(() => LocalOnlyDepth.Value--);
    }

    /// <summary>
    /// Bereich, in dem Dateien auf anderen Rechnern ohne Rückfrage gelesen werden: Vorlagen aus einem vom Administrator
    /// eingestellten Ordner (Druck-API, Hotfolder) oder die Befehlszeile mit ausdrücklicher Option. <see cref="LocalOnly"/> geht vor.
    /// </summary>
    public static IDisposable TrustRemote()
    {
        TrustedDepth.Value++;
        return new Scope(() => TrustedDepth.Value--);
    }

    /// <summary>Gilt gerade <see cref="LocalOnly"/>?</summary>
    public static bool IsLocalOnly => LocalOnlyDepth.Value > 0;

    /// <summary>
    /// Darf eine Datei aus Dokumentdaten gelesen werden? Null = ja; sonst der Grund (übersetzt). Gerätepfade nie, Pfade auf
    /// anderen Rechnern nur nach Einstellung, Bestätigung bzw. in <see cref="TrustRemote"/>, nie in <see cref="LocalOnly"/>.
    /// Prüft, bevor irgendetwas auf den Pfad zugreift.
    /// </summary>
    public static string? Denial(string path)
    {
        var denial = Decide(path);
        Decided?.Invoke(path, denial);
        return denial;
    }

    /// <summary>Nur für Tests: jede Entscheidung von <see cref="Denial"/> (Pfad, Grund oder null = erlaubt).</summary>
    internal static event Action<string, string?>? Decided;

    private static string? Decide(string path)
    {
        var verdict = Classify(path);
        switch (verdict.Kind)
        {
            case PathKind.Local:
                return null;
            case PathKind.Device:
                return string.Format(CultureInfo.CurrentCulture, Strings.Core_Path_Device, path);
        }
        if (IsLocalOnly) return string.Format(CultureInfo.CurrentCulture, Strings.Core_Path_RemoteNotInPreview, verdict.Target);
        // C8: im Bereich der KI nur vertrauenswürdige Rechner – ohne Rückfrage, ohne files.remote = allow und ohne TrustRemote
        if (IsTrustedHostsOnly)
            return IsTrusted(verdict.Target) ? null : string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Path_RemoteNotTrusted, verdict.Target);
        if (TrustedDepth.Value > 0 || Mode == RemoteFileAccess.Allow || IsTrusted(verdict.Target)) return null;
        if (Mode == RemoteFileAccess.Ask && Confirmed.ContainsKey(verdict.Target)) return null;
        Blocked?.Invoke(null, verdict.Target);
        return Mode == RemoteFileAccess.Deny
            ? string.Format(CultureInfo.CurrentCulture, Strings.Core_Path_RemoteDenied, verdict.Target)
            : string.Format(CultureInfo.CurrentCulture, Strings.Core_Path_RemoteBlocked, verdict.Target);
    }

    /// <summary>Wie <see cref="Denial"/>, wirft aber.</summary>
    /// <exception cref="UnauthorizedAccessException">Der Zugriff ist nicht erlaubt (Meldung übersetzt).</exception>
    public static void Demand(string path)
    {
        if (Denial(path) is { } reason) throw new UnauthorizedAccessException(reason);
    }

    /// <summary>Liegt der Pfad auf einem anderen Rechner (siehe <see cref="Classify"/>)?</summary>
    public static bool IsRemote(string? path) => !string.IsNullOrWhiteSpace(path) && Classify(path).Kind == PathKind.Remote;

    /// <summary>
    /// Bleibt der Pfad beim Auflösen (<see cref="FullPath"/>) so, wie er geschrieben ist? Nur unter Linux und macOS: ein Pfad in
    /// der Windows-Schreibweise eines anderen Rechners oder Geräts – er beginnt mit zwei Trennzeichen in beliebiger Mischung
    /// („\\server\…“, „//server/…“, „\\.\…“, „\\?\…“) oder mit „\??\“. Dort ist er ein gewöhnlicher (relativer) Name; als
    /// solcher ab dem Arbeitsordner bzw. dem Ordner des Etiketts aufgelöst, sähe <see cref="Classify"/> eine lokale Datei,
    /// obwohl derselbe Pfad unter Windows einen anderen Rechner meint. So gilt ein Dokument auf jedem System gleich.
    /// Unter Windows immer false (dort löst <see cref="Path.GetFullPath(string)"/> diese Pfade selbst richtig auf).
    /// </summary>
    public static bool StaysAsWritten(string? path)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrEmpty(path)) return false;
        var p = path.Trim();
        return (p.Length >= 2 && p[0] is '\\' or '/' && p[1] is '\\' or '/') || p.StartsWith(@"\??\", StringComparison.Ordinal);
    }

    /// <summary>
    /// Der volle Pfad wie <see cref="Path.GetFullPath(string)"/>, ohne Zugriff: ein relativer Pfad gilt ab
    /// <paramref name="folder"/> (ohne Ordner ab dem Arbeitsordner), ein absoluter bleibt. Unter Linux und macOS bleiben Pfade
    /// in der Windows-Schreibweise eines anderen Rechners oder Geräts so, wie sie geschrieben sind (<see cref="StaysAsWritten"/>),
    /// auch als Ordner: „logo.png“ ab „\\server\vorlagen“ ist „\\server\vorlagen\logo.png“ – ein Pfad auf einem anderen
    /// Rechner wie unter Windows, nicht eine Datei im Arbeitsordner. Unter Windows genau
    /// <c>Path.GetFullPath(Path.Combine(folder, path))</c> bzw. <c>Path.GetFullPath(path)</c>.
    /// </summary>
    /// <exception cref="ArgumentException">Ungültiger Pfad (wie <see cref="Path.GetFullPath(string)"/>).</exception>
    /// <exception cref="NotSupportedException">Ungültiger Pfad (wie <see cref="Path.GetFullPath(string)"/>).</exception>
    /// <exception cref="PathTooLongException">Pfad zu lang (wie <see cref="Path.GetFullPath(string)"/>).</exception>
    public static string FullPath(string path, string? folder = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (StaysAsWritten(path)) return path;
        if (string.IsNullOrEmpty(folder) || Path.IsPathRooted(path)) return Path.GetFullPath(path);
        if (StaysAsWritten(folder)) return folder.TrimEnd('\\', '/') + @"\" + path;
        return Path.GetFullPath(Path.Combine(folder, path));
    }

    /// <summary>
    /// Ordnet einen Pfad ein: zuerst die Schreibweise (UNC, Gerätepfade, file-URI), dann – nur für lokale Pfade – Netzlaufwerke
    /// und Verknüpfungen. Relative Pfade gelten ab dem Arbeitsordner. Wirft nie; im Zweifel <see cref="PathKind.Remote"/>.
    /// </summary>
    public static PathVerdict Classify(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            return Resolve(path.Trim(), 0);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException
            or UnauthorizedAccessException or System.Security.SecurityException or UriFormatException)
        {
            return new PathVerdict(PathKind.Remote, path.Trim());
        }
    }

    private static PathVerdict Resolve(string path, int depth)
    {
        if (depth > MaxLinkDepth) return new PathVerdict(PathKind.Remote, path);
        if (path.Length == 0) return new PathVerdict(PathKind.Device, path);
        if (path.StartsWith("file:", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(path, UriKind.Absolute, out var uri) || !uri.IsFile) return new PathVerdict(PathKind.Remote, path);
            if (uri.IsUnc || !string.IsNullOrEmpty(uri.Host)) return Remote(uri.Host);
            return Resolve(uri.LocalPath, depth + 1);
        }
        // Gleich behandeln: „/“ und „\“ (Windows kennt beide; unter Linux ist „\\server\x“ ein Name, wird aber ebenso abgewiesen)
        var p = path.Replace('/', '\\');
        if (p.StartsWith(@"\??\", StringComparison.Ordinal)) p = @"\\?\" + p[4..];
        // Windows löst „\\.\…“ (auch „//./…“) vor dem Zugriff auf, „..“ dabei auch über den Laufwerksteil hinweg
        // („\\.\C:\x\..\..\UNC\rechner\…“ → „\\.\UNC\rechner\…“, „\\.\C:\..\pipe\…“ → „\\.\pipe\…“): beurteilt wird der
        // aufgelöste Pfad, nicht „C:\UNC\rechner\…“ (SEC-001, SEC-004); nicht auflösbar: Gerät
        if (OperatingSystem.IsWindows() && p.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            var resolved = DeviceFullPath(p);
            if (resolved is null) return new PathVerdict(PathKind.Device, path);
            if (!string.Equals(resolved, p, StringComparison.Ordinal)) return Resolve(resolved, depth + 1);
        }
        if (p.StartsWith(@"\\?\", StringComparison.Ordinal) || p.StartsWith(@"\\.\", StringComparison.Ordinal))
            return DevicePath(path, p, depth);
        if (p.StartsWith(@"\\", StringComparison.Ordinal))
            return Remote(HostOf(p[2..]));
        if (!OperatingSystem.IsWindows() && path.StartsWith('/'))
            return ResolveUnix(path, depth);
        var full = Path.GetFullPath(path);
        if (!OperatingSystem.IsWindows())
        {
            // Relativ unter Linux/macOS: nach dem Auflösen erneut
            return full.StartsWith('/') ? ResolveUnix(full, depth) : new PathVerdict(PathKind.Remote, full);
        }
        var fullBackslash = full.Replace('/', '\\');
        if (fullBackslash.StartsWith(@"\\", StringComparison.Ordinal)) return Resolve(fullBackslash, depth + 1);
        if (fullBackslash.Length < 3 || !char.IsAsciiLetter(fullBackslash[0]) || fullBackslash[1] != ':' || fullBackslash[2] != '\\')
            return new PathVerdict(PathKind.Remote, full);
        if (IsReservedDeviceName(fullBackslash)) return new PathVerdict(PathKind.Device, full);
        var drive = DriveOf(fullBackslash[0]);
        if (drive is { } remote) return remote;
        return ResolveLinks(fullBackslash, fullBackslash[..3], depth);
    }

    // „\\?\…“ und „\\.\…“: nur „X:\…“ ist eine gewöhnliche lokale Datei, „UNC\…“ und „GLOBALROOT\Device\Mup\…“ sind Netzpfade
    private static PathVerdict DevicePath(string original, string p, int depth)
    {
        var rest = p[4..];
        if (rest.Length >= 3 && char.IsAsciiLetter(rest[0]) && rest[1] == ':' && rest[2] == '\\')
            return Resolve(rest, depth + 1);
        if (rest.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase)) return Remote(HostOf(rest[4..]));
        foreach (var mup in new[] { @"GLOBALROOT\Device\Mup\", @"GLOBALROOT\Device\LanmanRedirector\", @"GLOBALROOT\Device\WebDavRedirector\" })
        {
            if (!rest.StartsWith(mup, StringComparison.OrdinalIgnoreCase)) continue;
            var after = rest[mup.Length..];
            // „\Device\Mup\;LanmanRedirector\;Z:0000…\server\freigabe“: Umleitungen vor dem Rechner überspringen
            while (after.StartsWith(';')) after = after.IndexOf('\\') is var i and >= 0 ? after[(i + 1)..] : "";
            return Remote(HostOf(after));
        }
        if (rest.StartsWith(@"GLOBALROOT\", StringComparison.OrdinalIgnoreCase) || rest.StartsWith(@"pipe\", StringComparison.OrdinalIgnoreCase)
            || rest.StartsWith(@"Volume{", StringComparison.OrdinalIgnoreCase) || rest.StartsWith(@"Device\", StringComparison.OrdinalIgnoreCase))
            return new PathVerdict(PathKind.Device, original);
        return new PathVerdict(PathKind.Device, original);
    }

    private static PathVerdict? DriveOf(char letter)
    {
        var root = char.ToUpperInvariant(letter) + @":\";
        var upper = char.ToUpperInvariant(letter);
        var target = DriveTarget is { } custom ? custom(upper) : (Platform.PlakettePlatform.Current as Platform.IPathResolver)?.DriveTarget(upper);
        if (target is { Length: > 0 })
        {
            var t = target.Replace('/', '\\');
            if (t.StartsWith(@"\??\UNC\", StringComparison.OrdinalIgnoreCase)) return Remote(HostOf(t[8..]));
            if (t.StartsWith(@"\Device\Mup\", StringComparison.OrdinalIgnoreCase) || t.StartsWith(@"\Device\LanmanRedirector\", StringComparison.OrdinalIgnoreCase)
                || t.StartsWith(@"\Device\WebDavRedirector\", StringComparison.OrdinalIgnoreCase))
            {
                var after = t[(t.IndexOf('\\', 8) + 1)..];
                while (after.StartsWith(';')) after = after.IndexOf('\\') is var i and >= 0 ? after[(i + 1)..] : "";
                return after.Length > 0 ? Remote(HostOf(after)) : new PathVerdict(PathKind.Remote, root[..2]);
            }
        }
        try
        {
            if (new DriveInfo(root).DriveType == DriveType.Network) return new PathVerdict(PathKind.Remote, root[..2]);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
        return null;
    }

    private static PathVerdict ResolveUnix(string full, int depth)
    {
        full = Path.GetFullPath(full);
        if (full is "/dev" or "/proc" or "/sys" || full.StartsWith("/dev/", StringComparison.Ordinal)
            || full.StartsWith("/proc/", StringComparison.Ordinal) || full.StartsWith("/sys/", StringComparison.Ordinal))
            return new PathVerdict(PathKind.Device, full);
        if (MountOf(full) is { } mount) return mount;
        return ResolveLinks(full, "/", depth);
    }

    // Unter Linux/macOS: Einhängepunkt mit dem längsten passenden Anfang; Netz-Dateisysteme gelten als entfernt
    private static PathVerdict? MountOf(string full)
    {
        DriveInfo[] drives;
        var cached = _mounts;
        if (cached is { } c && DateTime.UtcNow - c.Time < TimeSpan.FromSeconds(30)) drives = c.Drives;
        else
        {
            try { drives = DriveInfo.GetDrives(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { drives = []; }
            _mounts = (DateTime.UtcNow, drives);
        }
        DriveInfo? best = null;
        foreach (var d in drives)
        {
            var name = d.Name.TrimEnd('/');
            if (name.Length == 0 ? !full.StartsWith('/') : !(full == name || full.StartsWith(name + "/", StringComparison.Ordinal))) continue;
            if (best is null || name.Length > best.Name.TrimEnd('/').Length) best = d;
        }
        try
        {
            return best?.DriveType == DriveType.Network ? new PathVerdict(PathKind.Remote, best.Name) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // Jeder vorhandene Teil des Pfads, der eine Verknüpfung ist (Verzeichnisverbindung, symbolische Verknüpfung), wird bis
    // zu seinem Ziel aufgelöst und der Rest dort weiter geprüft
    private static PathVerdict ResolveLinks(string full, string root, int depth)
    {
        char separator = OperatingSystem.IsWindows() ? '\\' : '/';
        var parts = full[root.Length..].Split(separator, StringSplitOptions.RemoveEmptyEntries);
        var current = root;
        for (int i = 0; i < parts.Length; i++)
        {
            current = Path.Combine(current, parts[i]);
            FileSystemInfo info = Directory.Exists(current) ? new DirectoryInfo(current) : new FileInfo(current);
            if (!info.Exists) break;
            if (info.LinkTarget is not { } target) continue;
            var t = target;
            if (t.StartsWith(@"\??\", StringComparison.Ordinal)) t = @"\\?\" + t[4..];
            if (t.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase)) t = @"\\" + t[4..];
            var parent = Path.GetDirectoryName(current) ?? root;
            if (!Path.IsPathRooted(t)) t = Path.GetFullPath(Path.Combine(parent, t));
            var rest = string.Join(separator, parts.Skip(i + 1));
            var next = rest.Length == 0 ? t : t.TrimEnd(separator) + separator + rest;
            return Resolve(next, depth + 1);
        }
        return new PathVerdict(PathKind.Local, full);
    }

    private static bool IsReservedDeviceName(string full)
    {
        var name = Path.GetFileName(full.TrimEnd('\\', ' ', '.'));
        var stem = name.Split('.')[0].TrimEnd(' ');
        return ReservedName().IsMatch(stem);
    }

    [GeneratedRegex(@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|CLOCK\$|COM[0-9¹²³]|LPT[0-9¹²³])$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReservedName();

    private static PathVerdict Remote(string host) => new(PathKind.Remote, NormalizeTarget(host));

    // „server\freigabe\x“ → „server“; „server@SSL@443\…“ → „server“
    private static string HostOf(string rest)
    {
        var host = rest.Split('\\', '/')[0];
        int at = host.IndexOf('@', StringComparison.Ordinal);
        if (at > 0) host = host[..at];
        return host;
    }

    private static string NormalizeTarget(string target)
    {
        var t = target.Trim().Replace('/', '\\').TrimStart('\\').TrimEnd('\\').ToLowerInvariant();
        if (t.Length == 2 && t[1] == ':') return t.ToUpperInvariant();
        if (t.Contains('\\', StringComparison.Ordinal)) t = t.Split('\\')[0];
        int at = t.IndexOf('@', StringComparison.Ordinal);
        if (at > 0) t = t[..at];
        return @"\\" + t;
    }

    private static bool IsTrusted(string target) => _trustedHosts.Contains(target, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Die Rechner, die ein Text als Pfad nennt („\\server\…“, „//server/…“, „file://server/…“, „\\.\UNC\server\…“,
    /// „\\?\UNC\server\…“) – für die Rückfrage beim Öffnen eines Dokuments, das solche Pfade enthält. Pfade in der
    /// Geräteschreibweise („\\.\…“, „\\?\…“, auch mit „/“ oder gemischten Trennzeichen) werden einzeln so beurteilt wie in
    /// <see cref="Classify"/>: unter Windows nach dem Auflösen („\\.\C:\..\UNC\server\…“ → „\\server“), mit den Umleitungen
    /// unter „GLOBALROOT\Device\…“ (Mup, LanmanRedirector, WebDavRedirector, „;…“-Umleitungen). Greift auf nichts zu.
    /// </summary>
    public static IReadOnlyList<string> RemoteTargetsIn(string? text)
    {
        if (string.IsNullOrEmpty(text)) return [];
        var result = new List<string>();
        AddRemoteTargets(text, result);
        // Jeder Pfad in der Geräteschreibweise für sich: vom Anfang bis zum nächsten solchen Anfang bzw. bis zu einem Zeichen,
        // das in keinem Pfad steht oder einen Platzhalter beendet (Pfade dürfen Leerzeichen enthalten)
        var starts = DeviceStart().Matches(text);
        for (int i = 0; i < starts.Count; i++)
        {
            int begin = starts[i].Index, prefix = starts[i].Length;
            int end = i + 1 < starts.Count ? starts[i + 1].Index : text.Length;
            int stop = text.IndexOfAny(DeviceStopChars, begin + prefix, end - begin - prefix);
            if (stop >= 0) end = stop;
            if (DeviceTarget(text[begin..end]) is { } target && !result.Contains(target, StringComparer.OrdinalIgnoreCase)) result.Add(target);
        }
        return result;
    }

    private static readonly char[] DeviceStopChars = ['\r', '\n', '{', '}', '<', '>', '"', '|', '*', '?'];

    // Rechner eines einzelnen Pfads in der Geräteschreibweise wie Classify – nur die Zweige, die allein am Text entscheiden
    // („UNC\…“, „GLOBALROOT\…“); ein lokaler Pfad wird nicht weiter geprüft (keine Zugriffe auf Laufwerke oder Verknüpfungen)
    private static string? DeviceTarget(string candidate)
    {
        var p = candidate.Replace('/', '\\');
        // Wie Resolve: Windows löst „..“ in „\\.\…“ vor dem Zugriff auf, auch über den Laufwerksteil hinweg, „\\?\…“ nicht
        if (OperatingSystem.IsWindows() && p.StartsWith(@"\\.\", StringComparison.Ordinal))
            p = DeviceFullPath(p) ?? "";
        if (p.Length < 4 || !(p.StartsWith(@"\\.\", StringComparison.Ordinal) || p.StartsWith(@"\\?\", StringComparison.Ordinal))) return null;
        var rest = p[4..];
        if (!rest.StartsWith(@"UNC\", StringComparison.OrdinalIgnoreCase) && !rest.StartsWith(@"GLOBALROOT\", StringComparison.OrdinalIgnoreCase))
            return null;
        var verdict = DevicePath(p, p, 0);
        if (verdict.Kind != PathKind.Remote || verdict.Target is @"\\" or @"\\." or @"\\?") return null;
        return verdict.Target;
    }

    private static void AddRemoteTargets(string text, List<string> result)
    {
        foreach (Match m in RemoteReference().Matches(text))
        {
            var host = m.Groups["host"].Value;
            if (host.Length == 0 || host is "." or "?") continue;
            var target = NormalizeTarget(host);
            if (!result.Contains(target, StringComparer.OrdinalIgnoreCase)) result.Add(target);
        }
    }

    [GeneratedRegex(@"(?:file://(?!/)|\\\\(?:[.?]\\(?:UNC|GLOBALROOT\\Device\\Mup)\\)?|(?<![:\w])//(?:[.?]/(?:UNC|GLOBALROOT/Device/Mup)/)?)(?<host>[A-Za-z0-9_][A-Za-z0-9_.\-$]*)", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase)]
    private static partial Regex RemoteReference();

    // Anfang eines Pfads in der Geräteschreibweise: zwei Trennzeichen in beliebiger Mischung, „.“ oder „?“, ein Trennzeichen
    // („\\.\“, „//./“, „\/.\“, „/\.\“, „\\?\“ …); „//“ nicht nach „:“ oder einem Buchstaben (Adressen wie „https://“)
    [GeneratedRegex(@"(?:\\[\\/]|(?<![:\w])/[\\/])[.?][\\/]", RegexOptions.CultureInvariant)]
    private static partial Regex DeviceStart();

    /// <summary>
    /// C8 (Spezifikation 0.3 §6.8, SEC-039, SEC-044): Bereich für Aufrufe von KI-Assistenten. Dateien auf anderen Rechnern – auch
    /// solche, die ein Dokument nennt (Bilder, „Mit Datei verknüpfen“, Datenquellen) – werden nur von Rechnern aus
    /// <c>files.trustedHosts</c> gelesen; <c>files.remote = allow</c>, Bestätigungen und <see cref="TrustRemote"/> gelten
    /// darin nicht, und es gibt keine Rückfrage (<see cref="Blocked"/> wird nicht gemeldet). <see cref="LocalOnly"/> geht vor.
    /// So löst ein präpariertes Etikett beim Zeichnen keine Verbindung zu einem fremden Rechner aus.
    /// </summary>
    public static IDisposable TrustedHostsOnly()
    {
        TrustedHostsOnlyDepth.Value++;
        return new Scope(() => TrustedHostsOnlyDepth.Value--);
    }

    /// <summary>C8: Gilt gerade <see cref="TrustedHostsOnly"/>?</summary>
    public static bool IsTrustedHostsOnly => TrustedHostsOnlyDepth.Value > 0;

    // Ein „\\.\…“-Pfad, wie Windows ihn vor dem Zugriff auflöst (ohne Zugriff); null = nicht auflösbar
    private static string? DeviceFullPath(string p)
    {
        try
        {
            return Path.GetFullPath(p);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    private sealed class Scope(Action dispose) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0) dispose();
        }
    }
}
