// SPDX-License-Identifier: MIT
using System.Reflection;

namespace Plakette.Core.Automation;

/// <summary>
/// Feste Codes der fachlichen Fehler, wenn ein KI-Assistent Plakette bedient (Spezifikation 0.3 §6.7). Die Codes sind wie
/// JSON-Schlüssel eine stabile Schnittstelle (unabhängig von der Sprache); die Meldung dazu steht in der Sprache der
/// Oberfläche. C9 – C11 hängen ihre Codes hinten an. Wo die Befehlszeile (<c>CliCodes</c>) dieselbe Bedeutung hat, steht
/// hier eine gleichlautende Konstante; ein Test vergleicht beide.
/// </summary>
public static class AutomationCodes
{
    /// <summary>KI-Assistenten sind abgeschaltet (<c>ai.enabled</c> aus, meist per Richtlinie).</summary>
    public const string Disabled = "ai.disabled";

    /// <summary>Die Betriebsart (<c>OperatorMode</c>) erlaubt das nicht.</summary>
    public const string Mode = "ai.mode";

    /// <summary>Unbekannte oder abgelaufene Kennung eines Dokuments; Hinweis: neu öffnen.</summary>
    public const string DocumentUnknown = "ai.document.unknown";

    /// <summary>Alle offenen Dokumente haben ungespeicherte Änderungen; Hinweis auf <c>label_close</c>.</summary>
    public const string DocumentLimit = "ai.document.limit";

    /// <summary>Pfad nicht erlaubt: außerhalb der Schreibordner, falsche Endung, Gerät, zu groß, unsicherer Ordner.</summary>
    public const string PathDenied = "ai.path.denied";

    /// <summary>Pfad auf einem anderen Rechner, der nicht in <c>files.trustedHosts</c> steht (ohne Zugriff abgelehnt).</summary>
    public const string PathRemote = "ai.path.remote";

    /// <summary>Die Datei gibt es schon, und <c>overwrite</c> war nicht gesetzt.</summary>
    public const string PathExists = "ai.path.exists";

    /// <summary>Speichern und Exportieren über die KI ist abgeschaltet (<c>ai.allowWrite</c>).</summary>
    public const string WriteDisabled = "ai.write.disabled";

    /// <summary>Datenbankinhalte und Datensätze sind für die KI abgeschaltet (<c>ai.readData</c>).</summary>
    public const string DataDisabled = "ai.data.disabled";

    /// <summary>Drucken über die KI ist abgeschaltet (<c>ai.allowPrint</c>).</summary>
    public const string PrintDisabled = "ai.print.disabled";

    /// <summary>Zu viele Etiketten für einen Druck über die KI (<c>ai.maxQuantity</c>, <c>ConfirmPrintAbove</c>).</summary>
    public const string PrintQuantity = "ai.print.quantity";

    /// <summary>Der Druck bräuchte eine Rückfrage (<c>PrintRisk</c>); über die KI immer abgelehnt.</summary>
    public const string PrintRisk = "ai.print.risk";

    /// <summary>Der Drucker ist gesperrt (<c>AllowedPrinters</c>/<c>BlockedPrinters</c>, Freigabesperre).</summary>
    public const string PrintBlocked = "ai.print.blocked";

    /// <summary><c>document: "live"</c> ohne Live-Verbindung.</summary>
    public const string LiveNotConnected = "ai.live.notConnected";

    /// <summary>Die Live-Verbindung ist abgeschaltet (<c>ai.live</c>).</summary>
    public const string LiveDisabled = "ai.live.disabled";

    /// <summary>Die App ist gerade beschäftigt (Dialog offen, Mausgeste, andere Revision).</summary>
    public const string LiveBusy = "ai.live.busy";

    /// <summary>Die App hat die Verbindung abgelehnt (Zustimmung, Token, Prozessprüfung, Zeitablauf).</summary>
    public const string LiveDenied = "ai.live.denied";

    /// <summary>Eine Größengrenze ist überschritten (<see cref="AutomationLimits"/>).</summary>
    public const string Size = "ai.size";

    /// <summary>
    /// Einrichtung durch die KI: Die Drucker legt eine Richtlinie fest (<c>Printers</c>) – <c>printer_add</c> und
    /// <c>printer_media_set</c> ändern sie nicht.
    /// </summary>
    public const string SetupLocked = "ai.setup.locked";

    // ===== Operationen (label_edit, Spezifikation 0.3 §6.3) =====

    /// <summary>Unbekannte Eigenschaft, falscher Typ oder unveränderliche Eigenschaft (mit JSON-Pfad und Schema-Ausschnitt).</summary>
    public const string OperationProperty = "operation.property";

    /// <summary>Die Objektart, Variablenart, Funktionsart oder Datenbankart ist abgeschaltet (<c>FeatureSwitches</c>).</summary>
    public const string OperationFeatureDisabled = "operation.featureDisabled";

    /// <summary>Das Dokument ist geschützt (Kennwortschutz) oder schreibgeschützt geöffnet; die KI liest es nur.</summary>
    public const string OperationProtected = "operation.protected";

    /// <summary><c>expectedRevision</c> passt nicht zur Revision des Dokuments.</summary>
    public const string OperationRevision = "operation.revision";

    /// <summary>Die Operation ist unvollständig oder unbekannt (fehlendes Feld, unbekannte Art, ungültiger Wert).</summary>
    public const string OperationInvalid = "operation.invalid";

    /// <summary>Das genannte Objekt, Etikett, die Seite, Ebene oder Datenquelle gibt es nicht.</summary>
    public const string OperationNotFound = "operation.notFound";

    /// <summary>Kennung oder Name ist schon vergeben.</summary>
    public const string OperationConflict = "operation.conflict";

    /// <summary>
    /// Für die KI ausgeschlossen (Spezifikation 0.3 §1.2): eigene Druckerbefehle oder dauerhaftes Sperren von RFID-Tags würden
    /// hinzukommen.
    /// </summary>
    public const string OperationExcluded = "operation.excluded";

    // ===== Gleichlautend mit CliCodes der Befehlszeile (gleiche Bedeutung) =====

    /// <summary>Die Datei gibt es nicht (= <c>CliCodes.FileMissing</c>).</summary>
    public const string FileMissing = "file.notFound";

    /// <summary>Die Datei ist kein lesbares Etikett (= <c>CliCodes.FileInvalid</c>).</summary>
    public const string FileInvalid = "file.invalid";

    /// <summary>Lesen oder Schreiben gescheitert (= <c>CliCodes.Io</c>).</summary>
    public const string Io = "io";

    /// <summary>Fehler in den Daten (Eingaben, Datenbanken; = <c>CliCodes.DataError</c>).</summary>
    public const string DataError = "data.error";

    /// <summary>Fehler an einem Objekt (= <c>CliCodes.ItemError</c>).</summary>
    public const string ItemError = "item.error";

    /// <summary>Import gescheitert (= <c>CliCodes.ImportFailed</c>).</summary>
    public const string ImportFailed = "import.failed";

    /// <summary>Kein Import für diese Datei (= <c>CliCodes.ImportNoImporter</c>).</summary>
    public const string ImportNoImporter = "import.noImporter";

    /// <summary>Kein Export für dieses Format (= <c>CliCodes.Exporter</c>).</summary>
    public const string Exporter = "export.noExporter";

    // ===== C9: MCP-Server (Spezifikation 0.3 §6.7, hinten angehängt) =====

    /// <summary>Ein Argument des Werkzeugs fehlt, hat den falschen Typ, ist unbekannt oder ungültig (C9).</summary>
    public const string Argument = "ai.argument";

    /// <summary>Ein unerwarteter Fehler im Werkzeug; die Meldung nennt nur die Art des Fehlers (C9).</summary>
    public const string Failed = "ai.failed";

    /// <summary>Alle Codes dieser Klasse (Name der Konstante → Code), für Tests und Doku.</summary>
    public static IReadOnlyDictionary<string, string> All { get; } = typeof(AutomationCodes)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!, StringComparer.Ordinal);
}
