// SPDX-License-Identifier: MIT
namespace Plakette;

// Spezifikation 0.3 §7 C15: neues Etikett „Drucker zuerst“ und Ansichtsfarbe des P-touch-Bandes
internal sealed partial class AppState
{
    /// <summary>
    /// Neues Etikett aus der Auswahl „Für welchen Drucker?“ der Startseite: nach Rückfrage bei ungespeicherten Änderungen
    /// (wie der Assistent) mit Einrichtung und Bindung aus <paramref name="properties"/>; merkt Drucker und Maße. false, wenn
    /// nichts angelegt wurde.
    /// </summary>
    public async Task<bool> NewForPrinterAsync(UI.Catalog.LabelProperties properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        if (UI.Options.AppOptions.StartInNewWindow(this, null)) return false;
        if (!await ConfirmLeaveAsync()) return false;
        NewFromProperties(properties);
        return true;
    }

    /// <summary>
    /// Nur <c>--screenshots</c> (Spezifikation 0.3 §7 C15 Abnahme 3): zeigt <paramref name="document"/> als neues, unverändertes
    /// Etikett (wie der Assistent) und danach wieder das Demo-Etikett; es wird nichts gespeichert.
    /// </summary>
    internal void ReplaceDocumentForScreenshot(Core.Model.LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        Document = document;
        DocumentPath = null;
        IsDirty = false;
        LabelGeneration++;
        DocumentChanged?.Invoke();
    }

    /// <summary>
    /// Die Farbe des P-touch-Bandes in der Ansicht des Designers (nur Darstellung, Spezifikation 0.3 §7 C15 Nr. 2); gilt für
    /// diese Sitzung und wird nicht gespeichert.
    /// </summary>
    internal UI.PrinterUx.TapeColor TapeColor { get; set; } = UI.PrinterUx.TapeColor.White;

    /// <summary>Die Ansichtsfarbe des Bandes hat sich geändert.</summary>
    internal event Action? TapeColorChanged;

    /// <summary>Setzt die Ansichtsfarbe des Bandes und meldet es.</summary>
    internal void SetTapeColor(UI.PrinterUx.TapeColor color)
    {
        if (TapeColor == color) return;
        TapeColor = color;
        TapeColorChanged?.Invoke();
    }
}
