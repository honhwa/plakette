// SPDX-License-Identifier: MIT
using System.Collections.Concurrent;
using System.Globalization;

namespace Plakette.Core.Data;

/// <summary>Ergebnis einer Funktion: der Wert oder ein Fehler in der Sprache der Oberfläche.</summary>
/// <param name="Value">Der Wert; null bei einem Fehler.</param>
/// <param name="Error">Der Fehler; null = gelungen.</param>
public sealed record FunctionResult(string? Value, string? Error)
{
    /// <summary>Ein Wert.</summary>
    public static FunctionResult Ok(string value) => new(value, null);

    /// <summary>Ein Fehler.</summary>
    public static FunctionResult Fail(string error) => new(null, error);
}

/// <summary>Was eine Funktion bei der Auswertung bekommt: Eingänge einsetzen, Werte, Kultur, Datei- und Objektzugriff.</summary>
public interface IFunctionContext
{
    /// <summary>Setzt einen Eingang (Inhalt mit Platzhaltern und Sonderzeichen-Syntax) ein.</summary>
    FunctionResult Render(string? input);

    /// <summary>Die Werte aller Datenquellen dieses Etiketts (werden bei Bedarf berechnet).</summary>
    IReadOnlyDictionary<string, string> Values { get; }

    /// <summary>Kultur für Zahlen und Datumsangaben.</summary>
    CultureInfo Culture { get; }

    /// <summary>Zeitpunkt des Auftrags.</summary>
    DateTimeOffset JobTime { get; }

    /// <summary>Laufzeitschalter.</summary>
    DataEngineOptions Options { get; }

    /// <summary>Ordner des Etiketts (für relative Dateinamen); null = nicht gespeichert.</summary>
    string? LabelDirectory { get; }

    /// <summary>Liest eine Datei (Tests setzen eine eigene Quelle).</summary>
    byte[] ReadFile(string path);

    /// <summary>Der aufgelöste Inhalt eines Objekts des Etiketts („Mit Objekt verknüpfen“).</summary>
    FunctionResult ObjectContent(string objectId);

    /// <summary>Abbruch (Zeitlimit einer Formel).</summary>
    CancellationToken CancellationToken { get; }
}

/// <summary>Wertet eine Funktionsart aus.</summary>
public interface IFunctionEvaluator
{
    /// <summary>Die Art (Klasse) der Funktion.</summary>
    Type FunctionType { get; }

    /// <summary>Wertet die Funktion für ein Etikett aus.</summary>
    FunctionResult Evaluate(DataFunction function, IFunctionContext context);
}

/// <summary>Eine Funktionsart mit Auswertung als Delegat.</summary>
public sealed class FunctionEvaluator<T>(Func<T, IFunctionContext, FunctionResult> evaluate) : IFunctionEvaluator where T : DataFunction
{
    /// <inheritdoc/>
    public Type FunctionType => typeof(T);

    /// <inheritdoc/>
    public FunctionResult Evaluate(DataFunction function, IFunctionContext context) => evaluate((T)function, context);
}

/// <summary>
/// Die Auswertungen der Funktionsarten – je Art genau eine. Eingebaut sind Verketten, Teilstring, Linear, Datumsversatz,
/// GS1, HIBC, ANSI MH10.8.2, Transfer Data Syntax, NFC, Formel, Mit Datei verknüpfen, Mit Objekt verknüpfen sowie
/// MaxiCode und Intelligent Mail (Inhalt von B6, <c>StructuredContent</c>). Module melden weitere Arten (EPC, B10) mit
/// <see cref="Register"/> an; eine Art ohne Auswertung ist „noch nicht ausgewertet“ (Fehler, sobald ein Inhalt sie verwendet).
/// </summary>
/// <remarks>
/// Der Barcode-Editor (B6) zeigt die Vorschau strukturierter Inhalte über dieselbe Auswertung
/// (<see cref="FunctionAdapters.Evaluate"/>); GS1-Ausgaben bauen die Bausteine von B6 (<c>Gs1</c>). Eingänge kommen
/// immer über <see cref="IFunctionContext.Render"/> (Platzhalter, Sonderzeichen, Fehler der Quellen).
/// </remarks>
public static class FunctionEvaluators
{
    private static readonly ConcurrentDictionary<Type, IFunctionEvaluator> s_evaluators = new();

    static FunctionEvaluators()
    {
        foreach (var evaluator in BuiltIn()) s_evaluators[evaluator.FunctionType] = evaluator;
    }

    private static IEnumerable<IFunctionEvaluator> BuiltIn() =>
    [
        new FunctionEvaluator<ConcatenateFunction>(BasicFunctions.Concatenate),
        new FunctionEvaluator<SubstringFunction>(BasicFunctions.Substring),
        new FunctionEvaluator<LinearFunction>(BasicFunctions.Linear),
        new FunctionEvaluator<DateOffsetFunction>(BasicFunctions.DateOffset),
        new FunctionEvaluator<FormulaFunction>(BasicFunctions.Formula),
        new FunctionEvaluator<FileLinkFunction>(BasicFunctions.FileLink),
        new FunctionEvaluator<ObjectLinkFunction>(BasicFunctions.ObjectLink),
        new FunctionEvaluator<Gs1Function>(Gs1Data.Evaluate),
        new FunctionEvaluator<HibcFunction>(HibcData.Evaluate),
        new FunctionEvaluator<Mh10Function>(StructuredData.Mh10),
        new FunctionEvaluator<TransferSyntaxFunction>(StructuredData.TransferSyntax),
        new FunctionEvaluator<NfcFunction>(NdefData.Evaluate),
        // EPC-Kodierung (RFID, B10)
        new FunctionEvaluator<EpcFunction>(Printing.Jobs.EpcEncoder.Evaluate),
        // MaxiCode und Intelligent Mail baut der Barcode-Baustein (B6, StructuredContent)
        new FunctionEvaluator<MaxiCodeFunction>((f, c) => FunctionAdapters.Build(c, r => Barcodes.Symbologies.StructuredContent.MaxiCode(f, r))),
        new FunctionEvaluator<IntelligentMailFunction>((f, c) => FunctionAdapters.Build(c, r => Barcodes.Symbologies.StructuredContent.IntelligentMail(f, r))),
    ];

    /// <summary>Meldet eine Auswertung an (gleiche Art ersetzt die vorhandene).</summary>
    public static void Register(IFunctionEvaluator evaluator)
    {
        ArgumentNullException.ThrowIfNull(evaluator);
        s_evaluators[evaluator.FunctionType] = evaluator;
    }

    /// <summary>Die Auswertung einer Funktionsart; null = keine.</summary>
    public static IFunctionEvaluator? For(Type functionType) => s_evaluators.GetValueOrDefault(functionType);

    /// <summary>Hat die Funktionsart eine Auswertung?</summary>
    public static bool IsSupported(DataFunction function) => function is not null && s_evaluators.ContainsKey(function.GetType());
}
