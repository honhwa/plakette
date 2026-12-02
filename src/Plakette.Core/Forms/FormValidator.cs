// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Core.Forms;

/// <summary>Ein Befund der Designzeit-Prüfung eines Formulars.</summary>
/// <param name="Severity">Schwere.</param>
/// <param name="Code">Feste Kennung der Regel (<c>form.…</c>).</param>
/// <param name="Message">Meldung in der Sprache der Oberfläche.</param>
/// <param name="FormId">Formular; null = Variable eines Etiketts bzw. der Solution.</param>
/// <param name="ObjectId">Objekt; null = Formular.</param>
/// <param name="ActionId">Aktion; null = keine.</param>
public sealed record FormIssue(IssueSeverity Severity, string Code, string Message, string? FormId, string? ObjectId = null, string? ActionId = null)
{
    /// <summary>Als Befund der Dateiprüfung (<see cref="LabelValidator.Validate"/>): Kennung der Aktion bzw. des Objekts als <c>ItemId</c>.</summary>
    public ValidationIssue ToValidationIssue() => new(Severity, Code, Message, null, ActionId ?? ObjectId, null);
}

/// <summary>
/// Designzeit-Prüfung der Formulare (Kapitel 14 FO-196 … FO-210): Formulardokument, Entwurf, jedes Objekt nach seiner Art,
/// Tab-Reihenfolge, Ereignisse, Aktionen (Art, Pflichtparameter, Verweise, Verschachtelung, Bedingungen) und die Aktionen
/// „Variable geändert“ an Variablen. Ändert nichts.
/// </summary>
public static class FormValidator
{
    /// <summary>Prüft alle Formulare und die Aktionen an Variablen der Datei.</summary>
    public static IReadOnlyList<FormIssue> Validate(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var issues = new List<FormIssue>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var form in document.Forms ?? [])
        {
            if (form is null) continue;
            if (form.Name.Length > 0 && !names.Add(form.Name))
                issues.Add(new(IssueSeverity.Warning, "form.document.duplicateName", F(FormStrings.Form_Check_DuplicateFormName, form.Name), form.Id));
            new Rules(document, form, issues).Run();
        }
        foreach (var variable in (document.SolutionVariables ?? []).Concat((document.Labels ?? []).SelectMany(l => l?.Variables ?? [])))
        {
            if (variable?.OnChange is not { Count: > 0 } actions) continue;
            new Rules(document, null, issues).Actions(actions, [], inForm: false, owner: variable.Name);
        }
        return issues;
    }

    /// <summary>Prüft ein einzelnes Formular (Designer).</summary>
    public static IReadOnlyList<FormIssue> Validate(LabelDocument document, FormDefinition form)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(form);
        var issues = new List<FormIssue>();
        new Rules(document, form, issues).Run();
        return issues;
    }

    private static string F(string pattern, params object?[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);

    private sealed class Rules(LabelDocument document, FormDefinition? form, List<FormIssue> issues)
    {
        private readonly HashSet<string> _variables = new(SolutionOps.VariableNames(document), StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _databases = new((form?.Databases ?? []).Concat((document.Forms ?? []).SelectMany(f => f?.Databases ?? []))
            .Concat((document.Labels ?? []).SelectMany(l => l?.Databases ?? [])).Where(d => d is not null).Select(d => d.Name), StringComparer.OrdinalIgnoreCase);
        private readonly List<FormObject> _objects = form?.AllObjects().ToList() ?? [];

        private void Error(string code, string message, string? objectId = null, string? actionId = null) =>
            issues.Add(new(IssueSeverity.Error, code, message, form?.Id, objectId, actionId));

        private void Warning(string code, string message, string? objectId = null, string? actionId = null) =>
            issues.Add(new(IssueSeverity.Warning, code, message, form?.Id, objectId, actionId));

        private string ObjectName(FormObject obj) => obj.Name.Length > 0 ? obj.Name : obj.Id;

        public void Run()
        {
            if (form is null) return;
            // Formularentwurf (FO-197)
            foreach (var property in FormCatalog.FormProperties) Value(property, form.Get(property.Key), null, FormStrings.Form_Check_FormPrefix);
            foreach (var key in (form.Properties ?? []).Keys)
                if (FormCatalog.FindFormProperty(key) is null) Warning("form.design.property", F(FormStrings.Form_Check_PropertyUnknown, key, form.Name));
            if (FormAccess.ToInt(form.Get("width")) < 50 || FormAccess.ToInt(form.Get("height")) < 50)
                Error("form.design.size", F(FormStrings.Form_Check_FormSize, form.Name));
            foreach (var (_, binding) in form.AllBindings().Where(b => b.Owner is null))
                if (!FormEvents.FormLevel.Contains(binding.Event))
                    Error("form.event.unknown", F(FormStrings.Form_Check_EventUnknown, binding.Event, form.Name));
            foreach (var port in form.SerialPorts ?? [])
            {
                if (port.Port.Trim().Length == 0) Error("form.design.serial", F(FormStrings.Form_Check_SerialPort, form.Name));
                else if (port.Variable.Length == 0 || !_variables.Contains(port.Variable))
                    Error("form.design.serial", F(FormStrings.Form_Check_SerialVariable, port.Port, port.Variable));
            }

            var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var obj in _objects)
            {
                if (!ids.Add(obj.Id)) Error("form.object.id", F(FormStrings.Form_Check_DuplicateId, obj.Id), obj.Id);
                Object(obj);
            }
            TabOrder();
            foreach (var (owner, binding) in form.AllBindings())
                Actions(binding.Actions ?? [], [], inForm: true, owner: owner is null ? form.Name : ObjectName(owner));
        }

        // ================= Objekte (FO-198, FO-200 … FO-210) =================

        private void Object(FormObject obj)
        {
            var descriptor = FormCatalog.Object(obj.Type);
            if (descriptor is null)
            {
                Error("form.object.type", F(FormStrings.Form_Check_ObjectTypeUnknown, obj.Type, ObjectName(obj)), obj.Id);
                return;
            }
            string prefix = F(FormStrings.Form_Check_ObjectPrefix, ObjectName(obj));
            foreach (var property in descriptor.AllProperties) Value(property, obj.Get(property.Key), obj, prefix);
            foreach (var key in (obj.Properties ?? []).Keys)
                if (descriptor.Find(key) is null) Warning("form.object.property", F(FormStrings.Form_Check_PropertyUnknown, key, ObjectName(obj)), obj.Id);
            foreach (var binding in obj.Events ?? [])
                if (!descriptor.Events.Contains(binding.Event))
                    Error("form.event.unknown", F(FormStrings.Form_Check_EventUnknown, binding.Event, ObjectName(obj)), obj.Id);
            if (FormAccess.ToInt(obj.Get("width")) <= 0 || FormAccess.ToInt(obj.Get("height")) <= 0)
                Error("form.object.size", F(FormStrings.Form_Check_ObjectSize, ObjectName(obj)), obj.Id);
            foreach (var axis in new[] { "X", "Y" })
            {
                if (obj.Get("position" + axis) != "object") continue;
                string reference = obj.Get("position" + axis + "Object");
                if (reference.Length == 0 || reference == obj.Id || !_objects.Any(o => o.Id == reference))
                    Error("form.object.reference", F(FormStrings.Form_Check_PositionReference, ObjectName(obj), reference), obj.Id);
            }
            switch (obj.Type)
            {
                case FormObjectTypes.Button:
                    if (FormAccess.ActionsFor(obj.Events, FormEvents.Click).Count == 0)
                        Warning("form.button.noActions", F(FormStrings.Form_Check_ButtonNoActions, ObjectName(obj)), obj.Id);
                    if (obj.Get("shortcut") is { Length: > 0 } shortcut && !FormShortcuts.TryParse(shortcut, out _, out _))
                        Error("form.button.shortcut", F(FormStrings.Form_Check_ShortcutInvalid, shortcut, ObjectName(obj)), obj.Id);
                    break;
                case FormObjectTypes.EditField or FormObjectTypes.MemoField:
                    if (FormAccess.ToInt(obj.Get("maxLength")) < 0) Error("form.edit.maxLength", F(FormStrings.Form_Check_MaxLength, ObjectName(obj)), obj.Id);
                    if (obj.Get("inputMask") is { Length: > 0 } mask && FormAccess.ToInt(obj.Get("maxLength")) is > 0 and var max
                        && mask.Count(c => c.ToString() == obj.Get("maskCharacter")) > max)
                        Warning("form.edit.mask", F(FormStrings.Form_Check_MaskLonger, ObjectName(obj)), obj.Id);
                    RequireBinding(obj);
                    break;
                case FormObjectTypes.Text:
                    if (obj.Get("caption").Length == 0 && obj.Get("variable").Length == 0)
                        Warning("form.text.empty", F(FormStrings.Form_Check_TextEmpty, ObjectName(obj)), obj.Id);
                    break;
                case FormObjectTypes.Frame:
                    if (FormAccess.IsTrue(obj.Get("showBorder")) && FormAccess.ToInt(obj.Get("lineWidth")) <= 0)
                        Warning("form.frame.lineWidth", F(FormStrings.Form_Check_FrameLine, ObjectName(obj)), obj.Id);
                    break;
                case FormObjectTypes.Picture:
                    if (obj.Get("image").Length == 0 && obj.Get("imageAsset").Length == 0)
                        Warning("form.picture.empty", F(FormStrings.Form_Check_PictureEmpty, ObjectName(obj)), obj.Id);
                    else if (obj.Get("imageAsset") is { Length: > 0 } asset && LabelAssets.Find(document, asset) is null)
                        Error("form.picture.asset", F(FormStrings.Form_Check_AssetUnknown, asset, ObjectName(obj)), obj.Id);
                    break;
                case FormObjectTypes.LabelPreview or FormObjectTypes.PrinterSettings or FormObjectTypes.DataInitialization:
                    Label(obj.Get("label"), obj, null, required: obj.Type == FormObjectTypes.LabelPreview);
                    break;
                case FormObjectTypes.PrintQuantity:
                    if (obj.Get("quantityVariable").Length == 0) Error("form.quantity.variable", F(FormStrings.Form_Check_QuantityVariable, ObjectName(obj)), obj.Id);
                    break;
                case FormObjectTypes.DatabaseTable:
                    if ((obj.Columns ?? []).Count == 0) Warning("form.table.columns", F(FormStrings.Form_Check_TableNoColumns, ObjectName(obj)), obj.Id);
                    foreach (var column in obj.Columns ?? [])
                    {
                        if (column.Field.Trim().Length == 0) Error("form.table.column", F(FormStrings.Form_Check_ColumnNoField, ObjectName(obj)), obj.Id);
                        if (column.Variable is { } v && !_variables.Contains(v)) Error("form.reference.variable", F(FormStrings.Form_Check_VariableUnknown, v, ObjectName(obj)), obj.Id);
                    }
                    break;
                case FormObjectTypes.DatabaseSearch:
                    if (obj.Get("searchField").Length == 0) Warning("form.search.field", F(FormStrings.Form_Check_SearchField, ObjectName(obj)), obj.Id);
                    break;
            }
            if (descriptor.Find("valueSource") is not null)
            {
                var values = FormRun.Lines(obj.Get("values"));
                if (obj.Get("valueSource") == "custom" && values.Count == 0)
                    Warning("form.values.empty", F(FormStrings.Form_Check_ValuesEmpty, ObjectName(obj)), obj.Id);
                if (obj.Get("defaultItem") is { Length: > 0 } item && obj.Get("valueSource") == "custom" && !values.Contains(item, StringComparer.Ordinal))
                    Warning("form.values.default", F(FormStrings.Form_Check_DefaultItem, item, ObjectName(obj)), obj.Id);
                if (!FormAccess.IsTrue(obj.Get("allowDuplicates")) && values.Count != values.Distinct(StringComparer.Ordinal).Count())
                    Warning("form.values.duplicate", F(FormStrings.Form_Check_ValuesDuplicate, ObjectName(obj)), obj.Id);
            }
        }

        private void RequireBinding(FormObject obj)
        {
            if (obj.Get("variable").Length == 0) Warning("form.object.binding", F(FormStrings.Form_Check_NoBinding, ObjectName(obj)), obj.Id);
        }

        /// <summary>Tab-Reihenfolge (FO-199): gleiche Nummern bei fokussierbaren Objekten.</summary>
        private void TabOrder()
        {
            var focusable = _objects.Where(o => FormAccess.IsTrue(o.Get("tabStop")) && FormAccess.ToInt(o.Get("tabOrder")) > 0).ToList();
            foreach (var group in focusable.GroupBy(o => FormAccess.ToInt(o.Get("tabOrder"))).Where(g => g.Count() > 1))
                Warning("form.tabOrder.duplicate", F(FormStrings.Form_Check_TabOrder, group.Key, string.Join(", ", group.Select(ObjectName))), group.First().Id);
        }

        /// <summary>Wert einer Einstellung nach ihrer Art.</summary>
        private void Value(FormProperty property, string value, FormObject? obj, string prefix)
        {
            string? objectId = obj?.Id;
            string name = property.DisplayName;
            if (property.Required && value.Trim().Length == 0)
            {
                Error("form.object.required", F(FormStrings.Form_Check_Required, prefix, name), objectId);
                return;
            }
            if (value.Length == 0) return;
            switch (property.Kind)
            {
                case FormValueKind.Integer when !value.Contains('{', StringComparison.Ordinal) && !int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _):
                case FormValueKind.Number when !double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _):
                    Error("form.object.value", F(FormStrings.Form_Check_NotANumber, prefix, name, value), objectId);
                    break;
                case FormValueKind.Boolean when value is not ("true" or "false") && !value.Contains('{', StringComparison.Ordinal):
                case FormValueKind.Choice when property.Choices is { } choices && !choices.Contains(value, StringComparer.Ordinal) && !value.Contains('{', StringComparison.Ordinal):
                    Error("form.object.value", F(FormStrings.Form_Check_ChoiceInvalid, prefix, name, value), objectId);
                    break;
                case FormValueKind.Color when !LabelColor.TryParse(value, out _):
                    Error("form.object.value", F(FormStrings.Form_Check_ColorInvalid, prefix, name, value), objectId);
                    break;
                case FormValueKind.Variable when !_variables.Contains(value):
                    Error("form.reference.variable", F(FormStrings.Form_Check_VariableUnknown, value, prefix), objectId);
                    break;
                case FormValueKind.VariableList:
                    foreach (var v in FormRun.Names(value).Where(v => !_variables.Contains(v)))
                        Error("form.reference.variable", F(FormStrings.Form_Check_VariableUnknown, v, prefix), objectId);
                    break;
                case FormValueKind.Database when !_databases.Contains(value):
                    Error("form.reference.database", F(FormStrings.Form_Check_DatabaseUnknown, value, prefix), objectId);
                    break;
                case FormValueKind.Form when !(document.Forms ?? []).Any(f => string.Equals(f.Id, value, StringComparison.OrdinalIgnoreCase)):
                    Error("form.reference.form", F(FormStrings.Form_Check_FormUnknown, value, prefix), objectId);
                    break;
                case FormValueKind.Object when form is not null && !_objects.Any(o => string.Equals(o.Id, value, StringComparison.OrdinalIgnoreCase)):
                    Error("form.reference.object", F(FormStrings.Form_Check_ObjectUnknown, value, prefix), objectId);
                    break;
                case FormValueKind.Template or FormValueKind.File or FormValueKind.Printer or FormValueKind.Folder:
                    Placeholders(value, prefix, objectId, null);
                    break;
            }
        }

        private void Placeholders(string value, string prefix, string? objectId, string? actionId)
        {
            if (!value.Contains('{', StringComparison.Ordinal)) return;
            var template = Template.Parse(value);
            if (template.Error is { } syntax)
            {
                Error("form.placeholder", F(FormStrings.Form_Check_Placeholder, prefix, syntax), objectId, actionId);
                return;
            }
            foreach (var name in template.ReferencedNames)
            {
                if (_variables.Contains(name)) continue;
                int dot = name.IndexOf('.');
                if (dot > 0 && _databases.Contains(name[..dot])) continue;
                Error("form.placeholder", F(FormStrings.Form_Check_Placeholder, prefix, F(Strings.Core_Template_UnknownName, name)), objectId, actionId);
            }
        }

        private void Label(string reference, FormObject? obj, FormAction? action, bool required)
        {
            if (reference.Length == 0)
            {
                if (required) Error("form.reference.label", F(FormStrings.Form_Check_LabelMissing, obj is null ? FormRun.NameOf(action!) : ObjectName(obj)), obj?.Id, action?.Id);
                return;
            }
            if (reference.Contains('{', StringComparison.Ordinal)) return;
            if ((document.Labels ?? []).Any(l => string.Equals(l.Id, reference, StringComparison.OrdinalIgnoreCase) || string.Equals(l.Name, reference, StringComparison.OrdinalIgnoreCase))) return;
            if (!reference.EndsWith(Format.LabelFile.Extension, StringComparison.OrdinalIgnoreCase))
                Error("form.reference.label", F(FormStrings.Form_Check_LabelUnknown, reference), obj?.Id, action?.Id);
        }

        // ================= Aktionen =================

        public void Actions(IReadOnlyList<FormAction> actions, List<FormAction> parents, bool inForm, string owner)
        {
            foreach (var action in actions)
            {
                if (action is null) continue;
                Action(action, parents, inForm, owner);
                parents.Add(action);
                Actions(action.Actions ?? [], parents, inForm, owner);
                parents.RemoveAt(parents.Count - 1);
            }
        }

        private void Action(FormAction action, List<FormAction> parents, bool inForm, string owner)
        {
            string name = FormRun.NameOf(action);
            var descriptor = FormCatalog.Action(action.Type);
            if (descriptor is null)
            {
                Error("form.action.type", F(FormStrings.Form_Check_ActionTypeUnknown, action.Type, owner), null, action.Id);
                return;
            }
            if (descriptor.Flags.HasFlag(FormActionFlags.FormOnly) && !inForm)
                Error("form.action.formOnly", F(FormStrings.Form_Check_FormOnly, name, owner), null, action.Id);
            if (descriptor.Flags.HasFlag(FormActionFlags.RequiresOpenLabel) && !parents.Any(p => p.Type == FormActionTypes.OpenLabel))
                Error("form.action.openLabel", F(FormStrings.Form_Check_RequiresOpenLabel, name), null, action.Id);
            if (descriptor.Flags.HasFlag(FormActionFlags.Internal) && (parents.Count == 0 || parents[^1].Type != FormActionTypes.Try))
                Error("form.action.branch", F(FormStrings.Form_Check_BranchOutsideTry, name), null, action.Id);
            if (!descriptor.IsContainer && (action.Actions?.Count ?? 0) > 0)
                Error("form.action.children", F(FormStrings.Form_Check_NotContainer, name), null, action.Id);
            if (action.Type == FormActionTypes.ForEachDataBlock && !parents.Any(p => p.Type == FormActionTypes.UseDataFilter))
                Error("form.action.filter", F(FormStrings.Form_Check_RequiresFilter, name), null, action.Id);
            if (action.ErrorVariable is { } errorVariable && !_variables.Contains(errorVariable))
                Error("form.reference.variable", F(FormStrings.Form_Check_VariableUnknown, errorVariable, name), null, action.Id);
            if (action.Condition is { } condition && FormulaEngines.Current is { } engine
                && FormRun.ScriptLanguageOf(form?.ScriptLanguage) is null)
            {
                var known = _variables.Concat(_databases).ToList();
                var check = engine.Check(condition, known);
                if (check.Error is { } error) Error("form.action.condition", F(FormStrings.Form_Check_Condition, name, error), null, action.Id);
            }
            string prefix = name;
            foreach (var parameter in descriptor.Parameters)
            {
                string value = action.Get(parameter.Key);
                if (parameter.Kind == FormValueKind.Label)
                {
                    if (parameter.Required && value.Length == 0) Error("form.action.required", F(FormStrings.Form_Check_Required, prefix, parameter.DisplayName), null, action.Id);
                    else Label(value, null, action, required: false);
                    continue;
                }
                if (parameter.Kind == FormValueKind.Object && !inForm) continue;
                if (parameter.Kind is FormValueKind.Template or FormValueKind.File or FormValueKind.Printer or FormValueKind.Folder)
                {
                    if (parameter.Required && value.Trim().Length == 0)
                        Error("form.action.required", F(FormStrings.Form_Check_Required, prefix, parameter.DisplayName), null, action.Id);
                    Placeholders(value, prefix, null, action.Id);
                    continue;
                }
                int before = issues.Count;
                Value(parameter, value, null, prefix);
                for (int i = before; i < issues.Count; i++) issues[i] = issues[i] with { ActionId = action.Id };
            }
            foreach (var key in (action.Parameters ?? []).Keys)
                if (descriptor.Find(key) is null) Warning("form.action.parameter", F(FormStrings.Form_Check_ParameterUnknown, key, name), null, action.Id);
            if (action.Type == FormActionTypes.ExecuteScript && action.Get("scriptLanguage") == "formula" && FormulaEngines.Current is { } formulas)
            {
                var check = formulas.Check(action.Get("script"), _variables.Concat(_databases).ToList());
                if (check.Error is { } error) Error("form.action.script", F(FormStrings.Form_Check_Condition, name, error), null, action.Id);
            }
            var branches = action.Actions ?? [];
            if (action.Type == FormActionTypes.Try
                && (branches.Count != 2 || branches[0].Type != FormActionTypes.TryDo || branches[1].Type != FormActionTypes.TryOnError))
                Error("form.action.branch", F(FormStrings.Form_Check_TryBranches, name), null, action.Id);
        }
    }
}
