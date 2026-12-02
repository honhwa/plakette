// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Tests.Rendering.Images;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>Bildseite und Hintergrund im Eigenschaftenbereich, Bild-Editor (B7), ohne Bildschirm.</summary>
public sealed class ImageUiTests
{
    private static (AppState State, MainWindow Window, DesignerPage Page) Open()
    {
        var state = AppState.OpenDemo(strict: false);
        state.NewDocument(new LabelSetup { WidthMm = 100, HeightMm = 50, Dpi = 203 });
        var window = new MainWindow(state) { Width = 1400, Height = 900 };
        window.Show();
        window.ShowPage("designer");
        Dispatcher.UIThread.RunJobs();
        return (state, window, (DesignerPage)window.PageFor("designer"));
    }

    private static void Type(TextBoxField field, string text)
    {
        field.TextBox.Focus();
        field.TextBox.Text = text;
        field.Commit();
    }

    private static Button Button(DesignerPage page, string name) =>
        page.Properties.GetLogicalDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);

    [Fact]
    public void Bildseite_Groesse_Einpassen_Quelle_und_Darstellung()
    {
        UiSession.Run(() =>
        {
            var (state, window, page) = Open();
            using var owner = state;
            try
            {
                var image = page.Session.InsertImage(ImageFixtures.PngWithDpi(96), "logo.png")!;
                Dispatcher.UIThread.RunJobs();
                // Seitenverhältnis beibehalten (beim Einfügen an): Breite ändert die Höhe mit
                Assert.True(page.Properties.Field<CheckField>("Seitenverhältnis beibehalten")!.CheckBox.IsChecked);
                Type(page.Properties.Field<NumberField>("Breite")!, "20");
                Assert.Equal((20, 20), (image.WidthMm, image.HeightMm));
                // Originalgröße anzeigen und zurücksetzen
                Assert.Contains("Originalgröße: 2,12 × 2,12 mm (8 × 8 Pixel)", string.Join("|", page.Properties.Fields.OfType<InfoField>().Select(f => f.Text)), StringComparison.Ordinal);
                Button(page, "Auf Originalgröße zurücksetzen").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Assert.Equal(2.12, image.WidthMm, 2);
                // Einpassen und Raster
                page.Properties.Field<ChoiceField<ImageFit>>("Einpassen")!.ComboBox.SelectedIndex = 2;
                Assert.Equal(ImageFit.Proportional, image.Fit);
                page.Properties.Field<ChoiceField<DitherMode>>("Rastern")!.ComboBox.SelectedIndex = 2;
                Assert.Equal(DitherMode.Ordered, image.DitherMode);
                page.Properties.Field<CheckField>("Waagerecht spiegeln")!.CheckBox.IsChecked = true;
                Assert.True(image.MirrorHorizontal);
                // Bildfarbe erzwingen: Farbfeld erscheint
                page.Properties.Field<CheckField>("Bildfarbe erzwingen")!.CheckBox.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                var color = page.Properties.Field<TextField>("Farbe (#RRGGBB, leer = schwarz)")!;
                Type(color, "rot");
                Assert.Equal("Farbe als #RRGGBB oder #AARRGGBB eingeben.", color.ErrorText);
                Type(color, "#FF0000");
                Assert.Equal("#FF0000", image.Color);
                page.Properties.Field<ChoiceField<PrinterStorage?>>("An den Drucker senden")!.ComboBox.SelectedIndex = 1;
                Assert.Equal(PrinterStorage.Ram, image.StoreInPrinter);
                Assert.Null(page.Session.Analysis.For(image)!.Error);

                // Quelle: aus einer Datenquelle – Wert mit Platzhalter, eingebettete Datei entfernt
                page.Properties.Field<ChoiceField<ImageSourceKind>>("Quelle")!.ComboBox.SelectedIndex = 2;
                Dispatcher.UIThread.RunJobs();
                Assert.Null(image.AssetId);
                Assert.Empty(state.Document.Assets);
                var value = page.Properties.Field<TextField>("Bild aus Daten")!;
                Type(value, "{Bild");
                Assert.NotNull(value.ErrorText);
                Type(value, "{Bild}");
                Assert.Equal("{Bild}", image.Path);
                Assert.Equal(ImageSourceKind.DataSource, DesignerSession.SourceOf(image));
                // Rückgängig bis zum eingebetteten Bild
                while (DesignerSession.SourceOf(image) != ImageSourceKind.Embedded || image.AssetId is null)
                {
                    Assert.True(page.Session.Undo());
                    image = (ImageItem)state.Document.Items.Single();
                }
                Assert.Single(state.Document.Assets);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Verknuepfen_Einbetten_Entfernen_und_Hintergrund()
    {
        UiSession.Run(() =>
        {
            var (state, window, page) = Open();
            using var owner = state;
            using var folder = new TempFolder();
            try
            {
                File.WriteAllBytes(folder.File("logo.png"), ImageFixtures.Png());
                Assert.True(state.SaveTo(folder.File("etikett.plakette")));
                var image = page.Session.InsertLinkedImage(folder.File("logo.png"))!;
                Assert.Equal("logo.png", image.Path);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal("logo.png", page.Properties.Field<TextField>("Datei")!.TextBox.Text);
                Button(page, "Bild im Etikett einbetten").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Assert.Null(image.Path);
                Assert.Equal(LabelAssets.IdOf(ImageFixtures.Png()), image.AssetId);
                Dispatcher.UIThread.RunJobs();
                Button(page, "Eingebettetes Bild entfernen").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Assert.Null(image.AssetId);
                Assert.Empty(state.Document.Assets);
                Assert.Equal("Das Bild hat keine Daten.", page.Session.Analysis.For(image)!.Error);

                // Hintergrund: ohne Auswahl in den Etiketteneigenschaften
                page.Session.Select([]);
                Dispatcher.UIThread.RunJobs();
                page.Properties.Field<CheckField>("Hintergrund verwenden")!.CheckBox.IsChecked = true;
                Dispatcher.UIThread.RunJobs();
                Assert.NotNull(state.Document.Setup.Background);
                Assert.True(page.Session.LinkBackground(folder.File("logo.png")));
                Assert.Equal("logo.png", state.Document.Setup.Background!.ImagePath);
                Dispatcher.UIThread.RunJobs();
                page.Properties.Field<ChoiceField<BackgroundFit>>("Lage des Bildes")!.ComboBox.SelectedIndex = 3;
                Assert.Equal(BackgroundFit.Tile, state.Document.Setup.Background.Fit);
                page.Properties.Field<CheckField>("Hintergrundbild mitdrucken")!.CheckBox.IsChecked = true;
                Assert.True(state.Document.Setup.Background.Print);
                Assert.True(page.Session.EmbedLinkedBackground());
                Assert.Null(state.Document.Setup.Background.ImagePath);
                Assert.Single(state.Document.Assets);
                page.Properties.Field<CheckField>("Hintergrund verwenden")!.CheckBox.IsChecked = false;
                Assert.Null(state.Document.Setup.Background);
                Assert.Empty(state.Document.Assets);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Speichern_unter_haelt_verknuepfte_Bilder_und_Rueckgaengig_den_Ordner()
    {
        UiSession.Run(() =>
        {
            var (state, window, page) = Open();
            using var owner = state;
            using var folder = new TempFolder();
            try
            {
                File.WriteAllBytes(folder.File("logo.png"), ImageFixtures.Png());
                Assert.True(state.SaveTo(folder.File("etikett.plakette")));
                var image = page.Session.InsertLinkedImage(folder.File("logo.png"))!;
                Directory.CreateDirectory(folder.File("kopie"));
                Assert.True(state.SaveTo(folder.File("kopie", "etikett.plakette")));
                image = (ImageItem)state.Document.Items.Single();
                Assert.Equal(folder.File("logo.png"), image.Path);
                Assert.Equal(folder.File("kopie"), LabelImages.BaseDirectory(state.Document));
                // Rückgängig liefert ein neues Dokument: der Ordner bleibt
                page.Session.Nudge(1, 0, fine: true);
                Assert.True(page.Session.Undo());
                Assert.Equal(folder.File("kopie"), LabelImages.BaseDirectory(state.Document));
                Assert.Null(page.Session.Analysis.For(state.Document.Items.Single())!.Error);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Bild_Editor_dreht_schneidet_und_liefert_ein_PNG()
    {
        UiSession.Run(() =>
        {
            var dialog = typeof(ImageEditorDialog).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0]
                .Invoke([ImageFixtures.Png(), "logo.png", 1]);
            var editor = (ImageEditorDialog)dialog;
            var window = editor.CreateWindow(out var result);
            window.Show();
            try
            {
                var buttons = window.GetLogicalDescendants().OfType<Button>().ToList();
                buttons.First(b => (string?)b.Content == "Nach rechts drehen").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                Assert.Equal(1, editor.Edit.QuarterTurns);
                window.GetLogicalDescendants().OfType<CheckBox>().First(c => (string?)c.Content == "Farben umkehren").IsChecked = true;
                Assert.True(editor.Edit.Invert);
                buttons.First(b => (string?)b.Content == "Übernehmen").RaiseEvent(new RoutedEventArgs(Avalonia.Controls.Button.ClickEvent));
                var png = result();
                Assert.NotNull(png);
                // Gedreht und umgekehrt: oben weiß (war links schwarz → nach rechts gedreht oben → umgekehrt weiß)
                using var bitmap = SkiaSharp.SKBitmap.Decode(png);
                Assert.Equal(SkiaSharp.SKColors.White, bitmap.GetPixel(4, 1));
                Assert.Equal(SkiaSharp.SKColors.Black, bitmap.GetPixel(4, 6));
                Assert.Equal(LabelImages.Read(ImageFixtures.Png(), null).WidthMm, LabelImages.Read(png!, null).WidthMm, 2);
            }
            finally
            {
                window.Close();
            }
        });
    }
}
