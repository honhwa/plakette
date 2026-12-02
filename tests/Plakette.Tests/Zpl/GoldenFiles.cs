// SPDX-License-Identifier: MIT
using System.Runtime.CompilerServices;
using System.Text;

namespace Plakette.Tests.Zpl;

/// <summary>
/// Vergleich mit Golden Files (<c>Zpl/Golden/*.zpl</c>, UTF-8 ohne BOM, Zeilenende LF). Mit der Umgebungsvariablen
/// <c>PLAKETTE_GOLDEN_UPDATE=1</c> werden die Dateien im Quellordner neu geschrieben statt verglichen – danach jede
/// Änderung im Diff prüfen.
/// </summary>
internal static class GoldenFiles
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    public static void AssertMatches(string name, string actual, [CallerFilePath] string sourceFile = "")
    {
        Assert.DoesNotContain('\r', actual);
        if (Environment.GetEnvironmentVariable("PLAKETTE_GOLDEN_UPDATE") == "1")
        {
            var folder = Path.Combine(Path.GetDirectoryName(sourceFile)!, "Golden");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name + ".zpl"), actual, Utf8NoBom);
            return;
        }
        var path = Path.Combine(AppContext.BaseDirectory, "Zpl", "Golden", name + ".zpl");
        Assert.True(File.Exists(path), $"Golden File fehlt: {path} (mit PLAKETTE_GOLDEN_UPDATE=1 erzeugen)");
        var bytes = File.ReadAllBytes(path);
        Assert.False(bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, "Golden File mit BOM");
        Assert.Equal(Encoding.UTF8.GetString(bytes), actual);
    }
}
