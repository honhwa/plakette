// SPDX-License-Identifier: MIT
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Plakette.Core.Data;
using Plakette.Core.Devices;
using Plakette.Core.Devices.Serial;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.Languages;
using Plakette.Core.Printing.Languages.Raster;
using Plakette.Core.Resources;
using Plakette.UI.Devices;

namespace Plakette.UI.Designer;

/// <summary>
/// B17: Karten der Druckwege im Designer – Druckersprache und Grafikmodus des Etiketts, Bogen und Seitenlayout für
/// Systemdrucker, doppelseitiger Druck, Treibereinstellungen des Etiketts; serielle Eingabe einer Variablen.
/// </summary>
internal sealed partial class PropertyPanel
{
    /// <summary>Serielle Ports für „Jetzt lesen“ (Tests: Simulator).</summary>
    internal static ISerialPorts SerialPorts { get; set; } = SystemSerialPorts.Instance;

    private void BuildDevice(LabelDocument document)
    {
        var setup = _session.Setup;
        PrinterBinding Binding() => setup.Printer ??= new PrinterBinding();
        var language = Add(new ChoiceField<PrinterLanguage>(_context, DeviceStrings.Device_Ui_LabelLanguage, DeviceUi.LanguageChoices(),
            () => setup.Printer?.Language ?? PrinterLanguage.Zpl, v => Binding().Language = v, rebuild: true));
        var graphic = Add(new CheckField(_context, DeviceStrings.Device_Ui_WholeLabelAsGraphic, () => setup.Printer?.WholeLabelAsGraphic == true,
            v => Binding().WholeLabelAsGraphic = v));
        var rows = new List<Control> { language.View, graphic.View, FieldLayout.Caption(DeviceStrings.Device_Ui_WholeLabelAsGraphicHint) };
        var driver = new Button { Content = DeviceStrings.Device_Ui_DriverSettings, Margin = new Thickness(0, 6, 0, 0) };
        ToolTip.SetTip(driver, DeviceStrings.Device_Ui_DriverSettingsTip);
        driver.Click += (_, _) => Ui.Run(_session.State, () => DriverSettingsAsync(setup), DeviceStrings.Device_Ui_DriverSettings);
        rows.Add(driver);
        if (setup.Printer?.DriverData is { Length: > 0 } && setup.Printer.DriverDataFormat is DriverDataFormats.WindowsDevMode or DriverDataFormats.CupsOptions)
        {
            rows.Add(FieldLayout.Caption(DeviceUi.Format(DeviceStrings.Device_Ui_DriverSettingsStored, setup.Printer.DriverName ?? setup.Printer.PrinterName ?? "")));
            var clear = new Button { Content = DeviceStrings.Device_Ui_DriverSettingsClear, Margin = new Thickness(0, 4, 0, 0) };
            clear.Click += (_, _) =>
            {
                _session.Edit(_ =>
                {
                    setup.Printer!.DriverData = null;
                    setup.Printer.DriverDataFormat = null;
                });
                RequestRebuild();
            };
            rows.Add(clear);
        }
        AddCard(DeviceStrings.Device_Ui_PrintPathCard, rows.ToArray());

        // Bogen und Seitenlayout (Systemdrucker, PDF)
        var paper = setup.Paper;
        var layout = setup.Layout;
        var kind = Add(new ChoiceField<PaperKind>(_context, DeviceStrings.Device_Ui_PaperKind,
            [(DeviceStrings.Device_Ui_PaperRoll, PaperKind.Roll), (DeviceStrings.Device_Ui_PaperSheet, PaperKind.Sheet)],
            () => paper.Kind, v => paper.Kind = v, rebuild: true));
        var sheetRows = new List<Control> { kind.View };
        if (paper.Kind == PaperKind.Sheet)
        {
            var formats = new List<(string, string?)> { (DeviceStrings.Device_Ui_PaperCustom, null) };
            formats.AddRange(SheetComposer.Formats.Keys.Select(k => (k, (string?)k)));
            var format = Add(new ChoiceField<string?>(_context, DeviceStrings.Device_Ui_PaperFormat, formats, () => paper.FormatName, v =>
            {
                paper.FormatName = v;
                if (v is not null && SheetComposer.Formats.TryGetValue(v, out var size)) (paper.WidthMm, paper.HeightMm) = (size.Width, size.Height);
            }, rebuild: true));
            var width = Add(new NumberField(_context, DeviceStrings.Device_Ui_PaperWidth, NumberKind.Length, 10, 2000, () => paper.WidthMm, v => paper.WidthMm = v, optional: true));
            var height = Add(new NumberField(_context, DeviceStrings.Device_Ui_PaperHeight, NumberKind.Length, 10, 2000, () => paper.HeightMm, v => paper.HeightMm = v, optional: true));
            var orientation = Add(new ChoiceField<PaperOrientation>(_context, DeviceStrings.Device_Ui_Orientation,
                [(DeviceStrings.Device_Ui_Portrait, PaperOrientation.Portrait), (DeviceStrings.Device_Ui_Landscape, PaperOrientation.Landscape)],
                () => paper.Orientation, v => paper.Orientation = v));
            var borderless = Add(new CheckField(_context, DeviceStrings.Device_Ui_Borderless, () => paper.Borderless, v => paper.Borderless = v));
            var media = Add(new TextField(_context, DeviceStrings.Device_Ui_MediaType, "media-type", () => paper.EpsonMediaType ?? "",
                v => { paper.EpsonMediaType = v.Trim().Length == 0 ? null : v.Trim(); return null; }, live: false, placeholder: DeviceStrings.Device_Ui_DriverDefault));
            sheetRows.AddRange([format.View, FieldLayout.Pair(width.View, height.View), orientation.View, borderless.View, media.View]);
        }
        var columns = Add(new IntegerField(_context, DeviceStrings.Device_Ui_Columns, 1, 100, () => layout.Columns, v => { layout.Columns = (int)(v ?? 1); return null; }));
        var lines = Add(new IntegerField(_context, DeviceStrings.Device_Ui_Rows, 1, 100, () => layout.Rows, v => { layout.Rows = (int)(v ?? 1); return null; }));
        var gapX = Add(new NumberField(_context, DeviceStrings.Device_Ui_GapX, NumberKind.Length, 0, 500, () => layout.HorizontalGapMm, v => layout.HorizontalGapMm = v ?? 0));
        var gapY = Add(new NumberField(_context, DeviceStrings.Device_Ui_GapY, NumberKind.Length, 0, 500, () => layout.VerticalGapMm, v => layout.VerticalGapMm = v ?? 0));
        var left = Add(new NumberField(_context, DeviceStrings.Device_Ui_MarginLeft, NumberKind.Length, 0, 500, () => layout.MarginLeftMm, v => layout.MarginLeftMm = v ?? 0));
        var top = Add(new NumberField(_context, DeviceStrings.Device_Ui_MarginTop, NumberKind.Length, 0, 500, () => layout.MarginTopMm, v => layout.MarginTopMm = v ?? 0));
        var right = Add(new NumberField(_context, DeviceStrings.Device_Ui_MarginRight, NumberKind.Length, 0, 500, () => layout.MarginRightMm, v => layout.MarginRightMm = v ?? 0));
        var bottom = Add(new NumberField(_context, DeviceStrings.Device_Ui_MarginBottom, NumberKind.Length, 0, 500, () => layout.MarginBottomMm, v => layout.MarginBottomMm = v ?? 0));
        var order = Add(new ChoiceField<LayoutOrder>(_context, DeviceStrings.Device_Ui_Order,
            [(DeviceStrings.Device_Ui_OrderHorizontal, LayoutOrder.Horizontal), (DeviceStrings.Device_Ui_OrderVertical, LayoutOrder.Vertical)],
            () => layout.Order, v => layout.Order = v));
        var corner = Add(new ChoiceField<LayoutCorner>(_context, DeviceStrings.Device_Ui_StartCorner,
        [
            (DeviceStrings.Device_Ui_CornerTopLeft, LayoutCorner.TopLeft), (DeviceStrings.Device_Ui_CornerTopRight, LayoutCorner.TopRight),
            (DeviceStrings.Device_Ui_CornerBottomLeft, LayoutCorner.BottomLeft), (DeviceStrings.Device_Ui_CornerBottomRight, LayoutCorner.BottomRight),
        ], () => layout.StartCorner, v => layout.StartCorner = v));
        sheetRows.AddRange([FieldLayout.Pair(columns.View, lines.View), FieldLayout.Pair(gapX.View, gapY.View), FieldLayout.Pair(left.View, top.View),
            FieldLayout.Pair(right.View, bottom.View), order.View, corner.View]);
        var print = setup.Print;
        var duplex = Add(new ChoiceField<DuplexMode>(_context, DeviceStrings.Device_Ui_Duplex,
            [(DeviceStrings.Device_Ui_DuplexNone, DuplexMode.None), (DeviceStrings.Device_Ui_DuplexBoth, DuplexMode.Duplex), (DeviceStrings.Device_Ui_DuplexBack, DuplexMode.BackOnly)],
            () => print.Duplex, v => print.Duplex = v));
        var rotateBack = Add(new CheckField(_context, DeviceStrings.Device_Ui_RotateBack, () => print.RotateBack, v => print.RotateBack = v));
        sheetRows.AddRange([duplex.View, rotateBack.View, FieldLayout.Caption(DeviceStrings.Device_Ui_SheetHint)]);
        AddCard(DeviceStrings.Device_Ui_SheetCard, sheetRows.ToArray());
    }

    /// <summary>
    /// Treibereinstellungen für dieses Etikett (OB-088, OB-089, UI-883): Windows zeigt den Dialog des Treibers und speichert
    /// das Ergebnis (DEVMODE) im Etikett; CUPS zeigt die Treiberoptionen zur Auswahl. Gilt beim Rasterdruck an denselben Treiber.
    /// </summary>
    private async Task DriverSettingsAsync(LabelSetup setup)
    {
        var state = _session.State;
        if (state.ActivePrinter is not { Kind: PrinterKind.System } printer)
        {
            state.Report(NoticeKind.Warning, DeviceStrings.Device_Ui_DriverNeedsSystem);
            return;
        }
        if (state.Platform().Printers is not IPrinterDriverSettings driver)
        {
            state.Report(NoticeKind.Warning, DeviceUi.Format(DeviceStrings.Device_Ui_DriverUnavailable, printer.Name));
            return;
        }
        var info = driver.DriverInfo(printer.Address);
        string? data = null;
        if (driver.HasDialog)
        {
            byte[]? current = setup.Printer is { DriverDataFormat: DriverDataFormats.WindowsDevMode, DriverData: { } stored } ? TryBase64(stored) : null;
            var result = driver.ShowDialog(printer.Address, current, DeviceUi.OwnerHandle(this));
            if (result is null) return;
            data = Convert.ToBase64String(result);
        }
        else
        {
            var options = driver.Options(printer.Address);
            if (options.Count == 0)
            {
                state.Report(NoticeKind.Warning, DeviceUi.Format(DeviceStrings.Device_Ui_DriverUnavailable, printer.Name));
                return;
            }
            var chosen = await ChooseOptionsAsync(options, setup);
            if (chosen is null) return;
            data = chosen;
        }
        _session.Edit(_ =>
        {
            var binding = setup.Printer ??= new PrinterBinding();
            binding.DriverData = data;
            binding.DriverDataFormat = driver.DriverDataFormat;
            binding.DriverName = info?.DriverName;
            binding.PrinterName = printer.Address;
        });
        RequestRebuild();
    }

    /// <summary>Treiberoptionen (CUPS) zur Auswahl; Base64 der gewählten „name=wert“-Zeilen oder null.</summary>
    private async Task<string?> ChooseOptionsAsync(IReadOnlyList<DriverOption> options, LabelSetup setup)
    {
        var stored = new Dictionary<string, string>(StringComparer.Ordinal);
        if (setup.Printer is { DriverDataFormat: DriverDataFormats.CupsOptions, DriverData: { } data } && TryBase64(data) is { } bytes)
            foreach (var line in Encoding.UTF8.GetString(bytes).Split('\n'))
                if (line.Split('=', 2) is [var key, var value]) stored[key] = value;
        var panel = new StackPanel();
        var boxes = new List<(DriverOption Option, ComboBox Box)>();
        foreach (var option in options)
        {
            var box = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch };
            foreach (var choice in option.Choices) box.Items.Add(new ComboBoxItem { Content = choice.Label, Tag = choice.Value });
            var current = stored.GetValueOrDefault(option.Key, option.Current);
            box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag! == current);
            panel.Children.Add(DeviceUi.Caption(option.Label));
            panel.Children.Add(box);
            boxes.Add((option, box));
        }
        var scroll = new ScrollViewer { Content = panel, MaxHeight = 480 };
        if (!await DeviceUi.ShowAsync(this, DeviceStrings.Device_Ui_DriverSettings, scroll, DeviceStrings.Device_Ui_Apply)) return null;
        var lines = boxes.Where(b => b.Box.SelectedItem is ComboBoxItem { Tag: string v } && v != b.Option.Current)
            .Select(b => new KeyValuePair<string, string>(b.Option.Key, (string)((ComboBoxItem)b.Box.SelectedItem!).Tag!));
        return Convert.ToBase64String(Encoding.UTF8.GetBytes(string.Join("\n", lines.Select(l => l.Key + "=" + l.Value))));
    }

    private static byte[]? TryBase64(string text)
    {
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }

    // ================= Serielle Eingabe =================

    /// <summary>Serielle Eingabe einer Variablen (DR-424 … DR-444, UI-916, UI-1020): Port, Empfang, Ausschnitt, Probelesen.</summary>
    private void BuildSerialInput(PromptVariable prompt)
    {
        var enabled = Add(new CheckField(_context, DeviceStrings.Device_Ui_SerialEnabled, () => prompt.SerialInput is not null,
            v => prompt.SerialInput = v ? prompt.SerialInput ?? new SerialInputSettings() : null, rebuild: true));
        var rows = new List<Control> { enabled.View, FieldLayout.Caption(DeviceStrings.Device_Ui_SerialHint) };
        if (prompt.SerialInput is { } serial)
        {
            var port = serial.Port ??= new SerialPortSettings();
            var name = InputText(DeviceStrings.Device_Ui_SerialPort, "serial-port", () => port.PortName, v => port.PortName = v ?? "", live: false, nullIfEmpty: false,
                placeholder: string.Join(", ", SafePorts()));
            var baud = Add(new IntegerField(_context, DeviceStrings.Device_Ui_SerialBaud, SerialPortSettings.MinBaudRate, SerialPortSettings.MaxBaudRate,
                () => port.BaudRate, v => { port.BaudRate = (int)(v ?? 9600); return null; }));
            var bits = Add(new ChoiceField<int>(_context, DeviceStrings.Device_Ui_SerialDataBits, [("5", 5), ("6", 6), ("7", 7), ("8", 8)], () => port.DataBits, v => port.DataBits = v));
            var parity = Add(new ChoiceField<SerialParity>(_context, DeviceStrings.Device_Ui_SerialParity,
            [
                (DeviceStrings.Device_Ui_ParityNone, SerialParity.None), (DeviceStrings.Device_Ui_ParityOdd, SerialParity.Odd),
                (DeviceStrings.Device_Ui_ParityEven, SerialParity.Even), (DeviceStrings.Device_Ui_ParityMark, SerialParity.Mark),
                (DeviceStrings.Device_Ui_ParitySpace, SerialParity.Space),
            ], () => port.Parity, v => port.Parity = v));
            var stop = Add(new ChoiceField<SerialStopBits>(_context, DeviceStrings.Device_Ui_SerialStopBits,
                [("1", SerialStopBits.One), ("1,5", SerialStopBits.OnePointFive), ("2", SerialStopBits.Two)], () => port.StopBits, v => port.StopBits = v));
            var handshake = Add(new ChoiceField<SerialHandshake>(_context, DeviceStrings.Device_Ui_SerialHandshake,
            [
                (DeviceStrings.Device_Ui_HandshakeNone, SerialHandshake.None), (DeviceStrings.Device_Ui_HandshakeSoftware, SerialHandshake.XOnXOff),
                (DeviceStrings.Device_Ui_HandshakeHardware, SerialHandshake.RequestToSend), (DeviceStrings.Device_Ui_HandshakeBoth, SerialHandshake.RequestToSendXOnXOff),
            ], () => port.Handshake, v => port.Handshake = v));
            var ignore = Add(new CheckField(_context, DeviceStrings.Device_Ui_SerialIgnorePort, () => port.IgnorePortSettings, v => port.IgnorePortSettings = v));
            var atPrint = Add(new CheckField(_context, DeviceStrings.Device_Ui_SerialReadAtPrint, () => serial.ReadAtPrint, v => serial.ReadAtPrint = v));
            var init = InputText(DeviceStrings.Device_Ui_SerialInit, "serial-init", () => serial.InitData, v => serial.InitData = v);
            var poll = InputText(DeviceStrings.Device_Ui_SerialPoll, "serial-poll", () => serial.PollData, v => serial.PollData = v, placeholder: "W<CR>");
            var pollInterval = Integer(DeviceStrings.Device_Ui_SerialPollInterval, 10, SerialInputSettings.MaxTimeoutMs, () => serial.PollIntervalMs, v => serial.PollIntervalMs = (int?)v, optional: true);
            var start = InputText(DeviceStrings.Device_Ui_SerialStart, "serial-start", () => serial.StartText, v => serial.StartText = v);
            var stopText = InputText(DeviceStrings.Device_Ui_SerialStop, "serial-stop", () => serial.StopText, v => serial.StopText = v);
            var end = InputText(DeviceStrings.Device_Ui_SerialEnd, "serial-end", () => serial.EndText, v => serial.EndText = v, placeholder: "<CR><LF>");
            var includeEnd = Add(new CheckField(_context, DeviceStrings.Device_Ui_SerialIncludeEnd, () => serial.IncludeEndText, v => serial.IncludeEndText = v));
            var count = Integer(DeviceStrings.Device_Ui_SerialCount, 1, SerialInputSettings.MaxCharacters, () => serial.CharacterCount, v => serial.CharacterCount = (int?)v, optional: true);
            var idle = Integer(DeviceStrings.Device_Ui_SerialIdle, 1, SerialInputSettings.MaxTimeoutMs, () => serial.IdleMs, v => serial.IdleMs = (int?)v, optional: true);
            var timeout = Integer(DeviceStrings.Device_Ui_SerialTimeout, 1, SerialInputSettings.MaxTimeoutMs, () => serial.TimeoutMs, v => serial.TimeoutMs = (int)(v ?? 5000));
            var from = Integer(DeviceStrings.Device_Ui_SerialFilterStart, 1, SerialInputSettings.MaxCharacters, () => serial.FilterStart, v => serial.FilterStart = (int?)v, optional: true);
            var to = Integer(DeviceStrings.Device_Ui_SerialFilterEnd, 1, SerialInputSettings.MaxCharacters, () => serial.FilterEnd, v => serial.FilterEnd = (int?)v, optional: true);
            var trim = Add(new CheckField(_context, DeviceStrings.Device_Ui_SerialTrim, () => serial.Trim, v => serial.Trim = v));
            var result = new TextBlock { Classes = { "caption" }, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) };
            var test = new Button { Content = DeviceStrings.Device_Ui_SerialTest, Margin = new Thickness(0, 6, 0, 0) };
            test.Click += (_, _) => Ui.Run(_session.State, async () =>
            {
                try
                {
                    var read = await SerialReader.ReadAsync(SerialPorts, serial, CancellationToken.None);
                    result.Text = DeviceUi.Format(DeviceStrings.Device_Ui_SerialTestResult, read.Value, SpecialCharacters.Encode(read.Received));
                }
                catch (IOException ex)
                {
                    result.Text = ex.Message;
                }
            }, DeviceStrings.Device_Ui_SerialTest);
            rows.AddRange([name.View, FieldLayout.Pair(baud.View, bits.View), FieldLayout.Pair(parity.View, stop.View), handshake.View, ignore.View, atPrint.View,
                FieldLayout.Caption(DeviceStrings.Device_Ui_SerialReceive), init.View, FieldLayout.Pair(poll.View, pollInterval.View), FieldLayout.Pair(start.View, stopText.View),
                end.View, includeEnd.View, FieldLayout.Pair(count.View, idle.View), timeout.View, FieldLayout.Pair(from.View, to.View), trim.View, test, result]);
        }
        AddCard(DeviceStrings.Device_Ui_SerialCard, rows.ToArray());
    }

    private static IReadOnlyList<string> SafePorts()
    {
        try
        {
            return SerialPorts.Names();
        }
        catch (Exception ex) when (ex is IOException or PlatformNotSupportedException or UnauthorizedAccessException)
        {
            return [];
        }
    }
}
