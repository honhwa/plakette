// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Xml.Linq;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Xml;

namespace Plakette.Import.NiceLabel.Xff;

/// <summary>
/// Liest alte NiceForm-Formulare (<c>.xff</c>) als Grundstruktur: Allgemeines, Fenster, Variablen,
/// Datenbanken, Objekte mit Ereignissen. Gesperrte Formulare werden abgelehnt; nichts wird ausgeführt.
/// </summary>
internal static class XffReader
{
    internal static ImportedDocument Read(ReadContext ctx, byte[] data, string fileName)
    {
        ctx.Entry = fileName;
        var root = SafeXml.Load(data, ctx.Limits, fileName, ctx.Cancellation).Root!;
        if (root.Name.LocalName != "Form")
            throw new ImportAbortException(ImportFailure.Corrupt, ".xff ohne Wurzel <Form>.");

        var general = root.Element("General");
        if (Flag(general?.Element("Locked")))
            throw new ImportAbortException(ImportFailure.Locked, "Formular ist gesperrt (LockPassword); der Schutz wird nicht umgangen.");

        var form = new Form
        {
            Name = Path.GetFileNameWithoutExtension(fileName),
            EntryName = fileName,
        };
        if (general is not null) form.General = ctx.Structure(general);
        var window = root.Element("Window");
        if (window is not null)
        {
            form.Window = ctx.Structure(window);
            form.Width = Num(window.Element("Width"), 800);
            form.Height = Num(window.Element("Height"), 600);
        }
        foreach (var ev in root.Element("Events")?.Elements() ?? [])
            form.Events.Add(new FormEvent { EventType = ev.Name.LocalName, Actions = Actions(ctx, ev) });

        foreach (var v in root.Element("Variables")?.Elements() ?? [])
        {
            ctx.CountItem();
            var name = (string?)v.Element("Name") ?? (string?)v.Attribute("Name") ?? "";
            form.DataSources.Special.Add(new SpecialDataSource
            {
                Collection = "Variables/" + v.Name.LocalName,
                Name = name,
                TypeName = v.Name.LocalName,
                Structure = ctx.Structure(v),
            });
        }
        var dbCount = 0;
        foreach (var db in root.Element("Databases")?.Elements() ?? [])
        {
            ctx.CountItem();
            dbCount++;
            form.DataSources.Special.Add(new SpecialDataSource
            {
                Collection = "Databases/" + db.Name.LocalName,
                Name = (string?)db.Element("Name") ?? db.Name.LocalName,
                TypeName = db.Name.LocalName,
                Structure = ctx.Structure(db),
            });
        }
        foreach (var o in root.Element("Objects")?.Elements() ?? [])
        {
            ctx.CountItem();
            var obj = new FormObject
            {
                TypeName = o.Name.LocalName,
                Name = (string?)o.Element("Name"),
                Caption = (string?)o.Element("Caption"),
                TabOrder = int.TryParse((string?)o.Element("TabOrder"), CultureInfo.InvariantCulture, out var t) ? t : null,
                Geometry = new RectGeometry
                {
                    Left = Num(o.Element("Left"), 0), Top = Num(o.Element("Top"), 0),
                    Width = Num(o.Element("Width"), 0), Height = Num(o.Element("Height"), 0),
                },
                Properties = ctx.Structure(o),
            };
            foreach (var ev in o.Element("EventActions")?.Elements() ?? [])
                obj.Events.Add(new FormEvent { EventType = ev.Name.LocalName, Actions = Actions(ctx, ev) });
            form.Objects.Add(obj);
        }

        var embedded = root.Descendants("EmbeddedData").Count();
        ctx.Report.Approx(ReportCategory.Formular, $"Formular „{form.Name}“",
            $"Grundstruktur übernommen ({form.Objects.Count} Objekt(e), {form.DataSources.Special.Count - dbCount} Variable(n), {dbCount} Datenbank(en)); Formulare entstehen in Plakette neu (B16)",
            ctx.Locate(root));
        if (embedded > 0)
            ctx.Report.Missing(ReportCategory.Formular, $"Formular „{form.Name}“", $"{embedded} eingebettete Datei(en) (EmbeddedData) nur als Länge übernommen", ctx.Locate(root),
                "source.xff.embedded", embedded.ToString(System.Globalization.CultureInfo.InvariantCulture));
        if (dbCount > 0)
            ctx.Report.Approx(ReportCategory.Datenbank, $"Formular „{form.Name}“", "Datenbanken nur als Struktur übernommen; Verbindung bitte neu eingeben", ctx.Locate(root));
        ctx.Entry = "";
        return new ImportedDocument
        {
            SourceFormat = SourceFormat.Xff,
            FileName = fileName,
            Solution = new SolutionInfo { Name = form.Name, SolutionType = SolutionType.Solution },
            Forms = [form],
        };
    }

    private static List<FormAction> Actions(ReadContext ctx, XElement ev)
    {
        var list = new List<FormAction>();
        foreach (var a in ev.Elements().Where(x => x.Name.LocalName is "Action" or "Item"))
        {
            ctx.CountItem();
            var fa = new FormAction { TypeName = (string?)a.Element("Type") ?? a.Name.LocalName, Name = (string?)a.Element("Name"), Parameters = ctx.Structure(a) };
            if (a.Element("Script") is { } s) fa.Script = ctx.DecodeText(s);
            list.Add(fa);
        }
        if (list.Any(a => a.Script is not null))
            ctx.Report.Approx(ReportCategory.Skript, ev.Name.LocalName, "Skript als Text übernommen, nicht ausgeführt", ctx.Locate(ev));
        return list;
    }

    private static bool Flag(XElement? e) => e is not null && (bool.TryParse(e.Value, out var b) ? b : e.Value.Trim() == "1");

    private static double Num(XElement? e, double def)
        => e is not null && double.TryParse(e.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : def;
}
