// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Settings;
using Plakette.Core.Settings.Policies;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Options;

/// <summary>B18: die neuen Einstellungen – Standardwerte, Bereinigen, Registry-Werte, Funktionsschalter, Pfade, Überwachung.</summary>
public sealed class OptionSettingsTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void Standardwerte_aendern_das_Verhalten_von_0_1_nicht()
    {
        var s = new PlaketteSettings();

        Assert.Equal(ThemePreference.System, s.Theme);
        Assert.Equal(AccentPreference.System, s.Accent);
        Assert.False(s.CheckForUpdates); // Opt-in
        Assert.True(s.ShowStartPage);
        Assert.False(s.SingleInstance);
        Assert.False(s.OpenInNewWindow);
        Assert.True(s.RememberLastStyle);
        Assert.Equal(new TextItem().FontHeightMm, s.NewTextHeightMm);
        Assert.Equal(new LineItem().ThicknessMm, s.NewLineThicknessMm);
        Assert.Equal(new RectangleItem().ThicknessMm, s.NewRectangleThicknessMm);
        Assert.Equal(new EllipseItem().ThicknessMm, s.NewEllipseThicknessMm);
        Assert.Equal(10000, s.PreviewMaxPages);
        Assert.Equal((100, 50, 203), (s.NewLabelWidthMm, s.NewLabelHeightMm, s.NewLabelDpi));
        Assert.Null(s.GridYMm);
        Assert.Null(s.MainWindow);
        Assert.Empty(s.DisabledFeatures);
    }

    [Fact]
    public void Bereinigen_bringt_alle_neuen_Werte_in_ihre_Grenzen()
    {
        var s = SettingsStore.Normalize(new PlaketteSettings
        {
            Theme = (ThemePreference)99,
            NewTextHeightMm = 500,
            NewLineThicknessMm = double.NaN,
            NewRectangleRounding = 42,
            NewLineColor = "rot",
            NewRectangleFillColor = "#00ff00",
            NewLabelDpi = 290,
            NewLabelWidthMm = 1,
            VariablePrefix = "1 ungültig",
            GridYMm = 99,
            GridOffsetXMm = -5,
            PreviewMaxPages = 0,
            ConfirmPrintAbove = -1,
            UpdateFeedUrl = "http://unsicher.example/feed",
            DisabledFeatures = [" Object.RFID ", "object.rfid", ""],
            Links = new Dictionary<string, string> { ["support"] = "https://example.org/hilfe", ["Unbekannt"] = "https://x.example", ["HomePage"] = "ftp://x" },
            MainWindow = new WindowPlacement { Width = 50, Height = 50 },
            Panels = new Dictionary<string, double> { ["designer.left"] = 180.04, [""] = 1, ["x"] = double.PositiveInfinity },
            NewLabelPrinterId = "gibt-es-nicht",
        });

        Assert.Equal(ThemePreference.System, s.Theme);
        Assert.Equal(TextItemBase.MaxFontMm, s.NewTextHeightMm);
        Assert.Equal(0.5, s.NewLineThicknessMm);
        Assert.Equal(RectangleItem.MaxRounding, s.NewRectangleRounding);
        Assert.Equal("", s.NewLineColor);
        Assert.Equal("#00FF00", s.NewRectangleFillColor);
        Assert.Equal(300, s.NewLabelDpi);
        Assert.Equal(LabelSetup.MinWidthMm, s.NewLabelWidthMm);
        Assert.Equal("", s.VariablePrefix);
        Assert.Equal(SettingsStore.MaxGridMm, s.GridYMm);
        Assert.Equal(0, s.GridOffsetXMm);
        Assert.Equal(1, s.PreviewMaxPages);
        Assert.Equal(0, s.ConfirmPrintAbove);
        Assert.Equal("", s.UpdateFeedUrl);
        Assert.Equal(["object.rfid"], s.DisabledFeatures);
        Assert.Equal(new Dictionary<string, string> { ["Support"] = "https://example.org/hilfe" }, s.Links);
        Assert.Null(s.MainWindow);
        Assert.Equal(new Dictionary<string, double> { ["designer.left"] = 180.04 }, s.Panels);
        Assert.Null(s.NewLabelPrinterId);
    }

    [Fact]
    public void Drucker_fuer_neue_Etiketten_bleibt_nur_wenn_es_ihn_gibt()
    {
        var s = SettingsStore.Normalize(new PlaketteSettings
        {
            Printers = [new PrinterDefinition("ab12", "Lager", PrinterKind.File, "C:\\x.zpl")],
            NewLabelPrinterId = "AB12",
        });

        Assert.Equal("ab12", s.NewLabelPrinterId);
    }

    [Fact]
    public void Zuletzt_verwendete_Ordner_ohne_Doppelte_neueste_zuerst()
    {
        var list = SettingsStore.WithRecentFolder(["b", "a"], "a");

        Assert.Equal(["a", "b"], list);
    }

    [Fact]
    public void Unbrauchbarer_neuer_Wert_wird_mit_seiner_Bezeichnung_gemeldet()
    {
        var path = _temp.File("einstellungen.json");
        File.WriteAllText(path, """{ "Theme": 17.5, "Language": "de" }""");

        var settings = SettingsStore.Load(path, out var problem);

        Assert.Equal("de", settings.Language);
        Assert.Equal(ThemePreference.System, settings.Theme);
        Assert.Contains("Darstellung", problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Registry_Werte_werden_nach_dem_Typ_der_Einstellung_umgewandelt()
    {
        var json = RawSettingValues.ToJson(
        [
            new("CheckForUpdates", 0),
            new("ShowGrid", "true"),
            new("GridMm", "2.5"),
            new("Language", "de"),
            new("ConfirmPrintAbove", 500),
            new("DisabledFeatures", "object.rfid; print.store"),
            new("RecentFolders", new[] { "C:\\A", "C:\\B" }),
            new("Links.Support", "https://example.org/s"),
            new("Links.HomePage", "https://example.org/h"),
            new("Printers", """[{"Id":"p1","Name":"Lager","Kind":"Network","Address":"10.0.0.5","Dpi":203}]"""),
            new("Theme", "Dark"),
            new("devices.allowStore", 0),
        ]);
        var layers = SettingsLayers.Load([], [new FixedSettingsSource("HKLM", json)]);

        var s = layers.ApplyPolicies(new PlaketteSettings());

        Assert.False(s.CheckForUpdates);
        Assert.True(s.ShowGrid);
        Assert.Equal(2.5, s.GridMm);
        Assert.Equal("de", s.Language);
        Assert.Equal(500, s.ConfirmPrintAbove);
        Assert.Equal(["object.rfid", "print.store"], s.DisabledFeatures);
        Assert.Equal(["C:\\A", "C:\\B"], s.RecentFolders);
        Assert.Equal("https://example.org/s", s.Links["Support"]);
        Assert.Equal("https://example.org/h", s.Links["HomePage"]);
        Assert.Equal("Lager", Assert.Single(s.Printers).Name);
        Assert.Equal(ThemePreference.Dark, s.Theme);
        Assert.False(s.AllowStoreInPrinter);
        Assert.Empty(layers.Problems);
    }

    [Fact]
    public void Funktionsschalter_kennen_alle_Objekt_Variablen_Funktions_und_Datenbankarten()
    {
        var ids = FeatureSwitches.All.Select(f => f.Id).ToHashSet();

        Assert.Contains("object.text", ids);
        Assert.Contains("object.rfid", ids);
        Assert.Contains("variable.counter", ids);
        Assert.Contains("function.formula", ids);
        Assert.Contains("database.csv", ids);
        Assert.Contains("database.sqlServer", ids);
        Assert.Contains(FeatureSwitches.PrintStore, ids);
        Assert.Equal(ids.Count, FeatureSwitches.All.Count); // keine Doppelten
    }

    [Fact]
    public void Abgeschaltete_Funktionen_eines_Etiketts_werden_gefunden()
    {
        var document = new LabelDocument();
        document.Items.Add(new TextItem());
        document.Items.Add(new GroupItem { Items = [new RfidTagItem()] });
        document.Variables.Add(new CounterVariable { Name = "Zaehler" });
        var settings = new PlaketteSettings { DisabledFeatures = ["object.rfid", "variable.counter", "object.ellipse"] };

        var used = FeatureSwitches.UsedDisabled(document, settings);

        Assert.Equal(["object.rfid", "variable.counter"], used);
        Assert.Empty(FeatureSwitches.UsedDisabled(document, new PlaketteSettings()));
        Assert.False(FeatureSwitches.IsEnabled(settings, "OBJECT.RFID"));
        Assert.True(FeatureSwitches.IsEnabled(settings, "object.text"));
        Assert.Contains("rfid", FeatureSwitches.DisplayName("object.rfid"), StringComparison.Ordinal);
    }

    [Fact]
    public void Zwischenspeicher_liegt_je_System_im_ueblichen_Ordner()
    {
        string? Env(string name) => name switch { "HOME" => "/home/u", "XDG_CACHE_HOME" => "/var/cache/u", _ => null };

        Assert.Equal(Path.Combine("/var/cache/u", "plakette"), AppPaths.ResolveCache(windows: false, macOS: false, Env));
        Assert.Equal(Path.Combine("/home/u", ".cache", "plakette"), AppPaths.ResolveCache(windows: false, macOS: false, n => n == "HOME" ? "/home/u" : null));
        Assert.Equal(Path.Combine("/home/u", "Library", "Caches", "Plakette"), AppPaths.ResolveCache(windows: false, macOS: true, Env));
    }

    [Fact]
    public void Aussen_geaenderte_Datei_wird_uebernommen_eigene_Werte_nicht_doppelt()
    {
        var path = _temp.File("einstellungen.json");
        var file = new SettingsFile(path);
        file.Save(new PlaketteSettings { Language = "de" });

        Assert.Null(file.ReloadChanged()); // eigene Schreibvorgänge ändern nichts

        File.WriteAllText(path, """{ "Language": "fr", "GridMm": 3 }""");
        var result = file.ReloadChanged();

        Assert.NotNull(result);
        Assert.Equal("fr", file.Current.Language);
        Assert.Equal(3, file.Current.GridMm);

        File.WriteAllText(path, "{ kaputt");
        Assert.Null(file.ReloadChanged()); // kaputt: es gilt weiter, was gilt
        Assert.Equal("fr", file.Current.Language);
    }

    [Fact]
    public void Speichern_im_Drucker_verbieten_Einstellung_und_Schalter()
    {
        Assert.True(FeatureSwitches.StoreAllowed(new PlaketteSettings()));
        Assert.False(FeatureSwitches.StoreAllowed(new PlaketteSettings { AllowStoreInPrinter = false }));
        Assert.False(FeatureSwitches.StoreAllowed(new PlaketteSettings { DisabledFeatures = [FeatureSwitches.PrintStore] }));
    }

    [Fact]
    public void Fehlende_verknuepfte_Datei_wird_im_Ordner_der_Optionen_und_neben_dem_Etikett_gesucht()
    {
        var pictures = Directory.CreateDirectory(_temp.File("Bilder")).FullName;
        var labels = Directory.CreateDirectory(_temp.File("Etiketten")).FullName;
        File.WriteAllText(Path.Combine(pictures, "logo.png"), "x");
        File.WriteAllText(Path.Combine(labels, "neben.png"), "x");
        var settings = new PlaketteSettings { PicturesFolder = pictures };
        var label = Path.Combine(labels, "a.plakette");

        Assert.Equal(Path.Combine(pictures, "logo.png"), FolderFallback.Find(Path.Combine(pictures, "logo.png"), settings, FolderKind.Pictures));
        Assert.Equal(Path.Combine(pictures, "logo.png"), FolderFallback.Find(@"Z:\gibt-es-nicht\logo.png", settings, FolderKind.Pictures));
        Assert.Equal(Path.Combine(labels, "neben.png"), FolderFallback.Find("/weg/neben.png", settings, FolderKind.Pictures, label));
        Assert.Equal(Path.Combine(labels, "neben.png"), FolderFallback.Find("neben.png", settings, FolderKind.Pictures, label));
        Assert.Null(FolderFallback.Find("fehlt.png", settings, FolderKind.Pictures, label));
        Assert.Null(FolderFallback.Find("", settings, FolderKind.Pictures));
        Assert.Equal(pictures, FolderFallback.Folder(settings, FolderKind.Pictures));
        Assert.Equal("", FolderFallback.Folder(settings, FolderKind.Database));
    }
}
