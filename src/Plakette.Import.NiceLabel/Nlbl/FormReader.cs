// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Xml.Linq;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Xml;

namespace Plakette.Import.NiceLabel.Nlbl;

/// <summary>Liest ein Formular-Dokument (<c>Forms/&lt;Name&gt;</c>) nur als Struktur. Aktionen werden nie ausgeführt.</summary>
internal static class FormReader
{
    /// <summary>Aktionen, die Programme starten, Dateien schreiben oder Netzwerkzugriffe auslösen (Hinweis im Bericht).</summary>
    private static readonly HashSet<string> SideEffectActions = new(StringComparer.Ordinal)
    {
        "OpenProgramAction", "ExecuteScriptAction", "SetPrinterPortAction", "SendDataToTcpIPPortAction", "SendDataToHttpAction",
        "SaveDataToFileAction", "DeleteFileAction", "RunCommandFileAction", "ExecuteSqlStatementAction", "WebServiceAction",
        "SendCustomCommandsAction", "RedirectPrintingToFileAction",
    };

    internal static Form Read(ReadContext ctx, XElement root, string entryName)
    {
        var form = new Form
        {
            EntryName = entryName,
            Id = Guid.TryParse((string?)root.Element("Id"), out var id) ? id : null,
            Name = ctx.DecodeText(root.Element("Name") ?? new XElement("Name")),
        };
        if (form.Id is { } fid) ctx.Register(fid, RefTargetKind.Form, form.Name, root);
        var subject = $"Formular „{form.Name}“";

        var design = root.Element("DocumentDesign");
        if (design is not null)
        {
            form.Width = Num(design.Element("Width"));
            form.Height = Num(design.Element("Height"));
            foreach (var item in design.Element("Items")?.Elements() ?? [])
                form.Objects.Add(ReadObject(ctx, item, subject));
        }
        if (root.Element("General") is { } general) form.General = ctx.FormStructure(general);
        if (root.Element("Window") is { } window) form.Window = ctx.FormStructure(window);
        if (root.Element("Events") is { } events)
        {
            foreach (var ev in events.Elements())
            {
                // Zeitgeber: IntervalMilliseconds; das alte Interval in Sekunden ist ab FileVersion 41 obsolet
                int? interval = int.TryParse((string?)ev.Element("IntervalMilliseconds"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var ms) ? ms
                    : int.TryParse((string?)ev.Element("Interval"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var s) ? s * 1000 : null;
                form.Events.Add(new FormEvent { EventType = ev.Name.LocalName, IntervalMs = interval, Actions = ReadActions(ctx, ev.Element("Actions"), subject) });
            }
        }
        if (Enum.TryParse<ScriptType>((string?)root.Element("ScriptType"), out var st)) form.ScriptType = st;
        foreach (var other in root.Elements().Where(x => x.Name.LocalName is "DataSetUsageCollection" or "SerialPortSettingsCollection" or "ActionDataSourceReferences"))
            form.Other.Add(ctx.FormStructure(other));

        var dsr = new NlReader(ctx, root, "~DataSourceContainer");
        DataReaders.ReadCatalog(ctx, dsr, form.DataSources, null, _ => { });

        if ((string?)root.Element("General")?.Element("IsLocked") is { } locked && bool.TryParse(locked, out var isLocked) && isLocked)
            throw new ImportAbortException(ImportFailure.Locked, "Formular ist gesperrt; der Schutz wird nicht umgangen.");

        var actions = form.Objects.SelectMany(o => o.Events).SelectMany(e => Flatten(e.Actions)).Concat(form.Events.SelectMany(e => Flatten(e.Actions))).ToList();
        ctx.Report.Approx(ReportCategory.Formular, subject,
            $"nur als Struktur übernommen ({form.Objects.Count} Objekt(e), {actions.Count} Aktion(en)); Formulare entstehen in Plakette neu (B16)", ctx.Locate(root));
        foreach (var a in actions.Where(a => SideEffectActions.Contains(a.TypeName)).GroupBy(a => a.TypeName))
            ctx.Report.Approx(ReportCategory.Skript, $"{subject}: {a.Key}",
                $"{a.Count()}× Aktion mit Wirkung nach außen (Programm, Datei, Netz, Skript); nur Struktur, nicht ausgeführt", ctx.Locate(root));
        return form;
    }

    private static IEnumerable<FormAction> Flatten(IEnumerable<FormAction> list)
        => list.SelectMany(a => new[] { a }.Concat(Flatten(a.Actions)));

    private static double Num(XElement? e)
        => e is not null && double.TryParse(e.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    private static FormObject ReadObject(ReadContext ctx, XElement e, string formSubject)
    {
        ctx.CountItem();
        var o = new FormObject
        {
            TypeName = (string?)e.Attribute("Type") ?? e.Name.LocalName,
            Id = Guid.TryParse((string?)e.Element("Id"), out var id) ? id : null,
            Name = e.Element("Name") is { } n ? ctx.DecodeText(n) : null,
            TabOrder = int.TryParse((string?)e.Element("TabOrder"), CultureInfo.InvariantCulture, out var tab) ? tab : null,
        };
        if (o.Id is { } oid) ctx.Register(oid, RefTargetKind.Other, o.Name ?? o.TypeName, e);
        if (e.Element("Geometry") is { } g)
            o.Geometry = new RectGeometry { Left = Num(g.Element("Left")), Top = Num(g.Element("Top")), Width = Num(g.Element("Width")), Height = Num(g.Element("Height")) };
        var cap = e.Element("Caption");
        if (cap is not null)
            o.Caption = cap.HasElements ? cap.Descendants("StringValue").Select(ctx.DecodeText).FirstOrDefault() : ctx.DecodeText(cap);
        foreach (var ea in e.Element("EventActionsCollection")?.Elements() ?? [])
            o.Events.Add(new FormEvent { EventType = (string?)ea.Element("EventType") ?? "", Actions = ReadActions(ctx, ea.Element("Actions"), formSubject) });
        var props = new XElement(e);
        props.Element("EventActionsCollection")?.Remove();
        o.Properties = ctx.FormStructure(props);
        return o;
    }

    private static List<FormAction> ReadActions(ReadContext ctx, XElement? list, string subject)
    {
        var result = new List<FormAction>();
        if (list is null) return result;
        foreach (var a in list.Elements())
        {
            ctx.CountItem();
            var fa = new FormAction
            {
                TypeName = (string?)a.Attribute("Type") ?? a.Name.LocalName,
                Name = a.Element("Name") is { } n ? ctx.DecodeText(n) : null,
            };
            var script = a.Element("ScriptWithReferences") ?? a.Element("Script");
            if (script is not null)
            {
                fa.Script = ctx.DecodeText(script);
                if (Enum.TryParse<ScriptType>((string?)a.Element("ScriptType"), out var st)) fa.ScriptType = st;
            }
            fa.Actions = ReadActions(ctx, a.Element("Actions"), subject);
            var copy = new XElement(a);
            copy.Element("Actions")?.Remove();
            copy.Element("ExpandedGroups")?.Remove();
            copy.Element("EditorHeights")?.Remove();
            fa.Parameters = ctx.FormStructure(copy);
            result.Add(fa);
        }
        return result;
    }
}
