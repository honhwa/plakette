// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Core.Automation;

/// <summary>
/// Der Bestätiger für Drucke über einen KI-Assistenten (Spezifikation 0.3 §7 C11 Nr. 3, SEC-042): Er lehnt <b>jede</b> Rückfrage
/// des gemeinsamen Druckwegs ab (<see cref="PrintRisk.CustomCode"/>, <see cref="PrintRisk.PermanentRfidLock"/>,
/// <see cref="PrintRisk.PermanentStore"/>). Es gibt keine Rückfrage an den Menschen über das Protokoll (keine Elicitation),
/// weil ein Hook des Clients sie automatisch beantworten könnte. Dazu die Mengengrenze, die vor der Rückfrage und vor dem
/// Senden gilt.
/// </summary>
/// <remarks>
/// Die Bestätigung jedes Drucks durch den Menschen (<c>_meta["anthropic/requiresUserInteraction"]</c>) leistet der Client;
/// die Grenze im Server sind <c>ai.allowPrint</c>, <c>ai.maxQuantity</c> und dieser Bestätiger.
/// </remarks>
public sealed class AiPrintConfirmation : IPrintConfirmation
{
    private readonly List<PrintConfirmationRequest> _refused = [];
    private readonly Lock _lock = new();

    /// <summary>Die abgelehnten Rückfragen dieses Drucks (in der Reihenfolge der Fragen).</summary>
    public IReadOnlyList<PrintConfirmationRequest> Refused
    {
        get
        {
            lock (_lock) return [.. _refused];
        }
    }

    /// <inheritdoc/>
    /// <remarks>Lehnt immer ab und merkt sich die Rückfrage.</remarks>
    public Task<bool> ConfirmAsync(PrintConfirmationRequest request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (_lock) _refused.Add(request);
        return Task.FromResult(false);
    }

    /// <summary>
    /// Die Ablehnung mit <see cref="AutomationCodes.PrintRisk"/>, wenn der Auftrag eine Rückfrage bräuchte (eigene Befehle,
    /// dauerhafte RFID-Sperren, dauerhaftes Speichern im Drucker); null = keine Rückfrage nötig.
    /// </summary>
    public static AutomationException? RiskDenial(LabelDocument document, JobSettings? settings)
    {
        ArgumentNullException.ThrowIfNull(document);
        var risks = PrintGate.Risks(document, settings);
        return risks.Count == 0 ? null : RiskDenial(risks);
    }

    /// <summary>Die Ablehnung mit <see cref="AutomationCodes.PrintRisk"/> für die genannten Rückfragen.</summary>
    public static AutomationException RiskDenial(IReadOnlyList<PrintConfirmationRequest> risks)
    {
        ArgumentNullException.ThrowIfNull(risks);
        var titles = string.Join(", ", risks.Select(r => r.Title).Distinct(StringComparer.Ordinal));
        return new AutomationException(AutomationCodes.PrintRisk, string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Print_Risk, titles))
        {
            Details = new() { ["risks"] = new System.Text.Json.Nodes.JsonArray([.. risks.Select(r => (System.Text.Json.Nodes.JsonNode)RiskKey(r.Risk))]) },
        };
    }

    /// <summary>Der feste Name einer Rückfrage für die KI (<c>customCode</c>, <c>permanentRfidLock</c>, <c>permanentStore</c>).</summary>
    public static string RiskKey(PrintRisk risk) => System.Text.Json.JsonNamingPolicy.CamelCase.ConvertName(risk.ToString());

    /// <summary>
    /// Die Mengengrenze eines Drucks über die KI (§7 C11 Nr. 3): <paramref name="labels"/> (Menge × Kopien, bei Datensätzen
    /// mal ihrer Zahl) muss höchstens <c>ai.maxQuantity</c> sein und – wenn <see cref="PlaketteSettings.ConfirmPrintAbove"/>
    /// größer 0 ist – höchstens <c>ConfirmPrintAbove</c>: Die Oberfläche fragt darüber nach, die KI kann nicht antworten, also
    /// gilt Überschreiten als Ablehnung. null = erlaubt, sonst <see cref="AutomationCodes.PrintQuantity"/>.
    /// </summary>
    public static AutomationException? QuantityDenial(long labels, PlaketteSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        int max = Math.Max(1, settings.AiMaxQuantity);
        if (labels > max)
            return new AutomationException(AutomationCodes.PrintQuantity, string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Print_Quantity, labels, max))
            {
                Details = new() { ["labels"] = labels, ["maxQuantity"] = max },
            };
        if (settings.ConfirmPrintAbove > 0 && labels > settings.ConfirmPrintAbove)
            return new AutomationException(AutomationCodes.PrintQuantity, string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Print_QuantityConfirm, labels,
                settings.ConfirmPrintAbove, OptionsStrings.Options_Field_ConfirmPrintAbove))
            {
                Details = new() { ["labels"] = labels, ["confirmPrintAbove"] = settings.ConfirmPrintAbove },
            };
        return null;
    }
}

/// <summary>
/// Die Kennzeichnung „über KI“ im Druckprotokoll (Spezifikation 0.3 §7 C11 Nr. 5, <see cref="Production.ProductionEvent.Agent"/>):
/// nur ein Hinweis, keine Sperre. Texte aus <see cref="AiStrings"/> in der Sprache beim Druck.
/// </summary>
public static class AiPrintAgent
{
    /// <summary>Größte Länge des Namens eines Clients in der Kennzeichnung (der Name kommt vom Client).</summary>
    public const int MaxClientChars = 120;

    /// <summary>Umgebungsvariable, die Claude Code in seinen Befehlen setzt (<c>CLAUDECODE=1</c>).</summary>
    public const string ClaudeCodeVariable = "CLAUDECODE";

    /// <summary>
    /// Ein Druck über MCP: „&lt;Name Version&gt; über MCP“; ohne Angabe des Clients (<paramref name="client"/> leer bzw.
    /// null, unter 2026-07-28 nur ein SHOULD) „MCP-Client über MCP“. Steuerzeichen fallen weg, der Name wird gekürzt.
    /// </summary>
    public static string Mcp(string? client)
    {
        var name = Clean(client);
        return name.Length == 0 ? AiStrings.Ai_Print_AgentUnknown : string.Format(CultureInfo.CurrentCulture, AiStrings.Ai_Print_Agent, name);
    }

    /// <summary>
    /// Ein Druck über die Befehlszeile: „Claude Code über Befehlszeile“, wenn die Umgebung <c>CLAUDECODE=1</c> setzt; sonst null.
    /// </summary>
    public static string? CommandLine(Func<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        return environment(ClaudeCodeVariable)?.Trim() == "1" ? AiStrings.Ai_Print_AgentCommandLine : null;
    }

    /// <summary>Der Name ohne Steuer- und Formatzeichen, Leerraum zusammengefasst, höchstens <see cref="MaxClientChars"/> Zeichen.</summary>
    internal static string Clean(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var builder = new StringBuilder(Math.Min(text.Length, MaxClientChars + 1));
        bool space = false;
        foreach (var rune in text.EnumerateRunes())
        {
            var category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsWhiteSpace(rune) || category is UnicodeCategory.Control or UnicodeCategory.Format or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator)
            {
                space = builder.Length > 0;
                continue;
            }
            if (category is UnicodeCategory.Surrogate or UnicodeCategory.PrivateUse or UnicodeCategory.OtherNotAssigned) continue;
            if (space) builder.Append(' ');
            space = false;
            if (builder.Length + rune.Utf16SequenceLength > MaxClientChars) break;
            builder.Append(rune.ToString());
        }
        return builder.ToString().Trim();
    }
}
