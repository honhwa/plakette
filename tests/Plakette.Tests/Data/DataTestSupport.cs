// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;

namespace Plakette.Tests.Data;

/// <summary>Gemeinsames der Tests der Daten-Engine (B8): feste Uhr, Dokumente, Engine, Kultur.</summary>
internal static class DataTestSupport
{
    /// <summary>Samstag, 28.11.2026, 14:30:15 in Mitteleuropa (Winterzeit).</summary>
    public static readonly DateTimeOffset Now = new(2026, 11, 28, 14, 30, 15, TimeSpan.FromHours(1));

    public static readonly IReadOnlyDictionary<string, string> NoInput = new Dictionary<string, string>();
    public static readonly IReadOnlyDictionary<string, long> NoStarts = new Dictionary<string, long>();

    /// <summary>Ein Etikett mit diesen Variablen und einem Text, der alle verwendet.</summary>
    public static LabelDocument Doc(params Variable[] variables)
    {
        var doc = new LabelDocument { Variables = [.. variables] };
        doc.Items.Add(new TextItem { Id = "t0000001", Name = "Text", Content = string.Concat(variables.Select(v => "{" + v.Name + "}")) });
        return doc;
    }

    /// <summary>Ein Etikett mit Variablen, Funktionen und einem Text mit <paramref name="content"/>.</summary>
    public static LabelDocument Doc(string content, IEnumerable<Variable> variables, params DataFunction[] functions)
    {
        var doc = new LabelDocument { Variables = [.. variables] };
        doc.PrimaryLabel.Functions = [.. functions];
        doc.Items.Add(new TextItem { Id = "t0000001", Name = "Text", Content = content });
        return doc;
    }

    public static LabelDataEngine Engine(LabelDocument doc, IReadOnlyDictionary<string, string>? input = null,
        IReadOnlyDictionary<string, long>? starts = null, DateTimeOffset? now = null, DataContext? context = null) =>
        new(doc, input ?? NoInput, starts ?? NoStarts, new FixedClock(now ?? Now), context);

    public static string Value(LabelDataEngine engine, string name, int index = 0) =>
        engine.Resolve(index).Values.TryGetValue(name, out var value) ? value : throw new KeyNotFoundException(name + ": " + engine.Preview(name, index, out var error) + " " + error);

    public static string[] Values(LabelDataEngine engine, string name, int count) => Enumerable.Range(0, count).Select(i => Value(engine, name, i)).ToArray();

    public static string[] Messages(IEnumerable<DataError> errors) => errors.Select(e => e.Message).ToArray();

    public static void WithCulture(string name, Action action)
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    public static void WithUICulture(string name, Action action)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);
        try
        {
            action();
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
