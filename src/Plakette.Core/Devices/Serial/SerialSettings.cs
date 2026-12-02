// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Plakette.Core.Devices.Serial;

/// <summary>Parität einer seriellen Verbindung.</summary>
public enum SerialParity
{
    /// <summary>Keine.</summary>
    None,
    /// <summary>Ungerade.</summary>
    Odd,
    /// <summary>Gerade.</summary>
    Even,
    /// <summary>Immer 1.</summary>
    Mark,
    /// <summary>Immer 0.</summary>
    Space,
}

/// <summary>Stoppbits einer seriellen Verbindung.</summary>
public enum SerialStopBits
{
    /// <summary>1 Stoppbit.</summary>
    One,
    /// <summary>1,5 Stoppbits.</summary>
    OnePointFive,
    /// <summary>2 Stoppbits.</summary>
    Two,
}

/// <summary>Flusssteuerung (Handshake) einer seriellen Verbindung.</summary>
public enum SerialHandshake
{
    /// <summary>Keine.</summary>
    None,
    /// <summary>Software (XON/XOFF).</summary>
    XOnXOff,
    /// <summary>Hardware (RTS/CTS).</summary>
    RequestToSend,
    /// <summary>Hardware und Software.</summary>
    RequestToSendXOnXOff,
}

/// <summary>
/// Einstellungen einer seriellen Schnittstelle (B17, Kapitel 14 DR-425 … DR-431): Port, Baudrate, Datenbits, Stoppbits,
/// Parität, Handshake; auf Wunsch die vorhandenen Einstellungen des Ports unverändert lassen.
/// </summary>
public sealed class SerialPortSettings
{
    /// <summary>Kleinste Baudrate.</summary>
    public const int MinBaudRate = 50;

    /// <summary>Größte Baudrate.</summary>
    public const int MaxBaudRate = 4_000_000;

    /// <summary>Gängige Baudraten für die Auswahl.</summary>
    public static IReadOnlyList<int> CommonBaudRates { get; } = [1200, 2400, 4800, 9600, 19200, 38400, 57600, 115200];

    /// <summary>Name des Ports („COM3“, „/dev/ttyUSB0“); leer = nicht gesetzt.</summary>
    public string PortName { get; set; } = "";

    /// <summary>Baudrate.</summary>
    public int BaudRate { get; set; } = 9600;

    /// <summary>Datenbits (5 … 8).</summary>
    public int DataBits { get; set; } = 8;

    /// <summary>Stoppbits.</summary>
    public SerialStopBits StopBits { get; set; } = SerialStopBits.One;

    /// <summary>Parität.</summary>
    public SerialParity Parity { get; set; } = SerialParity.None;

    /// <summary>Flusssteuerung.</summary>
    public SerialHandshake Handshake { get; set; } = SerialHandshake.None;

    /// <summary>Die Einstellungen des Ports nicht ändern (Baudrate usw. bleiben, wie das System sie hat).</summary>
    public bool IgnorePortSettings { get; set; }

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    /// <summary>Kurzform „COM3:9600,8,N,1“ (Adresse eines seriellen Druckers).</summary>
    public string ToAddress()
    {
        char parity = Parity switch { SerialParity.Odd => 'O', SerialParity.Even => 'E', SerialParity.Mark => 'M', SerialParity.Space => 'S', _ => 'N' };
        string stop = StopBits switch { SerialStopBits.OnePointFive => "1.5", SerialStopBits.Two => "2", _ => "1" };
        string handshake = Handshake switch { SerialHandshake.XOnXOff => ",X", SerialHandshake.RequestToSend => ",R", SerialHandshake.RequestToSendXOnXOff => ",B", _ => "" };
        return string.Create(CultureInfo.InvariantCulture, $"{PortName}:{BaudRate},{DataBits},{parity},{stop}{handshake}");
    }

    /// <summary>
    /// Liest „Port[:Baud[,Datenbits[,Parität[,Stoppbits[,Handshake]]]]]“ (Parität N/O/E/M/S, Stoppbits 1/1.5/2, Handshake
    /// N/X/R/B); null bei einer ungültigen Angabe. Ohne Angaben gelten 9600, 8, N, 1.
    /// </summary>
    public static SerialPortSettings? ParseAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var text = address.Trim();
        // Unter Windows kann der Port selbst keinen Doppelpunkt enthalten; unter Linux/macOS beginnt er mit „/“
        int colon = text.LastIndexOf(':');
        string port = colon < 0 ? text : text[..colon];
        if (port.Length == 0 || port.Any(c => char.IsWhiteSpace(c) || char.IsControl(c))) return null;
        var result = new SerialPortSettings { PortName = port };
        if (colon < 0) return result;
        var parts = text[(colon + 1)..].Split(',', StringSplitOptions.TrimEntries);
        if (parts.Length is 0 or > 5) return null;
        if (!int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int baud) || baud is < MinBaudRate or > MaxBaudRate) return null;
        result.BaudRate = baud;
        if (parts.Length > 1)
        {
            if (!int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int bits) || bits is < 5 or > 8) return null;
            result.DataBits = bits;
        }
        if (parts.Length > 2)
        {
            SerialParity? parity = parts[2].ToUpperInvariant() switch
            {
                "N" => SerialParity.None,
                "O" => SerialParity.Odd,
                "E" => SerialParity.Even,
                "M" => SerialParity.Mark,
                "S" => SerialParity.Space,
                _ => null,
            };
            if (parity is null) return null;
            result.Parity = parity.Value;
        }
        if (parts.Length > 3)
        {
            SerialStopBits? stop = parts[3] switch { "1" => SerialStopBits.One, "1.5" => SerialStopBits.OnePointFive, "2" => SerialStopBits.Two, _ => null };
            if (stop is null) return null;
            result.StopBits = stop.Value;
        }
        if (parts.Length > 4)
        {
            SerialHandshake? handshake = parts[4].ToUpperInvariant() switch
            {
                "N" => SerialHandshake.None,
                "X" => SerialHandshake.XOnXOff,
                "R" => SerialHandshake.RequestToSend,
                "B" => SerialHandshake.RequestToSendXOnXOff,
                _ => null,
            };
            if (handshake is null) return null;
            result.Handshake = handshake.Value;
        }
        return result;
    }
}

/// <summary>
/// Serielle Eingabe einer Variablen (B17, Kapitel 14 DR-424 … DR-441): Wert von einer Waage, einem Scanner o. ä. lesen –
/// Port, Initialisierung, Abfrage (Polling), Ende des Empfangs (Zeichenzahl, Endezeichenfolge, Pause, Zeitüberschreitung,
/// zwischen Start- und Stopptext), Ausschnitt aus den empfangenen Daten. Texte in der Sonderzeichen-Syntax (z. B.
/// <c>&lt;CR&gt;</c>, <c>&lt;#0D&gt;</c>). Nie zur Kommunikation mit dem Drucker.
/// </summary>
public sealed class SerialInputSettings
{
    /// <summary>Längste Wartezeit in ms.</summary>
    public const int MaxTimeoutMs = 600_000;

    /// <summary>Größte Zahl empfangener Zeichen.</summary>
    public const int MaxCharacters = 65_536;

    /// <summary>Die Schnittstelle.</summary>
    public SerialPortSettings Port { get; set; } = new();

    /// <summary>Beim Druck automatisch lesen (sonst nur auf Knopfdruck in der Eingabekarte bzw. mit Angabe der Befehlszeile).</summary>
    public bool ReadAtPrint { get; set; } = true;

    /// <summary>Nach dem Öffnen einmal an das Gerät senden (Initialisierung); null = nichts.</summary>
    public string? InitData { get; set; }

    /// <summary>Vor jedem Lesen an das Gerät senden (Abfrage, z. B. Gewicht anfordern); null = nichts, das Gerät sendet von selbst.</summary>
    public string? PollData { get; set; }

    /// <summary>Abfrage wiederholen, bis Daten kommen, alle so viele ms; null = einmal.</summary>
    public int? PollIntervalMs { get; set; }

    /// <summary>Daten beginnen nach diesem Text (er gehört nicht zum Wert); null = sofort.</summary>
    public string? StartText { get; set; }

    /// <summary>Daten enden vor diesem Text (er gehört nicht zum Wert); null = kein Stopptext.</summary>
    public string? StopText { get; set; }

    /// <summary>Empfang endet nach dieser Zeichenfolge (z. B. <c>&lt;CR&gt;&lt;LF&gt;</c>); null = keine.</summary>
    public string? EndText { get; set; }

    /// <summary>Die Endezeichenfolge gehört zum Wert.</summary>
    public bool IncludeEndText { get; set; }

    /// <summary>Empfang endet nach so vielen Zeichen; null = ohne Grenze.</summary>
    public int? CharacterCount { get; set; }

    /// <summary>Empfang endet, wenn so viele ms lang nichts mehr kommt (Zeitintervall); null = nicht.</summary>
    public int? IdleMs { get; set; }

    /// <summary>Höchstdauer des Empfangs in ms; was bis dahin kam, gilt, sonst ist es ein Fehler.</summary>
    public int TimeoutMs { get; set; } = 5000;

    /// <summary>Ausschnitt: erstes Zeichen des Werts (ab 1); null = vom Anfang.</summary>
    public int? FilterStart { get; set; }

    /// <summary>Ausschnitt: letztes Zeichen des Werts (ab 1, einschließlich); null = bis zum Ende.</summary>
    public int? FilterEnd { get; set; }

    /// <summary>Leerraum am Anfang und Ende des Werts entfernen.</summary>
    public bool Trim { get; set; } = true;

    /// <summary>Unbekannte Felder; bleiben beim Speichern erhalten.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
