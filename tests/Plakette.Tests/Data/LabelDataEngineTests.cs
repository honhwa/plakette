// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.Data;

/// <summary>Werte je Etikett (Spezifikation §4.4): Eingaben, Zähler, Datum/Uhrzeit, Prüfung.</summary>
public sealed class LabelDataEngineTests
{
    /// <summary>Freitag, 27.11.2026, 14:30:15 in Mitteleuropa (Winterzeit).</summary>
    private static readonly DateTimeOffset Now = new(2026, 11, 27, 14, 30, 15, TimeSpan.FromHours(1));

    private static readonly IReadOnlyDictionary<string, string> NoInput = new Dictionary<string, string>();
    private static readonly IReadOnlyDictionary<string, long> NoStarts = new Dictionary<string, long>();

    /// <summary>Eine Uhr, die bei jedem Lesen eine Sekunde weiterläuft und mitzählt.</summary>
    private sealed class CountingClock(DateTimeOffset start) : IClock
    {
        private DateTimeOffset _next = start;

        public int Reads { get; private set; }

        public DateTimeOffset Now
        {
            get
            {
                Reads++;
                var now = _next;
                _next = _next.AddSeconds(1);
                return now;
            }
        }
    }

    private static LabelDocument Doc(params Variable[] variables) => new() { Variables = [.. variables] };

    private static LabelDocument WithText(LabelDocument doc, string content, string name = "Text 1", string id = "a1b2c3d4")
    {
        doc.Items.Add(new TextItem { Id = id, Name = name, Content = content });
        return doc;
    }

    private static LabelDataEngine Engine(LabelDocument doc, IReadOnlyDictionary<string, string>? input = null,
        IReadOnlyDictionary<string, long>? starts = null, IClock? clock = null) =>
        new(doc, input ?? NoInput, starts ?? NoStarts, clock ?? new FixedClock(Now));

    private static string Value(LabelDataEngine engine, string name, int index = 0) => engine.Resolve(index).Values[name];

    private static string[] Messages(IEnumerable<DataError> errors) => errors.Select(e => e.Message).ToArray();

    private static void WithCulture(string name, Action action) => WithCulture(CultureInfo.GetCultureInfo(name), action);

    private static void WithCulture(CultureInfo culture, Action action)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = culture;
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    private static void WithUICulture(string name, Action action)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    /// <summary>
    /// Eine Kultur mit auffälligem Minuszeichen und Tausendertrenner: Wer fälschlich die aktuelle Kultur verwendet,
    /// fällt damit sicher auf (unabhängig von den Kulturdaten des Systems).
    /// </summary>
    private static CultureInfo OddNumberCulture()
    {
        var culture = (CultureInfo)CultureInfo.GetCultureInfo("de-DE").Clone();
        culture.NumberFormat.NegativeSign = "−";
        culture.NumberFormat.NumberGroupSeparator = "'";
        culture.NumberFormat.NumberGroupSizes = [3];
        return culture;
    }

    // ---- Allgemein ----

    [Fact]
    public void Leeres_Etikett_ist_druckbar_und_ohne_Werte()
    {
        var engine = Engine(new LabelDocument());

        Assert.Empty(engine.Validate());
        Assert.Empty(engine.Validate(1000));
        Assert.Empty(engine.Resolve(0).Values);
        Assert.False(engine.DependsOnIndex);
        Assert.Equal(Now, engine.JobTime);
    }

    [Fact]
    public void Argumente_werden_geprueft()
    {
        var doc = new LabelDocument();
        var clock = new FixedClock(Now);
        Assert.Throws<ArgumentNullException>(() => new LabelDataEngine(null!, NoInput, NoStarts, clock));
        Assert.Throws<ArgumentNullException>(() => new LabelDataEngine(doc, null!, NoStarts, clock));
        Assert.Throws<ArgumentNullException>(() => new LabelDataEngine(doc, NoInput, null!, clock));
        Assert.Throws<ArgumentNullException>(() => new LabelDataEngine(doc, NoInput, NoStarts, null!));

        var engine = Engine(doc);
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.Resolve(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => engine.Validate(-1));
    }

    [Fact]
    public void Vollstaendiges_Etikett_ohne_Fehler_wird_gerendert()
    {
        var doc = Doc(
            new PromptVariable { Name = "Artikel", Required = true, Allowed = AllowedCharacters.Digits, MaxLength = 6 },
            new CounterVariable { Name = "Nr", Start = 7, Digits = 3 },
            new DateTimeVariable { Name = "Heute" });
        WithText(doc, "Art. {Artikel} – Nr. {Nr} – {Heute} – {{fest}}");
        doc.Items.Add(new BarcodeItem { Id = "00000002", Content = "{artikel}{NR}" });
        doc.Items.Add(new LineItem { Id = "00000003" });

        var engine = Engine(doc, new Dictionary<string, string> { ["Artikel"] = "4711" });

        Assert.Empty(engine.Validate(3));
        var text = (TextItem)doc.Items[0];
        var barcode = (BarcodeItem)doc.Items[1];
        Assert.Equal("Art. 4711 – Nr. 007 – 27.11.2026 – {fest}", Template.Parse(text.Content).Render(engine.Resolve(0).Values));
        Assert.Equal("4711009", Template.Parse(barcode.Content).Render(engine.Resolve(2).Values));
    }

    [Fact]
    public void Aenderungen_am_Dokument_wirken_nicht_mehr_auf_den_Auftrag()
    {
        var prompt = new PromptVariable { Name = "A", DefaultValue = "alt" };
        var doc = WithText(Doc(prompt), "{A}");
        var engine = Engine(doc);

        prompt.DefaultValue = "neu";
        prompt.Name = "B";
        ((TextItem)doc.Items[0]).Content = "{Unbekannt}";

        Assert.Equal("alt", Value(engine, "A"));
        Assert.Empty(engine.Validate());
    }

    // ---- Eingaben ----

    [Fact]
    public void Eingabe_geht_vor_Standardwert_fehlende_Eingabe_ergibt_Standardwert()
    {
        var doc = Doc(
            new PromptVariable { Name = "Artikel", DefaultValue = "0000" },
            new PromptVariable { Name = "Charge", DefaultValue = "A-1" },
            new PromptVariable { Name = "Ohne" });

        var engine = Engine(doc, new Dictionary<string, string> { ["Artikel"] = "4711", ["Fremd"] = "x" });
        var values = engine.Resolve(0).Values;

        Assert.Equal("4711", values["Artikel"]);
        Assert.Equal("A-1", values["Charge"]);
        Assert.Equal("", values["Ohne"]);
        Assert.False(values.ContainsKey("Fremd")); // Eingaben ohne Variable fallen weg
        Assert.Empty(engine.Validate());
    }

    [Fact]
    public void Leere_Eingabe_ist_eine_Eingabe_null_gilt_als_fehlend()
    {
        var doc = Doc(new PromptVariable { Name = "A", DefaultValue = "Standard" }, new PromptVariable { Name = "B", DefaultValue = "Standard" });

        var engine = Engine(doc, new Dictionary<string, string> { ["A"] = "", ["B"] = null! });

        Assert.Equal("", Value(engine, "A"));
        Assert.Equal("Standard", Value(engine, "B"));
    }

    [Fact]
    public void Eingaben_ohne_Gross_Kleinschreibung_genaue_Schreibweise_geht_vor()
    {
        var doc = Doc(new PromptVariable { Name = "Artikel" });

        Assert.Equal("1", Value(Engine(doc, new Dictionary<string, string> { ["ARTIKEL"] = "1" }), "artikel"));
        var both = new Dictionary<string, string> { ["artikel"] = "klein", ["Artikel"] = "genau" };
        Assert.Equal("genau", Value(Engine(doc, both), "Artikel"));
    }

    [Fact]
    public void Pflichteingabe_leer_ist_ein_Fehler()
    {
        var doc = Doc(new PromptVariable { Name = "Charge", Required = true });

        var error = Assert.Single(Engine(doc).Validate());
        Assert.Equal(new DataError("Charge", null, "„Charge“ braucht eine Eingabe."), error);

        Assert.Single(Engine(doc, new Dictionary<string, string> { ["Charge"] = "" }).Validate());
        Assert.Single(Engine(doc, new Dictionary<string, string> { ["Charge"] = " " }).Validate()); // nur Leerraum ist leer
        Assert.Single(Engine(doc, new Dictionary<string, string> { ["Charge"] = "\t\u00A0\n" }).Validate());
        Assert.Empty(Engine(doc, new Dictionary<string, string> { ["Charge"] = " x " }).Validate());
        Assert.Empty(Engine(doc, new Dictionary<string, string> { ["Charge"] = "A7" }).Validate());

        // Ein Standardwert genügt, wenn nichts eingegeben wird – eine leere Eingabe überschreibt ihn
        var withDefault = Doc(new PromptVariable { Name = "Charge", Required = true, DefaultValue = "A1" });
        Assert.Empty(Engine(withDefault).Validate());
        Assert.Single(Engine(withDefault, new Dictionary<string, string> { ["Charge"] = "" }).Validate());

        // Für die Vorschau liefert Resolve trotzdem einen Wert
        Assert.Equal("", Value(Engine(doc), "Charge"));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("1234", true)]
    [InlineData("12345", false)]
    public void Hoechstlaenge_wird_geprueft(string input, bool ok)
    {
        var doc = Doc(new PromptVariable { Name = "Code", MaxLength = 4 });

        var errors = Engine(doc, new Dictionary<string, string> { ["Code"] = input }).Validate();

        if (ok)
        {
            Assert.Empty(errors);
        }
        else
        {
            var error = Assert.Single(errors);
            Assert.Equal("Code", error.VariableName);
            Assert.Equal("Die Eingabe für „Code“ hat 5 Zeichen, erlaubt sind höchstens 4.", error.Message);
        }
    }

    [Theory]
    [InlineData("\U0001F600", 1, true)]            // ein Emoji (Ersatzzeichenpaar) ist ein Zeichen
    [InlineData("\U00020000", 1, true)]            // CJK-Erweiterung B ebenso
    [InlineData("u\u0308", 1, true)]               // zerlegtes ü zählt nach Normalform C als ein Zeichen
    [InlineData("\U0001F600\U0001F600", 1, false)]
    [InlineData("ab", 1, false)]
    public void Hoechstlaenge_zaehlt_Zeichen_nicht_UTF16_Einheiten(string input, int maxLength, bool ok)
    {
        var doc = Doc(new PromptVariable { Name = "Code", MaxLength = maxLength });

        var errors = Engine(doc, new Dictionary<string, string> { ["Code"] = input }).Validate();

        Assert.Equal(ok ? Array.Empty<string>() : ["Die Eingabe für „Code“ hat 2 Zeichen, erlaubt sind höchstens 1."], Messages(errors));
    }

    [Fact]
    public void Hoechstlaenge_einzelnes_Ersatzzeichen_zaehlt_als_ein_Zeichen()
    {
        // Als Fact, weil xUnit ein einzelnes Ersatzzeichen in InlineData nicht unverändert überträgt
        var doc = Doc(new PromptVariable { Name = "Code", MaxLength = 2 });

        Assert.Empty(Engine(doc, new Dictionary<string, string> { ["Code"] = "a\ud800" }).Validate());
        Assert.Equal(
            ["Die Eingabe für „Code“ hat 3 Zeichen, erlaubt sind höchstens 2."],
            Messages(Engine(doc, new Dictionary<string, string> { ["Code"] = "ab\ud800" }).Validate()));
    }

    [Fact]
    public void Hoechstlaenge_gilt_auch_fuer_den_Standardwert()
    {
        var doc = Doc(new PromptVariable { Name = "Code", MaxLength = 2, DefaultValue = "abc" });
        Assert.Single(Engine(doc).Validate());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(4001)]
    public void Hoechstlaenge_ausserhalb_des_Bereichs_ist_ein_Fehler(int maxLength)
    {
        var doc = Doc(new PromptVariable { Name = "Code", MaxLength = maxLength });

        var error = Assert.Single(Engine(doc).Validate());
        Assert.Equal("„Code“: Die Höchstlänge muss zwischen 1 und 4000 liegen.", error.Message);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("0123456789", true)]
    [InlineData("12a", false)]
    [InlineData("1 2", false)]
    [InlineData("-1", false)]
    [InlineData("1,5", false)]
    [InlineData("١٢", false)]  // arabisch-indische Ziffern sind nicht 0–9
    [InlineData("１２", false)] // Vollbreite Ziffern ebenso
    public void Nur_Ziffern(string input, bool ok)
    {
        var doc = Doc(new PromptVariable { Name = "Menge", Allowed = AllowedCharacters.Digits });

        var errors = Engine(doc, new Dictionary<string, string> { ["Menge"] = input }).Validate();

        Assert.Equal(ok ? Array.Empty<string>() : ["Die Eingabe für „Menge“ darf nur die Ziffern 0–9 enthalten."], Messages(errors));
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("Abc123", true)]
    [InlineData("Müller", true)]
    [InlineData("Ærøskøbing", true)]
    [InlineData("東京2026", true)]
    [InlineData("Müller", true)] // zerlegtes ü (u + kombinierendes Trema)
    [InlineData("A-1", false)]
    [InlineData("a b", false)]
    [InlineData("a_b", false)]
    [InlineData("x.", false)]
    [InlineData("٣", false)]           // nur die Ziffern 0–9
    [InlineData("̈a", false)]     // kombinierendes Zeichen ohne Buchstaben davor
    [InlineData("1̈", false)]     // … oder hinter einer Ziffer
    [InlineData("😀", false)]
    public void Nur_Buchstaben_und_Ziffern(string input, bool ok)
    {
        var doc = Doc(new PromptVariable { Name = "Code", Allowed = AllowedCharacters.Alphanumeric });

        var errors = Engine(doc, new Dictionary<string, string> { ["Code"] = input }).Validate();

        Assert.Equal(ok ? Array.Empty<string>() : ["Die Eingabe für „Code“ darf nur Buchstaben und die Ziffern 0–9 enthalten."], Messages(errors));
    }

    [Fact]
    public void Nur_Buchstaben_und_Ziffern_lehnt_einzelnes_Ersatzzeichen_ab()
    {
        // Als Fact, weil xUnit ein einzelnes Ersatzzeichen in InlineData durch U+FFFD ersetzt
        var input = "a\ud800";
        Assert.Throws<ArgumentException>(() => input.Normalize(System.Text.NormalizationForm.FormC)); // der Ausnahmezweig wird erreicht
        var doc = Doc(new PromptVariable { Name = "Code", Allowed = AllowedCharacters.Alphanumeric });

        var errors = Engine(doc, new Dictionary<string, string> { ["Code"] = input }).Validate();

        Assert.Equal(["Die Eingabe für „Code“ darf nur Buchstaben und die Ziffern 0–9 enthalten."], Messages(errors));
    }

    [Fact]
    public void Alle_Zeichen_erlaubt()
    {
        var doc = Doc(new PromptVariable { Name = "Frei", Allowed = AllowedCharacters.Any });
        Assert.Empty(Engine(doc, new Dictionary<string, string> { ["Frei"] = "a b-c_ä.😀{}" }).Validate());
    }

    [Fact]
    public void Mehrere_Fehler_einer_Eingabe_werden_alle_gemeldet()
    {
        var doc = Doc(new PromptVariable { Name = "Code", MaxLength = 2, Allowed = AllowedCharacters.Digits });

        var errors = Engine(doc, new Dictionary<string, string> { ["Code"] = "abc" }).Validate();

        Assert.Equal(2, errors.Count);
        Assert.All(errors, e => Assert.Equal("Code", e.VariableName));
        Assert.All(errors, e => Assert.Null(e.ItemId));
    }

    // ---- Zähler ----

    [Theory]
    [InlineData(1L, 1L, 1, new[] { "1", "2", "3", "4" })]
    [InlineData(100L, 5L, 1, new[] { "100", "105", "110", "115" })]
    [InlineData(10L, -3L, 1, new[] { "10", "7", "4", "1", "-2", "-5" })]
    [InlineData(1L, 1L, 3, new[] { "1", "1", "1", "2", "2", "2", "3" })]
    [InlineData(0L, -10L, 2, new[] { "0", "0", "-10", "-10", "-20" })]
    [InlineData(-5L, 2L, 1, new[] { "-5", "-3", "-1", "1", "3" })]
    public void Zaehler_Start_Schritt_Wiederholung(long start, long step, int repeatEach, string[] expected)
    {
        var doc = Doc(new CounterVariable { Name = "Nr", Start = start, Step = step, RepeatEach = repeatEach });
        var engine = Engine(doc);

        Assert.Equal(expected, Enumerable.Range(0, expected.Length).Select(i => Value(engine, "Nr", i)).ToArray());
        Assert.Empty(engine.Validate(expected.Length));
    }

    [Fact]
    public void Zaehler_mit_Auffuellen_und_ohne_Gruppierung()
    {
        var doc = Doc(
            new CounterVariable { Name = "Vier", Start = 1, Digits = 4 },
            new CounterVariable { Name = "Negativ", Start = -5, Step = -1, Digits = 3 },
            new CounterVariable { Name = "Lang", Start = 1234567, Digits = 3 },
            new CounterVariable { Name = "Gross", Start = 1234567 });
        var values = Engine(doc).Resolve(1).Values;

        Assert.Equal("0002", values["Vier"]);
        Assert.Equal("-006", values["Negativ"]);
        Assert.Equal("1234568", values["Lang"]);  // mehr Stellen als Digits: nicht abgeschnitten
        Assert.Equal("1234568", values["Gross"]); // deutsche Kultur, aber ohne Tausenderpunkt

        // Kulturen mit anderem Minuszeichen (sv-SE, nb-NO: U+2212) ändern nichts: immer ASCII-Minus, keine Gruppierung
        foreach (var culture in new[] { CultureInfo.GetCultureInfo("sv-SE"), CultureInfo.GetCultureInfo("nb-NO"), OddNumberCulture() })
        {
            WithCulture(culture, () =>
            {
                var other = Engine(doc).Resolve(1).Values;
                Assert.Equal("-006", other["Negativ"]);
                Assert.Equal("1234568", other["Gross"]);
            });
        }
    }

    [Theory]
    [InlineData(0L, 0, "0")]
    [InlineData(7L, 0, "7")]
    [InlineData(7L, 1, "7")]
    [InlineData(7L, 3, "007")]
    [InlineData(-7L, 3, "-007")]
    [InlineData(-7L, 1, "-7")]
    [InlineData(0L, 5, "00000")]
    [InlineData(123456L, 3, "123456")]
    [InlineData(-123456L, 3, "-123456")]
    [InlineData(1234567L, 0, "1234567")]
    [InlineData(5L, -2, "5")]
    [InlineData(long.MaxValue, 0, "9223372036854775807")]
    [InlineData(long.MaxValue, 20, "09223372036854775807")]
    [InlineData(long.MinValue, 0, "-9223372036854775808")]
    [InlineData(long.MinValue, 20, "-09223372036854775808")]
    [InlineData(5L, int.MinValue, "5")]
    public void FormatCounter_fuellt_links_auf_Minus_vor_den_Nullen(long value, int digits, string expected)
    {
        Assert.Equal(expected, LabelDataEngine.FormatCounter(value, digits));
        // sv-SE und nb-NO haben U+2212 als Minuszeichen, die eigene Kultur ebenso – die Ausgabe bleibt ASCII
        WithCulture("sv-SE", () => Assert.Equal(expected, LabelDataEngine.FormatCounter(value, digits)));
        WithCulture("nb-NO", () => Assert.Equal(expected, LabelDataEngine.FormatCounter(value, digits)));
        WithCulture(OddNumberCulture(), () => Assert.Equal(expected, LabelDataEngine.FormatCounter(value, digits)));
    }

    [Fact]
    public void Eigene_Testkultur_unterscheidet_sich_wirklich()
    {
        // Gegenprobe: mit der aktuellen Kultur käme etwas anderes heraus, der Test oben würde es also bemerken
        var culture = OddNumberCulture();
        Assert.Equal("−007", (-7L).ToString("D3", culture));
        Assert.Equal("1'234'567", 1234567L.ToString("N0", culture));
    }

    [Theory]
    [InlineData(21)]
    [InlineData(1_000_000_000)]
    [InlineData(int.MaxValue)]
    public void FormatCounter_lehnt_zu_viele_Stellen_ab(int digits)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => LabelDataEngine.FormatCounter(1, digits));
    }

    [Fact]
    public void Riesige_Stellenzahl_wird_gemeldet_und_Resolve_wirft_nicht()
    {
        var doc = WithText(Doc(
            new CounterVariable { Name = "Gross", Start = 7, Digits = int.MaxValue },
            new CounterVariable { Name = "Klein", Start = 7, Digits = int.MinValue }), "{Gross}{Klein}");
        var engine = Engine(doc);

        var values = engine.Resolve(0).Values;
        Assert.Equal("00000000000000000007", values["Gross"]); // auf 20 Stellen begrenzt wie beim Laden
        Assert.Equal("7", values["Klein"]);
        Assert.Equal(
            ["Zähler „Gross“: Die Stellenzahl muss zwischen 0 und 20 liegen.", "Zähler „Klein“: Die Stellenzahl muss zwischen 0 und 20 liegen."],
            Messages(engine.Validate()));
    }

    [Fact]
    public void Startwert_wird_abgefragt_wenn_PromptForStart()
    {
        var doc = Doc(
            new CounterVariable { Name = "Abgefragt", Start = 1, PromptForStart = true },
            new CounterVariable { Name = "Fest", Start = 1 },
            new CounterVariable { Name = "OhneAngabe", Start = 50, PromptForStart = true });
        var starts = new Dictionary<string, long> { ["abgefragt"] = 500, ["Fest"] = 900 };

        var engine = Engine(doc, starts: starts);

        Assert.Equal("500", Value(engine, "Abgefragt", 0));
        Assert.Equal("502", Value(engine, "Abgefragt", 2));
        Assert.Equal("1", Value(engine, "Fest", 0));        // ohne PromptForStart zählt der Startwert nicht
        Assert.Equal("50", Value(engine, "OhneAngabe", 0)); // nichts abgefragt: Start
    }

    [Fact]
    public void Abgefragter_Startwert_darf_negativ_sein_und_wird_aufgefuellt()
    {
        var doc = Doc(new CounterVariable { Name = "Nr", PromptForStart = true, Step = 1, Digits = 3 });
        var engine = Engine(doc, starts: new Dictionary<string, long> { ["Nr"] = -2 });

        Assert.Equal(["-002", "-001", "000", "001"], Enumerable.Range(0, 4).Select(i => Value(engine, "Nr", i)));
    }

    [Fact]
    public void Zaehlerueberlauf_nach_oben()
    {
        var doc = WithText(Doc(new CounterVariable { Name = "Nr", Start = long.MaxValue - 1, Step = 1 }), "{Nr}");
        var engine = Engine(doc);

        Assert.Equal("9223372036854775806", Value(engine, "Nr", 0));
        Assert.Equal("9223372036854775807", Value(engine, "Nr", 1));
        // Kein Umlauf: Der Wert fehlt, das Rendern bricht ab – es wird nie stillschweigend etwas anderes gedruckt
        Assert.False(engine.Resolve(2).Values.ContainsKey("Nr"));
        Assert.Throws<TemplateException>(() => Template.Parse("{Nr}").Render(engine.Resolve(2).Values));

        Assert.Empty(engine.Validate(2));
        var error = Assert.Single(engine.Validate(3));
        Assert.Equal(new DataError("Nr", null, "Zähler „Nr“ verlässt bei Etikett 3 den Zahlenbereich."), error);
        // Ohne Anzahl prüft Validate() jeden Index, den Resolve annimmt: Leer heißt druckbar
        Assert.Equal([error], engine.Validate());
    }

    [Fact]
    public void Validate_ohne_Anzahl_prueft_den_ganzen_Indexbereich()
    {
        // Genau bis zum letzten Index (int.MaxValue) im Bereich: kein Fehler
        var edge = Engine(Doc(new CounterVariable { Name = "Nr", Start = long.MaxValue - int.MaxValue, Step = 1 }));
        Assert.Equal("9223372036854775807", Value(edge, "Nr", int.MaxValue));
        Assert.Empty(edge.Validate());

        // Ein Wert mehr: erst beim letzten Index übergelaufen
        var over = Engine(Doc(new CounterVariable { Name = "Nr", Start = long.MaxValue - int.MaxValue + 1, Step = 1 }));
        Assert.False(over.Resolve(int.MaxValue).Values.ContainsKey("Nr"));
        Assert.Equal(["Zähler „Nr“ verlässt bei Etikett 2147483648 den Zahlenbereich."], Messages(over.Validate()));
        Assert.Empty(over.Validate(int.MaxValue)); // mit bekannter Anzahl genauer

        // Nach unten und mit Wiederholung
        var down = Engine(Doc(new CounterVariable { Name = "Nr", Start = long.MinValue + 10, Step = -1, RepeatEach = 5 }));
        Assert.Equal(["Zähler „Nr“ verlässt bei Etikett 56 den Zahlenbereich."], Messages(down.Validate()));
        Assert.Empty(down.Validate(55));

        // Gewöhnliche Zähler bleiben fehlerfrei
        Assert.Empty(Engine(Doc(new CounterVariable { Name = "Nr", Start = 1_000_000_000_000, Step = 1000 })).Validate());
        Assert.Empty(Engine(Doc(new CounterVariable { Name = "Nr", Start = -5, Step = -1 })).Validate());
    }

    [Fact]
    public void Zaehlerueberlauf_nach_unten_und_mit_Wiederholung()
    {
        var down = Engine(Doc(new CounterVariable { Name = "Nr", Start = long.MinValue + 4, Step = -2 }));
        Assert.Equal("-9223372036854775808", Value(down, "Nr", 2));
        Assert.False(down.Resolve(3).Values.ContainsKey("Nr"));
        Assert.Empty(down.Validate(3));
        Assert.Contains("Etikett 4", Assert.Single(down.Validate(4)).Message);

        var repeated = Engine(Doc(new CounterVariable { Name = "Nr", Start = long.MaxValue, Step = 1, RepeatEach = 10 }));
        Assert.Equal("9223372036854775807", Value(repeated, "Nr", 9));
        Assert.False(repeated.Resolve(10).Values.ContainsKey("Nr"));
        Assert.Empty(repeated.Validate(10));
        Assert.Contains("Etikett 11", Assert.Single(repeated.Validate(11)).Message);
    }

    [Fact]
    public void Zaehlerueberlauf_mit_extremer_Schrittweite()
    {
        var engine = Engine(Doc(new CounterVariable { Name = "Nr", Start = 0, Step = long.MinValue }));

        Assert.Equal("-9223372036854775808", Value(engine, "Nr", 1));
        Assert.False(engine.Resolve(2).Values.ContainsKey("Nr"));
        Assert.Empty(engine.Validate(2));
        Assert.Single(engine.Validate(3));

        // Großer Index ohne Überlauf: 1 + 1 × (int.MaxValue)
        var big = Engine(Doc(new CounterVariable { Name = "Nr" }));
        Assert.Equal("2147483648", Value(big, "Nr", int.MaxValue));
        Assert.Empty(big.Validate(int.MaxValue));
    }

    [Fact]
    public void Ungueltige_Zaehlereinstellungen_sind_Fehler()
    {
        var doc = Doc(
            new CounterVariable { Name = "Null", Step = 0 },
            new CounterVariable { Name = "Wiederholung", RepeatEach = 0 },
            new CounterVariable { Name = "Stellen", Digits = 21 },
            new CounterVariable { Name = "Minus", Digits = -1 });
        var engine = Engine(doc);

        Assert.Equal(
            [
                "Zähler „Null“: Die Schrittweite darf nicht 0 sein.",
                "Zähler „Wiederholung“: Jeder Wert muss für mindestens 1 Etikett gelten.",
                "Zähler „Stellen“: Die Stellenzahl muss zwischen 0 und 20 liegen.",
                "Zähler „Minus“: Die Stellenzahl muss zwischen 0 und 20 liegen.",
            ],
            Messages(engine.Validate(5)));
        var values = engine.Resolve(3).Values;
        Assert.Equal("1", values["Null"]);               // Schrittweite 0: bleibt beim Start
        Assert.False(values.ContainsKey("Wiederholung")); // nicht berechenbar
        Assert.Equal("00000000000000000004", values["Stellen"]); // auf 20 Stellen begrenzt
        Assert.Equal("4", values["Minus"]);
    }

    // ---- Datum/Uhrzeit ----

    [Theory]
    [InlineData("dd.MM.yyyy", 0, "27.11.2026")]
    [InlineData("dd.MM.yyyy", 30, "27.12.2026")]
    [InlineData("dd.MM.yyyy", -27, "31.10.2026")]
    [InlineData("dd.MM.yyyy", 36500, "03.11.2126")]
    [InlineData("yyyy-MM-dd HH:mm:ss", 1, "2026-11-28 14:30:15")]
    [InlineData("dddd, d. MMMM yyyy", 0, "Freitag, 27. November 2026")]
    [InlineData("HH:mm zzz", 0, "14:30 +01:00")]
    [InlineData("'KW' yyyy", 0, "KW 2026")]
    [InlineData("d", 0, "27.11.2026")]
    [InlineData("", 0, "27.11.2026")] // leeres Format: Standardmuster
    public void Datum_mit_Format_und_Verschiebung(string format, int offsetDays, string expected)
    {
        var doc = Doc(new DateTimeVariable { Name = "Datum", Format = format, OffsetDays = offsetDays });
        var engine = Engine(doc);

        Assert.Equal(expected, Value(engine, "Datum"));
        Assert.Empty(engine.Validate());
    }

    [Fact]
    public void Datum_in_der_aktuellen_Kultur_beim_Anlegen_des_Auftrags()
    {
        var doc = Doc(new DateTimeVariable { Name = "Datum", Format = "dddd d MMMM yyyy" });

        LabelDataEngine? french = null;
        WithCulture("fr-FR", () => french = Engine(doc));
        WithCulture("en-US", () => Assert.Equal("vendredi 27 novembre 2026", Value(french!, "Datum")));

        WithCulture("en-US", () => Assert.Equal("Friday 27 November 2026", Value(Engine(doc), "Datum")));
        Assert.Equal("Freitag 27 November 2026", Value(Engine(doc), "Datum"));
    }

    [Theory]
    [InlineData("'offen")]
    [InlineData("x")]
    [InlineData("%")]
    public void Ungueltiges_Datumsformat_ist_ein_Fehler(string format)
    {
        var doc = WithText(Doc(new DateTimeVariable { Name = "Datum", Format = format }), "{Datum}");
        var engine = Engine(doc);

        var error = Assert.Single(engine.Validate());
        Assert.Equal(new DataError("Datum", null, $"Datum „Datum“: Das Format „{format}“ ist ungültig."), error);
        Assert.False(engine.Resolve(0).Values.ContainsKey("Datum"));
    }

    [Fact]
    public void Datum_ausserhalb_des_Bereichs_ist_ein_Fehler()
    {
        var doc = Doc(new DateTimeVariable { Name = "Ende", OffsetDays = 2 });
        var engine = Engine(doc, clock: new FixedClock(new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero)));

        var error = Assert.Single(engine.Validate());
        Assert.Equal("Ende", error.VariableName);
        Assert.Equal("Datum „Ende“: Das verschobene Datum liegt außerhalb des darstellbaren Bereichs.", error.Message);
        Assert.False(engine.Resolve(0).Values.ContainsKey("Ende"));
    }

    [Theory]
    [InlineData(36501)]
    [InlineData(-36501)]
    public void Verschiebung_ausserhalb_des_Bereichs_ist_ein_Fehler(int offsetDays)
    {
        var engine = Engine(Doc(new DateTimeVariable { Name = "MHD", OffsetDays = offsetDays }));

        var error = Assert.Single(engine.Validate());
        Assert.Equal("Datum „MHD“: Die Verschiebung muss zwischen −36500 und 36500 Tagen liegen.", error.Message);
        Assert.True(engine.Resolve(0).Values.ContainsKey("MHD")); // berechenbar, aber nicht druckbar
    }

    [Fact]
    public void Ein_Zeitpunkt_fuer_alle_Etiketten()
    {
        var clock = new CountingClock(Now);
        var doc = Doc(
            new DateTimeVariable { Name = "Zeit", Format = "HH:mm:ss.fffffff" },
            new DateTimeVariable { Name = "Morgen", Format = "dd.MM.yyyy HH:mm:ss", OffsetDays = 1 });
        var engine = Engine(doc, clock: clock);

        Assert.Equal(1, clock.Reads);
        Assert.Equal(Now, engine.JobTime);
        var labels = Enumerable.Range(0, 50).Select(engine.Resolve).ToList();
        engine.Validate(50);

        Assert.Equal(1, clock.Reads);
        Assert.All(labels, l => Assert.Equal("14:30:15.0000000", l.Values["Zeit"]));
        Assert.All(labels, l => Assert.Equal("28.11.2026 14:30:15", l.Values["Morgen"]));

        // Ein neuer Auftrag liest die Uhr neu
        var next = Engine(doc, clock: clock);
        Assert.Equal(Now.AddSeconds(1), next.JobTime);
        Assert.Equal("14:30:16.0000000", Value(next, "Zeit"));
    }

    // ---- Namen und Platzhalter ----

    [Theory]
    [InlineData("1a")]
    [InlineData("mit Leer")]
    [InlineData("a-b")]
    [InlineData("{x}")]
    [InlineData("a b")]
    [InlineData("Ä11111111111111111111111111111111111111111111111111")] // 51 Zeichen
    public void Ungueltiger_Variablenname_ist_ein_Fehler(string name)
    {
        var error = Assert.Single(Engine(Doc(new PromptVariable { Name = name })).Validate());

        Assert.Equal(name, error.VariableName);
        Assert.Null(error.ItemId);
        Assert.Equal($"„{name}“ ist kein gültiger Variablenname: Er beginnt mit einem Buchstaben oder Unterstrich, danach folgen Buchstaben, Ziffern oder Unterstriche, höchstens 50 Zeichen.", error.Message);
    }

    [Theory]
    [InlineData("a")]
    [InlineData("_")]
    [InlineData("_x1")]
    [InlineData("Größe")]
    [InlineData("数量")]
    [InlineData("Ä1111111111111111111111111111111111111111111111111")] // 50 Zeichen
    public void Gueltiger_Variablenname(string name)
    {
        Assert.Empty(Engine(Doc(new PromptVariable { Name = name })).Validate());
    }

    [Fact]
    public void Variable_ohne_Namen_ist_ein_Fehler()
    {
        var error = Assert.Single(Engine(Doc(new CounterVariable { Name = "" })).Validate());
        Assert.Equal(new DataError("", null, "Eine Variable hat keinen Namen."), error);

        Assert.Single(Engine(Doc(new CounterVariable { Name = null! })).Validate());
    }

    [Fact]
    public void Doppelte_Namen_ohne_Gross_Kleinschreibung_sind_ein_Fehler_die_erste_Variable_gilt()
    {
        var doc = WithText(Doc(
            new PromptVariable { Name = "Charge", DefaultValue = "erste" },
            new CounterVariable { Name = "CHARGE", Start = 9 },
            new DateTimeVariable { Name = "charge" },
            new PromptVariable { Name = "Andere" }), "{charge}");
        var engine = Engine(doc);

        Assert.Equal(
            [
                new DataError("CHARGE", null, "Der Variablenname „CHARGE“ kommt mehrfach vor (Groß- und Kleinschreibung werden nicht unterschieden)."),
                new DataError("charge", null, "Der Variablenname „charge“ kommt mehrfach vor (Groß- und Kleinschreibung werden nicht unterschieden)."),
            ],
            engine.Validate());
        Assert.Equal("erste", Value(engine, "Charge"));
        Assert.False(engine.DependsOnIndex); // der Platzhalter meint die erste Variable, keinen Zähler
    }

    [Fact]
    public void Namen_ohne_Gross_Kleinschreibung()
    {
        var doc = WithText(Doc(new PromptVariable { Name = "Artikel", DefaultValue = "4711" }), "{ARTIKEL} {artikel}");
        var engine = Engine(doc);

        Assert.Empty(engine.Validate());
        var values = engine.Resolve(0).Values;
        Assert.Equal("4711", values["artikel"]);
        Assert.Equal("4711", values["ARTIKEL"]);
        Assert.Equal("4711 4711", Template.Parse(((TextItem)doc.Items[0]).Content).Render(values));
    }

    [Fact]
    public void Unbekannte_Platzhalter_werden_je_Name_am_Objekt_gemeldet()
    {
        var doc = WithText(Doc(new PromptVariable { Name = "Bekannt" }), "{Bekannt} {Eins} {zwei} {eins}", name: "Kopfzeile", id: "0000000a");
        doc.Items.Add(new BarcodeItem { Id = "0000000b", Name = "", Content = "{Drei}" });
        var engine = Engine(doc);

        Assert.Equal(
            [
                new DataError(null, "0000000a", "Objekt „Kopfzeile“: Unbekannte Variable „Eins“."),
                new DataError(null, "0000000a", "Objekt „Kopfzeile“: Unbekannte Variable „zwei“."),
                new DataError(null, "0000000b", "Objekt „0000000b“: Unbekannte Variable „Drei“."), // ohne Namen: die Kennung
            ],
            engine.Validate());
    }

    [Theory]
    [InlineData("{offen", "Die Klammer an Stelle 1 wird nicht geschlossen.")]
    [InlineData("a } b", "Schließende Klammer an Stelle 3 ohne öffnende (als Text zwei Klammern schreiben).")]
    [InlineData("x{}", "Leerer Platzhalter an Stelle 2.")]
    [InlineData("{1a}", "„1a“ an Stelle 1 ist kein gültiger Variablenname.")]
    public void Syntaxfehler_im_Inhalt_wird_am_Objekt_gemeldet(string content, string message)
    {
        var doc = WithText(Doc(), content, name: "Text 1", id: "12345678");

        var error = Assert.Single(Engine(doc).Validate());
        Assert.Equal(new DataError(null, "12345678", "Objekt „Text 1“: " + message), error);
    }

    [Fact]
    public void Syntaxfehler_auch_im_Barcode_und_Klammern_als_Text_sind_kein_Fehler()
    {
        var doc = Doc();
        doc.Items.Add(new BarcodeItem { Id = "b0000001", Name = "Code", Content = "{{fest}} }}" });
        doc.Items.Add(new BarcodeItem { Id = "b0000002", Name = "Kaputt", Content = "{" });

        var error = Assert.Single(Engine(doc).Validate());
        Assert.Equal("b0000002", error.ItemId);
    }

    [Fact]
    public void Variablenfehler_kommen_vor_Objektfehlern()
    {
        var doc = WithText(Doc(new PromptVariable { Name = "P", Required = true }), "{Fehlt}");

        var errors = Engine(doc).Validate();

        Assert.Equal(2, errors.Count);
        Assert.Equal("P", errors[0].VariableName);
        Assert.Equal("a1b2c3d4", errors[1].ItemId);
    }

    // ---- Abhängigkeit vom Index ----

    [Fact]
    public void DependsOnIndex_nur_mit_verwendetem_Zaehler()
    {
        Assert.False(Engine(WithText(Doc(new PromptVariable { Name = "P" }), "{P}")).DependsOnIndex);
        Assert.False(Engine(WithText(Doc(new CounterVariable { Name = "Nr" }), "ohne Platzhalter")).DependsOnIndex);
        Assert.False(Engine(WithText(Doc(new DateTimeVariable { Name = "D" }, new CounterVariable { Name = "Nr" }), "{D}")).DependsOnIndex);
        Assert.True(Engine(WithText(Doc(new CounterVariable { Name = "Nr" }), "Nr. {Nr}")).DependsOnIndex);

        var barcode = Doc(new CounterVariable { Name = "Nr" });
        barcode.Items.Add(new BarcodeItem { Content = "X{nR}" });
        Assert.True(Engine(barcode).DependsOnIndex);
    }

    [Fact]
    public void Werte_ohne_Zaehler_sind_fuer_alle_Etiketten_gleich()
    {
        var doc = Doc(new PromptVariable { Name = "P", DefaultValue = "x" }, new DateTimeVariable { Name = "D" });
        var engine = Engine(doc);

        Assert.Equal(engine.Resolve(0).Values, engine.Resolve(999).Values);
    }

    // ---- Meldungen in anderer Sprache ----

    [Fact]
    public void Meldungen_in_der_Sprache_der_Oberflaeche()
    {
        var doc = Doc(new PromptVariable { Name = "Charge", Required = true });
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo("en");
        try
        {
            Assert.Equal("“Charge” requires an input.", Assert.Single(Engine(doc).Validate()).Message);
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }

    [Fact]
    public void Meldungen_in_der_Sprache_beim_Pruefen_nicht_beim_Anlegen()
    {
        // Der Druckdialog bleibt offen, die Sprache wird umgestellt: alle Meldungen in der neuen Sprache
        var doc = WithText(Doc(
            new DateTimeVariable { Name = "Datum", Format = "'offen" },
            new DateTimeVariable { Name = "Ende", OffsetDays = 2 }), "{offen", name: "Kopf", id: "0000000a");
        var clock = new FixedClock(new DateTimeOffset(9999, 12, 31, 0, 0, 0, TimeSpan.Zero));

        LabelDataEngine? english = null;
        WithUICulture("en", () => english = Engine(doc, clock: clock));
        Assert.Equal(
            [
                "Datum „Datum“: Das Format „'offen“ ist ungültig.",
                "Datum „Ende“: Das verschobene Datum liegt außerhalb des darstellbaren Bereichs.",
                "Objekt „Kopf“: Die Klammer an Stelle 1 wird nicht geschlossen.",
            ],
            Messages(english!.Validate()));

        var german = Engine(doc, clock: clock);
        WithUICulture("en", () =>
        {
            var messages = Messages(german.Validate());
            Assert.Equal(3, messages.Length);
            Assert.StartsWith("Date “Datum”: the format “'offen” is not valid.", messages[0]);
            Assert.DoesNotContain(messages, m => m.Contains("Datum „", StringComparison.Ordinal) || m.Contains("Objekt", StringComparison.Ordinal));
            Assert.Contains("The brace at position 1 is not closed.", messages[2]);
        });
    }
}
