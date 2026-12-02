// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Json.Nodes;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Cpcl;
using Plakette.Core.Import.Epl2;
using Plakette.Core.Import.Tspl;
using Plakette.Core.Import.Zpl;
using Plakette.Tests.Ai;
using Plakette.Tests.Security;

namespace Plakette.Tests.Import.Printer;

/// <summary>
/// Spezifikation §7 C18 (MCP <c>label_import</c>): <c>format</c> <c>epl2</c>, <c>cpcl</c> und <c>tspl</c>; jede <c>itemId</c>
/// des Berichts lässt sich danach mit <c>label_get</c> abrufen.
/// </summary>
[Collection(PathGuardCollection.Name)]
public sealed class PrinterImportMcpTests
{
    private static ModuleCatalog Catalog()
    {
        var catalog = new ModuleCatalog();
        ZplImporter.Register(catalog);
        Epl2Importer.Register(catalog);
        CpclImporter.Register(catalog);
        TsplImporter.Register(catalog);
        return catalog;
    }

    [Theory]
    [InlineData("epl2", "a.epl", "N\nq400\nQ240,24\nA10,10,0,3,1,1,N,\"Hallo\"\nB10,60,0,1,2,6,40,N,\"123\"\nP1\n")]
    [InlineData("cpcl", "a.cpcl", "! 0 200 200 240 1\r\nTEXT 4 0 10 10 Hallo\r\nBARCODE 128 1 1 50 10 100 123\r\nPRINT\r\n")]
    [InlineData("tspl", "a.prn", "SIZE 50 mm,30 mm\r\nCLS\r\nTEXT 10,10,\"3\",0,1,1,\"Hallo\"\r\nBARCODE 10,60,\"128\",40,0,0,2,2,\"123\"\r\nPRINT 1\r\n")]
    public async Task Import_mit_Format_und_Kennungen_aus_dem_Bericht(string format, string name, string text)
    {
        await using var host = await McpTestHost.StartAsync(modules: Catalog());
        var file = host.Temp.File(name);
        File.WriteAllText(file, text, Encoding.Latin1);
        var imported = await host.OkAsync("label_import", new { path = file, format });
        Assert.Equal(format, (string?)imported["importer"]);
        var document = (string)imported["document"]!;
        var ids = imported["report"]!.AsArray().Select(e => (string?)e!["itemId"]).OfType<string>().ToArray();
        Assert.Equal(2, ids.Length);
        var items = await host.OkAsync("label_get", new { document, view = "items", itemIds = ids });
        Assert.Equal(2, items["labels"]![0]!["pages"]![0]!["items"]!.AsArray().Count);
        Assert.True(items["notFound"] is null || items["notFound"]!.AsArray().Count == 0, items.ToJsonString());
        // Ein anderes Format als das der Datei wird abgelehnt
        string other = format == "epl2" ? "tspl" : "epl2";
        var error = await host.FailAsync("label_import", new { path = file, format = other });
        Assert.False(string.IsNullOrEmpty((string?)error["code"]));
    }
}
