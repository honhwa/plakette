// SPDX-License-Identifier: MIT
using System.Reflection;
using Plakette.Cli;

namespace Plakette.Tests.Cli;

/// <summary>
/// Strg+C in der Befehlszeile (Abweichungen: Abbruch = Exitcode 3): das erste bricht den Befehl ab, jedes weitere
/// beendet mit 3. Beendet wird über einen Ersatz statt <see cref="Environment.Exit"/>; der Ablauf mit einem laufenden
/// Befehl steht in <see cref="LabelCommandTests"/>.
/// </summary>
public sealed class CancelKeyHandlerTests
{
    /// <summary>Ein Strg+C, wie die Konsole es meldet (der Konstruktor ist nicht öffentlich).</summary>
    internal static ConsoleCancelEventArgs ControlC() =>
        (ConsoleCancelEventArgs)Activator.CreateInstance(typeof(ConsoleCancelEventArgs), BindingFlags.Instance | BindingFlags.NonPublic, null, [ConsoleSpecialKey.ControlC], null)!;

    [Fact]
    public void Erstes_Strg_C_bricht_ab_ohne_zu_beenden()
    {
        using var cts = new CancellationTokenSource();
        using var error = new StringWriter();
        var exits = new List<int>();
        var handler = new CancelKeyHandler(cts, () => error, exits.Add);
        var args = ControlC();

        handler.OnCancelKeyPress(null, args);

        Assert.True(args.Cancel);
        Assert.True(cts.IsCancellationRequested);
        Assert.Empty(exits);
        Assert.Equal("", error.ToString());
        Assert.Equal(1, handler.Presses);
    }

    [Fact]
    public void Zweites_Strg_C_beendet_mit_3()
    {
        using var cts = new CancellationTokenSource();
        using var error = new StringWriter();
        var exits = new List<int>();
        var handler = new CancelKeyHandler(cts, () => error, exits.Add);

        handler.OnCancelKeyPress(null, ControlC());
        var second = ControlC();
        handler.OnCancelKeyPress(null, second);
        handler.Press();

        Assert.True(second.Cancel);
        Assert.Equal([CommandLine.ExitError, CommandLine.ExitError], exits);
        Assert.Equal(["Abgebrochen.", "Abgebrochen."], error.ToString().Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void Ohne_stderr_wird_trotzdem_beendet()
    {
        using var cts = new CancellationTokenSource();
        var closed = new StringWriter();
        closed.Dispose();
        var exits = new List<int>();
        var handler = new CancelKeyHandler(cts, () => closed, exits.Add);

        handler.Press();
        handler.Press();

        Assert.Equal([CommandLine.ExitError], exits);
    }

    [Fact]
    public async Task Gleichzeitige_Strg_C_brechen_genau_einmal_ab()
    {
        using var cts = new CancellationTokenSource();
        using var error = new StringWriter();
        int exits = 0, cancels = 0;
        using var registration = cts.Token.Register(() => Interlocked.Increment(ref cancels));
        var shared = TextWriter.Synchronized(error);
        var handler = new CancelKeyHandler(cts, () => shared, _ => Interlocked.Increment(ref exits));

        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(handler.Press)));

        Assert.Equal(1, cancels);
        Assert.Equal(7, exits);
        Assert.Equal(8, handler.Presses);
    }
}
