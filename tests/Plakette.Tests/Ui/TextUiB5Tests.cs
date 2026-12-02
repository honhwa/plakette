// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Tests.Rendering;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>B5 im Designer ohne Bildschirm: Schriftliste, Größe in pt, Stile, Tastenkürzel, Abstände, Effekte, Maske, Textfeld.</summary>
[Collection("Schriften")]
public sealed class TextUiB5Tests
{
    private static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    private static (AppState State, MainWindow Window, DesignerPage Page, TextItem Text) Open()
    {
        var state = AppState.OpenDemo(strict: false);
        var window = new MainWindow(state) { Width = 1400, Height = 900 };
        window.Show();
        window.ShowPage("designer");
        Dispatcher.UIThread.RunJobs();
        var page = (DesignerPage)window.PageFor("designer");
        var text = state.Document.Items.OfType<TextItem>().First(t => t.Font == TextFont.Printer);
        page.Session.Select([text.Id]);
        Dispatcher.UIThread.RunJobs();
        return (state, window, page, text);
    }

    private static void Type(TextBoxField field, string text)
    {
        field.TextBox.Focus();
        field.TextBox.Text = text;
        field.Commit();
    }

    private static Button ButtonNamed(Control root, string name) =>
        root.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);

    private static FontPickerField Picker(DesignerPage page) => page.Properties.Fields.OfType<FontPickerField>().Single();

    [Fact]
    public void Schriftliste_zeigt_Druckerschriften_mit_Symbol_und_waehlt_die_Schriftart()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, text) = Open();
            using var owner = state;
            try
            {
                var picker = Picker(page);
                Assert.Equal("0", picker.Entries[0].Name);
                Assert.True(picker.Entries.Take(9).All(e => e.IsPrinterFont));
                Assert.Contains(picker.Entries, e => !e.IsPrinterFont && e.Name == "Inter");
                Assert.Equal(0, picker.ComboBox.SelectedIndex);
                var first = (StackPanel)((ComboBoxItem)picker.ComboBox.Items[0]!).Content!;
                Assert.Equal(FontPickerField.PrinterGlyph, ((Avalonia.Controls.TextBlock)first.Children[0]).Text);

                picker.Select("C", printerFont: true);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(TextFont.Printer, text.Font);
                Assert.Equal("C", text.PrinterFont);
                Assert.Contains("18 × 10", Picker(page).Entries.Select(e => FontPickerField.Label(e, 203)).First(l => l.StartsWith("C ", StringComparison.Ordinal)), StringComparison.Ordinal);
                var info = page.Properties.Fields.OfType<InfoField>().Select(f => f.Text).OfType<string>().FirstOrDefault(t => t.Contains("18 × 10", StringComparison.Ordinal));
                Assert.NotNull(info);

                Picker(page).Select("Inter", printerFont: false);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(TextFont.Graphic, text.Font);
                Assert.Null(text.FontFamily);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Filter_nur_Druckerschriften_wird_gemerkt()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, _) = Open();
            using var owner = state;
            try
            {
                var filter = page.Properties.Field<CheckField>(TextStrings.Text_Props_PrinterFontsOnly)!;
                filter.CheckBox.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.True(state.Settings.PrinterFontsOnly);
                Assert.All(Picker(page).Entries, e => Assert.True(e.IsPrinterFont));
                state.UpdateSettings(s => s with { SystemFonts = Core.Settings.SystemFontsMode.NeverHide });
                page.Properties.Rebuild();
                Assert.Null(page.Properties.Field<CheckField>(TextStrings.Text_Props_PrinterFontsOnly));
                Assert.Contains(Picker(page).Entries, e => !e.IsPrinterFont);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Groesse_in_pt_Stufen_und_Breitenfaktor()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, text) = Open();
            using var owner = state;
            try
            {
                Type(page.Properties.Field<NumberField>(TextStrings.Text_Props_SizePt)!, "12");
                Assert.Equal(12 * 25.4 / 72, text.FontHeightMm, 3);
                ButtonNamed(page.Properties, TextStrings.Text_Props_Grow).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(14 * 25.4 / 72, text.FontHeightMm, 2);
                ButtonNamed(page.Properties, TextStrings.Text_Props_Shrink).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                ButtonNamed(page.Properties, TextStrings.Text_Props_Shrink).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(11 * 25.4 / 72, text.FontHeightMm, 2);

                Type(page.Properties.Field<NumberField>(TextStrings.Text_Props_Scaling)!, "50");
                Assert.Equal(50, text.FontScalePercent);
                Assert.Null(text.FontWidthMm);
                ButtonNamed(page.Properties, TextStrings.Text_Props_ResetScaling).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(100, text.FontScalePercent);
                Assert.Equal(PropertyPanel.MmPerPoint * 4, PropertyPanel.Step(PropertyPanel.MmPerPoint * 4.5, -1), 3);
                Assert.Equal(TextItemBase.MaxFontMm, PropertyPanel.Step(TextItemBase.MaxFontMm, +1));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Stile_Abstaende_Effekte_und_Maske_wirken_auf_den_Text()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, text) = Open();
            using var owner = state;
            try
            {
                page.Properties.Field<CheckField>(TextStrings.Text_Props_Underline)!.CheckBox.IsChecked = true;
                page.Properties.Field<CheckField>(TextStrings.Text_Props_Strikeout)!.CheckBox.IsChecked = true;
                Type(page.Properties.Field<NumberField>(TextStrings.Text_Props_CharacterSpacing)!, "0,5");
                Type(page.Properties.Field<NumberField>(TextStrings.Text_Props_LineSpacing)!, "1");
                page.Properties.Field<CheckField>(TextStrings.Text_Props_Mirror)!.CheckBox.IsChecked = true;
                page.Properties.Field<CheckField>(TextStrings.Text_Props_RightToLeft)!.CheckBox.IsChecked = true;
                page.Properties.Field<CheckField>(TextStrings.Text_Props_Stacked)!.CheckBox.IsChecked = true;
                Assert.True(text.Underline && text.Strikeout && text.Mirror && text.RightToLeft && text.Stacked);
                Assert.Equal(0.5, text.CharacterSpacingMm);
                Assert.Equal(1, text.LineSpacingMm);

                Type(page.Properties.Field<TextField>(TextStrings.Text_Props_Mask)!, "**-**");
                Assert.Equal("**-**", text.Rules!.Mask);
                Type(page.Properties.Field<TextField>(TextStrings.Text_Props_MaskCharacter)!, "##");
                Assert.Equal("*", text.Rules.MaskCharacter);
                Type(page.Properties.Field<TextField>(TextStrings.Text_Props_MaskCharacter)!, "#");
                Assert.Equal("#", text.Rules.MaskCharacter);
                Type(page.Properties.Field<TextField>(TextStrings.Text_Props_Mask)!, "");
                Type(page.Properties.Field<TextField>(TextStrings.Text_Props_MaskCharacter)!, "*");
                Assert.Null(text.Rules?.Mask);
                // Kein Fehler am Objekt: alles dargestellt
                Assert.Null(page.Properties.ItemError(text));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Strg_B_I_U_schalten_den_Stil_der_gewaehlten_Texte()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, text) = Open();
            using var owner = state;
            try
            {
                page.Canvas.Focus();
                window.KeyPressQwerty(PhysicalKey.B, Command);
                window.KeyPressQwerty(PhysicalKey.I, Command);
                window.KeyPressQwerty(PhysicalKey.U, Command);
                Dispatcher.UIThread.RunJobs();
                Assert.True(text.Bold);
                Assert.True(text.Italic);
                Assert.True(text.Underline);
                window.KeyPressQwerty(PhysicalKey.B, Command);
                Assert.False(text.Bold);
                page.Session.Select([]);
                Assert.False(TextShortcuts.Toggle(page.Session, Key.B));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Neuer_Text_bekommt_die_Standard_Druckerschrift()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, text) = Open();
            using var owner = state;
            try
            {
                text.PrinterFont = "D";
                page.Properties.Rebuild();
                ButtonNamed(page.Properties, TextStrings.Text_Props_SetDefault).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("D", state.Settings.DefaultPrinterFont);
                page.InsertText.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                Dispatcher.UIThread.RunJobs();
                var inserted = (TextItem)state.Document.Items[^1];
                Assert.Equal("D", inserted.PrinterFont);
                Assert.Equal("0", TextDefaults.Apply(new TextItem(), state.Settings with { DefaultPrinterFont = "0" }) is TextItem t && t.PrinterFont is null ? "0" : "?");
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void Textfeld_hat_Rahmen_Auto_Fit_Groessengruppe_und_Konturen()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, _) = Open();
            using var owner = state;
            try
            {
                var box = new TextBoxItem { Id = "feld", X = 2, Y = 2, Content = "Ein Textfeld" };
                page.Session.Edit(d => d.Items.Add(box));
                page.Session.Select([box.Id]);
                Dispatcher.UIThread.RunJobs();
                var autoFit = page.Properties.Field<ChoiceField<TextAutoFit>>(ObjectStrings.Object_Props_AutoFit)!;
                autoFit.ComboBox.SelectedIndex = 1;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(TextAutoFit.FontSize, box.AutoFit);
                Type(page.Properties.Field<NumberField>(ObjectStrings.Object_Props_MinFont)!, "2");
                Assert.Equal(2, box.AutoFitMinFontMm!.Value, 3);
                Type(page.Properties.Field<TextField>(ObjectStrings.Object_Props_SizeGroup)!, "Preise");
                Assert.Equal("Preise", box.SizeGroup);
                page.Properties.Field<ChoiceField<TextContour>>(ObjectStrings.Object_Props_ContourLeft)!.ComboBox.SelectedIndex = 4;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(TextContour.TopCut, box.ContourLeft);
                Assert.NotNull(page.Properties.Field<NumberField>(ObjectStrings.Object_Props_ContourWidth));
                page.Properties.Field<CheckField>(ObjectStrings.Object_Props_IgnoreOverflow)!.CheckBox.IsChecked = true;
                Assert.True(box.IgnoreOverflow);
                Assert.Null(page.Properties.ItemError(box));
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task Dialogmodell_laedt_eine_Schrift_in_eine_Datei()
    {
        using var temp = new TempFolder();
        string before = PrinterFontStore.Directory;
        try
        {
            PrinterFontStore.Directory = temp.File("store");
            var model = new FontDownloadModel();
            Assert.Equal(TextStrings.Text_Download_NoFile, model.Build().Error);
            model.SetFile("Mein Font.ttf", TextFontsB5Tests.InterBytes());
            Assert.Equal("E:MEINFONT.TTF", model.Name);
            Assert.Equal(TextStrings.Text_Download_NoPrinters, model.Build().Error);
            model.Printer = new PrinterDefinition("p", "Datei", PrinterKind.File, temp.File("font.zpl"));
            model.Alias = "ab";
            Assert.NotNull(model.Build().Error);
            model.Alias = "z";
            var (ok, message) = await model.SendAsync(null, CancellationToken.None);
            Assert.True(ok, message);
            Assert.EndsWith("^CWZ,E:MEINFONT.TTF\n^XZ\n", File.ReadAllText(temp.File("font.zpl")), StringComparison.Ordinal);
            model.SetFile("x.otf", TextFontsB5Tests.InterBytes());
            Assert.Equal(FontDownloadCommand.Unbounded, model.Command);
        }
        finally
        {
            PrinterFontStore.Directory = before;
        }
    }
}
