// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Forms;
using Plakette.Core.Localization;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Forms;

/// <summary>Katalog, Datei, Normalisieren, Prüfung, Lage, Zwischenablage, Kennwörter und eingebaute Formulare (B16).</summary>
public sealed class FormModelTests
{
    [Fact]
    public void Werkzeugkasten_hat_die_18_Objekte_in_fester_Reihenfolge_und_die_Gruppe()
    {
        Assert.Equal(
            ["frame", "text", "picture", "button", "buttonGroup", "editField", "memoField", "comboBox", "listBox", "radioGroup", "checkBox",
             "databaseTable", "databaseNavigator", "databaseSearch", "labelPreview", "dataInitialization", "printerSettings", "printQuantity", "group"],
            FormCatalog.Objects.Select(o => o.Type));
        Assert.Equal(FormObjectTypes.All, FormCatalog.Objects.Select(o => o.Type));
    }

    [Fact]
    public void Katalog_ist_eindeutig_und_jeder_Standard_liegt_in_seiner_Auswahl()
    {
        Assert.Equal(FormCatalog.Actions.Count, FormCatalog.Actions.Select(a => a.Type).Distinct().Count());
        foreach (var obj in FormCatalog.Objects)
        {
            Assert.Equal(obj.AllProperties.Count(), obj.AllProperties.Select(p => p.Key).Distinct().Count());
            Assert.All(obj.AllProperties.Where(p => p.Choices is not null), p => Assert.Contains(p.Default, p.Choices!));
        }
        foreach (var action in FormCatalog.Actions)
            Assert.All(action.Parameters.Where(p => p.Choices is not null), p => Assert.Contains(p.Default, p.Choices!));
        Assert.All(FormCatalog.FormProperties.Where(p => p.Choices is not null), p => Assert.Contains(p.Default, p.Choices!));
        Assert.DoesNotContain(FormCatalog.Offered(inForm: false), a => a.Category == FormActionCategory.Form);
        Assert.DoesNotContain(FormCatalog.Offered(inForm: true), a => a.Type is FormActionTypes.TryDo or FormActionTypes.TryOnError);
    }

    [Fact]
    public void Jeder_Eintrag_des_Katalogs_hat_einen_Namen_in_jeder_Sprache()
    {
        var keys = new List<string>();
        foreach (var obj in FormCatalog.Objects)
        {
            keys.Add("Form_Object_" + obj.Type);
            keys.AddRange(obj.AllProperties.Select(p => "Form_Prop_" + p.Key));
            keys.AddRange(obj.Events.Select(e => "Form_Event_" + e));
            keys.AddRange(obj.AllProperties.SelectMany(p => p.Choices ?? []).Where(Word).Select(c => "Form_Value_" + c));
        }
        foreach (var action in FormCatalog.Actions)
        {
            keys.Add("Form_Action_" + action.Type);
            keys.AddRange(action.Parameters.Select(p => "Form_Prop_" + p.Key));
            keys.AddRange(action.Parameters.SelectMany(p => p.Choices ?? []).Where(Word).Select(c => "Form_Value_" + c));
        }
        keys.AddRange(FormCatalog.FormProperties.Select(p => "Form_Prop_" + p.Key));
        keys.AddRange(FormCatalog.FormProperties.SelectMany(p => p.Choices ?? []).Where(Word).Select(c => "Form_Value_" + c));
        keys.AddRange(FormEvents.FormLevel.Select(e => "Form_Event_" + e));
        keys.AddRange(Enum.GetValues<FormActionCategory>().Select(c => "Form_Category_" + c));
        keys.AddRange(Enum.GetValues<FormRisk>().Select(r => "Form_Risk_" + r));
        foreach (var code in UiLanguage.Supported)
        {
            var culture = CultureInfo.GetCultureInfo(code);
            var missing = keys.Distinct().Where(k => string.IsNullOrWhiteSpace(FormStrings.ResourceManager.GetString(k, culture))).ToList();
            Assert.True(missing.Count == 0, code + ": " + string.Join(", ", missing));
        }
        // Werte aus Zeichen (Trennzeichen, Maskenzeichen) und feste Namen (HTTP-Methoden, Formate) zeigen sich selbst
        static bool Word(string value) => value.All(char.IsAsciiLetterOrDigit) && value.Any(char.IsAsciiLetterLower)
            && value is not ("png" or "jpg" or "webp" or "zpl" or "xml");
    }

    [Fact]
    public void Standardwerte_werden_nicht_gespeichert_unbekannte_Eintraege_bleiben()
    {
        var document = new LabelDocument();
        var form = SolutionOps.AddForm(document, "F");
        var button = FormAccess.NewObject(form, FormObjectTypes.Button, 10, 20);
        button.Set("caption", "OK");
        button.Properties["visible"] = "true";
        button.Properties["x-fremd"] = "bleibt";
        form.Objects.Add(button);
        var action = FormAccess.NewAction(FormActionTypes.PrintLabel, []);
        action.Parameters["quantity"] = "1";
        action.Parameters["copies"] = "2";
        button.Events.Add(new FormEventBinding { Event = FormEvents.Click, Actions = [action] });

        var loaded = LabelFile.Deserialize(LabelFile.Serialize(document));
        var obj = loaded.Forms[0].Objects[0];
        Assert.False(obj.Properties.ContainsKey("caption"));
        Assert.False(obj.Properties.ContainsKey("visible"));
        Assert.Equal("bleibt", obj.Properties["x-fremd"]);
        Assert.Equal("10", obj.Properties["left"]);
        var parameters = loaded.Forms[0].Objects[0].Events[0].Actions[0].Parameters;
        Assert.Equal(["copies"], parameters.Keys);
        Assert.Equal(StringComparer.Ordinal, parameters.Comparer);
        Assert.Equal(LabelFile.Serialize(loaded), LabelFile.Serialize(LabelFile.Deserialize(LabelFile.Serialize(loaded))));
    }

    [Fact]
    public void Normalisieren_vergibt_Kennungen_und_stellt_die_Zweige_von_Versuchen_her()
    {
        var json = """
            {"formatVersion":2,"labels":[{}],"forms":[{"id":"f","objects":[{"type":"text","id":"a"},{"type":"text","id":"a"},{"type":"group","items":[{"type":"text"}]}],
             "events":[{"event":"loaded","actions":[{"type":"try","actions":[{"type":"setVariable","id":"x"}]},{"type":"group","id":"x"}]}],
             "scriptLanguage":"  ","serialPorts":[{"port":"COM1","parity":"quatsch","dataBits":99}]}]}
            """;
        var form = LabelFile.Deserialize(json).Forms[0];
        var ids = form.AllObjects().Select(o => o.Id).ToList();
        Assert.Equal(4, ids.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        var attempt = form.Events[0].Actions[0];
        Assert.Equal([FormActionTypes.TryDo, FormActionTypes.TryOnError], attempt.Actions.Select(a => a.Type));
        Assert.Equal("setVariable", attempt.Actions[0].Actions[0].Type);
        Assert.Equal(form.ActionIds().Count(), form.ActionIds().Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Null(form.ScriptLanguage);
        Assert.Equal(("none", 8), (form.SerialPorts[0].Parity, form.SerialPorts[0].DataBits));
    }

    [Fact]
    public void Fremde_Formulare_mit_unbekannten_Arten_laden_tolerant_und_werden_gemeldet()
    {
        var json = """
            {"formatVersion":2,"labels":[{}],"forms":[{"id":"f","x-nicelabel":{"a":1},"objects":[{"type":"Button","id":"b","x-nicelabel":{"Caption":"OK"}}],
             "events":[{"event":"loaded","actions":[{"type":"RunScript","id":"r"}]}]}]}
            """;
        var document = LabelFile.Deserialize(json);
        Assert.Contains("x-nicelabel", LabelFile.Serialize(document), StringComparison.Ordinal);
        var codes = FormValidator.Validate(document).Select(i => i.Code).ToList();
        Assert.Contains("form.object.type", codes);
        Assert.Contains("form.action.type", codes);
        Assert.Contains(LabelValidator.Validate(document), i => i.Code == "form.object.type");
    }

    [Fact]
    public void Skriptsprache_ist_nur_ein_Feld_an_Etikett_und_Formular()
    {
        var document = new LabelDocument();
        document.PrimaryLabel.ScriptLanguage = "python";
        SolutionOps.AddForm(document).ScriptLanguage = "vbscript";
        var loaded = LabelFile.Deserialize(LabelFile.Serialize(document));
        Assert.Equal("python", loaded.PrimaryLabel.ScriptLanguage);
        Assert.Equal("vbscript", loaded.Forms[0].ScriptLanguage);
    }

    private static List<string> Codes(LabelDocument document) => FormValidator.Validate(document).Select(i => i.Code).ToList();

    [Fact]
    public void Designzeit_Pruefung_findet_die_Fehler_je_Objektart()
    {
        var document = Document();
        var form = SolutionOps.AddForm(document, "F");
        FormObject Add(string type, params (string, string)[] properties)
        {
            var obj = FormAccess.NewObject(form, type, 0, 0);
            foreach (var (k, v) in properties) obj.Set(k, v);
            form.Objects.Add(obj);
            return obj;
        }
        var button = Add(FormObjectTypes.Button, ("shortcut", "Strg+Ü"));
        Add(FormObjectTypes.EditField, ("maxLength", "-1"), ("variable", "Gibtsnicht"));
        Add(FormObjectTypes.Text, ("caption", ""));
        Add(FormObjectTypes.Frame, ("lineWidth", "0"));
        Add(FormObjectTypes.Picture);
        Add(FormObjectTypes.LabelPreview);
        Add(FormObjectTypes.PrintQuantity);
        var table = Add(FormObjectTypes.DatabaseTable, ("database", "Fehlt"));
        table.Columns.Add(new FormTableColumn { Field = "" });
        Add(FormObjectTypes.DatabaseSearch, ("database", "Fehlt"));
        Add(FormObjectTypes.DatabaseNavigator);
        Add(FormObjectTypes.ComboBox, ("values", "a\na"), ("allowDuplicates", "false"), ("defaultItem", "b"), ("variable", "Menge"));
        Add(FormObjectTypes.ListBox, ("variable", "Menge"));
        Add(FormObjectTypes.Text, ("positionX", "object"), ("positionXEdge", "left"), ("positionXObject", "fehlt"), ("fontColor", "grün"), ("alignment", "schief"));
        Add(FormObjectTypes.CheckBox, ("tabOrder", "3"), ("variable", "Menge"));
        Add(FormObjectTypes.RadioGroup, ("tabOrder", "3"), ("variable", "Menge"), ("values", "a"));
        button.Events.Add(new FormEventBinding { Event = FormEvents.Change });
        form.Set("width", "10");

        var codes = Codes(document);
        foreach (var code in new[] { "form.button.shortcut", "form.button.noActions", "form.edit.maxLength", "form.reference.variable", "form.text.empty",
                     "form.frame.lineWidth", "form.picture.empty", "form.reference.label", "form.quantity.variable", "form.reference.database",
                     "form.table.column", "form.search.field", "form.values.duplicate", "form.values.default", "form.values.empty", "form.object.reference",
                     "form.object.value", "form.tabOrder.duplicate", "form.event.unknown", "form.design.size", "form.object.required" })
            Assert.Contains(code, codes);
    }

    [Fact]
    public void Designzeit_Pruefung_der_Aktionen_Verschachtelung_Pflicht_Verweise()
    {
        var document = Document();
        var form = SolutionOps.AddForm(document, "F");
        var bad = A(FormActionTypes.PrintLabel);
        var condition = A(FormActionTypes.SetVariable, ("variable", "Menge"));
        condition.Condition = "Menge=(";
        var notContainer = A(FormActionTypes.SetVariable, [("variable", "Menge")], A(FormActionTypes.Quit));
        var stray = A(FormActionTypes.ForEachDataBlock);
        var placeholder = A(FormActionTypes.Message, ("text", "{Unbekannt}"));
        var formRef = A(FormActionTypes.OpenForm, ("form", "fehlt"));
        var openLabel = A(FormActionTypes.OpenLabel, ("label", "gibts-nicht"));
        form.Events.Add(new FormEventBinding { Event = FormEvents.Loaded, Actions = [bad, condition, notContainer, stray, placeholder, formRef, openLabel, A(FormActionTypes.Message)] });
        document.SolutionVariables[0].OnChange = [A(FormActionTypes.MoveFocus)];
        var codes = Codes(document);
        foreach (var code in new[] { "form.action.openLabel", "form.action.condition", "form.action.children", "form.action.filter", "form.placeholder",
                     "form.reference.form", "form.reference.label", "form.action.required", "form.action.formOnly" })
            Assert.Contains(code, codes);
        Assert.DoesNotContain(codes, c => c == "form.action.type");
    }

    [Fact]
    public void Eingebaute_Formulare_sind_ohne_Befund_und_verknuepft()
    {
        var document = Document();
        var label = document.PrimaryLabel;
        var print = BuiltInForms.CreatePrintForm(document, label);
        var simple = BuiltInForms.CreatePrintForm(document, label, BuiltInPrintForm.Simple);
        var noFile = BuiltInForms.CreatePrintForm(document, label, BuiltInPrintForm.NoPrintToFile);
        var store = BuiltInForms.CreateStoreForm(document, label);
        var developer = BuiltInForms.CreateDeveloperStoreForm(document, label);
        var station = BuiltInForms.CreatePrintStation(document, null);

        Assert.Equal(noFile.Id, label.PrintFormId);
        Assert.Equal(store.Id, label.StoreFormId);
        Assert.Equal(station.Id, document.StartFormId);
        Assert.DoesNotContain(noFile.AllObjects(), o => o.Type == FormObjectTypes.CheckBox);
        Assert.Contains(print.AllObjects(), o => o.Type == FormObjectTypes.CheckBox);
        Assert.False(FormAccess.IsTrue(simple.AllObjects().First(o => o.Type == FormObjectTypes.PrinterSettings).Get("showSpeed")));
        var errors = FormValidator.Validate(document).Where(i => i.Severity == IssueSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors.Select(e => e.Message)));
        _ = developer;
        // Die feste Kette des Druckknopfs (FO-302): öffnen → Drucker → bedingt in Datei → (Parameter) → drucken
        var chain = print.AllObjects().First(o => FormAccess.IsTrue(o.Get("isDefault"))).Events[0].Actions[0];
        Assert.Equal(FormActionTypes.OpenLabel, chain.Type);
        Assert.Equal([FormActionTypes.SetPrinter, FormActionTypes.RedirectToFile, FormActionTypes.SetPrintParameter, FormActionTypes.PrintLabel], chain.Actions.Select(a => a.Type));
        Assert.NotNull(chain.Actions[1].Condition);
    }

    [Fact]
    public async Task Eingebautes_Druckformular_druckt_mit_Menge_und_Drucker_der_Variablen()
    {
        var document = Document();
        var form = BuiltInForms.CreatePrintForm(document, document.PrimaryLabel);
        var (session, host, printing) = Session(document);
        await session.OpenAsync(form.Id, false, CancellationToken.None);
        await session.SetValueAsync(BuiltInForms.QuantityVariable, "3", CancellationToken.None);
        await session.SetValueAsync(BuiltInForms.PrinterVariable, "Lager", CancellationToken.None);
        await session.SetValueAsync(BuiltInForms.DarknessVariable, "12", CancellationToken.None);
        var button = session.Current!.AllObjects().First(o => FormAccess.IsTrue(o.Get("isDefault")));
        await session.RaiseAsync(button, FormEvents.Click, CancellationToken.None);

        NoMessages(host);
        var (printer, data, _) = Assert.Single(printing.Sent);
        Assert.Equal("Lager", printer.Name);
        var text = System.Text.Encoding.UTF8.GetString(data);
        Assert.Contains("^PQ3,0,1,Y", text, StringComparison.Ordinal);
        Assert.Contains("~SD12", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Druckstation_druckt_per_Scan_und_druckt_nach()
    {
        var document = Document();
        var station = BuiltInForms.CreatePrintStation(document, null);
        var (session, host, printing) = Session(document);
        await session.OpenAsync(null, false, CancellationToken.None);
        Assert.Equal(station.Id, session.Current!.Id);
        var scan = session.Current.AllObjects().First(o => FormAccess.IsTrue(o.Get("scanField")));
        Assert.Contains(scan.Id, host.Focus);
        await session.SetValueAsync("Artikel", "ABC", CancellationToken.None);
        var buttons = session.Current.AllObjects().Where(o => o.Type == FormObjectTypes.Button).ToList();
        await session.RaiseAsync(buttons[0], FormEvents.Click, CancellationToken.None);
        Assert.Equal("", session.Values.Get("Artikel"));
        Assert.Equal("ABC", session.Values.Get("StationLastScan"));
        await session.RaiseAsync(buttons[1], FormEvents.Click, CancellationToken.None);
        Assert.Equal(2, printing.Sent.Count);
        Assert.Contains("Nr. ABC", printing.Text(1), StringComparison.Ordinal);
        NoMessages(host);
    }

    [Fact]
    public async Task Entwickler_Store_Formular_speichert_und_meldet_fehlenden_Namen()
    {
        using var folder = new TempFolder();
        var document = Document();
        var form = BuiltInForms.CreateDeveloperStoreForm(document, document.PrimaryLabel);
        var (session, host, printing) = Session(document);
        await session.OpenAsync(form.Id, false, CancellationToken.None);
        var run = session.Current!.AllObjects().First(o => FormAccess.IsTrue(o.Get("isDefault")));
        await session.SetValueAsync("StoreMethod", "file", CancellationToken.None);
        await session.SetValueAsync("StoreFile", folder.File("v.zpl"), CancellationToken.None);
        await session.RaiseAsync(run, FormEvents.Click, CancellationToken.None);
        Assert.Contains("^DFE:ARTIKEL.ZPL", File.ReadAllText(folder.File("v.zpl")), StringComparison.Ordinal);
        Assert.Equal(FormStrings.Form_BuiltIn_Done, host.Messages[^1].Text);

        await session.SetValueAsync(BuiltInForms.StoreNameVariable, "", CancellationToken.None);
        await session.RaiseAsync(run, FormEvents.Click, CancellationToken.None);
        Assert.Equal(FormStrings.Form_BuiltIn_NameMissing, host.Messages[^1].Text);
        var mode = session.Current!.AllObjects().First(o => o.Type == FormObjectTypes.ComboBox);
        await session.SetValueAsync("StoreMode", "printStream", CancellationToken.None);
        await session.RaiseAsync(mode, FormEvents.Change, CancellationToken.None);
        Assert.Equal(FormStrings.Form_BuiltIn_HintStream, session.Values.Get("StoreHint"));
        Assert.Empty(printing.Sent);
    }

    [Fact]
    public void Lage_relativ_zu_Formular_und_Objekt_mit_Ankerpunkt_und_Wachsen()
    {
        var form = new FormDefinition { Id = "f" };
        form.Set("width", "400");
        form.Set("height", "300");
        var a = FormAccess.NewObject(form, FormObjectTypes.Button, 10, 20);
        a.Set("width", "100");
        a.Set("height", "30");
        form.Objects.Add(a);
        var b = FormAccess.NewObject(form, FormObjectTypes.Button, 0, 0);
        form.Objects.Add(b);
        b.Set("positionX", "object");
        b.Set("positionXObject", a.Id);
        b.Set("positionXEdge", "right");
        b.Set("positionXOffset", "5");
        b.Set("positionY", "form");
        b.Set("positionYEdge", "bottom");
        b.Set("positionYOffset", "-10");
        b.Set("anchor", "bottomLeft");
        var grow = FormAccess.NewObject(form, FormObjectTypes.MemoField, 0, 100);
        form.Objects.Add(grow);
        grow.Set("width", "200");
        grow.Set("growHorizontal", "true");
        var cycle = FormAccess.NewObject(form, FormObjectTypes.Text, 7, 8);
        form.Objects.Add(cycle);
        cycle.Set("positionX", "object");
        cycle.Set("positionXEdge", "left");
        cycle.Set("positionXObject", cycle.Id);

        var rects = FormLayout.Arrange(form, 500, 400);
        Assert.Equal(new FormRect(10, 20, 100, 30), rects[a.Id]);
        Assert.Equal(115, rects[b.Id].X);
        Assert.Equal(400 - 10 - FormAccess.ToDouble(b.Get("height")), rects[b.Id].Y);
        Assert.Equal(300, rects[grow.Id].Width);
        Assert.Equal(7, rects[cycle.Id].X);
    }

    [Fact]
    public void Zwischenablage_fuer_Objekte_und_Aktionen_vergibt_neue_Kennungen()
    {
        var form = new FormDefinition { Id = "f" };
        var button = FormAccess.NewObject(form, FormObjectTypes.Button, 1, 2);
        button.Events.Add(new FormEventBinding { Event = FormEvents.Click, Actions = [FormAccess.NewAction(FormActionTypes.Try, [])] });
        form.Objects.Add(button);
        var text = FormClipboard.CopyObjects([button]);
        Assert.Contains("\"plakette\": \"formObjects\"", text, StringComparison.Ordinal);
        var pasted = Assert.Single(FormClipboard.PasteObjects(text, form)!);
        Assert.NotEqual(button.Id, pasted.Id);
        Assert.Equal("1", pasted.Get("left"));
        Assert.DoesNotContain(pasted.Events[0].Actions[0].Id, form.ActionIds());

        var actions = FormClipboard.CopyActions(button.Events[0].Actions);
        var pastedActions = FormClipboard.PasteActions(actions, form)!;
        Assert.Equal([FormActionTypes.TryDo, FormActionTypes.TryOnError], pastedActions[0].Actions.Select(a => a.Type));
        Assert.Null(FormClipboard.PasteActions(text, form));
        Assert.Null(FormClipboard.PasteObjects("kein json", form));
    }

    [Fact]
    public void Kennwoerter_nur_als_Hash_und_Sperre()
    {
        var hash = FormPasswords.Hash("geheim");
        Assert.DoesNotContain("geheim", hash, StringComparison.Ordinal);
        Assert.True(FormPasswords.Verify("geheim", hash));
        Assert.False(FormPasswords.Verify("falsch", hash));
        Assert.False(FormPasswords.Verify("geheim", "pbkdf2-sha256$1$x$y"));
        Assert.True(FormPasswords.Verify("egal", ""));
        var form = new FormDefinition();
        Assert.True(FormPasswords.CanEdit(form));
        form.Set("locked", "true");
        Assert.False(FormPasswords.CanEdit(form));
    }

    [Theory]
    [InlineData("F5", "F5", FormModifiers.None)]
    [InlineData("Strg+P", "P", FormModifiers.Control)]
    [InlineData("alt+shift+1", "D1", FormModifiers.Alt | FormModifiers.Shift)]
    [InlineData("Ctrl+Enter", "Enter", FormModifiers.Control)]
    public void Tastenkuerzel_einer_Schaltflaeche(string text, string key, FormModifiers modifiers)
    {
        Assert.True(FormShortcuts.TryParse(text, out var k, out var m));
        Assert.Equal((key, modifiers), (k, m));
    }

    [Theory]
    [InlineData("")]
    [InlineData("Strg+")]
    [InlineData("Hyper+P")]
    [InlineData("F25")]
    public void Ungueltige_Tastenkuerzel(string text) => Assert.False(FormShortcuts.TryParse(text, out _, out _));

    [Fact]
    public void Solution_Etiketten_und_Formulare_hinzufuegen_entfernen_importieren_exportieren_zusammenfassen()
    {
        var document = Document();
        var label = SolutionOps.AddLabel(document);
        var form = SolutionOps.AddForm(document);
        Assert.Equal(form.Id, document.StartFormId);
        label.PrintFormId = form.Id;
        var copy = SolutionOps.DuplicateForm(document, form);
        SolutionOps.SetStartForm(document, copy);
        Assert.Equal(copy.Id, document.StartFormId);
        SolutionOps.RemoveForm(document, form);
        Assert.Null(label.PrintFormId);
        Assert.True(SolutionOps.RemoveLabel(document, label));
        Assert.False(SolutionOps.RemoveLabel(document, document.PrimaryLabel));

        var exported = SolutionOps.ExportForm(document, copy);
        Assert.Single(exported.Forms);
        var target = Document();
        int imported = SolutionOps.Import(target, exported, labels: false);
        Assert.Equal(1, imported);
        Assert.Single(target.Forms);
        var summary = SolutionOps.Summarize(document, "C:/x/meine.plakette");
        Assert.Equal(("meine", 1, 1), (summary.Name, summary.Labels, summary.Forms));
        Assert.Equal(copy.Name, summary.StartForm);
        Assert.Equal(SolutionOps.ProgramVersion, copy.Get("programVersion"));
    }

    [Fact]
    public void Druckerstatus_aus_der_Antwort_auf_HS()
    {
        var ready = PrinterStatusParser.Parse("\u0002030,0,0,0245,000,0,0,0,000,0,0,0\u0003\r\n\u0002000,0,0,0,0,2,4,0,00000000,1,000\u0003\r\n");
        Assert.True(ready!.Ready);
        var ribbon = PrinterStatusParser.Parse("\u0002030,0,1,0245,000,0,0,0,000,0,0,1\u0003\u0002000,0,0,1,0,2,4,0,00000000,1,000\u0003");
        Assert.Equal((true, true, true, false), (ribbon!.Paused, ribbon.RibbonOut, ribbon.OverTemperature, ribbon.Ready));
        Assert.Null(PrinterStatusParser.Parse("Unsinn"));
    }

    [Fact]
    public void Store_Format_und_Vorlagenname()
    {
        Assert.Equal("ART_1", FormRun.StoredName("art_1"));
        Assert.Throws<FormActionException>(() => FormRun.StoredName("NEUNZEICH"));
    }
}
