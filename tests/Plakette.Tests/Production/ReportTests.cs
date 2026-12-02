// SPDX-License-Identifier: MIT
using System.Text.Json;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Production;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Production;

/// <summary>Prüfbericht (IC-616, IC-617, IC-672), Änderungsvergleich (IC-613) und Einstellungen der Produktion.</summary>
public sealed class ReportTests : IDisposable
{
    private static readonly DateTimeOffset Time = new(2026, 11, 28, 9, 0, 0, TimeSpan.FromHours(1));
    private readonly TempFolder _temp = new();

    public void Dispose() => _temp.Dispose();

    private (IReadOnlyList<ProductionEvent> Entries, LogVerification Verification) Log()
    {
        var log = new ProductionLog(_temp.File("protokoll"));
        log.Append(new ProductionEvent { Time = Time, Kind = ProductionEventKind.Printed, User = "anna", Template = @"C:\Etiketten\versand.plakette", Quantity = 2, Copies = 1, Labels = 2, Printer = "Lager", Success = true, Values = new Dictionary<string, string> { ["Kunde"] = "<Muster & Co>" } });
        log.Append(new ProductionEvent { Time = Time.AddMinutes(5), Kind = ProductionEventKind.Reprinted, User = "bernd", Template = @"C:\Etiketten\versand.plakette", Quantity = 2, Copies = 1, Labels = 2, Printer = "Lager", Success = true, Reason = "Etikett; beschädigt", ReprintOf = "abc" });
        return (log.Read(), log.Verify());
    }

    [Fact]
    public void HTML_Bericht_ist_eigenstaendig_mit_Pruefergebnis_und_maskierten_Werten()
    {
        var (entries, verification) = Log();

        var html = ProductionReport.Write(entries, verification, ReportFormat.Html, Time, "2026-11-01", "2026-11-30");

        Assert.StartsWith("<!DOCTYPE html>", html, StringComparison.Ordinal);
        Assert.Contains("Prüfbericht", html);
        Assert.Contains("unversehrt", html);
        Assert.Contains(verification.LastHash, html);
        Assert.Contains("&lt;Muster &amp; Co&gt;", html);
        Assert.DoesNotContain("<Muster", html);
        Assert.Contains("Nachdruck", html);
        Assert.DoesNotContain("http", html, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CSV_und_JSON_Bericht()
    {
        var (entries, verification) = Log();

        var csv = ProductionReport.Write(entries, verification, ReportFormat.Csv, Time);
        var json = ProductionReport.Write(entries, verification, ReportFormat.Json, Time);

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Nr.;Zeit;Ereignis", lines[0], StringComparison.Ordinal);
        Assert.Contains("\"Begründung: Etikett; beschädigt", lines[2]);
        using var document = JsonDocument.Parse(json);
        Assert.True(document.RootElement.GetProperty("verification").GetProperty("valid").GetBoolean());
        Assert.Equal(2, document.RootElement.GetProperty("entries").GetArrayLength());
    }

    [Fact]
    public void CSV_und_HTML_Bericht_nennen_den_Druck_ueber_einen_KI_Assistenten()
    {
        // Spezifikation 0.3 §7 C11 (C13): das Feld agent steht auch im CSV/HTML-Prüfbericht
        var log = new ProductionLog(_temp.File("protokoll-ki"));
        log.Append(new ProductionEvent { Time = Time, Kind = ProductionEventKind.Printed, User = "anna", Quantity = 1, Copies = 1, Labels = 1, Printer = "Lager", Success = true, Agent = "claude-code 2.1 <MCP>" });
        var entries = log.Read();
        var verification = log.Verify();
        string expected = string.Format(System.Globalization.CultureInfo.CurrentCulture, Plakette.Core.Resources.ProductionStrings.Production_Ui_Agent, "claude-code 2.1 <MCP>");

        Assert.Contains(expected, ProductionReport.Write(entries, verification, ReportFormat.Csv, Time), StringComparison.Ordinal);
        var html = ProductionReport.Write(entries, verification, ReportFormat.Html, Time);
        Assert.Contains(expected.Replace("<", "&lt;", StringComparison.Ordinal).Replace(">", "&gt;", StringComparison.Ordinal), html, StringComparison.Ordinal);
        Assert.DoesNotContain("<MCP>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void Vergleich_nennt_Objekte_Datenquellen_Einrichtung_und_Etiketten()
    {
        var before = new LabelDocument { Setup = new LabelSetup { WidthMm = 50, HeightMm = 25 } };
        before.Variables.Add(new PromptVariable { Name = "A", Prompt = "A" });
        before.Variables.Add(new PromptVariable { Name = "Weg", Prompt = "W" });
        before.Items.Add(new TextItem { Id = "t1", Name = "Titel", Content = "x" });
        before.Items.Add(new TextItem { Id = "t2", Content = "y" });
        before = LabelValidator.Normalize(before);
        var after = LabelFile.Deserialize(LabelFile.Serialize(before));
        after.Setup.WidthMm = 60;
        after.Variables.RemoveAll(v => v.Name == "Weg");
        ((PromptVariable)after.Variables[0]).Prompt = "Neu";
        after.Items.RemoveAll(i => i.Id == "t2");
        ((TextItem)after.Items[0]).Content = "z";
        after.Labels.Add(new LabelDefinition { Name = "Zweites" });

        var changes = TemplateDiff.Compare(before, after);
        var texts = changes.Select(TemplateDiff.Describe).ToList();

        Assert.Contains(changes, c => c.Code == TemplateDiff.SetupChanged && c.Detail == "widthMm");
        Assert.Contains(changes, c => c.Code == TemplateDiff.DataRemoved && c.Subject == "Weg");
        Assert.Contains(changes, c => c.Code == TemplateDiff.DataChanged && c.Subject == "A" && c.Detail == "prompt");
        Assert.Contains(changes, c => c.Code == TemplateDiff.ItemRemoved && c.Subject.StartsWith("text", StringComparison.Ordinal));
        Assert.Contains(changes, c => c.Code == TemplateDiff.ItemChanged && c.Subject == "Titel" && c.Detail == "content");
        Assert.Contains(changes, c => c.Code == TemplateDiff.LabelAdded && c.Subject == "Zweites");
        Assert.Contains("Datenquelle „Weg“ entfernt", texts);
        Assert.Empty(TemplateDiff.Compare(before, LabelFile.Deserialize(LabelFile.Serialize(before))));
    }

    [Fact]
    public void Einstellungen_der_Produktion_werden_bereinigt()
    {
        var settings = ProductionSettings.Normalize(new ProductionSettings
        {
            LogFolder = "  ",
            Hotfolders = [null!, new HotfolderDefinition { Folder = " C:\\eingang ", PollSeconds = 0, Format = (CommandFileFormat)99 }],
        });

        Assert.Equal("", settings.LogFolder);
        Assert.Equal(ProductionSettings.DefaultFolder, settings.ResolvedLogFolder);
        Assert.EndsWith(ApprovalList.DefaultFileName, settings.ResolvedApprovalListPath, StringComparison.Ordinal);
        var hotfolder = Assert.Single(settings.Hotfolders);
        Assert.Equal("C:\\eingang", hotfolder.Folder);
        Assert.Equal(HotfolderDefinition.MinPollSeconds, hotfolder.PollSeconds);
        Assert.Equal(CommandFileFormat.Auto, hotfolder.Format);
        Assert.Equal(Path.Combine(hotfolder.ResolvedFolder, "Fehler"), hotfolder.ResolvedErrorFolder);
        Assert.Equal(Path.Combine(hotfolder.ResolvedFolder, "Erledigt"), hotfolder.ResolvedDoneFolder);
        Assert.False(settings.Api.Enabled);
        Assert.Equal(ApiBinding.Localhost, settings.Api.Binding);
    }
}
