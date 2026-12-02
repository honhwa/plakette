// SPDX-License-Identifier: MIT
using Plakette.Cli;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Platform;
using Plakette.Core.Settings;
using Plakette.Import.NiceLabel.Mapping;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Import.NiceLabel;

/// <summary>
/// Import von ZebraDesigner-3-/NiceLabel-Dateien als fester Bestandteil der App: Anmeldung wie der ZPL-Import, Laden der
/// optionalen Module unverändert, und die Befehlszeile mit dem Passwort aus <c>--passwort-datei</c>, der Umgebung oder der
/// geschützten Ablage – nie als Klartext-Argument, nie in einer Ausgabe.
/// </summary>
public sealed class NiceLabelCliTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private (int Code, string Out, string Err) Run(IReadOnlyDictionary<string, string>? environment, ISecretSource? secrets, params string[] args)
    {
        var settings = _temp.File("einstellungen.json");
        if (!File.Exists(settings)) SettingsStore.Save(new PlaketteSettings(), settings);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var catalog = NiceLabelTestFiles.Catalog();
        var context = new CliContext(output, error)
        {
            SettingsPath = settings,
            Platform = () => new UnsupportedPlatform(),
            Modules = () => catalog,
            Environment = name => environment is not null && environment.TryGetValue(name, out var value) ? value : null,
            Secrets = () => secrets ?? new MemorySecretStore(),
        };
        var code = CommandLine.Run(args, context);
        return (code, output.ToString(), error.ToString());
    }

    private string PasswordFile(string password)
    {
        var path = _temp.File("passwort.txt");
        File.WriteAllText(path, Environment.NewLine + "  " + password + "  " + Environment.NewLine);
        return path;
    }

    // ------------------------------------------------------------ fest eingebaut

    [Fact]
    public void Eingebautes_Modul_ist_gekennzeichnet_und_wird_nicht_als_optionales_Modul_geladen()
    {
        var dll = Path.Combine(AppContext.BaseDirectory, "Plakette.Import.NiceLabel.dll");
        Assert.True(File.Exists(dll));
        Assert.True(ModuleCatalog.IsBuiltIn(dll));
        Assert.False(ModuleCatalog.IsBuiltIn(Path.Combine(AppContext.BaseDirectory, "Plakette.Import.Sample.dll")));
        Assert.False(ModuleCatalog.IsBuiltIn(_temp.File("fehlt.dll")));

        // Die Lade-Logik für optionale Module bleibt: das Beispielmodul wird geladen, das eingebaute übersprungen
        var catalog = new ModuleCatalog();
        catalog.LoadFrom(AppContext.BaseDirectory);
        Assert.Contains("Plakette.Import.Sample", catalog.Modules);
        Assert.DoesNotContain(catalog.Importers, i => i.Id == PlaketteConversion.ImporterId);
        Assert.Empty(catalog.Problems);
    }

    [Fact]
    public void App_meldet_den_Importer_fest_an_wie_den_ZPL_Import()
    {
        var catalog = NiceLabelTestFiles.Catalog();
        foreach (var extension in new[] { ".nlbl", ".nsln", ".slnz", ".slnx", ".lbl", ".xff" })
            Assert.True(LabelImport.HasImporterFor(catalog, "x" + extension), extension);
        Assert.False(LabelImport.NeedsMissingModule(catalog, "x.nlbl"));
        Assert.Empty(LabelImport.MissingModuleExtensions(catalog));
        // Program.cs: eine Zeile neben dem ZPL-Import
        var program = File.ReadAllText(Path.Combine(RepoRoot(), "src", "Plakette", "Program.cs"));
        Assert.Contains("NiceLabelModule.RegisterBuiltIn(Core.Extensibility.PlaketteModules.Current)", program, StringComparison.Ordinal);
    }

    // ------------------------------------------------------------ Befehlszeile

    [Fact]
    public void Importieren_ohne_Passwort_scheitert_mit_Hinweis_auf_die_Wege()
    {
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var (code, output, error) = Run(null, null, "importieren", file, _temp.File("neu.plakette"));

        Assert.Equal(CommandLine.ExitError, code);
        Assert.Contains("alt.nlbl", error, StringComparison.Ordinal);
        Assert.Contains("--passwort-datei", error, StringComparison.Ordinal);
        Assert.Contains(ImportPasswords.PasswordVariable, error, StringComparison.Ordinal);
        Assert.Contains("Standardpasswort des Herstellers", error, StringComparison.Ordinal);
        Assert.False(File.Exists(_temp.File("neu.plakette")));
        Assert.DoesNotContain(NiceLabelTestFiles.TestPassword, output + error, StringComparison.Ordinal);
    }

    [Fact]
    public void Importieren_mit_Passwortdatei()
    {
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var target = _temp.File("neu.plakette");
        var (code, output, error) = Run(null, null, "importieren", file, target, "--passwort-datei", PasswordFile(NiceLabelTestFiles.TestPassword));

        Assert.True(code == CommandLine.ExitOk, error);
        Assert.Equal(NiceLabelTestFiles.LabelName, LabelFile.Load(target).Labels.Single().Name);
        Assert.DoesNotContain(NiceLabelTestFiles.TestPassword, output + error + File.ReadAllText(target), StringComparison.Ordinal);
    }

    [Fact]
    public void Import_mit_Umgebungsvariable_und_englischer_Option()
    {
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var environment = new Dictionary<string, string> { [ImportPasswords.PasswordVariable] = NiceLabelTestFiles.TestPassword };
        var (code, output, error) = Run(environment, null, "import", file, "--output", _temp.File("a.plakette"), "--json");
        Assert.True(code == CommandLine.ExitOk, error);
        Assert.DoesNotContain(NiceLabelTestFiles.TestPassword, output + error, StringComparison.Ordinal);

        // --password-file geht vor der Umgebungsvariablen
        var fileFirst = Run(new Dictionary<string, string> { [ImportPasswords.PasswordVariable] = "falsch-123" }, null,
            "import", file, _temp.File("b.plakette"), "--password-file", PasswordFile(NiceLabelTestFiles.TestPassword));
        Assert.True(fileFirst.Code == CommandLine.ExitOk, fileFirst.Err);

        // Datei per Umgebung (PLAKETTE_NLBL_PASSWORD_FILE)
        var viaFile = Run(new Dictionary<string, string> { [ImportPasswords.PasswordFileVariable] = PasswordFile(NiceLabelTestFiles.TestPassword) }, null,
            "import", file, _temp.File("c.plakette"));
        Assert.True(viaFile.Code == CommandLine.ExitOk, viaFile.Err);
    }

    [Fact]
    public void Umgebungsvariable_wird_wie_die_Passwortdatei_von_Leerraum_befreit()
    {
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        // Leerzeichen am Ende (z. B. „set …=wert “ in cmd) bzw. CR aus einer Datei mit CRLF
        foreach (var (padded, index) in new[] { NiceLabelTestFiles.TestPassword + " ", " " + NiceLabelTestFiles.TestPassword + "\r" }.Select((p, i) => (p, i)))
        {
            var result = Run(new Dictionary<string, string> { [ImportPasswords.PasswordVariable] = padded }, null,
                "importieren", file, _temp.File($"leer{index}.plakette"));
            Assert.True(result.Code == CommandLine.ExitOk, result.Err);
        }

        // Nur Leerraum gilt als nicht gesetzt: das gemerkte Passwort gilt
        var blank = Run(new Dictionary<string, string> { [ImportPasswords.PasswordVariable] = "   " }, NiceLabelTestFiles.SecretsWithPassword(),
            "importieren", file, _temp.File("gemerkt.plakette"));
        Assert.True(blank.Code == CommandLine.ExitOk, blank.Err);

        // PLAKETTE_NLBL_PASSWORD_FILE geht vor PLAKETTE_NLBL_PASSWORD
        var order = Run(new Dictionary<string, string>
        {
            [ImportPasswords.PasswordFileVariable] = PasswordFile(NiceLabelTestFiles.TestPassword),
            [ImportPasswords.PasswordVariable] = "falsch-123",
        }, null, "importieren", file, _temp.File("reihenfolge.plakette"));
        Assert.True(order.Code == CommandLine.ExitOk, order.Err);
    }

    [Fact]
    public void Gemerktes_Passwort_gilt_und_falsches_wird_klar_gemeldet()
    {
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var remembered = Run(null, NiceLabelTestFiles.SecretsWithPassword(), "importieren", file, _temp.File("a.plakette"));
        Assert.True(remembered.Code == CommandLine.ExitOk, remembered.Err);

        var wrong = Run(null, NiceLabelTestFiles.SecretsWithPassword("ganz-falsch-42"), "importieren", file, _temp.File("b.plakette"), "--json");
        Assert.Equal(CommandLine.ExitError, wrong.Code);
        Assert.Contains("PasswordWrong", wrong.Out, StringComparison.Ordinal);
        Assert.DoesNotContain("ganz-falsch-42", wrong.Out + wrong.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void Etikettenpasswort_fehlend_und_falsch_haben_eigene_Meldungen()
    {
        var missing = ImportPasswords.Message("alt.lbl", ImportProblem.PasswordRequired, NiceLabelLabelImporter.LabelPasswordKey, "x");
        var wrong = ImportPasswords.Message("alt.lbl", ImportProblem.PasswordWrong, NiceLabelLabelImporter.LabelPasswordKey, "x");
        Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, Plakette.Core.Resources.ImportPasswordStrings.ImportPassword_Cli_LabelMissing, "alt.lbl"), missing);
        Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, Plakette.Core.Resources.ImportPasswordStrings.ImportPassword_Cli_LabelWrong, "alt.lbl"), wrong);
        Assert.NotEqual(missing, wrong);
        Assert.Equal("x", ImportPasswords.Message("alt.lbl", ImportProblem.None, NiceLabelLabelImporter.LabelPasswordKey, "x"));
    }

    [Fact]
    public void Passwortdatei_fehlt_oder_ist_leer()
    {
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var missing = Run(null, null, "importieren", file, "--passwort-datei", _temp.File("gibt-es-nicht.txt"));
        Assert.Equal(CommandLine.ExitError, missing.Code);
        Assert.Contains("--passwort-datei", missing.Err, StringComparison.Ordinal);
        // Der angegebene Wert erscheint nie (er könnte versehentlich das Passwort selbst sein)
        Assert.DoesNotContain("gibt-es-nicht.txt", missing.Err, StringComparison.Ordinal);

        var empty = _temp.File("leer.txt");
        File.WriteAllText(empty, "   \n\n");
        var blank = Run(null, null, "importieren", file, "--passwort-datei", empty);
        Assert.Equal(CommandLine.ExitError, blank.Code);
        Assert.Contains("leer.txt", blank.Err, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("importieren")]
    [InlineData("exportieren")]
    [InlineData("vergleichen")]
    public void Passwort_statt_Datei_angegeben_erscheint_nicht_in_der_Ausgabe(string command)
    {
        const string mistaken = "Dummy-Geheim-4711";
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        string[] args = command switch
        {
            "importieren" => ["importieren", file, _temp.File("a.plakette"), "--passwort-datei", mistaken],
            "exportieren" => ["exportieren", file, _temp.File("a.pdf"), "--passwort-datei", mistaken],
            _ => ["vergleichen", file, file, "--passwort-datei", mistaken],
        };
        foreach (var json in new[] { false, true })
        {
            var (code, output, error) = Run(null, null, json ? [.. args, "--json"] : args);
            Assert.NotEqual(CommandLine.ExitOk, code);
            Assert.DoesNotContain(mistaken, output + error, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Ungueltige_Passwortdatei_in_der_Umgebung_stoert_andere_Importe_nicht()
    {
        var zpl = _temp.File("t.zpl");
        File.WriteAllText(zpl, "^XA^FO20,20^A0N,30,30^FDTest^FS^XZ");
        var environment = new Dictionary<string, string> { [ImportPasswords.PasswordFileVariable] = Path.Combine(_temp.File("veraltet"), "fehlt.txt") };

        var import = Run(environment, null, "importieren", zpl, _temp.File("t.plakette"));
        Assert.True(import.Code == CommandLine.ExitOk, import.Err);
        var export = Run(environment, null, "exportieren", zpl, _temp.File("t.png"));
        Assert.True(export.Code == CommandLine.ExitOk, export.Err);

        // Dateien aus ZebraDesigner 3/NiceLabel, die kein Passwort brauchen: unverschlüsselter Container, entpackte Lösung,
        // Formular (.xff) – auch als Stapel-Umwandlung eines ganzen Ordners
        var plain = Directory.CreateDirectory(_temp.File("ohne")).FullName;
        NiceLabelTestFiles.Container(Path.Combine(plain, "offen.nlbl"), password: null);
        var solution = Directory.CreateDirectory(Path.Combine(plain, "loesung")).FullName;
        foreach (var (name, data) in NiceLabelTestFiles.Entries())
        {
            var path = Path.Combine(solution, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, data);
        }
        File.WriteAllText(Path.Combine(plain, "maske.xff"), """
            <?xml version="1.0" encoding="utf-8"?>
            <Form><General><FileVersion>6</FileVersion><Locked>False</Locked></General><Objects/></Form>
            """);
        foreach (var source in new[] { Path.Combine(plain, "offen.nlbl"), Path.Combine(solution, "Versand.slnx"), Path.Combine(plain, "maske.xff") })
        {
            var result = Run(environment, null, "importieren", source, _temp.File(Path.GetFileNameWithoutExtension(source) + ".plakette"));
            Assert.True(result.Code == CommandLine.ExitOk, Path.GetFileName(source) + ": " + result.Err);
        }
        var batch = Run(environment, null, "umwandeln", "--stapel", "--rekursiv", plain, _temp.File("stapel"));
        Assert.True(batch.Code == CommandLine.ExitOk, batch.Out + batch.Err);

        // Nur der Import, der das Passwort braucht, scheitert – mit klarer Meldung und ohne den Pfad
        var nlbl = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var failed = Run(environment, null, "importieren", nlbl, _temp.File("alt.plakette"));
        Assert.Equal(CommandLine.ExitError, failed.Code);
        Assert.Contains(ImportPasswords.PasswordFileVariable, failed.Err, StringComparison.Ordinal);
        Assert.DoesNotContain("fehlt.txt", failed.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void Vergleichen_nimmt_die_Passwortdatei_und_nennt_alle_Wege()
    {
        var a = NiceLabelTestFiles.Container(_temp.File("a.nlbl"));
        var b = NiceLabelTestFiles.Container(_temp.File("b.nlbl"));
        var without = Run(null, null, "vergleichen", a, b);
        Assert.Equal(CommandLine.ExitError, without.Code);
        Assert.Contains("--passwort-datei", without.Err, StringComparison.Ordinal);
        Assert.Contains(ImportPasswords.PasswordFileVariable, without.Err, StringComparison.Ordinal);
        Assert.Contains(ImportPasswords.PasswordVariable, without.Err, StringComparison.Ordinal);

        // Beide Dateien gelesen und verglichen (gleich oder mit Unterschieden, z. B. Kennungen des Imports) – kein Fehler
        var with = Run(null, null, "compare", a, b, "--password-file", PasswordFile(NiceLabelTestFiles.TestPassword));
        Assert.True(with.Code is CommandLine.ExitOk or CommandLine.ExitFound, with.Err);
        Assert.DoesNotContain(NiceLabelTestFiles.TestPassword, with.Out + with.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void Stapel_Umwandlung_mit_Passwortdatei_und_ohne()
    {
        var input = Directory.CreateDirectory(_temp.File("ein")).FullName;
        Directory.CreateDirectory(Path.Combine(input, "unter"));
        NiceLabelTestFiles.Container(Path.Combine(input, "a.nlbl"));
        NiceLabelTestFiles.Container(Path.Combine(input, "unter", "b.nlbl"));
        NiceLabelTestFiles.Container(Path.Combine(input, "offen.nlbl"), password: null);
        File.WriteAllBytes(Path.Combine(input, "kaputt.nlbl"), [1, 2, 3]);

        // Ohne Passwort: die unverschlüsselte Datei geht, die übrigen nennen die Wege, das Passwort anzugeben
        var without = Run(null, null, "umwandeln", "--stapel", "--rekursiv", input, _temp.File("aus1"));
        Assert.Equal(CommandLine.ExitPartial, without.Code);
        Assert.True(File.Exists(Path.Combine(_temp.File("aus1"), "offen.plakette")));
        Assert.Contains("--passwort-datei", without.Err, StringComparison.Ordinal);

        var with = Run(null, null, "convert", "--batch", "--recursive", input, _temp.File("aus2"), "--password-file", PasswordFile(NiceLabelTestFiles.TestPassword));
        Assert.Equal(CommandLine.ExitPartial, with.Code);
        Assert.Equal(NiceLabelTestFiles.LabelName, LabelFile.Load(Path.Combine(_temp.File("aus2"), "a.plakette")).Labels.Single().Name);
        Assert.True(File.Exists(Path.Combine(_temp.File("aus2"), "unter", "b.plakette")));
        Assert.DoesNotContain(NiceLabelTestFiles.TestPassword, with.Out + with.Err, StringComparison.Ordinal);
    }

    [Fact]
    public void Exportieren_liest_den_Container_mit_Passwortdatei()
    {
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var pdf = _temp.File("alt.pdf");
        var without = Run(null, null, "exportieren", file, pdf);
        Assert.Equal(CommandLine.ExitError, without.Code);
        Assert.Contains("--passwort-datei", without.Err, StringComparison.Ordinal);

        var (code, _, error) = Run(null, null, "exportieren", file, pdf, "--passwort-datei", PasswordFile(NiceLabelTestFiles.TestPassword));
        Assert.True(code == CommandLine.ExitOk, error);
        Assert.StartsWith("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(pdf), 0, 4), StringComparison.Ordinal);
    }

    [Fact]
    public void Kein_Passwort_als_Klartext_Argument()
    {
        var file = NiceLabelTestFiles.Container(_temp.File("alt.nlbl"));
        var (code, _, _) = Run(null, null, "importieren", file, "--passwort", NiceLabelTestFiles.TestPassword);
        Assert.NotEqual(CommandLine.ExitOk, code);
        Assert.False(File.Exists(_temp.File("alt.plakette")));
    }

    private static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "Plakette.sln"))) return dir.FullName;
        throw new InvalidOperationException("Repository nicht gefunden");
    }
}
