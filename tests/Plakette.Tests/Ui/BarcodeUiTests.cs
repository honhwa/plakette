// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>Die Barcode-Karten des Designers (B6) ohne Bildschirm: Typ, Klarschrift, Prüfziffer, Details, GS1-Assistent, strukturierter Inhalt, Inhaltsregeln, Größe in Modulschritten.</summary>
public sealed class BarcodeUiTests
{
    private static (AppState State, MainWindow Window, DesignerPage Page, BarcodeItem Barcode) Open(BarcodeItem barcode)
    {
        var state = AppState.OpenDemo(strict: false);
        var window = new MainWindow(state) { Width = 1400, Height = 900 };
        window.Show();
        window.ShowPage("designer");
        Dispatcher.UIThread.RunJobs();
        var page = (DesignerPage)window.PageFor("designer");
        var inserted = (BarcodeItem)page.Session.Insert(barcode);
        page.Session.Select([inserted.Id]);
        Dispatcher.UIThread.RunJobs();
        return (state, window, page, inserted);
    }

    private static BarcodeItem Current(AppState state, string id) => state.Document.Items.OfType<BarcodeItem>().Single(b => b.Id == id);

    /// <summary>Eintrag einer Auswahl nach seiner Beschriftung wählen.</summary>
    private static void Choose<T>(DesignerPage page, string label, string item)
    {
        var field = page.Properties.Field<ChoiceField<T>>(label) ?? throw new InvalidOperationException(label);
        int index = field.ComboBox.Items.OfType<ComboBoxItem>().ToList().FindIndex(i => (string?)i.Content == item);
        Assert.True(index >= 0, item);
        field.ComboBox.SelectedIndex = index;
        Dispatcher.UIThread.RunJobs();
    }

    private static void Type(TextBoxField field, string text)
    {
        field.TextBox.Focus();
        field.TextBox.Text = text;
        field.Commit();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Click(string label, DesignerPage page)
    {
        var button = page.Properties.GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == label);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void Typ_wechseln_zeigt_die_Karten_der_Symbologie()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, barcode) = Open(new BarcodeItem { Content = "ABC" });
            using var owner = state;
            try
            {
                string id = barcode.Id;
                Choose<Symbology>(page, DesignerStrings.Designer_Props_Symbology, PropertyPanel.SymbologyLabel(Symbology.Code39));
                Assert.Equal(Symbology.Code39, Current(state, id).Symbology);
                Assert.NotNull(page.Properties.Field<NumberField>(DesignerStrings.Designer_Props_Ratio));
                Assert.NotNull(page.Properties.Field<CheckField>(BarcodeStrings.Barcode_Props_CheckDigitInclude));
                Assert.NotNull(page.Properties.Field<IntegerField>(BarcodeStrings.Barcode_Props_InterCharacterGap));
                Assert.NotNull(page.Properties.Field<CheckField>(BarcodeStrings.Barcode_Props_StartStop));
                Assert.Contains(page.Properties.Fields.OfType<InfoField>(), f => f.Text?.Contains("mil", StringComparison.Ordinal) == true);

                // Prüfziffer einschalten → Verfahren und Klarschrift-Option
                var include = page.Properties.Field<CheckField>(BarcodeStrings.Barcode_Props_CheckDigitInclude)!;
                include.CheckBox.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.True(Current(state, id).CheckDigit);
                Assert.NotNull(page.Properties.Field<ChoiceField<bool>>(BarcodeStrings.Barcode_Props_CheckDigitMode));

                // ITF-14 bekommt einen Rahmen aus Trägerbalken
                Choose<Symbology>(page, DesignerStrings.Designer_Props_Symbology, PropertyPanel.SymbologyLabel(Symbology.Itf14));
                Assert.Equal(BearerBar.Frame, Current(state, id).BearerBar);
                Assert.NotNull(page.Properties.Field<IntegerField>(BarcodeStrings.Barcode_Props_BearerThickness));

                // 2D: QR-Code mit Version und Codepage, ohne Klarschrift
                Choose<Symbology>(page, DesignerStrings.Designer_Props_Symbology, PropertyPanel.SymbologyLabel(Symbology.QrCode));
                Assert.NotNull(page.Properties.Field<ChoiceField<int>>(BarcodeStrings.Barcode_Props_Version));
                Assert.NotNull(page.Properties.Field<ChoiceField<int?>>(BarcodeStrings.Barcode_Props_CodePage));
                Assert.Null(page.Properties.Field<ChoiceField<HumanReadablePosition>>(DesignerStrings.Designer_Props_HumanReadable));

                // Nicht kodierte Typen bietet die Auswahl nicht an
                var types = page.Properties.Field<ChoiceField<Symbology>>(DesignerStrings.Designer_Props_Symbology)!;
                Assert.DoesNotContain(types.ComboBox.Items.OfType<ComboBoxItem>(), i => (string?)i.Content == "Codablock F");
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void GS1_Assistent_baut_den_Inhalt_aus_Datenbezeichnern_und_prueft_sie()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, barcode) = Open(new BarcodeItem { Symbology = Symbology.Gs1_128, Content = "(01)0952123454321" });
            using var owner = state;
            try
            {
                string id = barcode.Id;
                // 13 Ziffern für (01): Fehler in der Zeile
                Assert.Contains(page.Properties.Fields.OfType<InfoField>(), f => f.Text?.Contains("(01)", StringComparison.Ordinal) == true);
                var value = page.Properties.Field<TextField>(string.Format(System.Globalization.CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Gs1_Value, 1))!;
                Type(value, "09521234543213");
                Assert.Equal("(01)09521234543213", Current(state, id).Content);
                Click(BarcodeStrings.Barcode_Gs1_Add, page);
                Assert.Equal("(01)09521234543213(10)", Current(state, id).Content);
                var lot = page.Properties.Field<TextField>(string.Format(System.Globalization.CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Gs1_Value, 2))!;
                Type(lot, "{Charge}");
                Assert.Equal("(01)09521234543213(10){Charge}", Current(state, id).Content);
                Type(lot, "A(B");
                Assert.Equal("(01)09521234543213(10){Charge}", Current(state, id).Content);
                Assert.Equal(BarcodeStrings.Barcode_Gs1_ValueBrackets, lot.ErrorText);
                Click(BarcodeStrings.Barcode_Gs1_Remove, page);
                Assert.Equal("(10){Charge}", Current(state, id).Content);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Strukturierter_Inhalt_legt_eine_Funktion_an_und_zeigt_ihre_Felder()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, barcode) = Open(new BarcodeItem { Symbology = Symbology.DataMatrix, Content = "X" });
            using var owner = state;
            try
            {
                string id = barcode.Id;
                Click(BarcodeStrings.Barcode_Structured_Hibc, page);
                var function = Assert.IsType<HibcFunction>(state.Document.PrimaryLabel.Functions.Single());
                Assert.Equal("HIBC", function.Name);
                Assert.Equal("{HIBC}", Current(state, id).Content);
                Type(page.Properties.Field<TextField>(BarcodeStrings.Barcode_Hibc_LabelerField)!, "A123");
                Type(page.Properties.Field<TextField>(BarcodeStrings.Barcode_Hibc_ProductField)!, "BJC5");
                Type(page.Properties.Field<TextField>(BarcodeStrings.Barcode_Hibc_UnitField)!, "1");
                function = Assert.IsType<HibcFunction>(state.Document.PrimaryLabel.Functions.Single());
                Assert.Equal("A123", function.LabelerId);
                page.Properties.Refresh();
                Assert.Contains(page.Properties.Fields.OfType<InfoField>(), f => f.Text?.Contains("+A123BJC51", StringComparison.Ordinal) == true);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Inhaltsmaske_und_Regeln_am_Barcode()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, barcode) = Open(new BarcodeItem { Content = "AD951" });
            using var owner = state;
            try
            {
                string id = barcode.Id;
                Type(page.Properties.Field<TextField>(BarcodeStrings.Barcode_Props_Mask)!, "**C - **/*/");
                Assert.Equal("**C - **/*/", Current(state, id).Rules!.Mask);
                Assert.Null(page.Session.Analysis.For(Current(state, id))!.Error);
                Type(page.Properties.Field<TextField>(BarcodeStrings.Barcode_Props_Mask)!, "");
                Assert.Null(Current(state, id).Rules);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Groesse_aendern_in_Modulschritten()
    {
        UiSession.Run(() =>
        {
            var (state, window, page, barcode) = Open(new BarcodeItem { Content = "MODUL", ModuleWidthDots = 2, HeightMm = 10 });
            using var owner = state;
            try
            {
                Assert.NotEqual(ResizeHandle.None, DesignerSession.HandlesFor(barcode));
                var original = page.Session.ModelBoundsOf(barcode);
                // Doppelt so breit: Modul 4; 5 mm höher: Striche 15 mm
                DesignerSession.ApplyBounds(barcode, original with { Width = original.Width * 2, Height = original.Height + 5 }, original);
                Assert.Equal(4, barcode.ModuleWidthDots);
                Assert.Equal(15, barcode.HeightMm, 3);
                var qr = new BarcodeItem { Symbology = Symbology.QrCode, ModuleWidthDots = 3 };
                BarcodeResize.Apply(qr, false, 0, true, 20, 0, 10);
                Assert.Equal(6, qr.ModuleWidthDots);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }
}
