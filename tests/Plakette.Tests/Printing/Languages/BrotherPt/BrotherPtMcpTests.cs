// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using Plakette.Ai;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing.Languages;
using Plakette.Tests.Ai;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C14 Abnahme 6: Der MCP-Server kennt die neue Sprache – <c>label_printer_code</c> liefert für ein an
/// Brother P-touch gebundenes Etikett (und mit <c>language: "brotherPt"</c>) genau die Bytes des Erzeugers und lehnt ein
/// Etikett ohne passendes Band mit dem Eigenschaftspfad ab. Im Prozess über Streams, ohne Netz und ohne Drucker.
/// </summary>
public sealed class BrotherPtMcpTests
{
    [Fact]
    public async Task Druckercode_und_Pruefung_kennen_Brother_P_touch()
    {
        await using var host = await McpTestHost.StartAsync();
        Directory.CreateDirectory(host.Output);
        var path = Path.Combine(host.Output, "band.plakette");
        LabelFile.Save(C14Documents.Pt(50, 12), path);

        var expected = PlaketteTools.Readable(PrinterLanguages.WriteJob(
            C14Documents.Get("tape12").Job(), new FixedClock(McpTestHost.Now), PrinterLanguage.BrotherPt));
        // Ohne Angabe gilt die gebundene Sprache, mit Angabe das Kürzel
        foreach (var arguments in new object[] { new { path }, new { path, language = "brotherPt" } })
        {
            var code = await host.CallAsync("label_printer_code", arguments);
            Assert.True(code.IsError != true, McpTestHost.Text(code));
            Assert.Equal(expected, McpTestHost.Text(code));
            Assert.Equal("brotherPt", (string?)JsonNode.Parse(((TextContentBlock)code.Content[1]).Text)!["language"]);
        }

        // Ein Etikett ohne passendes Band: Druckercode als Fehler mit dem Eigenschaftspfad (label_check prüft wie für alle
        // Sprachen aus 0.3 die Regeln des Etiketts, die Prüfung der Sprache steht im Druckercode, im Druck und auf der Seite Drucken)
        var wrong = C14Documents.Pt(50, 12);
        wrong.Setup.HeightMm = 15;
        var wrongPath = Path.Combine(host.Output, "falsch.plakette");
        LabelFile.Save(wrong, wrongPath);
        var refused = await host.CallAsync("label_printer_code", new { path = wrongPath });
        Assert.True(refused.IsError == true);
        Assert.Contains("setup.heightMm", McpTestHost.AllText(refused), StringComparison.Ordinal);
    }
}
