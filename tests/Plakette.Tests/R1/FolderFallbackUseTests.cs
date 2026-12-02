// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;
using SkiaSharp;

namespace Plakette.Tests.R1;

/// <summary>
/// Ordner der Optionen als Ausweich-Suchorte (UI-844) in Vorschau und Druck: fehlende verknüpfte Bilder (B7) im Ordner
/// der Bilder, fehlende Datenbankdateien (B9) im Ordner der Datenbanken.
/// </summary>
public sealed class FolderFallbackUseTests
{
    private static byte[] Png()
    {
        using var bitmap = new SKBitmap(4, 4);
        bitmap.Erase(SKColors.Black);
        using var data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void Fehlendes_verknuepftes_Bild_wird_im_Ordner_der_Bilder_gefunden()
    {
        using var temp = new TempFolder();
        string name = "r1-" + Guid.NewGuid().ToString("N") + ".png";
        string pictures = Directory.CreateDirectory(Path.Combine(temp.Path, "bilder")).FullName;
        File.WriteAllBytes(Path.Combine(pictures, name), Png());
        var doc = new LabelDocument { Items = [new ImageItem { Id = "i", Path = Path.Combine(temp.Path, "weg", name), ImageBase64 = "", WidthMm = 5, HeightMm = 5 }] };
        var previous = FolderFallback.Active;
        try
        {
            FolderFallback.Active = null;
            using (var without = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print))
                Assert.NotNull(Assert.Single(without.Items).Error);
            FolderFallback.Active = new PlaketteSettings { PicturesFolder = pictures };
            using var with = LabelArrangement.Arrange(doc, ResolvedLabel.Empty, RenderTarget.Print);
            Assert.Null(Assert.Single(with.Items).Error);
        }
        finally
        {
            FolderFallback.Active = previous;
        }
    }

    [Fact]
    public void Fehlende_Datenbankdatei_wird_im_Ordner_der_Datenbanken_gefunden()
    {
        using var temp = new TempFolder();
        string name = "r1-" + Guid.NewGuid().ToString("N") + ".csv";
        string databases = Directory.CreateDirectory(Path.Combine(temp.Path, "daten")).FullName;
        File.WriteAllText(Path.Combine(databases, name), "a;b\n1;2\n");
        var context = new DatabaseContext { LabelFolder = Path.Combine(temp.Path, "etiketten") };
        var previous = FolderFallback.Active;
        try
        {
            FolderFallback.Active = null;
            Assert.Equal(Path.Combine(temp.Path, "etiketten", name), context.ResolvePath(name));
            FolderFallback.Active = new PlaketteSettings { DatabaseFolder = databases };
            Assert.Equal(Path.Combine(databases, name), context.ResolvePath(name));
        }
        finally
        {
            FolderFallback.Active = previous;
        }
    }
}
