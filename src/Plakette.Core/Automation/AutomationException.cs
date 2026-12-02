// SPDX-License-Identifier: MIT
using System.Text.Json.Nodes;

namespace Plakette.Core.Automation;

/// <summary>
/// Ein fachlicher Fehler eines KI-Aufrufs mit festem Code (<see cref="AutomationCodes"/>) und übersetzter Meldung. Der
/// MCP-Server gibt ihn als Ergebnis mit <c>isError: true</c> und <c>{code, message}</c> zurück. Die Meldung enthält nie
/// Passwörter, Token oder Inhalte von Geheimnissen.
/// </summary>
public sealed class AutomationException : Exception
{
    /// <summary>Mit Code und Meldung (in der Sprache der Oberfläche).</summary>
    public AutomationException(string code, string message) : base(message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
    }

    /// <summary>Mit Code, Meldung und Ursache.</summary>
    public AutomationException(string code, string message, Exception inner) : base(message, inner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        Code = code;
    }

    /// <summary>Fester Code aus <see cref="AutomationCodes"/>.</summary>
    public string Code { get; }

    /// <summary>Weitere Angaben für die KI (z. B. Nummer der Operation, JSON-Pfad, Schema-Ausschnitt); null = keine.</summary>
    public JsonObject? Details { get; init; }

    /// <summary>Code, Meldung und Angaben als JSON-Objekt <c>{code, message, …}</c>.</summary>
    public JsonObject ToJson()
    {
        var result = new JsonObject { ["code"] = Code, ["message"] = Message };
        if (Details is not null)
            foreach (var (key, value) in Details) result[key] = value?.DeepClone();
        return result;
    }
}
