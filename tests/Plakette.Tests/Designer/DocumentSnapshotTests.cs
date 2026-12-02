// SPDX-License-Identifier: MIT
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.UI.Designer;

namespace Plakette.Tests.Designer;

/// <summary>Schnappschüsse für Rückgängig: Bilddaten geteilt, das lebende Etikett bleibt unangetastet.</summary>
public sealed class DocumentSnapshotTests
{
    /// <summary>Ein Etikett mit einem Bild und vielen Texten, damit das Serialisieren eine Weile dauert.</summary>
    private static (LabelDocument Document, ImageItem Image) Large()
    {
        var document = new LabelDocument { Setup = { WidthMm = 100, HeightMm = 50 } };
        var image = new ImageItem { Name = "Logo", ImageBase64 = new string('A', 400_000) + "==" };
        document.Items.Add(image);
        // Feste, eindeutige Kennungen: Bei 3000 zufälligen 8-stelligen Kennungen gibt es etwa jedes tausendste Mal eine
        // doppelte, die das Wiederherstellen (LabelValidator) neu vergibt – dann wiche der Vergleich unten zufällig ab
        for (int i = 0; i < 3000; i++) document.Items.Add(new TextItem { Id = "t" + i.ToString("D4", System.Globalization.CultureInfo.InvariantCulture), Content = "Text " + i, X = i % 90, Y = i % 40 });
        return (document, image);
    }

    [Fact]
    public async Task Capture_veraendert_die_Bilddaten_des_lebenden_Etiketts_nie()
    {
        var (document, image) = Large();
        var original = image.ImageBase64;
        int seenOther = 0;
        using var stop = new CancellationTokenSource();
        using var started = new ManualResetEventSlim();
        // Ein zweiter Thread liest die Bilddaten die ganze Zeit: auch ein kurzes Leeren während des Serialisierens fiele auf
        var reader = Task.Run(() =>
        {
            started.Set();
            // IsCancellationRequested liest flüchtig: die Bilddaten werden danach in jeder Runde neu gelesen
            while (!stop.IsCancellationRequested)
                if (!ReferenceEquals(image.ImageBase64, original)) Interlocked.Increment(ref seenOther);
        });
        Assert.True(started.Wait(TimeSpan.FromSeconds(30)));
        DocumentSnapshot? snapshot = null;
        for (int i = 0; i < 20; i++) snapshot = DocumentSnapshot.Capture(document);
        stop.Cancel();
        await reader;

        Assert.Equal(0, seenOther);
        Assert.Same(original, image.ImageBase64);
        // Der Schnappschuss teilt dieselbe Zeichenkette und hat sie nicht im JSON
        Assert.Same(original, Assert.Single(snapshot!.Images));
        Assert.DoesNotContain(original, snapshot.Json, StringComparison.Ordinal);
        Assert.DoesNotContain("imageBase64", snapshot.Json, StringComparison.OrdinalIgnoreCase);
        // Sonst wie die Datei: dieselben Objekte, und das Wiederherstellen bringt das Bild zurück
        var restored = snapshot.Restore();
        Assert.Equal(LabelFile.Serialize(document), LabelFile.Serialize(restored));
        Assert.True(DocumentSnapshot.Capture(restored).SameAs(snapshot));
    }
}
