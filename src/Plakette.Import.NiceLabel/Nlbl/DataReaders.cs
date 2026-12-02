// SPDX-License-Identifier: MIT
using System.Xml.Linq;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Xml;

namespace Plakette.Import.NiceLabel.Nlbl;

/// <summary>Liest Werte, Datenwerte, Variablen, Funktionen und Datenbanken.</summary>
internal static class DataReaders
{
    /// <summary>Zeichenvorräte.</summary>
    private static readonly Dictionary<Guid, string> DataFormats = new()
    {
        [Guid.Parse("395096B3-2C51-4f9b-9891-5AF6D1A4EE6A")] = "Numeric",
        [Guid.Parse("68AD7DC4-217C-48f0-8BDF-F59F2CDBDAF0")] = "Alphanumeric",
        [Guid.Parse("936E0258-7131-42aa-93F1-6DBAA26FDF8D")] = "Letters",
        [Guid.Parse("3260F24C-617B-4950-9B8B-948122CD9F93")] = "Ascii7Bit",
        [Guid.Parse("93D38E1E-2708-489a-9CEB-AD0EB3F52DF7")] = "Hexadecimal",
        [Guid.Parse("0D2D9D11-FA14-4196-B0D2-EF333E6BC901")] = "DigitsAndCapitals",
        [Guid.Parse("F0E60970-1A05-4d46-ADD1-6708AD4038CA")] = "Custom",
        [Guid.Parse("DB7A3F6B-54F9-437c-8A6D-F76A5D0473D4")] = "Code39",
        [Guid.Parse("DF13ED6F-06DA-4ADC-ACC9-9C7DF620D2F5")] = "Codabar",
        [Guid.Parse("85197C59-FB33-4A5E-A5F7-A8FACCD7A4AE")] = "Interleaved2of5",
        [Guid.Parse("9E3435B3-E171-4BD0-BEBD-FA48BEE02C86")] = "NumericField",
        [Guid.Parse("C15A000A-0700-4b02-ABB8-3350757CF652")] = "Smart",
    };

    /// <summary>Name eines Zeichenvorrats oder null.</summary>
    internal static string? DataFormatName(Guid? id) => id is { } g && DataFormats.TryGetValue(g, out var n) ? n : null;

    // ------------------------------------------------------------ Werte

    /// <summary>Liest ein <c>Contents</c>-Objekt.</summary>
    internal static Contents? ReadContents(ReadContext ctx, XElement? e, string subject)
    {
        if (e is null) return null;
        ctx.CountItem();
        var type = (string?)e.Attribute("Type") ?? "StringContents";
        var r = new NlReader(ctx, e, Schema.HasType(type) && type.EndsWith("Contents", StringComparison.Ordinal) ? type : "~Contents");
        Contents c;
        switch (r.Type)
        {
            case "StringContents":
                c = new StringContents { StringValue = r.StrOrEmpty("StringValue") };
                break;
            case "MaskedStringContents":
                c = new MaskedStringContents { NonMaskedValue = r.Str("NonMaskedValue") };
                break;
            case "DateTimeContents":
                var dt = new DateTimeContents();
                ReadDateTimeBase(ctx, r, dt);
                dt.DateTimeValue = r.OaDate("DateTimeValue", out var raw);
                dt.DateTimeValueOa = raw;
                c = dt;
                break;
            case "SystemDateTimeContents":
                var sdt = new SystemDateTimeContents();
                ReadDateTimeBase(ctx, r, sdt);
                c = sdt;
                break;
            case "DoubleContents":
                c = new DoubleContents
                {
                    DoubleValue = r.Dbl("DoubleValue"),
                    InputFormatInfo = ReadNumberFormat(r.Obj("InputFormatInfo", "NumberFormatInfoWrapper"), subject),
                    OutputFormatInfo = ReadNumberFormat(r.Obj("OutputFormatInfo", "NumberFormatInfoWrapper"), subject),
                };
                break;
            case "IntegerContents":
                c = new IntegerContents { Int32Value = r.Int("Int32Value") };
                break;
            case "PickListContents":
                c = new PickListContents
                {
                    SelectedValue = r.Str("SelectedValue"),
                    Values = r.List("Values").Select(ctx.DecodeText).ToList(),
                };
                break;
            case "BinaryContents":
                var blob = r.Bytes("Base64StringValue");
                c = new BinaryContents { Value = blob };
                break;
            default:
                ctx.Report.Missing(ReportCategory.Eigenschaft, subject, $"unbekannter Werttyp „{type}“, roh mitgeführt", ctx.Locate(e), "source.contents.unknown", type);
                return new UnknownContents { TypeName = type, Raw = ctx.Raw(e) };
        }
        c.UserValue = r.Str("UserValue");
        c.Culture = r.Int("Culture");
        r.Finish(null, subject);
        return c;
    }

    private static void ReadDateTimeBase(ReadContext ctx, NlReader r, DateTimeContentsBase c)
    {
        c.InputFormat = r.Str("InputFormat");
        c.OutputFormat = r.Str("OutputFormat");
        c.DisplayType = r.Enum<DateTimeDisplayType>("DisplayType");
        c.UsageType = r.Enum<DeviceObjectsUsageType>("UsageType");
        c.IsPrinterClock = r.Bool("IsPrinterClock");
        c.PrinterClockFormat = r.Str("PrinterClockFormat");
        c.PrinterClockPreview = r.Str("PrinterClockPreview");
        var o = r.Obj("Offset", "DateTimeOffsets");
        if (o is not null)
        {
            c.Offset = new DateTimeOffsets
            {
                Years = o.Int("Years"), Months = o.Int("Months"), Days = o.Int("Days"),
                Hours = o.Int("Hours"), Minutes = o.Int("Minutes"), Seconds = o.Int("Seconds"),
            };
            o.Finish(null, "Datumsversatz");
        }
        _ = ctx;
    }

    private static NumberFormat? ReadNumberFormat(NlReader? r, string subject)
    {
        if (r is null) return null;
        var f = new NumberFormat
        {
            DecimalSeparator = r.Str("DecimalSeparator"),
            DecimalDigits = r.IntOrNull("DecimalDigits"),
            AutoDecimalDigits = r.BoolOrNull("AutoDecimalDigits"),
            GroupSeparator = r.Str("GroupSeparator"),
            UseGroupSeparator = r.BoolOrNull("UseGroupSeparator"),
            CurrencySymbol = r.Str("CurrencySymbol"),
            CurrencyPositivePattern = r.IntOrNull("CurrencyPositivePattern"),
            CurrencyNegativePattern = r.IntOrNull("CurrencyNegativePattern"),
        };
        r.Finish(null, subject + ": Zahlenformat");
        return f;
    }

    /// <summary>Liest einen <c>DataValue</c> bzw. <c>ExtendedDataValue</c>.</summary>
    internal static DataValue? ReadDataValue(ReadContext ctx, XElement? e, string subject)
    {
        if (e is null) return null;
        var type = (string?)e.Attribute("Type");
        var r = new NlReader(ctx, e, type == "ExtendedDataValue" ? "ExtendedDataValue" : "DataValue");
        var dv = new DataValue
        {
            Fixed = ReadContents(ctx, r.Child("FixedValue"), subject),
            Source = r.Ref("DataSourceReference", subject),
        };
        if (r.Type == "ExtendedDataValue")
        {
            var refs = r.List("DataSourceReferences").Select(x => NlReader.RefFrom(ctx, x, subject)).OfType<Ref>().ToList();
            if (refs.Count > 0) dv.Sources = refs;
        }
        r.Finish(null, subject);
        return dv;
    }

    /// <summary>Text eines festen Werts.</summary>
    internal static string? TextOf(Contents? c) => c switch
    {
        StringContents s => s.StringValue,
        MaskedStringContents m => m.NonMaskedValue,
        IntegerContents i => i.Int32Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        DoubleContents d => d.DoubleValue.ToString(System.Globalization.CultureInfo.InvariantCulture),
        null => null,
        _ => c.UserValue,
    };

    // ------------------------------------------------------------ gemeinsame Felder

    /// <summary>Liest die Felder von <c>AbstractSolutionItem</c> und <c>ISolutionDataSource</c>.</summary>
    internal static void ReadDataSourceBase(ReadContext ctx, NlReader r, DataSourceBase t, string subject)
    {
        t.TypeName = (string?)r.Element.Attribute("Type") ?? r.Type;
        t.Id = r.GuidOrNull("Id") ?? Guid.Empty;
        t.Name = r.StrOrEmpty("Name");
        t.Description = r.Str("Description");
        t.SampleValue = ReadContents(ctx, r.Child("SampleValue"), subject);
        t.IsSampleValueAutoGenerated = r.Bool("IsSampleValueAutoGenerated");
        t.DataSourceReference = r.Ref("DataSourceReference", subject);
        t.FormatId = r.GuidOrNull("FormatId");
        t.FormatName = DataFormatName(t.FormatId);
        t.AllowedCharactersForCustomFormat = r.Str("AllowedCharactersForCustomFormat");
        var cons = r.Obj("Constraints", "DataSourceConstraints");
        if (cons is not null)
        {
            t.Constraints = new Constraints
            {
                Length = cons.Int("Length"), MinLength = cons.Int("MinLength"),
                FixedLength = cons.Bool("FixedLength"), IsRequired = cons.Bool("IsRequired"),
            };
            cons.Finish(null, subject + ": Längenregeln");
        }
        var hasMask = r.Bool("HasMaskedContents");
        var mask = r.Str("ContentsMask");
        var maskValue = r.Str("MaskValue");
        if (hasMask || mask is not null)
            t.Mask = new ContentMask { HasMaskedContents = hasMask, ContentsMask = mask, MaskValue = string.IsNullOrEmpty(maskValue) ? "*" : maskValue };
        t.IsOverloaded = r.Bool("IsOverloaded");
        var actions = r.List("Actions");
        if (actions.Count > 0)
        {
            t.Actions = actions.Select(a => ctx.FormStructure(a)).ToList();
            ctx.Report.Approx(ReportCategory.Skript, subject, "Aktionen bei Wertänderung nur als Struktur übernommen, nicht ausgeführt", r.Location());
        }
    }

    // ------------------------------------------------------------ Katalog

    /// <summary>Liest Variablen, Funktionen, Datenbanken und Sonderlisten eines Containers.</summary>
    internal static void ReadCatalog(ReadContext ctx, NlReader r, DataSourceCatalog cat, List<RawElement>? unknownSink, Action<List<RawElement>> setUnknown)
    {
        foreach (var e in r.List("Variables")) cat.Variables.Add(ReadVariable(ctx, e));
        foreach (var e in r.List("Functions")) cat.Functions.Add(ReadFunction(ctx, e));
        foreach (var e in r.List("Databases"))
        {
            var db = ReadDatabase(ctx, e);
            if (db is not null) cat.Databases.Add(db);
        }
        foreach (var list in new[] { "PersistentVariables", "SpecialDataSources", "ExternalVariables", "SolutionInternalVariables" })
        {
            foreach (var e in r.List(list)) cat.Special.Add(ReadSpecial(ctx, e, list));
        }
        foreach (var list in new[] { "Filters", "SerialPorts" })
        {
            foreach (var e in r.List(list))
            {
                unknownSink ??= [];
                unknownSink.Add(ctx.Raw(e));
                ctx.Report.Missing(list == "Filters" ? ReportCategory.Datenbank : ReportCategory.Datei,
                    $"{list}: {(string?)e.Element("Name") ?? (string?)e.Attribute("Type") ?? "Eintrag"}",
                    list == "Filters" ? "globale Filter nur roh mitgeführt" : "serielle Schnittstelle (Waage/Scanner) nur roh mitgeführt",
                    ctx.Locate(e), list == "Filters" ? "source.filters" : "source.serialPorts", (string?)e.Element("Name") ?? (string?)e.Attribute("Type") ?? "");
            }
        }
        if (unknownSink is not null) setUnknown(unknownSink);
    }

    private static SpecialDataSource ReadSpecial(ReadContext ctx, XElement e, string list)
    {
        ctx.CountItem();
        var name = (string?)e.Element("Name") ?? "";
        var s = new SpecialDataSource
        {
            Collection = list,
            Id = Guid.TryParse((string?)e.Element("Id"), out var g) ? g : Guid.Empty,
            Name = name,
            TypeName = (string?)e.Attribute("Type") ?? "",
            Structure = ctx.Structure(e),
        };
        ctx.Register(s.Id, RefTargetKind.SpecialDataSource, name, e);
        ctx.Report.Approx(ReportCategory.Variable, $"{list}: „{name}“",
            "externe/globale/Spezial-Datenquelle als Struktur übernommen; Wert entsteht erst zur Laufzeit", ctx.Locate(e));
        return s;
    }

    // ------------------------------------------------------------ Variablen

    internal static Variable ReadVariable(ReadContext ctx, XElement e)
    {
        ctx.CountItem();
        var r = new NlReader(ctx, e, "Variable");
        var v = new Variable();
        var subject = $"Variable „{(string?)e.Element("Name")}“";
        ReadDataSourceBase(ctx, r, v, subject);
        v.IsEnabled = r.Bool("IsEnabled");
        v.DefaultValue = ReadContents(ctx, r.Child("DefaultValue"), subject);
        v.HasMinimumValue = r.Bool("HasMinimumValue");
        v.MinimumValue = ReadContents(ctx, r.Child("MinimumValue"), subject);
        v.HasMaximumValue = r.Bool("HasMaximumValue");
        v.MaximumValue = ReadContents(ctx, r.Child("MaximumValue"), subject);
        v.PromptText = r.StrOrEmpty("PromptText");
        v.PromptOrder = r.Int("PromptOrder");
        v.IsNotPrompted = r.Bool("IsNotPrompted");
        v.IncrementType = r.Enum<IncrementType>("IncrementType");
        v.Step = r.Int("Step");
        v.Count = r.Int("Count");
        v.HasRolloverOnMinimumMaximumValue = r.Bool("HasRolloverOnMinimumMaximumValue");
        v.HasRolloverOnVariableChange = r.Bool("HasRolloverOnVariableChange");
        v.VariableChangeDataSourceReference = r.Ref("VariableChangeDataSourceReference", subject);
        v.HasRolloverOnDateChange = r.Bool("HasRolloverOnDateChange");
        v.DateRolloverChangeType = r.Enum<DateRolloverType>("DateRolloverChangeType");
        v.WeekRolloverChangeType = v.HasRolloverOnDateChange ? r.Int("WeekRolloverChangeType") : r.IntOrNullNoAssume("WeekRolloverChangeType") ?? 0;
        v.DayRolloverTime = r.Dbl("DayRolloverTime");
        v.DeviceInternalCounterType = v.IncrementType != IncrementType.None
            ? r.Enum<DeviceObjectsUsageType>("DeviceInternalCounterType")
            : r.EnumNoAssume<DeviceObjectsUsageType>("DeviceInternalCounterType");
        v.IsMultiline = r.Bool("IsMultiline");
        v.MultilineEnabled = r.Bool("MultilineEnabled");
        v.MultilineWordWrap = r.Bool("MultilineWordWrap");
        v.MultilineNumberOfLines = r.Int("MultilineNumberOfLines");
        v.MultilineLineLength = r.Int("MultilineLineLength");
        v.Prefix = r.Str("Prefix");
        v.Suffix = r.Str("Suffix");
        v.Padding = r.Enum<VariablePadding>("Padding");
        v.PaddingValue = r.Str("PaddingValue");
        v.IsDynamicValue = r.Bool("IsDynamicValue");
        var inf = r.Child("InternalFunction");
        if (inf is not null) v.InternalFunction = ctx.Structure(inf);
        v.IsZplScriptDefinitionEnabled = r.Bool("IsZplScriptDefinitionEnabled");
        v.ZplScriptDefinition = r.Str("ZplScriptDefinition");
        v.ZebraSpecialVariablesEnabled = r.Bool("ZebraSpecialVariablesEnabled");
        v.ZebraSpecialVariableType = r.Enum<ZebraSpecialVariableType>("ZebraSpecialVariableType");
        r.Consume("IsDeviceInternalCounter");
        v.Unknown = r.Finish(v.Unknown, subject);
        v.Kind = DeriveKind(v);

        ctx.Register(v.Id, RefTargetKind.Variable, v.Name, e);
        var loc = r.Location(v.Name);
        ctx.Report.Ok(ReportCategory.Variable, subject, $"übernommen ({KindText(v.Kind)})", loc);
        if (v.IsDynamicValue)
            ctx.Report.Approx(ReportCategory.Variable, subject, "„letzten Wert merken“ übernommen; der Wert selbst liegt in der .dvv-Datei neben dem Etikett und wird nicht gelesen", loc);
        if (v.IsZplScriptDefinitionEnabled || !string.IsNullOrEmpty(v.ZplScriptDefinition))
            ctx.Report.Approx(ReportCategory.Skript, subject, "eigener ZPL-Schnipsel als Text übernommen, nicht ausgeführt", loc);
        if (v.InternalFunction is not null)
            ctx.Report.Approx(ReportCategory.Funktion, subject, "eingebettete Funktion nur als Struktur übernommen", loc);
        return v;
    }

    private static VariableType DeriveKind(Variable v)
    {
        if (v.IncrementType != IncrementType.None) return VariableType.Counter;
        return v.DefaultValue switch
        {
            SystemDateTimeContents s => s.DisplayType == DateTimeDisplayType.Time ? VariableType.CurrentTime : VariableType.CurrentDate,
            DateTimeContents d => d.DisplayType == DateTimeDisplayType.Time ? VariableType.Time : VariableType.Date,
            DoubleContents d => string.IsNullOrEmpty(d.OutputFormatInfo?.CurrencySymbol ?? d.InputFormatInfo?.CurrencySymbol) ? VariableType.Double : VariableType.Currency,
            PickListContents => VariableType.PickList,
            _ => VariableType.String,
        };
    }

    private static string KindText(VariableType k) => k switch
    {
        VariableType.Counter => "Zähler",
        VariableType.CurrentDate => "aktuelles Datum",
        VariableType.CurrentTime => "aktuelle Uhrzeit",
        VariableType.Date => "Datum",
        VariableType.Time => "Uhrzeit",
        VariableType.Double => "Gleitkomma",
        VariableType.Currency => "Währung",
        VariableType.PickList => "Auswahlliste",
        _ => "Text",
    };

    // ------------------------------------------------------------ Funktionen

    internal static FunctionBase ReadFunction(ReadContext ctx, XElement e)
    {
        ctx.CountItem();
        var type = (string?)e.Attribute("Type") ?? "";
        var name = (string?)e.Element("Name") ?? "";
        var subject = $"Funktion „{name}“ ({type})";
        var known = type is "ConcatenateFunction" or "GS1128Function" or "ExecuteScriptFunction" or "SubsetFunction"
            or "DateAddFunction" or "LinearFunction" or "LinkToFileFunction";
        var r = new NlReader(ctx, e, known ? type : "~Function");
        FunctionBase f = type switch
        {
            "ConcatenateFunction" => new ConcatenateFunction(),
            "GS1128Function" => new GS1128Function(),
            "ExecuteScriptFunction" => new ScriptFunction(),
            "SubsetFunction" => new SubsetFunction(),
            "DateAddFunction" => new DateAddFunction(),
            "LinearFunction" => new LinearFunction(),
            "LinkToFileFunction" => new LinkToFileFunction(),
            _ => new GenericFunction(),
        };
        ReadDataSourceBase(ctx, r, f, subject);
        f.OutputFormat = r.Str("OutputFormat");
        f.IsPrivate = r.Bool("IsPrivate");
        f.InputDataSourceReferences = r.List("InputDataSourceReferences").Select(x => NlReader.RefFrom(ctx, x, subject)).OfType<Ref>().ToList();
        var single = r.Ref("InputDataSourceReference", subject);
        if (single is not null) f.InputDataSourceReferences.Insert(0, single);
        var loc = r.Location(name);

        switch (f)
        {
            case ConcatenateFunction c:
                c.Separator = r.StrOrEmpty("Separator");
                c.IgnoreEmptyValues = r.Bool("IgnoreEmptyValues");
                c.DataValues = r.List("DataValues").Select(x => ReadDataValue(ctx, x, subject)).OfType<DataValue>().ToList();
                ctx.Report.Ok(ReportCategory.Funktion, subject, $"übernommen ({c.DataValues.Count} Werte)", loc);
                break;
            case GS1128Function g:
                g.LeftSeparator = r.Str("LeftSeparator") ?? "(";
                g.RightSeparator = r.Str("RightSeparator") ?? ")";
                g.OutputFunctionReference = r.Ref("OutputFunctionReference", subject);
                foreach (var x in r.List("DataValues"))
                {
                    var dr = new NlReader(ctx, x, "GS1128DataValue");
                    var gv = new GS1128DataValue
                    {
                        ApplicationIdentifierId = dr.Int("ApplicationIdentifierId"),
                        Multiplier = dr.Int("Multiplier"),
                        AutoCheckDigitCalculation = dr.Bool("AutoCheckDigitCalculation"),
                        Value = new DataValue
                        {
                            Source = dr.Ref("DataSourceReference", subject),
                            Fixed = ReadContents(ctx, dr.Child("FixedValue"), subject),
                        },
                    };
                    var parts = dr.List("DataValueParts");
                    if (parts.Count > 0) gv.DataValueParts = parts.Select(ctx.Structure).ToList();
                    dr.Finish(null, subject);
                    g.DataValues.Add(gv);
                }
                ctx.Report.Ok(ReportCategory.Funktion, subject,
                    $"übernommen ({g.DataValues.Count} Anwendungsbezeichner; Nummern sind Katalog-Ids des Originals)", loc);
                break;
            case ScriptFunction s:
                s.ScriptType = r.Enum<ScriptType>("ScriptType");
                s.IsExpression = r.Bool("IsExpression");
                var withRefs = r.Str("ScriptWithReferences");
                var old = r.Str("Script");
                s.Script = withRefs ?? old;
                ctx.Report.Approx(ReportCategory.Skript, subject,
                    $"{(s.IsExpression ? "Ausdruck" : "Skript")} ({s.ScriptType}) als Text übernommen, nicht ausgeführt; in Plakette als Formel nachbauen", loc);
                break;
            case SubsetFunction sub:
                sub.Delimited = r.Bool("Delimited");
                sub.Offset = r.Int("Offset");
                sub.SubstringLength = r.Int("SubstringLength");
                sub.Delimiter = r.Str("Delimiter") ?? ",";
                sub.Separator = r.Str("Separator");
                sub.FieldNumber = r.Int("FieldNumber");
                ctx.Report.Ok(ReportCategory.Funktion, subject, "übernommen", loc);
                break;
            case DateAddFunction da:
                da.Day = ReadDataValue(ctx, r.Child("Day"), subject);
                da.Month = ReadDataValue(ctx, r.Child("Month"), subject);
                da.Year = ReadDataValue(ctx, r.Child("Year"), subject);
                ctx.Report.Ok(ReportCategory.Funktion, subject, "übernommen", loc);
                break;
            case LinearFunction lf:
                lf.Mode = r.Enum<LinearMode>("Mode");
                lf.Multiplier = r.Dbl("Multiplier");
                lf.Addition = r.Dbl("Addition");
                lf.OutputFormatInfo = ReadNumberFormat(r.Obj("OutputFormatInfo", "NumberFormatInfoWrapper"), subject);
                ctx.Report.Ok(ReportCategory.Funktion, subject, "übernommen", loc);
                break;
            case LinkToFileFunction lt:
                lt.FileName = ReadDataValue(ctx, r.Child("FileName"), subject);
                lt.Encoding = r.Enum<FileEncoding>("Encoding");
                ctx.Report.Approx(ReportCategory.Funktion, subject, "übernommen; die verknüpfte Datei wird beim Import nicht gelesen", loc);
                break;
            case GenericFunction gf:
                foreach (var x in r.TakeRemaining())
                {
                    var xt = (string?)x.Attribute("Type");
                    if (xt is "DataValue" or "ExtendedDataValue")
                        gf.DataParameters[x.Name.LocalName] = ReadDataValue(ctx, x, subject)!;
                    else if (xt is not null && xt.EndsWith("Reference", StringComparison.Ordinal))
                        gf.DataParameters[x.Name.LocalName] = new DataValue { Source = NlReader.RefFrom(ctx, x, subject) };
                    else if (!x.HasElements && xt is null)
                        gf.Parameters[x.Name.LocalName] = ctx.Scrubber.Scrub(ctx.DecodeText(x));
                    else
                        gf.Structures.Add(ctx.Structure(x));
                }
                ctx.Report.Approx(ReportCategory.Funktion, subject,
                    "als Parameterliste übernommen; die Auswertung muss in Plakette nachgebaut werden", loc);
                break;
        }
        f.Unknown = r.Finish(f.Unknown, subject);
        ctx.Register(f.Id, RefTargetKind.Function, f.Name, e);
        return f;
    }

    // ------------------------------------------------------------ Datenbanken

    internal static Database? ReadDatabase(ReadContext ctx, XElement e)
    {
        ctx.CountItem();
        var type = (string?)e.Attribute("Type") ?? "";
        var name = (string?)e.Element("Name") ?? "";
        var subject = $"Datenbank „{name}“ ({type})";
        if (!(type is "CSV" or "OleDb" or "Odbc" or "MSSql" or "MySql" or "Oracle"))
        {
            ctx.Report.Missing(ReportCategory.Datenbank, subject, "unbekannter Datenbanktyp, roh mitgeführt", ctx.Locate(e));
            return new Database { TypeName = type, Name = name, Unknown = [ctx.Raw(e)] };
        }
        var r = new NlReader(ctx, e, type);
        var db = new Database
        {
            TypeName = type,
            Id = r.GuidOrNull("Id") ?? Guid.Empty,
            Name = r.StrOrEmpty("Name"),
            Description = r.Str("Description"),
            DatabaseType = r.EnumOrNull<DatabaseType>("DatabaseType"),
        };
        r.Consume("SampleValue", "IsSampleValueAutoGenerated");
        var loc = r.Location(db.Name);
        if (type == "CSV")
        {
            db.DatabaseType ??= Model.DatabaseType.Csv;
            db.FileName = r.Str("FileName");
            db.FileEncoding = r.Enum<FileEncoding>("FileEncoding");
        }
        else
        {
            db.ServerName = r.Str("ServerName");
            db.DatabaseName = r.Str("DatabaseName");
            db.Driver = r.Str("Driver");
            db.Username = r.Str("Username");
            db.HadEncryptedConnectionString = r.Has("ConnectionString");
            db.HadEncryptedPassword = r.Has("Password");
            db.HadLegacyConnectionString = r.Has("LegacyConnectionString");
            db.FileName = db.ServerName;
        }
        ctx.Register(db.Id, RefTargetKind.Database, db.Name, e);
        foreach (var x in r.List("DataSetCollection")) db.DataSets.Add(ReadDataSet(ctx, x, subject));
        db.Unknown = r.Finish(db.Unknown, subject);

        ctx.Report.Ok(ReportCategory.Datenbank, subject,
            $"Typ, Datei/Server, {db.DataSets.Count} Tabelle(n) und {db.DataSets.Sum(d => d.Fields.Count)} Feld(er) übernommen", loc);
        if (db.HadEncryptedConnectionString || db.HadEncryptedPassword)
        {
            db.Reconnect = new ReconnectHint
            {
                Type = db.DatabaseType?.ToString() ?? type,
                FileName = db.FileName,
                Tables = db.DataSets.Select(d => d.TableName ?? d.Name).ToList(),
            };
            ctx.Report.Missing(ReportCategory.Sicherheit, subject,
                (db.HadEncryptedConnectionString ? "Verbindungszeichenfolge" : "Passwort") +
                " ist verschlüsselt und wird bewusst nicht entschlüsselt: Verbindung bitte neu eingeben (Typ, Datei und Tabellen sind vorbelegt)", loc);
        }
        if (db.HadLegacyConnectionString)
            ctx.Report.Missing(ReportCategory.Sicherheit, subject, "alte Verbindungszeichenfolge nicht übernommen (kann Zugangsdaten enthalten)", loc);
        return db;
    }

    private static DataSet ReadDataSet(ReadContext ctx, XElement e, string dbSubject)
    {
        ctx.CountItem();
        var type = (string?)e.Attribute("Type") ?? "";
        var r = new NlReader(ctx, e, type is "OleDBDatabaseDataSet" or "CsvDatabaseDataSet" ? type : "~DataSet");
        var ds = new DataSet
        {
            TypeName = type,
            Id = r.GuidOrNull("Id") ?? Guid.Empty,
            Name = r.StrOrEmpty("Name"),
        };
        var subject = $"{dbSubject}, Tabelle „{ds.Name}“";
        r.Consume("SampleValue", "IsSampleValueAutoGenerated", "Description");
        ctx.Register(ds.Id, RefTargetKind.DataSet, ds.Name, e);
        if (r.Type == "OleDBDatabaseDataSet")
        {
            ds.SchemaName = r.Str("SchemaName");
            ds.TableName = r.Str("TableName");
            ds.CustomSql = r.Str("CustomSql");
            ds.IsCustomSql = r.Bool("IsCustomSql");
            var sqlSources = r.List("CustomSqlDataSources");
            if (ds.IsCustomSql)
                ctx.Report.Approx(ReportCategory.Datenbank, subject,
                    $"eigenes SQL als Text übernommen, nicht ausgeführt{(sqlSources.Count > 0 ? $" ({sqlSources.Count} Parameter)" : "")}", r.Location());
        }
        else if (r.Type == "CsvDatabaseDataSet")
        {
            ds.Delimited = r.Bool("Delimited");
            ds.Separator = r.Str("Separator");
            ds.TextQualifier = r.Str("TextQualifier");
            ds.HasHeaderRow = r.Bool("HasHeaderRow");
            ds.RowIndex = r.Int("RowIndex");
        }
        ds.IsReadOnly = r.Bool("IsReadOnly");
        ds.IsFilterEnabled = r.Bool("IsFilterEnabled");
        ds.Filters = r.List("FilterCollection").Select(ctx.Structure).ToList();
        ds.Sorting = r.List("SortingCollection").Select(ctx.Structure).ToList();
        if (ds.Filters.Count > 0 || ds.Sorting.Count > 0)
            ctx.Report.Approx(ReportCategory.Datenbank, subject, "Filter und Sortierung als Struktur übernommen", r.Location());
        ds.UseFieldForSearching = r.Bool("UseFieldForSearching");
        ds.SearchField = r.Str("SearchField");
        r.Ref("DatabaseReference", subject);
        var usage = r.Obj("DataSetUsage", "DataSetUsage");
        if (usage is not null) ds.Usage = ReadUsage(ctx, usage, subject);
        foreach (var x in r.List("FieldCollection")) ds.Fields.Add(ReadField(ctx, x, subject));
        ds.Unknown = r.Finish(ds.Unknown, subject);
        return ds;
    }

    internal static DataSetUsage ReadUsage(ReadContext ctx, NlReader u, string subject)
    {
        var usage = new DataSetUsage
        {
            DataSet = u.Ref("DatabaseDataSetReference", subject),
            RecordRetrieving = u.Enum<RecordRetrieving>("RecordRetrieving"),
            AllowRecordSelection = u.Bool("AllowRecordSelection"),
            SkipFirstRecords = u.Int("SkipFirstRecords"),
            LabelsPerRecord = ReadDataValue(ctx, u.Child("NewLabelsPerRecord"), subject) ?? ReadDataValue(ctx, u.Child("LabelsPerRecord"), subject),
            CanUpdateLabelsPerRecord = u.Bool("CanUpdateLabelsPerRecord"),
            SingleRecord = u.Bool("SingleRecord"),
        };
        var collect = u.Child("CollectRecords");
        if (collect is not null) usage.CollectRecords = ctx.Structure(collect);
        u.Consume("LabelsPerRecordType");
        u.Finish(null, subject + ": Datensatzauswahl");
        return usage;
    }

    private static DatabaseField ReadField(ReadContext ctx, XElement e, string dsSubject)
    {
        ctx.CountItem();
        var type = (string?)e.Attribute("Type") ?? "DBField";
        var r = new NlReader(ctx, e, type == "CsvDBField" ? "CsvDBField" : "DBField");
        var f = new DatabaseField();
        var subject = $"{dsSubject}, Feld „{(string?)e.Element("FieldName") ?? (string?)e.Element("Name")}“";
        ReadDataSourceBase(ctx, r, f, subject);
        f.FieldName = r.Str("FieldName");
        var ft = r.Str("FieldType");
        f.FieldType = ft?.Split(',')[0].Trim();
        f.FieldNativeType = r.Str("FieldNativeType");
        f.IsTextField = r.Bool("IsTextField");
        f.FieldOrder = r.Int("FieldOrder");
        f.IsReadOnly = r.Bool("IsReadOnly");
        f.FormattingContents = ReadContents(ctx, r.Child("FormattingContents"), subject);
        f.TruncationLength = r.Int("TruncationLength");
        f.CodePage = r.Int("CodePage");
        f.DataSetReference = r.Ref("DataSetReference", subject);
        f.Unknown = r.Finish(f.Unknown, subject);
        ctx.Register(f.Id, RefTargetKind.DatabaseField, f.Name, e);
        return f;
    }
}
