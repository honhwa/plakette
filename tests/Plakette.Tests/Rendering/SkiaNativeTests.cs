// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Rendering;

namespace Plakette.Tests.Rendering;

/// <summary>Fehlende native SkiaSharp-Bibliothek: übersetzte Meldung statt der Ausnahme von .NET.</summary>
public sealed class SkiaNativeTests
{
    [Fact]
    public void Fehlende_Bibliothek_gibt_uebersetzte_Meldung_mit_Grund()
    {
        var missing = new DllNotFoundException("Unable to load shared library 'libSkiaSharp' or one of its dependencies.");
        var ex = new TypeInitializationException("SkiaSharp.SKData", missing);

        var text = SkiaNative.Describe(ex, linux: true);

        Assert.NotNull(text);
        Assert.StartsWith("Etiketten lassen sich nicht zeichnen: Die Grafikbibliothek SkiaSharp konnte nicht geladen werden (", text);
        Assert.Contains("libSkiaSharp", text);
        Assert.EndsWith("). Bitte fontconfig (libfontconfig1) installieren.", text);
        Assert.DoesNotContain("type initializer", text);

        // Unter Windows und macOS ohne den Linux-Hinweis
        var other = SkiaNative.Describe(ex, linux: false);
        Assert.NotNull(other);
        Assert.EndsWith("dependencies.).", other);
        Assert.DoesNotContain("fontconfig", other);

        // Auch verpackt (z. B. aus einem Task) und ohne Typinitialisierer
        Assert.NotNull(SkiaNative.Describe(new AggregateException(ex)));
        Assert.NotNull(SkiaNative.Describe(new InvalidOperationException("x", missing)));
    }

    [Fact]
    public void Linux_Meldung_ist_ein_ganzer_uebersetzter_Satz()
    {
        // Satzbau und Satzzeichen kommen aus der Übersetzung: im Chinesischen kein halbbreites Leerzeichen nach „。“
        var ex = new TypeInitializationException("SkiaSharp.SKData", new DllNotFoundException("libSkiaSharp"));
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("zh-Hans");
            var text = SkiaNative.Describe(ex, linux: true);

            Assert.NotNull(text);
            Assert.Contains("libSkiaSharp", text);
            Assert.Contains("fontconfig", text);
            Assert.DoesNotContain("。 ", text);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Andere_Fehler_bleiben_unberuehrt()
    {
        Assert.Null(SkiaNative.Describe(new InvalidOperationException("kaputt")));
        Assert.Null(SkiaNative.Describe(new TypeInitializationException("Plakette.Irgendwas", new DllNotFoundException("ZXing"))));
        Assert.Null(SkiaNative.Describe(new DllNotFoundException("Unable to load shared library 'ZXing'.")));
    }
}
