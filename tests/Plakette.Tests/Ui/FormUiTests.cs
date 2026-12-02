// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Data;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Tests.Forms;
using Plakette.Tests.TestSupport;
using Plakette.UI.Forms;
using Image = Avalonia.Controls.Image;

namespace Plakette.Tests.Ui;

/// <summary>Jedes Formularobjekt zur Laufzeit ohne Bildschirm (B16, Kapitel 14 FO-155 … FO-195, FO-305 … FO-326).</summary>
public sealed class FormUiTests
{
    internal static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>Wartet, bis die Bedingung gilt (Abläufe der Laufzeit laufen asynchron).</summary>
    internal static async Task Until(Func<bool> condition, string? what = null)
    {
        for (int i = 0; i < 300 && !condition(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Dispatcher.UIThread.RunJobs();
        Assert.True(condition(), what);
    }

    private sealed record Shown(Window Window, FormView View, TestPrinting Printing, FormDefinition Form) : IDisposable
    {
        public FormSession Session => View.Session!;
        public T Control<T>(string id) where T : Control => Assert.IsAssignableFrom<T>(View.Controls[id]);
        public void Dispose() => Window.Close();
    }

    private static async Task<Shown> Show(LabelDocument document, FormDefinition form)
    {
        if (!document.Forms.Contains(form)) document.Forms.Add(form);
        var printing = new TestPrinting();
        var view = new FormView(null, new FormServices { Printing = printing }, FormActionPolicy.AllowAll);
        var window = new Window { Width = 1000, Height = 800, Content = view };
        window.Show();
        await view.OpenAsync(document, null, form.Id, null);
        Dispatcher.UIThread.RunJobs();
        return new Shown(window, view, printing, view.Session!.Current!);
    }

    private static FormObject Add(FormDefinition form, string type, params (string Key, string Value)[] properties)
    {
        var obj = FormAccess.NewObject(form, type, 10, 10 + 40 * form.Objects.Count);
        foreach (var (key, value) in properties) obj.Set(key, value);
        form.Objects.Add(obj);
        return obj;
    }

    private static FormAction Set(string variable, string value) => FormTest.A(FormActionTypes.SetVariable, ("variable", variable), ("value", value));

    private static LabelDocument Document(TempFolder folder)
    {
        var document = FormTest.Document();
        File.WriteAllText(folder.File("k.csv"), "Nr,Name\n1,Anna\n2,Bert\n3,Carl\n");
        document.PrimaryLabel.Databases.Add(new DatabaseSource { Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = folder.File("k.csv") } });
        LabelAssets.Add(document, Plakette.Tests.Rendering.Images.ImageFixtures.Png(), "image/png", "logo.png");
        return document;
    }

    [Theory]
    [InlineData(FormObjectTypes.Frame)]
    [InlineData(FormObjectTypes.Text)]
    [InlineData(FormObjectTypes.Picture)]
    [InlineData(FormObjectTypes.Button)]
    [InlineData(FormObjectTypes.ButtonGroup)]
    [InlineData(FormObjectTypes.EditField)]
    [InlineData(FormObjectTypes.MemoField)]
    [InlineData(FormObjectTypes.ComboBox)]
    [InlineData(FormObjectTypes.ListBox)]
    [InlineData(FormObjectTypes.RadioGroup)]
    [InlineData(FormObjectTypes.CheckBox)]
    [InlineData(FormObjectTypes.DatabaseTable)]
    [InlineData(FormObjectTypes.DatabaseNavigator)]
    [InlineData(FormObjectTypes.DatabaseSearch)]
    [InlineData(FormObjectTypes.LabelPreview)]
    [InlineData(FormObjectTypes.DataInitialization)]
    [InlineData(FormObjectTypes.PrinterSettings)]
    [InlineData(FormObjectTypes.PrintQuantity)]
    [InlineData(FormObjectTypes.Group)]
    public void Jedes_Formularobjekt_wird_aufgebaut_und_ist_bedienbar(string type)
    {
        UiSession.Run(async () =>
        {
            using var folder = new TempFolder();
            var document = Document(folder);
            var form = new FormDefinition { Id = "f", Name = "Test" };
            var obj = Add(form, type, ("variable", "Ergebnis"), ("values", "a\nb"), ("sorted", "false"), ("caption", "Hallo"), ("database", "Kunden"),
                ("label", "etikett"), ("quantityVariable", "Menge"), ("printerVariable", "Ergebnis"), ("rowNumberVariable", "Menge"),
                ("imageAsset", document.Assets[0].Id), ("searchField", "Name"), ("showNext", "true"), ("showAdditional", "true"), ("copiesVariable", "Fehler"));
            if (type == FormObjectTypes.Group) obj.Items.Add(new FormObject { Type = FormObjectTypes.Text, Id = "kind", Properties = new(StringComparer.Ordinal) { ["caption"] = "Kind" } });
            var events = FormCatalog.Object(type)!.Events;
            string @event = events.Contains(FormEvents.Change) ? FormEvents.Change : events.Contains(FormEvents.Click) ? FormEvents.Click : events.FirstOrDefault() ?? FormEvents.Click;
            obj.Events.Add(new FormEventBinding { Event = @event, Actions = [Set("Fehler", "Ereignis")] });
            using var shown = await Show(document, form);
            var control = shown.View.Controls[obj.Id];
            Assert.True(control.IsVisible);
            Assert.Equal(obj.Id, control.Name);
            var session = shown.Session;
            switch (type)
            {
                case FormObjectTypes.Frame:
                    Assert.IsType<Border>(control);
                    break;
                case FormObjectTypes.Text:
                    var block = Assert.IsType<TextBlock>(control);
                    await session.SetValueAsync("Ergebnis", "Wert", CancellationToken.None);
                    await Until(() => block.Text == "Wert");
                    break;
                case FormObjectTypes.Picture:
                    Assert.NotNull(Assert.IsType<Image>(control).Source);
                    break;
                case FormObjectTypes.Button:
                    Click(Assert.IsType<Button>(control));
                    await Until(() => session.Values.Get("Fehler") == "Ereignis");
                    break;
                case FormObjectTypes.ButtonGroup:
                    var toggles = control.GetLogicalDescendants().OfType<ToggleButton>().ToList();
                    Assert.Equal(2, toggles.Count);
                    toggles[1].RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    await Until(() => session.Values.Get("Ergebnis") == "b" && session.Values.Get("Fehler") == "Ereignis");
                    break;
                case FormObjectTypes.EditField or FormObjectTypes.MemoField:
                    var box = Assert.IsType<TextBox>(control);
                    Assert.Equal(type == FormObjectTypes.MemoField, box.AcceptsReturn);
                    box.Text = "abc";
                    await Until(() => session.Values.Get("Ergebnis") == "abc" && session.Values.Get("Fehler") == "Ereignis");
                    break;
                case FormObjectTypes.ComboBox:
                    Assert.IsType<ComboBox>(control).SelectedIndex = 1;
                    await Until(() => session.Values.Get("Ergebnis") == "b");
                    break;
                case FormObjectTypes.ListBox:
                    Assert.IsType<ListBox>(control).SelectedIndex = 0;
                    await Until(() => session.Values.Get("Ergebnis") == "a");
                    break;
                case FormObjectTypes.RadioGroup:
                    control.GetLogicalDescendants().OfType<RadioButton>().Last().IsChecked = true;
                    await Until(() => session.Values.Get("Ergebnis") == "b");
                    break;
                case FormObjectTypes.CheckBox:
                    Assert.IsType<CheckBox>(control).IsChecked = true;
                    await Until(() => session.Values.Get("Ergebnis") == "True");
                    break;
                case FormObjectTypes.DatabaseTable:
                    var table = control.GetLogicalDescendants().OfType<ListBox>().Single();
                    Assert.Equal(3, table.ItemCount);
                    table.SelectedIndex = 1;
                    await Until(() => session.Values.Get("Menge") == "2" && session.Values.Get("Fehler") == "Ereignis");
                    Assert.Equal(1, session.Database("Kunden")!.Current);
                    break;
                case FormObjectTypes.DatabaseNavigator:
                    var next = control.GetLogicalDescendants().OfType<Button>().Single(b => b.Name == obj.Id + "-showNext");
                    Click(next);
                    await Until(() => session.Database("Kunden")!.Current == 1);
                    break;
                case FormObjectTypes.DatabaseSearch:
                    Assert.IsType<TextBox>(control).Text = "Car";
                    await Until(() => session.Database("Kunden")!.Current == 2);
                    break;
                case FormObjectTypes.LabelPreview:
                    await Until(() => control.GetLogicalDescendants().OfType<Image>().Single().Source is not null);
                    break;
                case FormObjectTypes.DataInitialization:
                    var input = control.GetLogicalDescendants().OfType<TextBox>().Single();
                    Assert.Equal("4711", input.Text);
                    input.Text = "0815";
                    await Until(() => session.Values.Get("Artikel") == "0815");
                    break;
                case FormObjectTypes.PrinterSettings:
                    var printers = control.GetLogicalDescendants().OfType<ComboBox>().First();
                    Assert.Equal(["Zebra", "Lager"], printers.ItemsSource!.Cast<string>());
                    printers.SelectedIndex = 1;
                    await Until(() => session.Values.Get("Ergebnis") == "Lager");
                    break;
                case FormObjectTypes.PrintQuantity:
                    var boxes = control.GetLogicalDescendants().OfType<TextBox>().ToList();
                    boxes[0].Text = "5";
                    await Until(() => session.Values.Get("Menge") == "5");
                    boxes[1].Text = "2";
                    await Until(() => session.Values.Get("Fehler") == "2");
                    control.GetLogicalDescendants().OfType<CheckBox>().Single().IsChecked = true;
                    await Until(() => session.Values.Get("Menge") == "UNLIMITED");
                    break;
                case FormObjectTypes.Group:
                    Assert.True(shown.View.Controls.ContainsKey("kind"));
                    break;
            }
        });
    }

    [Fact]
    public void Eingabe_wird_an_der_Variable_geprueft_und_der_Fehler_am_Objekt_gezeigt()
    {
        UiSession.Run(async () =>
        {
            var document = FormTest.Document();
            document.SolutionVariables.Add(new PromptVariable { Name = "Zahl", DataType = InputDataType.Integer, AskAtPrint = false });
            var form = new FormDefinition { Id = "f" };
            var edit = Add(form, FormObjectTypes.EditField, ("variable", "Zahl"));
            using var shown = await Show(document, form);
            var box = shown.Control<TextBox>(edit.Id);
            box.Text = "abc";
            await Until(() => box.Classes.Contains("formError"));
            Assert.NotNull(shown.View.Errors[edit.Id]);
            box.Text = "12";
            await Until(() => !box.Classes.Contains("formError"));
        });
    }

    [Fact]
    public void Eingabemaske_Scan_Feld_und_Standardschaltflaeche()
    {
        UiSession.Run(async () =>
        {
            var form = new FormDefinition { Id = "f" };
            var masked = Add(form, FormObjectTypes.EditField, ("variable", "Ergebnis"), ("inputMask", "##-##"));
            var scan = Add(form, FormObjectTypes.EditField, ("variable", "Artikel"), ("scanField", "true"));
            var button = Add(form, FormObjectTypes.Button, ("isDefault", "true"));
            button.Events.Add(new FormEventBinding { Event = FormEvents.Click, Actions = [Set("Fehler", "gescannt {Artikel}")] });
            using var shown = await Show(FormTest.Document(), form);
            var mask = shown.Control<TextBox>(masked.Id);
            mask.Text = "1234";
            await Until(() => shown.Session.Values.Get("Ergebnis") == "12-34");
            Assert.Equal("12-34", mask.Text);
            var scanBox = shown.Control<TextBox>(scan.Id);
            scanBox.Text = "0815";
            await Until(() => shown.Session.Values.Get("Artikel") == "0815");
            scanBox.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
            await Until(() => shown.Session.Values.Get("Fehler") == "gescannt 0815", "Artikel=" + shown.Session.Values.Get("Artikel") + " Fehler=" + shown.Session.Values.Get("Fehler"));
        });
    }

    [Fact]
    public void Tastenkuerzel_einer_Schaltflaeche_loest_ihren_Klick_aus()
    {
        UiSession.Run(async () =>
        {
            var form = new FormDefinition { Id = "f" };
            var button = Add(form, FormObjectTypes.Button, ("shortcut", "Strg+P"));
            button.Events.Add(new FormEventBinding { Event = FormEvents.Click, Actions = [Set("Ergebnis", "Kürzel")] });
            using var shown = await Show(FormTest.Document(), form);
            shown.View.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.P, KeyModifiers = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control });
            await Until(() => shown.Session.Values.Get("Ergebnis") == "Kürzel");
        });
    }

    [Fact]
    public void Bedingte_Sichtbarkeit_und_Aktivierung_folgen_den_Werten()
    {
        UiSession.Run(async () =>
        {
            var form = new FormDefinition { Id = "f" };
            var text = Add(form, FormObjectTypes.Text, ("caption", "Hinweis"), ("visibleVariable", "Ergebnis"), ("visibleValue", "zeigen"));
            var edit = Add(form, FormObjectTypes.EditField, ("enabledVariable", "Menge"), ("enabledOperator", "notEqual"), ("enabledValue", "0"));
            using var shown = await Show(FormTest.Document(), form);
            Assert.False(shown.View.Controls[text.Id].IsVisible);
            Assert.True(shown.View.Controls[edit.Id].IsEnabled);
            await shown.Session.SetValueAsync("Ergebnis", "zeigen", CancellationToken.None);
            await shown.Session.SetValueAsync("Menge", "0", CancellationToken.None);
            await Until(() => shown.View.Controls[text.Id].IsVisible && !shown.View.Controls[edit.Id].IsEnabled);
        });
    }

    [Fact]
    public void Zeitgeber_loest_periodisch_aus()
    {
        UiSession.Run(async () =>
        {
            var form = new FormDefinition { Id = "f" };
            form.Set("timerInterval", "20");
            form.Events.Add(new FormEventBinding { Event = FormEvents.Timer, Actions = [FormTest.A(FormActionTypes.SetVariable, ("variable", "Menge"), ("step", "1"))] });
            using var shown = await Show(FormTest.Document(), form);
            await Until(() => FormAccess.ToInt(shown.Session.Values.Get("Menge")) >= 3, "Zeitgeber");
        });
    }

    [Fact]
    public void Nach_dem_Druck_werden_Felder_zurueckgesetzt()
    {
        UiSession.Run(async () =>
        {
            var form = new FormDefinition { Id = "f" };
            var edit = Add(form, FormObjectTypes.EditField, ("variable", "Artikel"), ("resetAfterPrint", "clear"));
            var button = Add(form, FormObjectTypes.Button);
            button.Events.Add(new FormEventBinding { Event = FormEvents.Click, Actions = [FormTest.Open(FormTest.A(FormActionTypes.PrintLabel))] });
            using var shown = await Show(FormTest.Document(), form);
            var box = shown.Control<TextBox>(edit.Id);
            box.Text = "999";
            await Until(() => shown.Session.Values.Get("Artikel") == "999");
            Click(shown.Control<Button>(button.Id));
            await Until(() => shown.Printing.Sent.Count == 1 && box.Text == "");
            Assert.Contains("Nr. 999", shown.Printing.Text(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public void Serielle_Daten_gehen_gefiltert_in_die_Variable_und_loesen_das_Ereignis_aus()
    {
        UiSession.Run(async () =>
        {
            var serial = new TestSerial();
            var document = FormTest.Document();
            var form = new FormDefinition
            {
                Id = "f",
                SerialPorts = [new FormSerialPort { Port = "COM7", Variable = "Ergebnis", InitData = "W<CR>", FilterStart = "GS,", FilterEnd = "<CR>" }],
                Events = [new FormEventBinding { Event = FormEvents.SerialData, Actions = [Set("Fehler", "Waage {Ergebnis}")] }],
            };
            document.Forms.Add(form);
            var view = new FormView(null, new FormServices { Printing = new TestPrinting(), Serial = serial }, FormActionPolicy.AllowAll);
            var window = new Window { Content = view };
            window.Show();
            try
            {
                await view.OpenAsync(document, null, "f", null);
                Assert.Equal("COM7", Assert.Single(serial.Opened).Port);
                Assert.Equal("W\r", System.Text.Encoding.UTF8.GetString(serial.Written[0]));
                serial.Push(System.Text.Encoding.UTF8.GetBytes("ST,GS,  1.25"));
                serial.Push(System.Text.Encoding.UTF8.GetBytes("kg\r\n"));
                await Until(() => view.Session!.Values.Get("Fehler") == "Waage   1.25kg");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Fact]
    public void Inaktivitaet_loest_nach_der_eingestellten_Zeit_aus()
    {
        UiSession.Run(async () =>
        {
            var form = new FormDefinition { Id = "f" };
            form.Set("inactivitySeconds", "1");
            form.Events.Add(new FormEventBinding { Event = FormEvents.Inactivity, Actions = [Set("Ergebnis", "inaktiv")] });
            using var shown = await Show(FormTest.Document(), form);
            await Until(() => shown.Session.Values.Get("Ergebnis") == "inaktiv", "Inaktivität");
        });
    }

    [Fact]
    public void Daten_Initialisierung_laedt_vorlaeufige_Werte()
    {
        UiSession.Run(async () =>
        {
            var document = FormTest.Document();
            var prompt = (PromptVariable)document.PrimaryLabel.Variables[0];
            prompt.DefaultValue = "";
            prompt.SampleValue = "Muster";
            var form = new FormDefinition { Id = "f" };
            Add(form, FormObjectTypes.DataInitialization, ("label", "etikett"), ("loadProvisionalValues", "true"));
            using var shown = await Show(document, form);
            Assert.Equal("Muster", shown.Session.Values.Get("Artikel"));
        });
    }

    [Fact]
    public void Formular_im_Fenster_mit_Debugger_zeigt_jede_Aktion()
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var document = FormTest.Document();
            var form = new FormDefinition { Id = "f", Name = "Station" };
            form.Set("title", "Station {Menge}");
            form.Set("allowClose", "false");
            form.Events.Add(new FormEventBinding { Event = FormEvents.Loaded, Actions = [Set("Ergebnis", "geladen")] });
            document.Forms.Add(form);
            var window = await FormRunnerWindow.OpenAsync(null, state, document, null, "f", new Dictionary<string, string> { ["Menge"] = "7" }, debug: true);
            try
            {
                await Until(() => window.TraceLines.Count > 0);
                Assert.Equal("Station 7", window.Title);
                Assert.Contains(window.TraceLines, l => l.Contains(FormCatalog.ActionName(FormActionTypes.SetVariable), StringComparison.Ordinal));
                Assert.Equal("geladen", window.View.Session!.Values.Get("Ergebnis"));
                // Schließen ist nicht erlaubt: das Fenster bleibt offen
                window.Close();
                Dispatcher.UIThread.RunJobs();
                Assert.True(window.IsVisible);
                await window.View.Session.RunAsync([FormTest.A(FormActionTypes.Quit)], "Test", CancellationToken.None);
                await Until(() => !window.IsVisible, "Beenden schließt das Fenster");
            }
            finally
            {
                if (window.IsVisible) window.Close();
            }
        });
    }
}
