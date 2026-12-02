// SPDX-License-Identifier: MIT
using System.Text;
using ICSharpCode.SharpZipLib.Zip;

[assembly: AssemblyFixture(typeof(Plakette.Import.NiceLabel.Tests.SamplesCleanup))]

namespace Plakette.Import.NiceLabel.Tests;

/// <summary>
/// Optionale Original-Etiketten: Ordner und Passwort kommen ausschließlich aus Umgebungsvariablen
/// (<c>PLAKETTE_NLBL_SAMPLES</c> = Ordner mit <c>.nlbl</c>/<c>.nsln</c> bzw. entpackten Lösungen je Unterordner,
/// <c>PLAKETTE_NLBL_PASSWORD_FILE</c> = Datei mit dem Passwort in der ersten nicht leeren Zeile). Fehlt etwas, überspringen
/// sich die Tests. Die Originale und ihr Passwort gehören nie ins Repository.
/// </summary>
internal static class Samples
{
    /// <summary>Umgebungsvariable mit dem Ordner der Original-Etiketten.</summary>
    internal const string FolderVariable = "PLAKETTE_NLBL_SAMPLES";

    /// <summary>Umgebungsvariable mit der Datei, die das Passwort der Container enthält.</summary>
    internal const string PasswordFileVariable = "PLAKETTE_NLBL_PASSWORD_FILE";

    internal static readonly string[] Names = ["Address_Label", "GS1-128", "Label Objects", "Wristband GSRN", "DefaultPrintFormZebraV3_nsln"];

    private static readonly Lock Gate = new();
    private static readonly Dictionary<string, string> Extracted = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, Dictionary<string, byte[]>> Unpacked = new(StringComparer.Ordinal);
    private static string? _extractRoot;

    /// <summary>Ordner der Original-Etiketten; null = nicht gesetzt.</summary>
    internal static string? Root
    {
        get
        {
            var env = Environment.GetEnvironmentVariable(FolderVariable);
            return !string.IsNullOrEmpty(env) && Directory.Exists(env) ? env : null;
        }
    }

    /// <summary>Passwort der Container aus <see cref="PasswordFileVariable"/>; null = nicht gesetzt. Nie ausgeben.</summary>
    internal static string? Password
    {
        get
        {
            var file = Environment.GetEnvironmentVariable(PasswordFileVariable);
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
            return File.ReadLines(file).Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0);
        }
    }

    /// <summary>
    /// Prüft, dass ein Geheimnis in keinem der Texte vorkommt, ohne den Wert je auszugeben: Die Fehlermeldung nennt nur
    /// den Ort (<paramref name="where"/>) und die Nummer des Textes – nie das Geheimnis oder den umgebenden Text, damit
    /// es auch bei einem gefundenen Leck nicht in Testausgabe, TRX-Dateien oder Protokolle gelangt.
    /// </summary>
    internal static void AssertNoSecret(string secret, string where, params string?[] texts)
    {
        for (var i = 0; i < texts.Length; i++)
            Assert.False((texts[i] ?? "").Contains(secret, StringComparison.Ordinal), $"Geheimnis gefunden in {where}, Text {i} (Wert nicht ausgegeben)");
    }

    /// <summary>Liegt das Beispiel vor (entpackt oder als Container mit Passwort)?</summary>
    internal static bool Available(string name)
    {
        if (Root is not { } root) return false;
        if (Directory.Exists(Path.Combine(root, name))) return true;
        return Password is not null && new[] { ".nlbl", ".nsln" }.Any(e => File.Exists(Path.Combine(root, name + e)));
    }

    /// <summary>
    /// Ordner eines entpackten Beispiels: der Unterordner <paramref name="name"/> oder – liegt nur der Container vor – ein
    /// einmal entpackter Ordner im Temp-Ordner, den <see cref="Cleanup"/> am Ende des Testlaufs löscht (es bleiben keine
    /// entschlüsselten Dateien liegen). Überspringt den Test, wenn das Beispiel oder das Passwort fehlt.
    /// </summary>
    internal static string Folder(string name)
    {
        var root = Root;
        if (root is null) Assert.Skip($"Original-Etiketten nicht vorhanden; {FolderVariable} setzen.");
        var folder = Path.Combine(root!, name);
        if (Directory.Exists(folder)) return folder;
        var entries = Entries(name);
        lock (Gate)
        {
            if (Extracted.TryGetValue(name, out var done)) return done;
            _extractRoot ??= Directory.CreateTempSubdirectory("nlbl-beispiel-").FullName;
            var target = Path.Combine(_extractRoot, Extracted.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
            foreach (var (entry, data) in entries)
            {
                var path = Path.GetFullPath(Path.Combine(target, entry));
                if (!path.StartsWith(target + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, data);
            }
            Extracted[name] = target;
            return target;
        }
    }

    /// <summary>
    /// Alle Dateien eines Beispiels als Container-Einträge: aus dem entpackten Unterordner oder direkt aus dem Container
    /// in den Speicher gelesen (ohne Umweg über den Temp-Ordner).
    /// </summary>
    internal static Dictionary<string, byte[]> Entries(string name)
    {
        var root = Root;
        if (root is null) Assert.Skip($"Original-Etiketten nicht vorhanden; {FolderVariable} setzen.");
        var folder = Path.Combine(root!, name);
        if (Directory.Exists(folder))
        {
            var files = new Dictionary<string, byte[]>();
            foreach (var f in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
                files[Path.GetRelativePath(folder, f).Replace('\\', '/')] = File.ReadAllBytes(f);
            return files;
        }
        var container = new[] { ".nlbl", ".nsln" }.Select(e => Path.Combine(root!, name + e)).FirstOrDefault(File.Exists);
        if (container is null) Assert.Skip($"Beispiel „{name}“ liegt nicht in {FolderVariable}.");
        var password = Password;
        if (password is null) Assert.Skip($"Passwort der Container fehlt; {PasswordFileVariable} setzen.");
        lock (Gate)
        {
            if (!Unpacked.TryGetValue(name, out var cached))
            {
                cached = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                using (var zip = new ZipFile(File.OpenRead(container!)) { Password = password })
                {
                    foreach (ZipEntry entry in zip)
                    {
                        if (!entry.IsFile) continue;
                        using var input = zip.GetInputStream(entry);
                        using var buffer = new MemoryStream();
                        input.CopyTo(buffer);
                        cached[entry.Name.Replace('\\', '/')] = buffer.ToArray();
                    }
                }
                Unpacked[name] = cached;
            }
            return new Dictionary<string, byte[]>(cached);
        }
    }

    /// <summary>
    /// Alle Texte der XML-Dokumente eines Beispiels (Inhalt der Elemente ohne Kinder und Werte der Attribute), auf Wunsch
    /// nur der Elemente namens <paramref name="element"/>. So prüfen die Tests Werte gegen die Quelle, ohne Inhalte der
    /// Original-Etiketten fest in den Quelltext zu schreiben.
    /// </summary>
    internal static IReadOnlyList<string> SourceTexts(string name, string? element = null)
    {
        var texts = new List<string>();
        var settings = new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Prohibit, XmlResolver = null };
        foreach (var data in Entries(name).Values)
        {
            // Kodierung (UTF-8, UTF-16) erkennt der XML-Leser selbst; Bilder und andere Einträge sind kein XML
            System.Xml.Linq.XDocument doc;
            try
            {
                using var reader = System.Xml.XmlReader.Create(new MemoryStream(data), settings);
                doc = System.Xml.Linq.XDocument.Load(reader);
            }
            catch (Exception ex) when (ex is System.Xml.XmlException or DecoderFallbackException)
            {
                continue;
            }
            foreach (var e in doc.Descendants())
            {
                if (element is not null && e.Name.LocalName != element) continue;
                if (!e.HasElements) texts.Add(Decoded(e));
                if (element is null) texts.AddRange(e.Attributes().Select(a => a.Value));
            }
        }
        return texts;

        // Texte mit Base64Encoded="True" stehen kodiert in der Datei
        static string Decoded(System.Xml.Linq.XElement e)
        {
            if (!string.Equals((string?)e.Attribute("Base64Encoded"), "true", StringComparison.OrdinalIgnoreCase)) return e.Value;
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(e.Value.Trim())); }
            catch (FormatException) { return e.Value; }
        }
    }

    /// <summary>Löscht die für <see cref="Folder"/> entpackten Ordner (am Ende des Testlaufs, <see cref="SamplesCleanup"/>).</summary>
    internal static void Cleanup()
    {
        lock (Gate)
        {
            if (_extractRoot is { } dir)
            {
                try { Directory.Delete(dir, recursive: true); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            _extractRoot = null;
            Extracted.Clear();
            Unpacked.Clear();
        }
    }
}

/// <summary>Räumt am Ende des Testlaufs die entpackten Original-Etiketten aus dem Temp-Ordner.</summary>
public sealed class SamplesCleanup : IDisposable
{
    /// <inheritdoc/>
    public void Dispose() => Samples.Cleanup();
}

/// <summary>
/// Baut Container im Speicher nach (nur Test). Das Modul selbst schreibt nie .nlbl/.nsln. Die Container sind mit einem
/// eigenen Testpasswort verschlüsselt – nie mit dem Passwort des Herstellers.
/// </summary>
internal static class TestContainers
{
    /// <summary>Passwort der synthetischen Testcontainer (frei gewählt, nicht das des Herstellers).</summary>
    internal const string TestPassword = "Plakette-Testcontainer-Passwort-2026";

    internal static byte[] Zip(IReadOnlyDictionary<string, byte[]> entries, string? password = TestPassword, int level = 6)
    {
        var ms = new MemoryStream();
        using (var zos = new ZipOutputStream(ms) { IsStreamOwner = false })
        {
            zos.SetLevel(level);
            if (password is not null) zos.Password = password;
            foreach (var (name, data) in entries)
            {
                var e = new ZipEntry(name) { DateTime = new DateTime(2026, 1, 1) };
                if (password is not null) e.AESKeySize = 256;
                zos.PutNextEntry(e);
                zos.Write(data, 0, data.Length);
                zos.CloseEntry();
            }
            zos.Finish();
        }
        return ms.ToArray();
    }

    /// <summary>Optionen mit dem Testpasswort, wenn der Test keins gesetzt hat.</summary>
    internal static ImportOptions WithTestPassword(ImportOptions? options = null)
    {
        options ??= new ImportOptions();
        if (options.ZipPassword is null) options.ZipPassword = TestPassword;
        return options;
    }

    internal static byte[] Utf8Bom(string xml) => Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(xml)).ToArray();

    internal static ImportResult ImportZip(IReadOnlyDictionary<string, byte[]> entries, string fileName = "Test.nlbl", ImportOptions? options = null)
        => NiceLabelImporter.Import(new MemoryStream(Zip(entries)), fileName, WithTestPassword(options));

    /// <summary>Kleinste gültige Lösung mit einem Etikett.</summary>
    internal static Dictionary<string, byte[]> Minimal(string formatBody = "", string manifestBody = "")
        => new()
        {
            ["Formats/Test"] = Utf8Bom($"""
                <?xml version="1.0" encoding="utf-8"?>
                <EuroPlus.NiceLabel Type="Format">
                  <Id>11111111-1111-1111-1111-111111111111</Id>
                  <Name>Test</Name>
                  {formatBody}
                </EuroPlus.NiceLabel>
                """),
            ["Test.slnx"] = Utf8Bom($"""
                <?xml version="1.0" encoding="utf-8"?>
                <EuroPlus.NiceLabel>
                  <FileVersion>50</FileVersion>
                  <Id>22222222-2222-2222-2222-222222222222</Id>
                  <Name>Test</Name>
                  <SolutionType>1</SolutionType>
                  {manifestBody}
                </EuroPlus.NiceLabel>
                """),
        };
}
