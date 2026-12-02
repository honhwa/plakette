// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.TestSupport;

/// <summary>Dokumente und Hilfen für die Tests des Automationskerns (C8, Plakette 0.3).</summary>
internal static class C8Documents
{
    /// <summary>Ein Etikett 60 × 40 mm mit Text, Barcode und Rechteck (feste Kennungen) und einer Abfrage „Artikel“.</summary>
    public static LabelDocument Simple()
    {
        var document = new LabelDocument();
        var label = document.PrimaryLabel;
        label.Setup.WidthMm = 60;
        label.Setup.HeightMm = 40;
        label.Variables.Add(new PromptVariable { Name = "Artikel", DefaultValue = "A-1" });
        label.MainPage.Items.Add(new TextItem { Id = "70000001", X = 3, Y = 3, Content = "{Artikel}", FontHeightMm = 4 });
        label.MainPage.Items.Add(new BarcodeItem { Id = "70000002", X = 3, Y = 10, Content = "12345678" });
        label.MainPage.Items.Add(new RectangleItem { Id = "70000003", X = 30, Y = 25, WidthMm = 20, HeightMm = 10 });
        return document;
    }
}

/// <summary>Eine Uhr, die nur weiterläuft, wenn der Test sie stellt.</summary>
internal sealed class ManualClock(DateTimeOffset start) : IClock
{
    /// <inheritdoc/>
    public DateTimeOffset Now { get; set; } = start;

    /// <summary>Stellt die Uhr vor.</summary>
    public void Advance(TimeSpan span) => Now += span;
}
