// SPDX-License-Identifier: MIT
using Plakette.Core.Resources;
using Plakette.UI.Pages;

namespace Plakette.UI;

// B13: Strg+E – Exportieren mit Dialog (das Etikett des Designers), von jeder Seite aus
public partial class MainWindow
{
    /// <summary>Öffnet „Exportieren …“ für das Etikett des Designers.</summary>
    internal void ExportDocument()
    {
        if (PageFor("designer") is DesignerPage designer)
            Ui.Run(_state, () => designer.ExportWithDialogAsync(null), ExportStrings.Export_Ui_Title);
    }
}
