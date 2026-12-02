// SPDX-License-Identifier: MIT
#pragma warning disable CS1591 // Werte tragen die Namen des Dateiformats.

namespace Plakette.Import.NiceLabel.Model;

/// <summary>Anzeigeeinheit des Etiketts.</summary>
public enum MeasurementUnit { None = 0, Inch = 1, Millimeter = 2, Centimeter = 3, Dot = 4, Pixel = 5, Point = 6, Mils = 7 }

/// <summary>Medientyp.</summary>
public enum MediaType { Unknown = 0, Sheet = 1, Roll = 2 }

/// <summary>Ankerpunkt.</summary>
public enum AnchoringPoint { LeftTop = 0, CenterTop = 1, RightTop = 2, LeftMiddle = 3, CenterMiddle = 4, RightMiddle = 5, LeftBottom = 6, CenterBottom = 7, RightBottom = 8, None = 9 }

/// <summary>Art der relativen Positionierung.</summary>
public enum PositioningKind { Fixed = 0, RelativeToFormatDesign = 1, RelativeToDocumentItem = 2 }

/// <summary>Bezugskante.</summary>
public enum BorderKind { None = 0, Left = 1, Top = 2, Right = 3, Bottom = 4 }

/// <summary>Druckerelement oder Grafik.</summary>
public enum DeviceObjectsUsageType { Unknown = 0, DoNotUseDeviceObject = 1, AlwaysUseDeviceObject = 2, UseDeviceObjectIfPossible = 3 }

/// <summary>Linienstil (Flags).</summary>
[Flags]
public enum LineStyles { None = 0, Solid = 1, Dash = 2, Dot = 4, DashDot = 8, DashDotDot = 16, Clear = 32 }

/// <summary>Füllstil (Flags).</summary>
[Flags]
public enum FillStyles { None = 0, Clear = 1, Solid = 2, RightDiagonal = 4, LeftDiagonal = 8, Vertical = 16, Horizontal = 32, Cross = 64, CrossDiagonal = 128, Gray25 = 256, Gray50 = 512, Gray75 = 1024 }

/// <summary>Textausrichtung.</summary>
public enum TextBoxAlignment { None = 0, Left = 1, Center = 2, Right = 3, Justified = 4 }

/// <summary>Textvariante.</summary>
public enum TextType { Unknown = 0, Text = 1, TextBox = 2, TextOnPath = 3 }

/// <summary>Auto-Fit.</summary>
public enum BestFitType { None = 0, ScaleByFontSize = 1, ScaleByFontScaling = 2, VariableHeight = 3 }

/// <summary>Umfließ-Kontur eines Textfelds.</summary>
public enum TextBoxBoundaryShape { Square = 0, TopCut = 1, BottomCut = 2, CenterCutout = 3, TopCutout = 4, BottomCutout = 5 }

/// <summary>Bildanpassung.</summary>
public enum GraphicResizeMode { None = 0, Fill = 1, Uniform = 2, UniformFill = 3, Tile = 4 }

/// <summary>Dithering.</summary>
public enum DitheringType { Default = 0, Ordered = 1, Threshold = 2, FloydSteinberg = 3 }

/// <summary>180°-Drehung beim Druck.</summary>
public enum PrintRotationType { Undefined = 0, Normal = 1, UpsideDown = 2 }

/// <summary>Art der Etikettenfläche.</summary>
public enum FormatType { Unknown = 0, Main = 1, Header = 2, Tail = 3 }

/// <summary>Vertikale Ausrichtung bei variabler Etikettengröße.</summary>
public enum DocumentVerticalAlignment { None = 0, Top = 1, Middle = 2, Bottom = 3 }

/// <summary>Zählerrichtung.</summary>
public enum IncrementType { None = 0, Increment = 1, Decrement = 2 }

/// <summary>Auffüllen.</summary>
public enum VariablePadding { None = 0, Left = 1, Right = 2, Surround = 3 }

/// <summary>Rücksetzen bei Datum/Zeit.</summary>
public enum DateRolloverType { Seconds = 0, Date = 1, Hour = 2, Minute = 3, Day = 4, Month = 5, Year = 6, WeekDay = 7, TimeOfDay = 8 }

/// <summary>Schneidwerk (Flags).</summary>
[Flags]
public enum CutterProcessingType { None = 0, AtEndOfPrintJob = 1, EveryFixedNumberOfLabels = 2, WhenVariableValueChanges = 4, BasedOnVariableQuantity = 8 }

/// <summary>Dateikodierung.</summary>
public enum FileEncoding { Auto = 0, Ascii = 1, Utf8 = 2, Utf16 = 3, Utf16BE = 4 }

/// <summary>Druckart.</summary>
public enum PrintType { NormalPrint = 0, RecallPrint = 1 }

/// <summary>Skriptsprache.</summary>
public enum ScriptType { Unknown = 0, VBScript = 1, Python = 2, CommandFile = 3, PrinterStatus = 4, Sql = 5, Xml = 6 }

/// <summary>Art der Lösung.</summary>
public enum SolutionType { Solution = 0, Label = 1 }

/// <summary>Vergleich der Sichtbarkeitsbedingung.</summary>
public enum ComparisonOperator { Equals = 0, Unequals = 1 }

/// <summary>Grafikobjekte zusammenfassen.</summary>
public enum MergeGraphicsObjectsType { All = 0, AllButCounters = 1, FixedGraphicsObjectsOnly = 2 }

/// <summary>Klarschrift-Position.</summary>
public enum HumanInterpretationPosition { NoInterpretation = 0, Below = 1, Above = 2, FloatingAbove = 3, FloatingBelow = 4 }

/// <summary>Klarschrift-Ausrichtung.</summary>
public enum HumanInterpretationAlignment { Center = 0, Left = 1, Right = 2 }

/// <summary>Vorschau einer Ebene.</summary>
public enum LayerPreviewMode { None = 0, Active = 1, Disabled = 2 }

/// <summary>Anzeigeart eines Datums/Zeit-Werts.</summary>
public enum DateTimeDisplayType { Default = 0, Date = 1, Time = 2 }

/// <summary>Druckermengen als Variable.</summary>
public enum ZebraSpecialVariableType { Unknown = 0, PrintQuantity = 1, CopyQuantity = 2, CutQuantity = 3 }

/// <summary>Abgeleiteter Variablentyp.</summary>
public enum VariableType { None = 0, CurrentTime = 1, CurrentDate = 2, Counter = 3, PickList = 4, Date = 5, Time = 6, String = 7, Double = 8, Currency = 9 }

/// <summary>Datenbanktyp.</summary>
public enum DatabaseType { Csv = 0, Excel = 1, Access = 2, MSSql = 3, Oracle = 4, MySql = 5, OleDB = 6, Odbc = 7 }

/// <summary>Datensatzauswahl beim Druck.</summary>
public enum RecordRetrieving { All = 0, FirstOnly = 1, LastOnly = 2, Selected = 3, OnlyOneSelected = 4 }

/// <summary>Modus der linearen Funktion.</summary>
public enum LinearMode { MultiplyAdd = 0, DivideAdd = 1, MultiplySubtract = 2, DivideSubtract = 3 }

/// <summary>QR-Kodierung.</summary>
public enum QrEncoding { Auto = 0, Numeric = 1, Alphanumeric = 2, Kanji = 3, Byte = 4 }

/// <summary>QR-Fehlerkorrektur.</summary>
public enum QrErrorCorrectionLevel { LevelL = 0, LevelM = 1, LevelQ = 2, LevelH = 3 }

/// <summary>Data-Matrix-Kodierung.</summary>
public enum DatamatrixEncoding { Auto = 0, Ascii = 1, C40 = 2, Text = 3, Base256 = 4 }

/// <summary>PDF417-/MicroPDF-Kompaktierung.</summary>
public enum PdfCompactionMode { Auto = 0, Binary = 1, Text = 2, Numeric = 3 }

/// <summary>Code-128-Kodiermodus.</summary>
public enum Code128CodingMode { Dynamic = 0, ModeA = 1, ModeB = 2, ModeC = 3, ManualEncoding = 4 }

/// <summary>GS1-DataBar-Untertyp.</summary>
public enum GS1DataBarSubtype { Unknown = 0, GS1DataBar14 = 1, GS1DataBar14Truncated = 2, GS1DataBar14Stacked = 3, GS1DataBar14StackedOmnidirectional = 4, GS1DataBar14Limited = 5, GS1DataBar14Expanded = 6, UpcA = 7, UpcE = 8, Ean13 = 9, Ean8 = 10, U128A = 11, U128C = 12, GS1DataBar14ExpandedStacked = 13 }

/// <summary>Bookland-Zusatz.</summary>
public enum BooklandLimitationType { Two = 0, Five = 1, TwoOrFive = 2 }

/// <summary>RFID Read&amp;Print: Datenformat.</summary>
public enum RfidReadAndPrintDataFormat { Hex = 0, Ascii = 1, Numeric = 2 }

/// <summary>RFID Read&amp;Print: Auswahl.</summary>
public enum RfidReadAndPrintSelectionType { Bytes = 0, Blocks = 1 }

/// <summary>RFID-Blocksperre.</summary>
public enum RfidBlockLockType { None = 0, Lock = 1, Unlock = 2, Relock = 3, PermanentLock = 4, PermanentUnlock = 5, PermanentRelock = 6 }

/// <summary>Quellformat einer importierten Datei.</summary>
public enum SourceFormat { Nlbl, Nsln, ExpandedSolution, Lbl, Xff }
