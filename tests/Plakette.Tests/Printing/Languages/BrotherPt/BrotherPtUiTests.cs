// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using Plakette.Tests.Ui;
using Plakette.UI;
using Plakette.UI.Pages;
using SkiaSharp;

namespace Plakette.Tests.Printing.Languages.BrotherPt;

/// <summary>
/// Spezifikation 0.3 §7 C14 ohne Bildschirm: Eine Windows-Warteschlange mit dem Treiber „Brother PT-P710BT“ bekommt beim
/// Hinzufügen Sprache und Profil vorgeschlagen (Abnahme 4, Test-Plattform); das Testetikett der Seite Drucker geht als
/// P-touch-Raster an die Test-Warteschlange (Abnahme 5); die Druckerkarte zeigt den Hinweis des Profils (ohne Prüfstand, C16c); die
/// Vorschau der Seite Drucken zeigt den Rand grau und meldet Schwarzes im Rand vor dem Druck. Nie ein echter Drucker.
/// </summary>
[Collection(Plakette.Tests.Production.ProductionCollection.Name)]
public sealed class BrotherPtUiTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(1));

    private static void WithPrintersPage(Func<AppState, PrintersPage, List<(NoticeKind Kind, string Text)>, Task> test,
        PrintersUiTests.FakePlatform platform, IReadOnlyList<PrinterDefinition> printers)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.Platform = () => platform;
            state.UpdateSettings(s => s with { Printers = printers.ToArray(), DefaultPrinterId = null, DiscoverySnmp = false, DiscoveryMdns = false });
            var notices = new List<(NoticeKind, string)>();
            state.Notice += (kind, text) => notices.Add((kind, text));
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucker");
                var page = (PrintersPage)window.PageFor("drucker");
                page.Clock = new FixedClock(Now);
                await page.LoadQueuesAsync();
                Dispatcher.UIThread.RunJobs();
                await test(state, page, notices);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Warteschlange_mit_Treiber_PT_P710BT_bekommt_Sprache_und_Profil_und_druckt_das_Testetikett()
    {
        // Wie beim Benutzer: Warteschlange „Brother PT-P710BT“ (Anschluss USB001) mit gleichnamigem Treiber
        var platform = new PrintersUiTests.FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Brother PT-P710BT", false, "Brother PT-P710BT")];
        WithPrintersPage(async (state, page, notices) =>
        {
            page.QueueBox.SelectedItem = page.QueueBox.Items.OfType<ComboBoxItem>().Single();
            page.AddSystemButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            var added = Assert.Single(state.Settings.Printers);
            Assert.Equal((PrinterKind.System, "Brother PT-P710BT"), (added.Kind, added.Address));
            Assert.Equal((PrinterLanguage.BrotherPt, "brother-pt-p710bt"), (added.Language, added.ProfileId));

            // Testetikett: geht nur an die Test-Plattform, als P-touch-Raster ohne Befund des unabhängigen Lesers
            await page.PrintTestAsync(added.Id);
            Assert.Equal(NoticeKind.Success, notices[^1].Kind);
            Assert.Equal("Brother PT-P710BT", platform.Provider.Queue);
            var expected = PrinterLanguages.WriteJob(Plakette.UI.Printers.TestLabel.Job(added, Now), new FixedClock(Now), PrinterLanguage.BrotherPt);
            Assert.Equal(expected, platform.Provider.Data);
            var read = BrotherPtReferenceReader.Read(platform.Provider.Data!);
            Assert.Empty(read.Problems);
            Assert.Equal(12, Assert.Single(read.Pages).WidthMm);
        }, platform, []);
    }

    [Fact]
    public void Druckerkarte_zeigt_nicht_an_echten_Druckern_geprueft()
    {
        var printer = new PrinterDefinition("pt", "PT-P710BT", PrinterKind.System, "Brother PT-P710BT") { Language = PrinterLanguage.BrotherPt };
        WithPrintersPage((state, page, notices) =>
        {
            var card = Assert.Single(page.Cards);
            Assert.Equal(PrinterLanguage.BrotherPt, (PrinterLanguage)((ComboBoxItem)card.LanguageBox.SelectedItem!).Tag!);
            Assert.Equal("brother-pt-p710bt", (string)((ComboBoxItem)card.ProfileBox.SelectedItem!).Tag!);
            Assert.True(card.NotesText.IsVisible);
            // Spezifikation 0.3 §7 C16c: kein Hinweis „nicht an echten Druckern geprüft“ in der App (nur in der Doku)
            Assert.DoesNotContain("echten Druckern", card.NotesText.Text, StringComparison.Ordinal);
            Assert.Contains(PtRasterStrings.PtRaster_Profile_Hint, card.NotesText.Text, StringComparison.Ordinal);
            Assert.False(card.QueryButton.IsVisible);
            Assert.Equal(PtRasterStrings.PtRaster_Language, ((ComboBoxItem)card.LanguageBox.SelectedItem!).Content);
            return Task.CompletedTask;
        }, new PrintersUiTests.FakePlatform(), [printer]);
    }

    [Fact]
    public void Druckerkarte_waehlt_das_Band_des_Testetiketts_und_zeigt_keinen_dpi_Hinweis()
    {
        // Prüfbefunde C14 Runde 1: Band des Testetiketts wählbar (Vorgabe 12 mm); P-touch druckt immer mit 180 dpi, also
        // kein Hinweis „Etikett ist für … dpi angelegt“ – beim ZPL-Drucker daneben bleibt alles wie bisher
        var platform = new PrintersUiTests.FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Brother PT-P710BT", false, "Brother PT-P710BT")];
        var pt = new PrinterDefinition("pt", "PT-P710BT", PrinterKind.System, "Brother PT-P710BT", Dpi: 600) { Language = PrinterLanguage.BrotherPt };
        var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.System, "Brother PT-P710BT", Dpi: 600);
        WithPrintersPage(async (state, page, notices) =>
        {
            Assert.NotEqual(600, state.Document.Setup.Dpi);
            var cards = page.Cards;
            Assert.True(cards[0].TestTapeRow.IsVisible);
            Assert.False(cards[0].DpiHint.IsVisible);
            Assert.Equal(12.0, cards[0].TestTapeMm);
            Assert.Equal(["6", "9", "12", "18", "24"], cards[0].TestTapeBox.Items.OfType<ComboBoxItem>().Select(i => ((double)i.Tag!).ToString(System.Globalization.CultureInfo.InvariantCulture)));
            Assert.False(cards[1].TestTapeRow.IsVisible);
            Assert.Null(cards[1].TestTapeMm);
            Assert.True(cards[1].DpiHint.IsVisible);

            // 24-mm-Band gewählt: das Testetikett geht als 24-mm-Auftrag an die Test-Warteschlange
            cards[0].TestTapeBox.SelectedItem = cards[0].TestTapeBox.Items.OfType<ComboBoxItem>().Single(i => (double)i.Tag! == 24);
            Assert.Contains("24", Avalonia.Automation.AutomationProperties.GetName(cards[0].TestButton), StringComparison.Ordinal);
            await page.PrintTestAsync("pt");
            Assert.Equal(NoticeKind.Success, notices[^1].Kind);
            var read = BrotherPtReferenceReader.Read(platform.Provider.Data!);
            Assert.Empty(read.Problems);
            Assert.Equal(24, Assert.Single(read.Pages).WidthMm);
            // Die Wahl bleibt, wenn die Karte neu gezeigt wird (Einstellungen geändert)
            state.UpdateSettings(s => s with { DefaultPrinterId = "pt" });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(24.0, page.Cards[0].TestTapeMm);
            // Ein gemerktes Band (Einrichtung durch die KI, Karte) wird vorgewählt – dasselbe Band wie beim KI-Assistenten
            state.UpdateSettings(s => s with { Printers = [s.Printers[0] with { LoadedMedia = new LoadedMedia { WidthMm = 18 } }, s.Printers[1]] });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(18.0, page.Cards[0].TestTapeMm);
        }, platform, [pt, zpl]);
    }

    [Fact]
    public void Seite_Drucken_zeigt_bei_P_touch_keinen_dpi_Hinweis()
    {
        using var temp = new TempFolder();
        var pt = new PrinterDefinition("pt", "PT-P710BT", PrinterKind.File, temp.File("pt.bin"), Dpi: 203) { Language = PrinterLanguage.BrotherPt };
        var zpl = new PrinterDefinition("zpl", "ZPL", PrinterKind.File, temp.File("z.zpl"), Dpi: 203);
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [pt, zpl], DefaultPrinterId = "pt" });
            var doc = C14Documents.Pt(50, 12);
            doc.Setup.Dpi = 300;
            state.ReplaceDocument(doc, edited: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                Assert.Equal("pt", page.SelectedPrinter?.Id);
                var mismatch = string.Format(System.Globalization.CultureInfo.CurrentCulture, PrintStrings.Print_Page_DpiMismatch, 300, 203);
                Assert.DoesNotContain(mismatch, page.DpiText.Text ?? "", StringComparison.Ordinal);
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
        // Für ZPL bleibt der Hinweis (PrinterSetup.DpiHint wie auf der Karte)
        Assert.NotNull(Plakette.UI.Printers.PrinterSetup.DpiHint(300, 203));
        Assert.Null(Plakette.UI.Printers.PrinterSetup.DpiHint(300, 203, PrinterLanguage.BrotherPt));
    }

    [Theory]
    [InlineData(false, 0, 0)]
    [InlineData(true, 0, 0)]
    [InlineData(true, 1, 0.2)]
    public void Vorschau_ist_grau_genau_ausserhalb_des_Druckbereichs(bool rotate, double offsetX, double offsetY)
    {
        var doc = C14Documents.Pt(40, 12);
        doc.Items.Clear();
        doc.Setup.Rotate180 = rotate;
        doc.Setup.OffsetXMm = offsetX;
        doc.Setup.OffsetYMm = offsetY;
        var window = BrotherPtPreview.Window(doc.Setup)!.Value;
        using var bitmap = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { DotsPerMm = BrotherPtLanguage.Info.DotsPerMm });
        BrotherPtPreview.MarkMargin(bitmap, doc, PrinterLanguage.BrotherPt, 1);
        for (int y = 0; y < bitmap.Height; y++)
        {
            for (int x = 0; x < bitmap.Width; x++)
            {
                bool inside = x >= window.Left && x < window.Right && y >= window.Top && y < window.Bottom;
                Assert.True(inside == (bitmap.GetPixel(x, y) == SKColors.White), $"Punkt {x}/{y}");
            }
        }

        // Ein Rechteck, das den Druckbereich genau füllt, wird gedruckt; einen Punkt weiter oben ist es ein Fehler
        var job = new PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>());
        double perMm = BrotherPtLanguage.DotsPerMm;
        void Fill(int top) => doc.Items.Add(new RectangleItem
        {
            Id = "bereich", X = window.Left / perMm, Y = top / perMm, WidthMm = (window.Right - window.Left) / perMm,
            HeightMm = (window.Bottom - window.Top) / perMm, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid,
        });
        Fill(window.Top);
        var page = Assert.Single(BrotherPtReferenceReader.Read(PrinterLanguages.WriteJob(job, new FixedClock(Now), PrinterLanguage.BrotherPt)).Pages);
        Assert.Equal(page.Lines * 70, page.Canvas!.BlackCount());
        doc.Items.Clear();
        Fill(window.Top - 1);
        Assert.Throws<Plakette.Core.Zpl.ZplException>(() => PrinterLanguages.WriteJob(job, new FixedClock(Now), PrinterLanguage.BrotherPt));
    }

    [Fact]
    public void Andere_Sprachen_und_Etiketten_ohne_Band_bleiben_unveraendert()
    {
        var doc = C14Documents.Pt(40, 12);
        using var bitmap = LabelRenderer.Render(doc, ResolvedLabel.Empty, new RenderOptions { DotsPerMm = BrotherPtLanguage.Info.DotsPerMm });
        var before = bitmap.Bytes;
        BrotherPtPreview.MarkMargin(bitmap, doc, PrinterLanguage.BrotherQl, 1);
        doc.Setup.HeightMm = 15;
        BrotherPtPreview.MarkMargin(bitmap, doc, PrinterLanguage.BrotherPt, 1);
        Assert.Equal(before, bitmap.Bytes);
        Assert.Null(BrotherPtPreview.Window(doc.Setup));
        Assert.Empty(BrotherPtPreview.Check(doc, ResolvedLabel.Empty, PrinterLanguage.Zpl));
    }

    [Fact]
    public void Seite_Drucken_meldet_den_Rand_vor_dem_Druck_und_sperrt_Drucken()
    {
        using var temp = new TempFolder();
        var printer = new PrinterDefinition("pt", "PT-P710BT", PrinterKind.File, temp.File("pt.bin")) { Language = PrinterLanguage.BrotherPt };
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [printer], DefaultPrinterId = "pt" });
            state.ReplaceDocument(C14Documents.Pt(50, 12), edited: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                var page = (PrintPage)window.PageFor("drucken");
                page.Clock = new FixedClock(Now);
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                Assert.Equal("pt", page.SelectedPrinter?.Id);
                Assert.Empty(page.GeneralErrors);
                Assert.True(page.PrintButton.IsEnabled);
                Assert.NotNull(page.PreviewImage.Source);

                // Ein Objekt im Rand: Fehler mit der Stelle, „Drucken“ gesperrt
                var changed = C14Documents.Pt(50, 12);
                changed.Items.Add(new RectangleItem { Id = "rand", X = 10, Y = 0.2, WidthMm = 0.5, HeightMm = 0.5, OutlineStyle = LineStyle.None, FillStyle = FillStyle.Solid });
                state.ReplaceDocument(changed, edited: false);
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                var pattern = PtRasterStrings.PtRaster_Error_Margin;
                Assert.Contains(page.GeneralErrors, e => e.StartsWith(pattern[..pattern.IndexOf("{0}", StringComparison.Ordinal)], StringComparison.Ordinal));
                Assert.False(page.PrintButton.IsEnabled);

                // Eine Höhe ohne Band steht ebenso vor dem Druck da
                var format = C14Documents.Pt(50, 12);
                format.Setup.HeightMm = 15;
                state.ReplaceDocument(format, edited: false);
                Dispatcher.UIThread.RunJobs();
                page.RefreshNow();
                Assert.Contains(page.GeneralErrors, e => e.Contains("setup.heightMm", StringComparison.Ordinal));
                Assert.False(page.PrintButton.IsEnabled);
            }
            finally
            {
                window.CloseDiscarding();
            }
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void Statuszeile_des_Designers_zeigt_bei_P_touch_die_180_dpi_des_Kopfs()
    {
        // Spezifikation 0.3 §7 C16a Nr. 4: gedruckt wird immer mit 180 dpi; die Statuszeile zeigt das statt der Auflösung des
        // Etiketts – nur Anzeige, das Etikett behält seine Auflösung
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with
            {
                Printers = [new PrinterDefinition("lager", "Lager", PrinterKind.Network, "10.0.0.1", 300)],
                DefaultPrinterId = "lager",
            });
            state.ReplaceDocument(C14Documents.Pt(50, 12, dpi: 300), edited: false);
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var page = (DesignerPage)window.PageFor("designer");
                string Dpi(int dpi) => " · " + dpi.ToString(System.Globalization.CultureInfo.CurrentCulture) + " dpi · ";
                Assert.Contains(Dpi(BrotherPtMedia.Dpi), page.Summary, StringComparison.Ordinal);
                Assert.Equal(300, page.Session.Setup.Dpi);

                // Ohne die Bindung an P-touch druckt der ZPL-Drucker: die Auflösung des Etiketts
                page.Session.Edit(d => d.Setup.Printer = null);
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(Dpi(300), page.Summary, StringComparison.Ordinal);

                // Ohne Bindung, aber mit einem P-touch-Drucker als aktivem Drucker: wieder 180 dpi (wie beim Druck)
                state.UpdateSettings(s => s with
                {
                    Printers = [.. s.Printers, new PrinterDefinition("pt", "PT-P710BT", PrinterKind.System, "Brother PT-P710BT", 300) { Language = PrinterLanguage.BrotherPt }],
                    DefaultPrinterId = "pt",
                });
                Dispatcher.UIThread.RunJobs();
                Assert.Contains(Dpi(BrotherPtMedia.Dpi), page.Summary, StringComparison.Ordinal);
                Assert.Equal(300, page.Session.Setup.Dpi);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }
}
