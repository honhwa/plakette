// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.TestSupport;

/// <summary>Dokumente für Tests des Modells 0.2.</summary>
internal static class TestDocuments
{
    /// <summary>
    /// Ein Dokument der Formatversion 2 mit jeder Objektart, jeder Variablen-, Funktions- und Datenbankart, Ebenen, Seiten,
    /// Formularen und eingebetteten Dateien – die Werte weichen vom Standard ab, damit jede Eigenschaft in der Datei steht.
    /// </summary>
    public static LabelDocument Complete()
    {
        var document = new LabelDocument
        {
            StartFormId = "start",
            Forms =
            [
                new FormDefinition
                {
                    Id = "start", Name = "Druckstation", Description = "Bediener",
                    Objects =
                    [
                        new FormObject
                        {
                            Type = "button", Id = "b1", Name = "Drucken",
                            Events = [new FormEventBinding { Event = "click", Actions = [new FormAction
                            {
                                Type = "openLabel", Id = "a1", Name = "Drucken", Enabled = false, Condition = "[Menge] > 0", IgnoreErrors = true, ErrorVariable = "Fehler",
                                Actions = [new FormAction { Type = "printLabel", Id = "a2", Parameters = new(StringComparer.Ordinal) { ["copies"] = "2" } }],
                                Parameters = new(StringComparer.Ordinal) { ["label"] = "etikett" }, Background = true, Collapsed = true, EditorHeight = 120,
                            }] }],
                            Properties = new(StringComparer.Ordinal) { ["caption"] = "Drucken", ["isDefault"] = "true", ["left"] = "10" },
                        },
                        new FormObject { Type = "group", Id = "g1", Items = [new FormObject { Type = "text", Id = "t1", Properties = new(StringComparer.Ordinal) { ["caption"] = "Hallo" } }] },
                        new FormObject
                        {
                            Type = "databaseTable", Id = "tab", Properties = new(StringComparer.Ordinal) { ["database"] = "Kunden" },
                            Columns = [new FormTableColumn { Field = "Name", Title = "Kunde", Width = 120, Alias = "N", Visible = false, Variable = "Menge", Style = "right" }],
                        },
                    ],
                    Events = [new FormEventBinding { Event = "loaded" }],
                    Properties = new(StringComparer.Ordinal) { ["title"] = "Station", ["width"] = "640" },
                    ScriptLanguage = "python",
                    Databases = [new DatabaseSource { Name = "Kunden", Kind = DatabaseKind.Csv, Connection = new DatabaseConnection { FilePath = "kunden.csv" } }],
                    SerialPorts = [new FormSerialPort { Port = "COM3", BaudRate = 19200, DataBits = 7, Parity = "even", StopBits = "two", Handshake = "xOnXOff", Variable = "Menge", InitData = "<CR>", FilterStart = "S", FilterEnd = "<CR>" }],
                },
            ],
            SolutionVariables = [new PromptVariable { Name = "Menge", DefaultValue = "1" }],
            Assets = [new LabelAsset { Id = "0123abcd", MediaType = "image/png", FileName = "logo.png", Data = "iVBORw0KGgo=" }],
        };
        var label = document.PrimaryLabel;
        label.Id = "etikett";
        label.Name = "Versand";
        label.Description = "Versandetikett";
        label.Author = "ICT";
        label.Comments = "Test";
        label.Revision = 3;
        label.OriginalFileName = "alt.lbl";
        label.OriginalTimestamp = "2026-11-28T10:00:00Z";
        label.StockId = "100x50";
        label.StockName = "100 × 50 mm";
        label.PrintFormId = "start";
        label.StoreFormId = "start";
        label.UseStoreForm = true;
        label.ScriptLanguage = "vbscript";
        label.Setup = new LabelSetup
        {
            WidthMm = 101.6, HeightMm = 152.4, Dpi = 300, Media = MediaType.BlackMark, Darkness = 25, SpeedIps = 4, Rotate180 = true,
            OffsetXMm = 1.5, OffsetYMm = 2, TopShiftMm = -1, LeftShiftMm = 0.5, DisplayUnit = DisplayUnit.Inch, PrintMode = PrintMode.Cutter,
            Layout = new PageLayoutSettings { Columns = 2, Rows = 3, HorizontalGapMm = 2, VerticalGapMm = 3, MarginLeftMm = 1, MarginTopMm = 1, MarginRightMm = 1, MarginBottomMm = 1, Order = LayoutOrder.Vertical, StartCorner = LayoutCorner.BottomRight, CornerRadiusXMm = 2, CornerRadiusYMm = 2 },
            Paper = new PaperSettings { Kind = PaperKind.Sheet, FormatName = "A4", WidthMm = 210, HeightMm = 297, Orientation = PaperOrientation.Landscape, EpsonMediaType = "matt", Borderless = true },
            VariableLength = new VariableLengthSettings { BottomGapMm = 3, HeadOffsetMm = 1, TailOffsetMm = 2, MinHeightMm = 20, MaxHeightMm = 300 },
            Cutter = new CutterSettings { Mode = CutMode.OnVariableChange, Count = 5, VariableName = "Artikel", CutAfterLast = false, Condition = new LabelCondition { Left = "{Artikel}", Operator = ConditionOperator.NotEmpty } },
            Background = new LabelBackground { Color = "#FFEEEEEE", ImageBase64 = "iVBORw0KGgo=", ImagePath = "bg.png", AssetId = "0123abcd", Print = true, Fit = BackgroundFit.Center, Rotation = 90, DitherMode = DitherMode.Ordered, Threshold = 100, MirrorHorizontal = true, MirrorVertical = true, Page = 3, Colorize = true, ImageColor = "#FF112233" },
            Printer = new PrinterBinding { PrinterId = "p1", PrinterName = "Zebra ZT411", DriverName = "ZDesigner", UseDefaultPrinter = true, IgnoreStoredSettings = true, Language = PrinterLanguage.Epl2, DriverData = "AAEC", DriverDataFormat = "import", Options = new(StringComparer.Ordinal) { ["advancedInterface"] = "true" }, WholeLabelAsGraphic = true },
            AlternativePrinters = [new PrinterBinding { PrinterName = "Ersatz" }],
            ZplBefore = new CustomCode { Code = "^MD10" },
            ZplAfter = new CustomCode { Enabled = false, Code = "^XB" },
            Print = new PrintOptions
            {
                SendIdenticalAsCopies = false, MergeGraphics = GraphicMerge.AllExceptCounters, Recall = new RecallSettings { Storage = PrinterStorage.Flash, Name = "VERSAND", InternalElementsOnly = false, StoreGraphics = true, StoreFonts = true, Comments = true, RecallStorage = PrinterStorage.Ram },
                JobName = "Versand", OutputFile = "out.zpl", AppendToFile = true, Synchronous = true, AbortOnFontSubstitution = true, Duplex = DuplexMode.Duplex, RotateBack = true,
                Batch = new BatchSettings { Mode = BatchMode.FixedCount, Count = 10, VariableName = "Artikel", Action = BatchAction.Pause },
                GraphicCompression = GraphicCompression.Z64, VariablesRequireElements = true, ReverseOrder = true, PauseEvery = 50,
            },
        };
        label.Variables =
        [
            new PromptVariable
            {
                Name = "Artikel", Description = "Nummer", SampleValue = "4711", Allowed = AllowedCharacters.Custom, CustomCharacters = "0123456789X", MaxLength = 13,
                MinLength = 2, FixedLength = true, Minimum = "1", Maximum = "9999999999999", Prefix = "A-", Suffix = "-Z", Padding = PaddingMode.Left, PadCharacter = "0",
                Multiline = new MultilineSettings { Lines = 2, LineLength = 20, WordWrap = false }, Culture = "de-DE", RememberLastValue = true,
                Prompt = "Artikelnummer?", DefaultValue = "4711", Required = true, AskAtPrint = false, PromptOrder = 2, DataType = InputDataType.Currency,
                InputFormat = "dd.MM.yyyy", OutputFormat = "yyyy-MM-dd",
                InputNumberFormat = new NumberFormatSettings { DecimalSeparator = ",", Decimals = 2, UseThousandsSeparator = true, ThousandsSeparator = ".", CurrencySymbol = "€", PositivePattern = "n $", NegativePattern = "-n $" },
                OutputNumberFormat = new NumberFormatSettings { Decimals = 0 }, Choices = ["4711", "0815"], ChoicesOnly = true,
                SerialInput = new Plakette.Core.Devices.Serial.SerialInputSettings
                {
                    Port = new Plakette.Core.Devices.Serial.SerialPortSettings { PortName = "COM3", BaudRate = 4800, DataBits = 7, StopBits = Plakette.Core.Devices.Serial.SerialStopBits.Two, Parity = Plakette.Core.Devices.Serial.SerialParity.Even, Handshake = Plakette.Core.Devices.Serial.SerialHandshake.XOnXOff, IgnorePortSettings = true },
                    ReadAtPrint = false, InitData = "<ESC>@", PollData = "W<CR>", PollIntervalMs = 500, StartText = "ST,", StopText = "kg", EndText = "<CR><LF>",
                    IncludeEndText = true, CharacterCount = 12, IdleMs = 200, TimeoutMs = 3000, FilterStart = 2, FilterEnd = 9, Trim = false,
                },
                Mask = "**-**", MaskCharacter = "#", Enabled = false, ValueFrom = "Firma", ZplBefore = new CustomCode { Code = "^FX vor" }, ZplAfter = new CustomCode { Code = "^FX nach" },
                OnChange = [new FormAction { Type = "setVariable", Id = "c1" }],
            },
            new CounterVariable
            {
                Name = "Zähler", Start = -5, StartText = "A00", Step = -2, RepeatEach = 3, Digits = 6, PromptForStart = true, Mode = CounterMode.Smart, RolloverAtLimits = true,
                ResetOnChangeOf = "Artikel", DateReset = new CounterDateReset { Kind = CounterResetKind.Weekday, Day = 1, Time = "06:00:00" }, PrinterCounter = PrinterResourceUse.IfSupported,
            },
            new DateTimeVariable { Name = "MHD", Format = "yyyy-MM-dd", Kind = DateTimeContent.Date, OffsetDays = 30, OffsetMonths = 1, OffsetYears = 1, OffsetHours = 2, OffsetMinutes = 3, OffsetSeconds = 4, PrinterClock = PrinterResourceUse.Always, TimeZone = "Europe/Berlin" },
            new ConstantVariable { Name = "Firma", Value = "ICT Baden" },
            new SpecialVariable { Name = "Nummer", Value = SpecialValue.Quantity },
            new GlobalVariableReference { Name = "Global", GlobalName = "Seriennummer" },
        ];
        label.Functions =
        [
            new ConcatenateFunction { Name = "Kette", Description = "Teile", IsPrivate = true, Parts = ["{Artikel}", "-", "{Firma}"], Separator = "<CR><LF>", IgnoreEmpty = true },
            new SubstringFunction { Name = "Teil", Input = "{Artikel}", Mode = SubstringMode.Delimited, Offset = 1, Length = 3, Delimiter = ";", Qualifier = "'", FieldNumber = 2 },
            new LinearFunction { Name = "Preis", Input = "{Artikel}", Operation = LinearOperation.DivideSubtract, Factor = 1.19m, Addend = 0.5m, OutputFormat = new NumberFormatSettings { Decimals = 2 } },
            new DateOffsetFunction { Name = "Verfall", Input = "{MHD}", InputFormat = "yyyy-MM-dd", Days = "{Artikel}", Months = "1", Years = "2", OutputFormat = "dd.MM.yy" },
            new Gs1Function { Name = "Gs1", Elements = [new Gs1Element { Ai = "01", Value = "0401234567890", AutoCheckDigit = true }, new Gs1Element { Ai = "3103", Value = "{Artikel}", Multiplier = 1000m }], LeftBracket = "[", RightBracket = "]", Output = Gs1Output.DigitalLink, DigitalLinkBase = "https://example.org" },
            new HibcFunction { Name = "Hibc", Version = HibcVersion.V26, Mode = HibcMode.Secondary, SecondaryFormat = HibcSecondaryFormat.PlusDollarPlus, DateFormat = HibcDateFormat.Yyyymmdd, LabelerId = "A123", Product = "P1", UnitOfMeasure = "0", Quantity = "5", Date = "{MHD}", Lot = "L1", Serial = "S1", ProductionDate = "{MHD}", PrimaryFunction = "Gs1" },
            new Mh10Function { Name = "Mh10", Elements = [new Mh10Element { Identifier = "1P", Value = "{Artikel}" }], UseShortTitles = true },
            new TransferSyntaxFunction { Name = "Transfer", Blocks = [new TransferSyntaxBlock { Format = TransferSyntaxFormat.X12, Version = "004010", Release = "1", Edition = "2", Bytes = "10", DataType = "b", Compression = "z", Elements = ["{Mh10}"] }] },
            new NfcFunction { Name = "Ndef", IncludeCapabilityContainer = true, Records = [new NdefRecord { Kind = NdefRecordKind.SmartPoster, Uri = "https://example.org", Text = "x", Language = "de", Utf16 = true, Titles = [new NdefTitle { Language = "de", Text = "Titel" }], Action = SmartPosterAction.Open, TypeName = "text/html", Size = 10, TypeNameFormat = NdefTypeNameFormat.Mime, Payload = "00", PayloadIsHex = true, DeviceAddress = "00:11:22:33:44:55", LocalName = "Drucker", DeviceClass = "000000", ServiceClasses = "0011", MajorVersion = 2, MinorVersion = 0, SecurePairing = true }] },
            new FormulaFunction { Name = "Formel", Expression = "[Artikel] & \"-\"" },
            new FileLinkFunction { Name = "Datei", FileName = "{Artikel}.txt", Encoding = FileEncoding.Utf16BigEndian, Content = FileLinkContent.Graphic },
            new ObjectLinkFunction { Name = "Kopie", ObjectId = "0000000a" },
            new MaxiCodeFunction { Name = "Maxi", Mode = 3, Structured = false, PostalCodeType = MaxiCodePostalCode.SixAlphanumeric, PostalCode = "76131", PostalCodeExtension = "1", CountryCode = "276", ServiceClass = "001", TransportHeader = "01", TrackingNumber = "1Z", Scac = "UPSN", AccountNumber = "1", PickupDay = "1", ShipmentId = "1", PackageOf = "1/1", Weight = "1", AddressValidation = "Y", Address = "Weg 1", City = "Karlsruhe", State = "BW", UnstructuredData = "x" },
            new IntelligentMailFunction { Name = "Imb", Structured = false, BarcodeId = "00", ServiceType = "700", MailerId = "123456", SerialNumber = "12345", RoutingCode = "12345", UnstructuredData = "x" },
            new EpcFunction { Name = "Epc", Scheme = EpcScheme.Sscc96, Filter = 2, Fields = new(StringComparer.Ordinal) { ["companyPrefix"] = "4012345", ["serial"] = "{Zähler}" } },
        ];
        label.Databases =
        [
            new DatabaseSource
            {
                Name = "Artikel_DB", Description = "Stammdaten", Kind = DatabaseKind.SqlServer,
                Connection = new DatabaseConnection { FilePath = "daten.csv", Dsn = "dsn", Server = "sql01", Port = 1433, Database = "erp", UserName = "label", Authentication = DatabaseAuthentication.CredentialStore, CredentialKey = "plakette/erp", Parameters = new(StringComparer.Ordinal) { ["Encrypt"] = "true" }, TimeoutSeconds = 20 },
                TextFile = new TextFileSettings { Encoding = FileEncoding.Windows1252, Structure = TextFileStructure.FixedWidth, Delimiter = ";", Qualifier = "", HeaderRow = false, StartRow = 2, CodePage = 850 },
                Tables = [new DatabaseTable { Name = "dbo.Artikel", Fields = [new DatabaseField { Name = "Nummer", Column = "dbo.Artikel.Nr", Type = DatabaseFieldType.Number, Length = 10, Offset = 0, Width = 10, Include = false, DateFormat = "yyyy", NativeType = "int" }] }],
                Query = "SELECT * FROM dbo.Artikel WHERE Nr = @nr", QueryParameters = [new QueryParameter { Name = "nr", Value = "{Artikel}" }],
                Filter = new FilterGroup { Logic = FilterLogic.Or, Negate = true, Conditions = [new FilterCondition { Field = "Nummer", Operator = FilterOperator.GreaterOrEqual, Value = "{Artikel}" }], Groups = [new FilterGroup { Logic = FilterLogic.Xor, Conditions = [new FilterCondition { Field = "Nummer", Operator = FilterOperator.IsEmpty }] }] },
                Sort = [new SortField { Field = "Nummer", Descending = true }],
                Records = new RecordSelection { Mode = RecordSelectionMode.Selected, ShowAtPrint = true, Skip = 1, CopiesPerRecord = "{Artikel_DB.Nummer}", CopiesChangeableAtPrint = true, SameRecordForJob = true, Collect = new CollectRecords { SpanLabels = true, Limit = 5, Delimiter = "; " } },
                SearchField = "Nummer", PreviewLimit = 50, NeedsReconnect = true, ReconnectHint = "Zugang neu eingeben",
            },
            new DatabaseSource { Name = "Lager", Kind = DatabaseKind.Csv, Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Nummer" }] }] },
        ];
        label.DatabaseLinks = [new DatabaseLink { Master = "Artikel_DB", MasterField = "Nummer", Detail = "Lager", DetailField = "Nummer" }];

        var page = label.MainPage;
        page.Name = "Vorderseite";
        page.Layers =
        [
            new Layer { Id = "grund", Name = "Grund", Color = "#FF0000", Locked = true },
            new Layer { Id = "entwurf", Name = "Entwurf", VisibleInDesigner = false, DesignOnly = true, PrintCondition = new LabelCondition { Left = "{Artikel}", Right = "4711", IgnoreCase = true, Formula = "[Artikel] = \"4711\"" } },
        ];
        page.Items =
        [
            new TextItem
            {
                Id = "0000000a", Name = "Titel", Description = "Kopfzeile", X = 5, Y = 6.25, Angle = 90, Anchor = AnchorPoint.Center, LayerId = "grund", Visible = false, Printable = false, Locked = true,
                Condition = new LabelCondition { Left = "{Artikel}", Operator = ConditionOperator.Contains, Right = "47" }, KeepAspectRatio = true, PrintMode = PrintElementMode.AlwaysGraphic, Inverted = true,
                Color = "#FF123456", SampleValue = "Probe", Rules = new ContentRules { Allowed = AllowedCharacters.Hexadecimal, CustomCharacters = "AB", MaxLength = 10, MinLength = 1, FixedLength = true, Mask = "**-**", MaskCharacter = "#" },
                Clip = [new PointMm(0, 0), new PointMm(1, 2)], FieldZpl = new CustomCode { Code = "^FPH" },
                RelativeX = new HorizontalPlacement { Reference = PositionReference.Object, ObjectId = "0000000b", Edge = HorizontalEdge.Right, OffsetMm = 2 },
                RelativeY = new VerticalPlacement { Edge = VerticalEdge.Bottom, OffsetMm = -3 },
                Content = "Art. {Artikel}\nZeile 2 {{x}}", Font = TextFont.Graphic, PrinterFont = "D", FontHeightMm = 7.5, FontWidthMm = 6, FontFamily = "DejaVu Sans", Bold = true, Italic = true,
                Underline = true, Strikeout = true, CharacterSpacingMm = 0.2, LineSpacingMm = 0.5, Alignment = TextAlign.Center, Mirror = true, RightToLeft = true, Stacked = true,
                ReadFromTag = new RfidReadSource { Source = RfidReadSourceKind.TagId, Format = RfidReadFormat.Ascii, Start = 2, Length = 4, Unit = RfidReadUnit.Blocks, Preview = "????" },
                BoxWidthMm = 80, MaxLines = 3, AutoFit = TextAutoFit.FontSize, AutoFitMinFontMm = 2, AutoFitMinScalePercent = 50, FontScalePercent = 150,
            },
            new BarcodeItem
            {
                Id = "0000000b", X = 10, Y = 20, Angle = 180, Symbology = Symbology.Gs1DataBar, Content = "{Gs1}", ModuleWidthDots = 3, HeightMm = 20, Ratio = 2.5, SpaceCorrectionDots = 1, QuietZones = true,
                DescenderBars = false, HumanReadable = HumanReadablePosition.FloatingBelow, HumanReadableAlignment = HumanReadableAlign.Right, HumanReadableFont = new BarcodeFont { Family = "Arial", HeightMm = 3, Bold = true, Italic = true },
                HumanReadableAutoScale = false, CheckDigit = true, CheckDigitProvided = true, CheckDigitInText = false, CheckDigitAlgorithm = "mod11", MirrorHorizontal = true, MirrorVertical = true, CodePage = 932,
                BearerBar = BearerBar.Frame, BearerBarThickness = 3, InterCharacterGap = 2, ShowStartStop = false, QuietZoneMarkers = true, UpcENumberSystem = 1, Code128Mode = Code128Mode.C, AddOn = AddOnLength.Five,
                QrErrorCorrection = QrErrorCorrection.H, QrVersion = 5, QrEncoding = QrEncoding.Kanji, DataMatrixEncoding = DataMatrixEncoding.C40, DataMatrixShape = DataMatrixShape.Dmre, DataMatrixRows = 8, DataMatrixColumns = 48,
                Pdf417Security = 4, Pdf417Columns = 5, Pdf417Rows = 10, Pdf417Truncated = true, Pdf417RowHeightFactor = 2, PdfCompaction = PdfCompaction.Numeric, MicroPdfVersion = "2x11", MicroPdfEmulation = true,
                MicroPdfMacroCharacters = true, MicroPdfReaderInit = true, AztecErrorCorrectionPercent = 30, AztecFormat = AztecFormat.Compact, AztecLayers = 3, AztecMenu = true, AztecStructuredAppendCount = 2,
                AztecStructuredAppendId = "ID", MaxiCodeMode = 2, DataBarType = DataBarType.ExpandedStacked, Composite = CompositeComponent.CcB, CompositeContent = "(10)A1", DataBarSegmentsPerRow = 4,
                ReadFromTag = new RfidReadSource(), TildeEscapes = true,
            },
            new LineItem { Id = "0000000c", X = 1, Y = 2, Angle = 30, LengthMm = 50, ThicknessMm = 1, Style = LineStyle.DashDot },
            new RectangleItem { Id = "0000000d", X = 3, Y = 4, WidthMm = 40, HeightMm = 10, ThicknessMm = 2, OutlineStyle = LineStyle.Erase, FillStyle = FillStyle.HatchCross, FillColor = "#00FF00", Rounding = 4 },
            new EllipseItem { Id = "0000000e", X = 7, Y = 8, WidthMm = 12, HeightMm = 9, ThicknessMm = 0.8, OutlineStyle = LineStyle.Dotted, FillStyle = FillStyle.Gray50, FillColor = "#0000FF" },
            new ImageItem
            {
                Id = "0000000f", X = 9, Y = 10, ImageBase64 = "iVBORw0KGgo=", Path = "{Bild}", AssetId = "0123abcd", OriginalFileName = "logo.png", WidthMm = 20, HeightMm = 15, Fit = ImageFit.Tile,
                DitherMode = DitherMode.Ordered, Threshold = 90, MirrorHorizontal = true, MirrorVertical = true, Colorize = true, ClipToFrame = false, OriginalWidthMm = 25, OriginalHeightMm = 20,
                Page = 2, StoreInPrinter = PrinterStorage.Flash,
                ClipContours = [[new PointMm(0, 0), new PointMm(10, 0), new PointMm(5, 8)], [new PointMm(10, 7), new PointMm(20, 7), new PointMm(20, 15), new PointMm(10, 15)]],
            },
            new TextBoxItem
            {
                Id = "00000010", Content = "Absatz", WidthMm = 30, HeightMm = 10, AutoFit = TextAutoFit.FontScale, AutoFitMinFontMm = 2, AutoFitMaxFontMm = 8, AutoFitMinScalePercent = 50, AutoFitMaxScalePercent = 200,
                IgnoreOverflow = true, SizeGroup = "Gruppe", ContourLeft = TextContour.TopBevel, ContourRight = TextContour.MiddleCut, ContourLeftWidthMm = 1, ContourLeftHeightMm = 2, ContourRightWidthMm = 3, ContourRightHeightMm = 4,
            },
            new RichTextItem
            {
                Id = "00000011", WidthMm = 50, HeightMm = 20, AutoFit = TextAutoFit.FontSize, AutoFitMinFontMm = 2, IgnoreOverflow = true, RightToLeft = true,
                Paragraphs = [new RichTextParagraph { Alignment = TextAlign.Right, LineSpacingMm = 1, Runs = [new RichTextRun { Text = "fett {Artikel}", FontFamily = "Arial", FontHeightMm = 5, Bold = true, Italic = true, Underline = true, Strikeout = true, Color = "#FF0000" }] }],
            },
            new ArcTextItem { Id = "00000012", Content = "Rund", WidthMm = 30, HeightMm = 30, StartAngle = 45, CharacterAngle = 5, Clockwise = false },
            new InverseItem { Id = "00000013", WidthMm = 10, HeightMm = 5 },
            new PolygonItem { Id = "00000014", Points = [new PointMm(0, 0), new PointMm(10, 0), new PointMm(5, 8)], Closed = false, ThicknessMm = 0.3, OutlineStyle = LineStyle.Dashed, FillStyle = FillStyle.Solid, FillColor = "#111111", ArrowStart = ArrowHead.Open, ArrowEnd = ArrowHead.Filled, ArrowSizeMm = 2 },
            new SymbolItem { Id = "00000015", Library = "ghs", SymbolId = "ghs02", WidthMm = 12, HeightMm = 12 },
            new TracingImageItem { Id = "00000016", ImageBase64 = "iVBORw0KGgo=", Path = "scan.png", AssetId = "0123abcd", WidthMm = 100, HeightMm = 150, OpacityPercent = 30 },
            new GroupItem
            {
                Id = "00000017", X = 50, Y = 60, WidthMm = 30, HeightMm = 20,
                Items = [new LineItem { Id = "00000018", LengthMm = 10 }, new GroupItem { Id = "00000019", Items = [new EllipseItem { Id = "0000001a" }] }],
            },
            new TableItem
            {
                Id = "0000001b", BorderThicknessMm = 0.5, BorderStyle = LineStyle.Dotted, InnerBorders = false, CellPaddingMm = 1,
                Columns = [new TableColumn { WidthMm = 30 }, new TableColumn { WidthMm = 40 }],
                Rows = [new TableRow { HeightMm = 6, Cells = [new TableCell { ColumnSpan = 2, RowSpan = 1, Item = new TextItem { Id = "0000001c", Content = "Kopf" } }] }],
            },
            new RfidTagItem
            {
                Id = "0000001d", WriteEnabled = false, TagType = "Gen2", AccessPassword = "{Pin}", KillPassword = "00000000", ReadPower = 20, WritePower = 25, Antenna = "A4", ProgramPositionMm = 12,
                Retries = 3, MaxBadTags = 2, VerifyWrite = true, CheckValidEpc = true, Eas = true, FeedWithoutPrint = true, PowerLevel = RfidPowerLevel.Half, MarginRead = true,
                VoidLengthMm = 10, ErrorHandling = RfidErrorHandling.Pause, PrinterSettings = new(StringComparer.Ordinal) { ["tagId"] = "7" },
                Fields = [new RfidDataField { Bank = RfidBank.User, DataType = RfidDataType.Ascii, StartBlock = 2, Data = "{Epc}", Lock = RfidLockAction.PermanentLock, LockBlocks = "1,3,5-7", EpcHeader = "30", EncodingId = "sgtin96" }],
            },
            new NfcTagItem { Id = "0000001e", Data = "{Ndef}", TagType = "NTAG213", Lock = true },
        ];
        label.Pages.Add(new LabelPage { Id = "rueck", Name = "Rückseite", Side = PageSide.Back, HeightMm = 40, VerticalAlignment = ContentAlignment.Bottom, Items = [new TextItem { Id = "0000001f", Content = "Rückseite" }] });
        label.Pages.Add(new LabelPage { Id = "kopf", Role = PageRole.Header });
        document.Labels.Add(new LabelDefinition { Id = "zweites", Name = "Zweites Etikett" });
        // B14: Kennwortschutz (Prüfwert, nie das Kennwort)
        document.Protection = new DocumentProtection { Method = "pbkdf2-sha256-test", Iterations = 120000, Salt = "c2FsdHNhbHRzYWx0c2FsdA==", Hash = "AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=" };
        return document;
    }
}
