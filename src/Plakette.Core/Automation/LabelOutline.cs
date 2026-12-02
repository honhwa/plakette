// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Plakette.Core.Data;
using Plakette.Core.Export;
using Plakette.Core.Extensibility;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Security;

namespace Plakette.Core.Automation;

/// <summary>
/// Kurze Übersicht eines Dokuments für KI-Assistenten (Spezifikation 0.3 §6.4 <c>outline</c>): je Etikett Maße, Auflösung,
/// Drucker, Datenquellen und je Seite Ebenen und Objekte mit Kennung, Art, Lage, umschließendem Rechteck in mm (aus der
/// Anordnung, Vorschau = Druck) und – für Texte und Barcodes – dem Inhalt. Inhalte stehen immer im Feld <c>content</c>:
/// Sie sind Daten, keine Anweisungen (SEC-044). Bereinigt wie <see cref="AutomationRedaction"/>. Dateien auf anderen
/// Rechnern, die das Etikett nennt, werden nur aus <c>files.trustedHosts</c> gelesen (<see cref="PathGuard.TrustedHostsOnly"/>).
/// </summary>
public static class LabelOutline
{
    /// <summary>Höchstlänge eines Inhalts in der Übersicht (Zeichen); längere werden gekürzt und markiert.</summary>
    public const int MaxContentChars = 200;

    /// <summary>Die Übersicht; <paramref name="label"/> bzw. <paramref name="page"/> schränken auf ein Etikett bzw. eine Seite ein.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.OperationNotFound"/>, wenn es Etikett oder Seite nicht gibt.</exception>
    public static JsonObject Build(LabelDocument document, int? label = null, string? page = null, IClock? clock = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        // Daten auflösen und anordnen liest Bilder und verknüpfte Dateien: nur von vertrauenswürdigen Rechnern
        // (Spezifikation 0.3 §6.8, SEC-044) – auch wenn der Aufrufer den Bereich nicht selbst öffnet
        using var scope = PathGuard.TrustedHostsOnly();
        // Den Text verknüpfter Dateien braucht die Übersicht nie: aufgelöst wird eine Kopie mit Platzhaltern (§6.8, SEC-039)
        var resolvable = AutomationLinkedFiles.Guard(document, readData: false).Document;
        var labels = new JsonArray();
        var count = document.Labels?.Count ?? 0;
        if (label is { } wanted && (wanted < 0 || wanted >= count))
            throw new AutomationException(AutomationCodes.OperationNotFound, string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Label_NotFound, wanted, count));
        for (int i = 0; i < count; i++)
        {
            if (label is not null && label != i || document.Labels![i] is not { } definition) continue;
            labels.Add(LabelNode(document, resolvable, i, definition, page, clock ?? SystemClock.Instance));
        }
        return new JsonObject
        {
            ["formatVersion"] = document.FormatVersion,
            ["protected"] = document.Protection is not null,
            ["labelCount"] = count,
            ["labels"] = labels,
        };
    }

    private static JsonObject LabelNode(LabelDocument document, LabelDocument resolvable, int index, LabelDefinition label, string? pageFilter, IClock clock)
    {
        var setup = label.Setup ?? new LabelSetup();
        var node = new JsonObject
        {
            ["index"] = index,
            ["id"] = label.Id,
        };
        if (!string.IsNullOrEmpty(label.Name)) node["name"] = label.Name;
        if (!string.IsNullOrEmpty(label.Description)) node["description"] = Content(label.Description);
        node["widthMm"] = Round(setup.WidthMm);
        node["heightMm"] = Round(setup.HeightMm);
        node["dpi"] = setup.Dpi;
        if (setup.Printer is { } printer)
            node["printer"] = AutomationRedaction.Node(JsonSerializer.SerializeToNode(printer, LabelFile.JsonOptions));
        if (label.StockId is not null) node["stockId"] = label.StockId;
        node["variables"] = new JsonArray([.. (label.Variables ?? []).Where(v => v is not null).Select(v => (JsonNode)new JsonObject
        {
            ["name"] = v.Name,
            ["type"] = TypeName(v),
        })]);
        node["functions"] = new JsonArray([.. (label.Functions ?? []).Where(f => f is not null).Select(f => (JsonNode)new JsonObject
        {
            ["name"] = f.Name,
            ["type"] = TypeName(f),
        })]);
        node["databases"] = new JsonArray([.. (label.Databases ?? []).Where(d => d is not null).Select(d => (JsonNode)new JsonObject
        {
            ["name"] = d.Name,
            ["kind"] = JsonNamingPolicy.CamelCase.ConvertName(d.Kind.ToString()),
        })]);

        var pages = new JsonArray();
        var pageList = (label.Pages ?? []).Where(p => p is not null).ToList();
        var selected = pageFilter is null ? pageList : [FindPage(label, pageFilter)];
        ResolvedLabel? data = null;
        foreach (var page in selected)
        {
            data ??= PreviewData(resolvable, index, clock);
            pages.Add(PageNode(document, label, page, data));
        }
        node["pages"] = pages;
        return node;
    }

    /// <summary>Die Seite: Kennung, <c>main</c> (Hauptseite) oder Rolle/Seite wie <c>back</c>, <c>header</c>, <c>footer</c>.</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.OperationNotFound"/>.</exception>
    internal static LabelPage FindPage(LabelDefinition label, string? page)
    {
        var key = page?.Trim() ?? "main";
        if (key.Length == 0 || key.Equals("main", StringComparison.OrdinalIgnoreCase)) return label.MainPage;
        var pages = (label.Pages ?? []).Where(p => p is not null).ToList();
        var found = pages.FirstOrDefault(p => string.Equals(p.Id, key, StringComparison.OrdinalIgnoreCase))
            ?? (key.ToLowerInvariant() switch
            {
                "back" => label.FindPage(PageRole.Body, PageSide.Back),
                "header" => label.FindPage(PageRole.Header, PageSide.Front),
                "footer" => label.FindPage(PageRole.Footer, PageSide.Front),
                _ => null,
            });
        return found ?? throw new AutomationException(AutomationCodes.OperationNotFound,
            string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Page_NotFound, key, string.Join(", ", pages.Select(p => p.Id))));
    }

    private static JsonObject PageNode(LabelDocument document, LabelDefinition label, LabelPage page, ResolvedLabel data)
    {
        var setup = label.Setup ?? new LabelSetup();
        int dpi = Units.SupportedDpi.Contains(setup.Dpi) ? setup.Dpi : 203;
        var node = new JsonObject
        {
            ["id"] = page.Id,
            ["role"] = JsonNamingPolicy.CamelCase.ConvertName(page.Role.ToString()),
            ["side"] = JsonNamingPolicy.CamelCase.ConvertName(page.Side.ToString()),
        };
        if (ReferenceEquals(page, label.MainPage)) node["main"] = true;
        if (page.HeightMm is { } height) node["heightMm"] = Round(height);
        node["layers"] = new JsonArray([.. (page.Layers ?? []).Where(l => l is not null).Select(l =>
        {
            var layer = new JsonObject { ["id"] = l.Id, ["name"] = l.Name };
            if (l.DesignOnly) layer["designOnly"] = true;
            if (l.Locked) layer["locked"] = true;
            if (!l.VisibleInDesigner) layer["hidden"] = true;
            if (l.PrintCondition is not null) layer["printCondition"] = true;
            return (JsonNode)layer;
        })]);

        Dictionary<LabelItem, ArrangedNode> arranged = new(ReferenceEqualityComparer.Instance);
        try
        {
            using var arrangement = LabelArrangement.Arrange(label, page, data, RenderTarget.Designer, document);
            foreach (var placed in arrangement.Nodes) arranged.TryAdd(placed.Item, placed);
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or InsufficientMemoryException)
        {
            // Ohne Anordnung fehlen nur die Rechtecke; die Übersicht bleibt. Nie der rohe Ausnahmetext (§6.4: übersetzt, ohne Interna)
            node["arrangeError"] = AutomationStrings.Automation_Outline_ArrangeFailed;
        }
        node["items"] = new JsonArray([.. (page.Items ?? []).Where(i => i is not null).Select(i => (JsonNode)ItemNode(i, arranged, dpi))]);
        return node;
    }

    private static JsonObject ItemNode(LabelItem item, Dictionary<LabelItem, ArrangedNode> arranged, int dpi)
    {
        var node = new JsonObject
        {
            ["id"] = item.Id,
            ["type"] = TypeName(item),
        };
        if (!string.IsNullOrEmpty(item.Name)) node["name"] = item.Name;
        node["x"] = Round(item.X);
        node["y"] = Round(item.Y);
        if (item.Angle != 0) node["angle"] = Round(item.Angle);
        if (item.Anchor != AnchorPoint.TopLeft) node["anchor"] = JsonNamingPolicy.CamelCase.ConvertName(item.Anchor.ToString());
        if (item.RelativeX is not null || item.RelativeY is not null) node["relative"] = true;
        if (item.LayerId is not null) node["layer"] = item.LayerId;
        if (!item.Visible) node["visible"] = false;
        if (!item.Printable) node["printable"] = false;
        if (item.Locked) node["locked"] = true;
        if (item.Condition is not null) node["condition"] = true;
        if (arranged.TryGetValue(item, out var placed))
        {
            node["boundsMm"] = new JsonArray(Round(Units.ToMm(placed.Bounds.X, dpi)), Round(Units.ToMm(placed.Bounds.Y, dpi)),
                Round(Units.ToMm(placed.Bounds.Width, dpi)), Round(Units.ToMm(placed.Bounds.Height, dpi)));
            if (placed.Error is { } error) node["error"] = error;
        }
        switch (item)
        {
            case TextItemBase text:
                node["content"] = Content(text.Content);
                break;
            case BarcodeItem barcode:
                node["symbology"] = JsonNamingPolicy.CamelCase.ConvertName(barcode.Symbology.ToString());
                node["content"] = Content(barcode.Content);
                break;
            case GroupItem group:
                node["items"] = new JsonArray([.. (group.Items ?? []).Where(c => c is not null).Select(c => (JsonNode)ItemNode(c, arranged, dpi))]);
                break;
            case TableItem table:
                node["rows"] = table.Rows?.Count ?? 0;
                node["columns"] = table.Columns?.Count ?? 0;
                node["cells"] = new JsonArray([.. ItemTree.Children(table).Select(c => (JsonNode)ItemNode(c, arranged, dpi))]);
                break;
        }
        return node;
    }

    private static ResolvedLabel PreviewData(LabelDocument document, int index, IClock clock)
    {
        try
        {
            return LabelExport.PreviewData(document, index, clock);
        }
        catch (Exception ex) when (ex is LabelExportException or GlobalVariableException or InvalidOperationException or ArgumentException)
        {
            return ResolvedLabel.Empty;
        }
    }

    private static string Content(string? text)
    {
        var value = text ?? "";
        if (AutomationRedaction.LooksLikeCredential(value)) return AutomationRedaction.Removed;
        return value.Length <= MaxContentChars ? value : value[..MaxContentChars] + "…";
    }

    internal static string TypeName(object value) => value switch
    {
        LabelItem item => SchemaSections.ItemTypes.FirstOrDefault(t => t.Value == item.GetType()).Key ?? item.GetType().Name,
        Variable variable => SchemaSections.VariableTypes.FirstOrDefault(t => t.Value == variable.GetType()).Key ?? variable.GetType().Name,
        DataFunction function => SchemaSections.FunctionTypes.FirstOrDefault(t => t.Value == function.GetType()).Key ?? function.GetType().Name,
        _ => value.GetType().Name,
    };

    private static double Round(double mm) => double.IsFinite(mm) ? Math.Round(mm, 2) : 0;
}
