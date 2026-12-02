// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>Anzeigenamen der Datenquellen und ihrer Einstellungen in der Sprache der Oberfläche (B8).</summary>
internal static class DataLabels
{
    /// <summary>Art einer Variablen.</summary>
    public static string Kind(Variable variable) => variable switch
    {
        PromptVariable => DesignerStrings.Designer_VariableType_Prompt,
        CounterVariable => DesignerStrings.Designer_VariableType_Counter,
        DateTimeVariable => DesignerStrings.Designer_VariableType_DateTime,
        ConstantVariable => DataStrings.Data_Ui_Kind_Constant,
        SpecialVariable => DataStrings.Data_Ui_Kind_Special,
        GlobalVariableReference => DataStrings.Data_Ui_Kind_Global,
        _ => variable.GetType().Name,
    };

    /// <summary>Art einer Funktion.</summary>
    public static string Function(DataFunction function) => function switch
    {
        ConcatenateFunction => DataStrings.Data_Ui_Function_Concatenate,
        SubstringFunction => DataStrings.Data_Ui_Function_Substring,
        LinearFunction => DataStrings.Data_Ui_Function_Linear,
        DateOffsetFunction => DataStrings.Data_Ui_Function_DateOffset,
        FormulaFunction => DataStrings.Data_Ui_Function_Formula,
        FileLinkFunction => DataStrings.Data_Ui_Function_FileLink,
        ObjectLinkFunction => DataStrings.Data_Ui_Function_ObjectLink,
        Gs1Function => DataStrings.Data_Ui_Function_Gs1,
        HibcFunction => "HIBC",
        Mh10Function => "ANSI MH10.8.2",
        TransferSyntaxFunction => DataStrings.Data_Ui_Function_TransferSyntax,
        NfcFunction => DataStrings.Data_Ui_Function_Nfc,
        MaxiCodeFunction => "MaxiCode",
        IntelligentMailFunction => "USPS Intelligent Mail",
        EpcFunction => "EPC",
        _ => function.GetType().Name,
    };

    /// <summary>Die Funktionsarten zum Anlegen (Grundname = Anzeigename ohne Leerzeichen).</summary>
    public static IReadOnlyList<Func<DataFunction>> FunctionFactories { get; } =
    [
        () => new ConcatenateFunction(),
        () => new SubstringFunction(),
        () => new LinearFunction(),
        () => new DateOffsetFunction(),
        () => new FormulaFunction(),
        () => new FileLinkFunction(),
        () => new ObjectLinkFunction(),
        () => new Gs1Function(),
        () => new HibcFunction(),
        () => new Mh10Function(),
        () => new TransferSyntaxFunction(),
        () => new NfcFunction(),
    ];

    /// <summary>Sondervariable.</summary>
    public static string Special(SpecialValue value) => DataStrings.ResourceManager.GetString("Data_Ui_Special_" + value, DataStrings.Culture) ?? value.ToString();

    public static string DataType(InputDataType type) => type switch
    {
        InputDataType.Date => DataStrings.Data_Ui_Type_Date,
        InputDataType.Time => DataStrings.Data_Ui_Type_Time,
        InputDataType.Number => DataStrings.Data_Ui_Type_Number,
        InputDataType.Currency => DataStrings.Data_Ui_Type_Currency,
        InputDataType.Integer => DataStrings.Data_Ui_Type_Integer,
        _ => DataStrings.Data_Ui_Type_Text,
    };

    public static string Mode(CounterMode mode) => mode switch
    {
        CounterMode.Smart => DataStrings.Data_Ui_Mode_Smart,
        CounterMode.CharacterSet => DataStrings.Data_Ui_Mode_CharacterSet,
        _ => DataStrings.Data_Ui_Mode_Numeric,
    };

    public static string Reset(CounterResetKind kind) => DataStrings.ResourceManager.GetString("Data_Ui_Reset_" + kind, DataStrings.Culture) ?? kind.ToString();

    public static string PrinterCounter(PrinterResourceUse use) => use switch
    {
        PrinterResourceUse.Always => DataStrings.Data_Ui_Printer_Always,
        PrinterResourceUse.IfSupported => DataStrings.Data_Ui_Printer_IfSupported,
        _ => DataStrings.Data_Ui_Printer_NeverCounter,
    };

    public static string PrinterClock(PrinterResourceUse use) => use switch
    {
        PrinterResourceUse.Always => DataStrings.Data_Ui_Printer_AlwaysClock,
        PrinterResourceUse.IfSupported => DataStrings.Data_Ui_Printer_IfSupportedClock,
        _ => DataStrings.Data_Ui_Printer_NeverClock,
    };

    public static string DateKind(DateTimeContent kind) => kind switch
    {
        DateTimeContent.Date => DataStrings.Data_Ui_DateKind_Date,
        DateTimeContent.Time => DataStrings.Data_Ui_DateKind_Time,
        _ => DataStrings.Data_Ui_DateKind_DateTime,
    };

    public static string Padding(PaddingMode mode) => mode switch
    {
        PaddingMode.Left => DataStrings.Data_Ui_Padding_Left,
        PaddingMode.Right => DataStrings.Data_Ui_Padding_Right,
        PaddingMode.Both => DataStrings.Data_Ui_Padding_Both,
        _ => DataStrings.Data_Ui_Padding_None,
    };

    public static string SubstringMode(SubstringMode mode) =>
        mode == Core.Data.SubstringMode.Delimited ? DataStrings.Data_Ui_Substring_Delimited : DataStrings.Data_Ui_Substring_Fixed;

    public static string Operation(LinearOperation operation) => operation switch
    {
        LinearOperation.DivideAdd => "x / a + b",
        LinearOperation.MultiplySubtract => "x · a − b",
        LinearOperation.DivideSubtract => "x / a − b",
        _ => "x · a + b",
    };

    public static string Encoding(FileEncoding encoding) => encoding switch
    {
        FileEncoding.Ascii => "ASCII",
        FileEncoding.Utf8 => "UTF-8",
        FileEncoding.Utf16 => "UTF-16",
        FileEncoding.Utf16BigEndian => "UTF-16 BE",
        FileEncoding.Windows1252 => "Windows-1252",
        _ => DataStrings.Data_Ui_Automatic,
    };

    public static string FileContent(FileLinkContent content) =>
        content == FileLinkContent.Graphic ? DataStrings.Data_Ui_FileContent_Graphic : DataStrings.Data_Ui_FileContent_Text;

    public static string Gs1Output(Gs1Output output) => output switch
    {
        Core.Data.Gs1Output.Raw => DataStrings.Data_Ui_Gs1Output_Raw,
        Core.Data.Gs1Output.DigitalLink => "GS1 Digital Link",
        _ => DataStrings.Data_Ui_Gs1Output_Bracketed,
    };
}
