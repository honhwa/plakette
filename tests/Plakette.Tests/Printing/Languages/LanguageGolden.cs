// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System.Text;

namespace Plakette.Tests.Printing.Languages;

/// <summary>
/// Golden Files der Druckersprachen (B17, <c>Printing/Languages/Golden/*.golden</c>): die Bytes lesbar – druckbares ASCII
/// bleibt, „\“ wird „\\“, LF bleibt ein Zeilenumbruch, jedes andere Byte „\xNN“ (CR also „\x0D“, ESC „\x1B“, Grafikdaten).
/// Mit <c>PLAKETTE_GOLDEN_UPDATE=1</c> werden die Dateien neu geschrieben statt verglichen.
/// </summary>
internal static class LanguageGolden
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    /// <summary>Die lesbare Form von <paramref name="bytes"/>.</summary>
    public static string Dump(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length * 2);
        foreach (byte b in bytes)
        {
            if (b == (byte)'\n') sb.Append('\n');
            else if (b == (byte)'\\') sb.Append("\\\\");
            else if (b is >= 0x20 and < 0x7F) sb.Append((char)b);
            else sb.Append("\\x").Append(b.ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
        }
        return sb.ToString();
    }

    /// <summary>
    /// Vergleicht <paramref name="actual"/> mit dem Golden File <paramref name="name"/>; mit <c>PLAKETTE_GOLDEN_UPDATE=1</c>
    /// wird es neu geschrieben – Spezifikation 0.3 §7 C1 Nr. 11: immer nach <c>tests/Plakette.Tests/Printing/Languages/Golden/</c>
    /// (neben dieser Datei), auch aus Tests in Unterordnern (<c>Jscript/</c>, <c>BrotherQl/</c>, <c>Emulation/</c>).
    /// </summary>
    public static void AssertMatches(string name, byte[] actual)
    {
        var text = Dump(actual);
        if (Environment.GetEnvironmentVariable("PLAKETTE_GOLDEN_UPDATE") == "1")
        {
            var folder = SourceFolder();
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name + ".golden"), text, Utf8NoBom);
            return;
        }
        var path = Path.Combine(AppContext.BaseDirectory, "Printing", "Languages", "Golden", name + ".golden");
        Assert.True(File.Exists(path), $"Golden File fehlt: {path} (mit PLAKETTE_GOLDEN_UPDATE=1 erzeugen)");
        Assert.Equal(File.ReadAllText(path, Utf8NoBom).Replace("\r\n", "\n", StringComparison.Ordinal), text);
    }

    /// <summary>
    /// Wie <see cref="AssertMatches"/>, für ein Golden File mit gerastertem Text (<see cref="TestSupport.TextRaster"/>):
    /// bitgenau gegen die Datei nur unter Windows. Auf jedem System gilt außerdem, wenn angegeben: <paramref name="actual"/>
    /// ist genau <paramref name="sameSystem"/> – dieselbe Ausgabe, auf diesem System vom Erzeuger geschrieben (unabhängig von
    /// der Rasterung: der Druckweg, die Befehlszeile usw. ändern nichts an den Bytes). Unter Linux und macOS wird nie eine
    /// Datei geschrieben, auch nicht mit <c>PLAKETTE_GOLDEN_UPDATE=1</c>.
    /// </summary>
    public static void AssertMatchesTextRaster(string name, byte[] actual, Func<byte[]>? sameSystem = null)
    {
        if (sameSystem is not null) Assert.Equal(Dump(sameSystem()), Dump(actual));
        if (TestSupport.TextRaster.IsReferenceSystem) AssertMatches(name, actual);
    }

    /// <summary>
    /// Die Bytes, die ein Prüf-Leser bzw. der Import eines Golden Files mit gerastertem Text zurückliest: unter Windows das
    /// Golden File <paramref name="name"/> selbst (es muss genau <paramref name="sameSystem"/> sein), unter Linux und macOS
    /// <paramref name="sameSystem"/> – die Ausgabe des Erzeugers auf diesem System, passend zu dessen Vorschau
    /// (<see cref="TestSupport.TextRaster"/>).
    /// </summary>
    public static byte[] TextRasterReference(string name, Func<byte[]> sameSystem)
    {
        var current = sameSystem();
        if (!TestSupport.TextRaster.IsReferenceSystem) return current;
        var golden = TestSupport.C7aDocuments.Golden(name);
        // Das Golden File ist genau die Ausgabe des Erzeugers (sonst prüfte der Test ein anderes Etikett)
        Assert.Equal(Dump(golden), Dump(current));
        return golden;
    }

    /// <summary>Der Ordner der Golden Files im Quellbaum: <c>Golden</c> neben dieser Datei, gleich, wer aufruft.</summary>
    internal static string SourceFolder() => Path.Combine(Path.GetDirectoryName(ThisFile())!, "Golden");

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
