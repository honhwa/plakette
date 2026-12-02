// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;
using static Plakette.Tests.Data.DataTestSupport;

namespace Plakette.Tests.Data;

/// <summary>Alle Funktionen (DA-321 … DA-371 und strukturierte Daten) und die Formel-Engine E10.</summary>
public sealed class FunctionAndFormulaTests
{
    private static string Eval(DataFunction function, params Variable[] variables)
    {
        var engine = Engine(Doc("{" + function.Name + "}", variables, function));
        var value = engine.Preview(function.Name, 0, out var error);
        Assert.True(error is null, error);
        return value!;
    }

    private static string Error(DataFunction function, params Variable[] variables)
    {
        var engine = Engine(Doc("{" + function.Name + "}", variables, function));
        return Assert.Single(engine.Validate()).Message;
    }

    private static ConstantVariable C(string name, string value) => new() { Name = name, Value = value };

    [Fact]
    public void Verketten_mit_Trennzeichen_und_leeren_Werten()
    {
        var parts = new[] { "{A}", "", "fest", "{B}" };
        Assert.Equal("1--fest-", Eval(new ConcatenateFunction { Name = "K", Parts = [.. parts], Separator = "-" }, C("A", "1"), C("B", "")));
        Assert.Equal("1<CR><LF>fest", SpecialCharacters.Encode(Eval(new ConcatenateFunction { Name = "K", Parts = [.. parts], Separator = "<CR><LF>", IgnoreEmpty = true }, C("A", "1"), C("B", ""))));
        // GS1-Inhalt mit FNC1 als festem Text (DA-332)
        Assert.Equal(SpecialCharacters.Fnc1 + "0104012345678901", Eval(new ConcatenateFunction { Name = "K", Parts = ["<FNC1>01", "{G}"] }, C("G", "04012345678901")));
    }

    [Fact]
    public void Leere_Elemente_drucken_als_Laufzeitschalter()
    {
        var doc = Doc("{K}", [C("A", "")], new ConcatenateFunction { Name = "K", Parts = ["x", "{A}", "y"], Separator = ",", IgnoreEmpty = true });
        Assert.Equal("x,y", Value(Engine(doc), "K"));
        Assert.Equal("x,,y", Value(Engine(doc, context: new DataContext { Options = new DataEngineOptions { PrintEmptyElements = true } }), "K"));
        Assert.Equal("", Value(Engine(doc, context: new DataContext { Options = new DataEngineOptions { ExecuteFunctions = false } }), "K"));
    }

    [Theory]
    [InlineData(SubstringMode.FixedPosition, 2, 3, "ABCDEFG", "CDE")]
    [InlineData(SubstringMode.FixedPosition, 4, 0, "ABCDEFG", "EFG")]
    [InlineData(SubstringMode.FixedPosition, 10, 2, "ABC", "")]
    [InlineData(SubstringMode.FixedPosition, 1, 2, "äöü😀x", "öü")]
    public void Teilstring_feste_Position(SubstringMode mode, int offset, int length, string input, string expected) =>
        Assert.Equal(expected, Eval(new SubstringFunction { Name = "T", Input = "{E}", Mode = mode, Offset = offset, Length = length }, C("E", input)));

    [Theory]
    [InlineData("a,b,c", 2, "b")]
    [InlineData("\"x,y\",z", 1, "x,y")]
    [InlineData("\"sagt \"\"hallo\"\"\",2", 1, "sagt \"hallo\"")]
    [InlineData("a,b", 5, "")]
    public void Teilstring_getrennt(string input, int field, string expected) =>
        Assert.Equal(expected, Eval(new SubstringFunction { Name = "T", Input = "{E}", Mode = SubstringMode.Delimited, FieldNumber = field }, C("E", input)));

    [Theory]
    [InlineData(LinearOperation.MultiplyAdd, "2", "3", "1", "7")]
    [InlineData(LinearOperation.DivideAdd, "9", "3", "1", "4")]
    [InlineData(LinearOperation.MultiplySubtract, "2,5", "2", "1", "4")]
    [InlineData(LinearOperation.DivideSubtract, "1", "4", "0", "0,25")]
    public void Linear(LinearOperation operation, string x, string a, string b, string expected) =>
        Assert.Equal(expected, Eval(new LinearFunction { Name = "L", Input = "{X}", Operation = operation, Factor = decimal.Parse(a), Addend = decimal.Parse(b) }, C("X", x)));

    [Fact]
    public void Linear_mit_Format_und_Fehlern()
    {
        Assert.Equal("1.000,00", Eval(new LinearFunction { Name = "L", Input = "{X}", Factor = 1000, OutputFormat = new NumberFormatSettings { Decimals = 2, UseThousandsSeparator = true } }, C("X", "1")));
        Assert.Equal("Funktion „L“: Der Divisor ist null.", Error(new LinearFunction { Name = "L", Input = "{X}", Operation = LinearOperation.DivideAdd, Factor = 0 }, C("X", "1")));
        Assert.Equal("Funktion „L“: „abc“ ist keine Zahl.", Error(new LinearFunction { Name = "L", Input = "{X}" }, C("X", "abc")));
    }

    [Fact]
    public void Datumsversatz_fest_und_aus_Datenquelle()
    {
        var function = new DateOffsetFunction { Name = "V", Input = "{D}", InputFormat = "dd.MM.yyyy", Days = "{Tage}", Months = "1", Years = "-1", OutputFormat = "yyyy-MM-dd" };
        Assert.Equal("2025-12-31", Eval(function, C("D", "30.11.2026"), C("Tage", "1")));
        Assert.Equal("Funktion „V“: „gestern“ ist kein Datum (Eingabeformat „dd.MM.yyyy“).", Error(function, C("D", "gestern"), C("Tage", "1")));
        Assert.Equal("Funktion „V“: „x“ ist keine ganze Zahl.", Error(function, C("D", "30.11.2026"), C("Tage", "x")));
    }

    [Fact]
    public void Mit_Datei_verknuepfen()
    {
        using var folder = new TestSupport.TempFolder();
        File.WriteAllText(folder.File("Text.txt"), "Inhalt äö", new System.Text.UTF8Encoding(true));
        File.WriteAllBytes(folder.File("alt.txt"), [0x47, 0x72, 0xFC, 0xDF]);
        var context = new DataContext { LabelFilePath = folder.File("Etikett.plakette") };
        LabelDataEngine Make(DataFunction f) => Engine(Doc("{" + f.Name + "}", [C("N", "Text")], f), context: context);

        Assert.Equal("Inhalt äö", Value(Make(new FileLinkFunction { Name = "F", FileName = "{N}.txt" }), "F"));
        Assert.Equal("Grüß", Value(Make(new FileLinkFunction { Name = "F", FileName = "alt.txt", Encoding = FileEncoding.Windows1252 }), "F"));
        Assert.Equal(folder.File("Text.txt"), Value(Make(new FileLinkFunction { Name = "F", FileName = "Text.txt", Content = FileLinkContent.Graphic }), "F"));
        var missing = Make(new FileLinkFunction { Name = "F", FileName = "fehlt.txt" });
        Assert.StartsWith("Funktion „F“: Die Datei „", Assert.Single(missing.Validate()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Mit_Objekt_verknuepfen()
    {
        var doc = new LabelDocument { Variables = [C("A", "4711")] };
        doc.PrimaryLabel.Functions = [new ObjectLinkFunction { Name = "Kopie", ObjectId = "quelle01" }];
        doc.Items.Add(new TextItem { Id = "quelle01", Content = "Art. {A}" });
        doc.Items.Add(new BarcodeItem { Id = "ziel0001", Content = "{Kopie}" });
        var engine = Engine(doc);
        Assert.Equal("Art. 4711", Value(engine, "Kopie"));
        Assert.Empty(engine.Validate());

        // Kreis: das Objekt zeigt sich selbst
        ((TextItem)doc.Items[0]).Content = "{Kopie}";
        Assert.Contains(Messages(Engine(doc).Validate()), m => m.Contains("Kreis", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(Gs1Output.Bracketed, "(01)04012345678901(10)A1(3103)001500")]
    [InlineData(Gs1Output.DigitalLink, "https://id.gs1.org/01/04012345678901/10/A1?3103=001500")]
    public void GS1_Daten(Gs1Output output, string expected)
    {
        var function = new Gs1Function
        {
            Name = "G", Output = output,
            Elements = [new Gs1Element { Ai = "01", Value = "0401234567890", AutoCheckDigit = true }, new Gs1Element { Ai = "10", Value = "{L}" }, new Gs1Element { Ai = "3103", Value = "1,5", Multiplier = 1000 }],
        };
        Assert.Equal(expected, Eval(function, C("L", "A1")));
    }

    [Fact]
    public void GS1_unformatiert_mit_FNC1()
    {
        var function = new Gs1Function { Name = "G", Output = Gs1Output.Raw, Elements = [new Gs1Element { Ai = "10", Value = "L1" }, new Gs1Element { Ai = "17", Value = "261231" }, new Gs1Element { Ai = "21", Value = "S" }] };
        // Gruppentrenner GS als FNC1 wie in der Ausgabe von Gs1.FormatRaw (B6)
        Assert.Equal("10L1\u001D1726123121S", Eval(function));
    }

    [Fact]
    public void HIBC_primaer_sekundaer_verkettet()
    {
        var primary = new HibcFunction { Name = "H", Mode = HibcMode.Primary, LabelerId = "A123", Product = "BJC5D6E71", UnitOfMeasure = "0" };
        Assert.Equal("+A123BJC5D6E710" + CheckDigits.Mod43("+A123BJC5D6E710"), Eval(primary));
        var secondary = new HibcFunction { Name = "H", Mode = HibcMode.Secondary, SecondaryFormat = HibcSecondaryFormat.PlusDollar, Lot = "3C001" };
        Assert.Equal("+$3C001" + CheckDigits.Mod43("+$3C001"), Eval(secondary));
        var both = new HibcFunction { Name = "H", LabelerId = "A123", Product = "P1", UnitOfMeasure = "1", Date = "2026-12-31", DateFormat = HibcDateFormat.Yyjjj, Lot = "L7" };
        string data = "+A123P11/$$526365L7";
        Assert.Equal(data + CheckDigits.Mod43(data), Eval(both));
        Assert.StartsWith("Funktion „H“: Die Hersteller-Kennung", Error(new HibcFunction { Name = "H", LabelerId = "1X" }), StringComparison.Ordinal);
    }

    [Fact]
    public void MH10_und_Transfer_Data_Syntax()
    {
        var mh10 = new Mh10Function { Name = "M", Elements = [new Mh10Element { Identifier = "1P", Value = "{A}" }, new Mh10Element { Identifier = "Q", Value = "5" }] };
        Assert.Equal("1PX1\u001DQ5", Eval(mh10, C("A", "X1")));
        var transfer = new TransferSyntaxFunction { Name = "T", Blocks = [new TransferSyntaxBlock { Format = TransferSyntaxFormat.Mh10, Elements = ["1PX1", "Q5"] }] };
        Assert.Equal("[)>\u001E06\u001D1PX1\u001DQ5\u001E\u0004", Eval(transfer));
        Assert.StartsWith("Funktion „M“: Der Datenbezeichner", Error(new Mh10Function { Name = "M", Elements = [new Mh10Element { Identifier = "p1", Value = "x" }] }), StringComparison.Ordinal);
    }

    [Fact]
    public void NDEF_Nachricht()
    {
        var uri = new NfcFunction { Name = "N", Records = [new NdefRecord { Kind = NdefRecordKind.Uri, Uri = "https://ict-baden.de" }] };
        // MB/ME/SR, TNF 1, Typ „U“, Abkürzung 04 = https://
        Assert.Equal("D1010D5504" + Convert.ToHexString("ict-baden.de"u8.ToArray()), Eval(uri));
        var text = new NfcFunction { Name = "N", IncludeCapabilityContainer = true, Records = [new NdefRecord { Kind = NdefRecordKind.Text, Text = "Hi", Language = "de" }] };
        Assert.Equal("E110020003" + "09" + "D101055402646548" + "69" + "FE", Eval(text));
        var bt = new NfcFunction { Name = "N", Records = [new NdefRecord { Kind = NdefRecordKind.BluetoothHandover, DeviceAddress = "00:11:22:33:44:55", LocalName = "D" }] };
        var hex = Eval(bt);
        Assert.StartsWith("9102", hex, StringComparison.Ordinal);
        Assert.Contains(Convert.ToHexString("application/vnd.bluetooth.ep.oob"u8.ToArray()), hex, StringComparison.Ordinal);
        Assert.StartsWith("Funktion „N“: Die Geräteadresse", Error(new NfcFunction { Name = "N", Records = [new NdefRecord { Kind = NdefRecordKind.BluetoothHandover, DeviceAddress = "x" }] }), StringComparison.Ordinal);
    }

    [Fact]
    public void Jede_Funktionsart_hat_eine_Auswertung_EPC_seit_B10()
    {
        // B10 wertet die EPC-Kodierung aus; ohne Felder ist es ein übersetzter Fehler statt „noch nicht ausgewertet“
        var doc = Doc("{E}", [], new EpcFunction { Name = "E" });
        Assert.Contains(Messages(Engine(doc).Validate()), m => m.Contains("EPC-Feld", StringComparison.Ordinal));
        Assert.True(FunctionEvaluators.IsSupported(new EpcFunction()));
        Assert.True(FunctionEvaluators.IsSupported(new ConcatenateFunction()));
    }

    // ---- Formel-Engine (E10) ----

    private static string Formula(string expression, params (string Name, string Value)[] values)
    {
        var dictionary = values.ToDictionary(v => v.Name, v => v.Value, StringComparer.OrdinalIgnoreCase);
        var result = FormulaEngine.Instance.Evaluate(expression, dictionary, CancellationToken.None);
        Assert.True(result.Error is null, result.Error);
        return result.Value!;
    }

    private static string FormulaError(string expression) =>
        FormulaEngine.Instance.Evaluate(expression, new Dictionary<string, string>(), CancellationToken.None).Error ?? "kein Fehler";

    [Theory]
    [InlineData("=1 + 2 * 3", "7")]
    [InlineData("(1 + 2) * 3 ^ 2", "27")]
    [InlineData("-2 ^ 2", "4")]
    [InlineData("50%", "0,5")]
    [InlineData("\"a\" & \"b\" & 1", "ab1")]
    [InlineData("RUNDEN(2,345; 2)", "2,35")]
    [InlineData("ROUND(2.345, 2)", "2,35")]
    [InlineData("WENN([Menge] > 10; \"viel\"; \"wenig\")", "viel")]
    [InlineData("IF(AND([Menge] >= 12, NOT(FALSE)), 1, 0)", "1")]
    [InlineData("LINKS([Artikel]; 2) & RECHTS(Artikel; 2)", "4711")]
    [InlineData("TEIL(\"ABCDEF\"; 2; 3)", "BCD")]
    [InlineData("LÄNGE(GLÄTTEN(\"  a  b \"))", "3")]
    [InlineData("WECHSELN(\"a-b-c\"; \"-\"; \"/\")", "a/b/c")]
    [InlineData("ERSETZEN(\"ABCDEF\"; 2; 3; \"x\")", "AxEF")]
    [InlineData("FINDEN(\"C\"; \"ABCABC\"; 4)", "6")]
    [InlineData("WENNFEHLER(FINDEN(\"Z\"; \"ABC\"); 0)", "0")]
    [InlineData("TEXTVERKETTEN(\"-\"; WAHR; \"a\"; \"\"; \"b\")", "a-b")]
    [InlineData("WIEDERHOLEN(\"ab\"; 3)", "ababab")]
    [InlineData("GROSS(\"straße\") & KLEIN(\"ÄB\")", "STRAßEäb")]
    [InlineData("TEXT(1234,5; \"0.00\")", "1234,50")]
    [InlineData("TEXT(DATUM(2026; 12; 24); \"dd.MM.yyyy WW\")", "24.12.2026 52")]
    [InlineData("TEXT(EDATUM(DATUM(2026; 1; 31); 1); \"yyyy-MM-dd\")", "2026-02-28")]
    [InlineData("DATUM(2026; 3; 1) - DATUM(2026; 2; 1)", "28")]
    [InlineData("JAHR(\"2026-11-28\") + MONAT(\"2026-11-28\")", "2037")]
    [InlineData("WOCHENTAG(DATUM(2026; 11; 28); 2)", "6")]
    [InlineData("ISOKALENDERWOCHE(DATUM(2027; 1; 1))", "53")]
    [InlineData("REST(-7; 3)", "2")]
    [InlineData("SUMME(1; 2; 3) / MAX(1; 3)", "2")]
    [InlineData("PRÜFZIFFER(\"400638133393\")", "1")]
    [InlineData("CHECKDIGIT(\"CODE 39\", \"mod43\")", "R")]
    [InlineData("CODEGÜLTIG(\"ean13\"; \"4006381333931\")", "TRUE")]
    [InlineData("LINKSAUFFÜLLEN([Menge]; 5; \"0\")", "00012")]
    [InlineData("DEZINHEX(255; 4) & HEXINDEZ(\"FF\")", "00FF255")]
    [InlineData("TEXTINHEX(\"A\")", "41")]
    [InlineData("SONDERZEICHEN(\"a<HT>b\") = \"a\" & ZEICHEN(9) & \"b\"", "TRUE")]
    [InlineData("ERSTERWERT(2; 1; \"eins\"; 2; \"zwei\"; \"sonst\")", "zwei")]
    [InlineData("[Menge] = \"12\"", "TRUE")]
    [InlineData("\"Abc\" = \"aBC\"", "TRUE")]
    [InlineData("IDENTISCH(\"Abc\"; \"aBC\")", "FALSE")]
    public void Formeln_wie_in_einer_Tabellenkalkulation(string expression, string expected) =>
        Assert.Equal(expected, Formula(expression, ("Menge", "12"), ("Artikel", "4711")));

    [Theory]
    [InlineData("1 +", "Die Formel endet zu früh (eine Klammer oder ein Argument fehlt).")]
    [InlineData("\"offen", "Ein Text in der Formel ist nicht mit einem Anführungszeichen geschlossen.")]
    [InlineData("1 / 0", "Division durch null.")]
    [InlineData("UNBEKANNT(1)", "Die Funktion „UNBEKANNT“ ist unbekannt.")]
    [InlineData("LINKS()", "Falsche Zahl von Argumenten für LINKS: LEFT(text; [count])")]
    [InlineData("1 + \"x\"", "„x“ ist keine Zahl.")]
    [InlineData("[Fehlt]", "Die Formel verwendet die unbekannte Datenquelle „Fehlt“.")]
    [InlineData("", "Die Formel ist leer.")]
    [InlineData("1 $", "Unerwartetes Zeichen „$“ an Stelle 3 der Formel.")]
    public void Formelfehler_sind_uebersetzt(string expression, string expected) => Assert.Equal(expected, FormulaError(expression));

    [Fact]
    public void Formeln_haben_Grenzen_und_ein_Zeitlimit()
    {
        Assert.Contains("10000", FormulaError(new string('1', 10_001)), StringComparison.Ordinal);
        Assert.Contains("64", FormulaError(new string('(', 70) + "1" + new string(')', 70)), StringComparison.Ordinal);
        Assert.Contains("1000000", FormulaError("WIEDERHOLEN(\"x\"; 2000000)"), StringComparison.Ordinal);
        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();
        var many = string.Join(" + ", Enumerable.Repeat("1", 200));
        Assert.Equal("Die Formel hat zu lange gedauert und wurde abgebrochen.", FormulaEngine.Instance.Evaluate(many, new Dictionary<string, string>(), cancelled.Token).Error);
    }

    [Fact]
    public void Pruefen_liefert_Namen_und_Fehler()
    {
        var check = FormulaEngine.Instance.Check("WENN([A] > 1; B; [Datenbank.Feld])", ["A", "B", "Datenbank.Feld"]);
        Assert.True(check.IsValid);
        Assert.Equal(["A", "B", "Datenbank.Feld"], check.ReferencedNames);
        Assert.Equal("Die Formel verwendet die unbekannte Datenquelle „C“.", FormulaEngine.Instance.Check("[C]", ["A"]).Error);
        Assert.Equal("Falsche Zahl von Argumenten für WENN: IF(test; then; [else])", FormulaEngine.Instance.Check("WENN(1)", []).Error);
        Assert.Contains(FormulaEngine.Functions, f => f.Name == "LEFT" && f.GermanName == "LINKS" && f.Category == "text");
        Assert.True(FormulaEngine.IsTrue("WAHR"));
        Assert.True(FormulaEngine.IsTrue("2"));
        Assert.False(FormulaEngine.IsTrue("0"));
        Assert.False(FormulaEngine.IsTrue("nein"));
    }

    [Fact]
    public void Formel_als_Funktion_mit_Auftragszeit()
    {
        var doc = Doc("{F}", [new CounterVariable { Name = "Nr" }], new FormulaFunction { Name = "F", Expression = "TEXT(HEUTE(); \"yyyy\") & \"-\" & LINKSAUFFÜLLEN([Nr]; 3; \"0\")" });
        var engine = Engine(doc);
        Assert.Equal(["2026-001", "2026-002"], Values(engine, "F", 2));
        Assert.True(engine.DependsOnIndex);
        var broken = Doc("{F}", [], new FormulaFunction { Name = "F", Expression = "1/0" });
        Assert.Equal("Funktion „F“: Division durch null.", Assert.Single(Engine(broken).Validate()).Message);
    }

    [Fact]
    public void MaxiCode_Intelligent_Mail_und_HIBC_haben_eine_Auswertung_fuer_Druck_und_Barcode_Vorschau()
    {
        // Zusammenführung B6/B8: die Daten-Engine wertet MaxiCode und Intelligent Mail mit dem Baustein von B6 aus,
        // die Vorschau im Barcode-Editor (StructuredContent) mit der Auswertung von B8
        var maxi = new MaxiCodeFunction
        {
            Name = "M", PostalCode = "15238", PostalCodeExtension = "2802", CountryCode = "840", ServiceClass = "001", TrackingNumber = "1Z1",
        };
        Assert.Equal(Plakette.Core.Barcodes.Symbologies.StructuredContent.MaxiCode(maxi, s => s), Eval(maxi));
        var mail = new IntelligentMailFunction { Name = "I", BarcodeId = "00", ServiceType = "270", MailerId = "103502", SerialNumber = "016137309", RoutingCode = "" };
        Assert.Equal("00270103502016137309", Eval(mail));
        Assert.StartsWith("Funktion „M“:", Error(new MaxiCodeFunction { Name = "M", PostalCode = "1" }), StringComparison.Ordinal);
        var hibc = new HibcFunction { Name = "H", LabelerId = "A123", Product = "P1", UnitOfMeasure = "1", Date = "26365", DateFormat = HibcDateFormat.Yyjjj, Lot = "L7" };
        Assert.Equal(Eval(hibc), Plakette.Core.Barcodes.Symbologies.StructuredContent.Hibc(hibc, s => s));
    }
}
