// SPDX-License-Identifier: MIT
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;

namespace Plakette.Import.NiceLabel.Serialization;

/// <summary>JSON-Ausgabe von Zwischenmodell und Bericht (maschinenlesbar).</summary>
public static class ImportJson
{
    /// <summary>Optionen; <paramref name="includeBinary"/> = Binärdaten (Bilder, DEVMODE) als Base64 mit ausgeben.</summary>
    public static JsonSerializerOptions Options(bool includeBinary = false)
    {
        var o = new JsonSerializerOptions
        {
            WriteIndented = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        };
        o.Converters.Add(new JsonStringEnumConverter());
        o.Converters.Add(new BlobConverter(includeBinary));
        return o;
    }

    /// <summary>Zwischenmodell als JSON.</summary>
    public static string Serialize(ImportedDocument document, bool includeBinary = false)
        => JsonSerializer.Serialize(document, Options(includeBinary));

    /// <summary>Bericht als JSON (mit Zusammenfassung).</summary>
    public static string Serialize(ImportReport report)
        => JsonSerializer.Serialize(new
        {
            report.FileName,
            report.SourceFormat,
            Summary = new { Uebernommen = report.CountUebernommen, Angenaehert = report.CountAngenaehert, NichtUebernommen = report.CountNichtUebernommen },
            report.Entries,
        }, Options());

    /// <summary>Ergebnis (Status, Meldung, Bericht, optional Modell) als JSON.</summary>
    public static string Serialize(ImportResult result, bool includeDocument = true, bool includeBinary = false)
        => JsonSerializer.Serialize(new
        {
            result.Status,
            result.Failure,
            result.Message,
            Report = JsonDocument.Parse(Serialize(result.Report)).RootElement,
            Document = includeDocument && result.Document is not null
                ? JsonDocument.Parse(Serialize(result.Document, includeBinary)).RootElement
                : (JsonElement?)null,
        }, Options(includeBinary));

    private sealed class BlobConverter(bool includeData) : JsonConverter<BinaryBlob>
    {
        public override BinaryBlob? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            using var doc = JsonDocument.ParseValue(ref reader);
            var data = doc.RootElement.TryGetProperty("data", out var d) ? d.GetBytesFromBase64() : [];
            var blob = new BinaryBlob(data);
            if (doc.RootElement.TryGetProperty("detectedFormat", out var f) && f.ValueKind == JsonValueKind.String) blob.DetectedFormat = f.GetString();
            return blob;
        }

        public override void Write(Utf8JsonWriter writer, BinaryBlob value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            writer.WriteNumber("length", value.Length);
            writer.WriteString("sha256", value.Sha256);
            if (value.DetectedFormat is not null) writer.WriteString("detectedFormat", value.DetectedFormat);
            if (includeData) writer.WriteBase64String("data", value.Data);
            writer.WriteEndObject();
        }
    }
}

/// <summary>Bericht als lesbarer Text (deutsch).</summary>
public static class ReportText
{
    /// <summary>Formatiert den Bericht.</summary>
    public static string Format(ImportResult result)
    {
        var r = result.Report;
        var sb = new StringBuilder();
        sb.AppendLine($"Import-Bericht: {r.FileName} ({r.SourceFormat})");
        sb.AppendLine($"Ergebnis: {StatusText(result.Status)}{(result.Message is null ? "" : " – " + result.Message)}");
        sb.AppendLine($"Übernommen: {r.CountUebernommen}   Angenähert: {r.CountAngenaehert}   Nicht übernommen: {r.CountNichtUebernommen}");
        foreach (var group in r.Entries.GroupBy(e => e.Status).OrderBy(g => g.Key))
        {
            sb.AppendLine();
            sb.AppendLine(group.Key switch
            {
                ReportStatus.Uebernommen => "== Übernommen ==",
                ReportStatus.Angenaehert => "== Angenähert ==",
                _ => "== Nicht übernommen ==",
            });
            foreach (var e in group)
            {
                sb.Append($"- [{e.Category}] {e.Subject}: {e.Reason}");
                if (!string.IsNullOrEmpty(e.Location)) sb.Append($"  (Ort: {e.Location})");
                sb.AppendLine();
            }
        }
        return sb.ToString();
    }

    private static string StatusText(ImportStatus s) => s switch
    {
        ImportStatus.Importiert => "importiert",
        ImportStatus.Abgelehnt => "abgelehnt",
        _ => "fehlerhaft",
    };
}
