// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using ICSharpCode.SharpZipLib.Zip;
using Plakette.Import.NiceLabel.Reporting;

namespace Plakette.Import.NiceLabel.Container;

/// <summary>Gelesene Einträge eines Containers (ZIP oder entpackter Ordner).</summary>
internal sealed class ContainerContent
{
    /// <summary>Einträge, Name mit „/“ getrennt, Groß-/Kleinschreibung egal.</summary>
    internal Dictionary<string, byte[]> Entries { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Name des Manifests (erster <c>.slnx</c>-Eintrag an der Wurzel).</summary>
    internal string? ManifestName => Entries.Keys
        .Where(k => !k.Contains('/') && (k.EndsWith(".slnx", StringComparison.OrdinalIgnoreCase) || k.EndsWith(".nsln", StringComparison.OrdinalIgnoreCase)))
        .OrderBy(k => k.EndsWith(".nsln", StringComparison.OrdinalIgnoreCase) ? 1 : 0)
        .ThenBy(k => k, StringComparer.Ordinal)
        .FirstOrDefault();

    /// <summary>Einträge eines Ordners (z. B. <c>Formats</c>), sortiert.</summary>
    internal IEnumerable<KeyValuePair<string, byte[]>> Folder(string folder)
        => Entries.Where(kv => kv.Key.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase))
            .OrderBy(kv => kv.Key, StringComparer.Ordinal);
}

/// <summary>Gemeinsame Prüfungen für Eintragsnamen und Größen.</summary>
internal static class EntryRules
{
    /// <summary>Normalisiert einen Eintragsnamen; null bei unzulässigem Pfad (absolut, „..“, Laufwerk, Steuerzeichen).</summary>
    internal static string? Normalize(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return null;
        var n = name.Replace('\\', '/');
        if (n.StartsWith('/') || n.Contains(':') || n.Any(c => c < 0x20)) return null;
        var parts = n.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p == ".." || p == ".")) return null;
        return string.Join('/', parts);
    }

    /// <summary>Liest höchstens <paramref name="limit"/> Byte; mehr = Grenzwertfehler.</summary>
    internal static byte[] ReadLimited(Stream s, long limit, string what, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        long total = 0;
        int n;
        while ((n = s.Read(buf, 0, buf.Length)) > 0)
        {
            ct.ThrowIfCancellationRequested();
            total += n;
            if (total > limit)
                throw new ImportAbortException(ImportFailure.LimitExceeded, $"„{what}“ ist entpackt größer als {limit} Byte.");
            ms.Write(buf, 0, n);
        }
        return ms.ToArray();
    }
}

/// <summary>Liest <c>.nlbl</c>/<c>.nsln</c>: PKZIP mit WinZip-AES-256, über SharpZipLib (MIT).</summary>
internal static class ZipContainerReader
{
    /// <summary>
    /// Liest den Container; <paramref name="password"/> wird erst beim ersten verschlüsselten Eintrag (und nur einmal)
    /// abgefragt, unverschlüsselte Container brauchen keins.
    /// </summary>
    internal static ContainerContent Read(byte[] data, Func<string?> password, ImportLimits limits, ImportReport report, CancellationToken ct)
    {
        string? key = null;
        bool asked = false;
        Preflight(data, limits);
        var content = new ContainerContent();
        long total = 0;
        try
        {
            using var zf = new ZipFile(new MemoryStream(data, writable: false), leaveOpen: false);
            var count = 0;
            foreach (ZipEntry entry in zf)
            {
                ct.ThrowIfCancellationRequested();
                if (++count > limits.MaxEntries)
                    throw new ImportAbortException(ImportFailure.LimitExceeded, $"Container hat mehr als {limits.MaxEntries} Einträge.");
                if (!entry.IsFile) continue;
                // Ohne Passwort nicht raten: ein verschlüsselter Eintrag braucht das Passwort des Benutzers
                if (entry.IsCrypted && !asked)
                {
                    asked = true;
                    key = password();
                    zf.Password = string.IsNullOrEmpty(key) ? null : key;
                }
                if (entry.IsCrypted && string.IsNullOrEmpty(key))
                    throw new ImportAbortException(ImportFailure.ContainerPasswordRequired, "Container ist verschlüsselt; ein Passwort wurde nicht angegeben.");
                var name = EntryRules.Normalize(entry.Name);
                if (name is null)
                {
                    report.Missing(ReportCategory.Sicherheit, "Container-Eintrag", "unzulässiger Pfad (absolut oder mit „..“) ignoriert", Shorten(entry.Name), "source.container.path", Shorten(entry.Name));
                    continue;
                }
                if (entry.Size > limits.MaxEntryBytes)
                    throw new ImportAbortException(ImportFailure.LimitExceeded, $"„{name}“ ist entpackt größer als {limits.MaxEntryBytes} Byte.");
                if (entry.Size > 1024 * 1024 && entry.CompressedSize > 0 && (double)entry.Size / entry.CompressedSize > limits.MaxCompressionRatio)
                    throw new ImportAbortException(ImportFailure.LimitExceeded, $"„{name}“ ist verdächtig stark komprimiert (ZIP-Bombe?).");
                using var s = zf.GetInputStream(entry);
                var remaining = Math.Min(limits.MaxEntryBytes, limits.MaxTotalBytes - total);
                var bytes = EntryRules.ReadLimited(s, remaining, name, ct);
                total += bytes.Length;
                if (bytes.Length > 1024 * 1024 && entry.CompressedSize > 0 && (double)bytes.Length / entry.CompressedSize > limits.MaxCompressionRatio)
                    throw new ImportAbortException(ImportFailure.LimitExceeded, $"„{name}“ ist verdächtig stark komprimiert (ZIP-Bombe?).");
                if (!content.Entries.TryAdd(name, bytes))
                    report.Missing(ReportCategory.Datei, name, "Eintrag doppelt im Container; erster gilt", name, "source.container.duplicate", name);
            }
        }
        catch (ZipException ex) when (ex.Message.Contains("password", StringComparison.OrdinalIgnoreCase))
        {
            // Nur die Prüfung des Passworts beim Öffnen eines Eintrags heißt „Passwort falsch“
            throw new ImportAbortException(ImportFailure.WrongContainerPassword,
                "Container ließ sich nicht entschlüsseln (Passwort falsch).");
        }
        catch (ZipException ex) when (ex.Message.Contains("AES", StringComparison.OrdinalIgnoreCase))
        {
            // Prüfcode der verschlüsselten Daten falsch bzw. Kopf des Eintrags kaputt: das Passwort passte, die Datei ist beschädigt
            throw new ImportAbortException(ImportFailure.Corrupt, "ZIP-Container ist beschädigt (Prüfcode der verschlüsselten Daten stimmt nicht).");
        }
        catch (ZipException)
        {
            throw new ImportAbortException(ImportFailure.Corrupt, "Datei ist kein lesbarer ZIP-Container.");
        }
        catch (ICSharpCode.SharpZipLib.SharpZipBaseException)
        {
            // Entpacken gescheitert (z. B. beschädigte komprimierte Daten)
            throw new ImportAbortException(ImportFailure.Corrupt, "ZIP-Container ist beschädigt.");
        }
        catch (InvalidDataException)
        {
            throw new ImportAbortException(ImportFailure.Corrupt, "ZIP-Container ist beschädigt.");
        }
        catch (EndOfStreamException)
        {
            throw new ImportAbortException(ImportFailure.Corrupt, "ZIP-Container ist abgeschnitten.");
        }
        return content;
    }

    private static string Shorten(string s) => s.Length > 120 ? s[..120] + "…" : s;

    /// <summary>
    /// Prüft das End-of-Central-Directory selbst, bevor die Bibliothek Speicher für Einträge anlegt
    /// (Schutz gegen gefälschte Eintragszahlen).
    /// </summary>
    private static void Preflight(byte[] data, ImportLimits limits)
    {
        if (data.Length < 22 || data[0] != 0x50 || data[1] != 0x4B)
            throw new ImportAbortException(ImportFailure.Corrupt, "Datei ist kein ZIP-Container.");
        var start = Math.Max(0, data.Length - 22 - 65535);
        for (var i = data.Length - 22; i >= start; i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i)) != 0x06054b50) continue;
            long entries = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(i + 10));
            if (i >= 20 && BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i - 20)) == 0x07064b50)
            {
                var z64 = BinaryPrimitives.ReadInt64LittleEndian(data.AsSpan(i - 12));
                if (z64 < 0 || z64 > data.Length - 56)
                    throw new ImportAbortException(ImportFailure.Corrupt, "ZIP64-Verzeichnis zeigt außerhalb der Datei.");
                if (BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan((int)z64)) == 0x06064b50)
                {
                    var e64 = BinaryPrimitives.ReadUInt64LittleEndian(data.AsSpan((int)z64 + 32));
                    entries = e64 > long.MaxValue ? long.MaxValue : (long)e64;
                }
            }
            if (entries > limits.MaxEntries)
                throw new ImportAbortException(ImportFailure.LimitExceeded, $"Container gibt {entries} Einträge an (Grenze {limits.MaxEntries}).");
            return;
        }
        throw new ImportAbortException(ImportFailure.Corrupt, "ZIP-Verzeichnis fehlt (Datei abgeschnitten?).");
    }
}

/// <summary>Liest eine entpackte Lösung (<c>.slnx</c> mit den Ordnern daneben, „Expanded Solution File“).</summary>
internal static class FolderContainerReader
{
    private static readonly string[] Folders = ["Formats", "Forms", "Triggers", "Translations", "Thumbnails"];

    internal static ContainerContent Read(string manifestPath, ImportLimits limits, ImportReport report, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(manifestPath))!;
        var content = new ContainerContent();
        long total = 0;
        var count = 0;

        void Add(string file, string name)
        {
            ct.ThrowIfCancellationRequested();
            if (++count > limits.MaxEntries)
                throw new ImportAbortException(ImportFailure.LimitExceeded, $"Ordner hat mehr als {limits.MaxEntries} Einträge.");
            var info = new FileInfo(file);
            if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                report.Missing(ReportCategory.Sicherheit, name, "Verknüpfung (Reparse-Punkt) wird nicht verfolgt", name, "source.container.link", name);
                return;
            }
            if (info.Length > limits.MaxEntryBytes || total + info.Length > limits.MaxTotalBytes)
                throw new ImportAbortException(ImportFailure.LimitExceeded, $"„{name}“ ist zu groß.");
            using var fs = File.OpenRead(file);
            var bytes = EntryRules.ReadLimited(fs, limits.MaxEntryBytes, name, ct);
            total += bytes.Length;
            content.Entries[name] = bytes;
        }

        Add(manifestPath, Path.GetFileName(manifestPath));
        foreach (var folder in Folders)
        {
            var sub = Path.Combine(dir, folder);
            if (!Directory.Exists(sub)) continue;
            if (new DirectoryInfo(sub).Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                report.Missing(ReportCategory.Sicherheit, folder, "Ordner-Verknüpfung wird nicht verfolgt", folder, "source.container.link", folder);
                continue;
            }
            foreach (var file in Directory.EnumerateFiles(sub, "*", SearchOption.TopDirectoryOnly).Order(StringComparer.Ordinal))
                Add(file, folder + "/" + Path.GetFileName(file));
        }
        return content;
    }
}
