// SPDX-License-Identifier: MIT
namespace Plakette.Core.Data;

/// <summary>Die Uhr für Datum/Uhrzeit-Variablen – eingespeist, damit Tests feste Zeiten verwenden können.</summary>
public interface IClock
{
    /// <summary>Jetzt, in Ortszeit mit Verschiebung gegenüber UTC.</summary>
    DateTimeOffset Now { get; }
}

/// <summary>Die Systemuhr.</summary>
public sealed class SystemClock : IClock
{
    /// <summary>Die eine Systemuhr.</summary>
    public static SystemClock Instance { get; } = new();

    /// <inheritdoc/>
    public DateTimeOffset Now => DateTimeOffset.Now;
}

/// <summary>Eine stehende Uhr (Tests, Vorschau, Screenshots).</summary>
public sealed class FixedClock(DateTimeOffset now) : IClock
{
    /// <inheritdoc/>
    public DateTimeOffset Now { get; } = now;
}
