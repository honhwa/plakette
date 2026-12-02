// SPDX-License-Identifier: MIT
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Printing;

namespace Plakette.Tests.Forms;

/// <summary>Eine Oberfläche für die Tests der Laufzeit: merkt sich jeden Aufruf, antwortet wie eingestellt.</summary>
internal sealed class TestHost : IFormHost
{
    public List<(string Title, string Text, string Buttons, string Icon)> Messages { get; } = [];
    public string Answer { get; set; } = "ok";
    public bool ConfirmAnswer { get; set; } = true;
    public List<(FormRisk Risk, string Text)> Confirms { get; } = [];
    public string? BrowseResult { get; set; }
    public List<(bool Folder, string Filter, string Start)> Browses { get; } = [];
    public bool EditPrinterResult { get; set; } = true;
    public List<string> EditedPrinters { get; } = [];
    public int FormChanges { get; private set; }
    public bool Closed { get; private set; }
    public List<string?> Focus { get; } = [];
    public List<string> ObjectChanges { get; } = [];
    public int ValueRefreshes { get; private set; }
    public List<bool> BusyCalls { get; } = [];
    public List<PrinterDefinition> AddedPrinters { get; } = [];
    public Func<Task>? DuringMessage { get; set; }

    public async Task<string> ShowMessageAsync(string title, string text, string buttons, string icon, CancellationToken ct)
    {
        Messages.Add((title, text, buttons, icon));
        if (DuringMessage is { } during) await during();
        return Answer;
    }

    public Task<bool> ConfirmAsync(FormRisk risk, string text, CancellationToken ct)
    {
        Confirms.Add((risk, text));
        return Task.FromResult(ConfirmAnswer);
    }

    public Task<string?> BrowseAsync(bool folder, string filter, string startFolder, string title, bool allowNonExisting, CancellationToken ct)
    {
        Browses.Add((folder, filter, startFolder));
        return Task.FromResult(BrowseResult);
    }

    public Task<bool> EditPrinterSettingsAsync(string printerName, CancellationToken ct)
    {
        EditedPrinters.Add(printerName);
        return Task.FromResult(EditPrinterResult);
    }

    public void FormChanged() => FormChanges++;
    public void CloseForm() => Closed = true;
    public void MoveFocus(string? objectId) => Focus.Add(objectId);
    public void ObjectChanged(string objectId) => ObjectChanges.Add(objectId);
    public void ValuesChanged() => ValueRefreshes++;
    public void Busy(bool running) => BusyCalls.Add(running);

    public bool AddPrinter(PrinterDefinition printer)
    {
        AddedPrinters.Add(printer);
        return true;
    }
}

/// <summary>Drucken ohne Drucker: merkt sich die gesendeten Aufträge, beantwortet Statusabfragen.</summary>
internal sealed class TestPrinting : IFormPrinting
{
    public static readonly PrinterDefinition Zebra = new("p1", "Zebra", PrinterKind.Network, "127.0.0.1:9100");
    public static readonly PrinterDefinition Second = new("p2", "Lager", PrinterKind.Network, "127.0.0.1:9101", 300);

    public List<PrinterDefinition> List { get; } = [Zebra, Second];
    public IReadOnlyList<PrinterDefinition> Printers => List;
    public PrinterDefinition? DefaultPrinter => List.FirstOrDefault();
    public List<(PrinterDefinition Printer, byte[] Data, string JobName)> Sent { get; } = [];
    public string? StatusAnswer { get; set; }

    public string Text(int index = -1) => Encoding.UTF8.GetString(Sent[index < 0 ? Sent.Count - 1 : index].Data);

    public Task SendAsync(PrinterDefinition printer, byte[] data, string jobName, CancellationToken ct)
    {
        Sent.Add((printer, data, jobName));
        return Task.CompletedTask;
    }

    public Task<byte[]?> QueryAsync(PrinterDefinition printer, byte[] request, TimeSpan timeout, CancellationToken ct) =>
        Task.FromResult(StatusAnswer is null ? null : Encoding.ASCII.GetBytes(StatusAnswer));
}

/// <summary>Serielle Schnittstelle ohne Gerät: gesendete Bytes werden gemerkt, gelesen wird die eingestellte Antwort.</summary>
internal sealed class TestSerial : ISerialPorts
{
    public List<FormSerialPort> Opened { get; } = [];
    public List<byte[]> Written { get; } = [];
    public byte[] Reply { get; set; } = [];

    private readonly List<Connection> _connections = [];

    public ISerialConnection Open(FormSerialPort settings)
    {
        Opened.Add(settings);
        var connection = new Connection(this);
        _connections.Add(connection);
        return connection;
    }

    /// <summary>Daten kommen an (wie vom Gerät).</summary>
    public void Push(byte[] data)
    {
        foreach (var connection in _connections.ToArray()) connection.Raise(data);
    }

    private sealed class Connection(TestSerial owner) : ISerialConnection
    {
        public event Action<byte[]>? Received;
        public void Raise(byte[] data) => Received?.Invoke(data);
        public void Write(byte[] data) => owner.Written.Add(data);
        public byte[] Read(TimeSpan wait, CancellationToken ct)
        {
            Received?.Invoke(owner.Reply);
            return owner.Reply;
        }
        public void Dispose() { }
    }
}

/// <summary>Bausteine für Tests der Formulare.</summary>
internal static class FormTest
{
    /// <summary>Eine Datei mit einem Etikett (Eingabe „Artikel“, Text mit Platzhalter) und einer Variablen der Solution.</summary>
    public static LabelDocument Document()
    {
        var document = new LabelDocument();
        var label = document.PrimaryLabel;
        label.Id = "etikett";
        label.Name = "Artikel";
        label.Variables.Add(new PromptVariable { Name = "Artikel", DefaultValue = "4711" });
        label.MainPage.Items.Add(new TextItem { Id = "t1", Content = "Nr. {Artikel}", X = 5, Y = 5 });
        document.SolutionVariables.Add(new PromptVariable { Name = "Menge", DefaultValue = "1", AskAtPrint = false });
        document.SolutionVariables.Add(new PromptVariable { Name = "Ergebnis", AskAtPrint = false });
        document.SolutionVariables.Add(new PromptVariable { Name = "Fehler", AskAtPrint = false });
        return document;
    }

    public static (FormSession Session, TestHost Host, TestPrinting Printing) Session(LabelDocument? document = null, FormActionPolicy? policy = null,
        Func<FormServices, FormServices>? services = null, string? path = null)
    {
        var host = new TestHost();
        var printing = new TestPrinting();
        var baseServices = new FormServices { Printing = printing, Clock = new FixedClock(new DateTimeOffset(2026, 11, 28, 10, 0, 0, TimeSpan.Zero)) };
        var session = new FormSession(document ?? Document(), path, host, services?.Invoke(baseServices) ?? baseServices, policy ?? FormActionPolicy.AllowAll);
        return (session, host, printing);
    }

    /// <summary>Eine Aktion mit Parametern und Unteraktionen.</summary>
    public static FormAction A(string type, params (string Key, string Value)[] parameters) => A(type, parameters, []);

    public static FormAction A(string type, (string Key, string Value)[] parameters, params FormAction[] children)
    {
        var action = new FormAction { Type = type, Id = type + Guid.NewGuid().ToString("N")[..6] };
        foreach (var (key, value) in parameters) action.Set(key, value);
        if (type == FormActionTypes.Try)
        {
            action.Actions = [new FormAction { Type = FormActionTypes.TryDo, Id = "do" + action.Id }, new FormAction { Type = FormActionTypes.TryOnError, Id = "err" + action.Id }];
            return action;
        }
        action.Actions.AddRange(children);
        return action;
    }

    /// <summary>„Etikett öffnen“ (das Etikett der Testdatei) mit Unteraktionen.</summary>
    public static FormAction Open(params FormAction[] children) => A(FormActionTypes.OpenLabel, [("label", "etikett")], children);

    /// <summary>Keine Meldung (mit den Meldungen als Text, wenn doch).</summary>
    public static void NoMessages(TestHost host) =>
        Assert.True(host.Messages.Count == 0, string.Join(" | ", host.Messages.Select(m => m.Text)));

    public static Task Run(this FormSession session, params FormAction[] actions) => session.RunAsync(actions, "Test", CancellationToken.None);

    /// <summary>Ein Formular mit Objekten in der Datei und als laufendes Formular geöffnet.</summary>
    public static async Task<FormDefinition> OpenForm(FormSession session, FormDefinition form)
    {
        session.Document.Forms.Add(form);
        await session.OpenAsync(form.Id, remember: false, CancellationToken.None);
        return session.Current!;
    }
}
