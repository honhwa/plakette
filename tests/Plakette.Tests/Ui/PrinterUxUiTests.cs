// SPDX-License-Identifier: MIT
using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Plakette.Core.Catalog;
using Plakette.Core.Data;
using Plakette.Core.Devices;
using Plakette.Core.Devices.Discovery;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Model;
using Plakette.Core.Platform;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;
using Plakette.UI;
using Plakette.UI.Pages;
using Plakette.UI.PrinterUx;

namespace Plakette.Tests.Ui;

/// <summary>
/// Spezifikation 0.3 §7 C15 Abnahme 2 ohne Bildschirm (Avalonia.Headless): „Neues Etikett: Drucker zuerst“ (P-touch → Band 24 mm
/// → Etikett 24 mm hoch, Sprache brotherPt; Überspringen → bisheriges Verhalten), der Chip im Designer mit Bandbreitenwechsel,
/// die Medienansicht je Druckerart, „Drucker hinzufügen“ mit Kacheln, der Hinweis nach dem Hinzufügen und die Übersicht
/// „Unterstützte Drucker“. Nie ein echter Drucker: Systemwarteschlangen nur über die Test-Plattform, sonst 127.0.0.1.
/// </summary>
public sealed class PrinterUxUiTests
{
    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void Click(ToggleButton button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    /// <summary>Hauptfenster mit Demo-Zustand; Meldungen werden gesammelt.</summary>
    private static void WithWindow(Action<AppState, MainWindow, List<(NoticeKind Kind, string Text)>> test, PrintersUiTests.FakePlatform? platform = null) =>
        WithWindowAsync((state, window, notices) =>
        {
            test(state, window, notices);
            return Task.CompletedTask;
        }, platform);

    /// <summary>Wie <see cref="WithWindow"/> für Tests, die auf Arbeit der Seite warten (z. B. das Lesen der Warteschlangen).</summary>
    private static void WithWindowAsync(Func<AppState, MainWindow, List<(NoticeKind Kind, string Text)>, Task> test, PrintersUiTests.FakePlatform? platform = null)
    {
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            if (platform is not null) state.Platform = () => platform;
            var notices = new List<(NoticeKind, string)>();
            state.Notice += (kind, text) => notices.Add((kind, text));
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                await test(state, window, notices);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    /// <summary>Codes der Etikettenprüfung des offenen Etiketts (mit Katalog und eingerichteten Druckern).</summary>
    private static IReadOnlyList<string> CheckCodes(AppState state) =>
        [.. LabelCheck.Run(state.Document, new LabelCheckOptions { Catalog = state.Stocks, Printers = state.Settings.Printers }).Select(i => i.Code)];

    private static StartPage Start(MainWindow window)
    {
        window.ShowPage("start");
        Dispatcher.UIThread.RunJobs();
        return (StartPage)window.PageFor("start");
    }

    // ================= Neues Etikett: Drucker zuerst =================

    [Fact]
    public void Ptouch_Band_24_mm_legt_ein_24_mm_hohes_Etikett_in_Brother_Ptouch_an()
    {
        WithWindow((state, window, _) =>
        {
            var chooser = Start(window).Chooser;
            Assert.Equal(ChooserStep.Printer, chooser.Step);
            Assert.True(chooser.SkipButton.IsEffectivelyVisible);
            Assert.False(Start(window).ClassicPanel.IsVisible);
            // Jede Druckerart als Kachel mit ihrem Symbol und dem Material als Schild mit Symbol; seit C16c ohne Hinweis
            // „noch nicht geprüft“
            Assert.Equal(PrinterFamilies.Types.Order(), chooser.TypeTiles.Keys.Order());
            var ptTile = chooser.TypeTiles[DeviceType.TapeLabeler].GetLogicalDescendants().OfType<Control>().ToList();
            Assert.Contains(ptTile, c => c.Tag is DeviceType.TapeLabeler);
            Assert.Contains(ptTile, c => c.Tag is MediaKind.LaminatedTape);
            Assert.DoesNotContain(ptTile.OfType<TextBlock>(), t => t.Text?.Contains("echten Druckern", StringComparison.Ordinal) == true);

            Click(chooser.TypeTiles[DeviceType.TapeLabeler]);
            Assert.Equal(ChooserStep.Format, chooser.Step);
            Assert.Equal("brother-pt", chooser.Family!.Id);
            // Nur die Bänder, vorgewählt 12 mm
            Assert.Equal(["tape-6", "tape-9", "tape-12", "tape-18", "tape-24"], chooser.FormatChips.Keys);
            Assert.True(chooser.FormatChips["tape-12"].IsChecked);
            Click(chooser.FormatChips["tape-24"]);
            Assert.True(chooser.FormatChips["tape-24"].IsChecked);
            Assert.False(chooser.FormatChips["tape-12"].IsChecked);
            chooser.LengthBox.Value = 70;
            Assert.Equal("Neues Etikett 70 × 24 mm · Endlosmaterial · Brother P-touch-Raster", chooser.SummaryText);

            Click(chooser.CreateButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("designer", window.CurrentSlug);
            var setup = state.Document.Setup;
            Assert.Equal((70.0, 24.0, MediaType.Continuous), (setup.WidthMm, setup.HeightMm, setup.Media));
            Assert.Equal(PrinterLanguage.BrotherPt, setup.Printer!.Language);
            Assert.Null(setup.Printer.PrinterId);
            Assert.Equal(PrinterLanguage.BrotherPt, PrinterLanguages.Resolve(state.Document, state.ActivePrinter));
            Assert.Empty(Core.Printing.Languages.BrotherPtMedia.Problems(setup));
            // Eigene Länge: nicht an „TZe 24 mm“ (50 mm) gebunden, keine Warnung, deren Korrektur die Länge zurücksetzte
            Assert.Null(state.Document.PrimaryLabel.StockId);
            Assert.DoesNotContain("check.stock.mismatch", CheckCodes(state));
            // Die Datei braucht Formatversion 3 (Sprache aus 0.3)
            Assert.Equal(3, Core.Format.LabelFile.RequiredVersion(state.Document));
        });
    }

    [Fact]
    public void Ueberspringen_fuehrt_zum_bisherigen_Bereich_und_legt_wie_bisher_an()
    {
        WithWindow((state, window, _) =>
        {
            var start = Start(window);
            Click(start.Chooser.SkipButton);
            Assert.Equal(ChooserStep.Classic, start.Chooser.Step);
            Assert.True(start.ClassicPanel.IsVisible);
            Assert.True(start.Chooser.ChooseButton.IsEffectivelyVisible);
            start.WidthBox.Value = 60;
            start.HeightBox.Value = 40;
            Click(start.CreateButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("designer", window.CurrentSlug);
            Assert.Equal((60.0, 40.0), (state.Document.Setup.WidthMm, state.Document.Setup.HeightMm));
            Assert.Equal(PrinterLanguage.Zpl, PrinterLanguages.Bound(state.Document));

            // „Drucker wählen“ führt zurück; „Weiß ich nicht“ zeigt ebenfalls den bisherigen Bereich
            Start(window);
            Click(start.Chooser.ChooseButton);
            Assert.Equal(ChooserStep.Printer, start.Chooser.Step);
            Assert.False(start.ClassicPanel.IsVisible);
            Click(start.Chooser.UnknownTile);
            Assert.Equal(ChooserStep.Classic, start.Chooser.Step);
            Assert.Null(start.Chooser.Family);
        });
    }

    [Fact]
    public void Eigener_Drucker_bindet_das_Etikett_an_ihn()
    {
        WithWindow((state, window, _) =>
        {
            state.UpdateSettings(s => s with
            {
                Printers = [.. s.Printers, new PrinterDefinition("ql", "QL Büro", PrinterKind.Network, "127.0.0.1:9101", 300) { Language = PrinterLanguage.BrotherQl }],
            });
            var chooser = Start(window).Chooser;
            Assert.Equal(["demo", "ql"], chooser.PrinterButtons.Select(b => ((PrinterDefinition)b.Tag!).Id));
            Click(chooser.PrinterButtons[1]);
            Assert.Equal("brother-ql", chooser.Family!.Id);
            Assert.Equal("ql", chooser.Printer!.Id);
            // Kein Wechsel der Familie bei einem eigenen Drucker; vorgewählt das 62-mm-Endlosband
            Assert.Empty(chooser.FamilyChips);
            Assert.True(chooser.FormatChips["ql-62"].IsChecked);
            Click(chooser.FormatChips["ql-62x29"]);
            Assert.False(chooser.LengthBox.IsEffectivelyVisible);

            Click(chooser.CreateButton);
            Dispatcher.UIThread.RunJobs();
            var setup = state.Document.Setup;
            Assert.Equal((62.0, 29.0, MediaType.Gap, 300), (setup.WidthMm, setup.HeightMm, setup.Media, setup.Dpi));
            Assert.Equal("ql", setup.Printer!.PrinterId);
            Assert.Equal("ql", state.Settings.NewLabelPrinterId);
            Assert.Empty(Core.Printing.Languages.BrotherQlMedia.Problems(setup));
        });
    }

    [Fact]
    public void Industrie_mit_Hersteller_cab_und_Katalogformat()
    {
        WithWindow((state, window, _) =>
        {
            var chooser = Start(window).Chooser;
            Click(chooser.TypeTiles[DeviceType.Industrial]);
            Assert.Equal("zpl", chooser.Family!.Id);
            Assert.Equal(["zpl", "cab", "honeywell", "sato", "toshiba", "printronix"], chooser.FamilyChips.Keys);
            // Die gängigen Größen der Startseite zuerst
            Assert.Equal("plakette.roll.100x50", chooser.Formats[0].Stock!.Id);
            Assert.True(chooser.FormatChips.Count <= NewLabelChooser.MaxFormatChips);
            Click(chooser.FamilyChips["cab"]);
            Assert.Equal("cab", chooser.Family!.Id);
            Click(chooser.FormatChips["plakette.roll.57x32"]);
            Assert.Equal((57m, 32m), (chooser.SizeBoxes.Width.Value!.Value, chooser.SizeBoxes.Height.Value!.Value));

            Click(chooser.CreateButton);
            Dispatcher.UIThread.RunJobs();
            var setup = state.Document.Setup;
            Assert.Equal((57.0, 32.0), (setup.WidthMm, setup.HeightMm));
            Assert.Equal(PrinterLanguage.Jscript, setup.Printer!.Language);
            Assert.Equal("plakette.roll.57x32", state.Document.PrimaryLabel.StockId);
        });
    }

    [Fact]
    public void Buerodrucker_bietet_Etikettenboegen_und_nennt_sie_so()
    {
        WithWindow((state, window, _) =>
        {
            var chooser = Start(window).Chooser;
            chooser.ChooseType(DeviceType.Office);
            // Vorgewählt ein typischer Bogen mit mehreren Etiketten, nicht die ganze Seite
            Assert.Equal("plakette.a4.3x8", chooser.Format!.Key);
            Assert.Equal($"Neues Etikett 70 × 37 mm · Etikettenbögen und Papier · {PrinterLanguages.DisplayName(PrinterLanguage.Raster)}", chooser.SummaryText);
        });
    }

    [Fact]
    public void Eigene_Masse_loesen_das_Katalogformat()
    {
        WithWindow((state, window, _) =>
        {
            var chooser = Start(window).Chooser;
            chooser.ChooseType(DeviceType.Desktop);
            Assert.NotNull(chooser.Format);
            chooser.SizeBoxes.Width.Value = 73;
            Assert.Null(chooser.Format);
            Assert.All(chooser.FormatChips.Values, c => Assert.False(c.IsChecked));
            Click(chooser.CreateButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(73, state.Document.Setup.WidthMm);
            Assert.Null(state.Document.PrimaryLabel.StockId);
            // Desktop: EPL2 ist die Sprache der ersten Familie
            Assert.Equal(PrinterLanguage.Epl2, state.Document.Setup.Printer!.Language);
        });
    }

    [Fact]
    public void Uebersicht_ist_von_der_Startseite_erreichbar()
    {
        WithWindow((state, window, _) =>
        {
            var chooser = Start(window).Chooser;
            int opened = 0;
            chooser.ShowOverview = () =>
            {
                opened++;
                return Task.CompletedTask;
            };
            Click(chooser.OverviewButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, opened);
        });
    }

    // ================= Designer =================

    [Fact]
    public void Chip_zeigt_Familie_und_wechselt_Bandbreite_und_Laenge_mit_Rueckgaengig()
    {
        WithWindow((state, window, _) =>
        {
            state.ReplaceDocumentForScreenshot(PrinterUxScreenshots.TapeDocument());
            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            var page = (DesignerPage)window.PageFor("designer");
            var chip = page.MediaChip;
            Assert.Equal("Brother P-touch", chip.NameText);
            Assert.Equal("12-mm-Band · 75 mm lang", chip.DetailText);
            Assert.Equal(MediaLook.Tape, page.Canvas.Media!.Look);

            chip.BuildPanel();
            Assert.Equal(["tape-6", "tape-9", "tape-12", "tape-18", "tape-24"], chip.FormatChips.Keys);
            Assert.True(chip.FormatChips["tape-12"].IsChecked);
            Click(chip.FormatChips["tape-18"]);
            Assert.Equal(18, state.Document.Setup.HeightMm);
            Assert.Equal(75, state.Document.Setup.WidthMm);
            Assert.True(chip.FormatChips["tape-18"].IsChecked);
            Assert.Equal("18-mm-Band · 75 mm lang", chip.DetailText);
            Assert.True(state.IsDirty);

            chip.LengthBox!.Value = 40;
            Assert.Equal(40, state.Document.Setup.WidthMm);

            // Ein Schritt je Änderung
            page.Session.Undo();
            Assert.Equal(75, state.Document.Setup.WidthMm);
            page.Session.Undo();
            Assert.Equal(12, state.Document.Setup.HeightMm);

            // Bandfarbe: nur Ansicht
            var before = Core.Format.LabelFile.Serialize(state.Document);
            Click(chip.ColorChips[TapeColor.Yellow]);
            Assert.Equal(TapeColor.Yellow, state.TapeColor);
            Assert.True(chip.ColorChips[TapeColor.Yellow].IsChecked);
            Assert.Equal(before, Core.Format.LabelFile.Serialize(state.Document));
            foreach (var color in Enum.GetValues<TapeColor>())
                Assert.NotNull(PrinterUxStrings.ResourceManager.GetString("PrinterUx_TapeColor_" + color, PrinterUxStrings.Culture));
        });
    }

    [Fact]
    public void Chip_wechselt_das_Band_eines_neuen_Etiketts_ohne_Konflikt_mit_der_Vorlage()
    {
        WithWindow((state, window, _) =>
        {
            // Über „Neues Etikett“ angelegt: 12-mm-Band, 50 mm, gebunden an den Katalogeintrag „TZe 12 mm“
            var chooser = Start(window).Chooser;
            chooser.ChooseType(DeviceType.TapeLabeler);
            Click(chooser.CreateButton);
            Dispatcher.UIThread.RunJobs();
            LabelDefinition Label() => state.Document.PrimaryLabel;
            Assert.Equal("plakette.tape.tze12", Label().StockId);
            Assert.DoesNotContain("check.stock.mismatch", CheckCodes(state));

            var page = (DesignerPage)window.PageFor("designer");
            var chip = page.MediaChip;
            chip.BuildPanel();
            // Anderes Band: die Bindung folgt dem Band (nicht „TZe 12 mm“, dessen Korrektur das Band zurücknähme)
            Click(chip.FormatChips["tape-18"]);
            Assert.Equal(18, state.Document.Setup.HeightMm);
            Assert.Equal("plakette.tape.tze18", Label().StockId);
            Assert.DoesNotContain("check.stock.mismatch", CheckCodes(state));
            // Eigene Länge: keine passende Vorlage mehr, die Bindung fällt weg
            chip.LengthBox!.Value = 70;
            Assert.Equal(70, state.Document.Setup.WidthMm);
            Assert.Null(Label().StockId);
            Assert.Null(Label().StockName);
            Assert.DoesNotContain("check.stock.mismatch", CheckCodes(state));
            Click(chip.FormatChips["tape-24"]);
            Assert.Equal((70.0, 24.0), (state.Document.Setup.WidthMm, state.Document.Setup.HeightMm));
            Assert.DoesNotContain("check.stock.mismatch", CheckCodes(state));

            // Rückgängig bringt Maße und Bindung zusammen zurück
            page.Session.Undo();
            page.Session.Undo();
            Assert.Equal((50.0, 18.0, "plakette.tape.tze18"), (state.Document.Setup.WidthMm, state.Document.Setup.HeightMm, Label().StockId));
        });
    }

    [Fact]
    public void Chip_bei_Brother_QL_zeigt_Medien_und_Laenge()
    {
        WithWindow((state, window, _) =>
        {
            state.ReplaceDocumentForScreenshot(PrinterUxScreenshots.RollDocument());
            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            var page = (DesignerPage)window.PageFor("designer");
            var chip = page.MediaChip;
            Assert.Equal("Brother QL", chip.NameText);
            Assert.Equal(MediaLook.RollContinuous, page.Canvas.Media!.Look);
            chip.BuildPanel();
            Assert.True(chip.FormatChips["ql-62"].IsChecked);
            // Länge in den Grenzen der Medientabelle (wie „Neues Etikett“), nicht des Etikettmodells (5 mm)
            Assert.Equal((decimal)Core.Printing.Languages.BrotherQlMedia.MinContinuousMm, chip.LengthBox!.Minimum);
            chip.SetLength(LengthAxis.Height, 8);
            Assert.Equal(Core.Printing.Languages.BrotherQlMedia.MinContinuousMm, state.Document.Setup.HeightMm, 3);
            Assert.Empty(Core.Printing.Languages.BrotherQlMedia.Problems(state.Document.Setup));
            chip.LengthBox!.Value = 90;
            Assert.Equal(90, state.Document.Setup.HeightMm);
            Click(chip.FormatChips["ql-29x90"]);
            Assert.Equal((29.0, 90.0, MediaType.Gap), (state.Document.Setup.WidthMm, state.Document.Setup.HeightMm, state.Document.Setup.Media));
            Assert.Equal(MediaLook.RollDieCut, page.Canvas.Media!.Look);
            Assert.Null(chip.LengthBox);
        });
    }

    [Fact]
    public void Chip_zeigt_eine_Laenge_ausserhalb_der_Grenzen_wie_sie_ist_mit_Hinweis()
    {
        WithWindow((state, window, _) =>
        {
            // Brother QL Endlosband, 10 mm lang (Etiketteigenschaften erlauben ab 5 mm, ältere Dateien ebenso)
            var document = PrinterUxScreenshots.RollDocument();
            document.Setup.HeightMm = 10;
            state.ReplaceDocumentForScreenshot(document);
            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            var chip = ((DesignerPage)window.PageFor("designer")).MediaChip;
            chip.BuildPanel();
            // Feld und Etikett stimmen überein, nichts wird still gekürzt; der Hinweis nennt die Grenzen
            Assert.Equal(10m, chip.LengthBox!.Value);
            Assert.Equal(10, state.Document.Setup.HeightMm);
            Assert.Contains("10 mm", chip.DetailText, StringComparison.Ordinal);
            Assert.True(chip.LengthNote!.IsVisible);
            Assert.Equal(string.Format(System.Globalization.CultureInfo.CurrentCulture, QlRasterStrings.QlRaster_Reason_Length, "12,7", "1000", "10"), chip.LengthNote.Text);
            // Eine neue Eingabe setzt die Länge in die Grenzen (ein Schritt), der Hinweis verschwindet
            chip.LengthBox.Value = 11;
            Assert.Equal(BrotherQlMedia.MinContinuousMm, state.Document.Setup.HeightMm, 3);
            Assert.Equal((decimal)BrotherQlMedia.MinContinuousMm, chip.LengthBox.Value);
            Assert.Equal((decimal)BrotherQlMedia.MinContinuousMm, chip.LengthBox.Minimum);
            Assert.False(chip.LengthNote.IsVisible);
        });
    }

    [Fact]
    public void Medienansicht_je_Druckerart()
    {
        static LabelSetup Setup(double w, double h, MediaType media = MediaType.Gap) => new() { WidthMm = w, HeightMm = h, Media = media };
        Assert.Equal(MediaLook.Tape, MediaView.LookFor(Setup(50, 12, MediaType.Continuous), DeviceType.TapeLabeler, PrinterLanguage.BrotherPt));
        Assert.Equal(MediaLook.RollContinuous, MediaView.LookFor(Setup(62, 50, MediaType.Continuous), DeviceType.LabelRoll, PrinterLanguage.BrotherQl));
        Assert.Equal(MediaLook.RollDieCut, MediaView.LookFor(Setup(62, 29), DeviceType.LabelRoll, PrinterLanguage.BrotherQl));
        Assert.Equal(MediaLook.Liner, MediaView.LookFor(Setup(100, 50), DeviceType.Industrial, PrinterLanguage.Zpl));
        Assert.Equal(MediaLook.BlackMark, MediaView.LookFor(Setup(100, 50, MediaType.BlackMark), DeviceType.Industrial, PrinterLanguage.Zpl));
        Assert.Equal(MediaLook.Continuous, MediaView.LookFor(Setup(80, 120, MediaType.Continuous), DeviceType.Mobile, PrinterLanguage.Cpcl));
        Assert.Equal(MediaLook.Plain, MediaView.LookFor(Setup(100, 50), DeviceType.Office, PrinterLanguage.Raster));
        var sheet = Setup(105, 74);
        sheet.Paper = new PaperSettings { Kind = PaperKind.Sheet, WidthMm = 210, HeightMm = 297 };
        Assert.Equal(MediaLook.Sheet, MediaView.LookFor(sheet, DeviceType.Office, PrinterLanguage.Raster));

        WithWindow((state, window, _) =>
        {
            // Nicht druckbar: beim P-touch-Band der Rand oben und unten und je 2 mm am Anfang und Ende (180 dpi, 14 Punkte)
            var tape = MediaView.For(state, PrinterUxScreenshots.TapeDocument().Setup);
            Assert.Equal("brother-pt", tape.Family!.Id);
            var area = tape.Printable!.Value;
            Assert.Equal(14 * 25.4 / 180, area.X, 3);
            Assert.True(area.Y > 0.5 && area.Y + area.Height < 11.5);
            // ZPL-Drucker mit 104 mm Kopf: ein 150 mm breites Etikett ist rechts nicht druckbar
            var wide = MediaView.For(state, Setup(150, 50));
            Assert.Equal(MediaLook.Liner, wide.Look);
            Assert.Equal(104, wide.Printable!.Value.Width);
            Assert.Null(MediaView.For(state, Setup(100, 50)).Printable);
        });
    }

    [Fact]
    public void Medienansicht_aendert_das_Druckbild_nicht()
    {
        WithWindow((state, window, _) =>
        {
            state.ReplaceDocumentForScreenshot(PrinterUxScreenshots.TapeDocument());
            var before = Core.Format.LabelFile.Serialize(state.Document);
            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            var page = (DesignerPage)window.PageFor("designer");
            string Print() => PrinterLanguages.Write(state.Document, ResolvedLabel.Empty, 1, PrinterLanguage.BrotherPt);
            byte[] Pixels()
            {
                page.Canvas.RenderLabel();
                Dispatcher.UIThread.RunJobs();
                using var frame = page.Canvas.PreviewImage!.Lock();
                var data = new byte[frame.RowBytes * frame.Size.Height];
                Marshal.Copy(frame.Address, data, 0, data.Length);
                return data;
            }
            var whitePrint = Print();
            var whitePixels = Pixels();
            Assert.Contains(whitePixels, b => b != 0xFF);

            state.SetTapeColor(TapeColor.Red);
            // Das Etikettenbild (Punkt für Punkt) und die Druckdaten bleiben gleich – die Bandfarbe färbt nur die Ansicht
            Assert.Equal(whitePixels, Pixels());
            Assert.Equal(whitePrint, Print());
            Assert.Equal(before, Core.Format.LabelFile.Serialize(state.Document));
            Assert.False(state.IsDirty);
        });
    }

    // ================= Seite Drucker =================

    private static PrintersPage Printers(MainWindow window)
    {
        window.ShowPage("drucker");
        Dispatcher.UIThread.RunJobs();
        return (PrintersPage)window.PageFor("drucker");
    }

    [Fact]
    public void Drucker_hinzufuegen_Kacheln_erklaeren_den_Anschluss()
    {
        WithWindow((state, window, _) =>
        {
            var page = Printers(window);
            Assert.Equal(PrinterFamilies.Types.Order(), page.GuideTiles.Keys.Order());
            Assert.False(page.GuidePanel.IsVisible);
            Click(page.GuideTiles[DeviceType.TapeLabeler]);
            Assert.True(page.GuidePanel.IsVisible);
            Assert.Equal("brother-pt", page.GuideFamily!.Id);
            Assert.Contains("selected", page.GuideTiles[DeviceType.TapeLabeler].Classes);
            var texts = page.GuidePanel.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains(texts, t => t is not null && t.Contains("Brother-Treiber installieren", StringComparison.Ordinal));
            Assert.Contains("Anschlüsse: USB/Systemwarteschlange, Datei", texts);
            // P-touch hat kein Netzwerk: kein Knopf dafür
            var buttons = page.GuidePanel.GetLogicalDescendants().OfType<Button>().Select(Avalonia.Automation.AutomationProperties.GetName).ToList();
            Assert.Contains("Systemwarteschlange wählen", buttons);
            Assert.DoesNotContain("Netzwerkadresse eingeben", buttons);
        });
    }

    [Fact]
    public void Netzwerkdrucker_nach_Kachel_bekommt_Sprache_und_Profil_der_Familie()
    {
        WithWindow((state, window, notices) =>
        {
            var page = Printers(window);
            page.ChooseGuideType(DeviceType.Industrial);
            page.ChooseGuideFamily(PrinterFamilies.Find("cab")!);
            page.HostBox.Text = "127.0.0.1";
            page.PortBox.Text = "9101";
            Click(page.AddNetworkButton);
            var printer = state.Settings.Printers.Single(p => p.Kind == PrinterKind.Network);
            Assert.Equal((PrinterLanguage.Jscript, "jscript-4in"), (printer.Language, printer.ProfileId));
            Assert.Equal((NoticeKind.Success, "„127.0.0.1“ wurde hinzugefügt."), notices[^1]);
            Assert.True(page.AddedHint.IsVisible);
            Assert.Equal($"„127.0.0.1“ als cab eingerichtet – Sprache cab JScript und Familie „{Core.Devices.Profiles.PrinterProfiles.DisplayName("jscript-4in")}“ gesetzt.", page.AddedHintText);
            // Die Karte zeigt Familie, Druckerart und Material
            var card = page.Cards.Single(c => c.PrinterId == printer.Id);
            Assert.Equal("cab · Industrie-Etikettendrucker · Etiketten auf Trägerband", card.FamilyText);

            // Die Wahl gilt für einen Drucker: der nächste von Hand eingegebene bekommt wieder den Vorschlag (ZPL)
            Assert.Null(page.GuideFamily);
            Assert.False(page.GuidePanel.IsVisible);
            Assert.DoesNotContain("selected", page.GuideTiles[DeviceType.Industrial].Classes);
            page.HostBox.Text = "127.0.0.1";
            page.PortBox.Text = "9102";
            Click(page.AddNetworkButton);
            var second = state.Settings.Printers.Single(p => p.Kind == PrinterKind.Network && p.Address.EndsWith(":9102", StringComparison.Ordinal));
            Assert.Equal(PrinterLanguage.Zpl, second.Language);
            Assert.NotEqual("jscript-4in", second.ProfileId);

            // Brother QL: das Profil kann nur 300 dpi – der Drucker bekommt sie, ein Etikett für ihn passt ohne dpi-Warnung
            page.ChooseGuideType(DeviceType.LabelRoll);
            page.HostBox.Text = "127.0.0.1";
            page.PortBox.Text = "9103";
            Click(page.AddNetworkButton);
            var ql = state.Settings.Printers.Single(p => p.Kind == PrinterKind.Network && p.Address.EndsWith(":9103", StringComparison.Ordinal));
            Assert.Equal((PrinterLanguage.BrotherQl, "brotherql-62mm", 300), (ql.Language, ql.ProfileId, ql.Dpi));
            var chooser = Start(window).Chooser;
            Click(chooser.PrinterButtons.Single(b => ((PrinterDefinition)b.Tag!).Id == ql.Id));
            Click(chooser.CreateButton);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal((300, ql.Id), (state.Document.Setup.Dpi, state.Document.Setup.Printer!.PrinterId));
            Assert.DoesNotContain("check.printer.dpi", CheckCodes(state));
        });
    }

    [Fact]
    public void Brother_QL_aus_Warteschlange_und_Suche_bekommt_300_dpi()
    {
        var platform = new PrintersUiTests.FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Etiketten", true, "Brother QL-820NWB")];
        WithWindowAsync(async (state, window, _) =>
        {
            var page = Printers(window);
            await page.LoadQueuesAsync();
            Dispatcher.UIThread.RunJobs();
            // Systemwarteschlange, erkannt am Treiber
            Click(page.AddSystemButton);
            var queue = state.Settings.Printers.Single(p => p.Kind == PrinterKind.System);
            Assert.Equal((PrinterLanguage.BrotherQl, "brotherql-62mm", 300), (queue.Language, queue.ProfileId, queue.Dpi));

            // Suche im Netz (nur der Treffer, kein echtes Netz)
            var found = new DiscoveredPrinter("127.0.0.1", 9106, "QL-Netz", "Brother QL-820NWB", DiscoverySource.Mdns)
            {
                Evidence = new PrinterEvidence
                {
                    Manufacturers = [new EvidenceText("Brother", EvidenceSource.Mdns)],
                    Descriptions = [new EvidenceText("Brother QL-820NWB", EvidenceSource.Mdns)],
                },
            };
            Assert.Equal((PrinterLanguage.BrotherQl, "brotherql-62mm"), (found.Suggestion.Language, found.Suggestion.ProfileId));
            Assert.True(page.AddDiscovered(found));
            var network = state.Settings.Printers.Single(p => p.Kind == PrinterKind.Network);
            Assert.Equal((PrinterLanguage.BrotherQl, "brotherql-62mm", 300), (network.Language, network.ProfileId, network.Dpi));

            // Ein neues Etikett für jeden der beiden passt ohne dpi-Warnung
            foreach (var printer in new[] { queue, network })
            {
                var chooser = Start(window).Chooser;
                Click(chooser.PrinterButtons.Single(b => ((PrinterDefinition)b.Tag!).Id == printer.Id));
                Click(chooser.CreateButton);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal((300, printer.Id), (state.Document.Setup.Dpi, state.Document.Setup.Printer!.PrinterId));
                Assert.DoesNotContain("check.printer.dpi", CheckCodes(state));
            }

            // Ohne Profil (ZPL ohne Beleg) bleibt die Auflösung, wie sie ist; P-touch (180 dpi) bleibt beim Standard
            Assert.Equal(203, PrintersPage.WithProfileDpi(new PrinterDefinition("z", "Z", PrinterKind.Network, "127.0.0.1")).Dpi);
            Assert.Equal(203, PrintersPage.WithProfileDpi(new PrinterDefinition("p", "P", PrinterKind.System, "PT") { Language = PrinterLanguage.BrotherPt, ProfileId = "brother-pt-p710bt" }).Dpi);
        }, platform);
    }

    [Fact]
    public void Wahl_der_Druckerart_laesst_sich_aufheben_und_gilt_nicht_ueber_die_Seite_hinaus()
    {
        WithWindow((state, window, _) =>
        {
            var page = Printers(window);
            // Zweiter Klick auf die gewählte Kachel hebt die Wahl auf
            Click(page.GuideTiles[DeviceType.Industrial]);
            Assert.Equal("zpl", page.GuideFamily!.Id);
            Click(page.GuideTiles[DeviceType.Industrial]);
            Assert.Null(page.GuideFamily);
            Assert.False(page.GuidePanel.IsVisible);
            Assert.DoesNotContain("selected", page.GuideTiles[DeviceType.Industrial].Classes);

            // Wer die Seite verlässt, hat nur geschaut: zurück ohne Wahl, ein Netzwerkdrucker bleibt beim Vorschlag
            page.ChooseGuideType(DeviceType.Industrial);
            page.ChooseGuideFamily(PrinterFamilies.Find("cab")!);
            Start(window);
            page = Printers(window);
            Assert.Null(page.GuideFamily);
            Assert.False(page.GuidePanel.IsVisible);
            page.HostBox.Text = "127.0.0.1";
            page.PortBox.Text = "9104";
            Click(page.AddNetworkButton);
            Assert.Equal(PrinterLanguage.Zpl, state.Settings.Printers.Single(p => p.Kind == PrinterKind.Network).Language);
        });
    }

    [Fact]
    public void Gruppe_behaelt_ihr_Symbol_und_hat_keine_Familie()
    {
        WithWindow((state, window, _) =>
        {
            state.UpdateSettings(s => s with
            {
                Printers =
                [
                    .. s.Printers,
                    new PrinterDefinition("pt", "Beschriftung", PrinterKind.System, "Brother PT-P710BT") { Language = PrinterLanguage.BrotherPt, ProfileId = "brother-pt-p710bt" },
                    new PrinterDefinition("grp", "Gruppe", PrinterKind.Group, "") { Members = ["pt", "demo"] },
                ],
            });
            var page = Printers(window);
            var card = page.Cards.Single(c => c.PrinterId == "grp");
            Assert.Null(card.Family);
            // C16c: eigenes Symbol der Gruppe (zwei Drucker) statt des Zeichens der Anschlussart, ohne Abzeichen
            Assert.NotSame(card.KindGlyph, card.KindCircle.Child);
            Assert.IsType<Viewbox>(card.KindCircle.Child);
            Assert.Equal(ConnectionKinds.None, card.ShownConnection);
            Assert.Equal("", card.FamilyText);
            // Die Karte des P-touch daneben zeigt ihre Familie und den Anschluss über die Warteschlange
            var ptCard = page.Cards.Single(c => c.PrinterId == "pt");
            Assert.Equal("brother-pt", ptCard.Family!.Id);
            Assert.Equal(ConnectionKinds.SystemQueue, ptCard.ShownConnection);

            // Gruppe als aktiver Drucker: der Designer nimmt die Familie der Sprache des Etiketts, nicht „Zebra ZPL“ der Gruppe
            state.UpdateSettings(s => s with { DefaultPrinterId = "grp" });
            var setup = PrinterUxScreenshots.RollDocument().Setup;
            setup.Printer!.PrinterId = null;
            var view = MediaView.For(state, setup);
            Assert.Equal("grp", view.Printer!.Id);
            Assert.Equal("brother-ql", view.Family!.Id);

            // Etikett ohne eigene Sprache (ZPL) an eine Gruppe aus P-touch und ZPL: jedes Mitglied spräche seine Sprache –
            // keine Familie, der Chip sagt „unbekannt“ statt „Zebra ZPL“
            var zpl = new LabelSetup { WidthMm = 100, HeightMm = 50 };
            var mixed = MediaView.For(state, zpl);
            Assert.Equal("grp", mixed.Printer!.Id);
            Assert.Null(mixed.Family);
            state.ReplaceDocumentForScreenshot(new LabelDocument { Labels = [new LabelDefinition { Setup = zpl }] });
            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            var chip = ((DesignerPage)window.PageFor("designer")).MediaChip;
            chip.Refresh();
            Assert.Equal(PrinterUxStrings.PrinterUx_Chip_Unknown, chip.NameText);

            // Alle Mitglieder P-touch: die Ansicht folgt ihnen (Band)
            state.UpdateSettings(s => s with
            {
                Printers = [.. s.Printers.Select(p => p.Id == "grp" ? p with { Members = ["pt"] } : p)],
            });
            var tape = MediaView.For(state, new LabelSetup { WidthMm = 50, HeightMm = 12, Media = MediaType.Continuous });
            Assert.Equal(("brother-pt", MediaLook.Tape, PrinterLanguage.BrotherPt), (tape.Family!.Id, tape.Look, tape.Language));
        });
    }

    [Fact]
    public void Erkennungshinweis_nach_Hinzufuegen_eines_Ptouch()
    {
        var platform = new PrintersUiTests.FakePlatform();
        platform.Provider.Queues = [new SystemPrinter("Beschriftung", true, "Brother PT-P710BT")];
        WithWindowAsync(async (state, window, _) =>
        {
            var page = Printers(window);
            await page.LoadQueuesAsync();
            Dispatcher.UIThread.RunJobs();
            Click(page.AddSystemButton);
            var printer = state.Settings.Printers.Single(p => p.Kind == PrinterKind.System);
            Assert.Equal(PrinterLanguage.BrotherPt, printer.Language);
            Assert.True(page.AddedHint.IsVisible);
            Assert.Equal("Brother P-touch erkannt – Sprache Brother P-touch-Raster und Familie „Brother PT-P710BT, Bänder 6–24 mm“ gesetzt.", page.AddedHintText);
            Assert.Equal("Brother P-touch · Beschriftungsgerät (Band) · Laminiertes Band (TZe)", page.Cards.Single(c => c.PrinterId == printer.Id).FamilyText);

            // Ohne Beleg: ZPL wie bisher, der Hinweis sagt es
            page.HostBox.Text = "127.0.0.1";
            page.PortBox.Text = "9102";
            Click(page.AddNetworkButton);
            Assert.StartsWith("„127.0.0.1“ hinzugefügt – kein bestimmter Drucker erkannt, Sprache ZPL gesetzt.", page.AddedHintText, StringComparison.Ordinal);
        }, platform);
    }

    // ================= Übersicht =================

    [Fact]
    public void Uebersicht_zeigt_alle_Familien_nach_Art_und_nach_Hersteller()
    {
        WithWindow((state, window, notices) =>
        {
            var overview = new SupportedPrintersWindow(state);
            Assert.False(overview.ByMaker);
            Assert.Equal(PrinterFamilies.Types.Select(PrinterFamilies.TypeName), overview.Groups);
            Assert.Equal(PrinterFamilies.All.Select(f => f.Id).Order(), overview.Rows.Keys.Order());
            var ptRow = overview.Rows["brother-pt"].GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();
            Assert.Contains("Brother P-touch-Raster · 180 dpi", ptRow);
            Assert.Contains("Laminiertes Band (TZe)", ptRow);
            Assert.Contains("USB/Systemwarteschlange", ptRow);
            Assert.Contains("Datei", ptRow);
            // C16c: Material und Anschlüsse mit Symbol, kein Prüfstand an echten Druckern
            var ptSymbols = overview.Rows["brother-pt"].GetLogicalDescendants().OfType<Control>().Select(c => c.Tag).ToList();
            Assert.Contains(MediaKind.LaminatedTape, ptSymbols);
            Assert.Contains(ConnectionKinds.SystemQueue, ptSymbols);
            Assert.Contains(ConnectionKinds.File, ptSymbols);
            Assert.DoesNotContain(ConnectionKinds.Network, ptSymbols);
            foreach (var row in overview.Rows.Values)
            {
                var texts = row.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
                Assert.DoesNotContain(texts, t => t.Contains("echten Druckern", StringComparison.Ordinal) || t.Contains("Seit Plakette", StringComparison.Ordinal));
            }

            overview.Group(byMaker: true);
            Assert.True(overview.ByMaker);
            Assert.Contains("Brother", overview.Groups);
            Assert.Equal("Alle Hersteller (Treiber)", overview.Groups[^1]);
            Assert.Equal(PrinterFamilies.All.Count, overview.Rows.Count);

            // Doku-Link: nie ein echter Browser im Test
            var opened = new List<Uri>();
            var before = SupportedPrintersWindow.OpenLink;
            SupportedPrintersWindow.OpenLink = uri =>
            {
                opened.Add(uri);
                return null;
            };
            try
            {
                var link = overview.Rows["brother-pt"].GetLogicalDescendants().OfType<Button>().Single();
                Click(link);
                Assert.Equal(SupportedPrintersWindow.DocsUrl + "#brother-pt", Assert.Single(opened).ToString());
            }
            finally
            {
                SupportedPrintersWindow.OpenLink = before;
            }
            overview.Window.Close();
        });
    }

    [Fact]
    public void Uebersicht_ist_aus_Drucker_hinzufuegen_erreichbar()
    {
        WithWindow((state, window, _) =>
        {
            var page = Printers(window);
            int opened = 0;
            page.ShowOverview = () =>
            {
                opened++;
                return Task.CompletedTask;
            };
            var link = page.AddGuideHost.GetLogicalDescendants().OfType<Button>()
                .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == PrinterUxStrings.PrinterUx_Overview_Open);
            Click(link);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, opened);
        });
    }
}
