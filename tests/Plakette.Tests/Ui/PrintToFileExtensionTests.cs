// SPDX-License-Identifier: MIT
using System.Text;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Pages;
using Plakette.UI.Printers;

namespace Plakette.Tests.Ui;

/// <summary>
/// Spezifikation 0.3 §4.2 „Druck in Datei“, §7 C1 Abnahme 4 (ohne Bildschirm): Der Inhalt der Datei ist die aufgelöste
/// Sprache (EPL2 als EPL2, Raster als PDF), Endung, Dateityp-Name und Muster des Speichern-Dialogs kommen aus dem Katalog,
/// und eine Datei, die Plakette als Etikett öffnet (<c>.plakette</c>, <c>.nlbl</c>, <c>.lbl</c>), wird nie überschrieben.
/// </summary>
public sealed class PrintToFileExtensionTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 8, 30, 0, TimeSpan.FromHours(1));

    private static LabelDocument Label(PrinterLanguage language)
    {
        var doc = new LabelDocument { Setup = { Dpi = 203, WidthMm = 30, HeightMm = 15 } };
        doc.Setup.Printer = new PrinterBinding { Language = language };
        doc.Items.Add(new LineItem { Id = "l1", X = 2, Y = 2, LengthMm = 20, ThicknessMm = 0.5 });
        doc.Items.Add(new TextItem { Id = "t1", X = 2, Y = 5, Content = "AB", FontHeightMm = 3 });
        return doc;
    }

    /// <summary>
    /// Hauptfenster mit <paramref name="document"/>, ohne Drucker, Seite Drucken; Meldungen werden gesammelt.
    /// <paramref name="notPrinted"/>: Sprachen, die dabei als bekannt, aber noch nicht gedruckt gelten (Test-Haken des Katalogs).
    /// </summary>
    private static void WithPrintPage(LabelDocument document, Func<AppState, PrintPage, List<string>, Task> test, params PrinterLanguage[] notPrinted)
    {
        UiSession.Run(async () =>
        {
            using var hidden = PrinterLanguageCatalog.TreatAsNotPrintedForTests(notPrinted);
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [], DefaultPrinterId = null });
            state.ReplaceDocument(document, edited: false);
            var notices = new List<string>();
            state.Notice += (_, text) => notices.Add(text);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                await test(state, page, notices);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Theory]
    [InlineData(PrinterLanguage.Zpl, "*.zpl", "zpl")]
    [InlineData(PrinterLanguage.Epl2, "*.epl", "epl")]
    [InlineData(PrinterLanguage.Cpcl, "*.cpcl", "cpcl")]
    [InlineData(PrinterLanguage.Tspl, "*.tspl", "tspl")]
    [InlineData(PrinterLanguage.Dpl, "*.dpl", "dpl")]
    [InlineData(PrinterLanguage.Sbpl, "*.sbpl", "sbpl")]
    [InlineData(PrinterLanguage.Raster, "*.pdf", "pdf")]
    [InlineData(PrinterLanguage.Jscript, "*.jscript", "jscript")]
    [InlineData(PrinterLanguage.BrotherQl, "*.bin", "bin")]
    public void Speichern_Dialog_nach_der_Sprache(PrinterLanguage language, string pattern, string extension)
    {
        var type = PrintPage.FileType(language);
        Assert.Equal([pattern], type.Patterns);
        Assert.Equal(PrinterLanguages.FileTypeName(language), type.Name);
        Assert.False(string.IsNullOrWhiteSpace(type.Name));
        Assert.Equal(extension, PrintToFile.DefaultExtension(language));
        Assert.Equal(language == PrinterLanguage.Raster ? "application/pdf" : "text/plain", Assert.Single(type.MimeTypes!));
        Assert.Equal(language == PrinterLanguage.Zpl ? PrintStrings.Print_Page_SaveZplTitle : string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_File_SaveTitle, PrinterLanguages.DataName(language)),
            PrintPage.SaveTitle(language));
        // Knopf in der Sprache der Datei: ZPL wie bisher, sonst nie „als ZPL“; Raster heißt PDF
        Assert.Equal(language == PrinterLanguage.Zpl ? PrintStrings.Print_Page_SaveZpl : string.Format(System.Globalization.CultureInfo.CurrentCulture, DeviceStrings.Device_File_SaveButton, PrinterLanguages.DataName(language)),
            PrintPage.SaveButtonText(language));
        Assert.Equal(language == PrinterLanguage.Raster ? DeviceStrings.Device_File_Pdf : PrinterLanguages.DisplayName(language), PrinterLanguages.DataName(language));
    }

    /// <summary>
    /// §7 C1 Abnahme 4: Was der Knopf „Druckdaten speichern …“ dem Speichern-Dialog wirklich übergibt (Endung, Dateityp mit
    /// Muster, Titel) – nach der Sprache des Etiketts bzw. des gewählten Druckers. Der Dialog wird abgebrochen, nichts geschrieben.
    /// </summary>
    [Theory]
    [InlineData(PrinterLanguage.Epl2, null)]
    [InlineData(PrinterLanguage.Zpl, PrinterLanguage.Epl2)]
    [InlineData(PrinterLanguage.Zpl, null)]
    public void Speichern_Dialog_bekommt_Endung_und_Dateityp_der_Sprache(PrinterLanguage label, PrinterLanguage? printerLanguage)
    {
        using var temp = new TempFolder();
        var expected = printerLanguage ?? label;
        string extension = expected == PrinterLanguage.Epl2 ? "epl" : "zpl";
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var printers = printerLanguage is { } language
                ? new[] { new PrinterDefinition("f", "Datei", PrinterKind.File, temp.File("drucker." + extension)) { Language = language } }
                : [];
            state.UpdateSettings(s => s with { Printers = printers, DefaultPrinterId = printers.Length > 0 ? "f" : null });
            state.ReplaceDocument(Label(label), edited: false);
            Avalonia.Platform.Storage.FilePickerSaveOptions? asked = null;
            var notices = new List<string>();
            state.Notice += (_, text) => notices.Add(text);
            var window = new MainWindow(state);
            // Nach dem Fenster: es setzt sonst seinen eigenen Dateidialog
            state.Storage = () => ShortcutUiTests.CallProxy.Create<Avalonia.Platform.Storage.IStorageProvider>((method, args) => method.Name switch
            {
                "get_CanOpen" or "get_CanSave" => true,
                "get_CanPickFolder" => false,
                nameof(Avalonia.Platform.Storage.IStorageProvider.SaveFilePickerAsync) => Picked(args),
                nameof(Avalonia.Platform.Storage.IStorageProvider.TryGetFolderFromPathAsync) => Task.FromResult<Avalonia.Platform.Storage.IStorageFolder?>(null),
                nameof(Avalonia.Platform.Storage.IStorageProvider.TryGetFileFromPathAsync) => Task.FromResult<Avalonia.Platform.Storage.IStorageFile?>(null),
                _ => throw new NotSupportedException(method.Name),
            });
            Task<Avalonia.Platform.Storage.IStorageFile?> Picked(object?[]? args)
            {
                asked = (Avalonia.Platform.Storage.FilePickerSaveOptions)args![0]!;
                return Task.FromResult<Avalonia.Platform.Storage.IStorageFile?>(null);
            }
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                page.SaveZplButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                for (int i = 0; i < 500 && asked is null; i++)
                {
                    Dispatcher.UIThread.RunJobs();
                    await Task.Delay(10);
                }
                Assert.True(asked is not null, string.Join(" | ", notices));
                Assert.Equal(extension, asked.DefaultExtension);
                var type = Assert.Single(asked.FileTypeChoices!);
                Assert.Equal(["*." + extension], type.Patterns);
                Assert.Equal(PrinterLanguages.FileTypeName(expected), type.Name);
                Assert.Equal(PrintPage.SaveTitle(expected), asked.Title);
                Assert.Empty(Directory.GetFiles(temp.Path));
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Meldung_Knopf_und_Hinweis_nennen_die_Sprache_der_Datei()
    {
        using var temp = new TempFolder();
        var path = temp.File("auftrag.epl");
        WithPrintPage(Label(PrinterLanguage.Epl2), async (_, page, notices) =>
        {
            Assert.Equal(PrintPage.SaveButtonText(PrinterLanguage.Epl2), page.SaveZplText.Text);
            Assert.Contains("EPL2", page.SaveZplText.Text, StringComparison.Ordinal);
            Assert.DoesNotContain("ZPL", page.NoPrinterText.Text ?? "", StringComparison.Ordinal);
            await page.SaveZplToAsync(path);
            Assert.Contains(PrinterLanguages.SavedMessage(1, path, PrinterLanguage.Epl2), notices);
            Assert.Contains("EPL2", PrinterLanguages.SavedMessage(1, path, PrinterLanguage.Epl2), StringComparison.Ordinal);
            Assert.DoesNotContain(notices, n => n.Contains("ZPL", StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Raster_mit_Anhaengen_ersetzt_die_Datei_durch_ein_einziges_PDF()
    {
        using var temp = new TempFolder();
        var path = temp.File("auftrag.pdf");
        WithPrintPage(Label(PrinterLanguage.Raster), async (_, page, notices) =>
        {
            var controls = page.JobControls;
            controls.ToFile.IsChecked = true;
            controls.Append.IsChecked = true;
            page.RefreshNow();
            // Ein PDF lässt sich nicht anhängen: das Kästchen ist gesperrt
            Assert.False(controls.Append.IsEnabled);
            await page.SaveZplToAsync(path);
            var first = File.ReadAllBytes(path);
            await page.SaveZplToAsync(path);
            var second = File.ReadAllBytes(path);
            Assert.Equal(first.Length, second.Length);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(Encoding.Latin1.GetString(second), "%PDF"));
            Assert.Contains(notices, n => n.Contains(DeviceStrings.Device_File_PdfReplaced, StringComparison.Ordinal)
                && n.Contains(PrinterLanguages.SavedMessage(1, path, PrinterLanguage.Raster), StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Rohsprache_mit_Anhaengen_haengt_weiter_an()
    {
        using var temp = new TempFolder();
        var path = temp.File("auftrag.epl");
        WithPrintPage(Label(PrinterLanguage.Epl2), async (_, page, notices) =>
        {
            var controls = page.JobControls;
            controls.ToFile.IsChecked = true;
            controls.Append.IsChecked = true;
            page.RefreshNow();
            Assert.True(controls.Append.IsEnabled);
            await page.SaveZplToAsync(path);
            var first = File.ReadAllBytes(path);
            await page.SaveZplToAsync(path);
            Assert.Equal([.. first, .. first], File.ReadAllBytes(path));
            Assert.DoesNotContain(notices, n => n.Contains(DeviceStrings.Device_File_PdfReplaced, StringComparison.Ordinal));
        });
    }

    [Fact]
    public void Druck_in_Datei_von_der_Seite_Drucken_schreibt_EPL2()
    {
        using var temp = new TempFolder();
        var path = temp.File("auftrag.epl");
        var doc = Label(PrinterLanguage.Epl2);
        var expected = PrinterLanguages.WriteJob(new PrintJob(LabelFileCopy(doc), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(Now), PrinterLanguage.Epl2);
        WithPrintPage(doc, async (_, page, notices) =>
        {
            Assert.Equal(PrinterLanguage.Epl2, page.FileLanguage);
            await page.SaveZplToAsync(path);
            Assert.True(File.Exists(path), string.Join(" | ", notices));
            Assert.Equal(expected, File.ReadAllBytes(path));
        });
    }

    [Fact]
    public void Druck_in_Datei_Raster_schreibt_PDF()
    {
        using var temp = new TempFolder();
        var path = temp.File("auftrag.pdf");
        WithPrintPage(Label(PrinterLanguage.Raster), async (_, page, notices) =>
        {
            Assert.Equal(PrinterLanguage.Raster, page.FileLanguage);
            await page.SaveZplToAsync(path);
            Assert.True(File.Exists(path), string.Join(" | ", notices));
            Assert.Equal("%PDF", Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 4));
        });
    }

    [Fact]
    public void Druck_in_Datei_noch_nicht_gedruckte_Sprache_schreibt_nichts()
    {
        using var temp = new TempFolder();
        var path = temp.File("auftrag.bin");
        // Seit C2/C4 druckt Plakette jede bekannte Sprache: Brother QL gilt hier über den Test-Haken als noch nicht gedruckt
        WithPrintPage(Label(PrinterLanguage.BrotherQl), async (_, page, notices) =>
        {
            await page.SaveZplToAsync(path);
            Assert.False(File.Exists(path));
        }, PrinterLanguage.BrotherQl);
    }

    [Fact]
    public void Druck_in_Datei_von_der_Seite_Drucken_schreibt_cab_JScript()
    {
        // Spezifikation 0.3 §7 C2: ab C2 schreibt „Druckdaten speichern“ cab JScript als .jscript
        using var temp = new TempFolder();
        var path = temp.File("auftrag.jscript");
        var doc = Label(PrinterLanguage.Jscript);
        var expected = PrinterLanguages.WriteJob(new PrintJob(LabelFileCopy(doc), 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), new FixedClock(Now), PrinterLanguage.Jscript);
        WithPrintPage(doc, async (_, page, notices) =>
        {
            Assert.Equal(PrinterLanguage.Jscript, page.FileLanguage);
            await page.SaveZplToAsync(path);
            Assert.True(File.Exists(path), string.Join(" | ", notices));
            Assert.Equal(expected, File.ReadAllBytes(path));
        });
    }

    [Theory]
    [InlineData("vorlage.nlbl")]
    [InlineData("vorlage.lbl")]
    [InlineData("etikett.plakette")]
    public void Ziel_Etikettendatei_wird_abgelehnt(string name)
    {
        using var temp = new TempFolder();
        var target = temp.File(name);
        File.WriteAllText(target, "Original");
        WithPrintPage(Label(PrinterLanguage.Epl2), async (_, page, notices) =>
        {
            await page.SaveZplToAsync(target);
            Assert.Equal("Original", File.ReadAllText(target));
            Assert.NotEmpty(notices);
        });
        Assert.True(PrintToFile.IsLabelTarget(target));
        Assert.Null(PrinterSetup.FilePath(target, out var error));
        Assert.NotNull(error);
        Assert.False(PrintToFile.IsLabelTarget(temp.File("auftrag.epl")));
        Assert.False(PrintToFile.IsLabelTarget(temp.File("auftrag.zpl")));
        Assert.False(PrintToFile.IsLabelTarget(temp.File("auftrag.prn")));
    }

    [Fact]
    public void Datei_Drucker_bekommt_die_Endung_seiner_Sprache()
    {
        using var temp = new TempFolder();
        Assert.Equal(temp.File("ausgabe.zpl"), PrinterSetup.FilePath(temp.File("ausgabe"), out _));
        Assert.Equal(temp.File("ausgabe.epl"), PrinterSetup.FilePath(temp.File("ausgabe"), out _, PrinterLanguage.Epl2));
        Assert.Equal(temp.File("ausgabe.pdf"), PrinterSetup.FilePath(temp.File("ausgabe"), out _, PrinterLanguage.Raster));
        Assert.Equal(temp.File("ausgabe.txt"), PrinterSetup.FilePath(temp.File("ausgabe.txt"), out _, PrinterLanguage.Epl2));
    }

    /// <summary>Wie die Seite das Etikett druckt: eine normalisierte Kopie über das Dateiformat.</summary>
    private static LabelDocument LabelFileCopy(LabelDocument doc) => Core.Format.LabelFile.Deserialize(Core.Format.LabelFile.Serialize(doc));
}
