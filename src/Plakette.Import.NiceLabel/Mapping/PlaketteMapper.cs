// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Extensibility;
using Plakette.Import.NiceLabel.Reporting;
using N = Plakette.Import.NiceLabel.Model;
using P = Plakette.Core.Model;

namespace Plakette.Import.NiceLabel.Mapping;

/// <summary>
/// Bildet das Zwischenmodell (<see cref="N.ImportedDocument"/>) auf das Plakette-Modell 0.2 ab (Spezifikation 0.2 §4, §7.6)
/// und schreibt den sprachunabhängigen Bericht (Codes + Werte, §7.1). Nichts wird ausgeführt; was Plakette nicht abbilden
/// kann, steht im Bericht und – soweit vorhanden – als Rohdaten unter <c>x-nicelabel</c>.
/// </summary>
internal static partial class PlaketteMapper
{
    /// <summary>Kennung des Importers (Bericht, geheime Werte).</summary>
    internal const string ImporterId = "nicelabel";

    /// <summary>Bildet ein gelesenes Dokument ab. Das Ergebnis ist noch nicht normalisiert (§7.1).</summary>
    internal static P.LabelDocument Map(N.ImportedDocument source, Reporting.ImportReport readerReport, MapContext ctx)
    {
        Forward(readerReport, ctx);
        var doc = ctx.Document;
        ctx.Taken("source.read", source.FileName, null, Format(source.SourceFormat), source.Solution.FileVersion.ToString(CultureInfo.InvariantCulture));
        if (source.Solution.LicenseInfoCount > 0)
            ctx.Missing("source.license", source.FileName, null, MapContext.Num(source.Solution.LicenseInfoCount));

        // Kennungen vorab: Etiketten verweisen auf Druckformulare, Formularaktionen auf Etiketten
        PlanForms(ctx, source);
        for (var i = 0; i < source.Labels.Count; i++)
            if (source.Labels[i].Id != Guid.Empty) ctx.LabelIds.TryAdd(source.Labels[i].Id, "label-" + (i + 1).ToString(CultureInfo.InvariantCulture));

        for (var i = 0; i < source.Labels.Count; i++)
        {
            ctx.Cancellation.ThrowIfCancellationRequested();
            doc.Labels.Add(MapLabel(ctx, source, source.Labels[i], i));
        }
        if (doc.Labels.Count == 0)
        {
            doc.Labels.Add(new P.LabelDefinition { Name = source.Solution.Name });
            if (source.Lbl is null) ctx.Approx("label.placeholder", source.FileName);
        }

        if (source.Solution.DefaultItem is { } start && ctx.FormIds.TryGetValue(start.Id, out var startForm))
        {
            doc.StartFormId = startForm;
            ctx.Taken("form.start", source.FileName, null, start.Name ?? startForm);
        }
        if (source.Forms.Count > 0)
        {
            var solutionDatabases = MapSolutionData(ctx, source);
            for (var i = 0; i < source.Forms.Count; i++) MapForm(ctx, source, source.Forms[i], i, solutionDatabases);
        }
        ReportFormChecks(ctx, source.FileName);

        var raw = new RawBag()
            .Add("solutionId", source.Solution.Id == Guid.Empty ? null : source.Solution.Id.ToString())
            .Add("solutionName", source.Solution.Name)
            .Add("description", source.Solution.Description)
            .Add("fileVersion", source.Solution.FileVersion)
            .Add("revision", source.Solution.Revision)
            .Add("solutionType", source.Solution.SolutionType.ToString())
            .AddIf("receiptPrinting", source.Solution.IsReceiptPrinting, false)
            .Add("summary", source.Solution.SummaryFormatCount is null ? null : new
            {
                formats = source.Solution.SummaryFormatCount,
                forms = source.Solution.SummaryFormCount,
                hasErrors = source.Solution.SummaryHasErrors,
            })
            .Add("otherEntries", source.OtherEntries.Select(e => new { e.Name, e.Size }).ToList())
            .Unknown(source.Solution.Unknown);
        if (source.Lbl is { } lbl)
            raw.Add("lbl", new { lbl.Header, lbl.Version, lbl.V2R5Version, lbl.CodePage, streams = lbl.Streams.Select(s => new { s.Name, s.Size, s.Evaluated }).ToList() });
        MapContext.SetRaw(() => doc.Extra, v => doc.Extra = v, raw);
        return doc;
    }

    private static string Format(N.SourceFormat f) => f switch
    {
        N.SourceFormat.Nlbl => ".nlbl",
        N.SourceFormat.Nsln => ".nsln",
        N.SourceFormat.ExpandedSolution => ".slnx",
        N.SourceFormat.Lbl => ".lbl",
        _ => ".xff",
    };

    /// <summary>
    /// Übernimmt die Einträge des Lesemoduls, die nur beim Lesen sichtbar sind (mit Code); alles andere meldet die
    /// Abbildung selbst aus dem Modell.
    /// </summary>
    private static void Forward(Reporting.ImportReport readerReport, MapContext ctx)
    {
        foreach (var e in readerReport.Entries)
        {
            if (e.Code is null) continue;
            var outcome = e.Status switch
            {
                ReportStatus.Uebernommen => ImportOutcome.Taken,
                ReportStatus.Angenaehert => ImportOutcome.Approximated,
                _ => ImportOutcome.Missing,
            };
            ctx.Add(outcome, e.Code, string.IsNullOrEmpty(e.Location) ? null : e.Location, null, [.. e.Arguments]);
        }
    }

    // ------------------------------------------------------------ Etikett

    private static P.LabelDefinition MapLabel(MapContext ctx, N.ImportedDocument source, N.Label label, int index)
    {
        var target = new P.LabelDefinition
        {
            Id = "label-" + (index + 1).ToString(CultureInfo.InvariantCulture),
            Name = label.DocumentProperties?.Title is { Length: > 0 } title ? title : label.Name,
            Description = label.Description ?? "",
            Author = label.DocumentProperties?.Author ?? "",
            Comments = label.DocumentProperties?.Comments ?? "",
            Revision = source.Solution.SolutionType == N.SolutionType.Label ? Math.Max(0, source.Solution.Revision ?? 0) : 0,
            OriginalFileName = string.IsNullOrEmpty(label.OriginalFileName) ? source.FileName : label.OriginalFileName,
            OriginalTimestamp = label.OriginalTimeStamp?.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture),
            Pages = [],
        };
        var location = string.IsNullOrEmpty(label.EntryName) ? source.FileName : label.EntryName;
        var scope = new LabelScope(ctx, label, target, location);
        ctx.Taken("label.taken", location, null, target.Name);
        if (label.DocumentProperties is { } dp && (dp.Author is not null || dp.Comments is not null || dp.Title is not null))
            ctx.Taken("label.properties", location);

        if (source.Lbl is { } lbl) MapLbl(ctx, lbl, location);

        // Kennungen aller Objekte vorab: Datenquellen können auf Objekte verweisen („mit Objekt verknüpfen“)
        foreach (var item in label.Designs.SelectMany(d => d.Items).Concat(label.Groups.Cast<N.LabelItem>()))
        {
            if (item.Id != Guid.Empty) scope.SourceItems.TryAdd(item.Id, item);
            if (item is not N.UnknownItem) scope.ItemId(item.Id);
        }

        MapData(scope, label.DataSources, source.DataSources);
        MapSetup(scope);
        MapPages(scope);
        MapRfidTag(scope);
        LegacyFncInFunctions(scope);

        var raw = new RawBag()
            .Add("id", label.Id == Guid.Empty ? null : label.Id.ToString())
            .Add("documentVersion", label.DocumentProperties?.Version)
            .Unknown(label.Unknown);
        // Skriptsprache als Text (B16: formula, python, vbscript; andere Werte fremder Vorlagen bleiben erhalten); nie ausgeführt
        if (label.ScriptType is not N.ScriptType.Unknown)
        {
            target.ScriptLanguage = label.ScriptType switch { N.ScriptType.VBScript => "vbscript", N.ScriptType.Python => "python", var other => other.ToString().ToLowerInvariant() };
            ctx.Taken("label.scriptType", location, null, target.ScriptLanguage);
        }
        // Name der Etikettenvorlage (B11): bleibt am Etikett, auch ohne Katalogeintrag
        if (!string.IsNullOrEmpty(label.PageLayout.StockName))
        {
            target.StockName = label.PageLayout.StockName;
            var known = Plakette.Core.Catalog.StockCatalog.BuiltIn.Any(s => string.Equals(s.Name, target.StockName, StringComparison.OrdinalIgnoreCase));
            ctx.Add(known ? ImportOutcome.Taken : ImportOutcome.Approximated, known ? "label.stock" : "label.stock.unknown", location, null, [target.StockName]);
        }
        if (label.UseFormForPrinting)
        {
            var formId = FormReference(ctx, label.FormForPrintingReference);
            if (formId is not null)
            {
                target.PrintFormId = formId;
                ctx.Taken("label.printForm", location, null, formId);
            }
            else
            {
                raw.Add("formForPrinting", label.FormForPrintingReference);
                ctx.Missing("label.printForm.missing", location);
            }
        }
        if (label.UseStoreRecallPrintForm)
        {
            target.UseStoreForm = true;
            ctx.Taken("label.storeForm", location);
        }
        MapContext.SetRaw(() => target.Extra, v => target.Extra = v, raw);
        if (target.Pages.Count == 0) target.Pages.Add(new P.LabelPage());
        return target;
    }

    /// <summary>Verweis auf ein Druckformular (Struktur mit Id) → Kennung eines abgebildeten Formulars.</summary>
    private static string? FormReference(MapContext ctx, N.StructureNode? node)
    {
        if (node is null) return null;
        foreach (var n in Flatten(node))
            if (n.Element is "Id" or "FormId" && Guid.TryParse(n.Value, out var id) && ctx.FormIds.TryGetValue(id, out var form))
                return form;
        return null;
    }

    internal static IEnumerable<N.StructureNode> Flatten(N.StructureNode node)
    {
        yield return node;
        foreach (var c in node.Children ?? [])
            foreach (var d in Flatten(c)) yield return d;
    }

    /// <summary>.lbl: nur Kopf, Version, Schutz und Dokumenttexte sind belastbar beschrieben; der Rest wird gemeldet.</summary>
    private static void MapLbl(MapContext ctx, N.LblInfo lbl, string location)
    {
        ctx.Taken("source.lbl.header", location, null, lbl.Header, MapContext.Num(lbl.Version), MapContext.Num(lbl.CodePage));
        if (lbl.WasPasswordProtected) ctx.Taken("source.lbl.password", location);
        ctx.Missing("source.lbl.content", location);
    }

    // ------------------------------------------------------------ Seiten, Ebenen

    private static void MapPages(LabelScope scope)
    {
        var label = scope.Source;
        var used = new HashSet<(P.PageRole, P.PageSide)>();
        var pageNumber = 0;
        foreach (var design in label.Designs)
        {
            var role = design.EffectiveType switch
            {
                N.FormatType.Header => P.PageRole.Header,
                N.FormatType.Tail => P.PageRole.Footer,
                _ => P.PageRole.Body,
            };
            var location = scope.At(design.Name);
            foreach (var side in new[] { P.PageSide.Front, P.PageSide.Back })
            {
                var items = design.Items.Where(i => i.IsItemOnBackSide == (side == P.PageSide.Back)).ToList();
                if (side == P.PageSide.Back && items.Count == 0) continue;
                if (!used.Add((role, side)))
                {
                    // Zwei Flächen gleicher Rolle: die zweite wird an die vorhandene Seite angehängt
                    var existing = scope.Target.FindPage(role, side)!;
                    scope.Context.Approx("page.merged", location, null, design.Name, existing.Name);
                    MapItems(scope, design, existing, items);
                    continue;
                }
                var page = new P.LabelPage
                {
                    Id = "page-" + (++pageNumber).ToString(CultureInfo.InvariantCulture),
                    Name = design.Name,
                    Role = role,
                    Side = side,
                    HeightMm = role == P.PageRole.Body || design.Height <= 0 ? null : MapContext.Mm(design.Height),
                    VerticalAlignment = design.VerticalAlignment switch
                    {
                        N.DocumentVerticalAlignment.Top => P.ContentAlignment.Top,
                        N.DocumentVerticalAlignment.Middle => P.ContentAlignment.Center,
                        N.DocumentVerticalAlignment.Bottom => P.ContentAlignment.Bottom,
                        _ => P.ContentAlignment.None,
                    },
                };
                scope.Target.Pages.Add(page);
                scope.Context.Taken("page.taken", location, null, design.Name, role.ToString(), side.ToString());
                if (side == P.PageSide.Back) scope.Context.Taken("page.backSide", location, null, MapContext.Num(items.Count));
                MapLayers(scope, design, page);
                var raw = new RawBag()
                    .Add("id", design.Id == Guid.Empty ? null : design.Id.ToString())
                    .AddIf("wireMark", design.WireMark, false)
                    .Add("designWidthMm", side == P.PageSide.Front ? MapContext.Mm(design.Width) : null)
                    .Add("designHeightMm", side == P.PageSide.Front ? MapContext.Mm(design.Height) : null)
                    .Unknown(side == P.PageSide.Front ? design.Unknown : null);
                if (design.WireMark && side == P.PageSide.Front) scope.Context.Missing("page.wireMark", location);
                scope.UnknownItems.Clear();
                MapItems(scope, design, page, items);
                raw.Add("unknownItems", scope.UnknownItems.ToList());
                MapContext.SetRaw(() => page.Extra, v => page.Extra = v, raw);
            }
        }
    }

    private static void MapLayers(LabelScope scope, N.DocumentDesign design, P.LabelPage page)
    {
        var n = 0;
        foreach (var layer in design.Layers.OrderBy(l => l.ZOrder))
        {
            var id = "layer-" + (++n).ToString(CultureInfo.InvariantCulture);
            var location = scope.At(layer.Name);
            var target = new P.Layer
            {
                Id = id,
                Name = layer.Name,
                Color = MapContext.Color(layer.Color),
                VisibleInDesigner = layer.IsVisibleInDesignTime,
                Locked = layer.PositionLocked,
                DesignOnly = !layer.IsPrintable,
                PrintCondition = Condition(scope, layer.VisibilityCondition, location, null),
            };
            page.Layers.Add(target);
            scope.LayerIds[layer.Id] = id;
            scope.Context.Taken("layer.taken", location, null, layer.Name);
            var raw = new RawBag()
                .Add("id", layer.Id.ToString())
                .AddIf("previewMode", layer.PreviewMode.ToString(), N.LayerPreviewMode.None.ToString())
                .AddIf("visible", layer.Visible, true)
                .Unknown(layer.Unknown);
            if (!layer.Visible) scope.Context.Approx("layer.invisible", location, null, layer.Name);
            if (layer.PreviewMode != N.LayerPreviewMode.None) scope.Context.Missing("layer.preview", location, null, layer.Name, layer.PreviewMode.ToString());
            MapContext.SetRaw(() => target.Extra, v => target.Extra = v, raw);
        }
    }

    /// <summary>
    /// Verkettungen mit alten Funktionszeichen (¼ ½ ¾ ¿), deren Wert nur in Barcodes steht: dort sind es FNC1 … FNC4
    /// (B8, <see cref="Plakette.Core.Data.SpecialCharacters.MapLegacyFnc"/>); sonst bleiben es Zeichen (gemeldet).
    /// </summary>
    private static void LegacyFncInFunctions(LabelScope scope)
    {
        var items = scope.Target.Pages.SelectMany(p => P.ItemTree.Flatten(p.Items)).ToList();
        foreach (var fn in scope.Target.Functions.OfType<Plakette.Core.Data.ConcatenateFunction>().Where(f => f.Parts.Any(p => p.Any(IsFnc))))
        {
            var token = "{" + fn.Name + "}";
            var users = items.Where(i => i is P.BarcodeItem b && b.Content.Contains(token, StringComparison.Ordinal)
                || i is P.TextItemBase t && t.Content.Contains(token, StringComparison.Ordinal)).ToList();
            if (users.Count > 0 && users.All(i => i is P.BarcodeItem))
            {
                fn.Parts = fn.Parts.Select(Plakette.Core.Data.SpecialCharacters.MapLegacyFnc).ToList();
                scope.Context.Taken("content.fnc", scope.At(fn.Name), null, fn.Name);
            }
            else scope.Context.Approx("content.fnc.text", scope.At(fn.Name), null, fn.Name);
        }
    }
}