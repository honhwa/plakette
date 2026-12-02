// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Library;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Library;

/// <summary>B14: Kennwortschutz (IC-443), Entwickler-Konsole (UI-933), Verknüpfung zum Drucken (UI-108), Eigenschaftsvergleich, Betriebsarten.</summary>
public sealed class LibraryHelpersTests : IDisposable
{
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private static LabelDocument Doc()
    {
        var document = new LabelDocument { Setup = { WidthMm = 60, HeightMm = 30 } };
        document.Items.Add(new TextItem { Name = "Titel", Content = "Hallo", X = 2, Y = 2 });
        return document;
    }

    // ================= Kennwortschutz =================

    [Fact]
    public void Kennwortschutz_speichert_nie_das_Kennwort_und_prueft_es()
    {
        var document = Doc();
        Assert.True(DocumentProtector.Verify(document, "egal"));
        DocumentProtector.Protect(document, "Geheim-1");

        Assert.True(DocumentProtector.IsProtected(document));
        Assert.True(DocumentProtector.Verify(document, "Geheim-1"));
        Assert.False(DocumentProtector.Verify(document, "geheim-1"));
        Assert.False(DocumentProtector.Verify(document, null));
        var json = LabelFile.Serialize(document);
        Assert.DoesNotContain("Geheim-1", json);
        Assert.Contains("\"protection\"", json);

        var loaded = LabelFile.Deserialize(json);
        Assert.True(DocumentProtector.Verify(loaded, "Geheim-1"));
        DocumentProtector.Unprotect(loaded);
        Assert.DoesNotContain("protection", LabelFile.Serialize(loaded));
        Assert.Throws<ArgumentException>(() => DocumentProtector.Protect(loaded, ""));
    }

    [Fact]
    public void Manipulierter_Schutz_laesst_sich_nicht_entsperren()
    {
        var document = Doc();
        DocumentProtector.Protect(document, "x");
        document.Protection!.Iterations = 5;
        Assert.False(DocumentProtector.Verify(document, "x"));
        document.Protection.Iterations = DocumentProtector.DefaultIterations;
        document.Protection.Hash = "kein base64!";
        Assert.False(DocumentProtector.Verify(document, "x"));
        document.Protection.Method = "rot13";
        Assert.False(DocumentProtector.Verify(document, "x"));
    }

    // ================= Konsole =================

    [Fact]
    public void Konsole_fuegt_Text_Barcode_und_Variable_ein_setzt_Inhalte_und_entfernt()
    {
        var document = new LabelDocument();
        Assert.False(DocumentConsole.Execute(document, "help").Changed);
        Assert.True(DocumentConsole.Execute(document, "add text Hallo Welt").Changed);
        Assert.True(DocumentConsole.Execute(document, "neu barcode 4711").Changed);
        Assert.True(DocumentConsole.Execute(document, "add variable Kunde Muster GmbH").Changed);

        var text = Assert.IsType<TextItem>(document.Items[0]);
        Assert.Equal("Hallo Welt", text.Content);
        Assert.IsType<BarcodeItem>(document.Items[1]);
        var prompt = Assert.IsType<PromptVariable>(Assert.Single(document.Variables));
        Assert.Equal("Kunde", prompt.Name);
        Assert.Equal("Muster GmbH", prompt.DefaultValue);

        Assert.True(DocumentConsole.Execute(document, $"set {text.Id} {{Kunde}}").Changed);
        Assert.Equal("{Kunde}", text.Content);
        Assert.Contains(text.Name, DocumentConsole.Execute(document, "list").Output);
        Assert.True(DocumentConsole.Execute(document, "entfernen " + document.Items[1].Id).Changed);
        Assert.Single(document.Items);
        Assert.True(DocumentConsole.Execute(document, "remove Kunde").Changed);
        Assert.Empty(document.Variables);

        Assert.True(DocumentConsole.Execute(document, "add variable 1x").Error);
        Assert.True(DocumentConsole.Execute(document, "unsinn").Error);
        Assert.True(DocumentConsole.Execute(document, "set fehlt x").Error);
        Assert.True(DocumentConsole.Execute(document, "add text").Error);
    }

    // ================= Verknüpfung zum Drucken =================

    [Fact]
    public void Verknuepfung_oeffnet_das_Etikett_auf_der_Seite_Drucken()
    {
        var desktop = PrintShortcut.DesktopEntryContent("/opt/plakette/plakette", "/home/a/Etiketten/50% $Preis \"neu\".plakette");
        Assert.Contains("[Desktop Entry]", desktop);
        Assert.Contains("Exec=\"/opt/plakette/plakette\" \"/home/a/Etiketten/50%% \\$Preis \\\"neu\\\".plakette\" --page print", desktop);
        Assert.Contains("Terminal=false", desktop);

        var mac = PrintShortcut.MacCommandContent("/Applications/Plakette.app/Contents/MacOS/Plakette", "/Users/a/it's.plakette");
        Assert.StartsWith("#!/bin/sh\n", mac);
        Assert.Contains("'/Users/a/it'\\''s.plakette' --page print", mac);

        Assert.Equal("\"C:\\L\\a.plakette\" --page print", PrintShortcut.WindowsArguments("C:\\L\\a.plakette"));
        Assert.EndsWith(".desktop", PrintShortcut.FileName("/x/Versand.plakette", ShortcutKind.DesktopEntry));
        Assert.Contains("Versand", PrintShortcut.FileName("/x/Versand.plakette", ShortcutKind.WindowsLink));
        Assert.DoesNotContain("/", PrintShortcut.FileName("a.plakette", ShortcutKind.MacCommand));
    }

    [WindowsFact]
    public void Windows_Verknuepfung_wird_als_lnk_mit_Argumenten_angelegt()
    {
        var label = _temp.File("Versand.plakette");
        LabelFile.Save(Doc(), label);
        var path = Plakette.Cli.Batch.ShortcutWriter.Create(label, _temp.Path, @"C:\Programme\Plakette\Plakette.exe", ShortcutKind.WindowsLink);

        Assert.EndsWith(".lnk", path);
        var bytes = File.ReadAllBytes(path);
        Assert.Equal(0x4C, bytes[0]);
        // Die Shell speichert Argumente und Pfade als UTF-16
        Assert.True(Contains(bytes, Encoding.Unicode.GetBytes("--page print")));
        Assert.True(Contains(bytes, Encoding.Unicode.GetBytes("Versand.plakette")));
    }

    private static bool Contains(byte[] data, byte[] part) => data.AsSpan().IndexOf(part) >= 0;

    [NotWindowsFact]
    public void Linux_und_macOS_Verknuepfung_ist_ausfuehrbar()
    {
        var label = _temp.File("Versand.plakette");
        LabelFile.Save(Doc(), label);
        var path = Plakette.Cli.Batch.ShortcutWriter.Create(label, _temp.Path, "/usr/bin/plakette", PrintShortcut.ForThisSystem);
        Assert.True(File.Exists(path));
        if (OperatingSystem.IsWindows()) return;
        Assert.True(File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute));
        Assert.Contains("--page print", File.ReadAllText(path));
    }

    // ================= Vergleich =================

    [Fact]
    public void Eigenschaftsvergleich_ordnet_Objekte_ueber_die_Kennung_und_Variablen_ueber_den_Namen_zu()
    {
        var a = Doc();
        a.Variables.Add(new PromptVariable { Name = "Kunde", DefaultValue = "A" });
        var b = LabelFile.Deserialize(LabelFile.Serialize(a));
        ((TextItem)b.Items[0]).X = 5;
        b.Items.Insert(0, new BarcodeItem { Name = "Code", Content = "1" });
        ((PromptVariable)b.Variables[0]).DefaultValue = "B";

        var changes = LabelDiff.Properties(a, b);

        Assert.Contains(changes, c => c.Kind == LabelChangeKind.Changed && c.Path.Contains("Titel") && c.Path.EndsWith("x", StringComparison.Ordinal) && c.Before == "2" && c.After == "5");
        Assert.Contains(changes, c => c.Kind == LabelChangeKind.Added && c.Path.Contains("Code"));
        Assert.Contains(changes, c => c.Kind == LabelChangeKind.Changed && c.Path.Contains("Kunde") && c.Before == "A" && c.After == "B");
        Assert.Empty(LabelDiff.Properties(a, LabelFile.Deserialize(LabelFile.Serialize(a))));
    }

    [Fact]
    public void Bildvergleich_zaehlt_entfernte_und_hinzugekommene_Punkte()
    {
        var a = Doc();
        var b = LabelFile.Deserialize(LabelFile.Serialize(a));
        ((TextItem)b.Items[0]).X = 20;
        var clock = new FixedClock(DateTimeOffset.UnixEpoch);

        var diff = LibraryImages.Compare(a, b, clock);

        Assert.False(diff.Same);
        Assert.True(diff.Removed > 0);
        Assert.True(diff.Added > 0);
        Assert.Equal(Units.ToDots(60, 203), diff.Width);
        Assert.True(LibraryImages.Compare(a, a, clock).Same);
    }

    // ================= Betriebsarten =================

    [Fact]
    public void Betriebsarten_erlauben_bearbeiten_speichern_und_Designer_wie_beschrieben()
    {
        Assert.True(OperatorRules.CanEdit(OperatorMode.Full) && OperatorRules.CanSave(OperatorMode.Full) && OperatorRules.ShowsDesigner(OperatorMode.Full));
        Assert.True(OperatorRules.CanEdit(OperatorMode.NoSave) && !OperatorRules.CanSave(OperatorMode.NoSave));
        Assert.False(OperatorRules.CanEdit(OperatorMode.ReadOnly) || OperatorRules.CanSave(OperatorMode.ReadOnly));
        Assert.True(OperatorRules.ShowsDesigner(OperatorMode.ReadOnly));
        Assert.False(OperatorRules.ShowsDesigner(OperatorMode.PrintOnly) || OperatorRules.CanEdit(OperatorMode.PrintOnly));
    }

    [Fact]
    public void Betriebsart_laesst_sich_per_Richtlinie_erzwingen()
    {
        var layers = Core.Settings.Policies.SettingsLayers.Load([],
            [new Core.Settings.Policies.FixedSettingsSource("test", new System.Text.Json.Nodes.JsonObject { ["operator.mode"] = "PrintOnly", ["library.folders"] = new System.Text.Json.Nodes.JsonArray("\\\\server\\vorlagen") })]);
        Assert.Empty(layers.Problems);
        var effective = layers.ApplyPolicies(new Core.Settings.PlaketteSettings { OperatorMode = OperatorMode.Full });
        Assert.Equal(OperatorMode.PrintOnly, effective.OperatorMode);
        Assert.Equal(["\\\\server\\vorlagen"], effective.LibraryFolders);
        Assert.True(layers.IsLocked(nameof(Core.Settings.PlaketteSettings.OperatorMode)));
    }
}
