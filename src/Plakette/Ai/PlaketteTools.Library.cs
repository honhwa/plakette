// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Format;
using Plakette.Core.Library;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using Plakette.Core.Security;
using Plakette.Core.Settings;

namespace Plakette.Ai;

// Bibliothek nur lesend (Spezifikation 0.3 §1.2, §6.4): auflisten, Verlauf, eine Version schreibgeschützt öffnen. Freigeben,
// Einchecken, Löschen, Zurücksetzen und alles Schreibende gibt es über die KI nicht.
internal sealed partial class PlaketteTools
{
    /// <summary>Höchstzahl der Vorlagen in einem Ergebnis von <c>library_list</c>.</summary>
    public const int MaxLibraryEntries = 500;

    private const string LibraryProperty = """
        "library": {"type": "string", "description": "Name or folder of a template library set up in Plakette (default: the first one)."}
        """;

    private void AddLibraryTools(List<ToolDefinition> tools)
    {
        tools.Add(Define(Describe("library_list", "List library templates",
            "Lists the templates of a template library set up in Plakette (read only): path, version, approval, who checked it out, tags and description. search looks in names, tags, descriptions and contents; folder limits the list to a folder of the library. Long lists come in pages: pass nextCursor as cursor.",
            "{\"type\": \"object\", \"properties\": {" + LibraryProperty + ", \"search\": {\"type\": \"string\", \"description\": \"Search text.\"}, \"folder\": {\"type\": \"string\", \"description\": \"Folder inside the library, e.g. \\\"Shipping\\\".\"}, " + CursorProperty + "}, \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), LibraryList));

        tools.Add(Define(Describe("library_history", "Template history",
            "Returns the versions of a library template (number, time, user, comment, size) and its approvals. Long results come in pages: pass nextCursor as cursor.",
            "{\"type\": \"object\", \"properties\": {\"template\": {\"type\": \"string\", \"description\": \"Path of the template in the library, e.g. \\\"Shipping/parcel.plakette\\\".\"}, " + LibraryProperty + ", " + CursorProperty + "}, \"required\": [\"template\"], \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), LibraryHistory));

        tools.Add(Define(Describe("library_open", "Open library template",
            "Opens a version of a library template read only and returns a document ID and its outline. The document can be read, checked, previewed and saved as a copy outside the library, but not changed in the library. If the result would be longer than 40 000 characters, outline is null and outlineTooLarge is true: read the outline with label_get (view outline, in pages with cursor).",
            "{\"type\": \"object\", \"properties\": {\"template\": {\"type\": \"string\", \"description\": \"Path of the template in the library.\"}, \"version\": {\"type\": \"integer\", \"minimum\": 1, \"description\": \"Version number (default: the latest).\"}, " + LibraryProperty + "}, \"required\": [\"template\"], \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: false, openWorld: false), LibraryOpen));
    }

    /// <summary>
    /// Die Bibliothek aus den Einstellungen (Name des Ordners oder Pfad wie eingestellt; ohne Angabe die erste). Der Ordner
    /// läuft im Bereich der KI durch den Pfad-Wächter (andere Rechner nur aus <c>files.trustedHosts</c>), ohne Zugriff.
    /// </summary>
    private TemplateLibrary Library(ToolCall call)
    {
        var settings = call.Policy.Settings;
        var folders = (settings.LibraryFolders ?? []).Where(f => !string.IsNullOrWhiteSpace(f)).Select(f => f.Trim()).ToList();
        if (folders.Count == 0) throw new AutomationException(AutomationCodes.Argument, AiStrings.Ai_Library_None);
        string root;
        if (call.Arguments.Text("library") is { } wanted && wanted.Trim().Length > 0)
        {
            var name = wanted.Trim();
            root = folders.FirstOrDefault(f => string.Equals(f, name, StringComparison.OrdinalIgnoreCase))
                ?? folders.FirstOrDefault(f => string.Equals(Path.GetFileName(Path.TrimEndingDirectorySeparator(f)), name, StringComparison.OrdinalIgnoreCase))
                ?? throw ToolArguments.Error(AiStrings.Ai_Library_Unknown, name, string.Join(", ", folders));
        }
        else root = folders[0];
        string? denial;
        using (PathGuard.TrustedHostsOnly()) denial = PathGuard.Denial(root);
        if (denial is not null)
            throw new AutomationException(PathGuard.Classify(root).Kind == PathKind.Remote ? AutomationCodes.PathRemote : AutomationCodes.PathDenied, denial);
        return TemplateLibrary.Open(root, LibraryUser.Current(settings.LibraryUserName), _env.Clock);
    }

    private ToolOutcome LibraryList(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Read);
        var args = call.Arguments;
        var search = args.Text("search");
        var folder = args.Text("folder");
        var cursor = args.Text("cursor");
        var library = Library(call);
        var entries = search is not null ? library.Search(search) : library.List(string.IsNullOrWhiteSpace(folder) ? null : folder.Trim());
        if (search is not null && !string.IsNullOrWhiteSpace(folder))
            entries = [.. entries.Where(e => e.Path.StartsWith(folder.Trim().TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase))];
        var list = new JsonArray();
        foreach (var entry in entries.Take(MaxLibraryEntries)) list.Add(Entry(entry));
        var result = new JsonObject { ["library"] = library.Name, ["templates"] = list, ["total"] = entries.Count };
        if (entries.Count > MaxLibraryEntries) result["truncated"] = true;
        return Paged(result.ToJsonString(JsonText), cursor, AutomationLimits.MaxTextChars);
    }

    private ToolOutcome LibraryHistory(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Read);
        var template = call.Arguments.RequiredText("template");
        var cursor = call.Arguments.Text("cursor");
        var library = Library(call);
        var entry = library.Get(template);
        call.LoggedPath = entry.Path;
        var versions = new JsonArray();
        foreach (var version in entry.Versions)
        {
            versions.Add(new JsonObject
            {
                ["number"] = version.Number,
                ["time"] = Time(version.Time),
                ["user"] = version.User,
                ["comment"] = version.Comment,
                ["size"] = version.Size,
                ["kind"] = JsonNamingPolicy.CamelCase.ConvertName(version.Kind.ToString()),
                ["basedOn"] = version.BasedOn,
            });
        }
        var approvals = new JsonArray();
        foreach (var approval in library.Approvals(entry.Path))
        {
            approvals.Add(new JsonObject
            {
                ["version"] = approval.Version,
                ["user"] = approval.User,
                ["time"] = Time(approval.Time),
                ["comment"] = approval.Comment,
                ["revoked"] = approval.Revoked,
            });
        }
        var result = new JsonObject { ["library"] = library.Name, ["template"] = entry.Path, ["versions"] = versions, ["approvals"] = approvals };
        return Paged(result.ToJsonString(JsonText), cursor, AutomationLimits.MaxTextChars);
    }

    private ToolOutcome LibraryOpen(ToolCall call)
    {
        var policy = call.Policy;
        policy.Demand(AutomationAction.Read);
        var args = call.Arguments;
        var template = args.RequiredText("template");
        int? wanted = args.Int("version", 1, int.MaxValue);
        var library = Library(call);
        var entry = library.Get(template);
        call.LoggedPath = entry.Path;
        int number = wanted ?? entry.Latest?.Number
            ?? throw new LibraryException(LibraryErrorKind.InvalidVersion, string.Format(CultureInfo.CurrentCulture, LibraryStrings.Library_Error_NoVersions, entry.Path));
        var bytes = library.ReadVersion(entry.Path, number);
        var document = LabelFile.Deserialize(Encoding.UTF8.GetString(SettingsStore.SkipUtf8Bom(bytes)));
        LabelImages.SetBaseDirectory(document, Path.GetDirectoryName(library.FullPath(entry.Path)));
        ItemNames.Register(document);
        RefuseDisabled(document, entry.Path, policy.Settings);
        var opened = _workspace.Open(document, WorkspaceOrigin.Library, library.FullPath(entry.Path), readOnly: true);
        call.LoggedDocument = opened.Id;
        return WithOutline(new JsonObject
        {
            ["document"] = opened.Id,
            ["revision"] = opened.Revision,
            ["readOnly"] = true,
            ["protected"] = opened.Protected,
            ["template"] = entry.Path,
            ["version"] = number,
            ["approved"] = entry.Approval?.Version == number,
            ["outline"] = LabelOutline.Build(opened.Document, clock: _env.Clock),
        }, opened.Revision);
    }

    private static JsonObject Entry(LibraryEntry entry)
    {
        var node = new JsonObject
        {
            ["path"] = entry.Path,
            ["name"] = entry.Name,
            ["folder"] = entry.Folder,
            ["latestVersion"] = entry.Latest?.Number ?? 0,
            ["versions"] = entry.Versions.Count,
            ["modified"] = entry.Modified,
        };
        if (entry.Tags.Count > 0) node["tags"] = new JsonArray([.. entry.Tags.Select(t => (JsonNode)t)]);
        if (entry.Description.Length > 0) node["description"] = entry.Description;
        if (entry.Approval is { } approval)
        {
            node["approvedVersion"] = approval.Version;
            node["latestApproved"] = entry.LatestApproved;
        }
        if (entry.CheckOut is { } checkOut) node["checkedOutBy"] = checkOut.User;
        return node;
    }

    private static string Time(DateTimeOffset time) => time.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
