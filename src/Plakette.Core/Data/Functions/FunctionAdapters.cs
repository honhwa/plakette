// SPDX-License-Identifier: MIT
using System.Globalization;

namespace Plakette.Core.Data;

/// <summary>
/// Verbindung zwischen der Funktionsauswertung (B8, <see cref="FunctionEvaluators"/>) und den Bausteinen, die Inhalte mit
/// einer einfachen Ersetzung der Eingänge aufbauen (Barcodes B6: Vorschau im Designer, MaxiCode, Intelligent Mail).
/// Eine Funktion hat genau eine Auswertung; diese Klasse übersetzt nur zwischen den beiden Aufrufarten.
/// </summary>
internal static class FunctionAdapters
{
    /// <summary>
    /// Wertet <paramref name="function"/> mit der angemeldeten Auswertung aus; die Eingänge setzt <paramref name="resolve"/>
    /// ein (z. B. unverändert für die Vorschau im Designer).
    /// </summary>
    /// <exception cref="FormatException">Die Funktion meldet einen Fehler (übersetzte Meldung) oder hat keine Auswertung.</exception>
    public static string Evaluate(DataFunction function, Func<string, string> resolve)
    {
        ArgumentNullException.ThrowIfNull(function);
        ArgumentNullException.ThrowIfNull(resolve);
        var evaluator = FunctionEvaluators.For(function.GetType())
            ?? throw new FormatException(string.Format(CultureInfo.CurrentCulture, Resources.Strings.Data_SourceNotYetSupported, function.Name, Resources.Strings.Data_Kind_Function));
        var result = evaluator.Evaluate(function, new ResolveContext(resolve));
        return result.Error is { } error ? throw new FormatException(error) : result.Value ?? "";
    }

    /// <summary>
    /// Baut einen Inhalt mit einer Funktion, die Eingänge über eine Ersetzung liest und Fehler als
    /// <see cref="FormatException"/> meldet; Fehler der Eingänge (Platzhalter) gehen unverändert durch.
    /// </summary>
    public static FunctionResult Build(IFunctionContext context, Func<Func<string, string>, string> build)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(build);
        try
        {
            return FunctionResult.Ok(build(input =>
            {
                var value = context.Render(input);
                return value.Error is { } error ? throw new InputException(error) : value.Value ?? "";
            }));
        }
        catch (InputException ex)
        {
            return FunctionResult.Fail(ex.Message);
        }
        catch (FormatException ex)
        {
            return FunctionResult.Fail(ex.Message);
        }
    }

    /// <summary>Fehler beim Einsetzen eines Eingangs (wird zu <see cref="FunctionResult.Fail"/>).</summary>
    private sealed class InputException(string message) : Exception(message);

    /// <summary>Umgebung ohne Etikett: Eingänge über eine Ersetzung, keine Werte, keine Dateien (fehlen), Objekte leer.</summary>
    private sealed class ResolveContext(Func<string, string> resolve) : IFunctionContext
    {
        public FunctionResult Render(string? input) => FunctionResult.Ok(resolve(input ?? ""));

        public IReadOnlyDictionary<string, string> Values { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public CultureInfo Culture => CultureInfo.CurrentCulture;

        public DateTimeOffset JobTime { get; } = DateTimeOffset.Now;

        public DataEngineOptions Options => DataEngineOptions.Default;

        public string? LabelDirectory => null;

        public byte[] ReadFile(string path) => throw new FileNotFoundException(null, path);

        public FunctionResult ObjectContent(string objectId) => FunctionResult.Ok("");

        public CancellationToken CancellationToken => CancellationToken.None;
    }
}
