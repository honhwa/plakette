// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Zpl;
using Plakette.UI.Designer;

namespace Plakette.Tests.Designer;

/// <summary>Arbeitsstand des Designers ohne Oberfläche: Befehle, Rückgängig je Schritt, Auswahl, Variablen, Fehler.</summary>
public sealed class DesignerSessionTests
{
    private static readonly FixedClock Clock = new(new DateTimeOffset(2026, 11, 27, 10, 30, 0, TimeSpan.Zero));

    /// <summary>Ein leeres Etikett 100 × 50 mm, Raster 1 mm mit Fang (Standard-Einstellungen).</summary>
    private static (AppState State, DesignerSession Session) Empty()
    {
        var state = AppState.OpenDemo(strict: true);
        state.NewDocument(new LabelSetup { WidthMm = 100, HeightMm = 50, Dpi = 203 });
        var session = new DesignerSession(state, Clock);
        session.Attach();
        return (state, session);
    }

    [Fact]
    public void Einfuegen_setzt_mittig_am_Raster_benennt_waehlt_und_markiert_ungespeichert()
    {
        var (state, session) = Empty();
        using var owner = state;
        var rect = (RectangleItem)session.Insert(DesignerSession.Create(ItemKind.Rectangle));

        Assert.Equal((35.0, 15.0), (rect.X, rect.Y)); // (100 − 30) / 2, (50 − 20) / 2
        Assert.Equal("Rechteck 1", rect.Name);
        Assert.Equal([rect.Id], session.Selection);
        Assert.True(state.IsDirty);
        Assert.Equal(1, session.History.UndoCount);

        var second = session.Insert(DesignerSession.Create(ItemKind.Rectangle));
        Assert.Equal("Rechteck 2", second.Name);
        var text = (TextItem)session.Insert(DesignerSession.Create(ItemKind.Text));
        Assert.Equal("Text", text.Content);
        Assert.Equal("Text 1", text.Name);
        Assert.Equal(text.X, DesignerGeometry.Snap(text.X, 1));
    }

    [Fact]
    public void Jede_Aenderung_ist_ein_Schritt_und_Rueckgaengig_stellt_den_Schnappschuss_her()
    {
        var (state, session) = Empty();
        using var owner = state;
        var text = (TextItem)session.Insert(DesignerSession.Create(ItemKind.Text));
        var afterInsert = LabelFile.Serialize(state.Document);

        Assert.True(session.Edit(_ => text.FontHeightMm = 6));
        Assert.False(session.Edit(_ => text.FontHeightMm = 6)); // keine Änderung → kein Schritt
        Assert.Equal(2, session.History.UndoCount);

        Assert.True(session.Undo());
        Assert.Equal(afterInsert, LabelFile.Serialize(state.Document));
        var restored = Assert.IsType<TextItem>(Assert.Single(state.Document.Items));
        Assert.Equal(4.0, restored.FontHeightMm);
        Assert.Equal([restored.Id], session.Selection); // die Auswahl bleibt

        Assert.True(session.Redo());
        Assert.Equal(6.0, Assert.IsType<TextItem>(Assert.Single(state.Document.Items)).FontHeightMm);

        Assert.True(session.Undo());
        Assert.True(session.Undo());
        Assert.Empty(state.Document.Items);
        Assert.False(session.Undo());
        Assert.True(state.IsDirty);
    }

    [Fact]
    public void Eine_Texteingabe_ist_ein_Schritt()
    {
        var (state, session) = Empty();
        using var owner = state;
        var text = (TextItem)session.Insert(DesignerSession.Create(ItemKind.Text));
        foreach (var content in new[] { "H", "Ha", "Hal", "Hallo" }) session.Edit(_ => text.Content = content, "content:" + text.Id);
        Assert.Equal(2, session.History.UndoCount);
        session.EndMerge();
        session.Edit(_ => text.Content = "Hallo Welt", "content:" + text.Id);
        Assert.Equal(3, session.History.UndoCount);

        session.Undo();
        Assert.Equal("Hallo", ((TextItem)state.Document.Items[0]).Content);
        session.Undo();
        Assert.Equal("Text", ((TextItem)state.Document.Items[0]).Content);
    }

    [Fact]
    public void Ein_Ziehvorgang_ist_ein_Schritt()
    {
        var (state, session) = Empty();
        using var owner = state;
        var line = session.Insert(DesignerSession.Create(ItemKind.Line));
        double x = line.X;
        session.BeginGesture();
        for (int i = 1; i <= 20; i++)
        {
            line.X = x + i;
            session.GestureChanged();
        }
        session.EndGesture();
        Assert.Equal(2, session.History.UndoCount);
        Assert.Equal(x + 20, state.Document.Items[0].X);
        session.Undo();
        Assert.Equal(x, state.Document.Items[0].X);

        // Ein Klick ohne Bewegung ergibt keinen Schritt
        session.BeginGesture();
        session.EndGesture();
        Assert.Equal(1, session.History.UndoCount);
    }

    [Fact]
    public void Pfeiltasten_verschieben_um_Rasterschritt_oder_ein_Zehntel_und_ergeben_zusammen_einen_Schritt()
    {
        var (state, session) = Empty();
        using var owner = state;
        state.UpdateSettings(s => s with { GridMm = 2.5 });
        var item = session.Insert(DesignerSession.Create(ItemKind.Ellipse));
        double x = item.X, y = item.Y;

        session.Nudge(1, 0, fine: false);
        session.Nudge(1, 0, fine: false);
        session.Nudge(0, -1, fine: true);
        Assert.Equal(x + 5, item.X);
        Assert.Equal(DesignerGeometry.Clean(y - 0.1), item.Y);
        Assert.Equal(2, session.History.UndoCount);

        // Gesperrte Objekte bleiben stehen
        session.Edit(_ => item.Locked = true);
        Assert.False(session.Nudge(1, 0, fine: false));
        Assert.Equal(x + 5, item.X);
    }

    [Fact]
    public void Ausrichten_ein_Objekt_am_Etikett_mehrere_aneinander()
    {
        var (state, session) = Empty();
        using var owner = state;
        var a = (RectangleItem)session.Insert(new RectangleItem { WidthMm = 20, HeightMm = 10 });
        var b = (RectangleItem)session.Insert(new RectangleItem { WidthMm = 10, HeightMm = 10 });
        session.Edit(_ => { a.X = 10; a.Y = 5; b.X = 40; b.Y = 30; });

        // Exakt in mm, nicht mit den auf Druckerpunkte gerundeten Rechtecken (10 mm sind bei 203 dpi 10,0098 mm)
        session.Select([a.Id]);
        session.Align(AlignMode.Right);
        Assert.Equal(80, a.X);
        session.Align(AlignMode.Bottom);
        Assert.Equal(40, a.Y);
        session.Align(AlignMode.Left);
        Assert.Equal(0, a.X);
        session.Align(AlignMode.Top);
        Assert.Equal(0, a.Y);
        session.Align(AlignMode.CenterHorizontal);
        Assert.Equal(40, a.X);
        session.Align(AlignMode.CenterVertical);
        Assert.Equal(20, a.Y);

        session.Edit(_ => { a.X = 10; a.Y = 5; });
        session.Select([a.Id, b.Id]);
        session.Align(AlignMode.Left);
        Assert.Equal(10, b.X);
        Assert.Equal(10, a.X);
        session.Align(AlignMode.Top);
        Assert.Equal(5, b.Y);
        session.Align(AlignMode.CenterHorizontal);
        Assert.Equal(15, b.X); // Mitte von a: 10 + 20 / 2
        Assert.Equal(10, a.X);
        session.Align(AlignMode.Right);
        Assert.Equal(20, b.X);
        session.Edit(_ => b.Y = 30);
        session.Align(AlignMode.Bottom);
        Assert.Equal((30.0, 30.0), (a.Y, b.Y)); // untere Kante von b: 30 + 10
        session.Align(AlignMode.CenterVertical);
        Assert.Equal((30.0, 30.0), (a.Y, b.Y));
    }

    [Fact]
    public void Drehen_um_die_Mitte_ist_exakt_und_viermal_wieder_am_Anfang()
    {
        var (state, session) = Empty();
        using var owner = state;
        var rect = (RectangleItem)session.Insert(new RectangleItem { WidthMm = 30, HeightMm = 20 });
        Assert.Equal((35.0, 15.0), (rect.X, rect.Y));
        session.Select([rect.Id]);

        session.RotateSelection();
        Assert.Equal((40.0, 10.0), (rect.X, rect.Y)); // Mitte (50, 25), sichtbar 20 x 30
        Assert.Equal(new RectMm(40, 10, 20, 30), session.ModelBoundsOf(rect));
        session.RotateSelection();
        session.RotateSelection();
        session.RotateSelection();
        Assert.Equal(Rotation.R0, rect.Rotation);
        Assert.Equal((35.0, 15.0), (rect.X, rect.Y));

        var line = (LineItem)session.Insert(new LineItem { LengthMm = 30, ThicknessMm = 0.5 });
        double x = line.X, y = line.Y;
        session.Select([line.Id]);
        for (int i = 0; i < 4; i++) session.RotateSelection();
        Assert.Equal((x, y), (line.X, line.Y));
    }

    [Fact]
    public void Reihenfolge_Drehen_Duplizieren_Loeschen()
    {
        var (state, session) = Empty();
        using var owner = state;
        var first = session.Insert(new RectangleItem { WidthMm = 30, HeightMm = 10 });
        var second = session.Insert(DesignerSession.Create(ItemKind.Ellipse));

        session.Select([first.Id]);
        session.MoveInOrder(forward: true);
        Assert.Same(first, state.Document.Items[1]);
        session.MoveInOrder(forward: false);
        Assert.Same(first, state.Document.Items[0]);

        var before = session.BoundsOf(first);
        session.RotateSelection();
        Assert.Equal(Rotation.R90, first.Rotation);
        var after = session.BoundsOf(first);
        Assert.Equal(before.CenterX, after.CenterX, 0.2);
        Assert.Equal(before.CenterY, after.CenterY, 0.2);
        Assert.Equal(before.Width, after.Height, 1);

        session.Select([first.Id, second.Id]);
        session.DuplicateSelection();
        Assert.Equal(4, state.Document.Items.Count);
        Assert.Equal(2, session.Selection.Count);
        var copy = state.Document.Items[2];
        Assert.NotEqual(first.Id, copy.Id);
        Assert.Equal(first.X + 1, copy.X);
        Assert.Equal("Rechteck 2", copy.Name);

        session.DeleteSelection();
        Assert.Equal(2, state.Document.Items.Count);
        Assert.Empty(session.Selection);
        session.Undo();
        Assert.Equal(4, state.Document.Items.Count);
    }

    [Fact]
    public void Groesse_ueber_Griffe_beachtet_die_Drehung()
    {
        var (state, session) = Empty();
        using var owner = state;
        var rect = (RectangleItem)session.Insert(new RectangleItem { WidthMm = 30, HeightMm = 10, Rotation = Rotation.R90 });
        var bounds = session.ModelBoundsOf(rect);
        Assert.Equal((10.0, 30.0), (bounds.Width, bounds.Height));
        // Sichtbar 10 breit und 30 hoch: rechte Kante 5 mm weiter → das Objekt wird 15 mm hoch (vor der Drehung)
        DesignerSession.ApplyBounds(rect, bounds with { Width = 15 }, bounds);
        Assert.Equal(15, rect.HeightMm);
        Assert.Equal(30, rect.WidthMm);

        // Ziehen an Griffen mit Fang (1 mm): die gezogene Kante liegt genau am Raster, die andere bleibt genau
        var plain = (RectangleItem)session.Insert(new RectangleItem { WidthMm = 20, HeightMm = 10 });
        session.Edit(_ => { plain.X = 10; plain.Y = 10; });
        var start = session.ModelBoundsOf(plain);
        DesignerSession.ApplyBounds(plain, DesignerGeometry.Resize(start, ResizeHandle.Right, 5.2, 3, 1), start);
        Assert.Equal((10.0, 25.0, 10.0), (plain.X, plain.WidthMm, plain.HeightMm));
        start = session.ModelBoundsOf(plain);
        DesignerSession.ApplyBounds(plain, DesignerGeometry.Resize(start, ResizeHandle.Left, -3.2, 0, 1), start);
        Assert.Equal((7.0, 28.0), (plain.X, plain.WidthMm));
        start = session.ModelBoundsOf(plain);
        DesignerSession.ApplyBounds(plain, DesignerGeometry.Resize(start, ResizeHandle.TopLeft, 0.4, 0.6, 1), start);
        Assert.Equal((7.0, 11.0, 28.0, 9.0), (plain.X, plain.Y, plain.WidthMm, plain.HeightMm));

        var box = (TextItem)session.Insert(new TextItem { Content = "Box", BoxWidthMm = 30 });
        session.Edit(_ => { box.X = 10; box.Y = 30; });
        start = session.ModelBoundsOf(box);
        Assert.Equal(30, start.Width);
        DesignerSession.ApplyBounds(box, DesignerGeometry.Resize(start, ResizeHandle.Right, 5.1, 0, 1), start);
        Assert.Equal(35, box.BoxWidthMm);
        Assert.Equal((10.0, 30.0), (box.X, box.Y));

        // Linien ändert man an ihren beiden Endpunkten (Griffe längs der Linie, B3) und am Dreh-Anfasser
        var line = new LineItem { LengthMm = 20 };
        Assert.Equal(ResizeHandle.Left | ResizeHandle.Right, DesignerSession.HandlesFor(line));
        Assert.Equal(ResizeHandle.TopLeft | ResizeHandle.BottomRight, DesignerSession.HandlesFor(new TextBoxItem()));
        Assert.Equal(ResizeHandle.None, DesignerSession.HandlesFor(new TextItem()));
        Assert.Equal(ResizeHandle.Left | ResizeHandle.Right, DesignerSession.HandlesFor(new TextItem { BoxWidthMm = 30 }));
        // Barcodes: Breite in Modulschritten, Höhe der Striche (B6)
        Assert.Equal(ResizeHandle.TopLeft | ResizeHandle.BottomRight, DesignerSession.HandlesFor(new BarcodeItem()));
        Assert.Equal(ResizeHandle.None, DesignerSession.HandlesFor(new ImageItem { Locked = true }));
    }

    [Fact]
    public void Variablen_anlegen_umbenennen_mit_Platzhaltern_und_Namenspruefung()
    {
        var (state, session) = Empty();
        using var owner = state;
        var prompt = session.AddVariable(VariableKind.Prompt);
        Assert.Equal("Eingabe1", prompt.Name);
        Assert.Same(prompt, session.SelectedVariable);
        var counter = session.AddVariable(VariableKind.Counter);
        Assert.Equal("Zähler1", counter.Name);
        var date = session.AddVariable(VariableKind.DateTime);
        Assert.IsType<DateTimeVariable>(date);

        var text = (TextItem)session.Insert(new TextItem { Content = "Nr. {eingabe1} / {Zähler1} {{fest}}" });
        Assert.True(session.RenameVariable(prompt, "Artikel", out var error));
        Assert.Null(error);
        Assert.Equal("Nr. {Artikel} / {Zähler1} {{fest}}", text.Content);

        Assert.False(session.RenameVariable(prompt, "1abc", out error));
        Assert.Contains("Buchstaben", error);
        Assert.False(session.RenameVariable(prompt, "ZÄHLER1", out error));
        Assert.Contains("ZÄHLER1", error);
        Assert.False(session.RenameVariable(prompt, new string('a', 51), out _));
        Assert.Equal("Artikel", prompt.Name);

        // Umbenennen ist ein Schritt (samt Platzhaltern)
        session.Undo();
        Assert.Equal("Eingabe1", state.Document.Variables[0].Name);
        Assert.Equal("Nr. {eingabe1} / {Zähler1} {{fest}}", ((TextItem)state.Document.Items[0]).Content);

        session.DeleteVariable(state.Document.Variables[1]);
        Assert.Equal(2, state.Document.Variables.Count);
        Assert.Null(session.SelectedVariable);
    }

    [Fact]
    public void Platzhalter_umbenennen_laesst_fehlerhafte_Inhalte_stehen()
    {
        Assert.Equal("{neu}{andere}", DesignerSession.RenamePlaceholder("{ALT}{andere}", "alt", "neu"));
        Assert.Equal("{alt", DesignerSession.RenamePlaceholder("{alt", "alt", "neu"));
        Assert.Equal("ohne", DesignerSession.RenamePlaceholder("ohne", "alt", "neu"));
    }

    [Fact]
    public void Vorschau_loest_Platzhalter_mit_Standardwerten_auf_und_meldet_Fehler_am_Objekt()
    {
        var (state, session) = Empty();
        using var owner = state;
        session.Edit(d => d.Variables.Add(new PromptVariable { Name = "Code", DefaultValue = "4006381333931" }));
        session.Edit(d => d.Variables.Add(new CounterVariable { Name = "Nr", Start = 7, Digits = 3 }));
        session.Edit(d => d.Variables.Add(new DateTimeVariable { Name = "Datum", Format = "yyyy-MM-dd", OffsetDays = 1 }));
        var text = (TextItem)session.Insert(new TextItem { Content = "{Nr} {Datum}" });
        var ean = (BarcodeItem)session.Insert(new BarcodeItem { Symbology = Symbology.Ean13, Content = "{Code}" });
        var bad = (BarcodeItem)session.Insert(new BarcodeItem { Symbology = Symbology.Ean13, Content = "12" });
        var unknown = (TextItem)session.Insert(new TextItem { Content = "{Gibts}" });

        var analysis = session.Analysis;
        Assert.Equal("007 2026-11-28", analysis.For(text)!.Content);
        Assert.Null(analysis.For(text)!.Error);
        Assert.Equal("4006381333931", analysis.For(ean)!.Content);
        Assert.Null(analysis.For(ean)!.Error);
        Assert.NotNull(analysis.For(bad)!.Error);
        Assert.Contains("Gibts", analysis.For(unknown)!.Error);
        Assert.Equal("007", analysis.PreviewValue(state.Document.Variables[1]));

        // Pflichteingabe ohne Standardwert: kein Fehler im Entwurf (der Druck fragt sie ab)
        session.Edit(d => ((PromptVariable)d.Variables[0]).DefaultValue = "");
        session.Edit(d => ((PromptVariable)d.Variables[0]).Required = true);
        Assert.Null(session.Analysis.VariableError(state.Document.Variables[0]));

        // Ein Standardwert, der Höchstlänge oder erlaubte Zeichen verletzt, bleibt ein Fehler
        session.Edit(d => ((PromptVariable)d.Variables[0]).DefaultValue = "12345");
        session.Edit(d => ((PromptVariable)d.Variables[0]).MaxLength = 3);
        Assert.NotNull(session.Analysis.VariableError(state.Document.Variables[0]));
        session.Edit(d => ((PromptVariable)d.Variables[0]).MaxLength = null);
        session.Edit(d => ((PromptVariable)d.Variables[0]).Allowed = AllowedCharacters.Digits);
        session.Edit(d => ((PromptVariable)d.Variables[0]).DefaultValue = "12a");
        Assert.NotNull(session.Analysis.VariableError(state.Document.Variables[0]));
    }

    [Fact]
    public void Anderes_Etikett_leert_Rueckgaengig_und_Auswahl()
    {
        var (state, session) = Empty();
        using var owner = state;
        int switched = 0;
        session.Switched += () => switched++;
        session.Insert(DesignerSession.Create(ItemKind.Text));
        Assert.True(session.History.CanUndo);

        state.NewDocument();
        Assert.Equal(1, switched);
        Assert.False(session.History.CanUndo);
        Assert.Empty(session.Selection);
        Assert.Same(state.Document, session.Document);

        // Rückgängig ersetzt das Dokument ohne „anderes Etikett“
        session.Insert(DesignerSession.Create(ItemKind.Text));
        session.Undo();
        Assert.Equal(1, switched);
        Assert.True(session.History.CanRedo);
    }

    [Fact]
    public void Bilder_werden_als_eingebettete_Datei_im_Dokument_gespeichert()
    {
        var (state, session) = Empty();
        using var owner = state;
        using var bitmap = new SkiaSharp.SKBitmap(40, 20);
        bitmap.Erase(SkiaSharp.SKColors.Black);
        using var data = bitmap.Encode(SkiaSharp.SKEncodedImageFormat.Png, 100);
        var bytes = data.ToArray();

        var image = session.InsertImage(bytes, "logo.png");
        Assert.NotNull(image);
        // Eingebettet als eingebettete Datei (SHA-256), Originalgröße bei 96 dpi gemerkt
        Assert.Equal("", image.ImageBase64);
        var asset = Assert.Single(state.Document.Assets);
        Assert.Equal(LabelAssets.IdOf(bytes), image.AssetId);
        Assert.Equal(("image/png", "logo.png"), (asset.MediaType, asset.FileName));
        Assert.Equal(40 * 25.4 / 96, image.WidthMm, 2);
        Assert.Equal(20 * 25.4 / 96, image.HeightMm, 2);
        Assert.Equal(image.WidthMm, image.OriginalWidthMm!.Value, 2);
        Assert.Null(session.Analysis.For(image)!.Error);
        var reloaded = LabelFile.Deserialize(LabelFile.Serialize(state.Document));
        Assert.Equal(image.AssetId, Assert.IsType<ImageItem>(reloaded.Items.Single()).AssetId);
        Assert.Equal(asset.Data, reloaded.Assets.Single().Data);

        // Dasselbe Bild noch einmal: dieselbe eingebettete Datei; Rückgängig nimmt Objekt und Datei zurück
        var second = session.InsertImage(bytes, "logo.png");
        Assert.Equal(image.AssetId, second!.AssetId);
        Assert.Single(state.Document.Assets);
        Assert.True(session.Undo());
        Assert.True(session.Undo());
        Assert.Empty(state.Document.Items);
        Assert.Empty(state.Document.Assets);

        string? notice = null;
        state.Notice += (_, text) => notice = text;
        Assert.Null(session.InsertImage([1, 2, 3, 4]));
        Assert.Equal("Das Bildformat wird nicht unterstützt (möglich sind PNG, JPEG, BMP, GIF, TIFF, WebP, ICO, PCX, PSD, TGA, PNM, JPEG 2000, Fax, SVG, PDF, EMF/WMF).", notice);
        Assert.Empty(state.Document.Items);
    }

    [Fact]
    public void Lage_ausserhalb_des_FO_Bereichs_ist_ein_Fehler_wie_beim_Druck()
    {
        var (state, session) = Empty();
        using var owner = state;

        // Drehen an der Oberkante: die Linie ragt über den Rand, der Druck bräche ab
        var line = (LineItem)session.Insert(new LineItem { LengthMm = 30, ThicknessMm = 0.5 });
        session.Edit(_ => (line.X, line.Y) = (5, 2));
        session.Select([line.Id]);
        Assert.Null(session.Analysis.For(line)!.Error);
        session.RotateSelection();
        Assert.True(line.Y < 0);
        var error = session.Analysis.For(line)!.Error;
        Assert.NotNull(error);
        var printed = Assert.Throws<ZplException>(() => ZplWriter.Write(state.Document, session.Analysis.Data, 1));
        Assert.Contains(error, printed.Message, StringComparison.Ordinal);
        session.Undo();
        line = (LineItem)state.Document.Items.Single(); // Rückgängig stellt ein neues Etikett her
        Assert.Null(session.Analysis.For(line)!.Error);

        // Pfeiltaste links an X = 0
        session.Edit(_ => line.X = 0);
        session.Nudge(-1, 0, fine: false);
        Assert.Equal(-1, line.X);
        Assert.NotNull(session.Analysis.For(line)!.Error);
        session.Nudge(1, 0, fine: false);
        Assert.Null(session.Analysis.For(line)!.Error);

        // Nahe der oberen Grenze zählt der Ursprung nach dem Versatz der Klarschrift oberhalb – genau wie beim Druck
        double nearMax = Units.ToMm(ZplWriter.MaxFieldOrigin - 5, 203);
        var rect = session.Insert(new RectangleItem { WidthMm = 30, HeightMm = 20 });
        var barcode = session.Insert(new BarcodeItem { Content = "123", HumanReadable = HumanReadablePosition.Above });
        session.Edit(_ =>
        {
            state.Document.Items.Remove(line);
            (rect.X, rect.Y) = (10, nearMax);
            (barcode.X, barcode.Y) = (50, nearMax);
        });
        Assert.Null(session.Analysis.For(rect)!.Error);
        Assert.NotNull(session.Analysis.For(barcode)!.Error);
        var data = session.Analysis.Data;
        ZplWriter.Write(new LabelDocument { Setup = state.Document.Setup, Items = [rect] }, data, 1);
        var outside = Assert.Throws<ZplException>(() => ZplWriter.Write(new LabelDocument { Setup = state.Document.Setup, Items = [barcode] }, data, 1));
        Assert.Equal(session.Analysis.For(barcode)!.Error, Assert.Single(outside.Errors).Message);
    }

    /// <summary>Eine Zeit, die nur weiterläuft, wenn der Test es sagt.</summary>
    private sealed class ManualTime : TimeProvider
    {
        private long _ticks;

        public void Advance(TimeSpan span) => _ticks += span.Ticks;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        public override long GetTimestamp() => _ticks;
    }

    [Fact]
    public void Pfeiltasten_beginnen_nach_einer_Pause_oder_dem_Speichern_einen_neuen_Schritt()
    {
        var state = AppState.OpenDemo(strict: true);
        using var owner = state;
        using var temp = new Plakette.Tests.TestSupport.TempFolder();
        state.NewDocument(new LabelSetup { WidthMm = 100, HeightMm = 50, Dpi = 203 });
        var time = new ManualTime();
        var session = new DesignerSession(state, Clock, time);
        session.Attach();
        var item = session.Insert(DesignerSession.Create(ItemKind.Rectangle));
        double x = item.X;
        int steps = session.History.UndoCount;

        // Schnell hintereinander: ein Schritt
        session.Nudge(1, 0, fine: false);
        time.Advance(TimeSpan.FromMilliseconds(900));
        session.Nudge(1, 0, fine: false);
        Assert.Equal(steps + 1, session.History.UndoCount);

        // 1 s Pause: neuer Schritt
        time.Advance(DesignerSession.NudgePause);
        session.Nudge(1, 0, fine: false);
        Assert.Equal(steps + 2, session.History.UndoCount);

        // Speichern: neuer Schritt, auch ohne Pause
        Assert.True(state.SaveTo(temp.File("pfeile.plakette")));
        time.Advance(TimeSpan.FromMilliseconds(10));
        session.Nudge(1, 0, fine: false);
        Assert.Equal(steps + 3, session.History.UndoCount);
        Assert.Equal(x + 4, item.X);

        // Ein Rückgängig nimmt nur die Bewegung nach dem Speichern zurück
        Assert.True(session.Undo());
        Assert.Equal(x + 3, session.Document.Items.Single(i => i.Id == item.Id).X);
    }
}
