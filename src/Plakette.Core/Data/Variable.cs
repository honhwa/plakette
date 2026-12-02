// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Plakette.Core.Data;

/// <summary>Welche Zeichen ein Wert enthalten darf (Zeichensatz); bei Zählern auch der Zeichenvorrat, über den gezählt wird.</summary>
public enum AllowedCharacters
{
    /// <summary>Alle Zeichen.</summary>
    Any,
    /// <summary>Nur Ziffern 0–9.</summary>
    Digits,
    /// <summary>Buchstaben und Ziffern (Plakette 0.1: Unicode-Buchstaben, ASCII-Ziffern).</summary>
    Alphanumeric,
    /// <summary>Buchstaben A–Z, a–z.</summary>
    Letters,
    /// <summary>7-Bit-ASCII (Codes 0–127).</summary>
    Ascii7,
    /// <summary>Hexadezimal 0–9, A–F.</summary>
    Hexadecimal,
    /// <summary>Ziffern und Großbuchstaben 0–9, A–Z.</summary>
    DigitsAndUppercase,
    /// <summary>Eigener Zeichenvorrat (<see cref="Variable.CustomCharacters"/>).</summary>
    Custom,
    /// <summary>Zeichensatz von Code 39.</summary>
    Code39,
    /// <summary>Code 128, Codesatz A.</summary>
    Code128A,
    /// <summary>Code 128, Codesatz B.</summary>
    Code128B,
    /// <summary>Code 128, Codesatz C.</summary>
    Code128C,
    /// <summary>Code 128 (automatisch).</summary>
    Code128,
    /// <summary>Zeichensatz von Codabar.</summary>
    Codabar,
    /// <summary>Interleaved 2 of 5 (Ziffern).</summary>
    Interleaved2of5,
    /// <summary>Numerisches Feld: Ziffern und Minus.</summary>
    NumericField,
    /// <summary>Zeichencodes 1–255 (Smart).</summary>
    Smart,
}

/// <summary>Datentyp einer Eingabe.</summary>
public enum InputDataType
{
    /// <summary>Text.</summary>
    Text,
    /// <summary>Datum (Eingabe- und Ausgabeformat).</summary>
    Date,
    /// <summary>Uhrzeit.</summary>
    Time,
    /// <summary>Gleitkommazahl.</summary>
    Number,
    /// <summary>Währung.</summary>
    Currency,
    /// <summary>Ganzzahl.</summary>
    Integer,
}

/// <summary>Auffüllen eines Werts auf seine Länge.</summary>
public enum PaddingMode
{
    /// <summary>Nicht auffüllen.</summary>
    None,
    /// <summary>Links auffüllen.</summary>
    Left,
    /// <summary>Rechts auffüllen.</summary>
    Right,
    /// <summary>Beidseitig (Wert in der Mitte).</summary>
    Both,
}

/// <summary>Ob ein Wert im Drucker entsteht (Druckerzähler, Druckeruhr) oder vom Rechner kommt.</summary>
public enum PrinterResourceUse
{
    /// <summary>Immer der Rechner.</summary>
    Never,
    /// <summary>Immer der Drucker; kann er es nicht, ist es ein Fehler.</summary>
    Always,
    /// <summary>Der Drucker, wenn er es kann, sonst der Rechner.</summary>
    IfSupported,
}

/// <summary>Wie ein Zähler zählt.</summary>
public enum CounterMode
{
    /// <summary>Ganze Zahlen (<see cref="CounterVariable.Start"/>, Plakette 0.1).</summary>
    Numeric,
    /// <summary>Smart: Ziffern, Klein- und Großbuchstaben je mit Übertrag, andere Zeichen bleiben (A12 → A13, AZ9 → BA0).</summary>
    Smart,
    /// <summary>Über den Zeichenvorrat von <see cref="Variable.Allowed"/> (z. B. hexadezimal) wie ein Kilometerzähler.</summary>
    CharacterSet,
}

/// <summary>Wann ein Zähler mit dem Datum bzw. der Uhrzeit auf den Startwert zurückspringt.</summary>
public enum CounterResetKind
{
    /// <summary>Jede Sekunde.</summary>
    Second,
    /// <summary>Jede Minute.</summary>
    Minute,
    /// <summary>Jede Stunde.</summary>
    Hour,
    /// <summary>Bei jedem Datumswechsel.</summary>
    Date,
    /// <summary>An einem Tag des Monats.</summary>
    DayOfMonth,
    /// <summary>Bei jedem Monatswechsel.</summary>
    Month,
    /// <summary>Bei jedem Jahreswechsel.</summary>
    Year,
    /// <summary>Bei Wechsel der Kalenderwoche bzw. am gewählten Wochentag.</summary>
    Weekday,
    /// <summary>Beim Überschreiten einer Tageszeit.</summary>
    TimeOfDay,
}

/// <summary>Was eine Datum/Uhrzeit-Variable zeigt.</summary>
public enum DateTimeContent
{
    /// <summary>Datum und Uhrzeit nach dem Formatmuster (Plakette 0.1).</summary>
    DateTime,
    /// <summary>Aktuelles Datum.</summary>
    Date,
    /// <summary>Aktuelle Uhrzeit.</summary>
    Time,
}

/// <summary>Werte, die Plakette selbst liefert (Sondervariablen und interne Variablen).</summary>
public enum SpecialValue
{
    /// <summary>Angeforderte Menge des Auftrags.</summary>
    Quantity,
    /// <summary>Kopien je Etikett.</summary>
    Copies,
    /// <summary>Etiketten je Schnitt.</summary>
    CutQuantity,
    /// <summary>Nummer des Etiketts im Auftrag (1-basiert).</summary>
    LabelNumber,
    /// <summary>Insgesamt gedruckte Menge.</summary>
    TotalPrinted,
    /// <summary>Menge des aktuellen Stapels.</summary>
    BatchQuantity,
    /// <summary>Name des Druckers.</summary>
    PrinterName,
    /// <summary>Name des Standarddruckers.</summary>
    DefaultPrinterName,
    /// <summary>Benutzername.</summary>
    UserName,
    /// <summary>Benutzername des Systems (mit Domäne).</summary>
    SystemUserName,
    /// <summary>Rechnername.</summary>
    ComputerName,
    /// <summary>Dateiname des Etiketts mit Pfad.</summary>
    LabelFileName,
    /// <summary>Kurzer Name des Etiketts.</summary>
    ShortLabelName,
    /// <summary>Revision des Etiketts.</summary>
    LabelRevision,
    /// <summary>Dateiname der Solution.</summary>
    SolutionFileName,
    /// <summary>Kurzer Dateiname der Solution.</summary>
    ShortSolutionFileName,
    /// <summary>Pfad der Solution.</summary>
    SolutionFilePath,
    /// <summary>Name des Formulars.</summary>
    FormName,
    /// <summary>Datum (Systemformat).</summary>
    Date,
    /// <summary>Tag des Monats.</summary>
    DateDay,
    /// <summary>Monat.</summary>
    DateMonth,
    /// <summary>Jahr.</summary>
    DateYear,
    /// <summary>Uhrzeit (Systemformat).</summary>
    Time,
    /// <summary>Stunde.</summary>
    TimeHour,
    /// <summary>Minute.</summary>
    TimeMinute,
    /// <summary>Sekunde.</summary>
    TimeSecond,
    /// <summary>Dateiname der Eingangsdaten (Hotfolder, Befehlsdatei).</summary>
    DataFileName,
    /// <summary>Name des Auslösers.</summary>
    TriggerName,
    /// <summary>Hostname.</summary>
    HostName,
    /// <summary>Entfernte IP-Adresse.</summary>
    RemoteIp,
    /// <summary>Port.</summary>
    Port,
    /// <summary>Abfragezeichenfolge einer HTTP-Anfrage.</summary>
    HttpQuery,
    /// <summary>Tabellenname.</summary>
    TableName,
    /// <summary>Anzahl zurückgegebener Zeilen.</summary>
    RowsReturned,
    /// <summary>Fehlertext der letzten Aktion.</summary>
    LastActionError,
}

/// <summary>Zahlenformat für Gleitkomma- und Währungswerte.</summary>
public sealed class NumberFormatSettings
{
    /// <summary>Dezimaltrenner; null = Kultur.</summary>
    public string? DecimalSeparator { get; set; }

    /// <summary>Nachkommastellen (0 … 15); null = automatisch.</summary>
    public int? Decimals { get; set; }

    /// <summary>Tausendertrenner verwenden.</summary>
    public bool UseThousandsSeparator { get; set; }

    /// <summary>Tausendertrenner; null = Kultur.</summary>
    public string? ThousandsSeparator { get; set; }

    /// <summary>Währungssymbol; null = keins bzw. Kultur.</summary>
    public string? CurrencySymbol { get; set; }

    /// <summary>Muster für positive Werte mit „n“ für die Zahl und „$“ für das Symbol (z. B. „n $“); null = Kultur.</summary>
    public string? PositivePattern { get; set; }

    /// <summary>Muster für negative Werte (z. B. „-n $“); null = Kultur.</summary>
    public string? NegativePattern { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Mehrzeilige Ausgabe eines Werts.</summary>
public sealed class MultilineSettings
{
    /// <summary>Anzahl Zeilen (≥ 1).</summary>
    public int Lines { get; set; } = 1;

    /// <summary>Zeichen je Zeile (≥ 1).</summary>
    public int LineLength { get; set; } = 10;

    /// <summary>An Wortgrenzen umbrechen.</summary>
    public bool WordWrap { get; set; } = true;

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>Rücksetzen eines Zählers mit Datum bzw. Uhrzeit.</summary>
public sealed class CounterDateReset
{
    /// <summary>Wann zurückgesetzt wird.</summary>
    public CounterResetKind Kind { get; set; } = CounterResetKind.Date;

    /// <summary>Tag des Monats (1 … 31) bei <see cref="CounterResetKind.DayOfMonth"/>; Wochentag (1 = Montag … 7) bei <see cref="CounterResetKind.Weekday"/>; null = Wechsel.</summary>
    public int? Day { get; set; }

    /// <summary>Tageszeit „HH:mm:ss“ bei <see cref="CounterResetKind.TimeOfDay"/>.</summary>
    public string? Time { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>
/// Eine Variable des Etiketts; ihr Wert ersetzt den Platzhalter <c>{Name}</c>. Die gemeinsamen Eigenschaften gelten für
/// jede Art: Regeln für den Wert (Zeichen, Länge, Bereich) und die Ausgabe (Präfix, Suffix, Auffüllen, mehrzeilig) in der
/// Reihenfolge Auffüllen → Präfix/Suffix → Mehrzeilig.
/// </summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(PromptVariable), "prompt")]
[JsonDerivedType(typeof(CounterVariable), "counter")]
[JsonDerivedType(typeof(DateTimeVariable), "datetime")]
[JsonDerivedType(typeof(ConstantVariable), "constant")]
[JsonDerivedType(typeof(SpecialVariable), "special")]
[JsonDerivedType(typeof(GlobalVariableReference), "global")]
public abstract partial class Variable
{
    /// <summary>Größte Länge eines Namens.</summary>
    public const int MaxNameLength = 50;

    /// <summary>Größte erlaubte Höchstlänge.</summary>
    public const int MaxLengthLimit = 4000;

    /// <summary>Name: Buchstabe oder Unterstrich, dann Buchstaben, Ziffern, Unterstriche (höchstens 50 Zeichen); eindeutig ohne Groß-/Kleinschreibung im ganzen Namensraum des Etiketts.</summary>
    public string Name { get; set; } = "";

    /// <summary>Freie Beschreibung.</summary>
    public string Description { get; set; } = "";

    /// <summary>Beispielwert für die Vorschau im Designer, wenn es noch keinen Wert gibt; null = automatisch.</summary>
    public string? SampleValue { get; set; }

    /// <summary>Erlaubte Zeichen (bei Zählern mit <see cref="CounterMode.CharacterSet"/> auch der Zeichenvorrat).</summary>
    public AllowedCharacters Allowed { get; set; } = AllowedCharacters.Any;

    /// <summary>Zeichenvorrat bei <see cref="AllowedCharacters.Custom"/>.</summary>
    public string? CustomCharacters { get; set; }

    /// <summary>Höchstlänge (1 … 4000); null = ohne Grenze. Auf diese Länge wird auch aufgefüllt.</summary>
    public int? MaxLength { get; set; }

    /// <summary>Mindestlänge; null = ohne Grenze.</summary>
    public int? MinLength { get; set; }

    /// <summary>Der Wert muss genau <see cref="MaxLength"/> Zeichen lang sein.</summary>
    public bool FixedLength { get; set; }

    /// <summary>Kleinster Wert (Zahl, Datum oder Text je nach Datentyp); null = ohne Grenze.</summary>
    public string? Minimum { get; set; }

    /// <summary>Größter Wert; null = ohne Grenze.</summary>
    public string? Maximum { get; set; }

    /// <summary>Text vor dem Wert; null = keiner.</summary>
    public string? Prefix { get; set; }

    /// <summary>Text nach dem Wert; null = keiner.</summary>
    public string? Suffix { get; set; }

    /// <summary>Auffüllen auf <see cref="MaxLength"/>.</summary>
    public PaddingMode Padding { get; set; } = PaddingMode.None;

    /// <summary>Füllzeichen (genau ein Zeichen).</summary>
    public string PadCharacter { get; set; } = " ";

    /// <summary>Mehrzeilige Ausgabe; null = einzeilig.</summary>
    public MultilineSettings? Multiline { get; set; }

    /// <summary>Kultur der Ausgabe (z. B. „de-DE“ für Monatsnamen und Zahlen); null = Kultur des Programms.</summary>
    public string? Culture { get; set; }

    /// <summary>Den zuletzt verwendeten Wert merken (dynamischer Wert, Datei neben dem Etikett).</summary>
    public bool RememberLastValue { get; set; }

    /// <summary>
    /// Inhaltsmaske der Ausgabe (B8, DA-022): jedes <see cref="MaskCharacter"/> wird der Reihe nach durch ein Zeichen des
    /// (aufgefüllten) Werts ersetzt, alles andere bleibt; überzählige Zeichen des Werts folgen am Ende. Null = keine Maske.
    /// </summary>
    public string? Mask { get; set; }

    /// <summary>Maskenzeichen der Inhaltsmaske (genau ein Zeichen).</summary>
    public string MaskCharacter { get; set; } = "*";

    /// <summary>Aktiv; aus = die Variable hat einen leeren Wert, wird nicht abgefragt und nicht geprüft (B8).</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Wert aus einer anderen Datenquelle (verknüpfte Datenquelle, DA-010/DA-571): der Name der Datenquelle, deren Wert
    /// diese Variable übernimmt (Regeln und Ausgabe der Variablen gelten weiter); eine Eingabe wird dann nicht abgefragt
    /// (DA-239). Null = eigener Wert.
    /// </summary>
    public string? ValueFrom { get; set; }

    /// <summary>Eigene ZPL vor jedem Feld, das die Variable verwendet (B8 speichert, ausgegeben vom Druck, B10); null = keine.</summary>
    public Model.CustomCode? ZplBefore { get; set; }

    /// <summary>Eigene ZPL nach jedem Feld, das die Variable verwendet (B10); null = keine.</summary>
    public Model.CustomCode? ZplAfter { get; set; }

    /// <summary>Aktionen, wenn sich der Wert ändert (Formulare, B16); ohne Wirkung auf den Ausdruck.</summary>
    public List<Model.FormAction> OnChange { get; set; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Taugt <paramref name="name"/> als Name einer Datenquelle (<c>^[\p{L}_][\p{L}\p{Nd}_]{0,49}$</c>)?</summary>
    public static bool IsValidName(string? name) => name is not null && NamePattern().IsMatch(name);

    [GeneratedRegex(@"^[\p{L}_][\p{L}\p{Nd}_]{0,49}\z", RegexOptions.CultureInvariant)]
    private static partial Regex NamePattern();
}

/// <summary>Eingabe, die beim Druck abgefragt wird (Druckdialog oder <c>--var Name=Wert</c>).</summary>
public sealed class PromptVariable : Variable
{
    /// <summary>Frage beim Druck; leer = der Name.</summary>
    public string Prompt { get; set; } = "";

    /// <summary>Wert, wenn nichts eingegeben wird (Initialwert).</summary>
    public string DefaultValue { get; set; } = "";

    /// <summary>Eine Eingabe ist nötig (leer ist ein Fehler).</summary>
    public bool Required { get; set; }

    /// <summary>Beim Druck abfragen; aus = der Standardwert gilt ohne Frage.</summary>
    public bool AskAtPrint { get; set; } = true;

    /// <summary>Stelle in der Reihenfolge der Abfragen (kleiner zuerst); null = Reihenfolge der Liste.</summary>
    public int? PromptOrder { get; set; }

    /// <summary>Datentyp.</summary>
    public InputDataType DataType { get; set; } = InputDataType.Text;

    /// <summary>Eingabeformat bei Datum/Uhrzeit (gleiche Schreibweise wie <see cref="DateTimeVariable.Format"/>); null = Kultur.</summary>
    public string? InputFormat { get; set; }

    /// <summary>Ausgabeformat bei Datum/Uhrzeit; null = wie eingegeben.</summary>
    public string? OutputFormat { get; set; }

    /// <summary>Zahlenformat der Eingabe (Gleitkomma, Währung); null = Kultur.</summary>
    public NumberFormatSettings? InputNumberFormat { get; set; }

    /// <summary>Zahlenformat der Ausgabe; null = wie die Eingabe.</summary>
    public NumberFormatSettings? OutputNumberFormat { get; set; }

    /// <summary>Werte zur Auswahl (Auswahlliste); leer = freie Eingabe.</summary>
    public List<string> Choices { get; set; } = [];

    /// <summary>Nur Werte aus <see cref="Choices"/> sind erlaubt.</summary>
    public bool ChoicesOnly { get; set; }

    /// <summary>
    /// B17: Wert von einem seriellen Gerät lesen (Waage, Scanner): beim Druck automatisch oder auf Knopfdruck; null = nur
    /// Eingabe.
    /// </summary>
    public Devices.Serial.SerialInputSettings? SerialInput { get; set; }
}

/// <summary>Zähler: Wert für Etikett i = Start + Step × (i / RepeatEach), Ganzzahldivision (bei <see cref="CounterMode.Numeric"/>).</summary>
public sealed class CounterVariable : Variable
{
    /// <summary>Größte Stellenzahl beim Auffüllen.</summary>
    public const int MaxDigits = 20;

    /// <summary>Startwert (numerisch).</summary>
    public long Start { get; set; } = 1;

    /// <summary>Startwert bei <see cref="CounterMode.Smart"/> und <see cref="CounterMode.CharacterSet"/> (z. B. „A00“); null = aus <see cref="Start"/>.</summary>
    public string? StartText { get; set; }

    /// <summary>Schrittweite (≠ 0); negativ = abwärts.</summary>
    public long Step { get; set; } = 1;

    /// <summary>Jeder Wert gilt für so viele Etiketten (≥ 1).</summary>
    public int RepeatEach { get; set; } = 1;

    /// <summary>0 = keine Auffüllung, sonst links mit '0' auf so viele Stellen.</summary>
    public int Digits { get; set; }

    /// <summary>Startwert beim Druck abfragen.</summary>
    public bool PromptForStart { get; set; }

    /// <summary>Wie gezählt wird.</summary>
    public CounterMode Mode { get; set; } = CounterMode.Numeric;

    /// <summary>Beim Überschreiten von <see cref="Variable.Maximum"/> bzw. Unterschreiten von <see cref="Variable.Minimum"/> neu beginnen.</summary>
    public bool RolloverAtLimits { get; set; }

    /// <summary>Auf den Startwert zurück, wenn sich diese Datenquelle ändert; null = nie.</summary>
    public string? ResetOnChangeOf { get; set; }

    /// <summary>Mit Datum bzw. Uhrzeit zurücksetzen; null = nie.</summary>
    public CounterDateReset? DateReset { get; set; }

    /// <summary>Druckerzähler (<c>^SN</c>/<c>^SF</c>) statt fertiger Werte.</summary>
    public PrinterResourceUse PrinterCounter { get; set; } = PrinterResourceUse.Never;
}

/// <summary>Datum und Uhrzeit des Auftrags, verschoben um die Versätze.</summary>
public sealed class DateTimeVariable : Variable
{
    /// <summary>Standard-Formatmuster.</summary>
    public const string DefaultFormat = "dd.MM.yyyy";
    /// <summary>Größte Verschiebung in Tagen (in beide Richtungen).</summary>
    public const int MaxOffsetDays = 36500;

    /// <summary>Formatmuster (.NET, erweitert in B8 um J, JJJ, W, WW, N und {AM,PM}), z. B. „dd.MM.yyyy“.</summary>
    public string Format { get; set; } = DefaultFormat;

    /// <summary>Was die Variable zeigt.</summary>
    public DateTimeContent Kind { get; set; } = DateTimeContent.DateTime;

    /// <summary>Verschiebung in Tagen (−36500 … 36500), z. B. für ein Mindesthaltbarkeitsdatum.</summary>
    public int OffsetDays { get; set; }

    /// <summary>Verschiebung in Monaten.</summary>
    public int OffsetMonths { get; set; }

    /// <summary>Verschiebung in Jahren.</summary>
    public int OffsetYears { get; set; }

    /// <summary>Verschiebung in Stunden.</summary>
    public int OffsetHours { get; set; }

    /// <summary>Verschiebung in Minuten.</summary>
    public int OffsetMinutes { get; set; }

    /// <summary>Verschiebung in Sekunden.</summary>
    public int OffsetSeconds { get; set; }

    /// <summary>Druckeruhr (<c>^FC</c>) statt der Uhr des Rechners.</summary>
    public PrinterResourceUse PrinterClock { get; set; } = PrinterResourceUse.Never;

    /// <summary>Zeitzone (IANA- oder Windows-Kennung, z. B. „Europe/Berlin“, „UTC“); null = Zeitzone des Rechners (B8, IC-506).</summary>
    public string? TimeZone { get; set; }
}

/// <summary>Fester Wert unter einem Namen.</summary>
public sealed class ConstantVariable : Variable
{
    /// <summary>Der Wert.</summary>
    public string Value { get; set; } = "";
}

/// <summary>Sondervariable: ein Wert, den Plakette liefert (Menge, Etikett-Nr., Druckername, Benutzer …).</summary>
public sealed class SpecialVariable : Variable
{
    /// <summary>Welcher Wert.</summary>
    public SpecialValue Value { get; set; } = SpecialValue.LabelNumber;
}

/// <summary>Verweis auf eine globale Variable (gemeinsam für alle Etiketten, Wert bleibt über Neustarts erhalten).</summary>
public sealed class GlobalVariableReference : Variable
{
    /// <summary>Name der globalen Variablen im Speicher der globalen Variablen; leer = wie <see cref="Variable.Name"/>.</summary>
    public string GlobalName { get; set; } = "";
}
