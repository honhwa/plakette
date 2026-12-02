// SPDX-License-Identifier: MIT
namespace Plakette.Core.Forms;

/// <summary>
/// Die Arten der Formularobjekte als Text (<see cref="Model.FormObject.Type"/>), in der Reihenfolge des Werkzeugkastens
/// (Kapitel 14 FO-155): 18 platzierbare Objekte und die Gruppe.
/// </summary>
public static class FormObjectTypes
{
    /// <summary>Rahmen (Gruppierungsfläche).</summary>
    public const string Frame = "frame";
    /// <summary>Text (Beschriftung).</summary>
    public const string Text = "text";
    /// <summary>Bild.</summary>
    public const string Picture = "picture";
    /// <summary>Schaltfläche.</summary>
    public const string Button = "button";
    /// <summary>Schaltflächengruppe (Werteliste als Schaltflächen).</summary>
    public const string ButtonGroup = "buttonGroup";
    /// <summary>Eingabefeld (einzeilig; auch Scan-Feld).</summary>
    public const string EditField = "editField";
    /// <summary>Memofeld (mehrzeilig).</summary>
    public const string MemoField = "memoField";
    /// <summary>Kombinationsfeld.</summary>
    public const string ComboBox = "comboBox";
    /// <summary>Listenfeld.</summary>
    public const string ListBox = "listBox";
    /// <summary>Optionsgruppe.</summary>
    public const string RadioGroup = "radioGroup";
    /// <summary>Kontrollkästchen.</summary>
    public const string CheckBox = "checkBox";
    /// <summary>Datenbanktabelle.</summary>
    public const string DatabaseTable = "databaseTable";
    /// <summary>Datenbank-Navigator.</summary>
    public const string DatabaseNavigator = "databaseNavigator";
    /// <summary>Datenbanksuche.</summary>
    public const string DatabaseSearch = "databaseSearch";
    /// <summary>Etikettenvorschau.</summary>
    public const string LabelPreview = "labelPreview";
    /// <summary>Daten-Initialisierung (Variablen-Eingabetabelle).</summary>
    public const string DataInitialization = "dataInitialization";
    /// <summary>Druckereinstellungen (Druckerauswahl, Geschwindigkeit, Schwärzung).</summary>
    public const string PrinterSettings = "printerSettings";
    /// <summary>Druckmenge.</summary>
    public const string PrintQuantity = "printQuantity";
    /// <summary>Gruppe mehrerer Formularobjekte.</summary>
    public const string Group = "group";

    /// <summary>Alle Arten in der Reihenfolge des Werkzeugkastens (die Gruppe zuletzt).</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Frame, Text, Picture, Button, ButtonGroup, EditField, MemoField, ComboBox, ListBox, RadioGroup, CheckBox,
        DatabaseTable, DatabaseNavigator, DatabaseSearch, LabelPreview, DataInitialization, PrinterSettings, PrintQuantity, Group,
    ];
}

/// <summary>Die Ereignisse als Text (<see cref="Model.FormEventBinding.Event"/>; Kapitel 14 FO-305 … FO-318).</summary>
public static class FormEvents
{
    /// <summary>Formular geladen (Aktionen beim Öffnen).</summary>
    public const string Loaded = "loaded";
    /// <summary>Formular wird geschlossen.</summary>
    public const string Closing = "closing";
    /// <summary>Zeitgeber (Intervall in der Einstellung <c>timerInterval</c>).</summary>
    public const string Timer = "timer";
    /// <summary>Inaktivität (Zeit in der Einstellung <c>inactivitySeconds</c>).</summary>
    public const string Inactivity = "inactivity";
    /// <summary>Serielle Daten empfangen.</summary>
    public const string SerialData = "serialData";
    /// <summary>Objekt angeklickt (auch über das Tastenkürzel einer Schaltfläche).</summary>
    public const string Click = "click";
    /// <summary>Wert des Objekts geändert; an einer Variablen: Wert der Variablen geändert.</summary>
    public const string Change = "change";
    /// <summary>Objekt erhält den Fokus.</summary>
    public const string Focus = "focus";
    /// <summary>Objekt verliert den Fokus (Verlassen).</summary>
    public const string Leave = "leave";
    /// <summary>Maus betritt das Objekt.</summary>
    public const string MouseEnter = "mouseEnter";
    /// <summary>Maus verlässt das Objekt.</summary>
    public const string MouseLeave = "mouseLeave";
    /// <summary>Auswahl in einer Tabelle geändert.</summary>
    public const string SelectionChanged = "selectionChanged";

    /// <summary>Ereignisse eines Formulars.</summary>
    public static IReadOnlyList<string> FormLevel { get; } = [Loaded, Closing, Timer, Inactivity, SerialData];
}

/// <summary>Die Arten der Aktionen als Text (<see cref="Model.FormAction.Type"/>; Kapitel 14 FO-229 … FO-287, DF-363 … DF-371).</summary>
public static class FormActionTypes
{
    /// <summary>Etikett öffnen (Behälter der Druckaktionen).</summary>
    public const string OpenLabel = "openLabel";
    /// <summary>Etikett drucken.</summary>
    public const string PrintLabel = "printLabel";
    /// <summary>Drucker für die folgenden Druckaktionen setzen.</summary>
    public const string SetPrinter = "setPrinter";
    /// <summary>Druck in eine Datei umleiten.</summary>
    public const string RedirectToFile = "redirectToFile";
    /// <summary>Druckereinstellungen festlegen (Dialog).</summary>
    public const string DefinePrinterSettings = "definePrinterSettings";
    /// <summary>Etikett im Drucker speichern (Store).</summary>
    public const string StoreLabel = "storeLabel";
    /// <summary>Dokument oder Programm öffnen.</summary>
    public const string OpenDocument = "openDocument";
    /// <summary>Meldungsfenster.</summary>
    public const string Message = "message";
    /// <summary>Name des Druckauftrags setzen.</summary>
    public const string SetPrintJobName = "setPrintJobName";
    /// <summary>Skript ausführen (als Formel, nie als Code).</summary>
    public const string ExecuteScript = "executeScript";
    /// <summary>Variable setzen.</summary>
    public const string SetVariable = "setVariable";
    /// <summary>Variablen leeren.</summary>
    public const string ClearVariables = "clearVariables";
    /// <summary>Zeichenkette bearbeiten.</summary>
    public const string StringManipulation = "stringManipulation";
    /// <summary>Variablenwerte aus einer Datei laden.</summary>
    public const string LoadVariableData = "loadVariableData";
    /// <summary>Variablenwerte in eine Datei speichern.</summary>
    public const string SaveVariableData = "saveVariableData";
    /// <summary>Druckparameter setzen (Schwärzung, Geschwindigkeit, Versatz).</summary>
    public const string SetPrintParameter = "setPrintParameter";
    /// <summary>PDF-Dokument drucken.</summary>
    public const string PrintPdf = "printPdf";
    /// <summary>Druck in ein PDF umleiten.</summary>
    public const string RedirectToPdf = "redirectToPdf";
    /// <summary>Vorschaubild des Etiketts erzeugen.</summary>
    public const string PreviewLabel = "previewLabel";
    /// <summary>Angaben zum Etikett abrufen.</summary>
    public const string GetLabelInfo = "getLabelInfo";
    /// <summary>Variante des Etiketts als Datei erzeugen.</summary>
    public const string CreateLabelVariant = "createLabelVariant";
    /// <summary>Sitzungsdruck: mehrere Druckaktionen in einem Auftrag.</summary>
    public const string SessionPrint = "sessionPrint";
    /// <summary>Druckerstatus in Variablen.</summary>
    public const string PrinterStatus = "printerStatus";
    /// <summary>Eigene Befehle an den Drucker senden.</summary>
    public const string SendCustomCommands = "sendCustomCommands";

    /// <summary>Befehlsdatei ausführen (JOB, XML, CSV, JSON, Oracle WMS XML, SAP AII XML; Zusammenführung B16/B19).</summary>
    public const string RunCommandFile = "runCommandFile";
    /// <summary>Daten an den Drucker senden.</summary>
    public const string SendDataToPrinter = "sendDataToPrinter";
    /// <summary>Netzwerkdrucker einrichten.</summary>
    public const string AddNetworkPrinter = "addNetworkPrinter";
    /// <summary>Daten an einen TCP/IP-Port senden.</summary>
    public const string SendTcp = "sendTcp";
    /// <summary>HTTP-Anfrage.</summary>
    public const string HttpRequest = "httpRequest";
    /// <summary>Webdienst (SOAP) aufrufen.</summary>
    public const string WebService = "webService";
    /// <summary>Daten an eine serielle Schnittstelle senden.</summary>
    public const string SendSerial = "sendSerial";
    /// <summary>Daten von einer seriellen Schnittstelle lesen.</summary>
    public const string ReadSerial = "readSerial";
    /// <summary>SQL-Anweisung ausführen.</summary>
    public const string ExecuteSql = "executeSql";
    /// <summary>Feste SQL-Anweisung (Feld setzen, Datensatz löschen) ausführen.</summary>
    public const string ExecuteTriggerSql = "executeTriggerSql";
    /// <summary>Daten aus einer Datei lesen.</summary>
    public const string ReadFile = "readFile";
    /// <summary>Daten in eine Datei speichern.</summary>
    public const string SaveFile = "saveFile";
    /// <summary>Datei löschen.</summary>
    public const string DeleteFile = "deleteFile";
    /// <summary>Datei oder Ordner auswählen lassen.</summary>
    public const string BrowseFile = "browseFile";
    /// <summary>XML mit XSLT umwandeln.</summary>
    public const string XmlTransform = "xmlTransform";
    /// <summary>Datenfilter anwenden.</summary>
    public const string UseDataFilter = "useDataFilter";
    /// <summary>Schleife über die Datenblöcke des Filters.</summary>
    public const string ForEachDataBlock = "forEachDataBlock";
    /// <summary>Schleife über die Datensätze einer Datenbank.</summary>
    public const string ForEachRecord = "forEachRecord";
    /// <summary>Zählschleife.</summary>
    public const string ForLoop = "forLoop";
    /// <summary>Gruppe von Aktionen.</summary>
    public const string Group = "group";
    /// <summary>Versuchen mit den Zweigen „Ausführen“ und „Bei Fehler“.</summary>
    public const string Try = "try";
    /// <summary>Fester Zweig „Ausführen“ von „Versuchen“.</summary>
    public const string TryDo = "tryDo";
    /// <summary>Fester Zweig „Bei Fehler“ von „Versuchen“.</summary>
    public const string TryOnError = "tryOnError";
    /// <summary>Gewählte Tabellenzeile abrufen.</summary>
    public const string GetSelectedTableRow = "getSelectedTableRow";
    /// <summary>Tabellenzeile auswählen.</summary>
    public const string SelectTableRow = "selectTableRow";
    /// <summary>Schleife über die Zeilen einer Tabelle.</summary>
    public const string ForEveryTableRecord = "forEveryTableRecord";
    /// <summary>Tabelle aktualisieren.</summary>
    public const string RefreshTable = "refreshTable";
    /// <summary>Daten in eine Tabelle importieren.</summary>
    public const string ImportIntoTable = "importIntoTable";
    /// <summary>Fokus verschieben.</summary>
    public const string MoveFocus = "moveFocus";
    /// <summary>Anderes Formular öffnen.</summary>
    public const string OpenForm = "openForm";
    /// <summary>Formular übersetzen.</summary>
    public const string TranslateForm = "translateForm";
    /// <summary>Eigenschaft eines Formularobjekts setzen.</summary>
    public const string SetObjectProperty = "setObjectProperty";
    /// <summary>Beenden: Ablauf abbrechen und Formular schließen.</summary>
    public const string Quit = "quit";
}
