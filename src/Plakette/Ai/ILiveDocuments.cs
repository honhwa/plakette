// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.Ai;

/// <summary>Das aktive Etikett der verbundenen App als Kopie (für lesende Werkzeuge mit <c>document: "live"</c>).</summary>
/// <param name="Document">Kopie des Etiketts (nie das Objekt der App).</param>
/// <param name="Revision">Revision des Etiketts in der App.</param>
/// <param name="Instance">Kennung der Instanz (Prozess) der App.</param>
internal sealed record LiveSnapshot(LabelDocument Document, int Revision, string Instance);

/// <summary>
/// Erweiterungspunkt für <c>document: "live"</c> bzw. <c>"live:&lt;instanz&gt;"</c> (Spezifikation 0.3 §6.2): das aktive
/// Etikett der laufenden App. C9 kennt nur die Spezifikation; die Verbindung zur App baut C10 (<c>LiveDocuments</c>). Ohne
/// Verbindung antwortet jeder Zugriff mit <see cref="AutomationCodes.LiveNotConnected"/>.
/// </summary>
internal interface ILiveDocuments
{
    /// <summary>Die erreichbaren Instanzen der App für <c>plakette_status</c> (leer = keine).</summary>
    JsonArray Instances();

    /// <summary>Eine Kopie des aktiven Etiketts der App <paramref name="reference"/> (<c>live</c> bzw. <c>live:&lt;instanz&gt;</c>).</summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.LiveNotConnected"/> u. a.</exception>
    Task<LiveSnapshot> SnapshotAsync(string reference, AutomationPolicy policy, CancellationToken cancellationToken);

    /// <summary>
    /// Wendet Operationen (§6.3) auf das aktive Etikett der App an – in der App als ein Rückgängig-Schritt. Der Server hat
    /// vorher <see cref="AutomationAction.Live"/> und <see cref="AutomationAction.Edit"/> mit <paramref name="policy"/> geprüft
    /// (Betriebsart, <c>ai.*</c>); die Umsetzung prüft zusätzlich, was nur die App weiß (Schutz, Funktionsschalter).
    /// </summary>
    /// <exception cref="AutomationException"><see cref="AutomationCodes.LiveNotConnected"/>, <see cref="AutomationCodes.LiveBusy"/> u. a.</exception>
    Task<OperationResult> ApplyAsync(string reference, JsonNode operations, AutomationPolicy policy, int? expectedRevision, string? description, bool dryRun,
        CancellationToken cancellationToken);
}

/// <summary>Ohne Live-Verbindung (C9 allein): jeder Zugriff gibt <see cref="AutomationCodes.LiveNotConnected"/>.</summary>
internal sealed class NoLiveDocuments : ILiveDocuments
{
    /// <summary>Die eine Instanz.</summary>
    public static NoLiveDocuments Instance { get; } = new();

    /// <summary>Ist <paramref name="document"/> ein Verweis auf das Etikett der App (<c>live</c>, <c>live:&lt;instanz&gt;</c>)?</summary>
    public static bool IsLive(string? document) =>
        document is not null && (document.Trim().Equals("live", StringComparison.OrdinalIgnoreCase)
            || document.Trim().StartsWith("live:", StringComparison.OrdinalIgnoreCase));

    /// <inheritdoc/>
    public JsonArray Instances() => [];

    /// <inheritdoc/>
    public Task<LiveSnapshot> SnapshotAsync(string reference, AutomationPolicy policy, CancellationToken cancellationToken) => throw NotConnected();

    /// <inheritdoc/>
    public Task<OperationResult> ApplyAsync(string reference, JsonNode operations, AutomationPolicy policy, int? expectedRevision, string? description,
        bool dryRun, CancellationToken cancellationToken) => throw NotConnected();

    private static AutomationException NotConnected() => new(AutomationCodes.LiveNotConnected, AiStrings.Ai_Live_NotConnected);
}
