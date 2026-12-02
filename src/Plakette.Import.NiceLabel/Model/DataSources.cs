// SPDX-License-Identifier: MIT
using System.Text.Json.Serialization;

namespace Plakette.Import.NiceLabel.Model;

// ---------------------------------------------------------------- Werte (Contents)

/// <summary>Wert mit Typ (StringContents, DateTimeContents …).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(StringContents), "String")]
[JsonDerivedType(typeof(MaskedStringContents), "MaskedString")]
[JsonDerivedType(typeof(DateTimeContents), "DateTime")]
[JsonDerivedType(typeof(SystemDateTimeContents), "SystemDateTime")]
[JsonDerivedType(typeof(DoubleContents), "Double")]
[JsonDerivedType(typeof(IntegerContents), "Integer")]
[JsonDerivedType(typeof(PickListContents), "PickList")]
[JsonDerivedType(typeof(BinaryContents), "Binary")]
[JsonDerivedType(typeof(UnknownContents), "Unknown")]
public abstract class Contents
{
    /// <summary>Benutzereingabe (Rohtext).</summary>
    public string? UserValue { get; set; }

    /// <summary>Kultur (LCID), -1 = Standard.</summary>
    public int Culture { get; set; } = -1;
}

/// <summary>Text.</summary>
public sealed class StringContents : Contents
{
    /// <summary>Wert.</summary>
    public string StringValue { get; set; } = "";
}

/// <summary>Text mit Inhaltsmaske.</summary>
public sealed class MaskedStringContents : Contents
{
    /// <summary>Wert ohne Maske.</summary>
    public string? NonMaskedValue { get; set; }
}

/// <summary>Versatz für Datum/Zeit.</summary>
public sealed class DateTimeOffsets
{
    /// <summary>Jahre.</summary>
    public int Years { get; set; }
    /// <summary>Monate.</summary>
    public int Months { get; set; }
    /// <summary>Tage.</summary>
    public int Days { get; set; }
    /// <summary>Stunden.</summary>
    public int Hours { get; set; }
    /// <summary>Minuten.</summary>
    public int Minutes { get; set; }
    /// <summary>Sekunden.</summary>
    public int Seconds { get; set; }
}

/// <summary>Gemeinsame Felder für Datum/Zeit-Werte.</summary>
public abstract class DateTimeContentsBase : Contents
{
    /// <summary>Eingabeformat (.NET-ähnliche Notation).</summary>
    public string? InputFormat { get; set; }
    /// <summary>Ausgabeformat.</summary>
    public string? OutputFormat { get; set; }
    /// <summary>Datum, Zeit oder Standard.</summary>
    public DateTimeDisplayType DisplayType { get; set; }
    /// <summary>Versatz.</summary>
    public DateTimeOffsets? Offset { get; set; }
    /// <summary>Druckeruhr: Rechner/immer Drucker/wenn möglich.</summary>
    public DeviceObjectsUsageType UsageType { get; set; }
    /// <summary>Druckeruhr verwendet.</summary>
    public bool IsPrinterClock { get; set; }
    /// <summary>Format für die Druckeruhr.</summary>
    public string? PrinterClockFormat { get; set; }
    /// <summary>Vorschau der Druckeruhr.</summary>
    public string? PrinterClockPreview { get; set; }
}

/// <summary>Fester Datum/Zeit-Wert.</summary>
public sealed class DateTimeContents : DateTimeContentsBase
{
    /// <summary>Wert (aus OLE-Datum).</summary>
    public DateTime? DateTimeValue { get; set; }
    /// <summary>Originalwert als OLE-Datum.</summary>
    public double? DateTimeValueOa { get; set; }
}

/// <summary>Aktuelles Datum/aktuelle Uhrzeit.</summary>
public sealed class SystemDateTimeContents : DateTimeContentsBase;

/// <summary>Zahlenformat.</summary>
public sealed class NumberFormat
{
    /// <summary>Dezimaltrenner.</summary>
    public string? DecimalSeparator { get; set; }
    /// <summary>Nachkommastellen.</summary>
    public int? DecimalDigits { get; set; }
    /// <summary>Nachkommastellen automatisch.</summary>
    public bool? AutoDecimalDigits { get; set; }
    /// <summary>Tausendertrenner.</summary>
    public string? GroupSeparator { get; set; }
    /// <summary>Tausendertrenner verwenden.</summary>
    public bool? UseGroupSeparator { get; set; }
    /// <summary>Währungssymbol.</summary>
    public string? CurrencySymbol { get; set; }
    /// <summary>.NET-Muster positiv.</summary>
    public int? CurrencyPositivePattern { get; set; }
    /// <summary>.NET-Muster negativ.</summary>
    public int? CurrencyNegativePattern { get; set; }
}

/// <summary>Gleitkomma/Währung.</summary>
public sealed class DoubleContents : Contents
{
    /// <summary>Wert.</summary>
    public double DoubleValue { get; set; }
    /// <summary>Eingabeformat.</summary>
    public NumberFormat? InputFormatInfo { get; set; }
    /// <summary>Ausgabeformat.</summary>
    public NumberFormat? OutputFormatInfo { get; set; }
}

/// <summary>Ganzzahl.</summary>
public sealed class IntegerContents : Contents
{
    /// <summary>Wert.</summary>
    public int Int32Value { get; set; }
}

/// <summary>Auswahlliste.</summary>
public sealed class PickListContents : Contents
{
    /// <summary>Gewählter Wert.</summary>
    public string? SelectedValue { get; set; }
    /// <summary>Werte.</summary>
    public List<string> Values { get; set; } = [];
}

/// <summary>Binärwert.</summary>
public sealed class BinaryContents : Contents
{
    /// <summary>Inhalt.</summary>
    public BinaryBlob? Value { get; set; }
}

/// <summary>Unbekannter Wert-Typ (roh).</summary>
public sealed class UnknownContents : Contents
{
    /// <summary>Typname.</summary>
    public string TypeName { get; set; } = "";
    /// <summary>Rohdaten.</summary>
    public RawElement? Raw { get; set; }
}

// ---------------------------------------------------------------- Datenwerte

/// <summary>Fester Wert oder Verweis auf eine Datenquelle (<c>DataValue</c>).</summary>
public sealed class DataValue
{
    /// <summary>Fester Wert.</summary>
    public Contents? Fixed { get; set; }
    /// <summary>Verweis auf Datenquelle.</summary>
    public Ref? Source { get; set; }
    /// <summary>Weitere Verweise (<c>ExtendedDataValue.DataSourceReferences</c>, eingebettete Datenquellen).</summary>
    public List<Ref>? Sources { get; set; }
}

/// <summary>Längen- und Pflichtregeln (<c>DataSourceConstraints</c>).</summary>
public sealed class Constraints
{
    /// <summary>Höchstlänge (0 = unbegrenzt).</summary>
    public int Length { get; set; }
    /// <summary>Mindestlänge.</summary>
    public int MinLength { get; set; }
    /// <summary>Feste Länge.</summary>
    public bool FixedLength { get; set; }
    /// <summary>Pflichtwert.</summary>
    public bool IsRequired { get; set; }
}

/// <summary>Inhaltsmaske.</summary>
public sealed class ContentMask
{
    /// <summary>Maske aktiv.</summary>
    public bool HasMaskedContents { get; set; }
    /// <summary>Maske.</summary>
    public string? ContentsMask { get; set; }
    /// <summary>Maskenzeichen (Standard „*“).</summary>
    public string MaskValue { get; set; } = "*";
}

/// <summary>Gemeinsame Felder aller Datenquellen (Variablen, Funktionen, Felder, Objekte).</summary>
public abstract class DataSourceBase
{
    /// <summary>Id.</summary>
    public Guid Id { get; set; }
    /// <summary>Name.</summary>
    public string Name { get; set; } = "";
    /// <summary>Beschreibung.</summary>
    public string? Description { get; set; }
    /// <summary>Originaler Typname (<c>Type</c>-Attribut).</summary>
    public string TypeName { get; set; } = "";
    /// <summary>Beispielwert (Vorschau).</summary>
    public Contents? SampleValue { get; set; }
    /// <summary>Beispielwert automatisch erzeugt.</summary>
    public bool IsSampleValueAutoGenerated { get; set; } = true;
    /// <summary>Wert stammt aus anderer Datenquelle.</summary>
    public Ref? DataSourceReference { get; set; }
    /// <summary>Zeichenvorrat (GUID eines Datenformats).</summary>
    public Guid? FormatId { get; set; }
    /// <summary>Name des Zeichenvorrats, falls bekannt.</summary>
    public string? FormatName { get; set; }
    /// <summary>Zeichen bei eigenem Zeichenvorrat.</summary>
    public string? AllowedCharactersForCustomFormat { get; set; }
    /// <summary>Längenregeln.</summary>
    public Constraints? Constraints { get; set; }
    /// <summary>Inhaltsmaske.</summary>
    public ContentMask? Mask { get; set; }
    /// <summary>Überschriebener Wert (Formular).</summary>
    public bool IsOverloaded { get; set; }
    /// <summary>Aktionen bei Wertänderung (nur Struktur, nicht ausgeführt).</summary>
    public List<StructureNode>? Actions { get; set; }
    /// <summary>Unbekannte Elemente.</summary>
    public List<RawElement>? Unknown { get; set; }
}

// ---------------------------------------------------------------- Variablen

/// <summary>Variable, Zähler, Datum/Zeit.</summary>
public sealed class Variable : DataSourceBase
{
    /// <summary>Abgeleiteter Typ.</summary>
    public VariableType Kind { get; set; }
    /// <summary>Initialwert.</summary>
    public Contents? DefaultValue { get; set; }
    /// <summary>Minimum aktiv.</summary>
    public bool HasMinimumValue { get; set; }
    /// <summary>Minimum.</summary>
    public Contents? MinimumValue { get; set; }
    /// <summary>Maximum aktiv.</summary>
    public bool HasMaximumValue { get; set; }
    /// <summary>Maximum.</summary>
    public Contents? MaximumValue { get; set; }
    /// <summary>Abfragetext.</summary>
    public string PromptText { get; set; } = "";
    /// <summary>Abfragereihenfolge (-1 = keine).</summary>
    public int PromptOrder { get; set; } = -1;
    /// <summary>True = beim Druck nicht abfragen.</summary>
    public bool IsNotPrompted { get; set; }
    /// <summary>Zählerrichtung.</summary>
    public IncrementType IncrementType { get; set; }
    /// <summary>Schrittweite.</summary>
    public int Step { get; set; } = 1;
    /// <summary>Wiederholung (Etiketten je Wert).</summary>
    public int Count { get; set; } = 1;
    /// <summary>Zähler: Druckerzähler.</summary>
    public DeviceObjectsUsageType DeviceInternalCounterType { get; set; }
    /// <summary>Zähler: Rücksetzen bei Min/Max.</summary>
    public bool HasRolloverOnMinimumMaximumValue { get; set; }
    /// <summary>Zähler: Rücksetzen bei Änderung einer Datenquelle.</summary>
    public bool HasRolloverOnVariableChange { get; set; }
    /// <summary>Datenquelle für Rücksetzen.</summary>
    public Ref? VariableChangeDataSourceReference { get; set; }
    /// <summary>Zähler: Rücksetzen bei Datumswechsel.</summary>
    public bool HasRolloverOnDateChange { get; set; }
    /// <summary>Art des Datumswechsels.</summary>
    public DateRolloverType DateRolloverChangeType { get; set; }
    /// <summary>Wochentag für Rücksetzen (Rohwert).</summary>
    public int WeekRolloverChangeType { get; set; }
    /// <summary>Uhrzeit für Rücksetzen (OLE-Datum, Anteil des Tages).</summary>
    public double DayRolloverTime { get; set; }
    /// <summary>Mehrzeilig zulässig.</summary>
    public bool IsMultiline { get; set; } = true;
    /// <summary>Mehrzeiliger Umbruch aktiv.</summary>
    public bool MultilineEnabled { get; set; }
    /// <summary>Wortumbruch.</summary>
    public bool MultilineWordWrap { get; set; }
    /// <summary>Zeilenanzahl.</summary>
    public int MultilineNumberOfLines { get; set; } = 1;
    /// <summary>Zeilenlänge.</summary>
    public int MultilineLineLength { get; set; } = 10;
    /// <summary>Präfix.</summary>
    public string? Prefix { get; set; }
    /// <summary>Suffix.</summary>
    public string? Suffix { get; set; }
    /// <summary>Auffüllen.</summary>
    public VariablePadding Padding { get; set; }
    /// <summary>Auffüllzeichen.</summary>
    public string? PaddingValue { get; set; }
    /// <summary>Letzten Wert merken (.dvv).</summary>
    public bool IsDynamicValue { get; set; }
    /// <summary>Aktiv.</summary>
    public bool IsEnabled { get; set; } = true;
    /// <summary>Eigener ZPL-Schnipsel aktiv.</summary>
    public bool IsZplScriptDefinitionEnabled { get; set; }
    /// <summary>Eigener ZPL-Schnipsel (Text, nicht ausgeführt).</summary>
    public string? ZplScriptDefinition { get; set; }
    /// <summary>Druckermenge als Variable aktiv.</summary>
    public bool ZebraSpecialVariablesEnabled { get; set; }
    /// <summary>Art der Druckermenge.</summary>
    public ZebraSpecialVariableType ZebraSpecialVariableType { get; set; }
    /// <summary>Eingebettete Funktion (nur Struktur).</summary>
    public StructureNode? InternalFunction { get; set; }
}

/// <summary>Externe, globale oder Spezial-Datenquelle (System-/Global-Provider).</summary>
public sealed class SpecialDataSource : DataSourceBase
{
    /// <summary>Herkunftsliste (<c>ExternalVariables</c>, <c>SpecialDataSources</c> …).</summary>
    public string Collection { get; set; } = "";
    /// <summary>Alle Eigenschaften als Struktur.</summary>
    public StructureNode? Structure { get; set; }
}

// ---------------------------------------------------------------- Funktionen

/// <summary>Funktion (Datenquelle mit Eingängen).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "$type")]
[JsonDerivedType(typeof(ConcatenateFunction), "Concatenate")]
[JsonDerivedType(typeof(GS1128Function), "GS1128")]
[JsonDerivedType(typeof(ScriptFunction), "Script")]
[JsonDerivedType(typeof(SubsetFunction), "Subset")]
[JsonDerivedType(typeof(DateAddFunction), "DateAdd")]
[JsonDerivedType(typeof(LinearFunction), "Linear")]
[JsonDerivedType(typeof(LinkToFileFunction), "LinkToFile")]
[JsonDerivedType(typeof(GenericFunction), "Generic")]
public abstract class FunctionBase : DataSourceBase
{
    /// <summary>Ausgabeformat (roh).</summary>
    public string? OutputFormat { get; set; }
    /// <summary>Privat (nicht in der Liste sichtbar).</summary>
    public bool IsPrivate { get; set; }
    /// <summary>Eingänge.</summary>
    public List<Ref> InputDataSourceReferences { get; set; } = [];
}

/// <summary>Verketten.</summary>
public sealed class ConcatenateFunction : FunctionBase
{
    /// <summary>Trenner.</summary>
    public string Separator { get; set; } = "";
    /// <summary>Leere Werte auslassen.</summary>
    public bool IgnoreEmptyValues { get; set; }
    /// <summary>Werte in Reihenfolge.</summary>
    public List<DataValue> DataValues { get; set; } = [];
}

/// <summary>Ein GS1-Anwendungsbezeichner mit Wert.</summary>
public sealed class GS1128DataValue
{
    /// <summary>Interne Nummer des Anwendungsbezeichners (Katalog des Originals).</summary>
    public int ApplicationIdentifierId { get; set; }
    /// <summary>Multiplikator.</summary>
    public int Multiplier { get; set; }
    /// <summary>Prüfziffer automatisch.</summary>
    public bool AutoCheckDigitCalculation { get; set; }
    /// <summary>Wert (fest oder Verweis).</summary>
    public DataValue Value { get; set; } = new();
    /// <summary>Teilwerte (Struktur).</summary>
    public List<StructureNode>? DataValueParts { get; set; }
}

/// <summary>GS1-128-Strukturdaten.</summary>
public sealed class GS1128Function : FunctionBase
{
    /// <summary>Linke Klammer der Klarschrift.</summary>
    public string LeftSeparator { get; set; } = "(";
    /// <summary>Rechte Klammer der Klarschrift.</summary>
    public string RightSeparator { get; set; } = ")";
    /// <summary>Anwendungsbezeichner.</summary>
    public List<GS1128DataValue> DataValues { get; set; } = [];
    /// <summary>Ausgabefunktion ohne Formatierung.</summary>
    public Ref? OutputFunctionReference { get; set; }
}

/// <summary>Skript- bzw. Ausdrucksfunktion. Der Text wird nur übernommen, nie ausgeführt.</summary>
public sealed class ScriptFunction : FunctionBase
{
    /// <summary>Sprache.</summary>
    public ScriptType ScriptType { get; set; } = ScriptType.VBScript;
    /// <summary>Einzeiliger Ausdruck.</summary>
    public bool IsExpression { get; set; }
    /// <summary>Skripttext.</summary>
    public string? Script { get; set; }
}

/// <summary>Teilstring / n-tes Feld.</summary>
public sealed class SubsetFunction : FunctionBase
{
    /// <summary>Getrennte Felder statt fester Position.</summary>
    public bool Delimited { get; set; }
    /// <summary>Zu überspringende Zeichen.</summary>
    public int Offset { get; set; }
    /// <summary>Länge.</summary>
    public int SubstringLength { get; set; }
    /// <summary>Feldtrenner.</summary>
    public string Delimiter { get; set; } = ",";
    /// <summary>Textqualifizierer.</summary>
    public string? Separator { get; set; }
    /// <summary>Feldnummer.</summary>
    public int FieldNumber { get; set; }
}

/// <summary>Datumsversatz.</summary>
public sealed class DateAddFunction : FunctionBase
{
    /// <summary>Tage.</summary>
    public DataValue? Day { get; set; }
    /// <summary>Monate.</summary>
    public DataValue? Month { get; set; }
    /// <summary>Jahre.</summary>
    public DataValue? Year { get; set; }
}

/// <summary>Lineare Funktion a·x ± b.</summary>
public sealed class LinearFunction : FunctionBase
{
    /// <summary>Modus.</summary>
    public LinearMode Mode { get; set; }
    /// <summary>Faktor.</summary>
    public double Multiplier { get; set; } = 1;
    /// <summary>Summand.</summary>
    public double Addition { get; set; }
    /// <summary>Ausgabeformat.</summary>
    public NumberFormat? OutputFormatInfo { get; set; }
}

/// <summary>Dateiinhalt als Wert.</summary>
public sealed class LinkToFileFunction : FunctionBase
{
    /// <summary>Dateiname (fest oder Verweis).</summary>
    public DataValue? FileName { get; set; }
    /// <summary>Kodierung.</summary>
    public FileEncoding Encoding { get; set; }
}

/// <summary>Funktion, die als Parameterliste übernommen wird (HIBC, MaxiCode, Intelligent Mail, GS1 DataBar, EPC, NFC …).</summary>
public sealed class GenericFunction : FunctionBase
{
    /// <summary>Einfache Parameter (Elementname → Text).</summary>
    public Dictionary<string, string> Parameters { get; set; } = [];
    /// <summary>Parameter mit Datenwert oder Verweis.</summary>
    public Dictionary<string, DataValue> DataParameters { get; set; } = [];
    /// <summary>Strukturierte Parameter.</summary>
    public List<StructureNode> Structures { get; set; } = [];
}
