// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Resources;

namespace Plakette.UI.Printers;

/// <summary>
/// Spezifikation 0.3 §7 C14: Auswahl des Bandes für das Testetikett eines Druckers mit Brother P-touch-Raster. Die Sprache
/// meldet keinen Status zurück (<c>Query = false</c>), und ob der Drucker ein anderes als das im Auftrag genannte Band
/// ablehnt, ist an Hardware noch nicht geprüft; deshalb wählt der Benutzer das eingelegte Band, und das Testetikett wird
/// dafür angelegt. Vorgewählt ist das Band der gemerkten geladenen Rolle (<see cref="PrinterDefinition.LoadedMedia"/>, wie beim
/// KI-Assistenten), ohne gemerkte Rolle 12 mm. Die Wahl gilt für die Karte und wird nicht gespeichert.
/// </summary>
public partial class PrinterCard
{
    private ComboBox _tapeBox = null!;
    private StackPanel _tapeRow = null!;
    private double? _tapeLoaded;

    /// <summary>Die Auswahl des Bandes für das Testetikett (Tests).</summary>
    internal ComboBox TestTapeBox => _tapeBox;

    /// <summary>Die Zeile mit der Auswahl des Bandes (Tests).</summary>
    internal Control TestTapeRow => _tapeRow;

    /// <summary>
    /// Die gewählte Bandbreite für das Testetikett in mm; null, wenn der Drucker kein Brother P-touch-Raster spricht (dann
    /// gibt es kein Band).
    /// </summary>
    internal double? TestTapeMm => _tapeRow.IsVisible && _tapeBox.SelectedItem is ComboBoxItem { Tag: double mm } ? mm : null;

    /// <summary>Baut die Auswahl der Bänder (<see cref="BrotherPtMedia.Offered"/>) und setzt sie vor „Testetikett drucken“.</summary>
    private void BuildTestTape()
    {
        _tapeBox = new ComboBox { Width = 150 };
        foreach (var tape in BrotherPtMedia.Offered) _tapeBox.Items.Add(new ComboBoxItem { Content = tape.DisplayName, Tag = tape.NominalMm });
        _tapeBox.SelectedItem = _tapeBox.Items.OfType<ComboBoxItem>().First(i => (double)i.Tag! == BrotherPtMedia.TestLabelTapeMm);
        _tapeBox.SelectionChanged += (_, _) => ShowTestTip();
        Avalonia.Automation.AutomationProperties.SetName(_tapeBox, PtRasterStrings.PtRaster_Ui_TestTape);
        ToolTip.SetTip(_tapeBox, PtRasterStrings.PtRaster_Ui_TestTapeTip);
        _tapeRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 0, 8, 6),
            IsVisible = false,
            Children =
            {
                new TextBlock
                {
                    Text = PtRasterStrings.PtRaster_Ui_TestTape, Classes = { "caption" }, FontSize = 13,
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0, 8, 0),
                },
                _tapeBox,
            },
        };
        // Direkt vor den Knopf „Testetikett drucken“, in dieselbe Zeile
        if (TestButton.Parent is Panel panel) panel.Children.Insert(panel.Children.IndexOf(TestButton), _tapeRow);
    }

    /// <summary>Zeigt die Auswahl nur bei Brother P-touch-Raster, solange der Drucker druckt (<paramref name="prints"/>).</summary>
    private void ShowTestTape(PrinterDefinition printer, bool prints)
    {
        _tapeRow.IsVisible = prints && PrinterLanguages.Fixed(printer) == PrinterLanguage.BrotherPt;
        // Eine neu gemerkte Rolle wählt ihr Band vor (dasselbe Band wie beim KI-Assistenten)
        double? loaded = _tapeRow.IsVisible && printer.LoadedMedia?.WidthMm is { } width ? BrotherPtMedia.TestLabelTape(width).NominalMm : null;
        if (loaded != _tapeLoaded)
        {
            _tapeLoaded = loaded;
            double tape = loaded ?? BrotherPtMedia.TestLabelTapeMm;
            _tapeBox.SelectedItem = _tapeBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (double)i.Tag! == tape) ?? _tapeBox.SelectedItem;
        }
        ShowTestTip();
    }

    /// <summary>Bei P-touch nennt der Tipp des Knopfs Band, Länge und die 180 dpi des Kopfs statt 50 × 25 mm.</summary>
    private void ShowTestTip()
    {
        if (TestTapeMm is not { } mm) return;
        var tip = string.Format(CultureInfo.CurrentCulture, PtRasterStrings.PtRaster_Ui_TestTip,
            BrotherPtMedia.Mm(BrotherPtMedia.TestLabelLength(BrotherPtMedia.TestLabelTape(mm))), BrotherPtMedia.TestLabelTape(mm).DisplayName, BrotherPtMedia.Dpi);
        ToolTip.SetTip(TestButton, tip);
        Avalonia.Automation.AutomationProperties.SetName(TestButton, tip);
    }
}
