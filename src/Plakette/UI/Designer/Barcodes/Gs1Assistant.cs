// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// GS1-Assistent (Kapitel 14 OB-493 ff., DA-401 ff.): der Inhalt eines GS1-Barcodes als Liste von Datenbezeichnern
/// (Katalog mit Format) und Werten – je Wert fest oder aus einer Datenquelle (<c>{Name}</c>). Jede Zeile wird nach dem
/// Katalog geprüft (Länge, Prüfziffer, Datum, Zeichensatz 82), sobald der Wert keinen Platzhalter enthält. Schreibt den
/// Inhalt in Klammerschreibweise; GS1 Digital Link wandelt der Kodierer daraus die URI.
/// </summary>
internal static class Gs1Assistant
{
    /// <summary>Symbologien mit GS1-Element-Strings als Inhalt.</summary>
    public static bool Applies(Symbology symbology) => symbology is Symbology.Gs1_128 or Symbology.Gs1DataMatrix or Symbology.Gs1QrCode
        or Symbology.Gs1DigitalLinkQr or Symbology.Gs1DigitalLinkDataMatrix or Symbology.Gs1DataBarExpandedStacked or Symbology.Gs1DataBar;

    /// <summary>Anzeigename eines Datenbezeichners: „(01) GTIN · N14“.</summary>
    public static string AiLabel(Gs1Ai entry) => "(" + entry.Ai + ") " + entry.Title + " · " + entry.Format;

    public static void Build(PropertyPanel panel, BarcodeItem barcode)
    {
        var rows = new List<Control>();
        string content = barcode.Content ?? "";
        var elements = content.Length == 0 ? [] : Gs1.Parse(content)?.ToList();
        if (elements is null)
        {
            // Kein Element-String (z. B. eine Datenquelle oder eine URI): der Assistent baut den Inhalt neu auf
            rows.Add(FieldLayout.Caption(BarcodeStrings.Barcode_Gs1_NotBracketed));
            rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Gs1_Start, () =>
            {
                panel.Session.Edit(_ => barcode.Content = "(01)");
                panel.Context.RequestRebuild();
            }));
            panel.AppendCard(BarcodeStrings.Barcode_Card_Gs1, [.. rows]);
            return;
        }

        var choices = Gs1Catalog.All.Select(e => (AiLabel(e), e.Ai)).ToList();
        for (int i = 0; i < elements.Count; i++)
        {
            int index = i;
            var element = elements[i];
            var aiChoices = choices.Any(c => c.Ai == element.Ai) ? choices : [.. choices, ("(" + element.Ai + ")", element.Ai)];
            var ai = panel.AddField(new ChoiceField<string>(panel.Context, Text(BarcodeStrings.Barcode_Gs1_Ai, index + 1), aiChoices,
                () => Current(barcode, index)?.Ai ?? element.Ai, v => Replace(barcode, index, e => e with { Ai = v }), rebuild: true));
            var value = panel.AddField(new TextField(panel.Context, Text(BarcodeStrings.Barcode_Gs1_Value, index + 1), "gs1:" + barcode.Id + ":" + index,
                () => Current(barcode, index)?.Data ?? "", v =>
                {
                    if (v.Contains('(', StringComparison.Ordinal) || v.Contains(')', StringComparison.Ordinal)) return BarcodeStrings.Barcode_Gs1_ValueBrackets;
                    Replace(barcode, index, e => e with { Data = v });
                    return null;
                }));
            var check = panel.AddField(new InfoField(() => Check(Current(barcode, index)), error: true));
            rows.Add(ai.View);
            rows.Add(value.View);
            rows.Add(SourceButton(panel, barcode, index));
            rows.Add(check.View);
            rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Gs1_Remove, () =>
            {
                panel.Session.Edit(_ =>
                {
                    var list = Gs1.Parse(barcode.Content ?? "")?.ToList() ?? [];
                    if (index < list.Count) list.RemoveAt(index);
                    barcode.Content = Gs1.Format(list);
                });
                panel.Context.RequestRebuild();
            }));
        }
        rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Gs1_Add, () =>
        {
            panel.Session.Edit(_ =>
            {
                var list = Gs1.Parse(barcode.Content ?? "")?.ToList() ?? [];
                list.Add(new Gs1ElementValue(list.Count == 0 ? "01" : "10", ""));
                barcode.Content = Gs1.Format(list);
            });
            panel.Context.RequestRebuild();
        }));
        rows.Add(FieldLayout.Caption(Text(BarcodeStrings.Barcode_Gs1_Hint, Template.Placeholder(DesignerStrings.Designer_Props_Name))));
        panel.AppendCard(BarcodeStrings.Barcode_Card_Gs1, [.. rows]);
    }

    /// <summary>Prüfung einer Zeile nach dem Katalog; mit Platzhalter erst beim Druck.</summary>
    internal static string? Check(Gs1ElementValue? element)
    {
        if (element is not { } e) return null;
        if (e.Data.Contains('{', StringComparison.Ordinal)) return null;
        if (e.Data.Length == 0) return Text(DesignerStrings.Barcode_Gs1_EmptyData, e.Ai);
        if (Gs1Catalog.Find(e.Ai) is null) return Text(DesignerStrings.Barcode_Gs1_UnknownAi, e.Ai);
        return Gs1.ValidateElement(e.Ai, e.Data) ?? Gs1.Validate("(" + e.Ai + ")" + e.Data);
    }

    private static Gs1ElementValue? Current(BarcodeItem barcode, int index)
    {
        var list = Gs1.Parse(barcode.Content ?? "");
        return list is not null && index < list.Count ? list[index] : null;
    }

    private static void Replace(BarcodeItem barcode, int index, Func<Gs1ElementValue, Gs1ElementValue> change)
    {
        var list = Gs1.Parse(barcode.Content ?? "")?.ToList() ?? [];
        if (index >= list.Count) return;
        list[index] = change(list[index]);
        barcode.Content = Gs1.Format(list);
    }

    /// <summary>Knopf „Datenquelle“: setzt den Wert der Zeile auf <c>{Name}</c> einer Variablen oder Funktion.</summary>
    private static DropDownButton SourceButton(PropertyPanel panel, BarcodeItem barcode, int index)
    {
        var menu = new MenuFlyout();
        var label = panel.Session.CurrentLabel;
        var names = label.Variables.Select(v => v.Name).Concat(label.Functions.Select(f => f.Name)).Where(n => !string.IsNullOrEmpty(n)).ToList();
        foreach (var name in names)
        {
            var entry = new MenuItem { Header = name };
            entry.Click += (_, _) =>
            {
                panel.Session.Edit(_ => Replace(barcode, index, e => e with { Data = Template.Placeholder(name) }));
                panel.Refresh();
            };
            menu.Items.Add(entry);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = DesignerStrings.Designer_Props_NoVariables, IsEnabled = false });
        var button = new DropDownButton
        {
            Content = new TextBlock { Text = BarcodeStrings.Barcode_Gs1_Source, TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis },
            Flyout = menu,
            Margin = new Thickness(0, 0, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        Avalonia.Automation.AutomationProperties.SetName(button, BarcodeStrings.Barcode_Gs1_Source);
        return button;
    }

    private static string Text(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
