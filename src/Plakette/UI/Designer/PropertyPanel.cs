// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Plakette.Core.Barcodes;
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// Rechte Spalte des Designers: die Eigenschaften der Auswahl als Karten (Spezifikation §9.3) – Position, Größe,
/// Drehung, Inhalt mit Platzhalter-Einfügehilfe und die Eigenschaften des Objekttyps (§4.3). Ohne Auswahl die
/// Etiketteneigenschaften (<see cref="LabelSetup"/>), bei gewählter Variable deren Eigenschaften (§4.4). Fehler stehen
/// rot oben in der Karte.
/// </summary>
internal sealed partial class PropertyPanel : StackPanel
{
    private readonly DesignerSession _session;
    private readonly FieldContext _context;
    private readonly List<IPropertyField> _fields = [];
    private bool _rebuildPending;

    /// <summary>Wählt der Benutzer „Bild laden“, wird diese Aufgabe gestartet (Dateidialog der Seite).</summary>
    public Action<ImageItem>? LoadImage { get; set; }

    public PropertyPanel(DesignerSession session)
    {
        _session = session;
        _context = new FieldContext(session, RequestRebuild);
        Rebuild();
    }

    /// <summary>Die Felder der angezeigten Karten (Tests).</summary>
    public IReadOnlyList<IPropertyField> Fields => _fields;

    /// <summary>Das Inhaltsfeld des gewählten Objekts (Text, Barcode …); null, wenn es keins hat.</summary>
    public TextBoxField? ContentField { get; private set; }

    /// <summary>Das Feld mit dieser Beschriftung (Tests).</summary>
    public T? Field<T>(string label) where T : class, IPropertyField =>
        _fields.OfType<T>().FirstOrDefault(f => Avalonia.Automation.AutomationProperties.GetName(Editor(f)) == label);

    private static Control Editor(IPropertyField field) => field switch
    {
        TextBoxField text => text.TextBox,
        CheckField check => check.CheckBox,
        _ when field.View is StackPanel { Children.Count: >= 2 } panel => panel.Children[1],
        _ => field.View,
    };

    /// <summary>Werte neu anzeigen (das Etikett wurde anderswo geändert, z. B. durch Ziehen).</summary>
    public void Refresh()
    {
        foreach (var field in _fields) field.Refresh();
    }

    /// <summary>Karten nach der laufenden Eingabe neu aufbauen (nicht mitten in einem Ereignis des Felds).</summary>
    public void RequestRebuild()
    {
        if (_rebuildPending) return;
        _rebuildPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (!_rebuildPending) return;
            Rebuild();
        }, DispatcherPriority.Background);
    }

    /// <summary>Karten für die aktuelle Auswahl aufbauen.</summary>
    public void Rebuild()
    {
        _rebuildPending = false;
        Children.Clear();
        _fields.Clear();
        ContentField = null;
        if (_session.SelectedVariable is { } variable) BuildVariable(variable);
        else if (_session.SelectedFunction is { } function) BuildFunction(function);
        else if (_session.SingleItem is { } item) BuildItem(item);
        else if (_session.Selection.Count > 1) BuildMultiple();
        else if (_session.SelectedLayer is { } layer) BuildLayer(layer);
        else BuildSetup(_session.Document);
    }

    internal T Add<T>(T field) where T : IPropertyField
    {
        _fields.Add(field);
        return field;
    }

    /// <summary>
    /// Eine Karte mit Titel; in der einfachen Ansicht fehlen die Karten für Fachleute (<see cref="SimpleView.IsExpertCard"/>) –
    /// ihre Werte bleiben im Etikett.
    /// </summary>
    internal void AddCard(string title, params Control[] rows)
    {
        if (Simple && SimpleView.IsExpertCard(title)) return;
        Children.Add(FieldLayout.Card(title, rows));
    }

    /// <summary>Gilt die einfache Ansicht (weniger Karten, ohne Platzhalter-Hilfe)?</summary>
    internal bool Simple => SimpleView.IsSimple(_session.State.Settings);

    private static string Text(string format, params object[] args) => string.Format(CultureInfo.CurrentCulture, format, args);

    // ================= Fehler =================

    /// <summary>Rote Karte mit der Fehlermeldung, sichtbar solange es einen Fehler gibt.</summary>
    private void AddErrorCard(Func<string?> error)
    {
        var info = Add(new InfoField(error, error: true));
        var icon = new TextBlock { Text = "", Margin = new Thickness(0, 1, 10, 0), VerticalAlignment = VerticalAlignment.Top };
        icon.Classes.Add("icon");
        icon.SetResource(TextBlock.ForegroundProperty, "SystemFillColorCriticalBrush");
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        grid.Children.Add(icon);
        Grid.SetColumn(info.View, 1);
        info.View.Margin = new Thickness(0);
        grid.Children.Add(info.View);
        var card = new Border { Child = grid, Margin = new Thickness(0, 0, 0, 8), Padding = new Thickness(14, 10) };
        card.Classes.Add("card");
        card.SetResource(Border.BackgroundProperty, "SystemFillColorCriticalBackgroundBrush");
        card.Bind(IsVisibleProperty, info.View.GetObservable(IsVisibleProperty));
        Children.Add(card);
    }

    /// <summary>Der Fehler des Objekts (Platzhalter, Barcode-Inhalt, Bild …), sonst null.</summary>
    public string? ItemError(LabelItem item) => _session.Analysis.For(item)?.Error;

    // ================= Etikett =================

    private void BuildSetup(LabelDocument document)
    {
        // Das bearbeitete Etikett der Datei (meist das erste)
        var setup = _session.Setup;
        var label = _session.CurrentLabel;
        Children.Add(FieldLayout.Caption(DesignerStrings.Designer_Props_NothingSelected));
        var width = Add(new NumberField(_context, DesignerStrings.Designer_Props_Width, NumberKind.Length, LabelSetup.MinWidthMm, LabelSetup.MaxWidthMm,
            () => setup.WidthMm, v => setup.WidthMm = v!.Value));
        var height = Add(new NumberField(_context, DesignerStrings.Designer_Props_Height, NumberKind.Length, LabelSetup.MinHeightMm, LabelSetup.MaxHeightMm,
            () => setup.HeightMm, v => setup.HeightMm = v!.Value));
        var dpi = Add(new ChoiceField<int>(_context, DesignerStrings.Designer_Props_Resolution,
            Units.SupportedDpi.Select(d => (Text(DesignerStrings.Designer_Props_Dpi, d), d)).ToList(), () => setup.Dpi, v => setup.Dpi = v));
        var media = Add(new ChoiceField<MediaType>(_context, DesignerStrings.Designer_Props_Media,
        [
            (DesignerStrings.Designer_Media_Gap, MediaType.Gap),
            (DesignerStrings.Designer_Media_Continuous, MediaType.Continuous),
            (DesignerStrings.Designer_Media_BlackMark, MediaType.BlackMark),
        ], () => setup.Media, v => setup.Media = v));
        AddCard(DesignerStrings.Designer_Props_Label, FieldLayout.Pair(width.View, height.View), dpi.View, media.View);
        // B11: Etikettenvorlage, Anzeigeeinheit, Layout, Etiketteigenschaften (Catalog/PropertyPanel.Catalog.cs)
        BuildCatalogCard();

        var darkness = Add(new IntegerField(_context, DesignerStrings.Designer_Props_Darkness, 0, LabelValidator.MaxDarkness,
            () => setup.Darkness, v => { setup.Darkness = (int?)v; return null; }, optional: true, placeholder: DesignerStrings.Designer_Props_PrinterDefault));
        var speed = Add(new IntegerField(_context, DesignerStrings.Designer_Props_Speed, LabelValidator.MinSpeedIps, LabelValidator.MaxSpeedIps,
            () => setup.SpeedIps, v => { setup.SpeedIps = (int?)v; return null; }, optional: true, placeholder: DesignerStrings.Designer_Props_PrinterDefault,
            suffix: DesignerStrings.Designer_Props_SpeedUnit));
        var rotate = Add(new CheckField(_context, DesignerStrings.Designer_Props_Rotate180, () => setup.Rotate180, v => setup.Rotate180 = v));
        var offsetX = Add(new NumberField(_context, DesignerStrings.Designer_Props_OffsetX, NumberKind.Length, 0, LabelValidator.MaxOffsetMm,
            () => setup.OffsetXMm, v => setup.OffsetXMm = v!.Value));
        var offsetY = Add(new NumberField(_context, DesignerStrings.Designer_Props_OffsetY, NumberKind.Length, 0, LabelValidator.MaxOffsetMm,
            () => setup.OffsetYMm, v => setup.OffsetYMm = v!.Value));
        AddCard(DesignerStrings.Designer_Props_Printing, darkness.View, speed.View, rotate.View, FieldLayout.Pair(offsetX.View, offsetY.View));
        // B10: Druckmodus, Schneidwerk, Seitenlayout, variable Länge, eigene ZPL, Auftrag, Store/Recall, Drucker (Print/PropertyPanel.Print.cs)
        BuildPrintSetup(setup);

        var description = Add(new TextField(_context, DesignerStrings.Designer_Props_Description, "description",
            () => label.Description, v => { label.Description = v; return null; }, multiline: true));
        AddCard(DesignerStrings.Designer_Props_DocumentCard, description.View);

        // B7: Hintergrund des Etiketts (PropertyPanel.Images.cs)
        BuildBackground(document);
        // B17: Druckersprache, Grafikmodus, Bogen und Seitenlayout, Treibereinstellungen (UI/Devices/PropertyPanel.Devices.cs)
        BuildDevice(document);
        // B19: Stapeldruck mit Kopf- und Fußetikett, Variablen aus Auftragsdatei (PropertyPanel.Production.cs)
        BuildBatch(document);
    }

    // ================= Mehrere Objekte =================

    private void BuildMultiple() => BuildShared();

    // ================= Ein Objekt =================

    private void BuildItem(LabelItem item)
    {
        AddErrorCard(() => ItemError(item));

        var name = Add(new TextField(_context, DesignerStrings.Designer_Props_Name, "name:" + item.Id,
            () => item.Name, v => { item.Name = v; return null; }, placeholder: _session.DisplayName(item)));
        // B1-Nachtrag: Beschreibung des Objekts (UI-194, UI-349, OB-170)
        AddCard(DesignerSession.TypeLabel(item), name.View, ItemDescription(item));

        // Position, Drehung, Ankerpunkt, Sperre, Sichtbarkeit, Ebene (B3), relative Position (B2)
        BuildPosition(item);
        BuildRelative(item);
        // B1-Nachtrag: Bedingung zum Zeigen und Drucken (UI-192, OB-181 … OB-184, IC-434)
        BuildItemCondition(item);
        if (item is GroupItem group) BuildGroup(group);

        switch (item)
        {
            case TextItem text: BuildText(text); break;
            case TextBoxItem textBox: BuildTextBox(textBox); break;
            case BarcodeItem barcode: BuildBarcode(barcode); break;
            case LineItem line: BuildLine(line); break;
            case RectangleItem rectangle: BuildRectangle(rectangle); break;
            case EllipseItem ellipse: BuildEllipse(ellipse); break;
            case ImageItem image: BuildImage(image); break;
            // Linie, Rechteck, Ellipse und die Objektarten ab Formatversion 2: Objects/PropertyPanel.Objects.cs (B4)
            default: BuildObject(item); break;
        }

        var inverted = Add(new CheckField(_context, DesignerStrings.Designer_Props_Inverted, () => item.Inverted, v => item.Inverted = v));
        AddCard(DesignerStrings.Designer_Props_Appearance, inverted.View);
        // B10: Druckoptimierung, eigene ZPL des Felds, Read & Print, RFID (Print/PropertyPanel.Print.cs)
        BuildPrintItem(item);
    }

    /// <summary>Gemessene Größe eines Texts oder Barcodes (ergibt sich aus Inhalt und Schrift).</summary>
    private InfoField MeasuredSize(LabelItem item) => Add(new InfoField(() =>
    {
        if (_session.Analysis.For(item) is not { } info) return null;
        var culture = CultureInfo.CurrentCulture;
        return Text(DesignerStrings.Designer_Props_MeasuredSize, DesignerUnits.Format(info.BoundsMm.Width, _session.Unit, culture),
            DesignerUnits.Format(info.BoundsMm.Height, _session.Unit, culture), DesignerUnits.Symbol(_session.Unit));
    }));

    /// <summary>Inhaltsfeld mit Platzhalter-Einfügehilfe (Variablen des Etiketts).</summary>
    private void BuildContent(LabelItem item, Func<string> get, Action<string> set, bool multiline)
    {
        var content = Add(new TextField(_context, DesignerStrings.Designer_Props_Content, "content:" + item.Id, get,
            v => { set(v); return null; }, multiline: multiline, showLabel: false));
        ContentField = content;
        var menu = new MenuFlyout();
        foreach (var variable in _session.Variables)
        {
            var name = variable.Name;
            var entry = new MenuItem { Header = Text(DesignerStrings.Designer_Props_PlaceholderEntry, name, VariableTypeLabel(variable)) };
            entry.Click += (_, _) => content.InsertAtCaret(Template.Placeholder(name));
            menu.Items.Add(entry);
        }
        // Funktionen sind Datenquellen wie Variablen (B8); interne nur als Eingang anderer Funktionen
        foreach (var function in _session.Functions.Where(f => !f.IsPrivate))
        {
            var name = function.Name;
            var entry = new MenuItem { Header = Text(DesignerStrings.Designer_Props_PlaceholderEntry, name, DataLabels.Function(function)) };
            entry.Click += (_, _) => content.InsertAtCaret(Template.Placeholder(name));
            menu.Items.Add(entry);
        }
        // B9: Felder der Datenbanken (Inhaltsart Datenbankfeld)
        foreach (var database in _session.CurrentLabel.Databases ?? [])
        {
            if (database is null) continue;
            foreach (var field in (database.Tables ?? []).SelectMany(t => t?.Fields ?? []).Where(f => f is not null && f.Include))
            {
                var name = database.Name + "." + field.Name;
                var entry = new MenuItem { Header = Text(DesignerStrings.Designer_Props_PlaceholderEntry, name, Strings.Data_Kind_DatabaseField) };
                entry.Click += (_, _) => content.InsertAtCaret(Template.Placeholder(name));
                menu.Items.Add(entry);
            }
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = DesignerStrings.Designer_Props_NoVariables, IsEnabled = false });
        var insert = new DropDownButton
        {
            // Schmale Karte, lange Übersetzung: mit Auslassungspunkten kürzen statt mitten im Wort abschneiden
            Content = new TextBlock { Text = DesignerStrings.Designer_Props_InsertPlaceholder, TextTrimming = TextTrimming.CharacterEllipsis },
            Flyout = menu,
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        Avalonia.Automation.AutomationProperties.SetName(insert, DesignerStrings.Designer_Props_InsertPlaceholder);
        ToolTip.SetTip(insert, DesignerStrings.Designer_Props_InsertPlaceholder);
        var size = MeasuredSize(item);
        // Einfache Ansicht: ohne Variablen keine Platzhalter-Hilfe
        if (Simple) AddCard(DesignerStrings.Designer_Props_Content, content.View, size.View);
        else AddCard(DesignerStrings.Designer_Props_Content, content.View, insert, FieldLayout.Caption(PlaceholderHint), size.View);
    }

    /// <summary>Hinweis zu Platzhaltern mit Beispiel in der Sprache der Oberfläche („{Name}“).</summary>
    internal static string PlaceholderHint =>
        Text(DesignerStrings.Designer_Props_PlaceholderHint, Template.Placeholder(DesignerStrings.Designer_Props_Name), "{{", "}}");

    // Text (B5): Text/PropertyPanel.Text.cs; Barcode (B6): Barcodes/PropertyPanel.Barcode.cs

    private NumberField Size(string label, Func<double> get, Action<double> set) =>
        Add(new NumberField(_context, label, NumberKind.Length, LabelValidator.MinSizeMm, LabelValidator.MaxSizeMm, () => get(), v => set(v!.Value)));

    // Bild: BuildImage steht in PropertyPanel.Images.cs (B7)

    // Variablen und Funktionen (B8): Data/PropertyPanel.Data.cs
}
