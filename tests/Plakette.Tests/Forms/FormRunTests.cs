// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Tests.TestSupport;
using static Plakette.Tests.Forms.FormTest;

namespace Plakette.Tests.Forms;

/// <summary>Das Ausführungsmodell der Aktionen (Kapitel 14 FO-211 … FO-223, FO-288 … FO-300, FO-317, FO-324 … FO-326).</summary>
public sealed class FormRunTests
{
    private static FormAction Set(string variable, string value) => A(FormActionTypes.SetVariable, ("variable", variable), ("value", value));

    [Fact]
    public async Task Aktionen_laufen_der_Reihe_nach_inaktive_und_Bedingung_falsch_werden_uebersprungen()
    {
        var (session, host, _) = Session();
        session.Tracing = true;
        var disabled = Set("Ergebnis", "inaktiv");
        disabled.Enabled = false;
        var skipped = Set("Ergebnis", "nie");
        skipped.Condition = "Menge=\"2\"";
        var runs = Set("Ergebnis", "{Ergebnis}b");
        runs.Condition = "Menge=\"1\"";
        await session.Run(Set("Ergebnis", "a"), disabled, skipped, runs);

        Assert.Equal("ab", session.Values.Get("Ergebnis"));
        Assert.Contains(session.Trace, t => t.Kind == FormTraceKind.Skipped && t.ActionId == disabled.Id);
        Assert.Contains(session.Trace, t => t.Kind == FormTraceKind.Skipped && t.ActionId == skipped.Id);
        Assert.Equal([true, false], host.BusyCalls);
        Assert.Equal(1, host.ValueRefreshes);
    }

    [Fact]
    public async Task Fehler_bricht_ab_und_meldet_Name_und_Kennung()
    {
        var (session, host, _) = Session();
        var failing = A(FormActionTypes.ReadFile, ("file", Path.Combine(Path.GetTempPath(), "gibt-es-nicht-" + Guid.NewGuid() + ".txt")), ("variable", "Ergebnis"));
        failing.Name = "Lesen";
        await session.Run(failing, Set("Ergebnis", "danach"));

        var message = Assert.Single(host.Messages);
        Assert.Equal(FormStrings.Form_Run_ErrorTitle, message.Title);
        Assert.Contains("Lesen (" + failing.Id + ")", message.Text, StringComparison.Ordinal);
        Assert.Equal("", session.Values.Get("Ergebnis"));
        Assert.NotEqual("", session.LastError);
        Assert.Equal(1, session.LastErrorNumber);
    }

    [Fact]
    public async Task Fehler_ignorieren_protokolliert_eine_Warnung_und_setzt_die_Fehlervariable()
    {
        var (session, host, _) = Session();
        var failing = A(FormActionTypes.DeleteFile, ("file", Path.Combine(Path.GetTempPath(), "fehlt-" + Guid.NewGuid() + ".txt")));
        failing.IgnoreErrors = true;
        failing.ErrorVariable = "Fehler";
        await session.Run(failing, Set("Ergebnis", "weiter"));

        NoMessages(host);
        Assert.Equal("weiter", session.Values.Get("Ergebnis"));
        Assert.NotEqual("", session.Values.Get("Fehler"));
        Assert.Contains(session.Trace, t => t.Kind == FormTraceKind.Warning && t.ActionId == failing.Id);
    }

    [Fact]
    public async Task Fehlerhafte_Bedingung_ist_ein_Fehler_der_Aktion()
    {
        var (session, host, _) = Session();
        var action = Set("Ergebnis", "x");
        action.Condition = "Menge=(";
        await session.Run(action);

        Assert.Single(host.Messages);
        Assert.Equal("", session.Values.Get("Ergebnis"));
    }

    [Fact]
    public async Task Gruppe_mit_Fehler_ignorieren_schluckt_Fehler_der_Unteraktionen()
    {
        var (session, host, _) = Session();
        var group = A(FormActionTypes.Group, [], A(FormActionTypes.DeleteFile, ("file", "fehlt-" + Guid.NewGuid() + ".txt")), Set("Ergebnis", "nie"));
        group.IgnoreErrors = true;
        group.ErrorVariable = "Fehler";
        await session.Run(group, Set("Menge", "5"));

        NoMessages(host);
        Assert.Equal("", session.Values.Get("Ergebnis"));
        Assert.Equal("5", session.Values.Get("Menge"));
        Assert.NotEqual("", session.Values.Get("Fehler"));
    }

    [Fact]
    public async Task Versuchen_fuehrt_bei_Fehler_den_Zweig_Bei_Fehler_aus()
    {
        var (session, host, _) = Session();
        var attempt = A(FormActionTypes.Try);
        attempt.ErrorVariable = "Fehler";
        attempt.Actions[0].Actions.Add(A(FormActionTypes.DeleteFile, ("file", "fehlt-" + Guid.NewGuid() + ".txt")));
        attempt.Actions[0].Actions.Add(Set("Ergebnis", "nie"));
        attempt.Actions[1].Actions.Add(Set("Ergebnis", "abgefangen"));
        await session.Run(attempt);

        NoMessages(host);
        Assert.Equal("abgefangen", session.Values.Get("Ergebnis"));
        Assert.NotEqual("", session.Values.Get("Fehler"));
    }

    [Fact]
    public async Task Beenden_bricht_still_ab_und_schliesst_das_Formular()
    {
        var (session, host, _) = Session();
        await session.Run(A(FormActionTypes.Quit), Set("Ergebnis", "nie"));

        Assert.True(host.Closed);
        NoMessages(host);
        Assert.Equal("", session.Values.Get("Ergebnis"));
    }

    [Fact]
    public async Task Hintergrundaktion_laeuft_nach_dem_Ablauf_und_meldet_Fehler_nur_im_Protokoll()
    {
        var (session, host, _) = Session();
        var background = Set("Ergebnis", "{Ergebnis}-hinten");
        background.Background = true;
        var failing = A(FormActionTypes.DeleteFile, ("file", "fehlt-" + Guid.NewGuid() + ".txt"));
        failing.Background = true;
        await session.Run(background, failing, Set("Ergebnis", "vorn"));

        Assert.Equal("vorn-hinten", session.Values.Get("Ergebnis"));
        NoMessages(host);
        Assert.Contains(session.Trace, t => t.Kind == FormTraceKind.Warning);
    }

    [Fact]
    public async Task Schleifen_melden_Beginn_und_Ende_jeder_Runde()
    {
        var (session, _, _) = Session();
        session.Tracing = true;
        var loop = A(FormActionTypes.ForLoop, [("start", "1"), ("end", "3"), ("variable", "Menge")], Set("Ergebnis", "{Ergebnis}{Menge}"));
        await session.Run(loop);

        Assert.Equal("123", session.Values.Get("Ergebnis"));
        Assert.Equal(3, session.Trace.Count(t => t.Kind == FormTraceKind.LoopStart));
        Assert.Equal(3, session.Trace.Count(t => t.Kind == FormTraceKind.LoopEnd));
    }

    [Fact]
    public async Task Ablaeufe_sind_exklusiv_und_Zeitgeber_entfallen_waehrenddessen()
    {
        var document = Document();
        var form = new FormDefinition { Id = "f", Events = [new FormEventBinding { Event = FormEvents.Timer, Actions = [Set("Ergebnis", "Zeitgeber")] }] };
        var (session, host, _) = Session(document);
        await OpenForm(session, form);
        bool? timer = null;
        // Der Zeitgeber kommt von außen (eigener Ablauf der Oberfläche), nicht aus dem laufenden Ablauf
        host.DuringMessage = async () =>
        {
            Task<bool> tick;
            using (ExecutionContext.SuppressFlow()) tick = Task.Run(() => session.RaiseIfIdleAsync(FormEvents.Timer, CancellationToken.None));
            timer = await tick;
        };
        await session.Run(A(FormActionTypes.Message, ("text", "läuft")));

        Assert.False(timer);
        Assert.Equal("", session.Values.Get("Ergebnis"));
        Assert.True(await session.RaiseIfIdleAsync(FormEvents.Timer, CancellationToken.None));
        Assert.Equal("Zeitgeber", session.Values.Get("Ergebnis"));
    }

    [Fact]
    public async Task Variable_geaendert_loest_ihre_Aktionen_aus_und_Kreise_werden_angehalten()
    {
        var document = Document();
        var menge = (PromptVariable)document.SolutionVariables[0];
        menge.OnChange = [Set("Ergebnis", "Menge ist {Menge}")];
        var ergebnis = document.SolutionVariables[1];
        ergebnis.OnChange = [Set("Fehler", "{Fehler}x"), Set("Menge", "{Fehler}")];
        var (session, _, _) = Session(document);

        await session.SetValueAsync("Menge", "7", CancellationToken.None);

        Assert.StartsWith("Menge ist", session.Values.Get("Ergebnis"), StringComparison.Ordinal);
        Assert.Contains(session.Trace, t => t.Kind == FormTraceKind.Warning);
    }

    [Fact]
    public async Task Sondervariablen_lassen_sich_nicht_ueberschreiben()
    {
        var document = Document();
        document.SolutionVariables.Add(new SpecialVariable { Name = "Formular", Value = SpecialValue.FormName });
        var (session, host, _) = Session(document);
        await OpenForm(session, new FormDefinition { Id = "f", Name = "Station" });

        Assert.NotNull(await session.SetValueAsync("Formular", "x", CancellationToken.None));
        Assert.Equal("Station", session.Snapshot()["Formular"]);
        await session.Run(Set("Formular", "y"));
        Assert.Single(host.Messages);
    }

    [Fact]
    public async Task Wertpruefung_an_der_Variable_Datentyp_Grenzen_Zeichen_Pflicht()
    {
        var document = Document();
        document.SolutionVariables.Add(new PromptVariable { Name = "Zahl", DataType = InputDataType.Integer, Minimum = "1", Maximum = "10", AskAtPrint = false });
        document.SolutionVariables.Add(new PromptVariable { Name = "Code", Allowed = AllowedCharacters.Digits, MaxLength = 4, Required = true, AskAtPrint = false });
        var (session, _, _) = Session(document);

        Assert.Null(await session.SetValueAsync("Zahl", "5", CancellationToken.None));
        Assert.NotNull(await session.SetValueAsync("Zahl", "abc", CancellationToken.None));
        Assert.NotNull(await session.SetValueAsync("Zahl", "11", CancellationToken.None));
        Assert.NotNull(await session.SetValueAsync("Code", "12a", CancellationToken.None));
        Assert.NotNull(await session.SetValueAsync("Code", "12345", CancellationToken.None));
        Assert.NotNull(await session.SetValueAsync("Code", "", CancellationToken.None));
        Assert.Null(await session.SetValueAsync("Code", "1234", CancellationToken.None));
    }

    [Fact]
    public async Task Richtlinie_verbietet_erlaubt_oder_fragt_einmal_je_Aktion()
    {
        using var folder = new TempFolder();
        var file = folder.File("a.txt");
        var save = A(FormActionTypes.SaveFile, ("file", file), ("content", "x"));

        var (denied, deniedHost, _) = Session(policy: FormActionPolicy.ConfirmAll with { WriteFiles = FormActionPermission.Deny });
        await denied.Run(save);
        Assert.False(File.Exists(file));
        Assert.Single(deniedHost.Messages);
        Assert.Empty(deniedHost.Confirms);

        var (asked, askedHost, _) = Session(policy: FormActionPolicy.ConfirmAll);
        askedHost.ConfirmAnswer = false;
        await asked.Run(save);
        Assert.False(File.Exists(file));
        askedHost.ConfirmAnswer = true;
        await asked.Run(save);
        await asked.Run(save);
        Assert.True(File.Exists(file));
        Assert.Equal(2, askedHost.Confirms.Count);
        Assert.Equal(FormRisk.WriteFiles, askedHost.Confirms[0].Risk);
        Assert.Contains(file, askedHost.Confirms[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nicht_riskante_Aktionen_fragen_nie()
    {
        var (session, host, _) = Session(policy: FormActionPolicy.ConfirmAll);
        await session.Run(Set("Ergebnis", "a"), A(FormActionTypes.Message, ("text", "hallo")));
        Assert.Empty(host.Confirms);
    }

    [Fact]
    public async Task Skriptbedingungen_werden_uebersetzt_nie_ausgefuehrt()
    {
        var (session, host, _) = Session();
        await OpenForm(session, new FormDefinition { Id = "f", ScriptLanguage = "vbscript" });
        var action = Set("Ergebnis", "ja");
        action.Condition = "Menge = \"1\"";
        await session.Run(action);
        Assert.Equal("ja", session.Values.Get("Ergebnis"));

        var bad = Set("Ergebnis", "nie");
        bad.Condition = "CreateObject(\"WScript.Shell\").Run(\"calc\")";
        await session.Run(bad);
        Assert.Equal("ja", session.Values.Get("Ergebnis"));
        Assert.Single(host.Messages);
    }

    [Fact]
    public async Task Gemeinsamer_Kontext_wirkt_auf_nachfolgende_Aktionen()
    {
        var (session, _, printing) = Session();
        await session.Run(Open(A(FormActionTypes.SetPrinter, ("printer", "Lager")), A(FormActionTypes.SetPrintJobName, ("jobName", "Auftrag 7")),
            A(FormActionTypes.PrintLabel), A(FormActionTypes.PrintLabel)));

        Assert.Equal(2, printing.Sent.Count);
        Assert.All(printing.Sent, s => Assert.Equal("Lager", s.Printer.Name));
        Assert.All(printing.Sent, s => Assert.Equal("Auftrag 7", s.JobName));
    }

    [Fact]
    public async Task Gleiche_Variable_an_mehreren_Stellen_ist_derselbe_Wert()
    {
        var (session, _, _) = Session();
        await session.SetValueAsync("artikel", "999", CancellationToken.None);
        Assert.Equal("999", session.Values.Get("Artikel"));
        await session.Run(Open(A(FormActionTypes.PrintLabel)));
        Assert.Equal("999", session.Values.Get("ARTIKEL"));
    }
}
