// SPDX-License-Identifier: MIT
using Plakette.Platform.Linux;
using Plakette.Services.Options;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Security;

/// <summary>SEC-027: Programme zuerst in den Ordnern des Systems, relative Einträge im PATH zählen nicht.</summary>
public sealed class ToolSearchTests
{
    private static readonly string Absolute = Path.Combine(Path.GetTempPath(), "werkzeuge");

    private static string PathVariable => string.Join(Path.PathSeparator, ".", "bin", Absolute);

    [Fact]
    public void Geheimnis_Werkzeug_feste_Ordner_zuerst_ohne_relative_Eintraege()
    {
        var folders = SecretStores.ToolFolders(PathVariable);
        Assert.Equal(["/usr/bin", "/bin", Absolute, "/usr/local/bin"], folders);
    }

    [NotWindowsFact]
    public void Programme_der_Linux_Anbindung_feste_Ordner_zuerst_ohne_relative_Eintraege()
    {
        var folders = ProcessCommandRunner.SearchFolders(PathVariable);
        Assert.Equal(["/usr/bin", "/bin", "/usr/sbin", "/sbin"], folders.Take(4));
        Assert.Equal(Absolute, folders[4]);
        Assert.DoesNotContain(".", folders);
        Assert.DoesNotContain("bin", folders);
    }

    [WindowsFact]
    public void Unter_Windows_nur_absolute_Eintraege_aus_PATH()
    {
        Assert.Equal([Absolute], ProcessCommandRunner.SearchFolders(PathVariable));
    }
}
