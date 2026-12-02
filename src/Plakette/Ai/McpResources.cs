// SPDX-License-Identifier: MIT
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ModelContextProtocol;
using ModelContextProtocol.Protocol;
using Plakette.Core.Automation;
using Plakette.Core.Catalog;
using Plakette.Core.Format;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Ai;

/// <summary>
/// Die Ressourcen des MCP-Servers (Spezifikation 0.3 §6.4): <c>plakette://schema/file</c>, <c>plakette://schema/{section}</c>,
/// die eingebettete englische Doku <c>plakette://docs/{name}</c>, der Etikettenkatalog <c>plakette://catalog/stocks</c> und die
/// Beispiel-Etiketten <c>plakette://samples/{name}</c>. Namen und Beschreibungen sind englisch und fest (E3). Wie die
/// Werkzeuge gelten sie nur mit <c>ai.enabled</c>.
/// </summary>
internal sealed class McpResources(McpEnvironment environment)
{
    /// <summary>Vorsilbe aller Ressourcen.</summary>
    public const string Scheme = "plakette://";

    /// <summary>Die eingebetteten Dokumente: Name der Ressource → Datei unter <c>docs/</c>.</summary>
    public static IReadOnlyDictionary<string, string> Docs { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["file-format"] = "file-format.md",
        ["limitations"] = "limitations.md",
        // Die Bedienung des Designers steht in usage.md
        ["usage-designer"] = "usage.md",
        ["zpl-output"] = "zpl-output.md",
        ["ai"] = "ai.md",
    };

    private const string SamplePrefix = "Plakette.Samples.";
    private const string DocPrefix = "Plakette.Docs.";

    /// <summary>Die Namen der eingebetteten Beispiel-Etiketten (ohne Endung).</summary>
    public static IReadOnlyList<string> Samples { get; } =
        [.. typeof(McpResources).Assembly.GetManifestResourceNames()
            .Where(n => n.StartsWith(SamplePrefix, StringComparison.Ordinal) && n.EndsWith(LabelFile.Extension, StringComparison.OrdinalIgnoreCase))
            .Select(n => n[SamplePrefix.Length..^LabelFile.Extension.Length])
            .Order(StringComparer.Ordinal)];

    /// <summary>Die festen Ressourcen für <c>resources/list</c>.</summary>
    public static IList<Resource> List()
    {
        var list = new List<Resource>
        {
            new() { Uri = Scheme + "schema/file", Name = "schema-file", Title = "Label file schema", MimeType = "application/schema+json",
                Description = "JSON Schema (2020-12) of the .plakette file format, generated from the model." },
            new() { Uri = Scheme + "catalog/stocks", Name = "catalog-stocks", Title = "Label stock catalog", MimeType = "application/json",
                Description = "Label stock catalog: built-in, company and user entries with size, layout and recommended dpi." },
        };
        foreach (var (name, file) in Docs)
            list.Add(new Resource { Uri = Scheme + "docs/" + name, Name = "docs-" + name, Title = "Plakette documentation: " + file, MimeType = "text/markdown",
                Description = "English documentation of Plakette (" + file + ")." });
        foreach (var sample in Samples)
            list.Add(new Resource { Uri = Scheme + "samples/" + sample, Name = "sample-" + sample, Title = "Sample label " + sample, MimeType = "application/json",
                Description = "Sample label in the .plakette file format." });
        return list;
    }

    /// <summary>Die Vorlagen für <c>resources/templates/list</c>.</summary>
    public static IList<ResourceTemplate> Templates() =>
    [
        new() { UriTemplate = Scheme + "schema/{section}", Name = "schema-section", Title = "Label file schema section", MimeType = "application/json",
            Description = "A section of the file format schema: overview, setup, item:<type>, variable:<type>, function:<type> or database (as schema_get)." },
        new() { UriTemplate = Scheme + "docs/{name}", Name = "docs", Title = "Plakette documentation", MimeType = "text/markdown",
            Description = "English documentation: " + string.Join(", ", Docs.Keys) + "." },
        new() { UriTemplate = Scheme + "samples/{name}", Name = "samples", Title = "Sample labels", MimeType = "application/json",
            Description = "Sample labels: " + string.Join(", ", Samples) + "." },
    ];

    /// <summary>Liest eine Ressource.</summary>
    /// <exception cref="McpProtocolException">Unbekannte Ressource oder KI-Assistenten abgeschaltet.</exception>
    public ReadResourceResult Read(string uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        var policy = AutomationPolicy.Load(environment.Layers(), environment.SettingsPath, environment.Environment);
        if (policy.Check(AutomationAction.Read) is { } denial) throw new McpProtocolException(denial.Message, McpErrorCode.InvalidRequest);
        Core.Security.PathGuard.Configure(policy.Settings.RemoteFiles, policy.Settings.TrustedFileHosts);
        if (!uri.StartsWith(Scheme, StringComparison.Ordinal)) throw NotFound(uri);
        var path = Uri.UnescapeDataString(uri[Scheme.Length..]);
        if (path == "schema/file") return Text(uri, LabelSchema.Generate(), "application/schema+json");
        if (path.StartsWith("schema/", StringComparison.Ordinal))
        {
            try
            {
                return Text(uri, SchemaSections.Get(path["schema/".Length..]).ToJsonString(PlaketteTools.JsonText), "application/json");
            }
            catch (ArgumentException)
            {
                throw NotFound(uri);
            }
        }
        if (path.StartsWith("docs/", StringComparison.Ordinal) && Docs.TryGetValue(path["docs/".Length..], out var file))
            return Text(uri, Embedded(DocPrefix + file) ?? throw NotFound(uri), "text/markdown");
        if (path.StartsWith("samples/", StringComparison.Ordinal) && Samples.Contains(path["samples/".Length..], StringComparer.Ordinal))
            return Text(uri, Embedded(SamplePrefix + path["samples/".Length..] + LabelFile.Extension) ?? throw NotFound(uri), "application/json");
        if (path == "catalog/stocks") return Text(uri, Stocks(policy.Settings), "application/json");
        throw NotFound(uri);
    }

    private static string Stocks(PlaketteSettings settings)
    {
        var catalog = PlaketteTools.Catalog(settings);
        var list = new JsonArray();
        foreach (var stock in catalog.Search(null))
        {
            var node = new JsonObject
            {
                ["id"] = stock.Id,
                ["name"] = stock.DisplayName,
                ["source"] = JsonNamingPolicy.CamelCase.ConvertName(stock.Source.ToString()),
                ["widthMm"] = stock.WidthMm,
                ["heightMm"] = stock.HeightMm,
                ["columns"] = stock.Columns,
                ["rows"] = stock.Rows,
            };
            if (stock.Dpi is { } dpi) node["dpi"] = dpi;
            list.Add(node);
        }
        return new JsonObject { ["stocks"] = list }.ToJsonString(PlaketteTools.JsonText);
    }

    /// <summary>Text einer eingebetteten Datei; null = gibt es nicht.</summary>
    internal static string? Embedded(string name)
    {
        using var stream = typeof(McpResources).Assembly.GetManifestResourceStream(name);
        if (stream is null) return null;
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        return reader.ReadToEnd();
    }

    private static ReadResourceResult Text(string uri, string text, string mimeType) => new()
    {
        Contents = [new TextResourceContents { Uri = uri, MimeType = mimeType, Text = text }],
    };

    private static McpProtocolException NotFound(string uri) =>
        new(string.Format(System.Globalization.CultureInfo.CurrentCulture, AiStrings.Ai_Resource_Unknown, uri), McpErrorCode.ResourceNotFound);
}
