// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Forms;
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

/// <summary>
/// Abbildung eines Formulars bzw. der Aktionen einer Variablen auf den Katalog von B16: Werte der Quelle (Datenwerte,
/// Verweise, Farben, Aufzählungen) werden zu Einstellungen und Parametern als Text; nur Werte, die der Katalog erlaubt.
/// </summary>
internal sealed class FormMap
{
    /// <summary>Art der Umwandlung eines Werts der Quelle.</summary>
    private enum Conv { Bool, Int, Text, Template, Variable, Label, Form, Object, Database, Color }

    private readonly Dictionary<N.FormObject, string> _objectIds = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Guid, string> _objectsBySource = [];
    private readonly Dictionary<string, string> _objectsByName = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _usedObjectIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _tableByDatabase = new(StringComparer.OrdinalIgnoreCase);
    private HashSet<string>? _variables;

    internal FormMap(MapContext context, P.FormDefinition? target, string location)
    {
        Context = context;
        Target = target;
        Location = location;
    }

    internal MapContext Context { get; }

    /// <summary>Das Formular; null bei Aktionen an Variablen.</summary>
    internal P.FormDefinition? Target { get; }

    internal string Location { get; }

    /// <summary>Nicht abgebildete Einstellungen des Formulars (Rohdaten).</summary>
    internal Dictionary<string, N.StructureNode> UnmappedForm { get; } = new(StringComparer.Ordinal);

    /// <summary>Anzahl der abgebildeten Aktionen.</summary>
    internal int ActionCount { get; private set; }

    /// <summary>Anzahl der Bedingungen und Skripte in der Sprache der Quelle.</summary>
    internal int Scripts { get; private set; }

    /// <summary>Arten der Aktionen mit Wirkung nach außen (Richtlinie von B16).</summary>
    internal List<string> External { get; } = [];

    private string Owner => Target?.Name ?? Location;

    private HashSet<string> Variables => _variables ??= new(SolutionOps.VariableNames(Context.Document), StringComparer.OrdinalIgnoreCase);

    // ------------------------------------------------------------ Kennungen

    /// <summary>Kennung eines Formularobjekts (aus der Quell-Id, eindeutig im Formular).</summary>
    internal string ObjectId(N.FormObject o)
    {
        if (_objectIds.TryGetValue(o, out var known)) return known;
        var id = o.Id is { } g && g != Guid.Empty ? g.ToString("N")[..8] : "o" + (_objectIds.Count + 1).ToString(CultureInfo.InvariantCulture);
        for (var n = 2; !_usedObjectIds.Add(id); n++) id = id.Split('-')[0] + "-" + n.ToString(CultureInfo.InvariantCulture);
        _objectIds[o] = id;
        if (o.Id is { } sid && sid != Guid.Empty) _objectsBySource.TryAdd(sid, id);
        if (!string.IsNullOrEmpty(o.Name)) _objectsByName.TryAdd(o.Name, id);
        return id;
    }

    // ------------------------------------------------------------ Formular

    /// <summary>Setzt eine Einstellung des Formulars, wenn der Katalog den Wert erlaubt.</summary>
    internal void SetForm(string key, string? value)
    {
        if (Target is null || value is null) return;
        var property = FormCatalog.FindFormProperty(key);
        if (property is null || !Valid(property, value)) return;
        Target.Properties[key] = value;
    }

    private static bool Valid(FormProperty property, string value) => property.Kind switch
    {
        FormValueKind.Boolean => value is "true" or "false",
        FormValueKind.Integer => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out _),
        FormValueKind.Number => double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
        FormValueKind.Choice => property.Choices?.Contains(value, StringComparer.Ordinal) ?? true,
        FormValueKind.Color => P.LabelColor.TryParse(value, out _),
        _ => true,
    };

    // ------------------------------------------------------------ Werte der Quelle

    /// <summary>
    /// Datenwert der Quelle (<c>DataValue</c>/<c>ExtendedDataValue</c>: fester Wert oder Datenquelle) bzw. einfacher Text.
    /// Bei <paramref name="template"/> wird ein fester Text maskiert und eine Datenquelle zu <c>{Name}</c>.
    /// </summary>
    internal string? Data(N.StructureNode? n, bool template)
    {
        if (n is null) return null;
        if (n.Child("DataSourceReference")?.Reference is { } source)
        {
            var name = SourceName(source);
            return name is null ? null : template ? "{" + name + "}" : name;
        }
        if (n.Child("FixedValue") is { } fixedValue)
        {
            var text = FixedText(fixedValue) ?? "";
            if (!template) return text;
            var result = Template.Escape(text);
            // ExtendedDataValue: eingebettete Datenquellen [Name] → {Name}
            foreach (var r in n.Child("DataSourceReferences")?.Children?.Select(c => c.Reference).OfType<N.Ref>() ?? [])
                if (r.Name is { } original && SourceName(r) is { } mapped)
                    result = result.Replace("[" + Template.Escape(original) + "]", "{" + mapped + "}", StringComparison.Ordinal);
            return result;
        }
        if (n.Children is null) return n.Value is null ? null : template ? Template.Escape(n.Value) : n.Value;
        return null;
    }

    private static string? FixedText(N.StructureNode fixedValue)
    {
        if (fixedValue.Children is null) return fixedValue.Value;
        foreach (var name in new[] { "StringValue", "Int32Value", "DoubleValue", "BooleanValue", "UserValue", "NonMaskedValue" })
            if (fixedValue.Child(name)?.Value is { } v) return v;
        return fixedValue.Children.FirstOrDefault(c => c.Children is null && c.Value is not null)?.Value;
    }

    /// <summary>Name einer Datenquelle (Variable, Funktion, Datenbankfeld) zu einem Verweis; null (gemeldet), wenn sie fehlt.</summary>
    private string? SourceName(N.Ref r)
    {
        if (Context.DataSourceNames.TryGetValue(r.Id, out var name)) return name;
        if (r.Name is not null && r.Kind is N.RefTargetKind.Variable or N.RefTargetKind.SpecialDataSource or N.RefTargetKind.Function)
        {
            var sanitized = LabelScope.Sanitize(r.Name, "Variable");
            if (Variables.Contains(sanitized)) return sanitized;
        }
        Context.Missing("reference.unresolved", Location, null, r.Name ?? r.Id.ToString(), r.Kind.ToString());
        return null;
    }

    /// <summary>Verweis (Knoten mit <c>Id</c>) oder Datenwert mit Datenquelle.</summary>
    private static N.Ref? RefOf(N.StructureNode? n) => n?.Reference ?? n?.Child("DataSourceReference")?.Reference;

    private string? Convert(N.StructureNode? n, Conv conv)
    {
        if (n is null) return null;
        switch (conv)
        {
            case Conv.Bool:
                return PlaketteMapper.FormBool(n);
            case Conv.Int:
                return PlaketteMapper.FormInt(n) ?? (Data(n, template: false) is { } i && double.TryParse(i, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)
                    ? ((long)Math.Round(d)).ToString(CultureInfo.InvariantCulture) : Data(n, template: true) is { } t && t.StartsWith('{') ? t : null);
            case Conv.Text:
                return Data(n, template: false);
            case Conv.Template:
                return Data(n, template: true);
            case Conv.Color:
                return PlaketteMapper.FormColor(n.Value);
            case Conv.Variable:
                return RefOf(n) is { } v ? SourceName(v) : null;
            case Conv.Label:
                if (n.Reference is { } label)
                {
                    if (Context.LabelIds.TryGetValue(label.Id, out var id)) return id;
                    Context.Missing("reference.unresolved", Location, null, label.Name ?? label.Id.ToString(), label.Kind.ToString());
                    return null;
                }
                return Data(n, template: true);
            case Conv.Form:
                if (n.Reference is { } form && Context.FormIds.TryGetValue(form.Id, out var formId)) return formId;
                return null;
            case Conv.Object:
                if (n.Reference is { } obj && _objectsBySource.TryGetValue(obj.Id, out var objectId)) return objectId;
                if (Guid.TryParse(n.Value, out var g) && _objectsBySource.TryGetValue(g, out var byGuid)) return byGuid;
                return Data(n, template: false) is { } byName && _objectsByName.TryGetValue(byName, out var named) ? named : null;
            case Conv.Database:
                if (RefOf(n) is { } db && Context.DataSourceNames.TryGetValue(db.Id, out var dbName)) return dbName.Split('.')[0];
                return null;
            default:
                return null;
        }
    }

    // ------------------------------------------------------------ Objekte

    /// <summary>Ein Formularobjekt mit allen Einstellungen, die der Katalog kennt.</summary>
    internal P.FormObject Object(N.FormObject o)
    {
        var id = ObjectId(o);
        var p = o.Properties ?? new N.StructureNode();
        var type = FormObjectType(o.TypeName);
        var obj = new P.FormObject { Id = id, Name = o.Name ?? "", Type = type ?? o.TypeName };
        var used = new HashSet<string>(StringComparer.Ordinal) { "Id", "Name", "MergeName", "SampleValue", "ZOrder", "PrintAsGraphics", "Font", "FontDescriptor", "Geometry", "Color", "IsTransparent" };
        var descriptor = type is null ? null : FormCatalog.Object(type);
        if (descriptor is null)
        {
            Context.Missing("form.object.unknown", Location, id, Owner, o.TypeName, o.Name ?? "");
            MapContext.SetRaw(() => obj.Extra, x => obj.Extra = x, new RawBag().Add("type", o.TypeName).Add("properties", p.Children));
            foreach (var ev in o.Events) obj.Events.Add(Binding(ev.EventType, ev.Actions, inForm: true));
            return obj;
        }

        void Set(string key, string? value)
        {
            if (value is null) return;
            var property = descriptor.Find(key);
            if (property is null || !Valid(property, value)) return;
            obj.Properties[key] = value;
        }
        void From(string element, string key, Conv conv)
        {
            if (p.Child(element) is not { } n) return;
            used.Add(element);
            Set(key, Convert(n, conv));
        }

        // Lage: Left/Top ist der Ankerpunkt, Plakette speichert die linke obere Ecke
        var g = p.Child("Geometry");
        var w = double.TryParse(g?.Child("Width")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var wv) ? wv : 0;
        var h = double.TryParse(g?.Child("Height")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var hv) ? hv : 0;
        var left = double.TryParse(g?.Child("Left")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var lv) ? lv : 0;
        var top = double.TryParse(g?.Child("Top")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var tv) ? tv : 0;
        var anchor = g?.Child("AnchoringPoint")?.Value switch
        {
            "1" => "top", "2" => "topRight", "3" => "left", "4" => "center", "5" => "right",
            "6" => "bottomLeft", "7" => "bottom", "8" => "bottomRight", "9" => "none", _ => "topLeft",
        };
        var (fx, fy) = FormLayout.Fractions(anchor);
        Set("width", Round(w > 0 ? w : 1));
        Set("height", Round(h > 0 ? h : 1));
        Set("left", Round(left - fx * w));
        Set("top", Round(top - fy * h));
        Set("anchor", anchor);
        if (g?.Child("Positioning") is { } pos)
        {
            Set("positionX", Kind(pos.Child("HorizontalPositioningKind")?.Value));
            Set("positionXEdge", pos.Child("HorizontalBorderKind")?.Value switch { "1" => "left", "3" => "right", _ => "none" });
            Set("positionXOffset", PlaketteMapper.FormInt(pos.Child("HorizontalOffset")));
            Set("positionXObject", Convert(pos.Child("HorizontalRelativeItem"), Conv.Object));
            Set("positionY", Kind(pos.Child("VerticalPositioningKind")?.Value));
            Set("positionYEdge", pos.Child("VerticalBorderKind")?.Value switch { "2" => "top", "4" => "bottom", _ => "none" });
            Set("positionYOffset", PlaketteMapper.FormInt(pos.Child("VerticalOffset")));
            Set("positionYObject", Convert(pos.Child("VerticalRelativeItem"), Conv.Object));
        }

        // Farben: „Color“ ist der Hintergrund; Rahmen und Vorschau haben ein eigenes BackgroundColor
        if (type is FormObjectTypes.Frame or FormObjectTypes.LabelPreview) From("BackgroundColor", "backgroundColor", Conv.Color);
        else if (type is not FormObjectTypes.Picture && PlaketteMapper.FormBool(p.Child("IsTransparent")) != "true")
            Set("backgroundColor", PlaketteMapper.FormColor(p.Child("Color")?.Value));

        // Schrift (FontDescriptor; Font ist ab FileVersion 7 obsolet)
        var font = p.Child("FontDescriptor") ?? p.Child("Font");
        if (font is not null)
        {
            Set("fontName", font.Child("Name")?.Value);
            var size = font.Child("Height")?.Value ?? font.Child("Size")?.Value;
            if (double.TryParse(size, NumberStyles.Float, CultureInfo.InvariantCulture, out var pt) && pt > 0) Set("fontSize", Math.Round(pt, 2).ToString(CultureInfo.InvariantCulture));
            Set("fontColor", PlaketteMapper.FormColor(font.Child("Color")?.Value));
            var log = font.Child("LogFontWrapper");
            if (int.TryParse(log?.Child("Weight")?.Value, out var weight)) Set("fontWeight", weight >= 700 ? "bold" : weight >= 600 ? "semiBold" : "normal");
            else if (font.Child("Name")?.Value?.EndsWith("Semibold", StringComparison.OrdinalIgnoreCase) == true) Set("fontWeight", "semiBold");
            Set("fontItalic", PlaketteMapper.FormBool(log?.Child("Italic")));
            Set("fontUnderline", PlaketteMapper.FormBool(log?.Child("Underline")));
            Set("fontStrikeout", PlaketteMapper.FormBool(log?.Child("StrikeOut")));
        }

        // Gemeinsame Einstellungen
        From("Description", "description", Conv.Text);
        From("Visible", "visible", Conv.Bool);
        if (PlaketteMapper.FormBool(p.Child("IsVisibilityConditional")) == "true")
        {
            used.Add("IsVisibilityConditional");
            From("VisibilityConditionLeftValue", "visibleVariable", Conv.Variable);
            used.Add("VisibilityConditionOperator");
            Set("visibleOperator", p.Child("VisibilityConditionOperator")?.Value is "1" or "Unequals" ? "notEqual" : "equal");
            From("VisibilityConditionRightValue", "visibleValue", Conv.Template);
        }
        From("IsEnabled", "enabled", Conv.Bool);
        if (PlaketteMapper.FormBool(p.Child("IsEnabledConditional")) == "true")
        {
            used.Add("IsEnabledConditional");
            From("EnabledConditionLeftValue", "enabledVariable", Conv.Variable);
            used.Add("EnabledConditionOperator");
            Set("enabledOperator", p.Child("EnabledConditionOperator")?.Value is "1" or "Unequals" ? "notEqual" : "equal");
            From("EnabledConditionRightValue", "enabledValue", Conv.Template);
        }
        From("IsControlReadOnly", "readOnly", Conv.Bool);
        From("IsReadOnly", "readOnly", Conv.Bool);
        From("PositionLocked", "lockPosition", Conv.Bool);
        From("KeepAspectRatio", "keepAspectRatio", Conv.Bool);
        From("TabOrder", "tabOrder", Conv.Int);
        From("Tooltip", "tooltip", Conv.Template);
        if (PlaketteMapper.FormBool(p.Child("ResetAfterPrint")) is { } reset)
        {
            used.Add("ResetAfterPrint");
            used.Add("ResetDefaultValue");
            used.Add("ResetClearValue");
            Set("resetAfterPrint", reset == "false" ? "none" : PlaketteMapper.FormBool(p.Child("ResetDefaultValue")) == "true" ? "default" : "clear");
        }
        From("ForceDefaults", "enforceDefaults", Conv.Bool);
        From("GrowSizeHorizontally", "growHorizontal", Conv.Bool);
        From("GrowSizeVertically", "growVertical", Conv.Bool);
        From("IsRightToLeftTextFlowEnabled", "rightToLeft", Conv.Bool);
        if (type is not (FormObjectTypes.DatabaseTable or FormObjectTypes.DatabaseNavigator or FormObjectTypes.DatabaseSearch))
            From("DataSetReference", "databaseRecord", Conv.Database);

        // Wert: Bindung, Zeichenvorrat, Längen, Maske
        From("DataSourceReference", "variable", Conv.Variable);
        if (!obj.Properties.ContainsKey("variable")) From("OutputVariableReference", "variable", Conv.Variable);
        if (descriptor.Find("allowed") is not null)
        {
            if (p.Child("FormatName")?.Value is { } format && AllowedName(format) is { } allowed) { used.Add("FormatName"); used.Add("FormatId"); Set("allowed", allowed); }
            From("AllowedCharactersForCustomFormat", "customCharacters", Conv.Text);
            if (p.Child("Constraints") is { } c)
            {
                used.Add("Constraints");
                Set("minLength", PlaketteMapper.FormInt(c.Child("MinLength")));
                Set("required", PlaketteMapper.FormBool(c.Child("IsRequired")));
                if (descriptor.Find("maxLength") is not null && PlaketteMapper.FormInt(c.Child("Length")) is { } max && max != "0") Set("maxLength", max);
            }
            if (PlaketteMapper.FormBool(p.Child("HasMaskedContents")) == "true")
            {
                used.Add("HasMaskedContents");
                From("ContentsMask", "inputMask", Conv.Text);
                From("MaskValue", "maskCharacter", Conv.Text);
            }
        }
        if (p.Child("FormValues") is { } values && descriptor.Find("valueSource") is not null)
        {
            used.Add("FormValues");
            ValueSource(values, Set);
        }

        // Eigene Einstellungen je Art
        switch (type)
        {
            case FormObjectTypes.Text:
                From("Caption", "caption", Conv.Template);
                if (!obj.Properties.ContainsKey("caption") && p.Child("Caption") is null) Set("caption", "");
                From("AutoSize", "autoSize", Conv.Bool);
                Align(p, "TextAlignment", "alignment", Set, used);
                From("WordWrap", "wordWrap", Conv.Bool);
                break;
            case FormObjectTypes.EditField or FormObjectTypes.MemoField:
                From("PasswordChar", "passwordChar", Conv.Text);
                From("AutomaticallyMoveToNextInTabOrder", "autoAdvance", Conv.Bool);
                From("MaxLength", "maxLength", Conv.Int);
                Align(p, "TextAlignment", "alignment", Set, used);
                From("IsSpellCheckingEnabled", "spellCheck", Conv.Bool);
                From("WordWrap", "wordWrap", Conv.Bool);
                break;
            case FormObjectTypes.Frame:
                From("ShowBorder", "showBorder", Conv.Bool);
                From("LineWidth", "lineWidth", Conv.Int);
                Choice(p, "Style", "borderStyle", ["none", "sunken", "raised", "sunkenBorder", "raisedBorder"], Set, used);
                Choice(p, "Shape", "shape", ["none", "box", "frame"], Set, used);
                From("Caption", "caption", Conv.Template);
                break;
            case FormObjectTypes.Button:
                From("Caption", "caption", Conv.Template);
                if (p.Child("Caption") is null) Set("caption", "");
                From("IsDefault", "isDefault", Conv.Bool);
                From("IsCancel", "isCancel", Conv.Bool);
                From("DisplayProgress", "showProgress", Conv.Bool);
                if (p.Child("KeyboardShortcut")?.Value is { } shortcut)
                {
                    used.Add("KeyboardShortcut");
                    if (FormShortcuts.TryParse(shortcut, out _, out _)) Set("shortcut", shortcut);
                }
                Image(p, "image", "imageAsset", Set, used);
                Choice(p, "ImagePosition", "imagePosition", ["none", "left", "right", "top", "bottom"], Set, used);
                From("UseImageOriginalSize", "originalSize", Conv.Bool);
                From("WordWrap", "wordWrap", Conv.Bool);
                From("BorderTopColor", "topBorderColor", Conv.Color);
                Align(p, "TextAlignment", "alignment", Set, used);
                break;
            case FormObjectTypes.ButtonGroup:
                From("AutoSizeButtons", "autoButtonSize", Conv.Bool);
                From("ButtonWidth", "buttonWidth", Conv.Int);
                From("ButtonHeight", "buttonHeight", Conv.Int);
                From("HorizontalSpacing", "spacingX", Conv.Int);
                From("VerticalSpacing", "spacingY", Conv.Int);
                Choice(p, "Orientation", "orientation", ["horizontal", "vertical"], Set, used);
                From("ItemsInSection", "itemsPerSection", Conv.Int);
                From("BorderTopColor", "borderColor", Conv.Color);
                Align(p, "TextAlignment", "textAlignment", Set, used);
                From("WordWrap", "wordWrap", Conv.Bool);
                break;
            case FormObjectTypes.Picture:
                Image(p, "image", "imageAsset", Set, used);
                Choice(p, "GraphicResizeMode", "sizeMode", ["none", "fill", "uniform", "uniformFill", "tile"], Set, used);
                break;
            case FormObjectTypes.ComboBox:
                From("AllowInputInRunMode", "allowFreeInput", Conv.Bool);
                break;
            case FormObjectTypes.RadioGroup:
                From("Caption", "caption", Conv.Template);
                Choice(p, "Orientation", "orientation", ["vertical", "horizontal"], Set, used);
                break;
            case FormObjectTypes.CheckBox:
                From("Caption", "caption", Conv.Template);
                From("CheckedValue", "checkedValue", Conv.Text);
                From("UncheckedValue", "uncheckedValue", Conv.Text);
                From("IsCheckedByDefault", "defaultChecked", Conv.Bool);
                From("WordWrap", "wordWrap", Conv.Bool);
                break;
            case FormObjectTypes.DatabaseTable:
                From("DataSetReference", "database", Conv.Database);
                From("AllowMultipleSelection", "multiSelect", Conv.Bool);
                From("EnableSelectionWithCheckBox", "checkboxSelection", Conv.Bool);
                From("ShowSearchControls", "showSearch", Conv.Bool);
                From("ShowNavigator", "showNavigator", Conv.Bool);
                From("ShowStatusLine", "showStatus", Conv.Bool);
                From("ExactSearch", "exactSearch", Conv.Bool);
                From("IncrementalSearch", "incrementalSearch", Conv.Bool);
                From("SelectedRowNumberReference", "rowNumberVariable", Conv.Variable);
                if (p.Child("Columns") is { } columns)
                {
                    used.Add("Columns");
                    foreach (var col in columns.Children ?? [])
                        obj.Columns.Add(new P.FormTableColumn
                        {
                            Field = col.Child("FieldName")?.Value ?? "",
                            Title = Data(col.Child("Caption"), template: false) ?? "",
                            Width = double.TryParse(col.Child("Width")?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var cw) && cw > 0 ? cw : null,
                            Alias = col.Child("FieldAlias")?.Value,
                            Visible = PlaketteMapper.FormBool(col.Child("Visible")) != "false",
                            Variable = Convert(col.Child("VariableReference"), Conv.Variable),
                        });
                }
                if (obj.Properties.TryGetValue("database", out var tableDb)) _tableByDatabase.TryAdd(tableDb, id);
                break;
            case FormObjectTypes.DatabaseNavigator:
                From("DataSetReference", "database", Conv.Database);
                break;
            case FormObjectTypes.DatabaseSearch:
                From("DataSetReference", "database", Conv.Database);
                From("ExactSearch", "exactSearch", Conv.Bool);
                From("IncrementalSearch", "incrementalSearch", Conv.Bool);
                From("SearchField", "searchField", Conv.Text);
                break;
            case FormObjectTypes.LabelPreview:
                From("FormatReference", "label", Conv.Label);
                From("PreviewPrinter", "previewPrinter", Conv.Template);
                From("PrintQuantity", "quantity", Conv.Template);
                From("NumberOfSkippedLabels", "skip", Conv.Template);
                From("IdenticalCopiesPerLabel", "copies", Conv.Template);
                From("NumberOfLabelSets", "sets", Conv.Template);
                From("ShowBorder", "showBorder", Conv.Bool);
                From("PageView", "pageView", Conv.Bool);
                Choice(p, "LabelSide", "side", ["front", "back"], Set, used);
                From("BorderWidth", "borderWidth", Conv.Int);
                break;
            case FormObjectTypes.DataInitialization:
                From("FormatReference", "label", Conv.Label);
                From("Filter", "filter", Conv.Text);
                From("FocusVariablePrompt", "focusVariable", Conv.Variable);
                From("ShowFormatSelectionControl", "showLabelSelection", Conv.Bool);
                From("PromptColumnWidth", "promptColumnWidth", Conv.Int);
                From("ValueColumnWidth", "valueColumnWidth", Conv.Int);
                From("FormattedColumnWidth", "formattedColumnWidth", Conv.Int);
                From("ShowFormattedValueColumn", "showFormattedColumn", Conv.Bool);
                From("CanLoadProvisionalValues", "loadProvisionalValues", Conv.Bool);
                From("ShowDatabaseTableInitialization", "showDatabaseTables", Conv.Bool);
                break;
            case FormObjectTypes.PrinterSettings:
                From("LabelReference", "label", Conv.Label);
                if (RefOf(p.Child("SelectedPrinter")) is not null) From("SelectedPrinter", "printerVariable", Conv.Variable);
                From("ShowSpeedSettings", "showSpeed", Conv.Bool);
                From("ShowDarknessSettings", "showDarkness", Conv.Bool);
                break;
            case FormObjectTypes.PrintQuantity:
                From("FormatReference", "label", Conv.Label);
                From("PrintQuantityVariableReference", "quantityVariable", Conv.Variable);
                From("ShowAdditionalSettings", "showAdditional", Conv.Bool);
                From("IdenticalCopiesPerLabelVariableReference", "copiesVariable", Conv.Variable);
                From("NumberOfLabelSetsVariableReference", "setsVariable", Conv.Variable);
                From("NumberOfLabelsSkippedVariableReference", "skipVariable", Conv.Variable);
                break;
        }

        if (obj.Properties.TryGetValue("caption", out var cap) && cap.StartsWith("DesignerMessages.", StringComparison.Ordinal))
            Context.Approx("form.caption.resource", Location, id, obj.Name, cap);

        foreach (var ev in o.Events)
        {
            var name = PlaketteMapper.ObjectEventName(ev.EventType);
            if (name is null || !descriptor.Events.Contains(name))
            {
                Context.Missing("form.event.unsupported", Location, id, obj.Name, ev.EventType);
                MapContext.SetRaw(() => obj.Extra, x => obj.Extra = x, new RawBag().Add("event" + ev.EventType, ev.Actions.Count));
                if (name is null) continue;
            }
            obj.Events.Add(Binding(name, ev.Actions, inForm: true));
        }

        var unmapped = p.Children?.Where(c => !used.Contains(c.Element)).ToList() ?? [];
        MapContext.SetRaw(() => obj.Extra, x => obj.Extra = x, new RawBag()
            .Add("type", o.TypeName)
            .Add("id", o.Id?.ToString())
            .Add("properties", unmapped.Count == 0 ? null : unmapped));
        return obj;
    }

    private static string? FormObjectType(string type) => PlaketteMapper.FormObjectTypeOf(type);

    private static string Round(double value) => ((long)Math.Round(value)).ToString(CultureInfo.InvariantCulture);

    private static string? Kind(string? value) => value switch { "1" => "form", "2" => "object", "0" => "fixed", _ => null };

    private static string? AllowedName(string format) => format switch
    {
        "Numeric" => "digits",
        "Alphanumeric" => "alphanumeric",
        "Letters" => "letters",
        "Ascii7Bit" => "ascii7",
        "Hexadecimal" => "hexadecimal",
        "DigitsAndCapitals" => "digitsAndUppercase",
        "Custom" => "custom",
        "Code39" => "code39",
        "Codabar" => "codabar",
        "Interleaved2of5" => "interleaved2of5",
        "NumericField" => "numericField",
        "Smart" => "smart",
        _ => null,
    };

    private static void Align(N.StructureNode p, string element, string key, Action<string, string?> set, HashSet<string> used) =>
        Choice(p, element, key, ["left", "center", "right"], set, used);

    /// <summary>Aufzählung der Quelle als Zahl (Reihenfolge aus 07) oder als Name.</summary>
    private static void Choice(N.StructureNode p, string element, string key, string[] values, Action<string, string?> set, HashSet<string> used)
    {
        if (p.Child(element)?.Value is not { } raw) return;
        used.Add(element);
        if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < values.Length) set(key, values[i]);
        else if (values.FirstOrDefault(v => v.Equals(raw, StringComparison.OrdinalIgnoreCase)) is { } named) set(key, named);
    }

    /// <summary>Bild: eingebettet (Asset der Datei) geht vor dem Pfad.</summary>
    private void Image(N.StructureNode p, string pathKey, string assetKey, Action<string, string?> set, HashSet<string> used)
    {
        used.Add("GraphicFileName");
        used.Add("EmbeddedGraphicContents");
        var file = p.Child("GraphicFileName")?.Value;
        if (p.Child("EmbeddedGraphicContents")?.Child("Base64StringValue")?.Binary is { } blob)
            set(assetKey, P.LabelAssets.Add(Context.Document, blob.Data, PlaketteMapper.MediaTypeOf(blob.DetectedFormat), PlaketteMapper.FileNameOf(file)));
        else if (!string.IsNullOrEmpty(file))
            set(pathKey, Template.Escape(PlaketteMapper.LinkedPath(file)));
    }

    /// <summary>Wertequelle der Listen (<c>FormValues</c>).</summary>
    private void ValueSource(N.StructureNode values, Action<string, string?> set)
    {
        var source = values.Type switch
        {
            "FormCustomValues" => "custom",
            "FormPrinterValues" => "printers",
            "FormFileNameValues" => "files",
            "FormFontNameValues" => "fonts",
            "FormDataSetValues" => "database",
            "FormSolutionItemValues" => "solution",
            _ => null,
        };
        set("valueSource", source);
        if (source == "custom")
        {
            var items = values.Child("Items")?.Children?.Select(c => c.Value ?? FixedText(c) ?? "").ToList() ?? [];
            set("values", string.Join("\n", items));
        }
        set("sorted", PlaketteMapper.FormBool(values.Child("IsSorted")));
        set("allowDuplicates", PlaketteMapper.FormBool(values.Child("AllowDuplicates")));
        set("caseSensitiveSort", PlaketteMapper.FormBool(values.Child("UseCaseSensitiveSort")));
        set("defaultItem", Convert(values.Child("DefaultItem"), Conv.Template));
        set("filePath", values.Child("FilePath") is { } path ? Template.Escape(PlaketteMapper.LinkedPath(Data(path, template: false) ?? "")) : null);
        set("fileExtension", Data(values.Child("FileExtension"), template: false));
        set("showExtension", PlaketteMapper.FormBool(values.Child("FileShowExtension")));
        set("showPath", PlaketteMapper.FormBool(values.Child("FileShowPath")));
        if (RefOf(values.Child("FieldReference")) is { } display && Context.DataSourceNames.TryGetValue(display.Id, out var displayName))
        {
            var parts = displayName.Split('.', 2);
            set("valueDatabase", parts[0]);
            if (parts.Length == 2) set("displayField", parts[1]);
        }
        if (RefOf(values.Child("DataFieldReference")) is { } data && Context.DataSourceNames.TryGetValue(data.Id, out var dataName) && dataName.Split('.', 2) is [_, var field])
            set("dataField", field);
    }

    // ------------------------------------------------------------ Ereignisse und Aktionen

    /// <summary>Ein Ereignis mit seinen Aktionen.</summary>
    internal P.FormEventBinding Binding(string ev, List<N.FormAction> actions, bool inForm)
    {
        var binding = new P.FormEventBinding { Event = ev };
        foreach (var a in actions) binding.Actions.Add(Action(a, inForm, 0));
        return binding;
    }

    /// <summary>Eine Aktion mit Parametern nach dem Katalog; unbekannte Arten werden zu einer abgeschalteten Gruppe.</summary>
    internal P.FormAction Action(N.FormAction a, bool inForm, int depth)
    {
        ActionCount++;
        var id = "a" + ActionCount.ToString(CultureInfo.InvariantCulture);
        var p = a.Parameters ?? new N.StructureNode();
        // Skriptaktionen alter Formulare (.xff: Art = Sprache, z. B. „VBScript“) → Skript ausführen (als Formel, nie als Code)
        var type = PlaketteMapper.FormActionTypeOf(a.TypeName) ?? (a.Script is not null ? FormActionTypes.ExecuteScript : null);
        var target = new P.FormAction { Id = id, Name = a.Name ?? "" };
        var used = new HashSet<string>(StringComparer.Ordinal) { "Id", "Name", "SampleValue", "MergeName", "ScriptType", "ScriptingDataSourceReferences", "Script", "ScriptWithReferences" };

        // Grundeinstellungen
        if (Data(p.Child("Description"), template: false) is { } description) target.Description = description;
        if (PlaketteMapper.FormBool(p.Child("Enabled")) == "false") target.Enabled = false;
        target.IgnoreErrors = PlaketteMapper.FormBool(p.Child("IgnoreFailure")) == "true";
        target.Background = PlaketteMapper.FormBool(p.Child("IsBackgroundAction")) == "true";
        target.ErrorVariable = Convert(p.Child("ErrorValueReference"), Conv.Variable);
        if ((p.Child("ConditionWithReferences") ?? p.Child("Condition"))?.Value is { Length: > 0 } condition)
        {
            target.Condition = condition;
            Scripts++;
        }
        used.UnionWith(["Description", "Enabled", "IgnoreFailure", "IsBackgroundAction", "ErrorValueReference", "ConditionWithReferences", "Condition"]);

        var descriptor = type is null ? null : FormCatalog.Action(type);
        if (descriptor is null)
        {
            target.Type = FormActionTypes.Group;
            target.Enabled = false;
            Context.Missing("form.action.unknown", Location, id, Owner, a.TypeName);
        }
        else
        {
            target.Type = descriptor.Type;
            Parameters(a, p, target, descriptor, used);
            if (descriptor.RiskFor(target.Parameters) != FormRisk.None) External.Add(descriptor.Type);
        }
        if (depth < 32)
            foreach (var sub in a.Actions) target.Actions.Add(Action(sub, inForm, depth + 1));

        var unmapped = p.Children?.Where(c => !used.Contains(c.Element)).ToList() ?? [];
        MapContext.SetRaw(() => target.Extra, x => target.Extra = x, new RawBag()
            .Add("type", a.TypeName)
            .Add("parameters", unmapped.Count == 0 ? null : unmapped));
        return target;
    }

    private void Parameters(N.FormAction a, N.StructureNode p, P.FormAction target, FormActionDescriptor descriptor, HashSet<string> used)
    {
        void Set(string key, string? value)
        {
            if (value is null) return;
            var parameter = descriptor.Find(key);
            if (parameter is null || !Valid(parameter, value)) return;
            target.Parameters[key] = value;
        }
        void From(string element, string key, Conv conv)
        {
            if (p.Child(element) is not { } n) return;
            used.Add(element);
            Set(key, Convert(n, conv));
        }
        void Pick(string element, string key, string[] values)
        {
            if (p.Child(element)?.Value is not { } raw) return;
            used.Add(element);
            if (int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var i) && i >= 0 && i < values.Length) Set(key, values[i]);
            else if (values.FirstOrDefault(v => v.Equals(raw, StringComparison.OrdinalIgnoreCase)) is { } named) Set(key, named);
        }

        switch (descriptor.Type)
        {
            case FormActionTypes.OpenLabel:
                From("FormatReference", "label", Conv.Label);
                break;
            case FormActionTypes.PrintLabel:
                if (p.Child("Quantity") is { } q)
                {
                    used.Add("Quantity");
                    var kind = q.Child("PrintType")?.Value;
                    if (kind is "1" or "Unlimited") Set("quantityMode", "unlimited");
                    else if (kind is "2" or "Variable" || q.Child("DataSourceValueReference") is not null)
                    {
                        Set("quantityMode", "variable");
                        Set("quantityVariable", Convert(q.Child("DataSourceValueReference"), Conv.Variable));
                    }
                    else Set("quantity", Convert(q.Child("FixedValue"), Conv.Template) is { Length: > 0 } fixedQ ? fixedQ : null);
                }
                From("SkippedLabels", "skip", Conv.Template);
                From("IdenticalCopies", "copies", Conv.Template);
                From("LabelSets", "sets", Conv.Template);
                From("Metadata", "metadata", Conv.Template);
                break;
            case FormActionTypes.SetPrinter:
                From("PrinterName", "printer", Conv.Template);
                break;
            case FormActionTypes.RedirectToFile:
                From("PortFileName", "fileName", Conv.Template);
                From("AskForFileName", "askFileName", Conv.Bool);
                From("Append", "append", Conv.Bool);
                From("ApplyToAllSubsequentPrintActions", "allFollowing", Conv.Bool);
                break;
            case FormActionTypes.StoreLabel:
                From("StoreVariant", "storeVariant", Conv.Text);
                From("StoredLabelName", "storedName", Conv.Template);
                break;
            case FormActionTypes.OpenDocument:
                From("FileName", "file", Conv.Template);
                if (p.Child("ExtendedFileName") is { } ext)
                {
                    used.Add("ExtendedFileName");
                    if (!target.Parameters.ContainsKey("file")) Set("file", Convert(ext, Conv.Template));
                }
                From("HideWindow", "hideWindow", Conv.Bool);
                From("WaitForCompletion", "waitForExit", Conv.Bool);
                break;
            case FormActionTypes.Message:
                From("Caption", "title", Conv.Template);
                From("Message", "text", Conv.Template);
                Pick("Buttons", "buttons", ["ok", "okCancel", "abortRetryIgnore", "yesNoCancel", "yesNo", "retryCancel"]);
                foreach (var icon in new[] { "MessageIcon", "Severity" })
                    if (p.Child(icon)?.Value is { } iv)
                    {
                        used.Add(icon);
                        Set("icon", iv switch { "16" or "Error" => "error", "32" or "Question" => "question", "48" or "Warning" => "warning", "64" or "Information" => "information", _ => "none" });
                    }
                From("ResponseVariableReference", "resultVariable", Conv.Variable);
                break;
            case FormActionTypes.SetPrintJobName:
                From("JobName", "jobName", Conv.Template);
                break;
            case FormActionTypes.ExecuteScript:
                Set("scriptLanguage", a.ScriptType switch
                {
                    N.ScriptType.VBScript => "vbscript",
                    N.ScriptType.Python => "python",
                    _ when a.TypeName.Contains("VBScript", StringComparison.OrdinalIgnoreCase) => "vbscript",
                    _ => Target?.ScriptLanguage ?? "python",
                });
                if (a.Script is { Length: > 0 } script)
                {
                    Set("script", script);
                    Scripts++;
                }
                break;
            case FormActionTypes.SetVariable:
                From("VariableReference", "variable", Conv.Variable);
                From("DataValue", "value", Conv.Template);
                From("Step", "step", Conv.Int);
                From("QuantityOfRepetition", "repeat", Conv.Int);
                break;
            case FormActionTypes.LoadVariableData or FormActionTypes.SaveVariableData:
                From("FileName", "file", Conv.Template);
                From("CreateNewFile", "createNew", Conv.Bool);
                From("SaveHeaders", "header", Conv.Bool);
                break;
            case FormActionTypes.SetPrintParameter:
                foreach (var (element, key) in new[] { ("PaperBin", "paperBin"), ("Speed", "speed"), ("Darkness", "darkness"), ("OffsetX", "offsetX"), ("OffsetY", "offsetY") })
                {
                    used.Add(element + "Defined");
                    if (PlaketteMapper.FormBool(p.Child(element + "Defined")) == "false") { used.Add(element); continue; }
                    From(element, key, Conv.Template);
                }
                break;
            case FormActionTypes.PrintPdf:
                From("FileName", "file", Conv.Template);
                From("PrinterName", "printer", Conv.Template);
                break;
            case FormActionTypes.RedirectToPdf:
                From("OutputFileName", "fileName", Conv.Template);
                From("Append", "append", Conv.Bool);
                From("ApplyToAllSubsequentPrintActions", "allFollowing", Conv.Bool);
                break;
            case FormActionTypes.PreviewLabel:
                if (PlaketteMapper.FormBool(p.Child("UseDefaultSize")) != "true")
                {
                    From("Width", "width", Conv.Int);
                    From("Height", "height", Conv.Int);
                }
                used.UnionWith(["UseDefaultSize", "Width", "Height"]);
                From("BackSide", "backSide", Conv.Bool);
                From("UseProvisionalValue", "provisional", Conv.Bool);
                break;
            case FormActionTypes.GetLabelInfo:
                From("OutputValue", "variable", Conv.Variable);
                From("UseProvisionalValue", "provisional", Conv.Bool);
                break;
            case FormActionTypes.CreateLabelVariant:
                From("PrintTimeDataSourceNames", "printTimeVariables", Conv.Text);
                From("OutputFileName", "fileName", Conv.Template);
                break;
            case FormActionTypes.SendCustomCommands:
                From("Commands", "commands", Conv.Text);
                break;
            case FormActionTypes.SendDataToPrinter:
                Pick("ContentType", "source", ["custom", "file", "custom", "variable"]);
                From("FileName", "file", Conv.Template);
                From("VariableReference", "variable", Conv.Variable);
                From("CustomData", "data", Conv.Template);
                From("PrinterName", "printer", Conv.Template);
                break;
            case FormActionTypes.SendTcp:
                From("Host", "host", Conv.Template);
                From("Address", "host", Conv.Template);
                From("Port", "port", Conv.Int);
                From("Data", "data", Conv.Template);
                From("ExtenedData", "data", Conv.Template);
                From("ReplyToSender", "replyToSender", Conv.Bool);
                From("DataReplyReference", "replyVariable", Conv.Variable);
                From("DisconnectDelay", "disconnectDelayMs", Conv.Int);
                break;
            case FormActionTypes.HttpRequest:
                From("Destination", "url", Conv.Template);
                Pick("HttpMethodType", "method", ["GET", "POST", "PUT", "DELETE", "PATCH", "HEAD"]);
                From("Content", "content", Conv.Template);
                From("ContentType", "contentType", Conv.Text);
                From("Timeout", "timeoutSeconds", Conv.Int);
                From("UserName", "user", Conv.Template);
                From("StatusReplyReference", "statusVariable", Conv.Variable);
                From("DataReplyReference", "responseVariable", Conv.Variable);
                if (p.Child("Password") is not null) { used.Add("Password"); Context.Missing("form.action.credentials", Location, target.Id, target.Name); }
                break;
            case FormActionTypes.WebService:
                From("Wsdl", "wsdl", Conv.Template);
                From("Url", "url", Conv.Template);
                From("MethodName", "method", Conv.Text);
                From("SoapAction", "soapAction", Conv.Text);
                From("Timeout", "timeoutSeconds", Conv.Int);
                From("UserName", "user", Conv.Template);
                if (p.Child("Password") is not null) { used.Add("Password"); Context.Missing("form.action.credentials", Location, target.Id, target.Name); }
                break;
            case FormActionTypes.SendSerial or FormActionTypes.ReadSerial:
                From("PortName", "port", Conv.Text);
                From("BaudRate", "baudRate", Conv.Int);
                From("DataBits", "dataBits", Conv.Int);
                From("Data", "data", Conv.Template);
                From("WaitBeforeRead", "waitMs", Conv.Int);
                if (PlaketteMapper.FormBool(p.Child("SendInitializationData")) == "true") From("InitializationData", "initData", Conv.Template);
                used.Add("SendInitializationData");
                From("VariableReference", "variable", Conv.Variable);
                break;
            case FormActionTypes.ExecuteSql:
                From("DatabaseReference", "database", Conv.Database);
                From("SQL", "sql", Conv.Text);
                From("ExtendedSql", "sql", Conv.Text);
                From("VariableReference", "resultVariable", Conv.Variable);
                From("RetryAttempts", "retries", Conv.Int);
                From("Interval", "retryIntervalMs", Conv.Int);
                From("Timeout", "timeoutSeconds", Conv.Int);
                break;
            case FormActionTypes.ExecuteTriggerSql:
                From("TableName", "table", Conv.Text);
                From("SchemaName", "schema", Conv.Text);
                From("UpdateFieldName", "field", Conv.Text);
                From("UpdateFieldValue", "value", Conv.Template);
                break;
            case FormActionTypes.ReadFile:
                From("FileName", "file", Conv.Template);
                From("VariableReference", "variable", Conv.Variable);
                From("RetryAttempts", "retries", Conv.Int);
                From("Interval", "retryIntervalMs", Conv.Int);
                break;
            case FormActionTypes.SaveFile:
                From("FileName", "file", Conv.Template);
                From("FileContents", "content", Conv.Template);
                From("CreateNewFile", "createNew", Conv.Bool);
                break;
            case FormActionTypes.DeleteFile:
                From("FileName", "file", Conv.Template);
                break;
            case FormActionTypes.RunCommandFile:
                Set("format", a.TypeName switch { "RunOracleXmlCommandFile" => "oracleXml", "RunSapAiiXmlCommandFile" => "sapXml", _ => null });
                Pick("CommandFileType", "format", ["job", "xml", "csv"]);
                From("FileName", "file", Conv.Template);
                From("LabelFileName", "defaultTemplate", Conv.Template);
                From("DefineLabelName", "forceTemplate", Conv.Bool);
                break;
            case FormActionTypes.XmlTransform:
                From("OutputVariableReference", "variable", Conv.Variable);
                break;
            case FormActionTypes.UseDataFilter:
                From("FileName", "file", Conv.Template);
                From("CustomData", "data", Conv.Template);
                break;
            case FormActionTypes.ForLoop:
                From("StartValue", "start", Conv.Template);
                From("EndValue", "end", Conv.Template);
                From("CurrentValueReference", "variable", Conv.Variable);
                break;
            case FormActionTypes.GetSelectedTableRow:
                From("TableReference", "table", Conv.Object);
                Pick("SelectedValueMode", "mode", ["rowNumber", "field"]);
                From("TableFieldReference", "field", Conv.Text);
                From("OutputVariableReference", "variable", Conv.Variable);
                break;
            case FormActionTypes.SelectTableRow:
                From("TableReference", "table", Conv.Object);
                From("TableFieldReference", "field", Conv.Text);
                From("TableFieldValue", "value", Conv.Template);
                Pick("RowSelectionMode", "selection", ["replace", "add"]);
                From("RowNumberValue", "rowNumber", Conv.Template);
                break;
            case FormActionTypes.ForEveryTableRecord:
                From("TableReference", "table", Conv.Object);
                break;
            case FormActionTypes.MoveFocus:
                if (PlaketteMapper.FormBool(p.Child("MoveToFirst")) is { } first)
                {
                    used.Add("MoveToFirst");
                    Set("target", first == "true" ? "first" : "object");
                }
                From("SelectedObjectReference", "object", Conv.Object);
                From("SelectedObjectName", "object", Conv.Object);
                break;
            case FormActionTypes.OpenForm:
                From("FormDocumentToOpen", "form", Conv.Form);
                From("ReturnBack", "returnToPrevious", Conv.Bool);
                From("ResetDataSourceValues", "resetValues", Conv.Bool);
                break;
            case FormActionTypes.RefreshTable or FormActionTypes.ImportIntoTable:
                if (Convert(p.Child("DataSetReference"), Conv.Database) is { } dbName && _tableByDatabase.TryGetValue(dbName, out var table))
                {
                    used.Add("DataSetReference");
                    Set("table", table);
                }
                From("FileName", "file", Conv.Template);
                break;
            case FormActionTypes.TranslateForm:
                From("Language", "language", Conv.Template);
                break;
            case FormActionTypes.BrowseFile:
                Pick("BrowsingType", "type", ["file", "folder"]);
                From("Filter", "filter", Conv.Text);
                From("InitialDir", "startFolder", Conv.Template);
                From("Title", "title", Conv.Template);
                From("FileNameReference", "variable", Conv.Variable);
                From("AllowNonExistingFile", "allowNonExisting", Conv.Bool);
                break;
            case FormActionTypes.SetObjectProperty:
                From("SelectedObjectReference", "object", Conv.Object);
                From("SelectedObjectName", "object", Conv.Object);
                From("ObjectProperty", "property", Conv.Text);
                From("PropertyValue", "value", Conv.Template);
                break;
        }
    }
}
