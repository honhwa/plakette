// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Security;

/// <summary>SEC-032: gemerkte Werte (.dvv) und globale Variablen werden unter Sperre und atomar geschrieben.</summary>
public sealed class AtomicStateTests
{
    [Fact]
    public void Parallele_Laeufe_verlieren_keine_gemerkten_Werte()
    {
        using var temp = new TempFolder();
        var label = temp.File("etikett.plakette");
        File.WriteAllText(label, "{}");
        Parallel.For(0, 12, new ParallelOptions { MaxDegreeOfParallelism = 6 }, i =>
            Assert.NotNull(DynamicValues.Write(label, new Dictionary<string, RememberedValue> { ["v" + i] = new("Wert " + i) })));

        var values = DynamicValues.Read(label);
        Assert.Equal(12, values.Count);
        Assert.Equal("Wert 7", values["v7"].Value);
        // Keine Temp-Dateien bleiben liegen; unter Windows auch keine Sperrdatei
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
        if (OperatingSystem.IsWindows()) Assert.Empty(Directory.GetFiles(temp.Path, "*.lock"));
    }

    [Fact]
    public void Globale_Variablen_parallel_und_atomar()
    {
        using var temp = new TempFolder();
        var path = temp.File("globals.json");
        new GlobalVariableStore(path).Save([new GlobalVariable { Name = "Serie", Kind = GlobalVariableKind.Counter, Value = "0" }]);
        var seen = new System.Collections.Concurrent.ConcurrentBag<string>();
        Parallel.For(0, 24, new ParallelOptions { MaxDegreeOfParallelism = 8 }, _ =>
        {
            // Jeder „Prozess“ mit eigener Instanz: reservieren unter Sperre
            new GlobalVariableStore(path).Update(list =>
            {
                var serie = list.Single(v => v.Name == "Serie");
                serie.Value = (int.Parse(serie.Value, System.Globalization.CultureInfo.InvariantCulture) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                seen.Add(serie.Value);
                return (true, 0);
            });
        });
        Assert.Equal(24, seen.Distinct().Count());
        Assert.Equal("24", new GlobalVariableStore(path).Load().Single().Value);

        // Scheitert eine Änderung, bleibt der alte Stand vollständig stehen (nie eine leere Datei)
        var before = File.ReadAllText(path);
        Assert.Throws<InvalidOperationException>(() => new GlobalVariableStore(path).Update<int>(_ => throw new InvalidOperationException()));
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.tmp"));
    }
}
