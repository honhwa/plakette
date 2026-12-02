// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.UI.Forms;

namespace Plakette.UI.Designer;

// B16: Aktionen bei Änderung einer Variablen des Etiketts (DA-074, FO-317) im Eigenschaftenfenster des Designers
internal sealed partial class PropertyPanel
{
    /// <summary>Karte „Variablen-Ereignisse“: Zahl der Aktionen und Knopf zum Bearbeiten (ein Schritt für Rückgängig).</summary>
    private void BuildVariableEvents(Variable variable)
    {
        var button = new Button
        {
            Content = string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Ui_VariableActionsButton, variable.OnChange.Count),
            Name = "VariableActions",
        };
        button.Click += async (_, _) =>
        {
            // Auf einer Kopie bearbeiten, dann als ein Schritt übernehmen
            var copy = Copy(variable.OnChange);
            var holder = new PromptVariable { Name = variable.Name, OnChange = copy };
            await VariableActionsDialog.ShowAsync(this, _session.Document, holder, () => { });
            var after = holder.OnChange;
            if (LabelFile.Serialize(Carrier(after)) != LabelFile.Serialize(Carrier(variable.OnChange)))
                _session.Edit(_ => variable.OnChange = after, description: FormStrings.Form_Ui_UndoAction);
            Rebuild();
        };
        AddCard(FormStrings.Form_Ui_GroupVariableEvents, button, FieldLayout.Caption(FormStrings.Form_Ui_VariableActionsHint));
    }

    private static LabelDocument Carrier(List<FormAction> actions) => new() { Forms = [new FormDefinition { Events = [new FormEventBinding { Event = "change", Actions = actions }] }] };

    private static List<FormAction> Copy(List<FormAction> actions) =>
        LabelFile.Deserialize(LabelFile.Serialize(Carrier(actions))).Forms[0].Events.FirstOrDefault()?.Actions ?? [];
}
