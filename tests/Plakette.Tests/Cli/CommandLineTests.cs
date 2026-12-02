// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Platform;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Cli;

/// <summary>Befehlszeile (Spezifikation §9.1): Hilfe, Version, falsche Aufrufe, Startangaben (drucken/umwandeln: <see cref="LabelCommandTests"/>).</summary>
public sealed class CommandLineTests
{
    /// <summary>
    /// Nie mit der echten Umgebung: Einstellungen in einem leeren Temp-Ordner (kein Standarddrucker), keine
    /// System-Warteschlangen – ein künftiger Test mit „drucken“ ohne Ziel kann so keinen eingerichteten Drucker erreichen.
    /// </summary>
    private static (int Code, string Out, string Err) Run(params string[] args)
    {
        using var temp = new TempFolder();
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new CliContext(output, error)
        {
            SettingsPath = temp.File("einstellungen.json"),
            Platform = () => new UnsupportedPlatform(),
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    [Theory]
    [InlineData("--hilfe")]
    [InlineData("--help")]
    [InlineData("-h")]
    [InlineData("/?")]
    public void Hilfe_auf_Deutsch_mit_Exitcode_0(string word)
    {
        var (code, output, error) = Run(word);

        Assert.Equal(CommandLine.ExitOk, code);
        Assert.Contains("Etiketten gestalten und auf Etikettendruckern drucken", output);
        Assert.Contains(CommandLine.CommandName + " --demo", output);
        Assert.Contains("Exitcodes", output);
        Assert.Equal("", error);
    }

    [Fact]
    public void Version()
    {
        var (code, output, _) = Run("--version");

        Assert.Equal(0, code);
        Assert.StartsWith("Plakette " + AppInfo.Version, output);
        Assert.Contains(".NET " + Environment.Version.ToString(3), output);
    }

    [Theory]
    [InlineData(new[] { "--version", "x" }, "steht allein")]
    [InlineData(new[] { "--demo", "x" }, "steht allein")]
    [InlineData(new[] { "--screenshots" }, "--screenshots <ordner>")]
    [InlineData(new[] { "zaubern" }, "Unbekannter Befehl „zaubern“")]
    public void Falsche_Aufrufe_enden_mit_3_und_Hinweis(string[] args, string expected)
    {
        var (code, output, error) = Run(args);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.Contains(expected, error);
        Assert.Contains("Hilfe: " + CommandLine.CommandName + " --hilfe", error);
    }

    [Fact]
    public void Drucken_ohne_Ziel_erreicht_in_Tests_keinen_echten_Drucker()
    {
        using var temp = new TempFolder();
        var label = temp.File("etikett.plakette");
        Core.Format.LabelFile.Save(new Core.Model.LabelDocument(), label);

        var (code, output, error) = Run("drucken", label);

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Equal("", output);
        Assert.Contains("Es ist kein Drucker eingerichtet", error);
    }

    [Fact]
    public void Befehlsname_unter_macOS()
    {
        Assert.Equal("/Applications/Plakette.app/Contents/MacOS/Plakette", CommandLine.MacCommand(null));
        Assert.Equal("/Users/a/Plakette.app/Contents/MacOS/Plakette", CommandLine.MacCommand("/Users/a/Plakette.app/Contents/MacOS/Plakette"));
    }

    [Fact]
    public void Startangaben()
    {
        Assert.Equal(new StartOptions(AppMode.Normal), StartOptions.Parse([]));
        Assert.Equal(new StartOptions(AppMode.Demo), StartOptions.Parse(["--demo"]));
        Assert.Equal(AppMode.CommandLine, StartOptions.Parse(["--hilfe"]).Mode);
        Assert.Equal(AppMode.CommandLine, StartOptions.Parse(["drucken", "a.plakette"]).Mode);
        Assert.Equal(AppMode.CommandLine, StartOptions.Parse(["print"]).Mode);
        Assert.Equal(AppMode.CommandLine, StartOptions.Parse(["gibt-es-nicht"]).Mode);

        var open = StartOptions.Parse(["versand.plakette"]);
        Assert.Equal(AppMode.Normal, open.Mode);
        Assert.Equal(Path.GetFullPath("versand.plakette"), open.FilePath);

        var shots = StartOptions.Parse(["--screenshots", "bilder", "--theme", "dark"]);
        Assert.Equal((AppMode.Screenshots, Path.GetFullPath("bilder"), "dunkel"), (shots.Mode, shots.ScreenshotFolder, shots.Theme));
        Assert.Equal("beide", StartOptions.Parse(["--screenshots", "bilder"]).Theme);
        Assert.Equal(AppMode.CommandLine, StartOptions.Parse(["--screenshots", "bilder", "--theme", "bunt"]).Mode);
    }

    [Fact]
    public void Vorhandene_Datei_ohne_Endung_wird_geoeffnet()
    {
        using var temp = new TempFolder();
        var path = temp.File("etikett");
        File.WriteAllText(path, "{}");

        var options = StartOptions.Parse([path]);

        Assert.Equal((AppMode.Normal, path), (options.Mode, options.FilePath));
    }
}
