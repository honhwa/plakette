// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Core.Library;

/// <summary>
/// Ablage der Verwaltungsdaten einer Bibliothek im versteckten Ordner <see cref="MetaFolder"/>: je Vorlage ein Ordner mit
/// <c>eintrag.json</c> (Schlagwörter, Beschreibung, Versionen, Freigaben), den Versionen als <c>versionen/000001.plakette</c>,
/// der Sperre <c>ausgecheckt.json</c> und Vorschaubildern; dazu der Papierkorb und die Schreibsperre der ganzen Bibliothek.
/// </summary>
internal static class LibraryStore
{
    /// <summary>Versteckter Ordner mit den Verwaltungsdaten.</summary>
    public const string MetaFolder = ".plakette-bibliothek";

    /// <summary>Kennzeichen-Datei: der Ordner ist eine Bibliothek.</summary>
    public const string MarkerFile = "bibliothek.json";

    /// <summary>Formatversion der Verwaltungsdaten.</summary>
    public const int FormatVersion = 1;

    internal static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Inhalt von <c>bibliothek.json</c>.</summary>
    internal sealed class Marker
    {
        public int Format { get; set; } = FormatVersion;
        public string Name { get; set; } = "";
        public DateTimeOffset Created { get; set; }
    }

    /// <summary>Inhalt von <c>eintrag.json</c> je Vorlage.</summary>
    internal sealed class EntryData
    {
        public string Path { get; set; } = "";
        public List<string> Tags { get; set; } = [];
        public string Description { get; set; } = "";
        public List<LibraryVersion> Versions { get; set; } = [];
        public List<LibraryApproval> Approvals { get; set; } = [];

        /// <summary>Die geltende Freigabe: die letzte, die nicht widerrufen wurde (ein Widerruf hebt alle vorigen auf).</summary>
        public LibraryApproval? CurrentApproval => Approvals.Count == 0 || Approvals[^1].Revoked ? null : Approvals[^1];
    }

    /// <summary>Inhalt von <c>papierkorb.json</c> je gelöschter Vorlage.</summary>
    internal sealed class TrashData
    {
        public string OriginalPath { get; set; } = "";
        public string DeletedBy { get; set; } = "";
        public string Machine { get; set; } = "";
        public DateTimeOffset DeletedAt { get; set; }
    }

    /// <summary>Ordner der Verwaltungsdaten einer Vorlage (Name aus der Prüfsumme des Pfads, ohne Groß-/Kleinschreibung).</summary>
    public static string EntryFolder(string root, string relative) =>
        System.IO.Path.Combine(root, MetaFolder, "eintraege", Key(relative));

    /// <summary>Kennung eines Pfads: die ersten 16 Hex-Zeichen von SHA-256 des Pfads in Kleinbuchstaben.</summary>
    public static string Key(string relative) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(relative.ToLowerInvariant())), 0, 8).ToLowerInvariant();

    /// <summary>Ordner des Papierkorbs.</summary>
    public static string TrashFolder(string root) => System.IO.Path.Combine(root, MetaFolder, "papierkorb");

    /// <summary>Datei einer Version.</summary>
    public static string VersionFile(string entryFolder, int number) =>
        System.IO.Path.Combine(entryFolder, "versionen", number.ToString("000000", CultureInfo.InvariantCulture) + Plakette.Core.Format.LabelFile.Extension);

    /// <summary>Die Sperrdatei „ausgecheckt“.</summary>
    public static string CheckOutFile(string entryFolder) => System.IO.Path.Combine(entryFolder, "ausgecheckt.json");

    /// <summary>Prüfsumme (hex, klein).</summary>
    public static string Sha256(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>Liest JSON; fehlt die Datei, null. Kaputte Daten sind ein <see cref="LibraryErrorKind.Io"/>-Fehler.</summary>
    public static T? Read<T>(string path) where T : class
    {
        byte[] bytes;
        try
        {
            if (!File.Exists(path)) return null;
            bytes = AtomicFile.ReadAllBytes(path);
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(path, ex);
        }
        try
        {
            return JsonSerializer.Deserialize<T>(bytes, Json);
        }
        catch (JsonException ex)
        {
            throw new LibraryException(LibraryErrorKind.Io, Message(LibraryStrings.Library_Error_Broken, path), ex);
        }
    }

    /// <summary>Schreibt JSON atomar (für alle Benutzer der Freigabe lesbar).</summary>
    public static void Write<T>(string path, T value) => WriteBytes(path, JsonSerializer.SerializeToUtf8Bytes(value, Json));

    /// <summary>Schreibt Bytes atomar (für alle Benutzer der Freigabe lesbar).</summary>
    public static void WriteBytes(string path, byte[] data)
    {
        try
        {
            AtomicFile.Write(path, data, ownerOnly: false);
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(path, ex);
        }
    }

    /// <summary>Liest eine Datei ganz.</summary>
    public static byte[] ReadBytes(string path)
    {
        try
        {
            return AtomicFile.ReadAllBytes(path);
        }
        catch (Exception ex) when (FileProblems.IsExpected(ex))
        {
            throw Io(path, ex);
        }
    }

    /// <summary>Lese- oder Schreibfehler mit übersetzter Beschreibung.</summary>
    public static LibraryException Io(string path, Exception ex) =>
        new(LibraryErrorKind.Io, Message(LibraryStrings.Library_Error_Io, System.IO.Path.GetFileName(path), FileProblems.Describe(ex)), ex);

    internal static string Message(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);
}

/// <summary>
/// Schreibsperre einer Bibliothek: eine Datei, die nur ein Prozess zugleich offen halten darf (<see cref="FileShare.None"/>).
/// Das funktioniert lokal und auf Netzlaufwerken (SMB, NFS mit Sperren); stirbt der Prozess, schließt das System die Datei
/// und die Sperre ist frei. Alle Änderungen an Verwaltungsdaten laufen unter dieser Sperre, damit zwei Benutzer nie
/// dieselbe Versionsnummer vergeben oder sich Einträge überschreiben.
/// </summary>
internal sealed class LibraryWriteLock : IDisposable
{
    private readonly FileStream _stream;

    private LibraryWriteLock(FileStream stream) => _stream = stream;

    /// <summary>Nimmt die Sperre; wartet höchstens <paramref name="timeout"/>, dann <see cref="LibraryErrorKind.Busy"/>.</summary>
    public static LibraryWriteLock Acquire(string root, TimeSpan timeout, CancellationToken ct = default)
    {
        var path = System.IO.Path.Combine(root, LibraryStore.MetaFolder, "schreiben.lock");
        var started = Environment.TickCount64;
        int delay = 10;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
                return new LibraryWriteLock(new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.None));
            }
            catch (IOException ex) when (ex is not FileNotFoundException and not DirectoryNotFoundException)
            {
                // Ein anderer schreibt gerade: kurz warten und erneut versuchen
                if (Environment.TickCount64 - started > timeout.TotalMilliseconds)
                    throw new LibraryException(LibraryErrorKind.Busy, LibraryStrings.Library_Error_Busy, ex);
            }
            catch (UnauthorizedAccessException ex)
            {
                throw LibraryStore.Io(path, ex);
            }
            Thread.Sleep(delay);
            delay = Math.Min(delay * 2, 200);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => _stream.Dispose();
}
