// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Catalog;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Security;

namespace Plakette.Core.Automation;

/// <summary>Ein Befund für KI-Assistenten mit Ort (Spezifikation 0.3 §6.4 <c>label_check</c>).</summary>
/// <param name="Severity">„error“ oder „warning“.</param>
/// <param name="Code">Feste Kennung der Regel (z. B. „item.layer.unknown“, „check.barcode.quietZone“).</param>
/// <param name="Message">Meldung in der Sprache der Oberfläche.</param>
/// <param name="ItemId">Objekt; null = kein Objekt.</param>
/// <param name="Label">Stelle des Etiketts in der Datei (0 = erstes); null = die Datei.</param>
/// <param name="Page">Kennung der Seite des Objekts; null = keine.</param>
/// <param name="DataSource">Variable, Funktion oder Datenbank; null = keine.</param>
public sealed record AutomationIssue(string Severity, string Code, string Message, string? ItemId = null, int? Label = null, string? Page = null,
    string? DataSource = null)
{
    /// <summary>Als JSON <c>{severity, code, itemId, label, page, message}</c> (leere Angaben weggelassen).</summary>
    public JsonObject ToJson()
    {
        var result = new JsonObject { ["severity"] = Severity, ["code"] = Code };
        if (ItemId is not null) result["itemId"] = ItemId;
        if (Label is not null) result["label"] = Label;
        if (Page is not null) result["page"] = Page;
        if (DataSource is not null) result["dataSource"] = DataSource;
        result["message"] = Message;
        return result;
    }
}

/// <summary>Was eine Änderung an den Befunden bewirkt hat (Spezifikation 0.3 §6.3 <c>issues:{new[], resolved[], remaining}</c>).</summary>
/// <param name="New">Befunde, die durch die Änderung hinzukamen.</param>
/// <param name="Resolved">Befunde, die durch die Änderung verschwanden.</param>
/// <param name="Remaining">Zahl aller Befunde danach.</param>
public sealed record IssueDiff(IReadOnlyList<AutomationIssue> New, IReadOnlyList<AutomationIssue> Resolved, int Remaining)
{
    /// <summary>Als JSON <c>{new[], resolved[], remaining}</c>.</summary>
    public JsonObject ToJson() => new()
    {
        ["new"] = new JsonArray([.. New.Select(i => (JsonNode)i.ToJson())]),
        ["resolved"] = new JsonArray([.. Resolved.Select(i => (JsonNode)i.ToJson())]),
        ["remaining"] = Remaining,
    };
}

/// <summary>
/// Befunde eines Dokuments für KI-Assistenten: die Prüfregeln des Formats (<see cref="LabelValidator.Validate"/>, nach jeder
/// Änderung) bzw. die ganze Etikett-Prüfung (<see cref="LabelCheck"/>, für <c>label_check</c>), mit Etikett und Seite, und der
/// Vergleich vorher/nachher.
/// </summary>
public static class AutomationIssues
{
    /// <summary>Die Prüfregeln des Formats für alle Etiketten der Datei.</summary>
    public static IReadOnlyList<AutomationIssue> Validate(LabelDocument document)
    {
        ArgumentNullException.ThrowIfNull(document);
        var pages = PagesOf(document);
        return LabelValidator.Validate(document).Select(issue =>
        {
            int? label = issue.LabelId is null ? null : document.Labels.FindIndex(l => l?.Id == issue.LabelId) is var i and >= 0 ? i : null;
            string? page = issue.ItemId is not null && pages.TryGetValue((label ?? 0, issue.ItemId), out var p) ? p : null;
            return new AutomationIssue(SeverityText(issue.Severity), issue.Code, issue.Message, issue.ItemId, label, page, issue.DataSource);
        }).ToList();
    }

    /// <summary>
    /// Die Etikett-Prüfung (E9) des ersten Etiketts samt Prüfregeln des Formats, wie in der Oberfläche; die Behebungen
    /// fallen weg. Weitere Befunde (z. B. die Hinweise der Druckerprofile) hängt der Aufrufer an. Verknüpfte Textdateien
    /// werden nach <see cref="AutomationLinkedFiles.Guard"/> behandelt: ohne <paramref name="policy"/> bzw. ohne
    /// <c>ai.readData</c> nie gelesen (Platzhalter); eine abgelehnte Datei ist ein Befund mit Code <see cref="AutomationCodes.PathDenied"/>.
    /// </summary>
    public static IReadOnlyList<AutomationIssue> Check(LabelDocument document, LabelCheckOptions? options = null, CancellationToken ct = default,
        AutomationPolicy? policy = null)
    {
        ArgumentNullException.ThrowIfNull(document);
        // Die Prüfung löst Daten auf und liest Bilder: nur von vertrauenswürdigen Rechnern (Spezifikation 0.3 §6.8, SEC-044)
        using var scope = PathGuard.TrustedHostsOnly();
        var linked = AutomationLinkedFiles.Guard(document, policy?.Settings.AiReadData ?? false);
        var pages = PagesOf(document);
        var result = linked.Denied.Where(d => d.Label == 0)
            .Select(d => new AutomationIssue("error", AutomationCodes.PathDenied, d.Message, null, 0, null, d.Name)).ToList();
        result.AddRange(LabelCheck.Run(linked.Document, options, ct).Select(issue =>
        {
            string? page = issue.ItemId is not null && pages.TryGetValue((0, issue.ItemId), out var p) ? p : null;
            return new AutomationIssue(SeverityText(issue.Severity), issue.Code, issue.Message, issue.ItemId, 0, page, issue.DataSource);
        }));
        return result;
    }

    /// <summary>
    /// Vergleich zweier Befundlisten: gleich sind Befunde mit gleicher Schwere, gleichem Code, Objekt, Etikett und gleicher
    /// Datenquelle (die Meldung darf sich mit den Werten ändern). Mehrfache Befunde zählen einzeln.
    /// </summary>
    public static IssueDiff Diff(IReadOnlyList<AutomationIssue> before, IReadOnlyList<AutomationIssue> after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var open = Enumerable.Range(0, before.Count).GroupBy(i => Key(before[i])).ToDictionary(g => g.Key, g => new Queue<int>(g));
        var added = new List<AutomationIssue>();
        foreach (var issue in after)
        {
            if (open.TryGetValue(Key(issue), out var queue) && queue.Count > 0) queue.Dequeue();
            else added.Add(issue);
        }
        // Behoben in der Reihenfolge von vorher
        var resolved = open.Values.SelectMany(q => q).Order().Select(i => before[i]).ToList();
        return new IssueDiff(added, resolved, after.Count);
    }

    private static (string, string, string?, int?, string?) Key(AutomationIssue issue) =>
        (issue.Severity, issue.Code, issue.ItemId, issue.Label, issue.DataSource);

    private static string SeverityText(IssueSeverity severity) => severity == IssueSeverity.Error ? "error" : "warning";

    private static Dictionary<(int, string), string> PagesOf(LabelDocument document)
    {
        var result = new Dictionary<(int, string), string>();
        for (int i = 0; i < (document.Labels?.Count ?? 0); i++)
        {
            if (document.Labels![i] is not { } label) continue;
            foreach (var location in ItemTree.All(label))
                result.TryAdd((i, location.Item.Id ?? ""), location.Page.Id);
        }
        return result;
    }
}
