// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Settings;

/// <summary>
/// Spezifikation 0.3 §5.3, Entscheidung E2, §7 C1 Abnahme 7: Druckereinträge mit unbekannter Sprache (Text oder Zahl, z. B.
/// aus einer späteren Version) bleiben nach Laden und Speichern unverändert, der Zustand ist nicht „Repaired“, die Anzeige
/// sagt „mit neuerer Plakette eingerichtet“, und gedruckt wird darauf nicht. Eine bekannte, noch nicht gedruckte Sprache
/// meldet <c>setup.printer.language</c>. Die Richtlinie <c>Printers</c> verhält sich genauso.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class PrinterEntryToleranceTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static string Entry(string language) =>
        "{ \"Id\": \"neu\", \"Name\": \"Neu\", \"Kind\": \"Network\", \"Address\": \"127.0.0.1:9100\", \"Dpi\": 300, \"Language\": " + language + ", \"ProfileId\": \"zukunft-4in\" }";

    private static string File(string entry) =>
        "{\n  \"Printers\": [\n    { \"Id\": \"zebra\", \"Name\": \"Zebra\", \"Kind\": \"Network\", \"Address\": \"127.0.0.1:9101\" },\n    " + entry + "\n  ],\n  \"DefaultPrinterId\": \"neu\"\n}";

    [Theory]
    [InlineData("\"Fantasie\"")]
    [InlineData("99")]
    public void Unbekannte_Sprache_bleibt_erhalten(string language)
    {
        var path = _temp.File("einstellungen.json");
        System.IO.File.WriteAllText(path, File(Entry(language)));

        var settings = SettingsStore.Load(path, out var problem, out var state);

        Assert.Null(problem);
        Assert.Equal(SettingsFileState.Loaded, state);
        Assert.Equal(2, settings.Printers.Count);
        var entry = settings.Printers[1];
        Assert.True(entry.FromNewerVersion);
        Assert.False(Enum.IsDefined(entry.Language));
        Assert.Equal("neu", settings.DefaultPrinterId);
        Assert.Equal(DeviceStrings.Device_Language_FromNewerVersion, PrinterLanguages.DisplayName(entry.Language));

        // Speichern und wieder laden: der Eintrag ist unverändert (alle Felder, die Sprache als Text bzw. Zahl)
        SettingsStore.Save(settings, path);
        var saved = JsonNode.Parse(System.IO.File.ReadAllText(path))!["Printers"]!.AsArray()[1]!;
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Entry(language)), saved), saved.ToJsonString());
        var again = SettingsStore.Load(path, out var problem2, out var state2);
        Assert.Null(problem2);
        Assert.Equal(SettingsFileState.Loaded, state2);
        SettingsStore.Save(again, path);
        Assert.True(JsonNode.DeepEquals(saved, JsonNode.Parse(System.IO.File.ReadAllText(path))!["Printers"]!.AsArray()[1]));
    }

    [Theory]
    [InlineData("\"Fantasie\"")]
    [InlineData("99")]
    public void Aenderungen_an_bekannten_Feldern_bleiben_erhalten_die_Sprache_roh(string language)
    {
        var path = _temp.File("einstellungen.json");
        System.IO.File.WriteAllText(path, File(Entry(language).Replace("\"ProfileId\"", "\"Zukunft\": { \"a\": 1 }, \"ProfileId\"", StringComparison.Ordinal)));
        var settings = SettingsStore.Load(path, out _, out _);

        // Umbenennen, andere Auflösung, TLS an – wie auf der Druckerkarte (with kopiert den Rohdaten-Eintrag mit)
        var fingerprint = new string('A', 64);
        var changed = settings.Printers[1] with { Name = "Umbenannt", Dpi = 600, CertificateSha256 = fingerprint };
        SettingsStore.Save(settings with { Printers = [settings.Printers[0], changed] }, path);

        var saved = JsonNode.Parse(System.IO.File.ReadAllText(path))!["Printers"]!.AsArray()[1]!.AsObject();
        Assert.Equal("Umbenannt", (string?)saved["Name"]);
        Assert.Equal(600, (int?)saved["Dpi"]);
        Assert.Equal(fingerprint, (string?)saved["CertificateSha256"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(language), saved["Language"]), saved.ToJsonString());
        Assert.Equal(1, (int?)saved["Zukunft"]!["a"]);
        Assert.Equal("zukunft-4in", (string?)saved["ProfileId"]);

        var again = SettingsStore.Load(path, out var problem, out _);
        Assert.Null(problem);
        Assert.Equal(("Umbenannt", 600, fingerprint), (again.Printers[1].Name, again.Printers[1].Dpi, again.Printers[1].CertificateSha256));
        Assert.True(again.Printers[1].FromNewerVersion);

        // Zurück auf TLS aus: das Feld verschwindet wieder (Standardwert)
        SettingsStore.Save(again with { Printers = [again.Printers[0], again.Printers[1] with { CertificateSha256 = null }] }, path);
        var third = SettingsStore.Load(path, out _, out _);
        Assert.Null(third.Printers[1].CertificateSha256);
        Assert.Equal("Umbenannt", third.Printers[1].Name);
    }

    [Theory]
    [InlineData("\"Fantasie\"")]
    [InlineData("99")]
    public async Task Drucken_auf_unbekannter_Sprache_meldet_klar_und_druckt_nicht(string language)
    {
        var path = _temp.File("einstellungen.json");
        System.IO.File.WriteAllText(path, File(Entry(language).Replace("\"Network\", \"Address\": \"127.0.0.1:9100\"", "\"File\", \"Address\": \"" + _temp.File("aus.zpl").Replace("\\", "\\\\", StringComparison.Ordinal) + "\"", StringComparison.Ordinal)));
        var printer = SettingsStore.Load(path).Printers[1];
        var doc = new LabelDocument();
        doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });

        Assert.Equal(DeviceStrings.Device_Language_FromNewerVersion, PrinterLanguages.Conflict(doc, printer));
        var service = new PrintService(new FixedClock(DateTimeOffset.UnixEpoch), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() };
        var result = await service.PrintAsync(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), printer, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains(DeviceStrings.Device_Language_FromNewerVersion, result.Message, StringComparison.Ordinal);
        Assert.False(System.IO.File.Exists(_temp.File("aus.zpl")));
    }

    [Fact]
    public async Task Bekannte_noch_nicht_gedruckte_Sprache_meldet_setup_printer_language()
    {
        // Seit C4 druckt Plakette Brother QL; „bekannt, noch nicht gedruckt“ über den Test-Haken des Katalogs
        using var notPrinted = Plakette.Core.Printing.Languages.PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl);
        var path = _temp.File("einstellungen.json");
        var file = _temp.File("aus.out").Replace("\\", "\\\\", StringComparison.Ordinal);
        System.IO.File.WriteAllText(path, File("{ \"Id\": \"cab\", \"Name\": \"cab\", \"Kind\": \"File\", \"Address\": \"" + file + "\", \"Language\": 8 }"));

        var settings = SettingsStore.Load(path, out var problem, out var state);
        Assert.Null(problem);
        Assert.Equal(SettingsFileState.Loaded, state);
        var printer = settings.Printers[1];
        Assert.Equal(PrinterLanguage.BrotherQl, printer.Language);
        Assert.False(printer.FromNewerVersion);

        var service = new PrintService(new FixedClock(DateTimeOffset.UnixEpoch), () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() };
        var result = await service.PrintAsync(new PrintJob(new LabelDocument(), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), printer, CancellationToken.None);
        Assert.False(result.Success);
        Assert.Contains("setup.printer.language", result.Message, StringComparison.Ordinal);
        // Gespeichert als Text, wie ihn 0.3 schreibt
        SettingsStore.Save(settings, path);
        Assert.Equal("BrotherQl", (string?)JsonNode.Parse(System.IO.File.ReadAllText(path))!["Printers"]![1]!["Language"]);
    }

    [Theory]
    [InlineData("\"Fantasie\"")]
    [InlineData("99")]
    public void Richtlinie_Printers_genauso(string language)
    {
        var printers = JsonNode.Parse("[" + Entry(language) + "]")!;
        var layers = SettingsLayers.Load([], [new FixedSettingsSource("test", new JsonObject { ["Printers"] = printers })]);

        var effective = layers.ApplyPolicies(new PlaketteSettings());

        var entry = Assert.Single(effective.Printers);
        Assert.True(entry.FromNewerVersion);
        Assert.Equal("Neu", entry.Name);
    }

    [Fact]
    public void Bekannte_Sprachen_wie_bisher()
    {
        var path = _temp.File("einstellungen.json");
        System.IO.File.WriteAllText(path, File(Entry("\"Epl2\"")));
        var settings = SettingsStore.Load(path, out var problem, out _);
        Assert.Null(problem);
        Assert.Equal(PrinterLanguage.Epl2, settings.Printers[1].Language);
        Assert.False(settings.Printers[1].FromNewerVersion);
        // Kein Rohdatenfeld in der Datei, keine neuen Felder
        SettingsStore.Save(settings, path);
        var saved = JsonNode.Parse(System.IO.File.ReadAllText(path))!["Printers"]!.AsArray()[1]!.AsObject();
        Assert.Equal("Epl2", (string?)saved["Language"]);
        Assert.False(saved.ContainsKey("FromNewerVersion"));
        Assert.False(saved.ContainsKey("UnknownEntry"));
    }
    /// <summary>Der Eintrag mit <paramref name="language"/> als Netzwerkdrucker an <paramref name="port"/> auf 127.0.0.1, geladen wie aus der Datei.</summary>
    private PrinterDefinition Loaded(string language, int port)
    {
        var path = _temp.File("einstellungen.json");
        System.IO.File.WriteAllText(path, File(Entry(language).Replace("127.0.0.1:9100", "127.0.0.1:" + port.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparison.Ordinal)));
        return SettingsStore.Load(path).Printers[1];
    }

    /// <summary>Die Meldung für den Eintrag: „mit neuerer Plakette eingerichtet“ bzw. „noch nicht gedruckt“ (<c>setup.printer.language</c>).</summary>
    private static string Expected(string language) =>
        language == "8" ? "setup.printer.language" : DeviceStrings.Device_Language_FromNewerVersion;

    [Theory]
    [InlineData("\"Fantasie\"")]
    [InlineData("99")]
    [InlineData("8")]
    public async Task Fertige_Daten_gehen_nie_an_unbekannte_oder_noch_nicht_gedruckte_Sprache(string language)
    {
        // Seit C4 druckt Plakette Brother QL; „bekannt, noch nicht gedruckt“ über den Test-Haken des Katalogs
        using var notPrinted = Plakette.Core.Printing.Languages.PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl);
        // Spezifikation 0.3 §5.3, §7 C1 Abnahme 7: auch Rohdaten (Formulare, Hotfolder, Druck-API) und Gruppen – nichts kommt an
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var printer = Loaded(language, port);
            var data = System.Text.Encoding.ASCII.GetBytes("^XA^FDHallo^FS^XZ");

            var raw = await Core.Production.RawPrinting.SendAsync(data, 1, printer, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);
            Assert.False(raw.Success);
            Assert.Contains(Expected(language), raw.Message, StringComparison.Ordinal);
            Assert.Equal(Expected(language) == "setup.printer.language" ? string.Format(System.Globalization.CultureInfo.CurrentCulture, PrintStrings.Print_Zpl_SettingNotYetSupported, "setup.printer.language") : Expected(language),
                PrintGate.Blocked(printer));
            await Assert.ThrowsAsync<IOException>(() => PrintGate.DeliverAsync(printer, data, new PrintRoute { CheckStatus = false }, CancellationToken.None));

            // Gruppe mit diesem Mitglied (zuerst) und einem Datei-Drucker: nichts an das gesperrte Mitglied
            var file = new PrinterDefinition("datei", "Datei", PrinterKind.File, _temp.File("gruppe.zpl"));
            var group = new PrinterDefinition("gruppe", "Gruppe", PrinterKind.Group, "") { Members = [printer.Id, file.Id] };
            var route = new PrintRoute { CheckStatus = false, Directory = () => [printer, file, group] };
            var grouped = await PrintGate.SendAsync(group, data, 1, route, CancellationToken.None);
            Assert.False(grouped.Success);
            Assert.Contains(Expected(language), grouped.Message, StringComparison.Ordinal);

            Assert.False(listener.Pending());
        }
        finally
        {
            listener.Stop();
        }
    }

    [Theory]
    [InlineData("\"Fantasie\"")]
    [InlineData("99")]
    [InlineData("8")]
    public async Task Nachdruck_aus_dem_Verlauf_geht_nie_an_unbekannte_Sprache(string language)
    {
        // Seit C4 druckt Plakette Brother QL; „bekannt, noch nicht gedruckt“ über den Test-Haken des Katalogs
        using var notPrinted = Plakette.Core.Printing.Languages.PrinterLanguageCatalog.TreatAsNotPrintedForTests(PrinterLanguage.BrotherQl);
        var previous = Core.Production.ProductionMonitor.Current;
        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var clock = new FixedClock(new DateTimeOffset(2026, 11, 30, 9, 0, 0, TimeSpan.FromHours(1)));
            var monitor = new Core.Production.ProductionMonitor(new Core.Production.ProductionSettings { LogFolder = _temp.File("protokoll"), ReprintReasonRequired = false }, clock, "ICT\anna", "PC1");
            Core.Production.ProductionMonitor.Use(monitor);
            var doc = new LabelDocument();
            doc.Items.Add(new LineItem { Id = "l", X = 1, Y = 1, LengthMm = 10, ThicknessMm = 0.5 });
            var original = new PrinterDefinition("zpl", "ZPL-Datei", PrinterKind.File, _temp.File("erst.zpl"));
            var first = await new PrintService(clock, () => new UnsupportedPlatform()) { CheckStatus = false, Settings = new PlaketteSettings() }
                .PrintAsync(new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), original, CancellationToken.None);
            Assert.True(first.Success, first.Message);
            var entry = Assert.Single(monitor.Log.Read());

            int port = ((System.Net.IPEndPoint)listener.LocalEndpoint).Port;
            var result = await Core.Production.Reprint.RunAsync(monitor, entry, Loaded(language, port), null, () => new UnsupportedPlatform(), CancellationToken.None, checkStatus: false);

            Assert.False(result.Success);
            Assert.Contains(Expected(language), result.Message, StringComparison.Ordinal);
            Assert.False(listener.Pending());
            // Im Druckprotokoll als gescheitert mit der Meldung, wie jede andere Sperre des Druckers beim Nachdruck
            var last = monitor.Log.Read()[^1];
            Assert.Equal(Core.Production.ProductionEventKind.Failed, last.Kind);
            Assert.Equal(entry.Id, last.ReprintOf);
            Assert.Contains(Expected(language), last.Message, StringComparison.Ordinal);
        }
        finally
        {
            listener.Stop();
            Core.Production.ProductionMonitor.Use(previous);
        }
    }
}
