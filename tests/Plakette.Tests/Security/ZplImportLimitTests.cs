// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Import.Zpl;
using Plakette.Core.Model;
using static Plakette.Tests.Import.ZplImportSupport;

namespace Plakette.Tests.Security;

/// <summary>SEC-017: Die Grenzen des ZPL-Imports gelten auch für Abrufe (^XF), Vergrößerungen (^XG) und PNG (~DY).</summary>
public sealed class ZplImportLimitTests
{
    private static ImportReport Run(string zpl, long budget)
    {
        var report = new ImportReport("zpl", "test.zpl");
        new ZplInterpreter(Encoding.UTF8.GetBytes(zpl), 203, true, CultureInfo.InvariantCulture, report, budget).Run("test.zpl", CancellationToken.None);
        return report;
    }

    [Fact]
    public void Abrufe_mit_XF_zaehlen_gegen_die_Hoechstzahl_der_Objekte()
    {
        var zpl = new StringBuilder("^XA^DFR:VIEL.ZPL^FS");
        for (int i = 0; i < 1500; i++) zpl.Append("^FO1,1^GB2,2,1^FS");
        zpl.Append("^XZ");
        for (int i = 0; i < 150; i++) zpl.Append("^XA^XFR:VIEL.ZPL^FS^XZ");
        var result = ImportZpl(zpl.ToString());
        Assert.True(result.Document.Labels.Sum(l => l.MainPage.Items.Count) <= ZplInterpreter.MaxItemsTotal);
        Assert.Contains(result.Report.Entries, e => e.Code == "limit.items");
    }

    [Fact]
    public void Vergroesserung_mit_XG_ueber_die_Etikettgroesse_wird_abgelehnt()
    {
        var hex = new string('F', 2 * 100 * 100);
        var result = ImportZpl("~DGR:A.GRF,10000,100," + hex + "\n^XA^FO0,0^XGR:A.GRF,10,10^FS^FO1,1^A0N,30,30^FDRest^FS^XZ");
        Assert.Contains(result.Report.Entries, e => e.Code == "graphic.tooLarge");
        Assert.DoesNotContain(result.Document.Items, i => i is ImageItem);
    }

    [Fact]
    public void Vergroesserung_zaehlt_zum_Grafik_Budget()
    {
        // 8 × 8 Punkte, gespeichert 8 Bytes; vierfach vergrößert 32 × 32 = 128 Bytes – mehr als das Budget von 100
        var report = Run("~DGR:A.GRF,8,1,FFFFFFFFFFFFFFFF\n^XA^FO0,0^XGR:A.GRF,4,4^FS^FO1,1^A0N,30,30^FDRest^FS^XZ", 100);
        Assert.Contains(report.Entries, e => e.Code == "graphic.budget");
    }

    [Fact]
    public void PNG_aus_DY_zaehlt_vor_dem_Entpacken_zum_Budget()
    {
        using var png = new SkiaSharp.SKBitmap(100, 100);
        png.Erase(SkiaSharp.SKColors.Black);
        using var image = SkiaSharp.SKImage.FromBitmap(png);
        using var data = image.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var report = Run("~DYR:BILD,P,P," + data.Size + ",0," + Convert.ToHexString(data.ToArray()) + "\n^XA^FO1,1^A0N,30,30^FDx^FS^XZ", 10_000);
        Assert.Contains(report.Entries, e => e.Code == "graphic.budget");
    }
}
