// SPDX-License-Identifier: MIT
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Plakette.Ai;

/// <summary>Eine Zeile des Aktivitätsprotokolls der KI – nur Angaben, nie Inhalte oder Werte (Spezifikation 0.3 §7 C9).</summary>
/// <param name="Time">Zeitpunkt des Aufrufs.</param>
/// <param name="Tool">Name des Werkzeugs.</param>
/// <param name="Code"><c>ok</c> oder der feste Code des Fehlers.</param>
/// <param name="Client">Name und Version des MCP-Clients, sonst „unbekannter MCP-Client“.</param>
/// <param name="Document">Kennung des Dokuments; null = keine.</param>
/// <param name="Path">Pfad aus dem Aufruf (Lesen bzw. Schreiben); null = keiner.</param>
/// <param name="Revision">Revision des Dokuments danach; null = keine.</param>
internal sealed record AiActivity(DateTimeOffset Time, string Tool, string Code, string Client, string? Document = null, string? Path = null, int? Revision = null);

/// <summary>
/// Aktivitätsprotokoll <c>ki-protokoll.jsonl</c> im Datenordner (Spezifikation 0.3 §7 C9): eine JSON-Zeile je Werkzeugaufruf
/// mit Zeit, Werkzeug, Kennung bzw. Pfad, Code, Revision und Client – ohne Inhalte, Werte oder Argumente. Mehrere Sitzungen
/// und Subagenten starten je einen Server-Prozess; deshalb wird jede Zeile (höchstens <see cref="MaxLineBytes"/>) unter einer
/// Sperre je Datenordner (benannter Mutex) mit <b>einem</b> Schreibvorgang angehängt und sofort geschrieben. Ab
/// <see cref="RotateBytes"/> wird die Datei unter derselben Sperre atomar zur einzigen Vorgängerdatei umbenannt – nie beim
/// Beenden. Fehler beim Schreiben halten kein Werkzeug auf.
/// </summary>
internal sealed class AiActivityLog
{
    /// <summary>Name der Datei.</summary>
    public const string FileName = "ki-protokoll.jsonl";

    /// <summary>Name der Vorgängerdatei nach der Rotation.</summary>
    public const string PreviousFileName = "ki-protokoll.1.jsonl";

    /// <summary>Größe, ab der rotiert wird (5 MB).</summary>
    public const long RotateBytes = 5_000_000;

    /// <summary>Höchstlänge einer Zeile in Bytes (samt Zeilenende).</summary>
    public const int MaxLineBytes = 4096;

    // Größte Länge je Feld in Bytes, wie es in der Zeile steht (UTF-8, mit Maskierung): zusammen mit Zeit, Revision und
    // Schlüsseln bleibt jede Zeile unter MaxLineBytes – auch mit Steuerzeichen (sechs Bytes je Zeichen) und Zeichen außerhalb von ASCII
    private const int MaxNameBytes = 200;
    private const int MaxDocumentBytes = 600;
    private const int MaxPathBytes = 2000;
    private const int MaxClientBytes = 600;

    private static readonly JsonSerializerOptions LineJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly UTF8Encoding Utf8 = new(false);
    private readonly string _mutexName;
    private readonly long _rotateBytes;

    /// <summary>Protokoll im Ordner <paramref name="folder"/>; <paramref name="rotateBytes"/> nur für Tests.</summary>
    public AiActivityLog(string folder, long rotateBytes = RotateBytes)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        Folder = Path.GetFullPath(folder);
        _rotateBytes = rotateBytes;
        // Eine Sperre je Datenordner (alle Server-Prozesse desselben Benutzers); der Name verrät den Pfad nicht
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(OperatingSystem.IsWindows() ? Folder.ToUpperInvariant() : Folder)))[..32];
        _mutexName = "plakette-ki-protokoll-" + hash;
    }

    /// <summary>Der Ordner der Datei.</summary>
    public string Folder { get; }

    /// <summary>Voller Pfad der Datei.</summary>
    public string FilePath => Path.Combine(Folder, FileName);

    /// <summary>Voller Pfad der Vorgängerdatei.</summary>
    public string PreviousPath => Path.Combine(Folder, PreviousFileName);

    /// <summary>
    /// Die Zeile als JSON-Text (ohne Zeilenende), höchstens <see cref="MaxLineBytes"/> Bytes mit Zeilenende: Jedes Feld ist
    /// nach seiner Länge in der Zeile begrenzt (UTF-8 nach der Maskierung), zu lange Angaben enden mit „…“.
    /// </summary>
    internal static string Line(AiActivity entry)
    {
        var node = new JsonObject
        {
            ["time"] = entry.Time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture),
            ["tool"] = Shorten(entry.Tool, MaxNameBytes),
            ["code"] = Shorten(entry.Code, MaxNameBytes),
        };
        if (entry.Document is not null) node["document"] = Shorten(entry.Document, MaxDocumentBytes);
        if (entry.Path is not null) node["path"] = Shorten(entry.Path, MaxPathBytes);
        if (entry.Revision is not null) node["revision"] = entry.Revision;
        node["client"] = Shorten(entry.Client, MaxClientBytes);
        var text = node.ToJsonString(LineJson);
        Debug.Assert(Utf8.GetByteCount(text) + 1 <= MaxLineBytes, "Zeile des KI-Protokolls zu lang");
        return text;
    }

    /// <summary>
    /// Hängt eine Zeile an (mit Rotation ab <see cref="RotateBytes"/>). Wirft nie: ein Fehler beim Schreiben steht nur im
    /// Trace.
    /// </summary>
    public void Write(AiActivity entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var bytes = Utf8.GetBytes(Line(entry) + "\n");
        try
        {
            Directory.CreateDirectory(Folder);
            using var mutex = new Mutex(false, _mutexName);
            bool owned = false;
            try
            {
                try
                {
                    owned = mutex.WaitOne(TimeSpan.FromSeconds(10));
                }
                catch (AbandonedMutexException)
                {
                    // Ein anderer Server endete, während er schrieb: Die Sperre gehört jetzt uns
                    owned = true;
                }
                if (!owned)
                {
                    Trace.TraceWarning("Plakette: Sperre des KI-Protokolls nicht erhalten; Zeile ausgelassen.");
                    return;
                }
                Rotate();
                // Ein Schreibvorgang je Zeile, sofort auf die Platte; andere Prozesse dürfen lesen, schreiben und umbenennen
                using var stream = new FileStream(FilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.None);
                stream.Write(bytes);
                stream.Flush(flushToDisk: false);
            }
            finally
            {
                if (owned) mutex.ReleaseMutex();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or WaitHandleCannotBeOpenedException)
        {
            Trace.TraceWarning($"Plakette: KI-Protokoll nicht geschrieben: {ex.GetType().Name}");
        }
    }

    // Unter der Sperre: ab der Grenze atomar zur einzigen Vorgängerdatei umbenennen
    private void Rotate()
    {
        var info = new FileInfo(FilePath);
        if (!info.Exists || info.Length < _rotateBytes) return;
        File.Move(FilePath, PreviousPath, overwrite: true);
    }

    // Der Text, gekürzt (mit „…“), bis er in der Zeile höchstens maxBytes Bytes belegt
    private static string Shorten(string text, int maxBytes)
    {
        if (Bytes(text) <= maxBytes) return text;
        // Jedes Zeichen belegt mindestens ein Byte: längere Anfänge passen nie
        int low = 0, high = Math.Min(text.Length, maxBytes);
        while (low < high)
        {
            int middle = (low + high + 1) / 2;
            if (Bytes(Cut(text, middle) + "…") <= maxBytes) low = middle;
            else high = middle - 1;
        }
        return Cut(text, low) + "…";

        // Nie ein halbes Ersatzzeichenpaar am Ende
        static string Cut(string value, int length) =>
            length > 0 && length < value.Length && char.IsHighSurrogate(value[length - 1]) ? value[..(length - 1)] : value[..length];
    }

    // Bytes des Texts in der Zeile (UTF-8 nach der Maskierung, ohne Anführungszeichen)
    private static int Bytes(string text) => Utf8.GetByteCount(JsonValue.Create(text).ToJsonString(LineJson)) - 2;
}
