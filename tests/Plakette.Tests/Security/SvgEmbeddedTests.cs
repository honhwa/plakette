// SPDX-License-Identifier: MIT
using System.IO.Compression;
using System.Text;
using Plakette.Core.Rendering.Images;
using Plakette.Tests.Rendering.Images;

namespace Plakette.Tests.Security;

/// <summary>SEC-002: eingebettete SVG-Bilder („data:image/svg+xml“) werden wie das äußere SVG bereinigt und begrenzt.</summary>
public sealed class SvgEmbeddedTests
{
    private const string Ns = "xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\"";

    private static string Inner(string body, string prolog = "") =>
        prolog + $"<svg {Ns} width=\"8\" height=\"8\">{body}</svg>";

    private static string DataUri(string svg) => "data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));

    private static byte[] Outer(string href) =>
        Encoding.UTF8.GetBytes($"<svg {Ns} width=\"8\" height=\"8\"><image width=\"8\" height=\"8\" xlink:href=\"{href}\"/></svg>");

    private static string Decoded(string sanitized)
    {
        const string marker = "data:image/svg+xml;base64,";
        int start = sanitized.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(start >= 0, sanitized);
        start += marker.Length;
        int end = sanitized.IndexOf('"', start);
        return Encoding.UTF8.GetString(Convert.FromBase64String(sanitized[start..end]));
    }

    [Fact]
    public void Stylesheet_und_Verweise_im_eingebetteten_SVG_werden_entfernt()
    {
        var inner = Inner("<image href=\"file://angreifer/s/a.png\"/><rect width=\"8\" height=\"8\" style=\"fill:url(file://angreifer/x.svg#p)\"/><script>x()</script>",
            "<?xml-stylesheet href=\"file://angreifer/s/red.css\"?>");
        var sanitized = SvgDecoder.Sanitize(Outer(DataUri(inner)));
        var decoded = Decoded(sanitized);
        Assert.DoesNotContain("angreifer", decoded, StringComparison.Ordinal);
        Assert.DoesNotContain("xml-stylesheet", decoded, StringComparison.Ordinal);
        Assert.DoesNotContain("script", decoded, StringComparison.Ordinal);
    }

    [Fact]
    public void Ungepacktes_und_prozentkodiertes_eingebettetes_SVG_wird_ebenso_bereinigt()
    {
        var inner = Inner("<rect width=\"8\" height=\"8\"/>", "<?xml-stylesheet href=\"file://angreifer/s/red.css\"?>");
        var sanitized = SvgDecoder.Sanitize(Outer("data:image/svg+xml," + Uri.EscapeDataString(inner)));
        Assert.DoesNotContain("angreifer", Decoded(sanitized), StringComparison.Ordinal);
    }

    [Fact]
    public void Tief_verschachteltes_eingebettetes_SVG_ist_ein_Fehler_statt_Stapelueberlauf()
    {
        var deep = string.Concat(Enumerable.Repeat("<g>", 50_000)) + string.Concat(Enumerable.Repeat("</g>", 50_000));
        Assert.Throws<ImageDecodeException>(() => SvgDecoder.Sanitize(Outer(DataUri(Inner(deep)))));
    }

    [Fact]
    public void Use_Bombe_im_eingebetteten_SVG_ist_ein_Fehler()
    {
        var chain = new StringBuilder("<defs><rect id=\"r0\" width=\"1\" height=\"1\"/>");
        for (int i = 1; i <= 8; i++)
        {
            chain.Append($"<g id=\"r{i}\">");
            for (int k = 0; k < 10; k++) chain.Append($"<use xlink:href=\"#r{i - 1}\"/>");
            chain.Append("</g>");
        }
        chain.Append("</defs><use xlink:href=\"#r8\"/>");
        Assert.Throws<ImageDecodeException>(() => SvgDecoder.Sanitize(Outer(DataUri(Inner(chain.ToString())))));
    }

    [Fact]
    public void Viele_Verweise_auf_ein_eingebettetes_SVG_zaehlen_jeweils_mit()
    {
        // 2 000 Elemente innen, 100 Verweise außen: 200 000 Elemente – mehr als erlaubt
        var inner = Inner(string.Concat(Enumerable.Repeat("<rect width=\"1\" height=\"1\"/>", 2_000)));
        var outer = new StringBuilder($"<svg {Ns} width=\"8\" height=\"8\"><defs><image id=\"i\" width=\"8\" height=\"8\" xlink:href=\"{DataUri(inner)}\"/></defs>");
        for (int k = 0; k < 100; k++) outer.Append("<use xlink:href=\"#i\"/>");
        outer.Append("</svg>");
        Assert.Throws<ImageDecodeException>(() => SvgDecoder.Sanitize(Encoding.UTF8.GetBytes(outer.ToString())));
    }

    [Fact]
    public void Gzip_gepacktes_eingebettetes_SVG_wird_entpackt_und_bereinigt()
    {
        var inner = Encoding.UTF8.GetBytes(Inner("<rect width=\"8\" height=\"8\"/>", "<?xml-stylesheet href=\"file://angreifer/s/red.css\"?>"));
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionLevel.Optimal, leaveOpen: true)) gzip.Write(inner);
        var sanitized = SvgDecoder.Sanitize(Outer("data:image/svg+xml;base64," + Convert.ToBase64String(packed.ToArray())));
        Assert.DoesNotContain("angreifer", Decoded(sanitized), StringComparison.Ordinal);
    }

    [Fact]
    public void Einbettungen_ueber_die_Hoechsttiefe_sind_ein_Fehler()
    {
        var svg = Inner("<rect width=\"8\" height=\"8\"/>");
        for (int i = 0; i <= SvgDecoder.MaxEmbeddedDepth; i++)
            svg = Inner($"<image width=\"8\" height=\"8\" xlink:href=\"{DataUri(svg)}\"/>");
        Assert.Throws<ImageDecodeException>(() => SvgDecoder.Sanitize(Encoding.UTF8.GetBytes(svg)));
    }

    [Fact]
    public void Rasterbilder_bleiben_andere_Daten_fallen_weg()
    {
        var png = "data:image/png;base64," + Convert.ToBase64String(ImageFixtures.Png());
        Assert.Contains(png, SvgDecoder.Sanitize(Outer(png)), StringComparison.Ordinal);
        // Als PNG ausgegeben, aber SVG darin: wird bereinigt neu eingebettet, nicht als „PNG“ durchgereicht
        var disguised = "data:image/png;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(Inner("<rect width=\"1\" height=\"1\"/>", "<?xml-stylesheet href=\"file://angreifer/x.css\"?>")));
        Assert.DoesNotContain("angreifer", SvgDecoder.Sanitize(Outer(disguised)), StringComparison.Ordinal);
        var html = "data:text/html;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes("<html>x</html>"));
        Assert.DoesNotContain("text/html", SvgDecoder.Sanitize(Outer(html)), StringComparison.Ordinal);
        // CSS: data: nur für Rasterbilder
        var css = Encoding.UTF8.GetBytes($"<svg {Ns}><rect width=\"8\" height=\"8\" style=\"fill:url({DataUri(Inner("<rect/>"))})\"/></svg>");
        Assert.DoesNotContain("svg+xml", SvgDecoder.Sanitize(css), StringComparison.Ordinal);
    }

    [Fact]
    public void Bereinigung_hat_eine_Hoechstdauer()
    {
        var many = Inner(string.Concat(Enumerable.Repeat("<rect width=\"1\" height=\"1\"/>", 20_000)));
        Assert.Throws<ImageDecodeException>(() => SvgDecoder.Sanitize(Encoding.UTF8.GetBytes(many), TimeSpan.Zero));
    }

    [Fact]
    public void Eingebettetes_SVG_wird_gezeichnet()
    {
        var inner = Inner("<rect width=\"4\" height=\"8\" fill=\"black\"/>");
        ImageFormatTests.AssertPattern(Outer(DataUri(inner)), "svg in svg");
    }
}
