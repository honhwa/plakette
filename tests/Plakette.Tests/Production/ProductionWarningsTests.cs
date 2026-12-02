// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Production;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Production;

/// <summary>
/// Spezifikation 0.3 §4.4, §7 C1 Abnahme 9: Warnungen zum Druck kommen als optionales Feld <c>warnings</c> ins Druckprotokoll;
/// ohne Warnungen wird es nicht geschrieben, und der Lesecode von Plakette 0.2 liest Einträge mit dem Feld (die Hash-Kette
/// bleibt gültig).
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class ProductionWarningsTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly ProductionMonitor? _previous = ProductionMonitor.Current;

    public void Dispose()
    {
        ProductionMonitor.Use(_previous);
        _temp.Dispose();
    }

    /// <summary>Der Eintrag im Stand von Plakette 0.2 (ohne <c>Warnings</c>) – so liest ihn 0.2.</summary>
    private sealed record EventV02
    {
        public long Sequence { get; init; }
        public string Id { get; init; } = "";
        public DateTimeOffset Time { get; init; }
        public ProductionEventKind Kind { get; init; }
        public ProductionSource Source { get; init; }
        public string User { get; init; } = "";
        public string? Printer { get; init; }
        public int Labels { get; init; }
        public bool Success { get; init; }
        public string? Message { get; init; }
    }

    [Fact]
    public void Warnungen_im_Protokoll_lesbar_fuer_0_2_und_Kette_gueltig()
    {
        var log = new ProductionLog(_temp.File("protokoll"));
        var time = new DateTimeOffset(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
        log.Append(new ProductionEvent { Id = ProductionLog.NewId(), Time = time, Kind = ProductionEventKind.Printed, User = "anna", Printer = "Lager", Labels = 1, Success = true });
        log.Append(new ProductionEvent
        {
            Id = ProductionLog.NewId(), Time = time, Kind = ProductionEventKind.Printed, User = "anna", Printer = "Emulation", Labels = 2, Success = true,
            Warnings = ["print.profileOmitted: „setup.speedIps“ wird von diesem Drucker nicht ausgewertet."],
        });

        var verification = log.Verify();
        Assert.True(verification.Valid, verification.Problem);
        Assert.Equal(2, verification.Entries);

        var lines = log.Files().SelectMany(File.ReadAllLines).Where(l => l.Length > 0).ToList();
        var entries = lines.Select(l => JsonNode.Parse(l)!["entry"]!).ToList();
        Assert.Null(entries[0]["warnings"]);
        Assert.Equal("print.profileOmitted", ((string?)entries[1]["warnings"]![0])![..20]);
        // Lesecode aus 0.2: unbekannte Felder werden übergangen
        var old = entries.Select(e => e.Deserialize<EventV02>(ProductionLog.JsonOptions)!).ToList();
        Assert.Equal(["Lager", "Emulation"], old.Select(e => e.Printer));
        Assert.Equal(2, old[1].Labels);
        // und der Lesecode aus 0.3
        Assert.Single(log.Read()[1].Warnings!);
        Assert.Null(log.Read()[0].Warnings);
    }

    [Fact]
    public async Task Druckdienst_schreibt_die_Profilwarnungen_ins_Protokoll()
    {
        var monitor = new ProductionMonitor(new ProductionSettings { LogFolder = _temp.File("protokoll") }, new Clock(), "anna", "PC1");
        ProductionMonitor.Use(monitor);
        var emulation = new PrinterProfile("zpl-emu-test", PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, ["setup.speedIps"]));
        using var _ = PrinterProfiles.UseForTests(emulation);
        var doc = new LabelDocument { Setup = { SpeedIps = 4 } };
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });
        var printer = new PrinterDefinition("f", "Datei", PrinterKind.File, _temp.File("aus.zpl")) { ProfileId = "zpl-emu-test" };
        var service = new PrintService(new Clock(), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new Core.Settings.PlaketteSettings() };

        var result = await service.PrintAsync(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), printer, CancellationToken.None);

        Assert.True(result.Success, result.Message);
        Assert.Equal([ProfileWarnings.OmittedCode, ProfileWarnings.UncheckedCode], result.Warnings.Select(w => w.Code));
        var entry = Assert.Single(monitor.Log.Read());
        Assert.Equal(2, entry.Warnings!.Count);
        Assert.StartsWith(ProfileWarnings.OmittedCode + ": ", entry.Warnings[0], StringComparison.Ordinal);
        Assert.True(monitor.Log.Verify().Valid);
    }

    [Fact]
    public void Befehlszeile_drucken_meldet_die_Profilwarnungen_auf_stderr()
    {
        ProductionMonitor.Use(null);
        var emulation = new PrinterProfile("zpl-emu-cli", PrinterLanguage.Zpl, [203], 104, 991, 9_999, [], new ProfileNotes(null, ["setup.speedIps"]));
        using var _ = PrinterProfiles.UseForTests(emulation);
        var doc = new LabelDocument { Setup = { SpeedIps = 4 } };
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });
        var label = _temp.File("etikett.plakette");
        Core.Format.LabelFile.Save(doc, label);
        var settings = _temp.File("einstellungen.json");
        Core.Settings.SettingsStore.Save(new Core.Settings.PlaketteSettings
        {
            Printers = [new PrinterDefinition("emu", "Emulation", PrinterKind.File, _temp.File("aus.zpl")) { ProfileId = "zpl-emu-cli" }],
            DefaultPrinterId = "emu",
        }, settings);
        using var output = new StringWriter();
        using var error = new StringWriter();
        var context = new Plakette.Cli.CliContext(output, error)
        {
            SettingsPath = settings,
            Clock = new Clock(),
            Input = new StringReader(""),
            Layers = Core.Settings.Policies.SettingsLayers.Empty,
            DesktopFolder = _temp.Path,
            Platform = () => new UnsupportedPlatform(),
        };

        int code = Plakette.Cli.CommandLine.Run(["drucken", label, "--drucker", "Emulation", "--ohne-status"], context);

        Assert.True(code == Plakette.Cli.CommandLine.ExitOk, error.ToString());
        Assert.True(File.Exists(_temp.File("aus.zpl")));
        Assert.Contains(ProfileWarnings.OmittedCode, error.ToString(), StringComparison.Ordinal);
        Assert.Contains(ProfileWarnings.UncheckedCode, error.ToString(), StringComparison.Ordinal);
        Assert.Contains("setup.speedIps", error.ToString(), StringComparison.Ordinal);
    }

    private sealed class Clock : IClock
    {
        public DateTimeOffset Now => new(2026, 11, 28, 12, 0, 0, TimeSpan.FromHours(1));
    }
}
