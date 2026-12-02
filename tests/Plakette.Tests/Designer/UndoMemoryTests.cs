// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.UI.Designer;

namespace Plakette.Tests.Designer;

/// <summary>
/// Tests, die den Speicher des ganzen Prozesses messen (<see cref="GC.GetTotalMemory(bool)"/>). Sie laufen in einer
/// eigenen Sammlung ohne Parallelität, sonst zählten die Bilder und Dokumente gleichzeitig laufender Tests mit.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class MemoryMeasurementCollection
{
    /// <summary>Name der Sammlung.</summary>
    public const string Name = "Speichermessung";
}

/// <summary>Rückgängig im Designer mit großen Bilddaten: Speicherbedarf der Schritte.</summary>
[Collection(MemoryMeasurementCollection.Name)]
public sealed class UndoMemoryTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 27, 10, 30, 0, TimeSpan.Zero));

    private static (AppState State, DesignerSession Session) Empty()
    {
        var state = AppState.OpenDemo(strict: true);
        state.NewDocument(new LabelSetup { WidthMm = 100, HeightMm = 50, Dpi = 203 });
        var session = new DesignerSession(state, Clock);
        session.Attach();
        return (state, session);
    }

    [Fact]
    public void Rueckgaengig_haelt_grosse_Bilddaten_nur_einmal()
    {
        var (state, session) = Empty();
        using var owner = state;
        using var bitmap = new SkiaSharp.SKBitmap(40, 20);
        bitmap.Erase(SkiaSharp.SKColors.Black);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var image = session.InsertImage(data.ToArray())!;
        // Wie ein Bild von 15 MB: 20 Mio. Base64-Zeichen = 40 MB im Speicher
        var big = new string('A', 20_000_000);
        session.Edit(_ => image.ImageBase64 = big);

        long before = GC.GetTotalMemory(forceFullCollection: true);
        for (int i = 0; i < UndoHistory.Limit + 50; i++)
        {
            Assert.True(session.Nudge(1, 0, fine: true));
            session.EndMerge();
        }
        long grown = GC.GetTotalMemory(forceFullCollection: true) - before;
        Assert.Equal(UndoHistory.Limit, session.History.UndoCount);
        Assert.True(session.History.TotalBytes < 45_000_000, $"Rückgängig belegt {session.History.TotalBytes} Byte");
        Assert.True(grown < 30_000_000, $"Speicher um {grown} Byte gewachsen");

        // Rückgängig stellt das Bild wieder her (dieselben Daten, ohne Kopie)
        Assert.True(session.Undo());
        var restored = Assert.IsType<ImageItem>(state.Document.Items.Single());
        Assert.Same(big, restored.ImageBase64);
        Assert.Equal(image.X - 0.1, restored.X, 6);
    }
}
