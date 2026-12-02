// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Forms;
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

/// <summary>
/// Formulare und Aktionen → Katalog der Formulare von Plakette (B16, <see cref="FormCatalog"/>): Objektarten,
/// gemeinsame und eigene Einstellungen, Ereignisse, Aktionsarten mit Parametern. Nichts wird ausgeführt; Bedingungen und
/// Skripte bleiben in der Sprache der Quelle (Plakette übersetzt sie zur Laufzeit, B8). Was der Katalog nicht kennt, steht
/// im Bericht und als Rohdaten unter <c>x-nicelabel</c>.
/// </summary>
internal static partial class PlaketteMapper
{
    /// <summary>Objektarten der Quelle → <see cref="FormObjectTypes"/>.</summary>
    private static readonly Dictionary<string, string> FormObjectTypeMap = new(StringComparer.Ordinal)
    {
        ["Text"] = FormObjectTypes.Text,
        ["FormText"] = FormObjectTypes.Text,
        ["EditField"] = FormObjectTypes.EditField,
        ["MemoField"] = FormObjectTypes.MemoField,
        ["Frame"] = FormObjectTypes.Frame,
        ["Button"] = FormObjectTypes.Button,
        ["ButtonGroup"] = FormObjectTypes.ButtonGroup,
        ["Picture"] = FormObjectTypes.Picture,
        ["ComboBox"] = FormObjectTypes.ComboBox,
        ["ListBox"] = FormObjectTypes.ListBox,
        ["RadioGroup"] = FormObjectTypes.RadioGroup,
        ["CheckBox"] = FormObjectTypes.CheckBox,
        ["PromptControl"] = FormObjectTypes.DataInitialization,
        ["Preview"] = FormObjectTypes.LabelPreview,
        ["PrinterSettings"] = FormObjectTypes.PrinterSettings,
        ["FormPrintQuantity"] = FormObjectTypes.PrintQuantity,
        ["Table"] = FormObjectTypes.DatabaseTable,
        ["DBNavigator"] = FormObjectTypes.DatabaseNavigator,
        ["DBSearch"] = FormObjectTypes.DatabaseSearch,
        ["SolutionItemReferenceCollectionWrapper-Form"] = FormObjectTypes.Group,
    };

    /// <summary>Aktionsarten der Quelle → <see cref="FormActionTypes"/>.</summary>
    private static readonly Dictionary<string, string> FormActionTypeMap = new(StringComparer.Ordinal)
    {
        ["OpenFormatAction"] = FormActionTypes.OpenLabel,
        ["PrintFormatAction"] = FormActionTypes.PrintLabel,
        ["SetPrinterAction"] = FormActionTypes.SetPrinter,
        ["SetPrinterPortAction"] = FormActionTypes.RedirectToFile,
        ["DefinePrinterSettingsAction"] = FormActionTypes.DefinePrinterSettings,
        ["StoreFormatAction"] = FormActionTypes.StoreLabel,
        ["OpenProgramAction"] = FormActionTypes.OpenDocument,
        ["MessageBoxAction"] = FormActionTypes.Message,
        ["SetPrintJobNameAction"] = FormActionTypes.SetPrintJobName,
        ["ExecuteScriptAction"] = FormActionTypes.ExecuteScript,
        ["SetVariableAction"] = FormActionTypes.SetVariable,
        ["ClearVariablesAction"] = FormActionTypes.ClearVariables,
        ["StringManipulationAction"] = FormActionTypes.StringManipulation,
        ["LoadVariableDataAction"] = FormActionTypes.LoadVariableData,
        ["SaveVariableDataAction"] = FormActionTypes.SaveVariableData,
        ["SetPrintParameterAction"] = FormActionTypes.SetPrintParameter,
        ["PrintPdfDocumentAction"] = FormActionTypes.PrintPdf,
        ["RedirectPrintingToPdfAction"] = FormActionTypes.RedirectToPdf,
        ["PreviewFormatAction"] = FormActionTypes.PreviewLabel,
        ["GetFormatInformationAction"] = FormActionTypes.GetLabelInfo,
        ["CreateLabelVariantAction"] = FormActionTypes.CreateLabelVariant,
        ["SessionPrintAction"] = FormActionTypes.SessionPrint,
        ["PrinterStatusAction"] = FormActionTypes.PrinterStatus,
        ["SendCustomCommands"] = FormActionTypes.SendCustomCommands,
        ["SendCustomCommandsAction"] = FormActionTypes.SendCustomCommands,
        ["SendDataToPrinterAction"] = FormActionTypes.SendDataToPrinter,
        ["SendDataToTcpIPPortAction"] = FormActionTypes.SendTcp,
        ["SendDataToHttpAction"] = FormActionTypes.HttpRequest,
        ["WebServiceAction"] = FormActionTypes.WebService,
        ["WriteDataToSerialPortAction"] = FormActionTypes.SendSerial,
        ["ReadDataFromSerialPortAction"] = FormActionTypes.ReadSerial,
        ["ExecuteSqlStatementAction"] = FormActionTypes.ExecuteSql,
        ["DatabaseTriggerExecuteSqlStatementAction"] = FormActionTypes.ExecuteTriggerSql,
        ["ReadDataFromFileAction"] = FormActionTypes.ReadFile,
        ["SaveDataToFileAction"] = FormActionTypes.SaveFile,
        ["DeleteFileAction"] = FormActionTypes.DeleteFile,
        ["RunCommandFile"] = FormActionTypes.RunCommandFile,
        ["RunOracleXmlCommandFile"] = FormActionTypes.RunCommandFile,
        ["RunSapAiiXmlCommandFile"] = FormActionTypes.RunCommandFile,
        ["XmlTransformationAction"] = FormActionTypes.XmlTransform,
        ["DataExtractionAction"] = FormActionTypes.UseDataFilter,
        ["ForEachFilterDataBlockAction"] = FormActionTypes.ForEachDataBlock,
        ["ForEachRecordAction"] = FormActionTypes.ForEachRecord,
        ["ForLoopAction"] = FormActionTypes.ForLoop,
        ["GroupAction"] = FormActionTypes.Group,
        ["TryAction"] = FormActionTypes.Try,
        ["TryDoAction"] = FormActionTypes.TryDo,
        ["TryOnErrorAction"] = FormActionTypes.TryOnError,
        ["GetSelectedDatabaseRecordAction"] = FormActionTypes.GetSelectedTableRow,
        ["SelectDatabaseRecordAction"] = FormActionTypes.SelectTableRow,
        ["ForEveryRecordAction"] = FormActionTypes.ForEveryTableRecord,
        ["MoveFocusAction"] = FormActionTypes.MoveFocus,
        ["OpenAnotherFormAction"] = FormActionTypes.OpenForm,
        ["RefreshDatabaseAction"] = FormActionTypes.RefreshTable,
        ["TranslateFormAction"] = FormActionTypes.TranslateForm,
        ["QuitAction"] = FormActionTypes.Quit,
        ["BrowseForFile"] = FormActionTypes.BrowseFile,
        ["SetObjectPropertyAction"] = FormActionTypes.SetObjectProperty,
        ["ImportIntoDatabaseAction"] = FormActionTypes.ImportIntoTable,
    };

    /// <summary>Ereignisse der Objekte (<c>EventType</c>) → <see cref="FormEvents"/>.</summary>
    private static string? ObjectEvent(string raw) => raw switch
    {
        "1" or "OnClick" => FormEvents.Click,
        "2" or "OnChange" => FormEvents.Change,
        "3" or "OnFocus" => FormEvents.Focus,
        "4" or "OnExit" => FormEvents.Leave,
        "5" or "OnMouseEnter" => FormEvents.MouseEnter,
        "6" or "OnMouseLeave" => FormEvents.MouseLeave,
        "7" or "OnSelectionChange" => FormEvents.SelectionChanged,
        _ => null,
    };

    /// <summary>Ereignisse des Formulars (<c>FormEvents</c>) → <see cref="FormEvents"/>.</summary>
    private static string? FormLevelEvent(string element) => element switch
    {
        "LoadActions" or "OnFormLoad" or "OnLoad" => FormEvents.Loaded,
        "CloseActions" or "OnFormClose" or "OnClose" => FormEvents.Closing,
        "TimerActions" or "OnTimer" => FormEvents.Timer,
        "InactivityActions" or "OnInactivity" => FormEvents.Inactivity,
        _ => null,
    };

    internal static string? ObjectEventName(string raw) => ObjectEvent(raw);

    internal static string? FormObjectTypeOf(string type) => FormObjectTypeMap.GetValueOrDefault(type);

    internal static string? FormActionTypeOf(string type) => FormActionTypeMap.GetValueOrDefault(type);

    internal static string? FileNameOf(string? path) => FileName(path);

    /// <summary>Vergibt die Kennungen der Formulare vorab (Etiketten verweisen auf Druckformulare).</summary>
    private static void PlanForms(MapContext ctx, N.ImportedDocument source)
    {
        for (var i = 0; i < source.Forms.Count; i++)
            if (source.Forms[i].Id is { } fid && fid != Guid.Empty)
                ctx.FormIds.TryAdd(fid, "form-" + (i + 1).ToString(CultureInfo.InvariantCulture));
    }

    /// <summary>Ein Formular der Quelle als Formular von Plakette (Spezifikation 0.2 §4.6, B16).</summary>
    private static void MapForm(MapContext ctx, N.ImportedDocument source, N.Form form, int index, List<DatabaseSource> solutionDatabases)
    {
        var id = "form-" + (index + 1).ToString(CultureInfo.InvariantCulture);
        var at = string.IsNullOrEmpty(form.EntryName) ? source.FileName : form.EntryName;
        var target = new P.FormDefinition { Id = id, Name = form.Name };
        var map = new FormMap(ctx, target, at);

        // Datenbanken: die des Formulars und die der Lösung
        var formScope = NewSolutionScope(ctx, form.Name, at);
        MapData(formScope, form.DataSources);
        foreach (var v in formScope.Target.Variables) AddSolutionVariable(ctx, v);
        target.Databases.AddRange(formScope.Target.Databases);
        foreach (var db in solutionDatabases.Where(d => !target.Databases.Any(x => string.Equals(x.Name, d.Name, StringComparison.OrdinalIgnoreCase))))
            target.Databases.Add(CloneDatabase(db));
        foreach (var f in formScope.Target.Functions)
            ctx.Missing("form.function", at, null, form.Name, f.Name);

        // Kennungen der Objekte vorab (relative Lage, Aktionen auf Objekte)
        foreach (var o in form.Objects) map.ObjectId(o);

        MapFormProperties(map, form);
        var language = FormScriptLanguage(form);
        target.ScriptLanguage = language;

        foreach (var o in form.Objects) target.Objects.Add(map.Object(o));
        foreach (var ev in form.Events)
        {
            var name = FormLevelEvent(ev.EventType);
            if (ev.IntervalMs is { } ms && name == FormEvents.Timer) map.SetForm("timerInterval", ms.ToString(CultureInfo.InvariantCulture));
            if (ev.IntervalMs is { } ims && name == FormEvents.Inactivity) map.SetForm("inactivitySeconds", Math.Max(1, ims / 1000).ToString(CultureInfo.InvariantCulture));
            if (ev.Actions.Count == 0) continue;
            if (name is null)
            {
                ctx.Missing("form.event.unsupported", at, null, form.Name, ev.EventType);
                continue;
            }
            target.Events.Add(map.Binding(name, ev.Actions, inForm: true));
        }

        var raw = new RawBag()
            .Add("id", form.Id?.ToString())
            .Add("designWidth", form.Width)
            .Add("designHeight", form.Height)
            .AddIf("scriptType", form.ScriptType.ToString(), N.ScriptType.Unknown.ToString())
            .Add("properties", map.UnmappedForm.Count == 0 ? null : map.UnmappedForm)
            .Add("other", form.Other.Count == 0 ? null : form.Other);
        MapContext.SetRaw(() => target.Extra, x => target.Extra = x, raw);
        ctx.Document.Forms.Add(target);
        ctx.Taken("form.mapped", at, null, form.Name, MapContext.Num(target.AllObjects().Count()), MapContext.Num(map.ActionCount));
        if (language is "python" or "vbscript" && map.Scripts > 0)
            ctx.Approx("form.script", at, null, form.Name, language, MapContext.Num(map.Scripts));
        foreach (var e in map.External.GroupBy(x => x, StringComparer.Ordinal))
            ctx.Approx("form.action.external", at, null, form.Name, e.Key, MapContext.Num(e.Count()));
        if (form.Other.Count > 0) ctx.Missing("form.other", at, null, form.Name, string.Join(", ", form.Other.Select(o => o.Element)));
    }

    /// <summary>
    /// Was die Formularprüfung von B16 als Fehler meldet und noch nicht im Bericht steht, wird mit Objekt- bzw.
    /// Aktionskennung als nicht übernommen gemeldet (z. B. Druckformulare, deren Bindungen ZD3 erst zur Laufzeit setzt).
    /// </summary>
    private static void ReportFormChecks(MapContext ctx, string location)
    {
        var doc = ctx.Document;
        if (doc.Forms.Count == 0 && !doc.Labels.SelectMany(l => l.Variables).Concat(doc.SolutionVariables).Any(v => v.OnChange.Count > 0)) return;
        var reported = new HashSet<(string?, string)>();
        foreach (var issue in FormValidator.Validate(doc).Where(i => i.Severity == Plakette.Core.Format.IssueSeverity.Error))
        {
            var id = issue.ActionId ?? issue.ObjectId;
            if (!reported.Add((id, issue.Code))) continue;
            var form = doc.Forms.FirstOrDefault(f => f.Id == issue.FormId)?.Name ?? "";
            ctx.Missing("form.check", location, id, issue.Code, form);
        }
    }

    /// <summary>Skriptsprache des Formulars (VBScript 1, Python 2; ohne Angabe gilt Python).</summary>
    private static string? FormScriptLanguage(N.Form form) => form.ScriptType switch
    {
        N.ScriptType.VBScript => "vbscript",
        N.ScriptType.Python => "python",
        N.ScriptType.Unknown when FormActions(form).Any(a => a.Parameters?.Child("ConditionWithReferences") is not null || a.Parameters?.Child("Condition") is not null || a.Script is not null) => "python",
        _ => null,
    };

    private static IEnumerable<N.FormAction> FormActions(N.Form form) =>
        form.Objects.SelectMany(o => o.Events).Concat(form.Events).SelectMany(e => e.Actions).SelectMany(FlattenActions);

    private static IEnumerable<N.FormAction> FlattenActions(N.FormAction a) => new[] { a }.Concat(a.Actions.SelectMany(FlattenActions));

    /// <summary>Einstellungen des Formulars (<c>General</c>, <c>Window</c>).</summary>
    private static void MapFormProperties(FormMap map, N.Form form)
    {
        var g = form.General;
        if (g?.Child("Password")?.Value is not null || g?.Child("LockPassword")?.Value is not null)
            map.Context.Missing("form.password", map.Location, null, form.Name);
        map.SetForm("programVersion", g?.Child("ProgramVersion")?.Value?.Trim());
        map.SetForm("fileVersion", FormInt(g?.Child("FileVersion")));
        map.SetForm("enterAsTab", FormBool(g?.Child("UseEnterAsTab")));
        map.SetForm("targetPlatform", g?.Child("Platform")?.Value is { } platform ? (platform.Equals("Windows", StringComparison.OrdinalIgnoreCase) ? "windows" : "any") : null);
        map.SetForm("directPrint", FormBool(g?.Child("DirectPrint")));
        map.SetForm("showTitleBar", FormBool(g?.Child("ShowTitleBar")));
        map.SetForm("allowClose", FormBool(g?.Child("AllowClosingWindow")));
        map.SetForm("allowResize", FormBool(g?.Child("AllowResizingWindow")));
        if (g?.Child("Description") is { } description && map.Target is { } formTarget) formTarget.Description = map.Data(description, template: false) ?? "";
        if (g?.Child("DistributedPrint") is { } distributed) map.UnmappedForm["DistributedPrint"] = distributed;
        foreach (var c in g?.Children ?? [])
            if (c.Element is not ("IsLocked" or "Password" or "LockPassword" or "ProgramVersion" or "FileVersion" or "UseEnterAsTab" or "Platform"
                or "DirectPrint" or "ShowTitleBar" or "AllowClosingWindow" or "AllowResizingWindow" or "Description" or "DistributedPrint"))
                map.UnmappedForm["General." + c.Element] = c;

        var w = form.Window;
        map.SetForm("windowPosition", w?.Child("Position")?.Value switch { "1" => "screenCenter", "2" => "desktopCenter", "0" => "defined", _ => null });
        map.SetForm("windowState", w?.Child("State")?.Value switch { "1" => "maximized", "0" => "normal", _ => null });
        map.SetForm("left", FormInt(w?.Child("Left")));
        map.SetForm("top", FormInt(w?.Child("Top")));
        var width = FormInt(w?.Child("Width")) ?? (form.Width > 0 ? Math.Round(form.Width).ToString(CultureInfo.InvariantCulture) : null);
        var height = FormInt(w?.Child("Height")) ?? (form.Height > 0 ? Math.Round(form.Height).ToString(CultureInfo.InvariantCulture) : null);
        map.SetForm("width", width);
        map.SetForm("height", height);
        if (w?.Child("Caption") is { } caption) map.SetForm("title", map.Data(caption, template: true));
        var bg = w?.Child("Background");
        map.SetForm("backgroundColor", FormColor(bg?.Child("Color")?.Value));
        if (bg?.Child("Picture") is { } picture)
        {
            map.SetForm("showBackgroundImage", FormBool(picture.Child("IsEnabled")));
            map.SetForm("backgroundStyle", picture.Child("Style")?.Value switch { "1" => "tile", "2" => "fill", "3" => "uniform", "0" => "center", _ => null });
            if (picture.Child("EmbeddedGraphicContents")?.Child("Base64StringValue")?.Binary is { } blob)
                map.SetForm("backgroundAsset", P.LabelAssets.Add(map.Context.Document, blob.Data, MediaTypeOf(blob.DetectedFormat), FileName(picture.Child("FileName")?.Value)));
            else if (picture.Child("FileName")?.Value is { Length: > 0 } file)
                map.SetForm("backgroundImage", Template.Escape(LinkedPath(file)));
        }
        map.SetForm("scrollMinWidth", FormInt(w?.Child("ShowScrollbarsMinimumWidth")));
        map.SetForm("scrollMinHeight", FormInt(w?.Child("ShowScrollbarsMinimumHeight")));
        foreach (var c in w?.Children ?? [])
            if (c.Element is not ("Position" or "State" or "Left" or "Top" or "Width" or "Height" or "Caption" or "Background" or "ShowScrollbarsMinimumWidth" or "ShowScrollbarsMinimumHeight"))
                map.UnmappedForm["Window." + c.Element] = c;
    }

    // ------------------------------------------------------------ Werte der Quelle

    /// <summary>Ja/nein der Quelle (<c>True</c>/<c>False</c>) → <c>true</c>/<c>false</c>.</summary>
    internal static string? FormBool(N.StructureNode? n) => n?.Value is { } v && bool.TryParse(v.Trim(), out var b) ? (b ? "true" : "false") : null;

    /// <summary>Zahl der Quelle → ganze Zahl (invariant).</summary>
    internal static string? FormInt(N.StructureNode? n) =>
        n?.Value is { } v && double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d)
            ? ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture) : null;

    /// <summary>Farbe der Quelle (AARRGGBB) → <c>#RRGGBB</c> bzw. <c>#AARRGGBB</c>; ganz durchsichtig und Ungültiges → null.</summary>
    internal static string? FormColor(string? aarrggbb)
    {
        if (string.IsNullOrEmpty(aarrggbb)) return null;
        var hex = aarrggbb.Trim().TrimStart('#');
        if (hex.Length == 6) hex = "FF" + hex;
        if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var argb)) return null;
        if ((argb >> 24) == 0) return null;
        return (argb >> 24) == 0xFF ? "#" + hex[2..].ToUpperInvariant() : "#" + hex.ToUpperInvariant();
    }

    /// <summary>Lösungsvariablen (Formulare) als Datenquellen der Datei: volle Abbildung über einen eigenen Namensraum.</summary>
    private static List<DatabaseSource> MapSolutionData(MapContext ctx, N.ImportedDocument source)
    {
        var scope = NewSolutionScope(ctx, source.Solution.Name, source.FileName);
        MapData(scope, source.DataSources);
        foreach (var v in scope.Target.Variables) AddSolutionVariable(ctx, v);
        // Formular-Variablen aus .xff (Sondersammlung „Variables/…“)
        foreach (var form in source.Forms)
            foreach (var s in form.DataSources.Special.Where(s => s.Collection.StartsWith("Variables/", StringComparison.Ordinal) && !string.IsNullOrEmpty(s.Name)))
            {
                var v = new PromptVariable { Name = LabelScope.Sanitize(s.Name, "Variable") };
                MapContext.SetRaw(() => v.Extra, x => v.Extra = x, new RawBag().Add("structure", s.Structure).Add("kind", s.TypeName));
                if (AddSolutionVariable(ctx, v)) ctx.Approx("form.variable", form.EntryName, null, v.Name);
            }
        foreach (var f in scope.Target.Functions)
            ctx.Missing("form.function", source.FileName, null, source.Solution.Name, f.Name);
        return scope.Target.Databases;
    }

    private static DatabaseSource CloneDatabase(DatabaseSource db) =>
        System.Text.Json.JsonSerializer.Deserialize<DatabaseSource>(System.Text.Json.JsonSerializer.Serialize(db))!;

    private static LabelScope NewSolutionScope(MapContext ctx, string name, string location) =>
        new(ctx, new N.Label { Name = name }, new P.LabelDefinition { Name = name }, location);

    private static bool AddSolutionVariable(MapContext ctx, Variable v)
    {
        if (ctx.Document.SolutionVariables.Any(x => string.Equals(x.Name, v.Name, StringComparison.OrdinalIgnoreCase))) return false;
        ctx.Document.SolutionVariables.Add(v);
        return true;
    }

    /// <summary>Aktionen „bei Änderung“ einer Variablen (<c>Actions</c>) → <see cref="Variable.OnChange"/>.</summary>
    private static List<P.FormAction> VariableActions(MapContext ctx, List<N.StructureNode> actions, string variable, string at)
    {
        var map = new FormMap(ctx, null, at);
        var list = actions.Select(FormActionFromStructure).Select(a => map.Action(a, inForm: false, depth: 0)).ToList();
        foreach (var e in map.External.GroupBy(x => x, StringComparer.Ordinal))
            ctx.Approx("form.action.external", at, null, variable, e.Key, MapContext.Num(e.Count()));
        return list;
    }

    /// <summary>Aktion aus einer Struktur (Aktionen an Variablen).</summary>
    private static N.FormAction FormActionFromStructure(N.StructureNode n)
    {
        var copy = new N.StructureNode
        {
            Element = n.Element,
            Type = n.Type,
            Children = n.Children?.Where(c => c.Element is not ("Actions" or "ExpandedGroups" or "EditorHeights")).ToList(),
        };
        var script = n.Child("ScriptWithReferences") ?? n.Child("Script");
        return new N.FormAction
        {
            TypeName = n.Type ?? n.Element,
            Name = n.Child("Name")?.Value,
            Script = script?.Value,
            ScriptType = Enum.TryParse<N.ScriptType>(n.Child("ScriptType")?.Value, out var st) ? st : null,
            Actions = n.Child("Actions")?.Children?.Select(FormActionFromStructure).ToList() ?? [],
            Parameters = copy,
        };
    }
}
