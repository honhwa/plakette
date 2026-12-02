// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Barcodes;
using Plakette.Core.Data;
using Plakette.Core.Devices.Profiles;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using static Plakette.Tests.Printing.Languages.Emulation.EmulationTestSupport;

namespace Plakette.Tests.Printing.Languages.Emulation;

/// <summary>
/// Spezifikation 0.3 §4.4, §7 C5 Abnahme 2 und 3: Der ZPL-Weg sendet für ein Emulationsprofil die ausgelassenen Einstellungen
/// nicht, schreibt Grafik unkomprimiert und prüft die erzeugten Bytes gegen die Befehlsliste des Herstellers – jede
/// Abweichung ist eine Warnung <c>print.profileOmitted</c> mit Befehl und Einstellung bzw. Objekt, nie still. Ohne Profil
/// und mit den Profilen aus 0.2 bleibt jedes Byte wie bisher.
/// </summary>
public sealed class EmulationCommandCheckTests
{
    private static string F(string format, params object?[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

    // ================= Zerlegen =================

    [Fact]
    public void Zerlegt_Befehle_mit_Schriftnamen_Felddaten_und_Kommentaren()
    {
        var commands = EmulationCommandCheck.Commands("^XA\n^A0N,30,30^FO1,2^FDa~b^c^FS^A@N,20,20,E:X.TTF^FXkommentar ~HS^FS\n~SD15^xz"u8.ToArray());
        Assert.Equal(["^XA", "^A", "^FO", "^FD", "^C", "^FS", "^A@", "^FX", "^FS", "~SD", "^XZ"], commands.Select(c => c.Name));
        // ~ in Felddaten und Kommentaren ist ein Zeichen; „^c“ ist ein (unbekannter) Befehl mit einem Zeichen danach
        Assert.Equal("a~b", commands[3].Parameters);
        Assert.Equal("0N,30,30", commands[1].Parameters);
        Assert.Equal("kommentar ~HS", commands[7].Parameters);
        Assert.Equal(0, commands[0].Offset);
        Assert.Equal(4, commands[1].Offset);
    }

    [Fact]
    public void Zerlegt_Praefixwechsel_und_ueberspringt_Binaerdaten()
    {
        // ^CC wechselt das Format-Präfix: danach ist „+“ das Präfix, „^“ ein Zeichen
        var changed = EmulationCommandCheck.Commands("^XA^CC+\n+FO1,1+FDa^b+FS+XZ"u8.ToArray());
        Assert.Equal(["^XA", "^CC", "^FO", "^FD", "^FS", "^XZ"], changed.Select(c => c.Name));
        Assert.Equal("a^b", changed[3].Parameters);
        // ^GFB: 4 binäre Bytes (mit ^ und ~ darin) werden übersprungen
        byte[] binary = [.. "^XA^GFB,4,4,1,"u8, (byte)'^', (byte)'~', (byte)'X', (byte)'A', .. "^FS^XZ"u8];
        Assert.Equal(["^XA", "^GF", "^FS", "^XZ"], EmulationCommandCheck.Commands(binary).Select(c => c.Name));
        // ~DY mit Format B ebenso
        byte[] font = [.. "~DYE:F,B,T,3,,"u8, (byte)'^', (byte)'P', (byte)'R', .. "^XA^XZ"u8];
        Assert.Equal(["~DY", "^XA", "^XZ"], EmulationCommandCheck.Commands(font).Select(c => c.Name));
        // Hexdaten (Format A) laufen bis zum nächsten Präfix
        Assert.Equal(["^XA", "^GF", "^FS", "^XZ"], EmulationCommandCheck.Commands("^XA^GFA,2,2,1,FF00^FS^XZ"u8.ToArray()).Select(c => c.Name));
        // Längenangabe nahe int.MaxValue (eigene Befehle): kein Überlauf, der Rest sind Binärdaten wie bei ~DY
        byte[] huge = [.. "^XA^GFB,2147483647,1,1,"u8, 1, .. "^XZ"u8];
        Assert.Equal(["^XA", "^GF"], EmulationCommandCheck.Commands(huge).Select(c => c.Name));
        byte[] hugeFont = [.. "~DYE:F,B,T,2147483000,,"u8, 1, .. "^XA^XZ"u8];
        Assert.Equal(["~DY"], EmulationCommandCheck.Commands(hugeFont).Select(c => c.Name));
        // Längenangabe über int.MaxValue bzw. über long.MaxValue: ebenso Binärdaten bis zum Ende (keine falschen Befehle wie ^BP)
        Assert.Equal(["^XA", "^GF"], EmulationCommandCheck.Commands("^XA^GFB,3000000000,1,1,^BP^XZ"u8.ToArray()).Select(c => c.Name));
        Assert.Equal(["^XA", "^GF"], EmulationCommandCheck.Commands("^XA^GFB,99999999999999999999,1,1,^BP^XZ"u8.ToArray()).Select(c => c.Name));
        // Keine Zahl: keine Binärdaten, die Befehle danach zählen
        Assert.Equal(["^XA", "^GF", "^BP", "^XZ"], EmulationCommandCheck.Commands("^XA^GFB,1x,1,1,^BP^XZ"u8.ToArray()).Select(c => c.Name));
    }

    // ================= Ohne Profil wie 0.2 =================

    [Fact]
    public void Ohne_Profil_und_mit_Profilen_aus_0_2_byte_gleich()
    {
        var doc = Label();
        doc.Items.Add(Graphic());
        doc.Setup.SpeedIps = 4;
        doc.Setup.Print.GraphicCompression = GraphicCompression.Z64;
        var plain = Write(doc, null);
        foreach (var id in new[] { "zpl-4in", "zpl-6in", "zpl-8in", "zpl-mobile" })
        {
            var (_, bytes, warnings) = Write(doc, id);
            Assert.Equal(plain.Bytes, bytes);
            Assert.Empty(warnings);
        }
        Assert.Contains("^PR4\n", plain.Text, StringComparison.Ordinal);
        Assert.Contains(":Z64:", plain.Text, StringComparison.Ordinal);
    }

    // ================= Brother TD/RJ (Abnahme 2) =================

    [Fact]
    public void Brother_sendet_keine_Geschwindigkeit_und_warnt()
    {
        var doc = Label();
        doc.Setup.SpeedIps = 4;
        var (text, _, warnings) = Write(doc, "brother-td-zpl");
        Assert.DoesNotContain("^PR", text, StringComparison.Ordinal);
        var omitted = Assert.Single(warnings);
        Assert.Equal((ProfileWarnings.OmittedCode, "setup.speedIps"), (omitted.Code, omitted.Path));
        Assert.Equal(F(DeviceStrings.Device_Profile_Omitted, "setup.speedIps"), omitted.Message);
        // Das Etikett des Benutzers bleibt unverändert
        Assert.Equal(4, doc.Setup.SpeedIps);
        // Ohne Geschwindigkeit: keine Warnung, gleiche Bytes wie ohne Profil
        doc.Setup.SpeedIps = null;
        var quiet = Write(doc, "brother-td-zpl");
        Assert.Empty(quiet.Warnings);
        Assert.Equal(Write(doc, null).Bytes, quiet.Bytes);
    }

    [Fact]
    public void Brother_Grafikmodus_sendet_auch_keine_Geschwindigkeit()
    {
        var doc = Label();
        doc.Setup.SpeedIps = 4;
        doc.Setup.Printer = new PrinterBinding { WholeLabelAsGraphic = true };
        var (text, _, warnings) = Write(doc, "brother-td-zpl");
        Assert.Contains("^GFA", text, StringComparison.Ordinal);
        Assert.DoesNotContain("^PR", text, StringComparison.Ordinal);
        Assert.Equal(["setup.speedIps"], warnings.Select(w => w.Path));
        Assert.Contains("^PR4\n", Write(doc, "zpl-4in").Text, StringComparison.Ordinal);
    }

    [Fact]
    public void Brother_Stapelpause_meldet_Befehl_und_Einstellung()
    {
        var doc = Label();
        doc.Setup.Print.Batch = new BatchSettings { Mode = BatchMode.FixedCount, Count = 2, Action = BatchAction.Pause };
        doc.PrimaryLabel.Pages.Add(new LabelPage { Id = "kopf", Role = PageRole.Header, Items = [new TextItem { Id = "k", X = 2, Y = 2, Content = "KOPF", FontHeightMm = 3 }] });
        var (text, _, warnings) = Write(LabelValidator.Normalize(doc), "brother-td-zpl", 4);
        Assert.Contains("^PP\n", text, StringComparison.Ordinal);
        var pause = Assert.Single(warnings);
        Assert.Equal(("setup.print.batch.action", F(EmulationStrings.Emulation_Warning_CommandSetting, "^PP", "setup.print.batch.action")), (pause.Path, pause.Message));
        // cab kennt ^PP
        Assert.Empty(Write(LabelValidator.Normalize(doc), "cab-zpl", 4).Warnings);
    }

    [Fact]
    public void Brother_Schneidwerk_meldet_XB()
    {
        var doc = Label();
        doc.Setup.Cutter = new CutterSettings();
        doc.Variables.Add(new CounterVariable { Name = "N" });
        doc.Items.Add(new TextItem { Id = "nr", X = 2, Y = 12, Content = "{N}", FontHeightMm = 3 });
        var (text, _, warnings) = Write(doc, "brother-td-zpl", 3);
        Assert.Equal(2, Count(text, "^XB"));
        var cut = Assert.Single(warnings);
        Assert.Equal((ProfileWarnings.OmittedCode, "setup.cutter"), (cut.Code, cut.Path));
        Assert.Contains("^XB", cut.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Brother_Plessey_meldet_das_Objekt()
    {
        var doc = Label();
        doc.Items.Add(new BarcodeItem { Id = "pl", Name = "Lager", Symbology = Symbology.Plessey, Content = "12AB", X = 2, Y = 10, HeightMm = 8 });
        var (text, _, warnings) = Write(doc, "brother-td-zpl");
        Assert.Contains("^BP", text, StringComparison.Ordinal);
        var plessey = Assert.Single(warnings);
        Assert.Equal(("pl", F(EmulationStrings.Emulation_Warning_CommandItem, "^BP", "Lager")), (plessey.Path, plessey.Message));
        Assert.Empty(Write(doc, "cab-zpl").Warnings);
    }

    [Fact]
    public void Brother_Pause_nach_Etiketten_und_QR_Code_mit_fester_Maske()
    {
        var doc = Label();
        doc.Setup.Print.PauseEvery = 2;
        doc.Items.Add(new BarcodeItem { Id = "qr", Name = "Link", Symbology = Symbology.QrCode, Content = "https://example.org", X = 30, Y = 2, ModuleWidthDots = 3 });
        var (text, _, warnings) = Write(doc, "brother-td-zpl", 4);
        Assert.Contains(",N\n", text, StringComparison.Ordinal);
        Assert.Contains(warnings, w => w.Path == "setup.print.pauseEvery"
            && w.Message == F(EmulationStrings.Emulation_Warning_RestrictionSetting, "setup.print.pauseEvery", "^PQ", EmulationStrings.Emulation_Restriction_Pause));
        Assert.Contains(warnings, w => w.Path == "qr"
            && w.Message == F(EmulationStrings.Emulation_Warning_RestrictionItem, "Link", "^BQ", EmulationStrings.Emulation_Restriction_QrMask));
        Assert.Equal(2, warnings.Count);
    }

    // ================= Grafik und Kompression =================

    [Theory]
    [InlineData("cab-zpl")]
    [InlineData("brother-td-zpl")]
    [InlineData("honeywell-zsim")]
    public void Kompression_wird_abgeschaltet_mit_Warnung(string id)
    {
        var doc = Label();
        doc.Items.Add(Graphic());
        var uncompressed = Write(doc, null);
        doc.Setup.Print.GraphicCompression = GraphicCompression.Z64;
        var (text, bytes, warnings) = Write(doc, id);
        Assert.DoesNotContain(":Z64:", text, StringComparison.Ordinal);
        Assert.Equal(uncompressed.Bytes, bytes);
        var warning = Assert.Single(warnings, w => w.Path == EmulationCommandCheck.CompressionPath);
        Assert.Equal(F(EmulationStrings.Emulation_Warning_Compression, "Z64"), warning.Message);
        Assert.Equal(GraphicCompression.Z64, doc.Setup.Print.GraphicCompression);
    }

    [Theory]
    [InlineData("cab-zpl")]
    [InlineData("honeywell-zsim")]
    public void Kompression_ohne_Grafik_im_Auftrag_ohne_Warnung(string id)
    {
        var doc = Label();
        doc.Setup.Print.GraphicCompression = GraphicCompression.Z64;
        var (text, _, warnings) = Write(doc, id);
        Assert.DoesNotContain("^GF", text, StringComparison.Ordinal);
        Assert.DoesNotContain(warnings, w => w.Path == EmulationCommandCheck.CompressionPath);
        // Mit Grafik genau eine Warnung, auch bei vielen Etiketten
        doc.Items.Add(Graphic());
        doc.Variables.Add(new CounterVariable { Name = "N" });
        doc.Items.Add(new TextItem { Id = "nr", X = 2, Y = 20, Content = "{N}", FontHeightMm = 3 });
        var many = Write(doc, id, 5);
        Assert.Equal(5, Count(many.Text, "^GFA"));
        Assert.Single(many.Warnings, w => w.Path == EmulationCommandCheck.CompressionPath);
    }

    [Theory]
    [InlineData("cab-zpl")]
    [InlineData("brother-td-zpl")]
    [InlineData("honeywell-zsim")]
    public void Kompression_ohne_Warnung_fuer_Grafik_in_eigenen_Befehlen(string id)
    {
        // Z64, kein Grafikobjekt, ^GF nur in den eigenen Befehlen vor bzw. nach dem Etikett: Plakette komprimiert nichts
        var doc = Label();
        doc.Setup.Print.GraphicCompression = GraphicCompression.Z64;
        doc.Setup.ZplBefore = new CustomCode { Code = "^FO0,0^GFA,2,2,1,FF00^FS" };
        doc.Setup.ZplAfter = new CustomCode { Code = "^FO0,0^GFA,2,2,1,00FF^FS" };
        var (text, _, warnings) = Write(doc, id);
        Assert.Equal(2, Count(text, "^GFA"));
        Assert.DoesNotContain(warnings, w => w.Path == EmulationCommandCheck.CompressionPath);
        // Mit einem Grafikobjekt dazu genau eine Warnung
        doc.Items.Add(Graphic());
        var (withGraphic, _, graphicWarnings) = Write(doc, id);
        Assert.Equal(3, Count(withGraphic, "^GFA"));
        Assert.Single(graphicWarnings, w => w.Path == EmulationCommandCheck.CompressionPath);
    }

    [Theory]
    [InlineData("brother-td-zpl", false)]
    [InlineData("brother-td-zpl", true)]
    [InlineData("cab-zpl", false)]
    [InlineData("cab-zpl", true)]
    public void Kompression_im_gespeicherten_Format_meldet_die_Grafik_des_Objekts(string id, bool storeGraphics)
    {
        // Store (^DF): die Felder liegen im gespeicherten Format – auch dort gehören sie ihrem Objekt. Mit „Grafiken ablegen“
        // wird die unkomprimierte Grafik eine eigene Datei (~DG) vor dem Format, im Feld steht nur ihr Abruf (^XG); ohne
        // Profil bliebe sie komprimiert im Feld – auch das meldet die Warnung zur Kompression.
        var doc = Label();
        doc.Items.Add(Graphic());
        doc.Items.Add(new BarcodeItem { Id = "pl", Name = "Lager", Symbology = Symbology.Plessey, Content = "12AB", X = 2, Y = 16, HeightMm = 5 });
        doc.Setup.Print.GraphicCompression = GraphicCompression.Z64;
        if (storeGraphics) doc.Setup.Print.Recall = new RecallSettings { StoreGraphics = true };
        var (plain, _) = Store(doc, null);
        Assert.Contains(":Z64:", plain, StringComparison.Ordinal);
        var (text, warnings) = Store(doc, id);
        Assert.Contains("^DF", text, StringComparison.Ordinal);
        Assert.DoesNotContain(":Z64:", text, StringComparison.Ordinal);
        Assert.Equal(storeGraphics ? 0 : 1, Count(text, "^GFA"));
        Assert.Equal(storeGraphics ? 1 : 0, Count(text, "~DG"));
        Assert.Equal(storeGraphics ? 1 : 0, Count(text, "^XG"));
        var warning = Assert.Single(warnings, w => w.Path == EmulationCommandCheck.CompressionPath);
        Assert.Equal(F(EmulationStrings.Emulation_Warning_Compression, "Z64"), warning.Message);
        if (id == "brother-td-zpl")
            Assert.Contains(warnings, w => w.Path == "pl" && w.Message == F(EmulationStrings.Emulation_Warning_CommandItem, "^BP", "Lager"));
    }

    [Theory]
    [InlineData("brother-td-zpl")]
    [InlineData("cab-zpl")]
    public void Kompression_ohne_Warnung_fuer_Bilder_im_Drucker(string id)
    {
        // Ein Bild mit „im Drucker speichern“ schreibt selbst ~DG/^XG und war nie komprimiert: kein Grafikobjekt, keine Warnung
        var doc = Label();
        doc.Items.Add(new ImageItem
        {
            Id = "logo", Name = "Logo", X = 20, Y = 2, WidthMm = 10, HeightMm = 10, DitherMode = DitherMode.Threshold, StoreInPrinter = PrinterStorage.Ram,
            ImageBase64 = Convert.ToBase64String(Plakette.Tests.Rendering.Images.ImageFixtures.Png()),
        });
        doc.Setup.Print.GraphicCompression = GraphicCompression.Z64;
        doc.Setup.Print.Recall = new RecallSettings { StoreGraphics = true };
        var (text, warnings) = Store(doc, id);
        Assert.Contains("~DG", text, StringComparison.Ordinal);
        Assert.Contains("^XG", text, StringComparison.Ordinal);
        Assert.DoesNotContain(warnings, w => w.Path == EmulationCommandCheck.CompressionPath);
        Assert.DoesNotContain(Write(doc, id).Warnings, w => w.Path == EmulationCommandCheck.CompressionPath);
    }

    /// <summary>Schreibt einen Store-Auftrag (Format „A“ im RAM) wie der gemeinsame Druckweg mit dem Profil <paramref name="profileId"/> (null = ohne).</summary>
    private static (string Text, List<PrintWarning> Warnings) Store(LabelDocument doc, string? profileId)
    {
        var job = new Plakette.Core.Printing.PrintJob(doc, 1, 1, new Dictionary<string, string>(), new Dictionary<string, long>())
        {
            Settings = new Plakette.Core.Printing.Jobs.JobSettings { Store = Plakette.Core.Printing.Jobs.StoreMode.Store, Storage = PrinterStorage.Ram, FormatName = "A" },
        };
        var profile = profileId is null ? null : Profile(profileId);
        var printer = profile is null ? null
            : new Plakette.Core.Printing.PrinterDefinition("p", "P", Plakette.Core.Printing.PrinterKind.File, "x") { Language = profile.Language, ProfileId = profile.Id };
        var warnings = new List<PrintWarning>();
        var bytes = Plakette.Core.Printing.Languages.PrinterLanguages.WriteJobBytes(job, LabelDataEngine.ForJob(job, Clock),
            Plakette.Core.Printing.Languages.PrinterLanguages.Resolve(doc, printer), long.MaxValue, CancellationToken.None, null, profile,
            profile is null ? null : warnings);
        return (Encoding.UTF8.GetString(bytes), warnings);
    }

    // ================= Profile ohne Befehlsliste =================

    [Fact]
    public void Profil_ohne_Befehlsliste_warnt_pauschal_und_meldet_RFID_am_Objekt()
    {
        var doc = Label();
        var (_, _, plain) = Write(doc, "honeywell-zsim");
        Assert.Equal([ProfileWarnings.UncheckedCode], plain.Select(w => w.Code));
        doc.Items.Add(new RfidTagItem { Id = "tag", Name = "Tag", Fields = [new RfidDataField { Data = "3000" }] });
        var (text, _, warnings) = Write(doc, "honeywell-zsim");
        Assert.Contains("^RF", text, StringComparison.Ordinal);
        Assert.Contains(warnings, w => w.Code == ProfileWarnings.UncheckedCode);
        Assert.Contains(warnings, w => w.Path == "tag" && w.Message == F(EmulationStrings.Emulation_Warning_CommandItem, "^RF", "Tag"));
        // cab nennt ^RF in seiner Liste
        Assert.DoesNotContain(Write(doc, "cab-zpl").Warnings, w => w.Path == "tag" && w.Message.Contains("^RF", StringComparison.Ordinal));
    }

    [Fact]
    public void Jede_Warnung_einmal_auch_bei_vielen_Etiketten()
    {
        var doc = Label();
        doc.Variables.Add(new CounterVariable { Name = "N" });
        doc.Items.Add(new TextItem { Id = "nr", X = 2, Y = 12, Content = "{N}", FontHeightMm = 3 });
        doc.Items.Add(new BarcodeItem { Id = "pl", Name = "Lager", Symbology = Symbology.Plessey, Content = "12AB", X = 2, Y = 16, HeightMm = 5 });
        doc.Setup.SpeedIps = 3;
        var (text, _, warnings) = Write(doc, "brother-td-zpl", 20);
        Assert.Equal(20, Count(text, "^BP"));
        Assert.Equal(2, warnings.Count);
        Assert.Equal(warnings.Count, warnings.Distinct().Count());
    }

    // ================= Eigene Befehle =================

    [Fact]
    public void Eigene_Befehle_vor_dem_Etikett_werden_der_Einstellung_zugeordnet()
    {
        var doc = Label();
        doc.Setup.ZplBefore = new CustomCode { Code = "^PR6\n^JUS" };
        var (_, _, warnings) = Write(doc, "brother-td-zpl");
        // ^PR steht nicht in der Liste; ^JU schon
        var custom = Assert.Single(warnings);
        Assert.Equal(("setup.zplBefore", F(EmulationStrings.Emulation_Warning_CommandSetting, "^PR", "setup.zplBefore")), (custom.Path, custom.Message));
    }

    // ================= cab (Einschränkungen) =================

    [Fact]
    public void Cab_Druckmodus_Planet_und_Codabar()
    {
        var doc = Label();
        doc.Setup.PrintMode = PrintMode.Kiosk;
        doc.Items.Add(new BarcodeItem { Id = "pn", Name = "Post", Symbology = Symbology.Planet, Content = "12345678901", X = 2, Y = 10, HeightMm = 5, PrintMode = PrintElementMode.AlwaysElement });
        doc.Items.Add(new BarcodeItem { Id = "cb", Name = "Codabar", Symbology = Symbology.Codabar, Content = "A1234B", X = 2, Y = 17, HeightMm = 5 });
        var (text, _, warnings) = Write(doc, "cab-zpl");
        Assert.Contains("^MMK", text, StringComparison.Ordinal);
        Assert.Contains(warnings, w => w.Path == "setup.printMode"
            && w.Message == F(EmulationStrings.Emulation_Warning_RestrictionSetting, "setup.printMode", "^MM",
                F(EmulationStrings.Emulation_Restriction_PrintMode, "^MMK", "^MMT")));
        Assert.Contains(warnings, w => w.Path == "pn"
            && w.Message == F(EmulationStrings.Emulation_Warning_RestrictionItem, "Post", "^BZ", EmulationStrings.Emulation_Restriction_Planet));
        Assert.Contains(warnings, w => w.Path == "cb" && w.Message == F(EmulationStrings.Emulation_Warning_CommandItem, "^BK", "Codabar"));
        Assert.Equal(3, warnings.Count);
        // Brother kennt ^BK und ^MM ohne diese Einschränkungen, druckt aber PLANET nicht (nur POSTNET und Intelligent Mail)
        var brother = Write(doc, "brother-td-zpl").Warnings;
        Assert.DoesNotContain(brother, w => w.Path is "cb" or "setup.printMode");
        Assert.Contains(brother, w => w.Path == "pn"
            && w.Message == F(EmulationStrings.Emulation_Warning_RestrictionItem, "Post", "^BZ", EmulationStrings.Emulation_Restriction_PostalBrother));
    }

    // ================= Brother (Postbarcodes) =================

    [Fact]
    public void Brother_meldet_PLANET_aber_nicht_POSTNET()
    {
        var doc = Label();
        doc.Items.Add(new BarcodeItem { Id = "pn", Name = "Post", Symbology = Symbology.Planet, Content = "12345678901", X = 2, Y = 10, HeightMm = 5, PrintMode = PrintElementMode.AlwaysElement });
        var (text, _, warnings) = Write(doc, "brother-td-zpl");
        Assert.Contains("^BZ", text, StringComparison.Ordinal);
        var planet = Assert.Single(warnings);
        Assert.Equal((ProfileWarnings.OmittedCode, "pn", F(EmulationStrings.Emulation_Warning_RestrictionItem, "Post", "^BZ", EmulationStrings.Emulation_Restriction_PostalBrother)),
            (planet.Code, planet.Path, planet.Message));
        // POSTNET (Untertyp 0) und Intelligent Mail (Untertyp 3) kennt Brother
        ((BarcodeItem)doc.Items[^1]).Symbology = Symbology.Postnet;
        var postnet = Write(doc, "brother-td-zpl");
        Assert.Contains("^BZ", postnet.Text, StringComparison.Ordinal);
        Assert.Empty(postnet.Warnings);
        Assert.Empty(EmulationCommandCheck.Check(Label(), "^XA^FO1,1^BZN,40,N,N,3^FD0123456709498765432101234567891^FS^XZ"u8.ToArray(), Profile("brother-td-zpl"), null));
    }

    // ================= Vorbereitung =================

    [Fact]
    public void Vorbereitung_teilt_Objekte_und_Daten_mit_dem_Original()
    {
        var doc = Label();
        doc.Setup.SpeedIps = 4;
        doc.Setup.Print.GraphicCompression = GraphicCompression.Acs;
        var prepared = EmulationCommandCheck.Prepare(doc, Profile("brother-td-zpl"), graphics: true, out var compression);
        Assert.NotSame(doc, prepared);
        Assert.Null(prepared.Setup.SpeedIps);
        Assert.Equal(GraphicCompression.None, prepared.Setup.Print.GraphicCompression);
        Assert.Same(doc.PrimaryLabel.Pages, prepared.PrimaryLabel.Pages);
        Assert.Same(doc.Variables, prepared.Variables);
        Assert.Equal(doc.Setup.WidthMm, prepared.Setup.WidthMm);
        Assert.Equal(4, doc.Setup.SpeedIps);
        // Die Warnung zur Kompression gibt Prepare nur zurück: Sie gilt erst, wenn der Auftrag eine Grafik enthält
        Assert.Equal(EmulationCommandCheck.CompressionPath, compression?.Path);
        // Grafikmodus: keine Kompression zu entfernen, keine Warnung
        Assert.Null(EmulationCommandCheck.Prepare(doc, Profile("brother-td-zpl"), graphics: false, out var none).Setup.SpeedIps);
        Assert.Null(none);
        // Nichts zu tun: dasselbe Dokument
        Assert.Same(doc, EmulationCommandCheck.Prepare(doc, Profile("zpl-4in"), graphics: true, out _));
        doc.Setup.SpeedIps = null;
        doc.Setup.Print.GraphicCompression = GraphicCompression.None;
        Assert.Same(doc, EmulationCommandCheck.Prepare(doc, Profile("brother-td-zpl"), graphics: true, out _));
    }

    [Fact]
    public void Grosser_Auftrag_kostet_kaum_Speicher_zusaetzlich()
    {
        // 2.000 Etiketten mit Grafik (je 3.000 Hexzeichen), Zähler, Barcode und Text: rund 7 MB ZPL. Die Prüfung liest
        // Parameter nur bei Bedarf und darf deshalb weit weniger Speicher anlegen, als der Auftrag groß ist.
        var block = new StringBuilder();
        string hex = new('F', 3000);
        var job = new StringBuilder("^XA\n^CI28\n^PW400\n^LL200\n^XZ\n");
        for (int n = 0; n < 2000; n++)
        {
            block.Clear();
            block.Append("^XA\n^PW400\n^LL200\n^MNY\n^PON\n^FO10,10^GFA,1500,1500,30,").Append(hex).Append("^FS\n");
            block.Append(CultureInfo.InvariantCulture, $"^FO10,80^A0N,30,30^FD{n:000000}^FS\n^FO10,120^BY2^BCN,50,Y,N,N^FD>;{n:000000}^FS\n");
            block.Append("^FO10,180^A0N,20,20^FDPlakette Beispieltext mit etwas Länge^FS\n^PQ1,0,1,Y\n^XZ\n");
            job.Append(block);
        }
        var bytes = Encoding.UTF8.GetBytes(job.ToString());
        var profile = Profile("cab-zpl");
        var label = Label();
        Assert.Empty(EmulationCommandCheck.Check(label, bytes, profile, null));
        long before = GC.GetAllocatedBytesForCurrentThread();
        var warnings = EmulationCommandCheck.Check(label, bytes, profile, null);
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Empty(warnings);
        Assert.True(allocated < bytes.Length / 3, $"{allocated:N0} Bytes angelegt für {bytes.Length:N0} Bytes Auftrag");
        // Die Parameter sind trotzdem lesbar, wo eine Einschränkung sie braucht
        Assert.Equal("A,1500,1500,30," + hex, EmulationCommandCheck.Commands(bytes).First(c => c.Name == "^GF").Parameters);
    }

    [Fact]
    public void Bytes_ohne_Fund_ergeben_keine_Warnung()
    {
        var bytes = Encoding.UTF8.GetBytes("^XA\n^CI28\n^PW400\n^LL200\n^FO10,10^GB100,2,2^FS\n^PQ1,0,1,Y\n^XZ\n");
        foreach (var id in new[] { "cab-zpl", "brother-td-zpl" })
            Assert.Empty(EmulationCommandCheck.Check(Label(), bytes, Profile(id), null));
        // Unbekannter Befehl ohne Objekt und ohne Einstellung: der Auftrag
        var unknown = Assert.Single(EmulationCommandCheck.Check(Label(), "^XA^ZZ1^XZ"u8.ToArray(), Profile("brother-td-zpl"), null));
        Assert.Equal((null, F(EmulationStrings.Emulation_Warning_CommandJob, "^ZZ")), (unknown.Path, unknown.Message));
    }
}
