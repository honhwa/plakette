// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Plakette.Core.Devices;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.UI.PrinterUx;

namespace Plakette.UI.Printers;

/// <summary>
/// Spezifikation 0.3 §7 C15 Nr. 3: Die Karte zeigt das Symbol der Druckerart (statt nur der Anschlussart), darunter deutlich
/// Familie, Druckerart und Material. Die bisherigen Angaben und Funktionen der Karte bleiben. C16c: Ein Abzeichen am Symbol
/// zeigt den Anschluss (USB/Warteschlange, Netzwerk, Datei, Seriell); eine Druckergruppe hat ein eigenes Symbol.
/// </summary>
public partial class PrinterCard
{
    private readonly TextBlock _familyName = new() { FontWeight = FontWeight.SemiBold, FontSize = 13, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _familyDetail = new() { FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _familyLine = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 8, 0, 0) };

    /// <summary>Die Familie des gezeigten Druckers; null = Druckergruppe oder unbekannte Sprache (Tests).</summary>
    internal PrinterFamily? Family { get; private set; }

    /// <summary>Familienname und Angaben unter dem Namen (Tests).</summary>
    internal string FamilyText => PrinterUxUi.Join(_familyName.Text, _familyDetail.Text);

    private void BuildFamily()
    {
        _familyDetail.Classes.Add("caption");
        _familyDetail.Margin = new Thickness(8, 0, 0, 0);
        _familyLine.Children.Add(_familyName);
        _familyLine.Children.Add(_familyDetail);
        if (TargetText.Parent is StackPanel stack) stack.Children.Insert(stack.Children.IndexOf(TargetText), _familyLine);
    }

    /// <summary>Der Anschluss im Abzeichen am Symbol; <see cref="ConnectionKinds.None"/> = keins (Tests).</summary>
    internal ConnectionKinds ShownConnection { get; private set; }

    /// <summary>Symbol der Druckerart im Kreis mit Abzeichen des Anschlusses, Familie, Druckerart und Material.</summary>
    private void ShowFamily(PrinterDefinition printer, bool isDefault)
    {
        Family = PrinterFamilies.ForPrinter(printer);
        string brush = isDefault ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush";
        string accent = isDefault ? brush : DeviceIcons.AccentBrush;
        ShownConnection = ConnectionKinds.None;
        if (printer.Kind == PrinterKind.Group)
        {
            // Druckergruppe: eigenes Symbol (zwei Drucker), keine Familienzeile (die Karte zeigt die Gruppe wie bisher)
            var group = DeviceIcons.Create(DeviceIcons.Group, 22, brush, accent);
            Avalonia.Automation.AutomationProperties.SetName(group, PrinterSetup.Summary(printer));
            KindCircle.Child = group;
            _familyName.Text = "";
            _familyDetail.Text = "";
            ToolTip.SetTip(KindCircle, PrinterSetup.Summary(printer));
        }
        else if (Family is { } family)
        {
            ShownConnection = DeviceIcons.ConnectionOf(printer.Kind);
            KindCircle.Child = new Panel
            {
                Children =
                {
                    DeviceIcons.Create(family.Type, 22, brush, accent),
                    DeviceIcons.Badge(ShownConnection, 18),
                },
            };
            _familyName.Text = family.DisplayName;
            _familyDetail.Text = PrinterUxUi.Join(family.TypeName, family.MediaName);
            ToolTip.SetTip(KindCircle, PrinterUxUi.Join(family.TypeName, PrinterSetup.Summary(printer)));
        }
        else
        {
            // Sprache einer neueren Plakette: das Symbol der Anschlussart wie bisher
            KindCircle.Child = KindGlyph;
            _familyName.Text = PrinterUxStrings.PrinterUx_Chip_Unknown;
            _familyDetail.Text = "";
            ToolTip.SetTip(KindCircle, null);
        }
        _familyLine.IsVisible = printer.Kind != PrinterKind.Group;
    }
}
