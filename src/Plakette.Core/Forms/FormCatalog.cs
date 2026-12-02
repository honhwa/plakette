// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Resources;

namespace Plakette.Core.Forms;

/// <summary>Art eines Werts in den Einstellungen eines Formulars, Objekts oder einer Aktion (bestimmt den Editor und die Prüfung).</summary>
public enum FormValueKind
{
    /// <summary>Fester Text.</summary>
    Text,
    /// <summary>Inhalt mit Platzhaltern (<c>{Variable}</c>).</summary>
    Template,
    /// <summary>Formel der Formel-Engine.</summary>
    Formula,
    /// <summary>Ganze Zahl (auch mit Platzhaltern).</summary>
    Integer,
    /// <summary>Zahl.</summary>
    Number,
    /// <summary>Ja/nein (<c>true</c>/<c>false</c>).</summary>
    Boolean,
    /// <summary>Ein Wert aus <see cref="FormProperty.Choices"/>.</summary>
    Choice,
    /// <summary>Farbe <c>#AARRGGBB</c> oder <c>#RRGGBB</c>; leer = Standard.</summary>
    Color,
    /// <summary>Name einer Variablen.</summary>
    Variable,
    /// <summary>Namen von Variablen, durch Komma getrennt.</summary>
    VariableList,
    /// <summary>Kennung eines Etiketts der Datei oder Pfad einer Etikettdatei.</summary>
    Label,
    /// <summary>Kennung eines Formulars der Datei.</summary>
    Form,
    /// <summary>Kennung eines Objekts des Formulars.</summary>
    Object,
    /// <summary>Pfad einer Datei (mit Platzhaltern).</summary>
    File,
    /// <summary>Pfad eines Ordners (mit Platzhaltern).</summary>
    Folder,
    /// <summary>Mehrzeiliger Text (eine Angabe je Zeile).</summary>
    Lines,
    /// <summary>Name einer Datenbank des Formulars.</summary>
    Database,
    /// <summary>Name eines Druckers (mit Platzhaltern).</summary>
    Printer,
    /// <summary>Schlüssel eines geheimen Werts (Ablage der geheimen Werte, Modul „forms“) – nie der Wert selbst.</summary>
    Secret,
}

/// <summary>Eine Einstellung im Katalog: Name (JSON), Art, Standardwert als Text, Auswahl.</summary>
/// <param name="Key">Name in <c>properties</c> bzw. <c>parameters</c>.</param>
/// <param name="Kind">Art des Werts.</param>
/// <param name="Default">Standardwert (invariante Schreibweise); er wird nicht gespeichert.</param>
/// <param name="Choices">Erlaubte Werte bei <see cref="FormValueKind.Choice"/>.</param>
/// <param name="Required">Pflichtangabe (Designzeit-Prüfung).</param>
public sealed record FormProperty(string Key, FormValueKind Kind, string Default = "", IReadOnlyList<string>? Choices = null, bool Required = false)
{
    /// <summary>Anzeigename in der Sprache der Oberfläche.</summary>
    public string DisplayName => FormCatalog.PropertyName(Key);
}

/// <summary>Beschreibung einer Objektart: Einstellungen, Ereignisse, Standardgröße.</summary>
/// <param name="Type">Art (<see cref="FormObjectTypes"/>).</param>
/// <param name="Properties">Eigene Einstellungen (zusätzlich zu den gemeinsamen <see cref="FormCatalog.CommonObjectProperties"/>).</param>
/// <param name="Events">Ereignisse, die das Objekt auslöst.</param>
/// <param name="Width">Breite beim Einfügen (Pixel).</param>
/// <param name="Height">Höhe beim Einfügen (Pixel).</param>
/// <param name="HasValue">Das Objekt zeigt bzw. bearbeitet den Wert einer Variablen (Bindung <c>variable</c>).</param>
/// <param name="EnablesInternalForms">Auch im eingebauten Druck-/Store-Formular verwendet (Kapitel 14 SE-036 … SE-038).</param>
public sealed record FormObjectDescriptor(string Type, IReadOnlyList<FormProperty> Properties, IReadOnlyList<string> Events, int Width, int Height,
    bool HasValue, bool EnablesInternalForms = false)
{
    /// <summary>Anzeigename in der Sprache der Oberfläche.</summary>
    public string DisplayName => FormCatalog.ObjectName(Type);

    /// <summary>Alle Einstellungen: die gemeinsamen, dann die eigenen.</summary>
    public IEnumerable<FormProperty> AllProperties => FormCatalog.CommonObjectProperties.Concat(Properties);

    /// <summary>Die Einstellung mit dem Namen oder null.</summary>
    public FormProperty? Find(string key) => AllProperties.FirstOrDefault(p => p.Key == key);
}

/// <summary>Bereich des Aktions-Editors (Kapitel 14 FO-222).</summary>
public enum FormActionCategory
{
    /// <summary>Allgemein (Etikett öffnen, drucken, Meldung …).</summary>
    General,
    /// <summary>Drucker.</summary>
    Printer,
    /// <summary>Variablen.</summary>
    Variables,
    /// <summary>Stapeldruck.</summary>
    BatchPrint,
    /// <summary>Konnektivität (TCP/IP, HTTP, Webdienst, seriell, Datenbank).</summary>
    Connectivity,
    /// <summary>Sonstige (XML, Datenfilter).</summary>
    Other,
    /// <summary>Formular (nur im Formular-Designer).</summary>
    Form,
    /// <summary>Dateioperationen.</summary>
    FileOperations,
    /// <summary>Ablaufsteuerung (Schleifen, Gruppe, Versuchen).</summary>
    FlowControl,
}

/// <summary>Eigenschaften einer Aktionsart.</summary>
[Flags]
public enum FormActionFlags
{
    /// <summary>Keine.</summary>
    None = 0,
    /// <summary>Behälter: hat Unteraktionen.</summary>
    Container = 1,
    /// <summary>Nur innerhalb von „Etikett öffnen“ (FO-221).</summary>
    RequiresOpenLabel = 2,
    /// <summary>Nur im Formular (nicht an Variablen von Etiketten, FO-225).</summary>
    FormOnly = 4,
    /// <summary>Feste Unteraktionen (die Zweige von „Versuchen“): nicht löschen, nicht verschieben (FO-220).</summary>
    FixedChildren = 8,
    /// <summary>Intern (nicht im Katalog des Editors, z. B. die Zweige von „Versuchen“).</summary>
    Internal = 16,
    /// <summary>Schleife (meldet Beginn und Ende jeder Runde, FO-299).</summary>
    Loop = 32,
}

/// <summary>
/// Was eine Aktion außerhalb von Plakette bewirkt. Aktionen mit einer anderen Art als <see cref="None"/> laufen nur nach
/// Richtlinie bzw. Bestätigung (<see cref="FormActionPolicy"/>).
/// </summary>
public enum FormRisk
{
    /// <summary>Nichts außerhalb des Formulars (bzw. nur der gewöhnliche Druck).</summary>
    None,
    /// <summary>Startet ein Programm oder öffnet ein Dokument.</summary>
    StartProgram,
    /// <summary>Schreibt oder löscht Dateien.</summary>
    WriteFiles,
    /// <summary>Geht ins Netz (TCP/IP, HTTP, Webdienst).</summary>
    Network,
    /// <summary>Stellt Drucker um oder sendet eigene Befehle an den Drucker.</summary>
    Printer,
    /// <summary>Spricht Geräte an (serielle Schnittstelle).</summary>
    Device,
    /// <summary>Verändert Datenbanken (SQL).</summary>
    Database,
}

/// <summary>Beschreibung einer Aktionsart.</summary>
/// <param name="Type">Art (<see cref="FormActionTypes"/>).</param>
/// <param name="Category">Bereich im Editor.</param>
/// <param name="Parameters">Parameter.</param>
/// <param name="Flags">Eigenschaften (Behälter, nur in „Etikett öffnen“ …).</param>
/// <param name="Risk">Wirkung nach außen (Richtlinie/Bestätigung).</param>
public sealed record FormActionDescriptor(string Type, FormActionCategory Category, IReadOnlyList<FormProperty> Parameters,
    FormActionFlags Flags = FormActionFlags.None, FormRisk Risk = FormRisk.None)
{
    /// <summary>Anzeigename in der Sprache der Oberfläche.</summary>
    public string DisplayName => FormCatalog.ActionName(Type);

    /// <summary>Behälter.</summary>
    public bool IsContainer => Flags.HasFlag(FormActionFlags.Container);

    /// <summary>Der Parameter mit dem Namen oder null.</summary>
    public FormProperty? Find(string key) => Parameters.FirstOrDefault(p => p.Key == key);

    /// <summary>
    /// Die Wirkung nach außen mit den Parametern (z. B. „Im Drucker speichern“ in eine Datei schreibt eine Datei, über IP
    /// geht ins Netz).
    /// </summary>
    public FormRisk RiskFor(IReadOnlyDictionary<string, string> parameters)
    {
        string Get(string key) => parameters.TryGetValue(key, out var v) ? v : Find(key)?.Default ?? "";
        return Type switch
        {
            FormActionTypes.StoreLabel => Get("method") switch { "file" => FormRisk.WriteFiles, "ip" => FormRisk.Network, _ => FormRisk.Printer },
            FormActionTypes.PreviewLabel => Get("target") == "file" ? FormRisk.WriteFiles : FormRisk.None,
            // SEC-005: auch eine Abfrage führt beliebiges SQL der Datei aus (nur lesend) – Richtlinie „Datenbanken“
            FormActionTypes.ExecuteSql => FormRisk.Database,
            _ => Risk,
        };
    }
}

/// <summary>
/// Der Katalog der Formulare (B16): alle Objektarten mit ihren Einstellungen und Ereignissen, alle Aktionsarten mit ihren
/// Parametern, die Einstellungen des Formulars. Designer, Laufzeit, Prüfung und Normalisieren lesen nur hier.
/// </summary>
public static class FormCatalog
{
    private const string True = "true";
    private const string False = "false";

    private static FormProperty T(string key, string def = "", bool required = false) => new(key, FormValueKind.Text, def, null, required);
    private static FormProperty Tpl(string key, string def = "", bool required = false) => new(key, FormValueKind.Template, def, null, required);
    private static FormProperty I(string key, int def = 0) => new(key, FormValueKind.Integer, def.ToString(CultureInfo.InvariantCulture));
    private static FormProperty Ti(string key, string def) => new(key, FormValueKind.Integer, def);
    private static FormProperty N(string key, double def) => new(key, FormValueKind.Number, def.ToString(CultureInfo.InvariantCulture));
    private static FormProperty B(string key, bool def = false) => new(key, FormValueKind.Boolean, def ? True : False);
    private static FormProperty C(string key, params string[] choices) => new(key, FormValueKind.Choice, choices[0], choices);
    private static FormProperty Cd(string key, string def, params string[] choices) => new(key, FormValueKind.Choice, def, choices);
    private static FormProperty Col(string key, string def = "") => new(key, FormValueKind.Color, def);
    private static FormProperty V(string key, bool required = false) => new(key, FormValueKind.Variable, "", null, required);
    private static FormProperty Vl(string key) => new(key, FormValueKind.VariableList);
    private static FormProperty L(string key, bool required = false) => new(key, FormValueKind.Label, "", null, required);
    private static FormProperty F(string key, bool required = false) => new(key, FormValueKind.Form, "", null, required);
    private static FormProperty O(string key, bool required = false) => new(key, FormValueKind.Object, "", null, required);
    private static FormProperty File(string key, bool required = false) => new(key, FormValueKind.File, "", null, required);
    private static FormProperty Dir(string key) => new(key, FormValueKind.Folder);
    private static FormProperty Ln(string key, bool required = false) => new(key, FormValueKind.Lines, "", null, required);
    private static FormProperty Db(string key, bool required = false) => new(key, FormValueKind.Database, "", null, required);
    private static FormProperty P(string key) => new(key, FormValueKind.Printer);
    private static FormProperty S(string key) => new(key, FormValueKind.Secret);
    private static FormProperty Fx(string key, bool required = false) => new(key, FormValueKind.Formula, "", null, required);

    // ================= Auswahlwerte =================

    internal static readonly string[] Alignment = ["left", "center", "right"];
    internal static readonly string[] Operators = ["equal", "notEqual"];
    internal static readonly string[] Anchors = ["none", "topLeft", "top", "topRight", "left", "center", "right", "bottomLeft", "bottom", "bottomRight"];
    internal static readonly string[] Encodings = ["utf-8", "utf-16", "latin1", "ascii"];
    internal static readonly string[] AllowedValues =
    [
        "any", "digits", "alphanumeric", "letters", "ascii7", "hexadecimal", "digitsAndUppercase", "custom", "code39", "code128A",
        "code128B", "code128C", "code128", "codabar", "interleaved2of5", "numericField", "smart",
    ];

    // ================= Gemeinsame Einstellungen der Objekte (FO-127 … FO-154) =================

    /// <summary>Einstellungen, die jedes Formularobjekt hat.</summary>
    public static IReadOnlyList<FormProperty> CommonObjectProperties { get; } =
    [
        T("description"), Tpl("sampleValue"),
        I("left"), I("top"), I("width", 120), I("height", 28),
        Col("backgroundColor"),
        B("visible", true), V("visibleVariable"), C("visibleOperator", Operators), Tpl("visibleValue"),
        B("enabled", true), V("enabledVariable"), C("enabledOperator", Operators), Tpl("enabledValue"),
        B("readOnly"), B("lockPosition"), B("keepAspectRatio"),
        I("tabOrder"), B("tabStop", true), Tpl("tooltip"),
        C("resetAfterPrint", "none", "clear", "default"), B("enforceDefaults"),
        B("growHorizontal"), B("growVertical"), B("rightToLeft"),
        T("fontName"), N("fontSize", 10), C("fontWeight", "normal", "semiBold", "bold"), Col("fontColor"),
        B("fontItalic"), B("fontUnderline"), B("fontStrikeout"),
        C("positionX", "fixed", "form", "object"), O("positionXObject"), C("positionXEdge", "none", "left", "right"), I("positionXOffset"),
        C("positionY", "fixed", "form", "object"), O("positionYObject"), C("positionYEdge", "none", "top", "bottom"), I("positionYOffset"),
        Cd("anchor", "topLeft", Anchors),
        Db("databaseRecord"),
    ];

    /// <summary>Einstellungen der Objekte, die einen Wert zeigen bzw. bearbeiten (Bindung, Format, Einschränkungen, Maske).</summary>
    public static IReadOnlyList<FormProperty> ValueProperties { get; } =
    [
        V("variable"), Tpl("defaultValue"),
        C("allowed", AllowedValues), T("customCharacters"),
        I("minLength"), B("required"), T("minimum"), T("maximum"),
        T("inputMask"), Cd("maskCharacter", "#", "#", "*", "_", "?"),
    ];

    /// <summary>Wertequelle der Listen (FO-189 … FO-195).</summary>
    public static IReadOnlyList<FormProperty> ValueSourceProperties { get; } =
    [
        C("valueSource", "custom", "printers", "files", "fonts", "database", "solution"),
        Ln("values"), B("sorted", true), B("allowDuplicates", true), B("caseSensitiveSort"), Tpl("defaultItem"),
        Dir("filePath"), T("fileExtension"), B("showExtension", true), B("showPath"),
        Db("valueDatabase"), T("displayField"), T("dataField"),
        C("solutionElements", "labels", "forms", "graphics"),
    ];

    private static IReadOnlyList<FormProperty> Join(params IEnumerable<FormProperty>[] parts) => parts.SelectMany(p => p).ToArray();

    private static readonly string[] ValueEvents = [FormEvents.Focus, FormEvents.Leave, FormEvents.Change];
    private static readonly string[] MouseEvents = [FormEvents.Click, FormEvents.MouseEnter, FormEvents.MouseLeave];
    private static readonly string[] ListEvents = [FormEvents.Focus, FormEvents.Leave, FormEvents.Click];

    /// <summary>Alle Objektarten in der Reihenfolge des Werkzeugkastens.</summary>
    public static IReadOnlyList<FormObjectDescriptor> Objects { get; } =
    [
        new(FormObjectTypes.Frame, [B("showBorder", true), I("lineWidth", 1), C("borderStyle", "none", "sunken", "raised", "sunkenBorder", "raisedBorder"),
            Cd("shape", "box", "none", "box", "frame"), Tpl("caption")], [], 240, 160, HasValue: false, EnablesInternalForms: true),
        new(FormObjectTypes.Text, Join([Tpl("caption", "Text"), B("autoSize", true), C("alignment", Alignment), B("wordWrap")], [V("variable")]),
            MouseEvents, 120, 24, HasValue: false, EnablesInternalForms: true),
        new(FormObjectTypes.Picture, [File("image"), T("imageAsset"), C("sizeMode", "uniform", "none", "fill", "uniformFill", "tile"), T("link")],
            MouseEvents, 120, 90, HasValue: false, EnablesInternalForms: true),
        new(FormObjectTypes.Button, [Tpl("caption", "OK"), B("isDefault"), B("isCancel"), B("showProgress"), T("shortcut"), File("image"), T("imageAsset"),
            Cd("imagePosition", "left", "none", "left", "right", "top", "bottom"), B("originalSize"), B("wordWrap"), Col("topBorderColor"),
            Cd("alignment", "center", Alignment)], [FormEvents.Click], 120, 36, HasValue: false),
        new(FormObjectTypes.ButtonGroup, Join(ValueProperties, ValueSourceProperties, [B("autoButtonSize", true), I("buttonWidth", 100), I("buttonHeight", 32),
            I("spacingX", 4), I("spacingY", 4), C("orientation", "horizontal", "vertical"), I("itemsPerSection"), Col("borderColor"),
            Cd("textAlignment", "center", Alignment), B("wordWrap")]), [FormEvents.Click], 320, 40, HasValue: true),
        new(FormObjectTypes.EditField, Join(ValueProperties, [T("passwordChar"), I("maxLength"), C("alignment", Alignment), B("spellCheck"), B("autoAdvance"),
            B("scanField")]), ValueEvents, 200, 28, HasValue: true),
        new(FormObjectTypes.MemoField, Join(ValueProperties, [I("maxLength"), C("alignment", Alignment), B("spellCheck"), B("wordWrap", true)]),
            ValueEvents, 240, 90, HasValue: true),
        new(FormObjectTypes.ComboBox, Join(ValueProperties, ValueSourceProperties, [B("allowFreeInput")]), ValueEvents, 200, 28, HasValue: true),
        new(FormObjectTypes.ListBox, Join(ValueProperties, ValueSourceProperties), ListEvents, 200, 120, HasValue: true),
        new(FormObjectTypes.RadioGroup, Join(ValueProperties, ValueSourceProperties, [Tpl("caption"), C("orientation", "vertical", "horizontal")]),
            [FormEvents.Click, FormEvents.Leave, FormEvents.Focus], 200, 100, HasValue: true),
        new(FormObjectTypes.CheckBox, Join([V("variable"), Tpl("caption", "Option"), T("checkedValue", "True"), T("uncheckedValue", "False"),
            B("defaultChecked"), B("wordWrap")]), ListEvents, 160, 28, HasValue: true),
        new(FormObjectTypes.DatabaseTable, [Db("database", required: true), B("multiSelect"), B("checkboxSelection"), B("showSearch"), B("showNavigator"),
            B("showStatus", true), B("exactSearch"), B("incrementalSearch", true), T("headerStyle"), T("cellStyle"), V("rowNumberVariable"),
            Cd("tableAlignment", "none", "none", "left", "right", "center")], [FormEvents.SelectionChanged], 400, 200, HasValue: false),
        new(FormObjectTypes.DatabaseNavigator, [Db("database", required: true), B("showFirst", true), B("showPrevious", true), B("showNext", true),
            B("showLast", true), B("showRefresh", true), B("showInsert"), B("showDelete"), B("showApply"), B("showCancel")], [FormEvents.Click], 320, 36, HasValue: false),
        new(FormObjectTypes.DatabaseSearch, [Db("database", required: true), T("searchField"), B("exactSearch"), B("incrementalSearch", true), V("variable")],
            [FormEvents.Change, FormEvents.Focus, FormEvents.Leave], 220, 28, HasValue: false),
        new(FormObjectTypes.LabelPreview, [L("label"), P("previewPrinter"), Tpl("quantity", "1"), Tpl("skip", "0"), Tpl("copies", "1"), Tpl("sets", "1"),
            B("showBorder", true), B("pageView"), C("side", "front", "back"), I("borderWidth", 1)], MouseEvents, 320, 240, HasValue: false, EnablesInternalForms: true),
        new(FormObjectTypes.DataInitialization, [L("label"), Vl("selectedVariables"), T("filter"), V("focusVariable"), B("showLabelSelection"),
            I("promptColumnWidth"), I("valueColumnWidth"), I("formattedColumnWidth"), B("showFormattedColumn", true), B("loadProvisionalValues"),
            B("showDatabaseTables")], [FormEvents.Change], 360, 200, HasValue: false, EnablesInternalForms: true),
        new(FormObjectTypes.PrinterSettings, [L("label"), V("printerVariable"), B("showSpeed", true), B("showDarkness", true), V("speedVariable"),
            V("darknessVariable")], [FormEvents.Change], 320, 96, HasValue: false, EnablesInternalForms: true),
        new(FormObjectTypes.PrintQuantity, [L("label"), V("quantityVariable"), B("showAdditional"), V("copiesVariable"), V("setsVariable"), V("skipVariable"),
            B("allowUnlimited", true)], [FormEvents.Change], 320, 96, HasValue: false, EnablesInternalForms: true),
        new(FormObjectTypes.Group, [], [], 200, 120, HasValue: false),
    ];

    private static readonly Dictionary<string, FormObjectDescriptor> s_objects = Objects.ToDictionary(o => o.Type, StringComparer.Ordinal);

    /// <summary>Die Beschreibung einer Objektart; null bei einer unbekannten Art (z. B. aus einer fremden Datei).</summary>
    public static FormObjectDescriptor? Object(string? type) => type is not null && s_objects.TryGetValue(type, out var d) ? d : null;

    // ================= Einstellungen des Formulars (FO-099 … FO-126) =================

    /// <summary>Einstellungen eines Formulars.</summary>
    public static IReadOnlyList<FormProperty> FormProperties { get; } =
    [
        B("locked"), T("passwordHash"), T("lockPasswordHash"), T("programVersion"), I("fileVersion", 1),
        B("enterAsTab"), C("targetPlatform", "any", "windows"),
        C("distributedPrinting", "none", "jobFile", "tcp"), Dir("jobFolder"), C("jobFileNameKind", "unique", "fixed"), T("jobFileName", "job.zpl"),
        T("jobHost"), I("jobPort", 9100),
        B("directPrint"),
        B("showTitleBar", true), B("allowClose", true), B("allowResize", true),
        C("windowPosition", "defined", "screenCenter", "desktopCenter"), C("windowState", "normal", "maximized"),
        I("left", 10), I("top", 10), I("width", 800), I("height", 600), Tpl("title"),
        Col("backgroundColor"), B("showBackgroundImage"), File("backgroundImage"), T("backgroundAsset"),
        C("backgroundStyle", "center", "tile", "fill", "uniform"),
        I("scrollMinWidth", 400), I("scrollMinHeight", 400),
        C("textRendering", "auto", "aliased", "antialiased", "subpixel"),
        I("timerInterval", 1000), I("inactivitySeconds", 60),
        T("fontName"), Ln("translations"),
    ];

    /// <summary>Die Einstellung eines Formulars mit dem Namen oder null.</summary>
    public static FormProperty? FindFormProperty(string key) => FormProperties.FirstOrDefault(p => p.Key == key);

    // ================= Aktionen (FO-229 … FO-287) =================

    private static readonly string[] QuantityModes = ["fixed", "variable", "unlimited", "none"];
    private static readonly string[] Parities = ["none", "odd", "even", "mark", "space"];
    private static readonly string[] StopBitValues = ["one", "onePointFive", "two"];
    private static readonly string[] Handshakes = ["none", "xOnXOff", "requestToSend"];

    private static FormProperty[] Serial() =>
    [
        T("port", required: true), I("baudRate", 9600), I("dataBits", 8), C("parity", Parities), C("stopBits", StopBitValues), C("handshake", Handshakes),
    ];

    private static FormActionDescriptor A(string type, FormActionCategory category, FormProperty[] parameters, FormActionFlags flags = FormActionFlags.None,
        FormRisk risk = FormRisk.None) => new(type, category, parameters, flags, risk);

    /// <summary>Alle Aktionsarten.</summary>
    public static IReadOnlyList<FormActionDescriptor> Actions { get; } =
    [
        // Allgemein
        A(FormActionTypes.OpenLabel, FormActionCategory.General, [L("label", required: true)], FormActionFlags.Container),
        A(FormActionTypes.PrintLabel, FormActionCategory.General, [C("quantityMode", QuantityModes), Tpl("quantity", "1"), V("quantityVariable"),
            Tpl("skip", "0"), Tpl("copies", "1"), Tpl("sets", "1"), Tpl("metadata"), L("headerLabel"), L("footerLabel")], FormActionFlags.RequiresOpenLabel),
        A(FormActionTypes.SetPrinter, FormActionCategory.Printer, [P("printer")], FormActionFlags.RequiresOpenLabel),
        A(FormActionTypes.RedirectToFile, FormActionCategory.Printer, [File("fileName"), B("askFileName"), B("append"), B("allFollowing", true)],
            FormActionFlags.RequiresOpenLabel, FormRisk.WriteFiles),
        A(FormActionTypes.DefinePrinterSettings, FormActionCategory.Printer, [P("printer")], FormActionFlags.RequiresOpenLabel, FormRisk.Printer),
        A(FormActionTypes.StoreLabel, FormActionCategory.Printer, [T("storeVariant"), Tpl("storedName", "", required: true),
            C("method", "printer", "file", "ip"), File("fileName"), Tpl("host"), Ti("port", "9100"), C("mode", "store", "storeRecall", "printStream"),
            C("recallFormat", "zpl", "xml"), B("storeFonts"), V("resultVariable"), B("separateParts"), Tpl("jobNameHeader"), Tpl("jobNameBody"),
            Tpl("jobNameFooter"), Ti("timeoutSeconds", "30")], FormActionFlags.RequiresOpenLabel, FormRisk.Printer),
        A(FormActionTypes.OpenDocument, FormActionCategory.General, [File("file", required: true), Tpl("arguments"), B("hideWindow"), B("waitForExit"),
            V("exitCodeVariable")], risk: FormRisk.StartProgram),
        A(FormActionTypes.Message, FormActionCategory.General, [Tpl("title"), Tpl("text", "", required: true),
            C("buttons", "ok", "okCancel", "abortRetryIgnore", "yesNoCancel", "yesNo", "retryCancel"),
            C("icon", "none", "error", "question", "warning", "information"), V("resultVariable")]),
        A(FormActionTypes.SetPrintJobName, FormActionCategory.Printer, [Tpl("jobName", "", required: true)], FormActionFlags.RequiresOpenLabel),
        A(FormActionTypes.ExecuteScript, FormActionCategory.General, [C("scriptLanguage", "formula", "python", "vbscript"), T("script", required: true),
            V("resultVariable")]),
        // Variablen
        A(FormActionTypes.SetVariable, FormActionCategory.Variables, [V("variable", required: true), Tpl("value"), Ti("step", "0"), Ti("repeat", "1")]),
        A(FormActionTypes.ClearVariables, FormActionCategory.Variables, [Vl("variables")], FormActionFlags.RequiresOpenLabel),
        A(FormActionTypes.StringManipulation, FormActionCategory.Variables, [Vl("variables"),
            C("operation", "trim", "trimStart", "trimEnd", "upper", "lower", "padLeft", "padRight", "replace", "remove", "insert", "substring"),
            Tpl("text"), Tpl("replaceWith"), Ti("position", "0"), Ti("length", "0"), Cd("padCharacter", " ", " ", "0", "_", "*")]),
        A(FormActionTypes.LoadVariableData, FormActionCategory.Variables, [File("file", required: true), C("encoding", Encodings), Vl("variables"),
            Cd("separator", ",", ",", ";", "tab", "|")]),
        A(FormActionTypes.SaveVariableData, FormActionCategory.Variables, [File("file", required: true), C("encoding", Encodings), Vl("variables"),
            B("createNew", true), B("header", true), Cd("separator", ",", ",", ";", "tab", "|")], risk: FormRisk.WriteFiles),
        A(FormActionTypes.SetPrintParameter, FormActionCategory.Printer, [Tpl("paperBin"), Tpl("speed"), Tpl("darkness"), Tpl("offsetX"), Tpl("offsetY"),
            T("driverSettings")], FormActionFlags.RequiresOpenLabel, FormRisk.Printer),
        // Stapeldruck
        A(FormActionTypes.PrintPdf, FormActionCategory.BatchPrint, [File("file", required: true), P("printer")], risk: FormRisk.StartProgram),
        A(FormActionTypes.RedirectToPdf, FormActionCategory.BatchPrint, [File("fileName", required: true), B("append"), B("allFollowing", true)],
            FormActionFlags.RequiresOpenLabel, FormRisk.WriteFiles),
        A(FormActionTypes.PreviewLabel, FormActionCategory.BatchPrint, [I("width"), I("height"), B("backSide"), C("format", "png", "jpg", "webp"),
            C("target", "variable", "file"), File("fileName"), V("variable"), B("provisional", true)], FormActionFlags.RequiresOpenLabel),
        A(FormActionTypes.GetLabelInfo, FormActionCategory.BatchPrint, [V("variable", required: true), B("provisional", true)], FormActionFlags.RequiresOpenLabel),
        A(FormActionTypes.CreateLabelVariant, FormActionCategory.BatchPrint, [Vl("printTimeVariables"), File("fileName", required: true)],
            FormActionFlags.RequiresOpenLabel, FormRisk.WriteFiles),
        A(FormActionTypes.SessionPrint, FormActionCategory.BatchPrint, [], FormActionFlags.Container | FormActionFlags.RequiresOpenLabel),
        A(FormActionTypes.PrinterStatus, FormActionCategory.Printer, [P("printer"), V("statusVariable"), V("readyVariable"), V("paperOutVariable"),
            V("ribbonOutVariable"), V("pausedVariable"), V("headOpenVariable"), Ti("timeoutSeconds", "5")], risk: FormRisk.Network),
        A(FormActionTypes.SendCustomCommands, FormActionCategory.Printer, [T("commands", required: true)], FormActionFlags.RequiresOpenLabel, FormRisk.Printer),
        // Zusammenführung B16/B19: Befehlsdateien über CommandFiles und JobRunner (FO-265 … FO-267)
        A(FormActionTypes.RunCommandFile, FormActionCategory.BatchPrint, [File("file", required: true),
            C("format", "auto", "csv", "json", "xml", "job", "oracleXml", "sapXml", "xmlRecords", "keyValue"), Tpl("templateFolder"), Tpl("defaultTemplate"),
            B("forceTemplate"), P("printer"), V("resultVariable")], risk: FormRisk.Printer),
        A(FormActionTypes.SendDataToPrinter, FormActionCategory.Printer, [C("source", "custom", "file", "variable"), Tpl("data"), File("file"), V("variable"),
            P("printer")], risk: FormRisk.Printer),
        A(FormActionTypes.AddNetworkPrinter, FormActionCategory.Printer, [Tpl("name", "", required: true), Tpl("host", "", required: true), Ti("port", "9100"),
            Ti("dpi", "203")], risk: FormRisk.Printer),
        // Konnektivität
        A(FormActionTypes.SendTcp, FormActionCategory.Connectivity, [Tpl("host", "", required: true), Ti("port", "9100"), Tpl("data"), C("encoding", Encodings),
            B("replyToSender"), B("waitForReply"), V("replyVariable"), Ti("disconnectDelayMs", "0"), Ti("timeoutSeconds", "10")], risk: FormRisk.Network),
        A(FormActionTypes.HttpRequest, FormActionCategory.Connectivity, [Tpl("url", "", required: true), C("method", "GET", "POST", "PUT", "DELETE", "PATCH", "HEAD"),
            Tpl("content"), T("contentType", "text/plain"), Ln("headers"), C("encoding", Encodings), Ti("timeoutSeconds", "30"), Tpl("user"), S("credentialKey"),
            V("statusVariable"), V("responseVariable"), C("executionMode", "wait", "background")], risk: FormRisk.Network),
        A(FormActionTypes.WebService, FormActionCategory.Connectivity, [Tpl("wsdl"), Tpl("url", "", required: true), T("method", required: true), T("soapAction"),
            T("namespace", "http://tempuri.org/"), Ln("parameters"), V("resultVariable"), Tpl("user"), S("credentialKey"), Ti("timeoutSeconds", "30")],
            risk: FormRisk.Network),
        A(FormActionTypes.SendSerial, FormActionCategory.Connectivity, [.. Serial(), Tpl("data"), C("encoding", Encodings)], risk: FormRisk.Device),
        A(FormActionTypes.ReadSerial, FormActionCategory.Connectivity, [.. Serial(), Ti("waitMs", "1000"), Tpl("initData"), T("filterStart"), T("filterEnd"),
            V("variable", required: true), C("encoding", Encodings)], risk: FormRisk.Device),
        A(FormActionTypes.ExecuteSql, FormActionCategory.Connectivity, [Db("database", required: true), T("sql", required: true), C("mode", "query", "execute"),
            V("resultVariable"), Ti("retries", "0"), Ti("retryIntervalMs", "1000"), Ti("timeoutSeconds", "30")], risk: FormRisk.Database),
        A(FormActionTypes.ExecuteTriggerSql, FormActionCategory.Connectivity, [Db("database", required: true), C("kind", "updateField", "deleteRecord"),
            T("table", required: true), T("schema"), T("field"), Tpl("value"), T("keyField", required: true), Tpl("keyValue")], risk: FormRisk.Database),
        // Dateioperationen
        A(FormActionTypes.ReadFile, FormActionCategory.FileOperations, [File("file", required: true), V("variable", required: true), C("encoding", Encodings),
            Ti("retries", "0"), Ti("retryIntervalMs", "1000")]),
        A(FormActionTypes.SaveFile, FormActionCategory.FileOperations, [File("file", required: true), Tpl("content"), B("createNew", true), C("encoding", Encodings)],
            risk: FormRisk.WriteFiles),
        A(FormActionTypes.DeleteFile, FormActionCategory.FileOperations, [File("file", required: true)], risk: FormRisk.WriteFiles),
        A(FormActionTypes.BrowseFile, FormActionCategory.Form, [C("type", "file", "folder"), T("filter"), Dir("startFolder"), Tpl("title"),
            V("variable", required: true), B("allowNonExisting")], FormActionFlags.FormOnly),
        // Sonstige
        A(FormActionTypes.XmlTransform, FormActionCategory.Other, [Tpl("source"), File("sourceFile"), T("xslt"), File("xsltFile"), V("variable", required: true)]),
        A(FormActionTypes.UseDataFilter, FormActionCategory.Other, [C("filterKind", "delimited", "regex"), Cd("separator", ",", ",", ";", "tab", "|"),
            B("hasHeader", true), T("pattern"), Ln("mapping"), C("source", "data", "file"), Tpl("data"), File("file")], FormActionFlags.Container),
        A(FormActionTypes.ForEachDataBlock, FormActionCategory.FlowControl, [], FormActionFlags.Container | FormActionFlags.Loop),
        // Ablaufsteuerung
        A(FormActionTypes.ForEachRecord, FormActionCategory.FlowControl, [Db("database", required: true), Ln("mapping"), V("indexVariable")],
            FormActionFlags.Container | FormActionFlags.Loop),
        A(FormActionTypes.ForLoop, FormActionCategory.FlowControl, [Tpl("start", "1"), Tpl("end", "1"), Tpl("step", "1"), V("variable")],
            FormActionFlags.Container | FormActionFlags.Loop),
        A(FormActionTypes.Group, FormActionCategory.FlowControl, [], FormActionFlags.Container),
        A(FormActionTypes.Try, FormActionCategory.FlowControl, [], FormActionFlags.Container | FormActionFlags.FixedChildren),
        A(FormActionTypes.TryDo, FormActionCategory.FlowControl, [], FormActionFlags.Container | FormActionFlags.Internal),
        A(FormActionTypes.TryOnError, FormActionCategory.FlowControl, [], FormActionFlags.Container | FormActionFlags.Internal),
        // Formular
        A(FormActionTypes.GetSelectedTableRow, FormActionCategory.Form, [O("table", required: true), C("mode", "rowNumber", "field"), T("field"),
            V("variable", required: true)], FormActionFlags.FormOnly),
        A(FormActionTypes.SelectTableRow, FormActionCategory.Form, [O("table", required: true), T("field"), Tpl("value"), C("selection", "replace", "add"),
            Tpl("rowNumber")], FormActionFlags.FormOnly),
        A(FormActionTypes.ForEveryTableRecord, FormActionCategory.Form, [O("table", required: true), B("selectedOnly", true)],
            FormActionFlags.FormOnly | FormActionFlags.Container | FormActionFlags.Loop),
        A(FormActionTypes.RefreshTable, FormActionCategory.Form, [O("table", required: true)], FormActionFlags.FormOnly),
        A(FormActionTypes.ImportIntoTable, FormActionCategory.Form, [O("table", required: true), File("file", required: true),
            Cd("separator", ",", ",", ";", "tab", "|"), B("hasHeader", true), C("encoding", Encodings)], FormActionFlags.FormOnly),
        A(FormActionTypes.MoveFocus, FormActionCategory.Form, [C("target", "first", "object"), O("object")], FormActionFlags.FormOnly),
        A(FormActionTypes.OpenForm, FormActionCategory.Form, [F("form", required: true), B("returnToPrevious"), B("resetValues")], FormActionFlags.FormOnly),
        A(FormActionTypes.TranslateForm, FormActionCategory.Form, [Tpl("language", "", required: true), Ln("translations")], FormActionFlags.FormOnly),
        A(FormActionTypes.SetObjectProperty, FormActionCategory.Form, [O("object", required: true), T("property", required: true), Tpl("value")],
            FormActionFlags.FormOnly),
        A(FormActionTypes.Quit, FormActionCategory.Form, [], FormActionFlags.FormOnly),
    ];

    private static readonly Dictionary<string, FormActionDescriptor> s_actions = Actions.ToDictionary(a => a.Type, StringComparer.Ordinal);

    /// <summary>Die Beschreibung einer Aktionsart; null bei einer unbekannten Art.</summary>
    public static FormActionDescriptor? Action(string? type) => type is not null && s_actions.TryGetValue(type, out var d) ? d : null;

    /// <summary>Die Aktionsarten, die der Editor anbietet (ohne interne; im Formular alle, an Variablen ohne Formularaktionen).</summary>
    public static IEnumerable<FormActionDescriptor> Offered(bool inForm) =>
        Actions.Where(a => !a.Flags.HasFlag(FormActionFlags.Internal) && (inForm || !a.Flags.HasFlag(FormActionFlags.FormOnly)));

    // ================= Anzeigenamen =================

    /// <summary>Name einer Objektart in der Sprache der Oberfläche (unbekannt: die Art selbst).</summary>
    public static string ObjectName(string type) => Lookup("Form_Object_" + type) ?? type;

    /// <summary>Name einer Aktionsart in der Sprache der Oberfläche.</summary>
    public static string ActionName(string type) => Lookup("Form_Action_" + type) ?? type;

    /// <summary>Name eines Ereignisses in der Sprache der Oberfläche.</summary>
    public static string EventName(string @event) => Lookup("Form_Event_" + @event) ?? @event;

    /// <summary>Name einer Einstellung bzw. eines Parameters in der Sprache der Oberfläche.</summary>
    public static string PropertyName(string key) => Lookup("Form_Prop_" + key) ?? key;

    /// <summary>Anzeige eines Auswahlwerts in der Sprache der Oberfläche.</summary>
    public static string ChoiceName(string value) => Lookup("Form_Value_" + value) ?? value;

    /// <summary>Name eines Bereichs des Aktions-Editors.</summary>
    public static string CategoryName(FormActionCategory category) => Lookup("Form_Category_" + category) ?? category.ToString();

    private static string? Lookup(string key) => FormStrings.ResourceManager.GetString(key, FormStrings.Culture);
}
