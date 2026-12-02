// SPDX-License-Identifier: MIT
namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>Zeichensatz eines Bestandteils eines GS1-Element-Strings.</summary>
internal enum Gs1CharacterSet
{
    /// <summary>Nur Ziffern (N).</summary>
    Numeric,
    /// <summary>Zeichensatz 82 (X).</summary>
    Set82,
    /// <summary>Zeichensatz 39 (Y): Ziffern, Großbuchstaben, # - /.</summary>
    Set39,
    /// <summary>Zeichensatz 64 (Z): Base64url.</summary>
    Set64,
}

/// <summary>Ein Bestandteil der Daten eines Datenbezeichners, z. B. „N14“ oder „X..20“.</summary>
/// <param name="Set">Zeichensatz.</param>
/// <param name="Min">Mindestlänge (bei optionalen Bestandteilen 0).</param>
/// <param name="Max">Höchstlänge.</param>
internal readonly record struct Gs1Part(Gs1CharacterSet Set, int Min, int Max);

/// <summary>Was an den Daten eines Datenbezeichners zusätzlich zu prüfen ist.</summary>
[Flags]
internal enum Gs1Check
{
    /// <summary>Nichts.</summary>
    None = 0,
    /// <summary>Der erste Bestandteil endet mit einer Prüfziffer (Modulo 10).</summary>
    CheckDigit = 1,
    /// <summary>Der erste Bestandteil ist ein Datum JJMMTT (Tag 00 erlaubt bei (11)–(17)).</summary>
    Date = 2,
    /// <summary>Der erste Bestandteil ist Datum und Uhrzeit JJMMTTHHMM.</summary>
    DateTime = 4,
    /// <summary>Der Datenbezeichner hat eine Dezimalstelle als letzte Ziffer (31nn …).</summary>
    Decimal = 8,
}

/// <summary>Ein Datenbezeichner (Application Identifier) des Katalogs.</summary>
/// <param name="Ai">Der Datenbezeichner, z. B. „01“, „3103“ (bei Familien die erste Nummer).</param>
/// <param name="Title">Datenbezeichnung nach GS1 (feste englische Kurzform, z. B. „GTIN“, „BATCH/LOT“).</param>
/// <param name="Format">Format nach GS1-Schreibweise, z. B. „N14“, „X..20“, „N13+X..17“.</param>
/// <param name="Parts">Die Bestandteile.</param>
/// <param name="Checks">Zusätzliche Prüfungen.</param>
internal sealed record Gs1Ai(string Ai, string Title, string Format, Gs1Part[] Parts, Gs1Check Checks)
{
    /// <summary>Kleinste Länge der Daten.</summary>
    public int MinLength => Parts.Sum(p => p.Min);

    /// <summary>Größte Länge der Daten.</summary>
    public int MaxLength => Parts.Sum(p => p.Max);

    /// <summary>Feste Länge (alle Bestandteile fest).</summary>
    public bool FixedLength => Parts.All(p => p.Min == p.Max);
}

/// <summary>
/// Katalog der GS1-Datenbezeichner (GS1 General Specifications, Abschnitt 3.2): Format, Prüfziffer, Datum. Dient der
/// Prüfung von Element-Strings, dem GS1-Assistenten und GS1 Digital Link. Datenbezeichner außerhalb des Katalogs prüft
/// die Bibliothek (zxing-cpp/zint) beim Kodieren.
/// </summary>
internal static class Gs1Catalog
{
    private static readonly Dictionary<string, Gs1Ai> s_entries = Build();

    /// <summary>Alle Einträge, nach Datenbezeichner sortiert (Familien wie 310n mit n = 0 … 5 einzeln).</summary>
    public static IReadOnlyList<Gs1Ai> All { get; } = [.. s_entries.Values.OrderBy(e => e.Ai, StringComparer.Ordinal)];

    /// <summary>Der Eintrag zu einem Datenbezeichner, sonst null.</summary>
    public static Gs1Ai? Find(string ai) => s_entries.GetValueOrDefault(ai);

    /// <summary>
    /// Primärschlüssel von GS1 Digital Link mit ihren Schlüsselqualifikatoren in der vorgeschriebenen Reihenfolge
    /// (GS1 Digital Link Standard: URI Syntax, Tabelle der Schlüssel).
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> DigitalLinkKeys { get; } = new Dictionary<string, string[]>(StringComparer.Ordinal)
    {
        ["01"] = ["22", "10", "21"],
        ["8006"] = ["22", "10", "21"],
        ["8013"] = ["7040"],
        ["8010"] = ["8011"],
        ["414"] = ["254", "7040"],
        ["415"] = ["8020"],
        ["417"] = ["7040"],
        ["8017"] = ["8019"],
        ["8018"] = ["8019"],
        ["00"] = [],
        ["253"] = [],
        ["255"] = [],
        ["401"] = [],
        ["402"] = [],
        ["8003"] = [],
        ["8004"] = ["7040"],
    };

    private static Dictionary<string, Gs1Ai> Build()
    {
        var d = new Dictionary<string, Gs1Ai>(StringComparer.Ordinal);
        void Add(string ai, string title, string format, Gs1Check checks = Gs1Check.None) => d[ai] = new Gs1Ai(ai, title, format, Parse(format), checks);

        Add("00", "SSCC", "N18", Gs1Check.CheckDigit);
        Add("01", "GTIN", "N14", Gs1Check.CheckDigit);
        Add("02", "CONTENT", "N14", Gs1Check.CheckDigit);
        Add("03", "MTO GTIN", "N14", Gs1Check.CheckDigit);
        Add("10", "BATCH/LOT", "X..20");
        Add("11", "PROD DATE", "N6", Gs1Check.Date);
        Add("12", "DUE DATE", "N6", Gs1Check.Date);
        Add("13", "PACK DATE", "N6", Gs1Check.Date);
        Add("15", "BEST BEFORE or BEST BY", "N6", Gs1Check.Date);
        Add("16", "SELL BY", "N6", Gs1Check.Date);
        Add("17", "USE BY or EXPIRY", "N6", Gs1Check.Date);
        Add("20", "VARIANT", "N2");
        Add("21", "SERIAL", "X..20");
        Add("22", "CPV", "X..20");
        Add("235", "TPX", "X..28");
        Add("240", "ADDITIONAL ID", "X..30");
        Add("241", "CUST. PART No.", "X..30");
        Add("242", "MTO VARIANT", "N..6");
        Add("243", "PCN", "X..20");
        Add("250", "SECONDARY SERIAL", "X..30");
        Add("251", "REF. TO SOURCE", "X..30");
        Add("253", "GDTI", "N13+X..17", Gs1Check.CheckDigit);
        Add("254", "GLN EXTENSION COMPONENT", "X..20");
        Add("255", "GCN", "N13+N..12", Gs1Check.CheckDigit);
        Add("30", "VAR. COUNT", "N..8");
        Add("37", "COUNT", "N..8");

        // Maße und Mengen mit Dezimalstelle: 31nn … 36nn, n = Zahl der Nachkommastellen 0 … 5
        string[] measures =
        [
            "310:NET WEIGHT (kg)", "311:LENGTH (m)", "312:WIDTH (m)", "313:HEIGHT (m)", "314:AREA (m2)", "315:NET VOLUME (l)",
            "316:NET VOLUME (m3)", "320:NET WEIGHT (lb)", "321:LENGTH (in)", "322:LENGTH (ft)", "323:LENGTH (yd)", "324:WIDTH (in)",
            "325:WIDTH (ft)", "326:WIDTH (yd)", "327:HEIGHT (in)", "328:HEIGHT (ft)", "329:HEIGHT (yd)", "330:GROSS WEIGHT (kg)",
            "331:LENGTH (m), log", "332:WIDTH (m), log", "333:HEIGHT (m), log", "334:AREA (m2), log", "335:VOLUME (l), log",
            "336:VOLUME (m3), log", "337:KG PER m2", "340:GROSS WEIGHT (lb)", "341:LENGTH (in), log", "342:LENGTH (ft), log",
            "343:LENGTH (yd), log", "344:WIDTH (in), log", "345:WIDTH (ft), log", "346:WIDTH (yd), log", "347:HEIGHT (in), log",
            "348:HEIGHT (ft), log", "349:HEIGHT (yd), log", "350:AREA (in2)", "351:AREA (ft2)", "352:AREA (yd2)",
            "353:AREA (in2), log", "354:AREA (ft2), log", "355:AREA (yd2), log", "356:NET WEIGHT (troy oz)", "357:NET VOLUME (oz)",
            "360:NET VOLUME (qt)", "361:NET VOLUME (gal.)", "362:VOLUME (qt), log", "363:VOLUME (gal.), log", "364:VOLUME (in3)",
            "365:VOLUME (ft3)", "366:VOLUME (yd3)", "367:VOLUME (in3), log", "368:VOLUME (ft3), log", "369:VOLUME (yd3), log",
        ];
        foreach (var m in measures)
        {
            var (prefix, title) = (m[..3], m[4..]);
            for (int n = 0; n <= 5; n++) Add(prefix + n, title, "N6", Gs1Check.Decimal);
        }
        for (int n = 0; n <= 9; n++)
        {
            Add("390" + n, "AMOUNT", "N..15", Gs1Check.Decimal);
            Add("391" + n, "AMOUNT", "N3+N..15", Gs1Check.Decimal);
            Add("392" + n, "PRICE", "N..15", Gs1Check.Decimal);
            Add("393" + n, "PRICE", "N3+N..15", Gs1Check.Decimal);
        }
        for (int n = 0; n <= 3; n++) Add("394" + n, "PRCNT OFF", "N4", Gs1Check.Decimal);
        for (int n = 0; n <= 5; n++) Add("395" + n, "PRICE/UoM", "N6", Gs1Check.Decimal);

        Add("400", "ORDER NUMBER", "X..30");
        Add("401", "GINC", "X..30");
        Add("402", "GSIN", "N17", Gs1Check.CheckDigit);
        Add("403", "ROUTE", "X..30");
        Add("410", "SHIP TO LOC", "N13", Gs1Check.CheckDigit);
        Add("411", "BILL TO", "N13", Gs1Check.CheckDigit);
        Add("412", "PURCHASE FROM", "N13", Gs1Check.CheckDigit);
        Add("413", "SHIP FOR LOC", "N13", Gs1Check.CheckDigit);
        Add("414", "LOC No.", "N13", Gs1Check.CheckDigit);
        Add("415", "PAY TO", "N13", Gs1Check.CheckDigit);
        Add("416", "PROD/SERV LOC", "N13", Gs1Check.CheckDigit);
        Add("417", "PARTY", "N13", Gs1Check.CheckDigit);
        Add("420", "SHIP TO POST", "X..20");
        Add("421", "SHIP TO POST", "N3+X..9");
        Add("422", "ORIGIN", "N3");
        Add("423", "COUNTRY - INITIAL PROCESS", "N3+N..12");
        Add("424", "COUNTRY - PROCESS", "N3");
        Add("425", "COUNTRY - DISASSEMBLY", "N3+N..12");
        Add("426", "COUNTRY - FULL PROCESS", "N3");
        Add("427", "ORIGIN SUBDIVISION", "X..3");
        Add("4300", "SHIP TO COMP", "X..35");
        Add("4301", "SHIP TO NAME", "X..35");
        Add("4302", "SHIP TO ADD1", "X..70");
        Add("4303", "SHIP TO ADD2", "X..70");
        Add("4304", "SHIP TO SUB", "X..70");
        Add("4305", "SHIP TO LOC", "X..70");
        Add("4306", "SHIP TO REG", "X..70");
        Add("4307", "SHIP TO COUNTRY", "X2");
        Add("4308", "SHIP TO PHONE", "X..30");
        Add("4309", "SHIP TO GEO", "N20");
        Add("4310", "RTN TO COMP", "X..35");
        Add("4311", "RTN TO NAME", "X..35");
        Add("4312", "RTN TO ADD1", "X..70");
        Add("4313", "RTN TO ADD2", "X..70");
        Add("4314", "RTN TO SUB", "X..70");
        Add("4315", "RTN TO LOC", "X..70");
        Add("4316", "RTN TO REG", "X..70");
        Add("4317", "RTN TO COUNTRY", "X2");
        Add("4318", "RTN TO POST", "X..20");
        Add("4319", "RTN TO PHONE", "X..30");
        Add("4320", "SRV DESCRIPTION", "X..35");
        Add("4321", "DANGEROUS GOODS", "N1");
        Add("4322", "AUTH LEAVE", "N1");
        Add("4323", "SIG REQUIRED", "N1");
        Add("4324", "NBEF DEL DT", "N10", Gs1Check.DateTime);
        Add("4325", "NAFT DEL DT", "N10", Gs1Check.DateTime);
        Add("4326", "REL DATE", "N6", Gs1Check.Date);
        Add("7001", "NSN", "N13");
        Add("7002", "MEAT CUT", "X..30");
        Add("7003", "EXPIRY TIME", "N10", Gs1Check.DateTime);
        Add("7004", "ACTIVE POTENCY", "N..4");
        Add("7005", "CATCH AREA", "X..12");
        Add("7006", "FIRST FREEZE DATE", "N6", Gs1Check.Date);
        Add("7007", "HARVEST DATE", "N6+N..6", Gs1Check.Date);
        Add("7008", "AQUATIC SPECIES", "X..3");
        Add("7009", "FISHING GEAR TYPE", "X..10");
        Add("7010", "PROD METHOD", "X..2");
        Add("7011", "TEST BY DATE", "N6+N..4", Gs1Check.Date);
        Add("7020", "REFURB LOT", "X..20");
        Add("7021", "FUNC STAT", "X..20");
        Add("7022", "REV STAT", "X..20");
        Add("7023", "GIAI - ASSEMBLY", "X..30");
        for (int n = 0; n <= 9; n++) Add("703" + n, "PROCESSOR # " + n, "N3+X..27");
        Add("7040", "UIC+EXT", "N1+X3");
        for (int n = 0; n <= 6; n++) Add("71" + n, "NHRN", "X..20");
        Add("7240", "PROTOCOL", "X..20");
        Add("8001", "DIMENSIONS", "N14");
        Add("8002", "CMT No.", "X..20");
        Add("8003", "GRAI", "N14+X..16", Gs1Check.CheckDigit);
        Add("8004", "GIAI", "X..30");
        Add("8005", "PRICE PER UNIT", "N6");
        Add("8006", "ITIP", "N14+N2+N2", Gs1Check.CheckDigit);
        Add("8007", "IBAN", "X..34");
        Add("8008", "PROD TIME", "N8+N..4");
        Add("8009", "OPTSEN", "X..50");
        Add("8010", "CPID", "Y..30");
        Add("8011", "CPID SERIAL", "N..12");
        Add("8012", "VERSION", "X..20");
        Add("8013", "GMN", "X..25");
        Add("8017", "GSRN - PROVIDER", "N18", Gs1Check.CheckDigit);
        Add("8018", "GSRN - RECIPIENT", "N18", Gs1Check.CheckDigit);
        Add("8019", "SRIN", "N..10");
        Add("8020", "REF No.", "X..25");
        Add("8026", "ITIP CONTENT", "N14+N2+N2", Gs1Check.CheckDigit);
        Add("8030", "DIGSIG", "Z..90");
        Add("8110", "COUPON", "X..70");
        Add("8111", "POINTS", "N4");
        Add("8112", "COUPON", "X..70");
        Add("8200", "PRODUCT URL", "X..70");
        Add("90", "INTERNAL", "X..30");
        for (int n = 1; n <= 9; n++) Add("9" + n, "INTERNAL", "X..90");
        return d;
    }

    /// <summary>„N13+X..17“ → Bestandteile; „..“ = variable Länge 1 … n (ab dem zweiten Bestandteil 0 … n).</summary>
    private static Gs1Part[] Parse(string format)
    {
        var parts = new List<Gs1Part>();
        foreach (var token in format.Split('+'))
        {
            var set = token[0] switch
            {
                'N' => Gs1CharacterSet.Numeric,
                'Y' => Gs1CharacterSet.Set39,
                'Z' => Gs1CharacterSet.Set64,
                _ => Gs1CharacterSet.Set82,
            };
            bool variable = token.Length > 2 && token[1] == '.';
            int length = int.Parse(variable ? token[3..] : token[1..], System.Globalization.CultureInfo.InvariantCulture);
            int min = variable ? (parts.Count == 0 ? 1 : 0) : length;
            parts.Add(new Gs1Part(set, min, length));
        }
        return [.. parts];
    }
}
