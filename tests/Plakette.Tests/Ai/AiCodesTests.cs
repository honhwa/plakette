// SPDX-License-Identifier: MIT
using System.Reflection;
using Plakette.Ai;
using Plakette.Core.Automation;
using Plakette.Core.Resources;

namespace Plakette.Tests.Ai;

/// <summary>
/// C9 Abnahme 12: Jede Konstante aus <see cref="AutomationCodes"/> mit Gegenstück in <c>CliCodes</c> ist gleich; die Codes
/// von C9 haben in der Befehlszeile keine andere Bedeutung. Dazu die Zuordnung der Fehler zu festen Codes.
/// </summary>
public sealed class AiCodesTests
{
    private static Dictionary<string, string> Cli() => typeof(global::Plakette.Cli.Batch.CliCodes)
        .GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static)
        .Where(f => f.IsLiteral && f.FieldType == typeof(string))
        .ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!, StringComparer.Ordinal);

    [Fact]
    public void Gleichnamige_Konstanten_haben_denselben_Code()
    {
        var cli = Cli();
        var pairs = AutomationCodes.All.Where(c => cli.ContainsKey(c.Key)).ToList();
        Assert.True(pairs.Count >= 6);
        foreach (var (name, code) in pairs) Assert.Equal(cli[name], code);
        // Gleicher Code nur mit gleichem Namen (gleiche Bedeutung)
        foreach (var (name, code) in AutomationCodes.All)
            if (cli.FirstOrDefault(c => c.Value == code) is { Key: { } cliName }) Assert.Equal(cliName, name);
    }

    [Fact]
    public void Codes_von_C9_sind_hinten_angehaengt_und_eindeutig()
    {
        Assert.Equal("ai.argument", AutomationCodes.Argument);
        Assert.Equal("ai.failed", AutomationCodes.Failed);
        var names = AutomationCodes.All.Keys.ToList();
        Assert.Equal([nameof(AutomationCodes.Argument), nameof(AutomationCodes.Failed)], names[^2..]);
        Assert.Equal(AutomationCodes.All.Count, AutomationCodes.All.Values.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(AutomationCodes.Argument, Cli().Values);
        Assert.DoesNotContain(AutomationCodes.Failed, Cli().Values);
    }

    [Fact]
    public void Fehler_bekommen_feste_Codes_ohne_rohe_Interna()
    {
        Assert.Equal(AutomationCodes.Io, PlaketteTools.Fault(new IOException("x"))!.Code);
        Assert.Equal(AutomationCodes.FileInvalid, PlaketteTools.Fault(new Core.Format.LabelFileException("kaputt"))!.Code);
        Assert.Equal(AutomationCodes.ImportFailed, PlaketteTools.Fault(new Core.Extensibility.LabelImportException("x"))!.Code);
        Assert.Equal(AutomationCodes.DataError, PlaketteTools.Fault(new Core.Data.Databases.DatabaseException(Core.Data.Databases.DatabaseErrorKind.Invalid, "x"))!.Code);
        Assert.Null(PlaketteTools.Fault(new OperationCanceledException()));
        var unexpected = PlaketteTools.Fault(new InvalidOperationException("interner Zustand C:\\geheim"))!;
        Assert.Equal(AutomationCodes.Failed, unexpected.Code);
        Assert.DoesNotContain("geheim", unexpected.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(InvalidOperationException), unexpected.Message, StringComparison.Ordinal);
        Assert.Equal(AiStrings.Ai_Client_Unknown, PlaketteTools.ClientName(null));
        Assert.Equal(AiStrings.Ai_Client_Unknown, PlaketteTools.ClientName(new ModelContextProtocol.Protocol.Implementation { Name = " ", Version = "1" }));
        Assert.Equal("claude-code 2.1", PlaketteTools.ClientName(new ModelContextProtocol.Protocol.Implementation { Name = "claude-code", Version = "2.1" }));
    }
}
