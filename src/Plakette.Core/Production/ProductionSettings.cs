// SPDX-License-Identifier: MIT
using System.Text.Json;
using System.Text.Json.Serialization;
using Plakette.Core.Data;
using Plakette.Core.Settings;

namespace Plakette.Core.Production;

/// <summary>
/// Einstellungen für Produktion, IT und regulierte Umgebungen (B19): Druckprotokoll, Nachdruck, Freigaben, Nur-lesen,
/// Hotfolder und lokale Druck-API. Steht als ein Feld <c>production</c> in <c>einstellungen.json</c> (auch per Richtlinie).
/// </summary>
/// <remarks>Nichts davon geht nach außen: Protokoll, Freigaben und Archiv liegen in lokalen Ordnern bzw. auf einer Freigabe des Kunden.</remarks>
public sealed record ProductionSettings
{
    /// <summary>Druckprotokoll führen (hash-verkettet, Kapitel 14 IC-587, DR-024, DR-513).</summary>
    public bool LogEnabled { get; init; } = true;

    /// <summary>Ordner des Protokolls, des Archivs und der Freigabeliste; "" = <see cref="DefaultFolder"/>.</summary>
    public string LogFolder { get; init; } = "";

    /// <summary>
    /// Eingaben und das gesendete ZPL je Auftrag speichern, damit ein Nachdruck genau dieselben Etiketten druckt
    /// (<c>printLog.allowStoredValues</c>, IC-581; ab Werk an). Aus: Das Protokoll nennt nur Vorlage, Menge und Drucker.
    /// </summary>
    public bool StoreValues { get; init; } = true;

    /// <summary>Ein Nachdruck braucht eine Begründung (IC-614).</summary>
    public bool ReprintReasonRequired { get; init; } = true;

    /// <summary>Freigabesperre: nur freigegebene Vorlagen drucken (Hash-Liste, IC-582).</summary>
    public bool ApprovalLock { get; init; }

    /// <summary>Datei der Freigabeliste; "" = <c>freigaben.json</c> im Ordner des Protokolls.</summary>
    public string ApprovalListPath { get; init; } = "";

    /// <summary>Vier-Augen-Prinzip: Wer eine Fassung zuletzt gespeichert hat, darf sie nicht selbst freigeben (IC-618).</summary>
    public bool FourEyes { get; init; }

    /// <summary>Nur-lesen-Modus: nichts geht an einen Drucker (IC-583); Vorschau und „Als ZPL speichern“ bleiben.</summary>
    public bool ReadOnly { get; init; }

    /// <summary>Überwachte Ordner (Hotfolder, IC-637).</summary>
    public IReadOnlyList<HotfolderDefinition> Hotfolders { get; init; } = [];

    /// <summary>Lokale Druck-API (opt-in, IC-638).</summary>
    public PrintApiSettings Api { get; init; } = new();

    /// <summary>
    /// Vertrauensanker der Freigaben (SEC-008): öffentliche Schlüssel der Freigebenden (Base64). Kommt nie aus der Datei des
    /// Benutzers, sondern nur aus der Richtlinie <c>production.approverKeys</c> (setzen App und Befehlszeile); leer = jede
    /// Freigabe der Liste zählt.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyList<string> ApproverKeys { get; init; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>Standardordner des Protokolls: <c>…/Plakette/Druckprotokoll</c> unter den Daten des Benutzers.</summary>
    public static string DefaultFolder => Path.Combine(AppPaths.DataDirectory, "Druckprotokoll");

    /// <summary>Der geltende Ordner des Protokolls (voller Pfad).</summary>
    [JsonIgnore]
    public string ResolvedLogFolder => Path.GetFullPath(string.IsNullOrWhiteSpace(LogFolder) ? DefaultFolder : LogFolder.Trim());

    /// <summary>Die geltende Freigabeliste (voller Pfad).</summary>
    [JsonIgnore]
    public string ResolvedApprovalListPath => string.IsNullOrWhiteSpace(ApprovalListPath)
        ? Path.Combine(ResolvedLogFolder, ApprovalList.DefaultFileName)
        : Path.GetFullPath(ApprovalListPath.Trim());

    /// <summary>
    /// Mit den Vertrauensankern der Freigaben aus der Richtlinie (<see cref="PlaketteSettings.ApproverKeys"/>): nur ein von
    /// einer Richtlinie gesetzter Wert zählt, die Datei des Benutzers nie (sonst könnte sich ein Bediener selbst eintragen).
    /// </summary>
    public ProductionSettings WithPolicyKeys(Settings.Policies.SettingsLayers layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var keys = layers.IsLocked(nameof(PlaketteSettings.ApproverKeys)) ? layers.ApplyPolicies(new PlaketteSettings()).ApproverKeys : [];
        return this with { ApproverKeys = keys.Where(k => !string.IsNullOrWhiteSpace(k)).Select(k => k.Trim()).ToArray() };
    }

    /// <summary>Bringt die Werte in gültige Bereiche (null → Standard, Ports, Wartezeiten, leere Texte).</summary>
    public static ProductionSettings Normalize(ProductionSettings? settings)
    {
        settings ??= new ProductionSettings();
        return settings with
        {
            LogFolder = settings.LogFolder?.Trim() ?? "",
            ApprovalListPath = settings.ApprovalListPath?.Trim() ?? "",
            Hotfolders = (settings.Hotfolders ?? []).Where(h => h is not null).Select(HotfolderDefinition.Normalize).ToArray(),
            Api = PrintApiSettings.Normalize(settings.Api),
        };
    }
}

/// <summary>Format der Auftragsdateien eines Hotfolders.</summary>
public enum CommandFileFormat
{
    /// <summary>Nach Endung und Inhalt erkennen.</summary>
    Auto,
    /// <summary>Textdatei mit Trennzeichen bzw. fester Breite (eine Zeile je Auftrag).</summary>
    Csv,
    /// <summary>JSON (ein Auftrag, Liste oder <c>jobs</c>/<c>records</c>).</summary>
    Json,
    /// <summary>Eigene XML-Befehlsdatei (<c>label</c>, <c>print_job</c>, <c>variable</c>, <c>print_to_file</c>).</summary>
    Xml,
    /// <summary>Befehlsdatei mit Zeilenbefehlen (<c>LABEL</c>, <c>SET</c>, <c>PRINT</c>, <c>PORT</c> …).</summary>
    Job,
    /// <summary>XML im offenen Etikettenformat von Oracle WMS (<c>labels</c>/<c>label</c>/<c>variable</c>, Attribute mit „_“).</summary>
    OracleXml,
    /// <summary>XML aus SAP AII, analog zu Oracle WMS gelesen.</summary>
    SapXml,
    /// <summary>Beliebiges XML: jedes Kindelement der Wurzel ist ein Datensatz (XML-Analysefilter).</summary>
    XmlRecords,
    /// <summary>Text mit „Name=Wert“- bzw. „Name: Wert“-Zeilen, Blöcke durch Leerzeilen getrennt (Dokumentfilter).</summary>
    KeyValue,
}

/// <summary>Was mit einer erledigten Auftragsdatei geschieht.</summary>
public enum HotfolderDoneAction
{
    /// <summary>In den Unterordner „Erledigt“ verschieben (Standard, nachvollziehbar).</summary>
    Move,
    /// <summary>Löschen.</summary>
    Delete,
}

/// <summary>Ein überwachter Ordner: Auftragsdateien, die dort landen, werden gedruckt (IC-569, IC-637, IC-674).</summary>
public sealed record HotfolderDefinition
{
    /// <summary>Kleinste und größte Wartezeit zwischen zwei Blicken in den Ordner in Sekunden.</summary>
    public const int MinPollSeconds = 1, MaxPollSeconds = 3600;

    /// <summary>Name (Sondervariable „Name des Auslösers“, Protokoll).</summary>
    public string Name { get; init; } = "";

    /// <summary>Eingeschaltet.</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Der überwachte Ordner.</summary>
    public string Folder { get; init; } = "";

    /// <summary>Dateimuster (z. B. <c>*.csv</c>); "" = alle Dateien.</summary>
    public string Pattern { get; init; } = "";

    /// <summary>Format der Dateien.</summary>
    public CommandFileFormat Format { get; init; } = CommandFileFormat.Auto;

    /// <summary>Ordner der Vorlagen; Aufträge nennen Vorlagen relativ dazu, andere Orte sind gesperrt. "" = der überwachte Ordner.</summary>
    public string TemplateFolder { get; init; } = "";

    /// <summary>Vorlage, wenn der Auftrag keine nennt (CSV ohne Spalte <c>_FORMAT</c>); "" = keine.</summary>
    public string DefaultTemplate { get; init; } = "";

    /// <summary>Vorlage fest vorgeben: überschreibt die Angabe im Auftrag (Labelname festlegen, FO-267).</summary>
    public bool ForceTemplate { get; init; }

    /// <summary>Drucker (Kennung oder Name eines eingerichteten Druckers), wenn der Auftrag keinen nennt; "" = Standarddrucker.</summary>
    public string Printer { get; init; } = "";

    /// <summary>Ordner für fehlgeschlagene Dateien; "" = Unterordner <c>Fehler</c>.</summary>
    public string ErrorFolder { get; init; } = "";

    /// <summary>Ordner für erledigte Dateien und Druck-in-Datei; "" = Unterordner <c>Erledigt</c>.</summary>
    public string DoneFolder { get; init; } = "";

    /// <summary>Was mit erledigten Dateien geschieht.</summary>
    public HotfolderDoneAction DoneAction { get; init; } = HotfolderDoneAction.Move;

    /// <summary>Wartezeit zwischen zwei Blicken in den Ordner in Sekunden.</summary>
    public int PollSeconds { get; init; } = 2;

    /// <summary>Testbetrieb (Automation-Vorschau): nichts drucken, das ZPL kommt als Datei in den Ordner „Erledigt“.</summary>
    public bool Preview { get; init; }

    /// <summary>Spalten, die keine Variable sind, als Fehler melden (sonst übergangen; JSON/XML/Befehlsdateien prüfen immer streng).</summary>
    public bool StrictColumns { get; init; }

    /// <summary>Einstellungen des Textfilters (Trennzeichen, Qualifizierer, feste Breite, Startzeile, Kopfzeile); null = erkennen.</summary>
    public TextFileSettings? Text { get; init; }

    /// <summary>Spalten fester Breite (Name, Anfang ab 0, Breite) für <see cref="TextFileStructure.FixedWidth"/>.</summary>
    public IReadOnlyList<DatabaseField> FixedFields { get; init; } = [];

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>Der überwachte Ordner (voller Pfad).</summary>
    [JsonIgnore]
    public string ResolvedFolder => Path.GetFullPath(Folder.Trim());

    /// <summary>Der Ordner der Vorlagen (voller Pfad).</summary>
    [JsonIgnore]
    public string ResolvedTemplateFolder => string.IsNullOrWhiteSpace(TemplateFolder) ? ResolvedFolder : Path.GetFullPath(TemplateFolder.Trim());

    /// <summary>Der Ordner für Fehler (voller Pfad).</summary>
    [JsonIgnore]
    public string ResolvedErrorFolder => string.IsNullOrWhiteSpace(ErrorFolder) ? Path.Combine(ResolvedFolder, "Fehler") : Path.GetFullPath(ErrorFolder.Trim());

    /// <summary>Der Ordner für erledigte Dateien (voller Pfad).</summary>
    [JsonIgnore]
    public string ResolvedDoneFolder => string.IsNullOrWhiteSpace(DoneFolder) ? Path.Combine(ResolvedFolder, "Erledigt") : Path.GetFullPath(DoneFolder.Trim());

    /// <summary>Bringt die Werte in gültige Bereiche.</summary>
    public static HotfolderDefinition Normalize(HotfolderDefinition definition) => definition with
    {
        Name = definition.Name?.Trim() ?? "",
        Folder = definition.Folder?.Trim() ?? "",
        Pattern = definition.Pattern?.Trim() ?? "",
        Format = Enum.IsDefined(definition.Format) ? definition.Format : CommandFileFormat.Auto,
        TemplateFolder = definition.TemplateFolder?.Trim() ?? "",
        DefaultTemplate = definition.DefaultTemplate?.Trim() ?? "",
        Printer = definition.Printer?.Trim() ?? "",
        ErrorFolder = definition.ErrorFolder?.Trim() ?? "",
        DoneFolder = definition.DoneFolder?.Trim() ?? "",
        DoneAction = Enum.IsDefined(definition.DoneAction) ? definition.DoneAction : HotfolderDoneAction.Move,
        PollSeconds = Math.Clamp(definition.PollSeconds, MinPollSeconds, MaxPollSeconds),
        FixedFields = (definition.FixedFields ?? []).Where(f => f is not null).ToArray(),
    };
}

/// <summary>Wer die lokale Druck-API erreichen darf.</summary>
public enum ApiBinding
{
    /// <summary>Nur dieser Rechner (127.0.0.1, ::1).</summary>
    Localhost,
    /// <summary>Dieser Rechner und private Netze (10/8, 172.16/12, 192.168/16, fc00::/7, fe80::/10); andere Adressen werden abgewiesen.</summary>
    Lan,
}

/// <summary>Lokale Druck-API (IC-638): opt-in, nur localhost bzw. LAN, mit Token, JSON.</summary>
public sealed record PrintApiSettings
{
    /// <summary>Standard-Port.</summary>
    public const int DefaultPort = 9310;

    /// <summary>Eingeschaltet (ab Werk aus).</summary>
    public bool Enabled { get; init; }

    /// <summary>Wer zugreifen darf.</summary>
    public ApiBinding Binding { get; init; } = ApiBinding.Localhost;

    /// <summary>TCP-Port (1024 … 65535).</summary>
    public int Port { get; init; } = DefaultPort;

    /// <summary>
    /// SHA-256 des Tokens (Hex); das Token selbst steht nirgends gespeichert, es wird beim Erzeugen einmal gezeigt. "" = kein
    /// Token, die API nimmt dann keine Aufträge an.
    /// </summary>
    public string TokenHash { get; init; } = "";

    /// <summary>Ordner der Vorlagen der API; muss gesetzt sein (SEC-036: ohne startet die API nicht).</summary>
    public string TemplateFolder { get; init; } = "";

    /// <summary>
    /// SEC-012: Zertifikat für HTTPS als Datei (.pfx/.p12 ohne Kennwort oder .pem/.crt mit <see cref="CertificateKeyFile"/>);
    /// "" = keins. Die Datei gehört nur für den Dienst lesbar abgelegt.
    /// </summary>
    public string CertificateFile { get; init; } = "";

    /// <summary>Privater Schlüssel (PEM) zu einem PEM-Zertifikat; "" = im Zertifikat enthalten.</summary>
    public string CertificateKeyFile { get; init; } = "";

    /// <summary>SEC-012: Fingerabdruck eines Zertifikats im Zertifikatsspeicher (Windows, Eigene Zertifikate des Benutzers bzw. Rechners); geht vor der Datei.</summary>
    public string CertificateThumbprint { get; init; } = "";

    /// <summary>
    /// SEC-012: Im LAN ohne Zertifikat trotzdem starten (Token und Daten gehen im Klartext durchs Netz; mit Warnung). Ab Werk aus.
    /// </summary>
    public bool AllowUnencryptedLan { get; init; }

    /// <summary>
    /// Im LAN nur diese Absender: Adressen bzw. Netze wie „10.1.0.0/16“, durch Komma oder Leerraum getrennt; "" = alle
    /// privaten Netze.
    /// </summary>
    public string AllowedClients { get; init; } = "";

    /// <summary>Die Einträge von <see cref="AllowedClients"/>.</summary>
    [JsonIgnore]
    public IReadOnlyList<string> AllowedClientList => AllowedClients.Split([',', ';', ' ', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>Drucker, wenn der Auftrag keinen nennt; "" = Standarddrucker.</summary>
    public string Printer { get; init; } = "";

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; init; }

    /// <summary>Bringt die Werte in gültige Bereiche.</summary>
    public static PrintApiSettings Normalize(PrintApiSettings? settings)
    {
        settings ??= new PrintApiSettings();
        return settings with
        {
            Binding = Enum.IsDefined(settings.Binding) ? settings.Binding : ApiBinding.Localhost,
            Port = settings.Port is >= 1024 and <= 65535 ? settings.Port : DefaultPort,
            TokenHash = ApiToken.IsHash(settings.TokenHash) ? settings.TokenHash.Trim().ToLowerInvariant() : "",
            TemplateFolder = settings.TemplateFolder?.Trim() ?? "",
            Printer = settings.Printer?.Trim() ?? "",
            CertificateFile = settings.CertificateFile?.Trim() ?? "",
            CertificateKeyFile = settings.CertificateKeyFile?.Trim() ?? "",
            CertificateThumbprint = settings.CertificateThumbprint?.Trim() ?? "",
            AllowedClients = settings.AllowedClients?.Trim() ?? "",
        };
    }
}
