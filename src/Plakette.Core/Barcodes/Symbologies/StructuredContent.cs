// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Resources;

namespace Plakette.Core.Barcodes.Symbologies;

/// <summary>Ein Datenbezeichner nach ANSI MH10.8.2 (ASC Data Identifier) im Katalog.</summary>
/// <param name="Identifier">Datenbezeichner, z. B. „1P“.</param>
/// <param name="ShortTitle">Kurztitel (feste englische Kurzform der Norm).</param>
/// <param name="Title">Titel (feste englische Bezeichnung der Norm).</param>
/// <param name="Kind">Inhalt: „n“ numerisch, „an“ alphanumerisch, „a“ alphabetisch.</param>
public sealed record Mh10Identifier(string Identifier, string ShortTitle, string Title, string Kind);

/// <summary>
/// Inhalte strukturierter Barcodes aus den Feldern der Datenfunktionen (Kapitel 15 §4.8 „Funktionen“): HIBC (HIBCC
/// LIC 2.5/2.6), ANSI MH10.8.2, Transfer Data Syntax nach ISO/IEC 15434, MaxiCode-Nachricht (UPS) und USPS Intelligent
/// Mail. HIBC, MH10.8.2 und ISO/IEC 15434 wertet die Daten-Engine aus (B8, <see cref="FunctionEvaluators"/>), MaxiCode
/// und Intelligent Mail baut diese Klasse (dort angemeldet); der Designer (B6) zeigt mit denselben Auswertungen die
/// Vorschau. Fehler kommen als übersetzte Meldung zurück (<see cref="FormatException"/>).
/// </summary>
public static class StructuredContent
{
    /// <summary>Datensatztrenner (RS, U+001E).</summary>
    public const char RecordSeparator = '\u001E';
    /// <summary>Gruppentrenner (GS, U+001D).</summary>
    public const char GroupSeparator = '\u001D';
    /// <summary>Übertragungsende (EOT, U+0004).</summary>
    public const char EndOfTransmission = '\u0004';

    /// <summary>Umschlag von ISO/IEC 15434: „[)&gt;“ + RS.</summary>
    public const string Envelope = "[)>\u001E";

    // ---------------- HIBC ----------------

    /// <summary>
    /// HIBC LIC: Primärteil „+“ + Hersteller (4 Zeichen, erstes ein Buchstabe) + Produkt (1 … 18) + Einheit (eine Ziffer),
    /// Sekundärteil nach Präfix (+, $, $$, $+, $$+) mit Menge, Datum (Formatkennung), Charge bzw. Seriennummer, ab 2.6
    /// Produktionsdatum als „/16D“; verkettet mit „/“; ein getrennter Sekundärcode trägt das Prüfzeichen der
    /// Primärfunktion als Verbindungszeichen. Am Ende das Prüfzeichen Modulo 43 über alle Zeichen.
    /// </summary>
    /// <remarks>Die Auswertung ist die der Daten-Engine (B8, <see cref="FunctionEvaluators"/>).</remarks>
    /// <exception cref="FormatException">Ein Feld passt nicht (übersetzte Meldung).</exception>
    public static string Hibc(HibcFunction function, Func<string, string> resolve) => FunctionAdapters.Evaluate(function, resolve);

    // ---------------- ANSI MH10.8.2 ----------------

    /// <summary>Katalog häufiger Datenbezeichner nach ANSI MH10.8.2 (Auswahl, Kennungen und Bezeichnungen der Norm).</summary>
    public static IReadOnlyList<Mh10Identifier> Mh10Catalog { get; } =
    [
        new("B", "CONTAINER TYPE", "Container type", "an"),
        new("1B", "RETURNABLE CONTAINER", "Returnable container identification", "an"),
        new("D", "DATE", "Date (YYMMDD)", "n"),
        new("6D", "DATE", "Date (YYYYMMDD)", "n"),
        new("14D", "EXPIRY DATE", "Expiration date (YYYYMMDD)", "n"),
        new("16D", "PROD DATE", "Production date (YYYYMMDD)", "n"),
        new("J", "LICENSE PLATE", "License plate (transport unit)", "an"),
        new("1J", "UNIQUE LICENSE PLATE", "Unique license plate number", "an"),
        new("K", "ORDER", "Customer order number", "an"),
        new("1K", "SUPPLIER ORDER", "Supplier order number", "an"),
        new("2K", "BILL OF LADING", "Bill of lading number", "an"),
        new("4L", "COUNTRY OF ORIGIN", "Country of origin (ISO 3166)", "a"),
        new("N", "INDUSTRY", "Industry assigned code", "an"),
        new("P", "CUSTOMER PART", "Item identification code assigned by customer", "an"),
        new("1P", "SUPPLIER PART", "Item identification code assigned by supplier", "an"),
        new("2P", "REVISION", "Code assigned to specify the revision level", "an"),
        new("30P", "TRACE PART", "Traceable item identification", "an"),
        new("Q", "QUANTITY", "Quantity, number of pieces", "n"),
        new("7Q", "QUANTITY UOM", "Quantity and unit of measure", "an"),
        new("S", "SERIAL", "Serial number assigned by supplier", "an"),
        new("1S", "ADDITIONAL SERIAL", "Additional code assigned by supplier", "an"),
        new("3S", "PACKAGE ID", "Unique package identification", "an"),
        new("25S", "UII", "Unique item identifier (UII)", "an"),
        new("T", "TRACEABILITY", "Traceability number assigned by customer", "an"),
        new("1T", "LOT", "Traceability number assigned by supplier (lot/batch)", "an"),
        new("V", "SUPPLIER", "Supplier code assigned by customer", "an"),
        new("2V", "SUPPLIER ID", "Supplier identification (DUNS)", "an"),
        new("Z", "MUTUAL", "Mutually defined", "an"),
        new("20Z", "FREE TEXT", "Free text", "an"),
    ];

    /// <summary>
    /// Daten nach MH10.8.2: je Element Datenbezeichner und Wert, getrennt durch GS. Numerische Bezeichner (Katalog)
    /// brauchen Ziffern.
    /// </summary>
    /// <remarks>Die Auswertung ist die der Daten-Engine (B8, <see cref="FunctionEvaluators"/>); Werte bleiben unverändert.</remarks>
    /// <exception cref="FormatException">Bezeichner leer oder Wert passt nicht (übersetzte Meldung).</exception>
    public static string Mh10(IEnumerable<(string Identifier, string Value)> elements)
    {
        ArgumentNullException.ThrowIfNull(elements);
        var function = new Mh10Function { Elements = [.. elements.Select(e => new Mh10Element { Identifier = e.Identifier, Value = e.Value })] };
        return FunctionAdapters.Evaluate(function, value => value);
    }

    // ---------------- ISO/IEC 15434 ----------------

    /// <summary>Formatkennung eines Blocks.</summary>
    public static string FormatCode(TransferSyntaxFormat format) => format switch
    {
        TransferSyntaxFormat.Transportation => "01",
        TransferSyntaxFormat.CompleteEdi => "02",
        TransferSyntaxFormat.X12 => "03",
        TransferSyntaxFormat.Edifact => "04",
        TransferSyntaxFormat.Gs1 => "05",
        TransferSyntaxFormat.Mh10 => "06",
        TransferSyntaxFormat.FreeText => "07",
        TransferSyntaxFormat.Cii => "08",
        TransferSyntaxFormat.Binary => "09",
        TransferSyntaxFormat.Reserved => "10",
        TransferSyntaxFormat.Asn => "11",
        _ => "12",
    };

    /// <summary>
    /// Nachricht nach ISO/IEC 15434: „[)&gt;“ RS, je Block Formatkennung mit Kopf (Version, Release, Edition bzw. bei
    /// Binärdaten Datentyp, Kompression, Bytes), GS, Datenelemente getrennt durch GS, RS; am Ende EOT.
    /// </summary>
    /// <remarks>Die Auswertung ist die der Daten-Engine (B8, <see cref="FunctionEvaluators"/>).</remarks>
    /// <exception cref="FormatException">Kein Block (übersetzte Meldung).</exception>
    public static string TransferSyntax(IEnumerable<TransferSyntaxBlock> blocks, Func<string, string> resolve)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        return FunctionAdapters.Evaluate(new TransferSyntaxFunction { Blocks = [.. blocks] }, resolve);
    }

    /// <summary>
    /// Prüft eine Nachricht nach ISO/IEC 15434 im Barcode-Inhalt: Umschlag „[)&gt;“ RS, Blöcke mit zweistelliger
    /// Formatkennung, jeder mit RS abgeschlossen, EOT am Ende. Null = in Ordnung oder kein Umschlag.
    /// </summary>
    public static string? ValidateTransferSyntax(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (!content.StartsWith("[)>", StringComparison.Ordinal)) return null;
        if (!content.StartsWith(Envelope, StringComparison.Ordinal) || !content.EndsWith(RecordSeparator.ToString() + EndOfTransmission, StringComparison.Ordinal))
            return BarcodeStrings.Barcode_Tds_Envelope;
        var blocks = content[Envelope.Length..^2].Split(RecordSeparator);
        foreach (var block in blocks)
            if (block.Length < 2 || !char.IsAsciiDigit(block[0]) || !char.IsAsciiDigit(block[1])) return BarcodeStrings.Barcode_Tds_Envelope;
        return null;
    }

    // ---------------- MaxiCode (UPS) ----------------

    /// <summary>
    /// Strukturierte MaxiCode-Nachricht (Trägernachricht nach UPS): „[)&gt;“ RS „01“ GS Kopf (Standard „96“), dann
    /// Postleitzahl, Land, Serviceklasse, Sendungsnummer, SCAC, Konto, Abholtag, Sendungs-Id, Paket x/y, Gewicht,
    /// Adressprüfung, Adresse, Stadt, Bundesstaat – getrennt durch GS, RS EOT am Ende. Unstrukturiert: die Daten.
    /// </summary>
    /// <exception cref="FormatException">Postleitzahl, Land oder Serviceklasse passen nicht (übersetzte Meldung).</exception>
    public static string MaxiCode(MaxiCodeFunction function, Func<string, string> resolve)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(resolve);
        if (!function.Structured) return resolve(function.UnstructuredData ?? "");
        string postal = resolve(function.PostalCode ?? "") + resolve(function.PostalCodeExtension ?? "");
        bool ok = function.PostalCodeType switch
        {
            MaxiCodePostalCode.Five => postal.Length == 5 && postal.All(char.IsAsciiDigit),
            MaxiCodePostalCode.Nine or MaxiCodePostalCode.FivePlusFour => postal.Length == 9 && postal.All(char.IsAsciiDigit),
            MaxiCodePostalCode.SixAlphanumeric => postal.Length == 6 && postal.All(char.IsAsciiLetterOrDigit),
            _ => postal.Length is 5 or 9 && postal.All(char.IsAsciiDigit),
        };
        if (!ok) throw new FormatException(BarcodeStrings.Barcode_MaxiCode_Postal);
        string country = resolve(function.CountryCode ?? ""), service = resolve(function.ServiceClass ?? "");
        if (country.Length != 3 || !country.All(char.IsAsciiDigit)) throw new FormatException(BarcodeStrings.Barcode_MaxiCode_Country);
        if (service.Length != 3 || !service.All(char.IsAsciiDigit)) throw new FormatException(BarcodeStrings.Barcode_MaxiCode_Service);
        string header = resolve(function.TransportHeader ?? "");
        var fields = new[]
        {
            postal, country, service, resolve(function.TrackingNumber ?? ""), resolve(function.Scac ?? ""), resolve(function.AccountNumber ?? ""),
            resolve(function.PickupDay ?? ""), resolve(function.ShipmentId ?? ""), resolve(function.PackageOf ?? ""), resolve(function.Weight ?? ""),
            resolve(function.AddressValidation ?? ""), resolve(function.Address ?? ""), resolve(function.City ?? ""), resolve(function.State ?? ""),
        };
        return Envelope + "01" + GroupSeparator + (header.Length == 0 ? "96" : header) + string.Join(GroupSeparator, fields) + RecordSeparator + EndOfTransmission;
    }

    // ---------------- USPS Intelligent Mail ----------------

    /// <summary>
    /// Daten des Intelligent Mail Barcode (USPS-B-3200): Barcode-Kennung (2 Ziffern, zweite 0–4), Service-Typ (3),
    /// Mailer-Kennung (6 oder 9) und Seriennummer (zusammen 20 Ziffern Sendungscode), Postleitzahl 0, 5, 9 oder 11 Ziffern.
    /// </summary>
    /// <exception cref="FormatException">Längen oder Ziffern passen nicht (übersetzte Meldung).</exception>
    public static string IntelligentMail(IntelligentMailFunction function, Func<string, string> resolve)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(resolve);
        string data = function.Structured
            ? resolve(function.BarcodeId ?? "") + resolve(function.ServiceType ?? "") + resolve(function.MailerId ?? "") + resolve(function.SerialNumber ?? "")
              + resolve(function.RoutingCode ?? "")
            : resolve(function.UnstructuredData ?? "");
        if (!data.All(char.IsAsciiDigit) || data.Length is not (20 or 25 or 29 or 31) || data[1] > '4')
            throw new FormatException(BarcodeStrings.Barcode_Imb_Data);
        if (function.Structured)
        {
            int mailer = resolve(function.MailerId ?? "").Length, serial = resolve(function.SerialNumber ?? "").Length;
            if (mailer is not (6 or 9) || mailer + serial != 15) throw new FormatException(BarcodeStrings.Barcode_Imb_Data);
        }
        return data;
    }
}
