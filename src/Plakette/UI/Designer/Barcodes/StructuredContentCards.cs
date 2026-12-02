// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Plakette.Core.Barcodes.Symbologies;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Resources;

namespace Plakette.UI.Designer;

/// <summary>
/// Strukturierter Inhalt eines Barcodes (Kapitel 14 UI-316 … UI-318, UI-960 … UI-971, OB-499 … OB-540): Die Funktionen
/// HIBC, ANSI MH10.8.2, Transfer Data Syntax (ISO/IEC 15434), MaxiCode, Intelligent Mail und GS1 werden als Datenquelle
/// des Etiketts angelegt; der Barcode verwendet sie als <c>{Name}</c>. Ist der Inhalt genau eine solche Funktion, zeigt
/// eine Karte ihre Felder mit einer Vorschau des Ergebnisses. Ausgewertet werden die Funktionen von der Daten-Engine (B8).
/// </summary>
internal static class StructuredContentCards
{
    public static void Build(PropertyPanel panel, BarcodeItem barcode)
    {
        var label = panel.Session.CurrentLabel;
        var bound = BoundFunction(label, barcode.Content);
        switch (bound)
        {
            case HibcFunction hibc: Hibc(panel, hibc); return;
            case Mh10Function mh10: Mh10(panel, mh10); return;
            case TransferSyntaxFunction tds: TransferSyntax(panel, tds); return;
            case MaxiCodeFunction maxi: MaxiCode(panel, maxi); return;
            case IntelligentMailFunction imb: IntelligentMail(panel, imb); return;
            case Gs1Function gs1: Gs1Function(panel, gs1); return;
        }
        var rows = new List<Control>
        {
            FieldLayout.Caption(string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Structured_Hint, Template.Placeholder(DesignerStrings.Designer_Props_Name))),
        };
        bool twoD = Core.Barcodes.BarcodeEncoder.IsTwoDimensional(barcode.Symbology);
        bool gs1Type = Gs1Assistant.Applies(barcode.Symbology);
        if (gs1Type) rows.Add(Create(panel, barcode, BarcodeStrings.Barcode_Structured_Gs1, "GS1", () => new Gs1Function { Elements = [new Gs1Element { Ai = "01" }] }));
        if (!gs1Type && barcode.Symbology is Symbology.Code39 or Symbology.Code128 or Symbology.DataMatrix or Symbology.QrCode or Symbology.Pdf417 or Symbology.Aztec)
            rows.Add(Create(panel, barcode, BarcodeStrings.Barcode_Structured_Hibc, "HIBC", () => new HibcFunction()));
        if (twoD && !gs1Type)
        {
            rows.Add(Create(panel, barcode, BarcodeStrings.Barcode_Structured_Mh10, "MH10", () => new Mh10Function { Elements = [new Mh10Element { Identifier = "1P" }] }));
            rows.Add(Create(panel, barcode, BarcodeStrings.Barcode_Structured_Tds, "TDS",
                () => new TransferSyntaxFunction { Blocks = [new TransferSyntaxBlock { Format = TransferSyntaxFormat.Mh10, Elements = ["1P"] }] }));
        }
        if (barcode.Symbology == Symbology.MaxiCode)
            rows.Add(Create(panel, barcode, BarcodeStrings.Barcode_Structured_MaxiCode, "MaxiCode", () => new MaxiCodeFunction()));
        if (barcode.Symbology == Symbology.IntelligentMail)
            rows.Add(Create(panel, barcode, BarcodeStrings.Barcode_Structured_Imb, "IMB", () => new IntelligentMailFunction()));
        if (rows.Count > 1) panel.AppendCard(BarcodeStrings.Barcode_Card_Structured, [.. rows]);
    }

    /// <summary>Die Funktion, wenn der Inhalt genau ein Platzhalter auf eine Funktion des Etiketts ist.</summary>
    internal static DataFunction? BoundFunction(LabelDefinition label, string? content)
    {
        if (content is not { Length: > 2 } || content[0] != '{' || content[^1] != '}') return null;
        string name = content[1..^1];
        return label.Functions.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Freier Name im Namensraum der Datenquellen: „HIBC“, „HIBC2“ …</summary>
    internal static string FreeName(LabelDefinition label, string stem)
    {
        var used = new HashSet<string>(label.Variables.Select(v => v.Name).Concat(label.Functions.Select(f => f.Name)).Concat(label.Databases.Select(d => d.Name)),
            StringComparer.OrdinalIgnoreCase);
        if (!used.Contains(stem)) return stem;
        for (int i = 2; ; i++)
            if (!used.Contains(stem + i.ToString(CultureInfo.InvariantCulture))) return stem + i.ToString(CultureInfo.InvariantCulture);
    }

    private static Button Create(PropertyPanel panel, BarcodeItem barcode, string text, string stem, Func<DataFunction> create) =>
        PropertyPanel.CardButton(text, () =>
        {
            panel.Session.Edit(document =>
            {
                var function = create();
                function.Name = FreeName(document.PrimaryLabel, stem);
                document.PrimaryLabel.Functions.Add(function);
                barcode.Content = Template.Placeholder(function.Name);
            });
            panel.Context.RequestRebuild();
        });

    // ---------------- Felder ----------------

    private static Control TextRow(PropertyPanel panel, DataFunction function, string label, Func<string> get, Action<string> set) =>
        panel.AddField(new TextField(panel.Context, label, "fn:" + function.Name + ":" + label, get, v => { set(v); return null; })).View;

    private static Control CheckRow(PropertyPanel panel, string label, Func<bool> get, Action<bool> set, bool rebuild = false) =>
        panel.AddField(new CheckField(panel.Context, label, get, set, rebuild)).View;

    private static Control ChoiceRow<T>(PropertyPanel panel, string label, IReadOnlyList<(string, T)> choices, Func<T> get, Action<T> set, bool rebuild = false) =>
        panel.AddField(new ChoiceField<T>(panel.Context, label, choices, get, set, rebuild)).View;

    /// <summary>Vorschau des Ergebnisses (Platzhalter bleiben stehen) bzw. die Fehlermeldung.</summary>
    private static Control Preview(PropertyPanel panel, Func<string> compose)
    {
        string? Try(bool error)
        {
            try
            {
                string text = compose();
                return error ? null : string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Structured_Preview, Visible(text));
            }
            catch (FormatException ex)
            {
                return error ? ex.Message : null;
            }
        }
        var info = panel.AddField(new InfoField(() => Try(false)));
        var error = panel.AddField(new InfoField(() => Try(true), error: true));
        var stack = new StackPanel();
        stack.Children.Add(info.View);
        stack.Children.Add(error.View);
        return stack;
    }

    /// <summary>Steuerzeichen sichtbar: RS → ␞, GS → ␝, EOT → ␄.</summary>
    internal static string Visible(string text) =>
        text.Replace(StructuredContent.RecordSeparator, '␞').Replace(StructuredContent.GroupSeparator, '␝').Replace(StructuredContent.EndOfTransmission, '␄');

    private static string Name(DataFunction function, string title) => string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Structured_Card, title, function.Name);

    private static string Identity(string value) => value;

    // ---------------- HIBC ----------------

    private static void Hibc(PropertyPanel panel, HibcFunction f)
    {
        var rows = new List<Control>
        {
            ChoiceRow(panel, BarcodeStrings.Barcode_Hibc_Version, [(BarcodeStrings.Barcode_Hibc_VersionNone, HibcVersion.None), ("2.5", HibcVersion.V25), ("2.6", HibcVersion.V26)],
                () => f.Version, v => f.Version = v),
            ChoiceRow(panel, BarcodeStrings.Barcode_Hibc_Mode,
                [(BarcodeStrings.Barcode_Hibc_Primary, HibcMode.Primary), (BarcodeStrings.Barcode_Hibc_Secondary, HibcMode.Secondary),
                 (BarcodeStrings.Barcode_Hibc_Concatenated, HibcMode.Concatenated)], () => f.Mode, v => f.Mode = v, rebuild: true),
        };
        if (f.Mode != HibcMode.Secondary)
        {
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_LabelerField, () => f.LabelerId, v => f.LabelerId = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_ProductField, () => f.Product, v => f.Product = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_UnitField, () => f.UnitOfMeasure, v => f.UnitOfMeasure = v));
        }
        if (f.Mode != HibcMode.Primary)
        {
            rows.Add(ChoiceRow(panel, BarcodeStrings.Barcode_Hibc_SecondaryFormat,
            [
                (BarcodeStrings.Barcode_Hibc_FormatPlus, HibcSecondaryFormat.Plus),
                (BarcodeStrings.Barcode_Hibc_FormatDollar, HibcSecondaryFormat.PlusDollar),
                (BarcodeStrings.Barcode_Hibc_FormatDollarDollar, HibcSecondaryFormat.PlusDollarDollar),
                (BarcodeStrings.Barcode_Hibc_FormatDollarPlus, HibcSecondaryFormat.PlusDollarPlus),
                (BarcodeStrings.Barcode_Hibc_FormatDollarDollarPlus, HibcSecondaryFormat.PlusDollarDollarPlus),
            ], () => f.SecondaryFormat, v => f.SecondaryFormat = v));
            rows.Add(ChoiceRow(panel, BarcodeStrings.Barcode_Hibc_DateFormat,
            [
                (BarcodeStrings.Barcode_Date_Mmyy, HibcDateFormat.Mmyy), (BarcodeStrings.Barcode_Date_Mmddyy, HibcDateFormat.Mmddyy),
                (BarcodeStrings.Barcode_Date_Yymmdd, HibcDateFormat.Yymmdd), (BarcodeStrings.Barcode_Date_Yymmddhh, HibcDateFormat.Yymmddhh),
                (BarcodeStrings.Barcode_Date_Yyjjj, HibcDateFormat.Yyjjj), (BarcodeStrings.Barcode_Date_Yyjjjhh, HibcDateFormat.Yyjjjhh),
                (BarcodeStrings.Barcode_Date_Yyyymmdd, HibcDateFormat.Yyyymmdd),
            ], () => f.DateFormat, v => f.DateFormat = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_QuantityField, () => f.Quantity, v => f.Quantity = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_DateField, () => f.Date, v => f.Date = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_LotField, () => f.Lot, v => f.Lot = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_SerialField, () => f.Serial, v => f.Serial = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_ProductionField, () => f.ProductionDate, v => f.ProductionDate = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Hibc_PrimaryField, () => f.PrimaryFunction ?? "", v => f.PrimaryFunction = v.Length == 0 ? null : v));
        }
        rows.Add(Preview(panel, () => StructuredContent.Hibc(f, Identity)));
        panel.AppendCard(Name(f, "HIBC"), [.. rows]);
    }

    // ---------------- ANSI MH10.8.2 ----------------

    private static void Mh10(PropertyPanel panel, Mh10Function f)
    {
        var rows = new List<Control>
        {
            CheckRow(panel, BarcodeStrings.Barcode_Mh10_ShortTitles, () => f.UseShortTitles, v => f.UseShortTitles = v, rebuild: true),
        };
        var catalog = StructuredContent.Mh10Catalog.Select(e => (e.Identifier + " · " + (f.UseShortTitles ? e.ShortTitle : e.Title), e.Identifier)).ToList();
        for (int i = 0; i < f.Elements.Count; i++)
        {
            var element = f.Elements[i];
            var choices = catalog.Any(c => c.Identifier == element.Identifier) ? catalog : [.. catalog, (element.Identifier, element.Identifier)];
            rows.Add(ChoiceRow(panel, string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Mh10_Identifier_Field, i + 1), choices,
                () => element.Identifier, v => element.Identifier = v));
            rows.Add(TextRow(panel, f, string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Gs1_Value, i + 1), () => element.Value, v => element.Value = v));
            rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Gs1_Remove, () =>
            {
                panel.Session.Edit(_ => f.Elements.Remove(element));
                panel.Context.RequestRebuild();
            }));
        }
        rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Gs1_Add, () =>
        {
            panel.Session.Edit(_ => f.Elements.Add(new Mh10Element { Identifier = "Q" }));
            panel.Context.RequestRebuild();
        }));
        rows.Add(Preview(panel, () => StructuredContent.Mh10(f.Elements.Select(e => (e.Identifier, e.Value)))));
        panel.AppendCard(Name(f, "ANSI MH10.8.2"), [.. rows]);
    }

    // ---------------- ISO/IEC 15434 ----------------

    private static void TransferSyntax(PropertyPanel panel, TransferSyntaxFunction f)
    {
        var rows = new List<Control>();
        var formats = Enum.GetValues<TransferSyntaxFormat>().Select(v => (StructuredContent.FormatCode(v) + " · " + FormatLabel(v), v)).ToList();
        for (int i = 0; i < f.Blocks.Count; i++)
        {
            var block = f.Blocks[i];
            rows.Add(ChoiceRow(panel, string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Tds_Block, i + 1), formats, () => block.Format, v => block.Format = v, rebuild: true));
            if (block.Format is TransferSyntaxFormat.X12 or TransferSyntaxFormat.Edifact or TransferSyntaxFormat.Transportation or TransferSyntaxFormat.Cii)
            {
                rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Tds_Version + " " + (i + 1).ToString(CultureInfo.CurrentCulture), () => block.Version ?? "", v => block.Version = v.Length == 0 ? null : v));
                rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Tds_Release + " " + (i + 1).ToString(CultureInfo.CurrentCulture), () => block.Release ?? "", v => block.Release = v.Length == 0 ? null : v));
                rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Tds_Edition + " " + (i + 1).ToString(CultureInfo.CurrentCulture), () => block.Edition ?? "", v => block.Edition = v.Length == 0 ? null : v));
            }
            if (block.Format == TransferSyntaxFormat.Binary)
            {
                rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Tds_DataType + " " + (i + 1).ToString(CultureInfo.CurrentCulture), () => block.DataType ?? "", v => block.DataType = v.Length == 0 ? null : v));
                rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Tds_Compression + " " + (i + 1).ToString(CultureInfo.CurrentCulture), () => block.Compression ?? "", v => block.Compression = v.Length == 0 ? null : v));
                rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Tds_Bytes + " " + (i + 1).ToString(CultureInfo.CurrentCulture), () => block.Bytes ?? "", v => block.Bytes = v.Length == 0 ? null : v));
            }
            // Spalten-Editor: ein Datenelement je Zeile
            rows.Add(panel.AddField(new TextField(panel.Context, string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Tds_Elements, i + 1), "tds:" + f.Name + ":" + i,
                () => string.Join("\n", block.Elements), v => { block.Elements = [.. v.Split('\n')]; return null; }, multiline: true)).View);
            rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Tds_RemoveBlock, () =>
            {
                panel.Session.Edit(_ => f.Blocks.Remove(block));
                panel.Context.RequestRebuild();
            }));
        }
        rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Tds_AddBlock, () =>
        {
            panel.Session.Edit(_ => f.Blocks.Add(new TransferSyntaxBlock()));
            panel.Context.RequestRebuild();
        }));
        rows.Add(Preview(panel, () => StructuredContent.TransferSyntax(f.Blocks, Identity)));
        panel.AppendCard(Name(f, "ISO/IEC 15434"), [.. rows]);
    }

    /// <summary>Anzeigename eines Formats nach ISO/IEC 15434.</summary>
    internal static string FormatLabel(TransferSyntaxFormat format) => format switch
    {
        TransferSyntaxFormat.Transportation => BarcodeStrings.Barcode_TdsFormat_Transportation,
        TransferSyntaxFormat.CompleteEdi => BarcodeStrings.Barcode_TdsFormat_CompleteEdi,
        TransferSyntaxFormat.X12 => BarcodeStrings.Barcode_TdsFormat_X12,
        TransferSyntaxFormat.Edifact => BarcodeStrings.Barcode_TdsFormat_Edifact,
        TransferSyntaxFormat.Gs1 => BarcodeStrings.Barcode_TdsFormat_Gs1,
        TransferSyntaxFormat.Mh10 => BarcodeStrings.Barcode_TdsFormat_Mh10,
        TransferSyntaxFormat.FreeText => BarcodeStrings.Barcode_TdsFormat_FreeText,
        TransferSyntaxFormat.Cii => BarcodeStrings.Barcode_TdsFormat_Cii,
        TransferSyntaxFormat.Binary => BarcodeStrings.Barcode_TdsFormat_Binary,
        TransferSyntaxFormat.Reserved => BarcodeStrings.Barcode_TdsFormat_Reserved,
        TransferSyntaxFormat.Asn => BarcodeStrings.Barcode_TdsFormat_Asn,
        _ => BarcodeStrings.Barcode_TdsFormat_Tei,
    };

    // ---------------- MaxiCode ----------------

    private static void MaxiCode(PropertyPanel panel, MaxiCodeFunction f)
    {
        var rows = new List<Control>
        {
            ChoiceRow(panel, BarcodeStrings.Barcode_Props_MaxiCodeMode, Enumerable.Range(2, 5).Select(m => (m.ToString(CultureInfo.CurrentCulture), m)).ToList(),
                () => f.Mode, v => f.Mode = v),
            CheckRow(panel, BarcodeStrings.Barcode_Structured_Structured, () => f.Structured, v => f.Structured = v, rebuild: true),
        };
        if (f.Structured)
        {
            rows.Add(ChoiceRow(panel, BarcodeStrings.Barcode_Maxi_PostalType,
            [
                (BarcodeStrings.Barcode_Maxi_Postal5, MaxiCodePostalCode.Five), (BarcodeStrings.Barcode_Maxi_Postal9, MaxiCodePostalCode.Nine),
                (BarcodeStrings.Barcode_Maxi_Postal5or9, MaxiCodePostalCode.FiveOrNine), (BarcodeStrings.Barcode_Maxi_Postal5Plus4, MaxiCodePostalCode.FivePlusFour),
                (BarcodeStrings.Barcode_Maxi_Postal6, MaxiCodePostalCode.SixAlphanumeric),
            ], () => f.PostalCodeType, v => f.PostalCodeType = v));
            (string Label, Func<string> Get, Action<string> Set)[] fields =
            [
                (BarcodeStrings.Barcode_Maxi_Postal, () => f.PostalCode, v => f.PostalCode = v),
                (BarcodeStrings.Barcode_Maxi_PostalExtension, () => f.PostalCodeExtension, v => f.PostalCodeExtension = v),
                (BarcodeStrings.Barcode_Maxi_Country, () => f.CountryCode, v => f.CountryCode = v),
                (BarcodeStrings.Barcode_Maxi_Service, () => f.ServiceClass, v => f.ServiceClass = v),
                (BarcodeStrings.Barcode_Maxi_Header, () => f.TransportHeader, v => f.TransportHeader = v),
                (BarcodeStrings.Barcode_Maxi_Tracking, () => f.TrackingNumber, v => f.TrackingNumber = v),
                (BarcodeStrings.Barcode_Maxi_Scac, () => f.Scac, v => f.Scac = v),
                (BarcodeStrings.Barcode_Maxi_Account, () => f.AccountNumber, v => f.AccountNumber = v),
                (BarcodeStrings.Barcode_Maxi_PickupDay, () => f.PickupDay, v => f.PickupDay = v),
                (BarcodeStrings.Barcode_Maxi_ShipmentId, () => f.ShipmentId, v => f.ShipmentId = v),
                (BarcodeStrings.Barcode_Maxi_PackageOf, () => f.PackageOf, v => f.PackageOf = v),
                (BarcodeStrings.Barcode_Maxi_Weight, () => f.Weight, v => f.Weight = v),
                (BarcodeStrings.Barcode_Maxi_AddressValidation, () => f.AddressValidation, v => f.AddressValidation = v),
                (BarcodeStrings.Barcode_Maxi_Address, () => f.Address, v => f.Address = v),
                (BarcodeStrings.Barcode_Maxi_City, () => f.City, v => f.City = v),
                (BarcodeStrings.Barcode_Maxi_State, () => f.State, v => f.State = v),
            ];
            foreach (var (label, get, set) in fields) rows.Add(TextRow(panel, f, label, get, set));
            rows.Add(FieldLayout.Caption(BarcodeStrings.Barcode_Maxi_Rules));
        }
        else rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Structured_Unstructured, () => f.UnstructuredData, v => f.UnstructuredData = v));
        rows.Add(Preview(panel, () => StructuredContent.MaxiCode(f, Identity)));
        panel.AppendCard(Name(f, "MaxiCode"), [.. rows]);
    }

    // ---------------- Intelligent Mail ----------------

    private static void IntelligentMail(PropertyPanel panel, IntelligentMailFunction f)
    {
        var rows = new List<Control> { CheckRow(panel, BarcodeStrings.Barcode_Structured_Structured, () => f.Structured, v => f.Structured = v, rebuild: true) };
        if (f.Structured)
        {
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Imb_BarcodeId, () => f.BarcodeId, v => f.BarcodeId = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Imb_ServiceType, () => f.ServiceType, v => f.ServiceType = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Imb_MailerId, () => f.MailerId, v => f.MailerId = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Imb_Serial, () => f.SerialNumber, v => f.SerialNumber = v));
            rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Imb_Routing, () => f.RoutingCode, v => f.RoutingCode = v));
        }
        else rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Structured_Unstructured, () => f.UnstructuredData, v => f.UnstructuredData = v));
        rows.Add(Preview(panel, () => StructuredContent.IntelligentMail(f, Identity)));
        panel.AppendCard(Name(f, "Intelligent Mail"), [.. rows]);
    }

    // ---------------- GS1-Funktion ----------------

    private static void Gs1Function(PropertyPanel panel, Gs1Function f)
    {
        var rows = new List<Control>();
        var catalog = Gs1Catalog.All.Select(e => (Gs1Assistant.AiLabel(e), e.Ai)).ToList();
        for (int i = 0; i < f.Elements.Count; i++)
        {
            var element = f.Elements[i];
            var choices = catalog.Any(c => c.Ai == element.Ai) ? catalog : [.. catalog, ("(" + element.Ai + ")", element.Ai)];
            rows.Add(ChoiceRow(panel, string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Gs1_Ai, i + 1), choices, () => element.Ai, v => element.Ai = v));
            rows.Add(TextRow(panel, f, string.Format(CultureInfo.CurrentCulture, BarcodeStrings.Barcode_Gs1_Value, i + 1), () => element.Value, v => element.Value = v));
            rows.Add(CheckRow(panel, BarcodeStrings.Barcode_Gs1_AutoCheckDigit, () => element.AutoCheckDigit, v => element.AutoCheckDigit = v));
            rows.Add(panel.AddField(new NumberField(panel.Context, BarcodeStrings.Barcode_Gs1_Multiplier, NumberKind.Decimal, -1e9, 1e9,
                () => element.Multiplier is { } m ? (double)m : null, v => element.Multiplier = v is { } d ? (decimal)d : null, optional: true,
                placeholder: BarcodeStrings.Barcode_Gs1_NoMultiplier)).View);
            rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Gs1_Remove, () =>
            {
                panel.Session.Edit(_ => f.Elements.Remove(element));
                panel.Context.RequestRebuild();
            }));
        }
        rows.Add(PropertyPanel.CardButton(BarcodeStrings.Barcode_Gs1_Add, () =>
        {
            panel.Session.Edit(_ => f.Elements.Add(new Gs1Element { Ai = "10" }));
            panel.Context.RequestRebuild();
        }));
        rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Gs1_LeftBracket, () => f.LeftBracket, v => f.LeftBracket = v));
        rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Gs1_RightBracket, () => f.RightBracket, v => f.RightBracket = v));
        rows.Add(ChoiceRow(panel, BarcodeStrings.Barcode_Gs1_Output,
        [
            (BarcodeStrings.Barcode_Gs1_OutputBracketed, Gs1Output.Bracketed),
            (BarcodeStrings.Barcode_Gs1_OutputRaw, Gs1Output.Raw),
            (BarcodeStrings.Barcode_Gs1_OutputDigitalLink, Gs1Output.DigitalLink),
        ], () => f.Output, v => f.Output = v, rebuild: true));
        if (f.Output == Gs1Output.DigitalLink) rows.Add(TextRow(panel, f, BarcodeStrings.Barcode_Gs1_DigitalLinkBase, () => f.DigitalLinkBase, v => f.DigitalLinkBase = v));
        // Dieselbe Auswertung wie beim Druck (B8), Eingänge unverändert
        rows.Add(Preview(panel, () => FunctionAdapters.Evaluate(f, Identity)));
        panel.AppendCard(Name(f, "GS1"), [.. rows]);
    }
}
