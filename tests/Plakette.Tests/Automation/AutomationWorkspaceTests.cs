// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json.Nodes;
using Plakette.Core.Automation;
using Plakette.Core.Resources;
using Plakette.Core.Settings;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Automation;

/// <summary>C8 Abnahme 7: Arbeitsbereich mit Kennungen, Verdrängen, Grenze, Ablauf und gleichzeitigen Aufrufen.</summary>
public sealed class AutomationWorkspaceTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 30, 8, 0, 0, TimeSpan.FromHours(1));

    private static void Change(WorkspaceDocument entry) =>
        LabelOperations.Apply(entry, JsonNode.Parse("""[{"op":"update","id":"70000001","set":{"x":9}}]"""), new AutomationPolicy(new PlaketteSettings()));

    [Fact]
    public void Kennung_ist_doc_und_26_Zeichen_Base32_in_Kleinbuchstaben()
    {
        var workspace = new AutomationWorkspace(random: n => Enumerable.Repeat((byte)0xFF, n).ToArray());
        var id = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.New).Id;
        Assert.Equal("doc_" + new string('7', 25) + "4", id); // 128 Einsen: 25 × „7“ und die restlichen 3 Bits 111 → 11100 = „4“
        Assert.True(AutomationWorkspace.IsDocumentId(id));

        var random = new AutomationWorkspace().Open(C8Documents.Simple(), WorkspaceOrigin.New).Id;
        Assert.Matches("^doc_[a-z2-7]{26}$", random);
        Assert.False(AutomationWorkspace.IsDocumentId("doc_ABC"));
    }

    [Fact]
    public void Das_siebzehnte_Dokument_verdraengt_das_am_laengsten_unbenutzte_ohne_Aenderungen()
    {
        var clock = new ManualClock(Start);
        var workspace = new AutomationWorkspace(clock);
        var entries = new List<WorkspaceDocument>();
        for (int i = 0; i < AutomationLimits.MaxDocuments; i++)
        {
            entries.Add(workspace.Open(C8Documents.Simple(), WorkspaceOrigin.File));
            clock.Advance(TimeSpan.FromMinutes(1));
        }
        // Das älteste hat Änderungen und bleibt; das zweitälteste ist das am längsten unbenutzte ohne Änderungen
        Change(entries[0]);
        clock.Advance(TimeSpan.FromMinutes(1));
        Assert.True(workspace.TryGet(entries[0].Id, out _));
        Assert.True(workspace.TryGet(entries[2].Id, out _)); // benutzt: jetzt neuer als Nr. 1

        workspace.Open(C8Documents.Simple(), WorkspaceOrigin.File);

        Assert.Equal(AutomationLimits.MaxDocuments, workspace.Documents.Count);
        Assert.False(workspace.TryGet(entries[1].Id, out _));
        Assert.True(workspace.TryGet(entries[0].Id, out _));
        Assert.True(workspace.TryGet(entries[2].Id, out _));
    }

    [Fact]
    public void Haben_alle_sechzehn_Aenderungen_kommt_die_Grenze_mit_Hinweis_auf_label_close()
    {
        var workspace = new AutomationWorkspace();
        var entries = Enumerable.Range(0, AutomationLimits.MaxDocuments).Select(_ => workspace.Open(C8Documents.Simple(), WorkspaceOrigin.New)).ToList();
        foreach (var entry in entries) Change(entry);

        var ex = Assert.Throws<AutomationException>(() => workspace.Open(C8Documents.Simple(), WorkspaceOrigin.New));

        Assert.Equal(AutomationCodes.DocumentLimit, ex.Code);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Document_Limit, 16), ex.Message);
        Assert.Contains("label_close", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Dokumente", ex.Message, StringComparison.Ordinal); // deutscher Text (Testkultur)

        Assert.True(workspace.Close(entries[5].Id));
        workspace.Open(C8Documents.Simple(), WorkspaceOrigin.New);
    }

    [Fact]
    public void Gespeichert_gilt_wieder_als_unveraendert()
    {
        var workspace = new AutomationWorkspace();
        var entry = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.File);
        Assert.False(entry.HasUnsavedChanges);
        Change(entry);
        Assert.True(entry.HasUnsavedChanges);
        entry.MarkSaved(Path.Combine(Path.GetTempPath(), "x.plakette"));
        Assert.False(entry.HasUnsavedChanges);
        entry.Undo();
        Assert.True(entry.HasUnsavedChanges);
    }

    [Fact]
    public void Sechzehn_gleichzeitige_Oeffnungen_ergeben_keinen_Fehler()
    {
        var workspace = new AutomationWorkspace();
        var ids = new string[AutomationLimits.MaxDocuments];
        using var barrier = new Barrier(ids.Length);

        Parallel.For(0, ids.Length, new ParallelOptions { MaxDegreeOfParallelism = ids.Length }, i =>
        {
            barrier.SignalAndWait(TimeSpan.FromSeconds(10));
            ids[i] = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.File).Id;
        });

        Assert.Equal(ids.Length, ids.Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(ids.Length, workspace.Documents.Count);
        Assert.All(ids, id => Assert.True(workspace.TryGet(id, out _)));
    }

    [Fact]
    public void Nach_zwei_Stunden_ohne_Nutzung_verfaellt_ein_Dokument()
    {
        var clock = new ManualClock(Start);
        var workspace = new AutomationWorkspace(clock);
        var used = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.File);
        var idle = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.File);

        clock.Advance(TimeSpan.FromMinutes(119));
        workspace.Get(used.Id);
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.False(workspace.TryGet(idle.Id, out _));
        Assert.Same(used, workspace.Get(used.Id));
        clock.Advance(AutomationWorkspace.Expiry);
        Assert.Empty(workspace.Documents);
    }

    [Fact]
    public void Unbekannte_Kennung_liefert_den_Hinweis_neu_oeffnen()
    {
        var workspace = new AutomationWorkspace();

        var ex = Assert.Throws<AutomationException>(() => workspace.Get("doc_aaaaaaaaaaaaaaaaaaaaaaaaaa"));

        Assert.Equal(AutomationCodes.DocumentUnknown, ex.Code);
        Assert.Equal(string.Format(CultureInfo.CurrentCulture, AutomationStrings.Automation_Document_Unknown, "doc_aaaaaaaaaaaaaaaaaaaaaaaaaa"), ex.Message);
        Assert.Contains("öffnen Sie das Etikett neu", ex.Message, StringComparison.Ordinal);
        Assert.Equal(AutomationCodes.DocumentUnknown, Assert.Throws<AutomationException>(() => workspace.Get(new string('x', 5000))).Code);
    }

    [Fact]
    public void Rueckgaengig_haelt_hoechstens_die_festgelegten_Schritte()
    {
        var workspace = new AutomationWorkspace();
        var entry = workspace.Open(C8Documents.Simple(), WorkspaceOrigin.New);
        for (int i = 0; i < DocumentHistory.MaxSteps + 5; i++) Change(entry);

        Assert.Equal(DocumentHistory.MaxSteps, entry.History.Count);
        Assert.Equal(DocumentHistory.MaxSteps, entry.Undo(1000).Count);
        Assert.Throws<ArgumentOutOfRangeException>(() => entry.Undo(0));
    }
}
