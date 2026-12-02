// SPDX-License-Identifier: MIT
namespace Plakette.Core.Platform;

/// <summary>
/// Optional an einer <see cref="IPlatform"/>: Auskunft über Laufwerke für den Pfad-Wächter (<see cref="Security.PathGuard"/>),
/// z. B. ob ein Laufwerksbuchstabe per subst auf eine Netzfreigabe zeigt.
/// </summary>
public interface IPathResolver
{
    /// <summary>Das Ziel des Laufwerks (unter Windows QueryDosDevice, z. B. „\??\UNC\server\freigabe“); null = unbekannt.</summary>
    string? DriveTarget(char letter);
}
