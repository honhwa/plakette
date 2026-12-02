// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.UI.Designer;

/// <summary>Lage und Fehler eines Objekts im Designer.</summary>
/// <param name="Item">Das Objekt (auch eine Gruppe).</param>
/// <param name="Bounds">Umschließendes Rechteck nach der Drehung in Druckerpunkten (wie Druck und Vorschau).</param>
/// <param name="BoundsMm">Dasselbe Rechteck in mm.</param>
/// <param name="Content">Inhalt mit eingesetzten Werten (Text, Barcode), sonst leer.</param>
/// <param name="Error">
/// Fehler (Platzhalter, Barcode-Inhalt, Bilddaten, Lage außerhalb des Bereichs von <c>^FO</c> …) in der Sprache der
/// Oberfläche, sonst null.
/// </param>
internal sealed record ItemInfo(LabelItem Item, DotRect Bounds, RectMm BoundsMm, string Content, string? Error)
{
    /// <summary>Die Gruppe, in der das Objekt liegt; null = direkt auf der Seite.</summary>
    public LabelItem? Parent { get; init; }

    /// <summary>0 = direkt auf der Seite, 1 = in einer Gruppe usw.</summary>
    public int Depth { get; init; }

    /// <summary>Breite und Höhe vor der Drehung in mm (bei Gruppen der Rahmen).</summary>
    public (double Width, double Height) SizeMm { get; init; }

    /// <summary>Berechnete Lage des Ankerpunkts im Behälter in mm (bei relativer Position die errechnete Lage).</summary>
    public (double X, double Y) AnchorMm { get; init; }

    /// <summary>Wird gedruckt (false: nicht druckbar, Entwurfsebene, Vorlagenbild).</summary>
    public bool Printed { get; init; } = true;

    /// <summary>Ist es eine Gruppe (deren Kinder stehen einzeln dahinter)?</summary>
    public bool IsGroup => Item is GroupItem && Error is null;
}

/// <summary>
/// Was der Designer über das Etikett wissen muss, einmal je Änderung berechnet: die Werte der Variablen (wie beim Druck
/// des ersten Etiketts ohne Eingaben, also mit den Standardwerten), Lage und Fehler jedes Objekts der bearbeiteten Seite
/// (mit Ebenen, Gruppen, Ankerpunkt und relativer Position wie in Vorschau und Druck, <see cref="LabelArrangement"/>) und
/// die Fehler der Variablen.
/// </summary>
internal sealed class DesignerAnalysis
{
    private readonly Dictionary<string, ItemInfo> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _variableErrors = new(StringComparer.OrdinalIgnoreCase);

    private DesignerAnalysis(ResolvedLabel data, List<ItemInfo> items)
    {
        Data = data;
        Items = items;
        foreach (var info in items) _byId.TryAdd(info.Item.Id, info);
    }

    /// <summary>Werte der Variablen für die Vorschau.</summary>
    public ResolvedLabel Data { get; }

    /// <summary>Die sichtbaren Objekte samt Gruppen in Zeichenreihenfolge (eine Gruppe vor ihren Kindern).</summary>
    public IReadOnlyList<ItemInfo> Items { get; }

    /// <summary>Lage und Fehler eines Objekts; null, wenn es nicht (mehr) im Etikett ist oder nicht gezeigt wird.</summary>
    public ItemInfo? For(LabelItem item) => _byId.TryGetValue(item.Id, out var info) && ReferenceEquals(info.Item, item) ? info : null;

    /// <summary>Lage und Fehler des Objekts mit der Kennung.</summary>
    public ItemInfo? For(string id) => _byId.GetValueOrDefault(id);

    /// <summary>
    /// Fehler einer Variablen (z. B. ungültiger Name, Standardwert zu lang), zeilenweise; null ohne. Eine Pflichteingabe
    /// ohne Standardwert ist kein Fehler – sie wird beim Drucken abgefragt.
    /// </summary>
    public string? VariableError(Variable variable) =>
        _variableErrors.TryGetValue(variable.Name ?? "", out var list) ? string.Join(Environment.NewLine, list) : null;


    /// <summary>Wert einer Datenquelle (auch einer Funktion) in der Vorschau und ihr Fehler.</summary>
    public string? SourcePreview(string name, out string? error)
    {
        error = null;
        return _engine?.Preview(name, 0, out error);
    }

    private LabelDataEngine? _engine;

    /// <summary>Fehler einer Datenquelle (Variable oder Funktion) nach Namen, zeilenweise; null ohne.</summary>
    public string? SourceError(string name) =>
        _variableErrors.TryGetValue(name ?? "", out var list) ? string.Join(Environment.NewLine, list) : null;

    /// <summary>Wert der Variablen in der Vorschau; null, wenn er sich nicht berechnen lässt.</summary>
    public string? PreviewValue(Variable variable) => Data.Values.GetValueOrDefault(variable.Name ?? "");

    /// <summary>
    /// Berechnet alles für die Hauptseite des ersten Etiketts von <paramref name="document"/>: Werte wie der Druck des
    /// ersten Etiketts ohne Eingaben (Eingaben = Standardwert, Zähler = Startwert, Datum = jetzt), dann je Objekt Inhalt,
    /// Lage und Fehler.
    /// </summary>
    /// <param name="document">Das Etikett.</param>
    /// <param name="clock">Die Uhr.</param>
    /// <param name="context">Umgebung der Daten (B8: Sondervariablen, globale Variablen; B9: <see cref="DataContext.Databases"/> mit
    /// erstem bzw. gewähltem Datensatz); null = keine.</param>
    public static DesignerAnalysis Create(LabelDocument document, IClock clock, DataContext? context = null) =>
        Create(document, document.PrimaryLabel.MainPage, clock, context);

    /// <summary>
    /// Wie <see cref="Create(LabelDocument, IClock, DataContext?)"/> für die Seite <paramref name="page"/> des ersten Etiketts von
    /// <paramref name="document"/> (der Designer übergibt für andere Etiketten eine Sicht, deren erstes Etikett das
    /// bearbeitete ist).
    /// </summary>
    public static DesignerAnalysis Create(LabelDocument document, LabelPage page, IClock clock, DataContext? context = null)
    {
        var engine = new LabelDataEngine(document, new Dictionary<string, string>(), new Dictionary<string, long>(), clock, context);
        var data = engine.Resolve(0);
        var itemErrors = new Dictionary<string, string>(StringComparer.Ordinal);
        var variableErrors = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        // Pflichteingaben ohne Standardwert sind im Entwurf der Normalfall: der Druckdialog fragt sie ab
        var askedAtPrint = new HashSet<string>(StringComparer.Ordinal);
        foreach (var prompt in document.Variables.OfType<PromptVariable>())
            if (prompt.Required && string.IsNullOrWhiteSpace(prompt.DefaultValue))
                askedAtPrint.Add(string.Format(CultureInfo.CurrentCulture, Strings.Data_Prompt_Required, prompt.Name ?? ""));
        foreach (var error in engine.Validate())
        {
            if (error.ItemId is { } id) itemErrors.TryAdd(id, error.Message);
            else if (error.VariableName is { } name && !askedAtPrint.Contains(error.Message))
            {
                if (!variableErrors.TryGetValue(name, out var list)) variableErrors[name] = list = [];
                if (!list.Contains(error.Message)) list.Add(error.Message);
            }
        }

        var label = document.PrimaryLabel;
        int dpi = label.Setup.Dpi > 0 ? label.Setup.Dpi : 203;
        var items = new List<ItemInfo>();
        // B7: Bilder finden eingebettete Dateien und relative Pfade über das Dokument
        using var images = Plakette.Core.Rendering.Images.ImageContext.Enter(document);
        try
        {
            using var arrangement = LabelArrangement.Arrange(label, page, data, RenderTarget.Designer, document);
            foreach (var node in arrangement.Nodes)
            {
                var item = node.Item;
                var b = node.Bounds;
                var mm = new RectMm(Units.ToMm(b.X, dpi), Units.ToMm(b.Y, dpi), Units.ToMm(b.Width, dpi), Units.ToMm(b.Height, dpi));
                string content = item is GroupItem ? "" : LabelRenderer.ResolveContent(item, data, out _);
                string? error = itemErrors.GetValueOrDefault(item.Id) ?? node.Error
                    ?? (node.Depth == 0 && item is not GroupItem
                        ? OriginError(document, item, b, data, (Units.ToMm(node.AnchorX, dpi), Units.ToMm(node.AnchorY, dpi)))
                        : null);
                items.Add(new ItemInfo(item, b, mm, content, error)
                {
                    Parent = node.Parent,
                    Depth = node.Depth,
                    SizeMm = (Units.ToMm(node.Width, dpi), Units.ToMm(node.Height, dpi)),
                    AnchorMm = (Units.ToMm(node.AnchorX, dpi), Units.ToMm(node.AnchorY, dpi)),
                    Printed = node.Printed,
                });
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InsufficientMemoryException)
        {
            // Anordnen darf die Arbeitsfläche nie abbrechen: dann jedes Objekt mit dem Fehler und einer kleinen Fläche
            items.Clear();
            foreach (var item in page.Items ?? [])
            {
                if (item is null) continue;
                var b = new DotRect(Units.ToDots(Finite(item.X), dpi), Units.ToDots(Finite(item.Y), dpi), 8, 8);
                items.Add(new ItemInfo(item, b, new RectMm(Units.ToMm(b.X, dpi), Units.ToMm(b.Y, dpi), Units.ToMm(8, dpi), Units.ToMm(8, dpi)), "", ex.Message)
                {
                    SizeMm = (Units.ToMm(8, dpi), Units.ToMm(8, dpi)),
                    AnchorMm = (Finite(item.X), Finite(item.Y)),
                });
            }
        }
        var analysis = new DesignerAnalysis(data, items) { _engine = engine };
        foreach (var (name, list) in variableErrors) analysis._variableErrors[name] = list;
        return analysis;
    }

    private static double Finite(double value) => double.IsFinite(value) ? value : 0;

    /// <summary>
    /// Fehler wie beim Druck, wenn der Ursprung <c>^FO</c> des Objekts außerhalb von 0 … <see cref="ZplWriter.MaxFieldOrigin"/>
    /// Punkten läge (z. B. nach Drehen oder Verschieben über den Rand); sonst null.
    /// </summary>
    /// <remarks>
    /// Der Druck prüft zuerst die Ecke des Rechtecks <paramref name="bounds"/>, dann den Ursprung nach den Versätzen
    /// der Druckerbefehle (Klarschrift, Zeilen einer gedrehten Box, QR-Code). Diese Versätze liegen immer innerhalb des
    /// Rechtecks – nur wenn es über die obere Grenze hinausreicht, prüft der Designer genau wie der Druck mit
    /// <see cref="ZplWriter.Write"/> für dieses eine Objekt.
    /// </remarks>
    internal static string? OriginError(LabelDocument document, LabelItem item, DotRect bounds, ResolvedLabel data, (double X, double Y)? anchor = null)
    {
        if (bounds.X is < 0 or > ZplWriter.MaxFieldOrigin || bounds.Y is < 0 or > ZplWriter.MaxFieldOrigin)
            return string.Format(CultureInfo.CurrentCulture, PrintStrings.Print_Zpl_ItemOutside, bounds.X, bounds.Y, ZplWriter.MaxFieldOrigin);
        if ((long)bounds.X + bounds.Width <= ZplWriter.MaxFieldOrigin && (long)bounds.Y + bounds.Height <= ZplWriter.MaxFieldOrigin)
            return null;
        // Ein Objekt für sich, absolut an seiner berechneten Stelle (ohne Bezüge und Ebenen); Bilder mit den Dateien des Dokuments (B7)
        var copy = Core.Format.LabelFile.CloneItem(item);
        if (item.RelativeX is not null && anchor is { } at) copy.X = at.X;
        if (item.RelativeY is not null && anchor is { } atY) copy.Y = atY.Y;
        copy.RelativeX = null;
        copy.RelativeY = null;
        copy.LayerId = null;
        var single = new LabelDocument { Setup = document.Setup, Variables = document.Variables, Items = [copy], Assets = document.Assets };
        Plakette.Core.Rendering.Images.LabelImages.SetBaseDirectory(single, Plakette.Core.Rendering.Images.LabelImages.BaseDirectory(document));
        try
        {
            ZplWriter.Write(single, data, 1);
            return null;
        }
        catch (ZplException ex)
        {
            // Nur der Fehler dieses Objekts; eine ungültige Einrichtung zeigt die Karte des Etiketts
            return ex.Errors.FirstOrDefault(e => e.ItemId == copy.Id)?.Message;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or InsufficientMemoryException)
        {
            return ex.Message;
        }
    }
}
