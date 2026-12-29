// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Settings;
using Plakette.Core.Zpl;
using Plakette.Services.Options;
using Plakette.UI.Designer;
using Plakette.UI.Options;

namespace Plakette.Tests.Options;

/// <summary>B18 in der App ohne Oberfläche: Beispiele, Startangaben, Vorgaben neuer Objekte, Einzelinstanz, Hilfe.</summary>
public sealed class AppOptionsTests
{
    private static readonly IClock Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.FromHours(1)));

    // ================= Beispiele =================

    public static TheoryData<string> SampleIds()
    {
        var data = new TheoryData<string>();
        foreach (var sample in Samples.All) data.Add(sample.Id);
        return data;
    }

    [Theory]
    [MemberData(nameof(SampleIds))]
    public void Jedes_Beispiel_laedt_ohne_Fehler_und_wird_gedruckt(string id)
    {
        var sample = Samples.Find(id)!;
        var document = Samples.Load(sample);

        Assert.Equal(LabelFile.Serialize(LabelValidator.Normalize(LabelFile.Deserialize(Samples.ReadText(sample.FileName)))), LabelFile.Serialize(document));
        var analysis = DesignerAnalysis.Create(document, Clock);
        Assert.All(analysis.Items, i => Assert.True(i.Error is null, $"{id}/{i.Item.Name}: {i.Error}"));
        var engine = new LabelDataEngine(document, new Dictionary<string, string>(), new Dictionary<string, long>(), Clock);
        Assert.Empty(engine.Validate());
        var zpl = ZplWriter.WriteJob(new PrintJob(document, 2, 1, new Dictionary<string, string>(), new Dictionary<string, long>()), Clock);
        Assert.StartsWith("^XA", zpl.TrimStart(), StringComparison.Ordinal);
        Assert.NotEqual(sample.Id, sample.DisplayName);
        Assert.NotEmpty(sample.Description);
    }

    [Fact]
    public void Beispieldaten_und_Dateien_im_Ausgabeordner()
    {
        Assert.StartsWith("Article;Name;Price;EAN", Samples.ReadText(Samples.DataFile), StringComparison.Ordinal);
        foreach (var sample in Samples.All)
            Assert.True(File.Exists(Path.Combine(AppContext.BaseDirectory, "Samples", sample.FileName)), sample.FileName);
        Assert.Equal(Path.Combine(AppContext.BaseDirectory, "Samples"), Samples.Folder());
        Assert.Null(Samples.Find("gibt-es-nicht"));
        Assert.Same(Samples.All[0], Samples.Find(Samples.All[0].FileName.ToUpperInvariant()));
    }

    // ================= Startangaben =================

    [Fact]
    public void Startangaben_der_Oberflaeche_deutsch_und_englisch()
    {
        var file = Path.Combine(Path.GetTempPath(), "x.plakette");

        var a = StartOptions.Parse(["--neu", "--seite", "einstellungen", "--sprache=fr"]);
        var b = StartOptions.Parse([file, "--page=print", "--new-window", "--settings", "test.json"]);
        var c = StartOptions.Parse(["--sample", "product-label-57x32"]);

        Assert.Equal(AppMode.Normal, a.Mode);
        Assert.True(a.NewLabel);
        Assert.Equal("einstellungen", a.Page);
        Assert.Equal("fr", a.Language);
        Assert.Equal(file, b.FilePath);
        Assert.Equal("drucken", b.Page);
        Assert.True(b.NewWindow);
        Assert.Equal(Path.GetFullPath("test.json"), b.SettingsPath);
        Assert.Equal("product-label-57x32", c.Sample);
    }

    [Theory]
    [InlineData("--seite", "gibtsnicht")]
    [InlineData("--sprache", "xx")]
    [InlineData("--beispiel", "unbekannt")]
    [InlineData("--neu", "datei.plakette")]
    [InlineData("--neu", "--unbekannt")]
    [InlineData("--neu=1")]
    [InlineData("--seite")]
    [InlineData("drucken", "--neu")]
    public void Falsche_Startangaben_gehen_an_die_Befehlszeile(params string[] args) =>
        Assert.Equal(AppMode.CommandLine, StartOptions.Parse(args).Mode);

    [Fact]
    public void Ohne_Startangaben_bleibt_alles_wie_in_0_1()
    {
        Assert.Equal(AppMode.Normal, StartOptions.Parse([]).Mode);
        Assert.Equal(AppMode.Demo, StartOptions.Parse(["--demo"]).Mode);
        Assert.Equal(AppMode.CommandLine, StartOptions.Parse(["drucken", "x.plakette"]).Mode);
        Assert.Null(StartOptions.Parse([]).Page);
    }

    // ================= Vorgaben neuer Objekte und Etiketten =================

    [Fact]
    public void Neue_Objekte_bekommen_die_Vorgaben_der_Einstellungen()
    {
        var settings = new PlaketteSettings
        {
            NewTextFont = TextFont.Graphic, NewTextHeightMm = 7, NewTextBold = true, NewTextFontFamily = "DejaVu Sans",
            NewLineThicknessMm = 1.5, NewLineStyle = LineStyle.Dashed,
            NewRectangleThicknessMm = 2, NewRectangleRounding = 3, NewRectangleFillStyle = FillStyle.Solid, NewRectangleFillColor = "#FF0000",
            NewEllipseThicknessMm = 0.8, NewEllipseLineColor = "#00FF00",
        };

        var text = (TextItem)NewObjectDefaults.Apply(new TextItem(), settings);
        var line = (LineItem)NewObjectDefaults.Apply(new LineItem(), settings);
        var rectangle = (RectangleItem)NewObjectDefaults.Apply(new RectangleItem(), settings);
        var ellipse = (EllipseItem)NewObjectDefaults.Apply(new EllipseItem(), settings);

        Assert.Equal((TextFont.Graphic, 7.0, true, "DejaVu Sans"), (text.Font, text.FontHeightMm, text.Bold, text.FontFamily));
        Assert.Equal((1.5, LineStyle.Dashed, (string?)null), (line.ThicknessMm, line.Style, line.Color));
        Assert.Equal((2.0, 3, FillStyle.Solid, "#FF0000"), (rectangle.ThicknessMm, rectangle.Rounding, rectangle.FillStyle, rectangle.FillColor));
        Assert.Equal((0.8, "#00FF00"), (ellipse.ThicknessMm, ellipse.Color));
    }

    [Fact]
    public void Mit_Standardwerten_entsteht_dasselbe_Objekt_wie_in_0_1()
    {
        foreach (var kind in new[] { ItemKind.Text, ItemKind.Line, ItemKind.Rectangle, ItemKind.Ellipse, ItemKind.Barcode })
        {
            var plain = DesignerSession.Create(kind);
            var applied = NewObjectDefaults.Apply(DesignerSession.Create(kind), new PlaketteSettings());
            applied.Id = plain.Id;
            Assert.Equal(System.Text.Json.JsonSerializer.Serialize(plain, LabelFile.JsonOptions), System.Text.Json.JsonSerializer.Serialize(applied, LabelFile.JsonOptions));
        }
    }

    [Fact]
    public void Zuletzt_benutzter_Stil_wird_gemerkt_und_laesst_sich_abschalten()
    {
        var rectangle = new RectangleItem { ThicknessMm = 3, FillStyle = FillStyle.Gray25, Rounding = 2, Color = "#123456" };

        var remembered = NewObjectDefaults.Remember(new PlaketteSettings(), rectangle);
        var off = NewObjectDefaults.Remember(new PlaketteSettings { RememberLastStyle = false }, rectangle);

        Assert.Equal((3.0, FillStyle.Gray25, 2, "#123456"), (remembered.NewRectangleThicknessMm, remembered.NewRectangleFillStyle, remembered.NewRectangleRounding, remembered.NewRectangleLineColor));
        Assert.Equal(0.5, off.NewRectangleThicknessMm);
        Assert.NotEqual(DesignerOptions.StyleOf(rectangle), DesignerOptions.StyleOf(new RectangleItem()));
        Assert.Equal(DesignerOptions.StyleOf(new RectangleItem { X = 9 }), DesignerOptions.StyleOf(new RectangleItem()));
    }

    [Fact]
    public void Neue_Etiketten_mit_Groesse_Drucker_und_Quelle_der_Druckereinstellungen()
    {
        var settings = SettingsStore.Normalize(new PlaketteSettings
        {
            NewLabelWidthMm = 57, NewLabelHeightMm = 32, NewLabelDpi = 300,
            Printers = [new PrinterDefinition("p1", "Lager", PrinterKind.Network, "10.0.0.5")],
            NewLabelPrinterId = "p1",
            PrinterSettingsSource = PrinterSettingsSource.Printer,
        });

        var setup = NewObjectDefaults.Setup(settings, null);
        var given = NewObjectDefaults.Setup(new PlaketteSettings(), new LabelSetup { WidthMm = 20 });

        Assert.Equal((57.0, 32.0, 300), (setup.WidthMm, setup.HeightMm, setup.Dpi));
        Assert.Equal(("p1", "Lager", true), (setup.Printer!.PrinterId, setup.Printer.PrinterName, setup.Printer.IgnoreStoredSettings));
        Assert.Equal(20, given.WidthMm);
        Assert.Null(given.Printer); // ohne Einstellung bleibt die Einrichtung wie in 0.1
    }

    [Fact]
    public void Namenspraefix_neuer_Variablen()
    {
        Assert.Equal("Var", NewObjectDefaults.VariableBaseName(new PlaketteSettings { VariablePrefix = "Var" }, "Eingabe"));
        Assert.Equal("Eingabe", NewObjectDefaults.VariableBaseName(new PlaketteSettings(), "Eingabe"));
    }

    // ================= Einzelinstanz =================

    [Fact]
    public async Task Zweiter_Start_uebergibt_seine_Datei_an_das_laufende_Plakette()
    {
        var name = SingleInstance.PipeName(Path.Combine(Path.GetTempPath(), "plakette-test-" + Guid.NewGuid().ToString("N")));
        var received = new TaskCompletionSource<InstanceMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.False(SingleInstance.TrySend(name, new InstanceMessage("niemand")));

        using (SingleInstance.Listen(name, m => received.TrySetResult(m)))
        {
            await Task.Delay(100);
            Assert.True(SpinWaitSend(name, new InstanceMessage("C:\\a.plakette")));
            var message = await received.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal("C:\\a.plakette", message.File);
        }
    }

    private static bool SpinWaitSend(string name, InstanceMessage message)
    {
        for (int i = 0; i < 20; i++)
        {
            if (SingleInstance.TrySend(name, message)) return true;
            Thread.Sleep(100);
        }
        return false;
    }

    [Fact]
    public void Name_der_Pipe_je_Einstellungsordner_verschieden()
    {
        Assert.NotEqual(SingleInstance.PipeName("/a"), SingleInstance.PipeName("/b"));
        Assert.Equal(SingleInstance.PipeName("/A"), SingleInstance.PipeName("/a"));
    }

    // ================= Hilfe =================

    [Fact]
    public void Jedes_Hilfethema_hat_Titel_und_Text_und_jede_Seite_ein_Thema()
    {
        foreach (var topic in Help.Topics)
        {
            Assert.NotEqual(topic.Id, topic.Title);
            Assert.True(topic.Body.Length > 200, topic.Id);
        }
        foreach (var slug in UI.MainWindow.PageSlugs) Assert.Contains(Help.Topics, t => t.Id == Help.TopicForPage(slug));
        // In den Sprachdateien verdoppelt, angezeigt einfach
        Assert.Contains("{Name}", Help.Find("data").Body, StringComparison.Ordinal);
        Assert.Contains("{{ und }}", Help.Find("data").Body, StringComparison.Ordinal);
        Assert.Equal("start", Help.Find("gibt-es-nicht").Id);
        Assert.Contains(Help.Search("ADMX"), t => t.Id == "admin");
        Assert.Equal(Help.Topics.Count, Help.Search(" ").Count);
    }

    [Fact]
    public void Hilfe_zur_Setzerei_nennt_die_Webseite_und_fehlt_wenn_die_Verbindung_abgeschaltet_ist()
    {
        Assert.Contains("https://ict-baden.de/produkte/setzerei/", Help.Find("server").Body, StringComparison.Ordinal);
        Assert.Same(Help.Topics, Help.TopicsFor(new PlaketteSettings()));
        var off = Help.TopicsFor(new PlaketteSettings { ServerDisabled = true });
        Assert.Equal(Help.Topics.Count - 1, off.Count);
        Assert.Equal("start", Help.Find("server", off).Id);
        Assert.DoesNotContain(Help.Search("ict-baden.de/produkte/setzerei", off), t => t.Id == "server");
    }

    [Theory]
    [InlineData("de-AT", "https://ict-baden.de/produkte/setzerei/")]
    [InlineData("en", "https://ict-baden.de/en/products/setzerei/")]
    [InlineData("zh-Hans", "https://ict-baden.de/en/products/setzerei/")]
    public void Webseite_der_Setzerei_folgt_der_Sprache(string language, string url)
    {
        var before = System.Globalization.CultureInfo.CurrentUICulture;
        try
        {
            System.Globalization.CultureInfo.CurrentUICulture = System.Globalization.CultureInfo.GetCultureInfo(language);
            Assert.Equal(url, AppInfo.SetzereiUrl);
        }
        finally { System.Globalization.CultureInfo.CurrentUICulture = before; }
    }

    [Fact]
    public void Links_der_Hilfe_lassen_sich_austauschen_und_Schulung_fehlt_ohne_Adresse()
    {
        var own = new PlaketteSettings { Links = new Dictionary<string, string> { ["Support"] = "https://intranet.example/plakette" } };

        Assert.Equal("https://intranet.example/plakette", Help.Link(own, "Support")!.AbsoluteUri);
        Assert.StartsWith(AppInfo.RepositoryUrl, Help.Link(new PlaketteSettings(), "Support")!.AbsoluteUri, StringComparison.Ordinal);
        Assert.Null(Help.Link(new PlaketteSettings(), "Training"));
        Assert.Equal("https://training.example/", Help.Link(new PlaketteSettings { Links = new Dictionary<string, string> { ["Training"] = "https://training.example/" } }, "Training")!.AbsoluteUri);
    }

    [Fact]
    public void Eigener_Proxy_mit_Anmeldung_sonst_der_des_Systems()
    {
        Assert.Null(UpdateNotice.Proxy(new PlaketteSettings(), null));
        using var password = new Core.Extensibility.SecretValue("geheim");

        var proxy = UpdateNotice.Proxy(SettingsStore.Normalize(new PlaketteSettings { ProxyAddress = "http://proxy.example:8080/pfad", ProxyUser = "u" }), password);

        var web = Assert.IsType<System.Net.WebProxy>(proxy);
        Assert.Equal("http://proxy.example:8080/", web.Address!.AbsoluteUri);
        var credential = web.Credentials!.GetCredential(new Uri("https://example.org"), "Basic")!;
        Assert.Equal(("u", "geheim"), (credential.UserName, credential.Password));
        Assert.Equal("", SettingsStore.Normalize(new PlaketteSettings { ProxyAddress = "ftp://x" }).ProxyAddress);
        Assert.Equal("", SettingsStore.Normalize(new PlaketteSettings { ProxyAddress = "http://user:pw@proxy" }).ProxyAddress);
    }
}
