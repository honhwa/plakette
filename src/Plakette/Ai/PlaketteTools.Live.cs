// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json.Nodes;
using ModelContextProtocol.Protocol;
using Plakette.Core.Automation;
using Plakette.Core.Automation.Live;
using Plakette.Core.Format;
using Plakette.Core.Resources;
using Plakette.UI;

namespace Plakette.Ai;

// Spezifikation 0.3 §6.4, §7 C10: die Werkzeuge der Live-Verbindung (live_status, live_connect, live_show, live_select,
// live_screenshot, live_open, live_disconnect). Sie stehen immer in tools/list; ohne ai.live antworten sie mit
// ai.live.disabled und dem Hinweis auf die Einstellung (kein Neustart nötig, die Einstellungen gelten bei jedem Aufruf).
internal sealed partial class PlaketteTools
{
    /// <summary>Die Ziele von <c>live_screenshot</c>.</summary>
    internal static readonly string[] CaptureTargets = ["window", "canvas"];

    partial void AddLiveTools(List<ToolDefinition> tools)
    {
        tools.Add(Define(Describe("live_status", "Live connection status",
            "Lists the running Plakette apps that accept a live connection (switched on in Plakette under Settings > AI assistants) and, for the connected one, its open tab, page, operator mode and the revision of its active label. Needs no connection.",
            """{"type": "object", "properties": {}, "additionalProperties": false}""",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), LiveStatusAsync));

        tools.Add(Define(Describe("live_connect", "Connect to the running app",
            "Connects to the running Plakette app. The user must allow it in Plakette (once per connection; without an answer within 60 seconds it is refused: ai.live.denied). Afterwards document \"live\" means the label in the app's active tab: read it with label_get, change it with label_edit (each call is one step the user can undo with Ctrl+Z), save it with label_save. instance is needed only when several apps run (see live_status).",
            """{"type": "object", "properties": {"instance": {"type": "string", "description": "Instance from live_status (process ID of the app); only needed when several apps run."}}, "additionalProperties": false}""",
            null, readOnly: false, destructive: false, idempotent: true, openWorld: false), LiveConnectAsync));

        tools.Add(Define(Describe("live_show", "Show page in the app",
            "Switches the connected app to a page: " + string.Join(", ", MainWindow.PageSlugs) + ". On \"designer\", label and labelPage choose the label in the file and its page (\"main\", \"back\", \"header\", \"footer\" or a page ID).",
            "{\"type\": \"object\", \"properties\": {\"page\": {\"type\": \"string\", \"enum\": [" + string.Join(", ", MainWindow.PageSlugs.Select(s => "\"" + s + "\"")) + "], \"description\": \"Page of the app.\"}, " + LabelProperty + ", \"labelPage\": {\"type\": \"string\", \"description\": \"Page of the label in the designer: \\\"main\\\" (default), \\\"back\\\", \\\"header\\\", \\\"footer\\\" or a page ID.\"}}, \"required\": [\"page\"], \"additionalProperties\": false}",
            null, readOnly: false, destructive: false, idempotent: true, openWorld: false), LiveShowAsync));

        tools.Add(Define(Describe("live_select", "Select items in the app",
            "Selects items of the active label in the designer of the connected app (IDs from label_get with document \"live\") and shows the designer. Returns the IDs that were found and selected.",
            """{"type": "object", "properties": {"itemIds": {"type": "array", "items": {"type": "string"}, "maxItems": 2000, "description": "Item IDs; an empty list clears the selection."}}, "required": ["itemIds"], "additionalProperties": false}""",
            null, readOnly: false, destructive: false, idempotent: true, openWorld: false), LiveSelectAsync));

        tools.Add(Define(Describe("live_screenshot", "Image of the app window",
            "Returns a PNG image of the connected app's own window (target \"window\") or of the design area (target \"canvas\", the designer must be shown). Never a screenshot of the screen. Refused while a password dialog is open in the app.",
            "{\"type\": \"object\", \"properties\": {\"target\": {\"type\": \"string\", \"enum\": [\"window\", \"canvas\"], \"description\": \"What to capture (default window).\"}, \"maxPx\": {\"type\": \"integer\", \"minimum\": 16, \"maximum\": " + AutomationLimits.MaxImagePixels.ToString(CultureInfo.InvariantCulture) + ", \"description\": \"Longest edge in pixels (default: the size of the window, at most " + AutomationLimits.MaxImagePixels.ToString(CultureInfo.InvariantCulture) + ").\"}}, \"additionalProperties\": false}",
            null, readOnly: true, destructive: false, idempotent: true, openWorld: false), LiveScreenshotAsync));

        tools.Add(Define(Describe("live_open", "Open file in the app",
            "Opens a label file (.plakette, ZPL or a format of an import module) in a new tab of the connected app; if it is open already, that tab becomes active. Files that need a password Plakette does not know, and labels that name files on other computers that are not trusted, are refused.",
            "{\"type\": \"object\", \"properties\": {\"path\": {\"type\": \"string\", \"description\": \"Path of the file to open.\"}}, \"required\": [\"path\"], \"additionalProperties\": false}",
            null, readOnly: false, destructive: false, idempotent: false, openWorld: false), LiveOpenAsync));

        tools.Add(Define(Describe("live_disconnect", "Disconnect from the app",
            "Ends the live connection to the app. The user can also end it in Plakette at any time.",
            """{"type": "object", "properties": {}, "additionalProperties": false}""",
            null, readOnly: false, destructive: false, idempotent: true, openWorld: false), LiveDisconnectAsync));
    }

    /// <summary>Die Live-Verbindung des Servers; ohne (C9 allein, Attrappen der Tests) null.</summary>
    private ILiveConnection? LiveConnection => _env.Live as ILiveConnection;

    /// <summary>Prüft <c>ai.enabled</c> und <c>ai.live</c> und gibt die Verbindung zurück.</summary>
    private ILiveConnection LiveFor(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Live);
        return LiveConnection ?? throw new AutomationException(AutomationCodes.LiveNotConnected, AiStrings.Ai_Live_NotConnected);
    }

    private async Task<ToolOutcome> LiveStatusAsync(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Live);
        var live = LiveConnection;
        var result = new JsonObject
        {
            ["instances"] = live?.Instances() ?? [],
            ["connected"] = live?.Connected,
        };
        if (live?.Connected is { } instance)
        {
            call.LoggedDocument = "live:" + instance;
            try
            {
                result["app"] = await live.CallAsync(null, LiveProtocol.Status, null, call.CancellationToken).ConfigureAwait(false);
            }
            catch (AutomationException ex) when (ex.Code == AutomationCodes.LiveNotConnected)
            {
                // Inzwischen getrennt
                result["connected"] = null;
            }
        }
        return Json(result);
    }

    private async Task<ToolOutcome> LiveConnectAsync(ToolCall call)
    {
        var live = LiveFor(call);
        var instance = await live.ConnectAsync(call.Arguments.Text("instance"), call.Client, call.CancellationToken).ConfigureAwait(false);
        call.LoggedDocument = "live:" + instance;
        return Json(new JsonObject { ["connected"] = true, ["instance"] = instance });
    }

    private async Task<ToolOutcome> LiveShowAsync(ToolCall call)
    {
        var live = LiveFor(call);
        var args = call.Arguments;
        var page = args.Choice("page", MainWindow.PageSlugs);
        var parameters = new JsonObject { ["page"] = page };
        if (args.Int("label", 0, int.MaxValue) is { } label) parameters["label"] = label;
        if (args.Text("labelPage") is { } labelPage) parameters["labelPage"] = labelPage;
        call.LoggedDocument = "live";
        var answer = await live.CallAsync(null, LiveProtocol.Show, parameters, call.CancellationToken).ConfigureAwait(false);
        return Json(answer ?? new JsonObject());
    }

    private async Task<ToolOutcome> LiveSelectAsync(ToolCall call)
    {
        var live = LiveFor(call);
        var ids = call.Arguments.TextList("itemIds") ?? throw ToolArguments.Error(AiStrings.Ai_Argument_Missing, "itemIds");
        call.LoggedDocument = "live";
        var answer = await live.CallAsync(null, LiveProtocol.Select, new JsonObject { ["itemIds"] = new JsonArray([.. ids.Select(i => (JsonNode)i)]) },
            call.CancellationToken).ConfigureAwait(false);
        return Json(answer ?? new JsonObject());
    }

    private async Task<ToolOutcome> LiveScreenshotAsync(ToolCall call)
    {
        var live = LiveFor(call);
        var args = call.Arguments;
        var parameters = new JsonObject { ["target"] = args.Choice("target", CaptureTargets, "window") };
        if (args.Int("maxPx", 16, AutomationLimits.MaxImagePixels) is { } maxPx) parameters["maxPx"] = maxPx;
        call.LoggedDocument = "live";
        var answer = await live.CallAsync(null, LiveProtocol.Capture, parameters, call.CancellationToken).ConfigureAwait(false) as JsonObject;
        byte[] png;
        try
        {
            png = Convert.FromBase64String(LiveProtocol.Text(answer, "png") ?? "");
        }
        catch (FormatException ex)
        {
            throw new AutomationException(AutomationCodes.Failed, LiveStrings.Live_Protocol_Invalid, ex);
        }
        if (png.Length == 0) throw new AutomationException(AutomationCodes.Failed, LiveStrings.Live_Protocol_Invalid);
        if (!AutomationLimits.FitsPng(png.Length))
            throw new AutomationException(AutomationCodes.Size, string.Format(CultureInfo.CurrentCulture, LiveStrings.Live_Capture_TooLarge, png.Length, AutomationLimits.MaxPngBytes));
        var info = new JsonObject
        {
            ["target"] = parameters["target"]!.DeepClone(),
            ["width"] = LiveProtocol.Int(answer, "width"),
            ["height"] = LiveProtocol.Int(answer, "height"),
        };
        return new ToolOutcome(new CallToolResult
        {
            Content = [ImageContentBlock.FromBytes(png, "image/png"), new TextContentBlock { Text = info.ToJsonString(JsonText) }],
        });
    }

    private async Task<ToolOutcome> LiveOpenAsync(ToolCall call)
    {
        var live = LiveFor(call);
        var path = call.Arguments.RequiredText("path");
        call.LoggedPath = path;
        // Wie jedes lesende Pfad-Argument (§6.8): Pfad-Wächter ohne Zugriff, unterstützte Endung, höchstens 32 MiB
        var full = call.Policy.PrepareRead(path, ModuleExtensions());
        call.LoggedPath = full;
        var answer = await live.CallAsync(null, LiveProtocol.Open, new JsonObject { ["path"] = full }, call.CancellationToken).ConfigureAwait(false);
        return Json(answer ?? new JsonObject(), LiveProtocol.Int(answer as JsonObject, "revision"));
    }

    private async Task<ToolOutcome> LiveDisconnectAsync(ToolCall call)
    {
        call.Policy.Demand(AutomationAction.Live);
        bool was = LiveConnection is { } live && await live.DisconnectAsync().ConfigureAwait(false);
        return Json(new JsonObject { ["disconnected"] = was });
    }

    /// <summary>
    /// <c>label_save</c> mit <c>document: "live"</c>: speichert das aktive Etikett der App. Das Ziel prüft der Server wie bei
    /// jedem Speichern (Schreibordner, Endung, Überschreiben nur mit <c>overwrite</c>); ohne <c>path</c> die Datei des
    /// Reiters. Betriebsart, Schutz und Bibliothek prüft zusätzlich die App.
    /// </summary>
    private async Task<ToolOutcome> LiveSaveAsync(ToolCall call)
    {
        var live = LiveFor(call);
        var args = call.Arguments;
        call.LoggedDocument = "live";
        var target = args.Text("path");
        if (target is null)
        {
            var status = await live.CallAsync(null, LiveProtocol.Status, null, call.CancellationToken).ConfigureAwait(false) as JsonObject;
            target = LiveProtocol.Text(status, "path");
            if (string.IsNullOrWhiteSpace(target)) throw ToolArguments.Error(LiveStrings.Live_Save_NoPath);
        }
        call.LoggedPath = target;
        var full = call.Policy.PrepareWrite(target, args.Bool("overwrite"), [LabelFile.Extension]);
        call.LoggedPath = full;
        var answer = await live.CallAsync(null, LiveProtocol.Save, new JsonObject { ["path"] = full }, call.CancellationToken).ConfigureAwait(false) as JsonObject;
        var revision = LiveProtocol.Int(answer, "revision") ?? 0;
        return Structured(new JsonObject
        {
            ["path"] = LiveProtocol.Text(answer, "path") ?? full,
            ["bytes"] = LiveProtocol.Int(answer, "bytes") ?? 0,
            ["revision"] = revision,
        }, revision);
    }
}
