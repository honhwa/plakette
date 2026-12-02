// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using static Plakette.Core.Library.LibraryStore;

namespace Plakette.Core.Library;

/// <summary>
/// Vorlagenbibliothek (E11, Kapitel 14 IC-602 … IC-610): ein Ordner – lokal oder auf einem Netzlaufwerk – mit Vorlagen
/// (<c>.plakette</c>) in Unterordnern. Jede Vorlage hat Versionen mit Kommentar, Name und Zeit, Freigaben, Schlagwörter,
/// eine Beschreibung, ein Vorschaubild und kann ausgecheckt (gesperrt) werden; Gelöschtes liegt im Papierkorb.
/// </summary>
/// <remarks>
/// Die Vorlage selbst ist eine gewöhnliche Datei im Ordner (andere Programme und ältere Plakette-Versionen sehen sie);
/// die Verwaltungsdaten liegen im versteckten Ordner <c>.plakette-bibliothek</c>. Mehrere Benutzer können gleichzeitig
/// arbeiten: Jede Änderung läuft unter einer Schreibsperre der Bibliothek (<see cref="LibraryWriteLock"/>), Dateien werden
/// atomar ersetzt, ausgecheckte Vorlagen kann nur ihr Bearbeiter ändern. Alle Methoden werfen bei Problemen
/// <see cref="LibraryException"/> mit übersetzter Meldung. Diese Klasse ist auch die Programmschnittstelle (IC-609) für
/// Befehlszeile und eigene Werkzeuge.
/// </remarks>
public sealed class TemplateLibrary
{
    private readonly IClock _clock;

    private TemplateLibrary(string root, LibraryUser user, IClock clock, string name)
    {
        Root = root;
        User = user;
        _clock = clock;
        Name = name;
    }

    /// <summary>Voller Pfad des Bibliotheksordners.</summary>
    public string Root { get; }

    /// <summary>Wer mit dieser Instanz arbeitet.</summary>
    public LibraryUser User { get; }

    /// <summary>Name der Bibliothek (beim Anlegen vergeben, sonst der Ordnername).</summary>
    public string Name { get; }

    /// <summary>So lange wird auf die Schreibsperre gewartet, wenn ein anderer gerade schreibt.</summary>
    public TimeSpan LockTimeout { get; private init; } = TimeSpan.FromSeconds(10);

    /// <summary>Dieselbe Bibliothek mit anderer Wartezeit auf die Schreibsperre.</summary>
    public TemplateLibrary WithLockTimeout(TimeSpan timeout) => new(Root, User, _clock, Name) { LockTimeout = timeout };

    // ================= Öffnen =================

    /// <summary>Ist <paramref name="root"/> eine Bibliothek? Wirft nie.</summary>
    public static bool IsLibrary(string root)
    {
        try { return File.Exists(System.IO.Path.Combine(root, MetaFolder, MarkerFile)); }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or NotSupportedException) { return false; }
    }

    /// <summary>Öffnet eine eingerichtete Bibliothek.</summary>
    /// <exception cref="LibraryException">Ordner fehlt oder ist keine Bibliothek.</exception>
    public static TemplateLibrary Open(string root, LibraryUser user, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        var full = FullRoot(root);
        if (!Directory.Exists(full)) throw new LibraryException(LibraryErrorKind.NotFound, Message(LibraryStrings.Library_Error_FolderMissing, full));
        var marker = Read<Marker>(System.IO.Path.Combine(full, MetaFolder, MarkerFile))
            ?? throw new LibraryException(LibraryErrorKind.NotALibrary, Message(LibraryStrings.Library_Error_NotLibrary, full));
        return new TemplateLibrary(full, user, clock ?? SystemClock.Instance, marker.Name.Length > 0 ? marker.Name : System.IO.Path.GetFileName(full));
    }

    /// <summary>
    /// Richtet <paramref name="root"/> als Bibliothek ein (der Ordner wird bei Bedarf angelegt; vorhandene Vorlagen bleiben
    /// und bekommen beim ersten Einchecken ihre erste Version). Ist er schon eine, wird sie nur geöffnet.
    /// </summary>
    public static TemplateLibrary Create(string root, LibraryUser user, IClock? clock = null, string? name = null)
    {
        ArgumentNullException.ThrowIfNull(user);
        var full = FullRoot(root);
        if (IsLibrary(full)) return Open(full, user, clock);
        try
        {
            Directory.CreateDirectory(full);
            var meta = System.IO.Path.Combine(full, MetaFolder);
            var info = Directory.CreateDirectory(meta);
            // Unter Windows versteckt, damit der Explorer nur die Vorlagen zeigt
            if (OperatingSystem.IsWindows()) info.Attributes |= FileAttributes.Hidden;
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(full, ex);
        }
        var library = new TemplateLibrary(full, user, clock ?? SystemClock.Instance, string.IsNullOrWhiteSpace(name) ? System.IO.Path.GetFileName(full) : name.Trim());
        using (library.Lock())
            Write(System.IO.Path.Combine(full, MetaFolder, MarkerFile), new Marker { Name = library.Name, Created = library.Now });
        return library;
    }

    /// <summary>
    /// Verbindungsprüfung (Kapitel 14 UI-937): erreichbar, Bibliothek, beschreibbar, Anzahl der Vorlagen, Dauer. Wirft nie.
    /// </summary>
    public static LibraryCheck Check(string root)
    {
        var watch = Stopwatch.StartNew();
        string full;
        try { full = FullRoot(root); }
        catch (LibraryException ex) { return new LibraryCheck(false, false, false, 0, watch.ElapsedMilliseconds, ex.Message); }
        try
        {
            if (!Directory.Exists(full)) return new LibraryCheck(false, false, false, 0, watch.ElapsedMilliseconds, Message(LibraryStrings.Library_Error_FolderMissing, full));
            bool isLibrary = IsLibrary(full);
            int count = Templates(full).Count();
            bool canWrite;
            string? problem = null;
            var probe = System.IO.Path.Combine(isLibrary ? System.IO.Path.Combine(full, MetaFolder) : full, $".probe-{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(probe, [1]);
                File.Delete(probe);
                canWrite = true;
            }
            catch (Exception ex) when (FileProblems.IsExpected(ex))
            {
                canWrite = false;
                problem = Message(LibraryStrings.Library_Check_ReadOnly, full, FileProblems.Describe(ex));
            }
            if (problem is null && !isLibrary) problem = Message(LibraryStrings.Library_Error_NotLibrary, full);
            return new LibraryCheck(true, isLibrary, canWrite, count, watch.ElapsedMilliseconds, problem);
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            return new LibraryCheck(false, false, false, 0, watch.ElapsedMilliseconds, Message(LibraryStrings.Library_Error_Io, full, FileProblems.Describe(ex)));
        }
    }

    // ================= Pfade =================

    /// <summary>Voller Pfad einer Vorlage oder eines Ordners der Bibliothek.</summary>
    public string FullPath(string relative) => System.IO.Path.Combine(Root, LibraryPaths.Normalize(relative, template: false).Replace('/', System.IO.Path.DirectorySeparatorChar));

    /// <summary>Pfad relativ zur Bibliothek, wenn <paramref name="fullPath"/> eine Vorlage in ihr ist; sonst null. Wirft nie.</summary>
    public string? RelativeOf(string fullPath)
    {
        try
        {
            var relative = System.IO.Path.GetRelativePath(Root, System.IO.Path.GetFullPath(fullPath)).Replace('\\', '/');
            if (relative.StartsWith("../", StringComparison.Ordinal) || relative == ".." || System.IO.Path.IsPathRooted(relative)) return null;
            return LibraryPaths.TryNormalize(relative, template: true);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return null;
        }
    }

    // ================= Lesen =================

    /// <summary>Alle Unterordner (relativ, mit „/“), sortiert; die oberste Ebene ist „“ und fehlt in der Liste.</summary>
    public IReadOnlyList<string> Folders()
    {
        try
        {
            return Directory.EnumerateDirectories(Root, "*", SearchOption.AllDirectories)
                .Select(d => System.IO.Path.GetRelativePath(Root, d).Replace('\\', '/'))
                .Where(d => !LibraryPaths.IsHidden(d))
                .Order(StringComparer.OrdinalIgnoreCase).ToList();
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(Root, ex);
        }
    }

    /// <summary>Legt einen Ordner an (auch verschachtelt).</summary>
    public void CreateFolder(string relative)
    {
        var path = FullPath(LibraryPaths.Normalize(relative, template: false));
        try { Directory.CreateDirectory(path); }
        catch (Exception ex) when (FileProblems.IsExpected(ex)) { throw Io(path, ex); }
    }

    /// <summary>Die Vorlagen in <paramref name="folder"/> (null bzw. „“ = ganze Bibliothek), nach Pfad sortiert.</summary>
    public IReadOnlyList<LibraryEntry> List(string? folder = null, bool recursive = true)
    {
        var start = string.IsNullOrEmpty(folder) ? Root : FullPath(LibraryPaths.Normalize(folder, template: false));
        if (!Directory.Exists(start)) throw new LibraryException(LibraryErrorKind.NotFound, Message(LibraryStrings.Library_Error_FolderMissing, folder));
        try
        {
            return Templates(start, recursive)
                .Select(f => System.IO.Path.GetRelativePath(Root, f).Replace('\\', '/'))
                .Order(StringComparer.OrdinalIgnoreCase)
                .Select(Describe).ToList();
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(start, ex);
        }
    }

    /// <summary>Eine Vorlage.</summary>
    /// <exception cref="LibraryException">Gibt es nicht.</exception>
    public LibraryEntry Get(string relative)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        if (!File.Exists(FullPath(path))) throw NotFound(path);
        return Describe(path);
    }

    /// <summary>Alle Schlagwörter der Bibliothek, sortiert.</summary>
    public IReadOnlyList<string> AllTags() => List().SelectMany(e => e.Tags).Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>
    /// Suche: jedes Wort von <paramref name="query"/> muss vorkommen – im Namen, Ordner, in Schlagwörtern, Beschreibung,
    /// Versionskommentaren oder (mit <paramref name="content"/>) in einem Text des Etiketts (Inhalte, Namen, Beschreibungen).
    /// <paramref name="tags"/> verlangt zusätzlich alle diese Schlagwörter. Ohne Groß-/Kleinschreibung.
    /// </summary>
    public IReadOnlyList<LibraryEntry> Search(string? query, IReadOnlyCollection<string>? tags = null, bool content = true)
    {
        var words = (query ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var result = new List<LibraryEntry>();
        foreach (var entry in List())
        {
            if (tags is { Count: > 0 } && !tags.All(t => entry.Tags.Contains(t, StringComparer.OrdinalIgnoreCase))) continue;
            if (words.Length == 0) { result.Add(entry); continue; }
            var meta = new StringBuilder().Append(entry.Path).Append('\n').Append(entry.Description).Append('\n')
                .AppendJoin('\n', entry.Tags).Append('\n').AppendJoin('\n', entry.Versions.Select(v => v.Comment)).ToString();
            string? text = null;
            bool all = true;
            foreach (var word in words)
            {
                if (meta.Contains(word, StringComparison.OrdinalIgnoreCase)) continue;
                if (content)
                {
                    text ??= LabelText(FullPath(entry.Path));
                    if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) continue;
                }
                all = false;
                break;
            }
            if (all) result.Add(entry);
        }
        return result;
    }

    /// <summary>Die Versionen einer Vorlage, älteste zuerst.</summary>
    public IReadOnlyList<LibraryVersion> History(string relative) => Get(relative).Versions;

    /// <summary>Alle Freigaben und Widerrufe einer Vorlage, älteste zuerst.</summary>
    public IReadOnlyList<LibraryApproval> Approvals(string relative)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        return ReadEntry(path)?.Approvals ?? [];
    }

    /// <summary>Der Inhalt einer Version (die Bytes der Datei, wie sie eingecheckt wurde).</summary>
    public byte[] ReadVersion(string relative, int number)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        var data = ReadEntry(path);
        if (data is null || !data.Versions.Any(v => v.Number == number))
        {
            if (!File.Exists(FullPath(path)) && data is null) throw NotFound(path);
            throw new LibraryException(LibraryErrorKind.InvalidVersion, Message(LibraryStrings.Library_Error_InvalidVersion, path, number));
        }
        return ReadBytes(VersionFile(EntryFolder(Root, path), number));
    }

    /// <summary>Eine Version als Etikett (relative Bildpfade gelten zum Ordner der Vorlage).</summary>
    public LabelDocument LoadVersion(string relative, int number)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        var document = Parse(path, ReadVersion(path, number));
        Rendering.Images.LabelImages.SetBaseDirectory(document, System.IO.Path.GetDirectoryName(FullPath(path)));
        return document;
    }

    /// <summary>Die freigegebene Version einer Vorlage; null = keine Freigabe.</summary>
    public LibraryVersion? ApprovedVersion(string relative)
    {
        var entry = Get(relative);
        return entry.Approval is { } approval ? entry.Versions.FirstOrDefault(v => v.Number == approval.Version) : null;
    }

    /// <summary>
    /// Vergleicht zwei Versionen (Eigenschaften und Druckbild); <paramref name="after"/> null = die aktuelle Datei.
    /// </summary>
    public LabelComparison Compare(string relative, int before, int? after)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        var a = LoadVersion(path, before);
        LabelDocument b;
        if (after is { } number) b = LoadVersion(path, number);
        else
        {
            b = Parse(path, ReadBytes(FullPath(path)));
            Rendering.Images.LabelImages.SetBaseDirectory(b, System.IO.Path.GetDirectoryName(FullPath(path)));
        }
        return LabelDiff.Compare(a, b, _clock);
    }

    // ================= Versionen =================

    /// <summary>
    /// Legt eine neue Vorlage an (Version 1). Den Pfad darf es noch nicht geben; fehlende Ordner werden angelegt.
    /// </summary>
    public LibraryVersion Add(string relative, byte[] content, string comment, LibraryVersionKind kind = LibraryVersionKind.Commit)
    {
        ArgumentNullException.ThrowIfNull(content);
        var path = LibraryPaths.Normalize(relative, template: true);
        Parse(path, content);
        using var _ = Lock();
        if (File.Exists(FullPath(path))) throw new LibraryException(LibraryErrorKind.Exists, Message(LibraryStrings.Library_Error_Exists, path));
        // Reste einer früher gelöschten Vorlage gleichen Namens gehören nicht zur neuen
        var folder = EntryFolder(Root, path);
        if (Directory.Exists(folder)) TryDeleteFolder(folder);
        return CommitLocked(path, content, comment, kind, null);
    }

    /// <summary>
    /// Checkt den aktuellen Inhalt der Datei als neue Version ein (z. B. von außen hineinkopiert). Hat die Datei schon
    /// genau den Inhalt der letzten Version, entsteht keine neue: das Ergebnis ist dann die letzte Version.
    /// </summary>
    public LibraryVersion Commit(string relative, string comment)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        using var _ = Lock();
        if (!File.Exists(FullPath(path))) throw NotFound(path);
        return CommitLocked(path, ReadBytes(FullPath(path)), comment, LibraryVersionKind.Commit, null);
    }

    /// <summary>
    /// Speichert <paramref name="content"/> als neue Version und als aktuelle Datei. Hat ein anderer die Vorlage
    /// ausgecheckt, ist das ein <see cref="LibraryErrorKind.Locked"/>-Fehler.
    /// </summary>
    public LibraryVersion Commit(string relative, byte[] content, string comment, LibraryVersionKind kind = LibraryVersionKind.Commit)
    {
        ArgumentNullException.ThrowIfNull(content);
        var path = LibraryPaths.Normalize(relative, template: true);
        Parse(path, content);
        using var _ = Lock();
        return CommitLocked(path, content, comment, kind, null);
    }

    /// <summary>
    /// Zurückrollen (IC-607): der Inhalt von Version <paramref name="number"/> wird die neue, letzte Version (nichts geht
    /// verloren, auch die zurückgenommenen Versionen bleiben im Verlauf).
    /// </summary>
    public LibraryVersion Rollback(string relative, int number, string comment)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        var content = ReadVersion(path, number);
        using var _ = Lock();
        return CommitLocked(path, content, comment, LibraryVersionKind.Rollback, number, alwaysNew: true);
    }

    private LibraryVersion CommitLocked(string path, byte[] content, string comment, LibraryVersionKind kind, int? basedOn, bool alwaysNew = false)
    {
        EnsureNotLockedByOther(path);
        var folder = EntryFolder(Root, path);
        var data = ReadEntry(path) ?? new EntryData { Path = path };
        data.Path = path;
        var sha = Sha256(content);
        var file = FullPath(path);
        if (!alwaysNew && data.Versions.Count > 0 && data.Versions[^1].Sha256 == sha)
        {
            // Nichts geändert: keine neue Version, nur die Datei wieder auf den Stand der Version bringen
            if (!File.Exists(file) || Sha256(ReadBytes(file)) != sha) WriteBytes(file, content);
            return data.Versions[^1];
        }
        int number = data.Versions.Count == 0 ? 1 : data.Versions.Max(v => v.Number) + 1;
        var version = new LibraryVersion(number, (comment ?? "").Trim(), User.Name, User.Machine, Now, sha, content.LongLength, kind, basedOn);
        WriteBytes(VersionFile(folder, number), content);
        data.Versions.Add(version);
        Write(System.IO.Path.Combine(folder, "eintrag.json"), data);
        if (!File.Exists(file) || Sha256(ReadBytes(file)) != sha) WriteBytes(file, content);
        // Zusammenführung B14/B19: jede neue Version kommt ins Änderungsprotokoll der Produktion (Quelle Bibliothek)
        if (Production.ProductionMonitor.Current is { } monitor)
        {
            try
            {
                string? before = data.Versions.Count > 1 ? System.Text.Encoding.UTF8.GetString(ReadBytes(VersionFile(folder, data.Versions[^2].Number))) : null;
                monitor.RecordSaved(file, Parse(path, content), before, Production.ProductionSource.Library);
            }
            catch (Exception ex) when (ex is LibraryException or Production.ProductionException or IOException)
            {
                System.Diagnostics.Trace.TraceWarning($"Plakette: Version von „{path}“ nicht im Änderungsprotokoll: {ex.Message}");
            }
        }
        return version;
    }

    // ================= Auschecken =================

    /// <summary>Checkt eine Vorlage zum Bearbeiten aus (Sperre für alle anderen). Hat man sie schon selbst, bleibt alles.</summary>
    public LibraryCheckOut CheckOut(string relative)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        using var _ = Lock();
        if (!File.Exists(FullPath(path))) throw NotFound(path);
        if (ReadCheckOut(path) is { } existing)
        {
            if (User.Same(existing.User, existing.Machine)) return existing;
            throw LockedBy(path, existing);
        }
        var checkOut = new LibraryCheckOut(User.Name, User.Machine, Now);
        Write(CheckOutFile(EntryFolder(Root, path)), checkOut);
        return checkOut;
    }

    /// <summary>
    /// Einchecken: der aktuelle Inhalt der Datei (oder <paramref name="content"/>) wird mit Kommentar eine neue Version, die
    /// Sperre fällt weg. Ohne Änderung entsteht keine neue Version (Ergebnis null).
    /// </summary>
    public LibraryVersion? CheckIn(string relative, string comment, byte[]? content = null)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        if (content is not null) Parse(path, content);
        using var _ = Lock();
        var checkOut = ReadCheckOut(path);
        if (checkOut is null || !User.Same(checkOut.User, checkOut.Machine))
            throw checkOut is null
                ? new LibraryException(LibraryErrorKind.NotCheckedOut, Message(LibraryStrings.Library_Error_NotCheckedOut, path))
                : LockedBy(path, checkOut);
        var bytes = content ?? ReadBytes(FullPath(path));
        int before = ReadEntry(path)?.Versions.Count ?? 0;
        var version = CommitLocked(path, bytes, comment, LibraryVersionKind.Commit, null);
        DeleteCheckOut(path);
        return (ReadEntry(path)?.Versions.Count ?? 0) > before ? version : null;
    }

    /// <summary>Auschecken verwerfen: die Datei bekommt wieder den Inhalt der letzten Version, die Sperre fällt weg.</summary>
    public void DiscardCheckOut(string relative)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        using var _ = Lock();
        var checkOut = ReadCheckOut(path);
        if (checkOut is null) throw new LibraryException(LibraryErrorKind.NotCheckedOut, Message(LibraryStrings.Library_Error_NotCheckedOut, path));
        if (!User.Same(checkOut.User, checkOut.Machine)) throw LockedBy(path, checkOut);
        if (ReadEntry(path) is { Versions.Count: > 0 } data)
        {
            var content = ReadBytes(VersionFile(EntryFolder(Root, path), data.Versions[^1].Number));
            WriteBytes(FullPath(path), content);
        }
        DeleteCheckOut(path);
    }

    /// <summary>
    /// Hebt die Sperre eines anderen auf (Verwalter, z. B. wenn ein Kollege krank ist); die Datei bleibt, wie sie ist.
    /// </summary>
    public void ReleaseCheckOut(string relative)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        using var _ = Lock();
        if (ReadCheckOut(path) is null) throw new LibraryException(LibraryErrorKind.NotCheckedOut, Message(LibraryStrings.Library_Error_NotCheckedOut, path));
        DeleteCheckOut(path);
    }

    // ================= Freigabe, Schlagwörter, Beschreibung =================

    /// <summary>
    /// Gibt eine Version frei (Standard: die letzte), mit Name und Zeit (IC-606). Läuft die Produktion (B19,
    /// <see cref="Production.ProductionMonitor.Current"/>), kommt dieselbe Fassung in deren Freigabeliste – mit E-Signatur
    /// light (<paramref name="confirmation"/>, ohne Angabe der Anmeldename), Vier-Augen-Prinzip und Eintrag im Protokoll;
    /// lehnt sie ab, bleibt auch die Bibliothek ohne Freigabe.
    /// </summary>
    public LibraryApproval Approve(string relative, int? version, string comment, string? confirmation = null)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        using var _ = Lock();
        var data = ReadEntry(path);
        if (data is null || data.Versions.Count == 0)
        {
            if (!File.Exists(FullPath(path))) throw NotFound(path);
            throw new LibraryException(LibraryErrorKind.InvalidVersion, Message(LibraryStrings.Library_Error_NoVersions, path));
        }
        int number = version ?? data.Versions[^1].Number;
        if (!data.Versions.Any(v => v.Number == number))
            throw new LibraryException(LibraryErrorKind.InvalidVersion, Message(LibraryStrings.Library_Error_InvalidVersion, path, number));
        // Zusammenführung B14/B19: eine Freigabe-Logik – die Freigabeliste der Produktion entscheidet beim Druck
        if (Production.ProductionMonitor.Current is { } monitor)
        {
            try
            {
                monitor.Approve(FullPath(path), Parse(path, ReadBytes(VersionFile(EntryFolder(Root, path), number))), confirmation ?? monitor.User,
                    (comment ?? "").Trim(), Production.ProductionSource.Library);
            }
            catch (Production.ProductionException ex)
            {
                throw new LibraryException(LibraryErrorKind.Locked, ex.Message);
            }
        }
        var approval = new LibraryApproval(number, User.Name, User.Machine, Now, (comment ?? "").Trim());
        data.Approvals.Add(approval);
        Write(System.IO.Path.Combine(EntryFolder(Root, path), "eintrag.json"), data);
        return approval;
    }

    /// <summary>
    /// Widerruft die geltende Freigabe; läuft die Produktion (B19), zieht sie die Freigabe dieser Fassung dort ebenfalls zurück
    /// (Grund = Kommentar, sonst „Widerruf aus der Bibliothek“).
    /// </summary>
    public LibraryApproval Revoke(string relative, string comment, string? confirmation = null)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        using var _ = Lock();
        var data = ReadEntry(path);
        if (data?.CurrentApproval is not { } current) throw new LibraryException(LibraryErrorKind.InvalidVersion, Message(LibraryStrings.Library_Error_NotApproved, path));
        if (Production.ProductionMonitor.Current is { } monitor)
        {
            try
            {
                var document = Parse(path, ReadBytes(VersionFile(EntryFolder(Root, path), current.Version)));
                string reason = string.IsNullOrWhiteSpace(comment) ? LibraryStrings.Library_Revoke_DefaultReason : comment.Trim();
                monitor.Revoke(Production.TemplateHash.Of(LabelFile.Serialize(document)), confirmation ?? monitor.User, reason, Production.ProductionSource.Library);
            }
            catch (Production.ProductionException ex)
            {
                throw new LibraryException(LibraryErrorKind.Locked, ex.Message);
            }
        }
        var revoke = new LibraryApproval(current.Version, User.Name, User.Machine, Now, (comment ?? "").Trim(), Revoked: true);
        data.Approvals.Add(revoke);
        Write(System.IO.Path.Combine(EntryFolder(Root, path), "eintrag.json"), data);
        return revoke;
    }

    /// <summary>Setzt die Schlagwörter (ohne Leerraum am Rand, ohne Doppelte, sortiert).</summary>
    public IReadOnlyList<string> SetTags(string relative, IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var path = LibraryPaths.Normalize(relative, template: true);
        var clean = NormalizeTags(tags);
        Update(path, data => data.Tags = clean.ToList());
        return clean;
    }

    /// <summary>Setzt die Beschreibung.</summary>
    public void SetDescription(string relative, string description)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        Update(path, data => data.Description = (description ?? "").Trim());
    }

    /// <summary>Schlagwörter bereinigt: getrimmt, ohne leere und doppelte (ohne Groß-/Kleinschreibung), sortiert, höchstens 50 Zeichen.</summary>
    public static IReadOnlyList<string> NormalizeTags(IEnumerable<string> tags) =>
        tags.Where(t => t is not null).SelectMany(t => t.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Where(t => t.Length > 0).Select(t => t.Length > 50 ? t[..50] : t)
            .Distinct(StringComparer.OrdinalIgnoreCase).Order(StringComparer.OrdinalIgnoreCase).ToList();

    private void Update(string path, Action<EntryData> change)
    {
        using var _ = Lock();
        if (!File.Exists(FullPath(path))) throw NotFound(path);
        var data = ReadEntry(path) ?? new EntryData { Path = path };
        change(data);
        Write(System.IO.Path.Combine(EntryFolder(Root, path), "eintrag.json"), data);
    }

    // ================= Verschieben, Löschen, Papierkorb =================

    /// <summary>Verschiebt bzw. benennt eine Vorlage um; Versionen, Freigaben und Schlagwörter wandern mit.</summary>
    public void Move(string relative, string target)
    {
        var from = LibraryPaths.Normalize(relative, template: true);
        var to = LibraryPaths.Normalize(target, template: true);
        using var _ = Lock();
        if (!File.Exists(FullPath(from))) throw NotFound(from);
        if (ReadCheckOut(from) is { } checkOut) throw LockedBy(from, checkOut);
        if (File.Exists(FullPath(to)) && !string.Equals(from, to, StringComparison.OrdinalIgnoreCase))
            throw new LibraryException(LibraryErrorKind.Exists, Message(LibraryStrings.Library_Error_Exists, to));
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FullPath(to))!);
            File.Move(FullPath(from), FullPath(to));
            var oldFolder = EntryFolder(Root, from);
            var newFolder = EntryFolder(Root, to);
            if (Directory.Exists(oldFolder) && oldFolder != newFolder)
            {
                if (Directory.Exists(newFolder)) Directory.Delete(newFolder, recursive: true);
                Directory.Move(oldFolder, newFolder);
            }
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(FullPath(to), ex);
        }
        if (ReadEntry(to) is { } data)
        {
            data.Path = to;
            Write(System.IO.Path.Combine(EntryFolder(Root, to), "eintrag.json"), data);
        }
    }

    /// <summary>Legt eine Vorlage mit allen Versionen in den Papierkorb (IC-608). Ausgecheckte Vorlagen bleiben.</summary>
    public LibraryTrashEntry Delete(string relative)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        using var _ = Lock();
        if (!File.Exists(FullPath(path))) throw NotFound(path);
        if (ReadCheckOut(path) is { } checkOut) throw LockedBy(path, checkOut);
        var id = Now.UtcDateTime.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..6];
        var target = System.IO.Path.Combine(TrashFolder(Root), id);
        int versions = ReadEntry(path)?.Versions.Count ?? 0;
        try
        {
            Directory.CreateDirectory(target);
            Write(System.IO.Path.Combine(target, "papierkorb.json"), new TrashData { OriginalPath = path, DeletedBy = User.Name, Machine = User.Machine, DeletedAt = Now });
            var meta = EntryFolder(Root, path);
            if (Directory.Exists(meta)) Directory.Move(meta, System.IO.Path.Combine(target, "eintrag"));
            File.Move(FullPath(path), System.IO.Path.Combine(target, "vorlage" + LabelFile.Extension));
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(FullPath(path), ex);
        }
        return new LibraryTrashEntry(id, path, User.Name, Now, versions);
    }

    /// <summary>Der Papierkorb, zuletzt Gelöschtes zuerst.</summary>
    public IReadOnlyList<LibraryTrashEntry> Trash()
    {
        var folder = TrashFolder(Root);
        if (!Directory.Exists(folder)) return [];
        var result = new List<LibraryTrashEntry>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(folder))
            {
                TrashData? data;
                try { data = Read<TrashData>(System.IO.Path.Combine(dir, "papierkorb.json")); }
                catch (LibraryException) { continue; }
                if (data is null) continue;
                var entry = Read<EntryData>(System.IO.Path.Combine(dir, "eintrag", "eintrag.json"));
                result.Add(new LibraryTrashEntry(System.IO.Path.GetFileName(dir), data.OriginalPath, data.DeletedBy, data.DeletedAt, entry?.Versions.Count ?? 0));
            }
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(folder, ex);
        }
        return result.OrderByDescending(e => e.DeletedAt).ThenBy(e => e.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Holt eine Vorlage aus dem Papierkorb an ihren alten Platz (bzw. nach <paramref name="target"/>) zurück, mit allen
    /// Versionen. Das Ziel darf es nicht geben. Ergebnis: der Pfad in der Bibliothek.
    /// </summary>
    public string Restore(string id, string? target = null)
    {
        var folder = TrashEntryFolder(id);
        var data = Read<TrashData>(System.IO.Path.Combine(folder, "papierkorb.json"))
            ?? throw new LibraryException(LibraryErrorKind.NotFound, Message(LibraryStrings.Library_Error_TrashNotFound, id));
        var path = LibraryPaths.Normalize(target ?? data.OriginalPath, template: true);
        using var _ = Lock();
        if (File.Exists(FullPath(path))) throw new LibraryException(LibraryErrorKind.Exists, Message(LibraryStrings.Library_Error_Exists, path));
        try
        {
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(FullPath(path))!);
            var meta = EntryFolder(Root, path);
            if (Directory.Exists(meta)) Directory.Delete(meta, recursive: true);
            var oldMeta = System.IO.Path.Combine(folder, "eintrag");
            if (Directory.Exists(oldMeta))
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(meta)!);
                Directory.Move(oldMeta, meta);
                // Eine Sperre von damals gilt nicht mehr
                var stale = CheckOutFile(meta);
                if (File.Exists(stale)) File.Delete(stale);
            }
            File.Move(System.IO.Path.Combine(folder, "vorlage" + LabelFile.Extension), FullPath(path));
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(FullPath(path), ex);
        }
        if (ReadEntry(path) is { } entry && entry.Path != path)
        {
            entry.Path = path;
            Write(System.IO.Path.Combine(EntryFolder(Root, path), "eintrag.json"), entry);
        }
        return path;
    }

    /// <summary>Löscht einen Eintrag des Papierkorbs endgültig.</summary>
    public void Purge(string id)
    {
        var folder = TrashEntryFolder(id);
        if (!Directory.Exists(folder)) throw new LibraryException(LibraryErrorKind.NotFound, Message(LibraryStrings.Library_Error_TrashNotFound, id));
        using var _ = Lock();
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (FileProblems.IsExpected(ex)) { throw Io(folder, ex); }
    }

    /// <summary>Leert den Papierkorb; Ergebnis: Anzahl der gelöschten Einträge.</summary>
    public int EmptyTrash()
    {
        var entries = Trash();
        foreach (var entry in entries) Purge(entry.Id);
        return entries.Count;
    }

    private string TrashEntryFolder(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.IndexOfAny(['/', '\\', '.']) >= 0 || id.Length > 64)
            throw new LibraryException(LibraryErrorKind.NotFound, Message(LibraryStrings.Library_Error_TrashNotFound, id));
        return System.IO.Path.Combine(TrashFolder(Root), id);
    }

    // ================= Vorschaubilder =================

    /// <summary>
    /// Vorschaubild (PNG, längere Kante höchstens <paramref name="maxSize"/> Pixel) der aktuellen Datei bzw. einer
    /// Version; je Inhalt zwischengespeichert. null, wenn das Etikett sich nicht zeichnen lässt.
    /// </summary>
    public byte[]? Thumbnail(string relative, int? version = null, int maxSize = 200)
    {
        var path = LibraryPaths.Normalize(relative, template: true);
        var content = version is { } number ? ReadVersion(path, number) : ReadBytes(FullPath(path));
        var cache = System.IO.Path.Combine(EntryFolder(Root, path), "vorschau", Sha256(content)[..16] + "-" + maxSize + ".png");
        try
        {
            if (File.Exists(cache)) return File.ReadAllBytes(cache);
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            // Zwischenspeicher nicht lesbar: neu zeichnen
        }
        LabelDocument document;
        try { document = Parse(path, content); }
        catch (LibraryException) { return null; }
        Rendering.Images.LabelImages.SetBaseDirectory(document, System.IO.Path.GetDirectoryName(FullPath(path)));
        var png = LibraryImages.Thumbnail(document, maxSize, _clock);
        if (png is null) return null;
        try { AtomicFile.Write(cache, png, ownerOnly: false); }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            // Nur ein Zwischenspeicher – ohne Schreibrecht wird jedes Mal gezeichnet
        }
        return png;
    }

    // ================= Intern =================

    private DateTimeOffset Now => _clock.Now;

    private LibraryWriteLock Lock() => LibraryWriteLock.Acquire(Root, LockTimeout);

    private LibraryEntry Describe(string path)
    {
        var file = new FileInfo(FullPath(path));
        // Beschädigte Verwaltungsdaten einer Vorlage sollen die Liste nicht verhindern: dann ohne Versionen
        EntryData? data;
        try { data = ReadEntry(path); }
        catch (LibraryException ex) when (ex.Kind == LibraryErrorKind.Io)
        {
            Trace.TraceWarning($"Plakette: Bibliothek, Eintrag nicht lesbar: {ex.InnerException?.GetType().Name}");
            data = null;
        }
        LibraryCheckOut? checkOut;
        try { checkOut = ReadCheckOut(path); }
        catch (LibraryException) { checkOut = null; }
        var versions = data?.Versions ?? [];
        bool modified = true;
        if (versions.Count > 0 && file.Exists)
        {
            var latest = versions[^1];
            modified = file.Length != latest.Size || Sha256(ReadBytes(file.FullName)) != latest.Sha256;
        }
        return new LibraryEntry(path, data?.Tags ?? [], data?.Description ?? "", versions, data?.CurrentApproval, checkOut, modified,
            file.Exists ? new DateTimeOffset(file.LastWriteTimeUtc, TimeSpan.Zero) : default, file.Exists ? file.Length : 0);
    }

    private EntryData? ReadEntry(string path) => Read<EntryData>(System.IO.Path.Combine(EntryFolder(Root, path), "eintrag.json"));

    private LibraryCheckOut? ReadCheckOut(string path) => Read<LibraryCheckOut>(CheckOutFile(EntryFolder(Root, path)));

    private void DeleteCheckOut(string path)
    {
        var file = CheckOutFile(EntryFolder(Root, path));
        try { File.Delete(file); }
        catch (Exception ex) when (FileProblems.IsExpected(ex)) { throw Io(file, ex); }
    }

    private void EnsureNotLockedByOther(string path)
    {
        if (ReadCheckOut(path) is { } checkOut && !User.Same(checkOut.User, checkOut.Machine)) throw LockedBy(path, checkOut);
    }

    private static LibraryException LockedBy(string path, LibraryCheckOut checkOut) =>
        new(LibraryErrorKind.Locked, Message(LibraryStrings.Library_Error_Locked, path, checkOut.User, checkOut.Machine, checkOut.Time.ToLocalTime().ToString("g", System.Globalization.CultureInfo.CurrentCulture)));

    private static LibraryException NotFound(string path) => new(LibraryErrorKind.NotFound, Message(LibraryStrings.Library_Error_TemplateNotFound, path));

    /// <summary>Prüft, dass <paramref name="content"/> ein Etikett ist, und liest es.</summary>
    private static LabelDocument Parse(string path, byte[] content)
    {
        try
        {
            return LabelFile.Deserialize(Encoding.UTF8.GetString(content));
        }
        catch (LabelFileException ex)
        {
            throw new LibraryException(LibraryErrorKind.InvalidLabel, Message(LibraryStrings.Library_Error_InvalidLabel, path, ex.Message), ex);
        }
    }

    /// <summary>Alle Texte (Werte) eines Etiketts für die Suche; „“, wenn es sich nicht lesen lässt.</summary>
    private static string LabelText(string file)
    {
        try
        {
            var bytes = AtomicFile.ReadAllBytes(file);
            using var json = JsonDocument.Parse(bytes, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 256 });
            var text = new StringBuilder();
            Collect(json.RootElement, text);
            return text.ToString();
        }
        catch (Exception ex) when (ex is JsonException || FileProblems.IsExpected(ex))
        {
            return "";
        }

        static void Collect(JsonElement element, StringBuilder text)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var property in element.EnumerateObject())
                        // Eingebettete Dateien (Base64) sind kein Suchtext
                        if (property.Name is not ("data" or "assets")) Collect(property.Value, text);
                    break;
                case JsonValueKind.Array:
                    foreach (var item in element.EnumerateArray()) Collect(item, text);
                    break;
                case JsonValueKind.String:
                    text.Append(element.GetString()).Append('\n');
                    break;
            }
        }
    }

    private static IEnumerable<string> Templates(string start, bool recursive = true) =>
        Directory.EnumerateFiles(start, "*" + LabelFile.Extension, recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly)
            .Where(f => !LibraryPaths.IsHidden(System.IO.Path.GetRelativePath(start, f).Replace('\\', '/')) && LabelFile.IsLabelPath(f));

    private static string FullRoot(string root)
    {
        if (string.IsNullOrWhiteSpace(root)) throw new LibraryException(LibraryErrorKind.InvalidPath, Message(LibraryStrings.Library_Error_InvalidPath, root));
        try { return System.IO.Path.TrimEndingDirectorySeparator(System.IO.Path.GetFullPath(root.Trim())); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new LibraryException(LibraryErrorKind.InvalidPath, Message(LibraryStrings.Library_Error_InvalidPath, root), ex);
        }
    }

    private static void TryDeleteFolder(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception ex) when (FileProblems.IsExpected(ex)) { Trace.TraceWarning($"Plakette: Bibliothek, alter Eintrag nicht entfernt: {ex.GetType().Name}"); }
    }
}
