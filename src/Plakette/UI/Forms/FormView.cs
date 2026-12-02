// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Plakette.Core.Data;
using Plakette.Core.Forms;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.UI.Printers;

namespace Plakette.UI.Forms;

/// <summary>
/// Ein laufendes Formular (Formular ausführen, Kapitel 14 FO-319 … FO-326): baut die Objekte als Bedienelemente an ihrer
/// Lage auf, verbindet sie in beide Richtungen mit den Variablen, löst die Ereignisse aus (Klick, Änderung, Fokus, Maus,
/// Tastenkürzel, Zeitgeber, Inaktivität, serielle Daten) und setzt die Wünsche der Laufzeit um (Meldungen, Rückfragen,
/// Dateiauswahl, Fokus, anderes Formular, Beenden). Läuft in einem eigenen Fenster (<see cref="FormRunnerWindow"/>) oder
/// eingebettet in eine Seite.
/// </summary>
internal sealed partial class FormView : UserControl, IFormHost
{
    private readonly AppState? _state;
    private readonly FormServices _services;
    private readonly FormActionPolicy _policy;
    private readonly Canvas _surface = new() { ClipToBounds = true };
    private readonly ScrollViewer _scroll = new() { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto };
    private readonly Border _busy = new() { IsVisible = false };
    private readonly Dictionary<string, Control> _controls = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<Action> _refreshers = [];
    private readonly List<(FormObject Object, string Key, FormModifiers Modifiers)> _shortcuts = [];
    private readonly Dictionary<string, string?> _errors = new(StringComparer.OrdinalIgnoreCase);
    private readonly DispatcherTimer _timer = new();
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly List<ISerialConnection> _serial = [];
    private DateTime _lastInput = DateTime.UtcNow;
    private bool _refreshing;
    private bool _closed;
    private FormObject? _progressObject;
    private Dictionary<string, string> _lastValues = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Für den XAML-Vorschauer nicht gedacht: eine leere Fläche.</summary>
    public FormView() : this(null, new FormServices(), FormActionPolicy.ConfirmAll)
    {
    }

    /// <summary>Ein Formular mit den Diensten und der Richtlinie (ohne App-Zustand in Tests).</summary>
    public FormView(AppState? state, FormServices services, FormActionPolicy policy)
    {
        _state = state;
        _services = services;
        _policy = policy;
        _scroll.Content = _surface;
        var progress = new ProgressBar { IsIndeterminate = true, Width = 240, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        _busy.Child = progress;
        _busy.Background = new SolidColorBrush(Color.FromArgb(0x40, 0x80, 0x80, 0x80));
        var root = new Grid();
        root.Children.Add(_scroll);
        root.Children.Add(_busy);
        Content = root;
        _scroll.SizeChanged += (_, _) => Arrange();
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, (_, _) => _lastInput = DateTime.UtcNow, RoutingStrategies.Tunnel);
        _timer.Tick += (_, _) => OnTimer();
        _clock.Tick += (_, _) => OnClock();
        DetachedFromVisualTree += (_, _) => StopTimers();
    }

    /// <summary>Die Sitzung; null, bis <see cref="OpenAsync"/> lief.</summary>
    public FormSession? Session { get; private set; }

    /// <summary>Die Bedienelemente je Objektkennung (Tests, Fokus).</summary>
    internal IReadOnlyDictionary<string, Control> Controls => _controls;

    /// <summary>Prüffehler je Objektkennung (FO-154; Tests).</summary>
    internal IReadOnlyDictionary<string, string?> Errors => _errors;

    /// <summary>Das Formular soll schließen (Beenden, Schließen-Knopf).</summary>
    public event Action? CloseRequested;

    /// <summary>Ein Formular wurde (neu) aufgebaut (Titel, Größe des Fensters).</summary>
    public event Action? Rebuilt;

    /// <summary>
    /// Öffnet die Datei mit einem Formular (null = Startformular): Sitzung anlegen, Werte von außen vorbelegen (FO-321),
    /// Formular öffnen (Ereignis „geladen“), dann Zeitgeber und serielle Empfänger starten (FO-312).
    /// </summary>
    public async Task OpenAsync(LabelDocument document, string? path, string? formId, IReadOnlyDictionary<string, string>? presets, bool trace = false)
    {
        Session?.Dispose();
        Session = new FormSession(document, path, this, _services, _policy) { Tracing = trace };
        Session.Values.Changed += (_, _) => Post(RefreshValues);
        foreach (var (name, value) in presets ?? new Dictionary<string, string>()) Session.Values.Set(name, value);
        await Session.OpenAsync(formId, remember: false, CancellationToken.None);
        await StartSerialAsync();
        _clock.Start();
    }

    /// <summary>Zeigt ein Formular im Designer (ohne Ereignisse, ohne Zeitgeber, nicht bedienbar).</summary>
    public void ShowDesign(LabelDocument document, string? path, FormDefinition form)
    {
        if (Session is null || !ReferenceEquals(Session.Document, document))
        {
            Session?.Dispose();
            Session = new FormSession(document, path, this, _services, _policy);
        }
        _closed = true;
        IsHitTestVisible = false;
        Focusable = false;
        Session.ShowForDesign(form);
        _timer.Stop();
    }

    /// <summary>Schließt das Formular: Ereignis „schließen“ (FO-313), Zeitgeber und Schnittstellen beenden.</summary>
    public async Task CloseAsync()
    {
        if (_closed || Session is null) return;
        _closed = true;
        StopTimers();
        try
        {
            await Session.CloseAsync(CancellationToken.None);
        }
        finally
        {
            foreach (var connection in _serial) connection.Dispose();
            _serial.Clear();
        }
    }

    private void StopTimers()
    {
        _timer.Stop();
        _clock.Stop();
    }

    private static void Post(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) action();
        else Dispatcher.UIThread.Post(action);
    }

    private static Task<T> OnUi<T>(Func<Task<T>> work) =>
        Dispatcher.UIThread.CheckAccess() ? work() : Dispatcher.UIThread.InvokeAsync(work);

    // ================= Aufbau =================

    /// <summary>Baut das laufende Formular neu auf.</summary>
    internal void Rebuild()
    {
        _surface.Children.Clear();
        _controls.Clear();
        _refreshers.Clear();
        _shortcuts.Clear();
        if (Session?.Current is not { } form) return;
        _surface.Background = FormUi.Brush(form.Get("backgroundColor")) ?? Brushes.Transparent;
        if (FormAccess.IsTrue(form.Get("showBackgroundImage")) && LoadImage(form.Get("backgroundImage"), form.Get("backgroundAsset")) is { } background)
        {
            _surface.Background = new ImageBrush(background)
            {
                Stretch = form.Get("backgroundStyle") switch { "fill" => Stretch.Fill, "uniform" => Stretch.Uniform, _ => Stretch.None },
                TileMode = form.Get("backgroundStyle") == "tile" ? TileMode.Tile : TileMode.None,
                DestinationRect = form.Get("backgroundStyle") == "tile"
                    ? new RelativeRect(0, 0, background.Size.Width, background.Size.Height, RelativeUnit.Absolute) : RelativeRect.Fill,
            };
        }
        TextOptions.SetTextRenderingMode(_surface, form.Get("textRendering") switch
        {
            "aliased" => TextRenderingMode.Alias,
            "antialiased" => TextRenderingMode.Antialias,
            "subpixel" => TextRenderingMode.SubpixelAntialias,
            _ => TextRenderingMode.Unspecified,
        });
        foreach (var obj in form.Objects) _surface.Children.Add(Build(obj));
        int interval = Math.Clamp(FormAccess.ToInt(form.Get("timerInterval"), 1000), 10, 3_600_000);
        _timer.Interval = TimeSpan.FromMilliseconds(interval);
        if (FormAccess.ActionsFor(form.Events, FormEvents.Timer).Count > 0 && !_closed) _timer.Start();
        else _timer.Stop();
        Arrange();
        RefreshValues();
        Rebuilt?.Invoke();
    }

    /// <summary>Ordnet die Objekte bei der aktuellen Größe an (relative Lage, Wachsen mit dem Fenster, Bildlaufleisten unter der Mindestgröße).</summary>
    private void Arrange()
    {
        if (Session?.Current is not { } form) return;
        double minW = FormAccess.ToDouble(form.Get("scrollMinWidth"), 400), minH = FormAccess.ToDouble(form.Get("scrollMinHeight"), 400);
        double width = Math.Max(_scroll.Bounds.Width > 0 ? _scroll.Bounds.Width : FormAccess.ToDouble(form.Get("width"), 800), minW);
        double height = Math.Max(_scroll.Bounds.Height > 0 ? _scroll.Bounds.Height : FormAccess.ToDouble(form.Get("height"), 600), minH);
        _surface.Width = width;
        _surface.Height = height;
        Place(form.Objects, FormAccess.ToDouble(form.Get("width"), 800), FormAccess.ToDouble(form.Get("height"), 600), width, height);
    }

    private void Place(IReadOnlyList<FormObject> objects, double designWidth, double designHeight, double width, double height)
    {
        var rects = FormLayout.Arrange(objects, designWidth, designHeight, width, height);
        foreach (var obj in objects)
        {
            if (!_controls.TryGetValue(obj.Id, out var control) || !rects.TryGetValue(obj.Id, out var rect)) continue;
            Canvas.SetLeft(control, rect.X);
            Canvas.SetTop(control, rect.Y);
            if (!(obj.Type == FormObjectTypes.Text && FormAccess.IsTrue(obj.Get("autoSize"))))
            {
                control.Width = rect.Width;
                control.Height = rect.Height;
            }
            if (obj.Type == FormObjectTypes.Group) Place(obj.Items, rect.Width, rect.Height, rect.Width, rect.Height);
        }
    }

    /// <summary>Lädt ein Bild aus einer eingebetteten Datei oder einem Pfad (relativ zur Datei); null, wenn es keins gibt.</summary>
    private Bitmap? LoadImage(string path, string asset)
    {
        try
        {
            if (asset.Length > 0 && Session is { } session && LabelAssets.Find(session.Document, asset) is { } embedded)
            {
                using var stream = new MemoryStream(Convert.FromBase64String(embedded.Data));
                return new Bitmap(stream);
            }
            if (path.Length == 0) return null;
            // Unter Linux/macOS bleibt „\\server\…“ wie geschrieben: ein anderer Rechner wie unter Windows (PathGuard)
            string full = Path.IsPathRooted(path) || Plakette.Core.Security.PathGuard.StaysAsWritten(path) || Session?.DocumentPath is not { } doc ? path : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(doc)) ?? "", path);
            // SEC-001: Bilder auf anderen Rechnern und Geräte nur nach dem Pfad-Wächter – vor jedem Zugriff
            if (Plakette.Core.Security.PathGuard.Denial(full) is { } denied)
            {
                System.Diagnostics.Trace.TraceWarning($"Plakette: Bild im Formular nicht geladen: {denied}");
                return null;
            }
            if (!File.Exists(full)) return null;
            using var file = File.OpenRead(full);
            return new Bitmap(file);
        }
        catch (Exception ex) when (ex is IOException or FormatException or ArgumentException or InvalidOperationException or NotSupportedException or UnauthorizedAccessException)
        {
            System.Diagnostics.Trace.TraceWarning($"Plakette: Bild im Formular nicht geladen: {ex.GetType().Name}");
            return null;
        }
    }

    // ================= Werte =================

    /// <summary>Werte in die Oberfläche übernehmen (nach Abläufen, Eingaben an anderer Stelle, extern geändert, FO-290/323/324).</summary>
    internal void RefreshValues()
    {
        if (Session is null) return;
        _refreshing = true;
        try
        {
            foreach (var refresh in _refreshers.ToArray()) refresh();
            if (Session.Current is { } form) ApplyConditions(form.AllObjects());
        }
        finally
        {
            _refreshing = false;
        }
        _lastValues = Session.Snapshot();
    }

    /// <summary>Wertet die Sichtbarkeit und Aktivierung mit Bedingung aus (FO-136, FO-144).</summary>
    private void ApplyConditions(IEnumerable<FormObject> objects)
    {
        foreach (var obj in objects)
        {
            if (!_controls.TryGetValue(obj.Id, out var control)) continue;
            control.IsVisible = FormAccess.IsTrue(obj.Get("visible")) && Matches(obj, "visible");
            control.IsEnabled = FormAccess.IsTrue(obj.Get("enabled")) && Matches(obj, "enabled");
        }
    }

    private bool Matches(FormObject obj, string prefix)
    {
        string variable = obj.Get(prefix + "Variable");
        if (variable.Length == 0 || Session is null) return true;
        string value = Session.Snapshot().GetValueOrDefault(variable) ?? "";
        string compare = Session.RenderOrRaw(obj.Get(prefix + "Value"));
        bool equal = string.Equals(value, compare, StringComparison.Ordinal);
        return obj.Get(prefix + "Operator") == "notEqual" ? !equal : equal;
    }

    /// <summary>Wert einer Variablen (leer, wenn es sie nicht gibt).</summary>
    internal string ValueOf(string variable) => variable.Length == 0 || Session is null ? "" : Session.Snapshot().GetValueOrDefault(variable) ?? "";

    /// <summary>Setzt eine Variable aus einem Bedienelement: Prüfung (Fehler am Objekt, FO-154), dann Ereignis „Änderung“.</summary>
    internal async Task SetFromUiAsync(FormObject obj, string value, bool raiseChange = true)
    {
        if (_refreshing || Session is null) return;
        _lastInput = DateTime.UtcNow;
        string variable = obj.Get("variable");
        if (variable.Length > 0)
        {
            string? error = await Session.SetValueAsync(variable, value, CancellationToken.None);
            ShowError(obj, error);
        }
        if (raiseChange) await RaiseAsync(obj, FormEvents.Change);
    }

    private void ShowError(FormObject obj, string? error)
    {
        _errors[obj.Id] = error;
        if (!_controls.TryGetValue(obj.Id, out var control)) return;
        if (error is null)
        {
            control.Classes.Remove("formError");
            ToolTip.SetTip(control, Tooltip(obj));
            if (control is TemplatedControl t) t.ClearValue(TemplatedControl.BorderBrushProperty);
        }
        else
        {
            control.Classes.Add("formError");
            ToolTip.SetTip(control, error);
            if (control is TemplatedControl t) t.SetResource(TemplatedControl.BorderBrushProperty, "SystemFillColorCriticalBrush");
        }
    }

    private string? Tooltip(FormObject obj) => obj.Get("tooltip") is { Length: > 0 } tip ? Session?.RenderOrRaw(tip) : null;

    /// <summary>Löst ein Ereignis eines Objekts aus (Fehler zeigt die Sitzung selbst).</summary>
    internal async Task RaiseAsync(FormObject obj, string @event)
    {
        if (Session is null || _closed) return;
        _lastInput = DateTime.UtcNow;
        if (@event == FormEvents.Click && obj.Type == FormObjectTypes.Button && FormAccess.IsTrue(obj.Get("showProgress"))) _progressObject = obj;
        try
        {
            await Session.RaiseAsync(obj, @event, CancellationToken.None);
        }
        finally
        {
            _progressObject = null;
        }
    }

    // ================= Tastatur, Zeitgeber, Inaktivität =================

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        _lastInput = DateTime.UtcNow;
        if (Session?.Current is not { } form) return;
        // Tastenkürzel einer Schaltfläche lösen deren Klick aus (FO-165, FO-316)
        var modifiers = (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta) ? FormModifiers.Control : 0)
            | (e.KeyModifiers.HasFlag(KeyModifiers.Alt) ? FormModifiers.Alt : 0) | (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? FormModifiers.Shift : 0);
        foreach (var (obj, key, mods) in _shortcuts)
        {
            if (mods != modifiers || !Enum.TryParse<Key>(key, ignoreCase: true, out var k) || k != e.Key) continue;
            if (_controls.TryGetValue(obj.Id, out var c) && (!c.IsEffectivelyEnabled || !c.IsEffectivelyVisible)) continue;
            e.Handled = true;
            _ = RaiseAsync(obj, FormEvents.Click);
            return;
        }
        // F1 zeigt die Beschreibung des Formulars als Hilfe (FO-105)
        if (e.Key == Key.F1 && e.KeyModifiers == KeyModifiers.None && form.Description.Length > 0)
        {
            e.Handled = true;
            _ = FormUi.MessageAsync(this, form.Name, form.Description, "ok", "information");
            return;
        }
        // Enter wie Tab (FO-103): weiter zum nächsten Element, wenn keine Schaltfläche den Fokus hat
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && FormAccess.IsTrue(form.Get("enterAsTab"))
            && TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is Control focused && focused is not Button
            && !(focused is TextBox { AcceptsReturn: true }) && !IsScanField(focused))
        {
            e.Handled = true;
            MoveNext(focused);
        }
    }

    private bool IsScanField(Control control) =>
        _controls.FirstOrDefault(p => ReferenceEquals(p.Value, control)).Key is { } id && Session?.Current?.FindObject(id) is { } obj && FormAccess.IsTrue(obj.Get("scanField"));

    /// <summary>Fokus auf das nächste Element (Tab-Reihenfolge).</summary>
    internal static void MoveNext(Control from)
    {
        TopLevel.GetTopLevel(from)?.FocusManager?.TryMoveFocus(NavigationDirection.Next, new FindNextElementOptions());
    }

    private void OnTimer()
    {
        if (Session is null || _closed) return;
        _ = Session.RaiseIfIdleAsync(FormEvents.Timer, CancellationToken.None);
    }

    /// <summary>Jede Sekunde: Inaktivität (FO-315) und extern geänderte Werte (FO-323).</summary>
    private void OnClock()
    {
        if (Session?.Current is not { } form || _closed) return;
        if (FormAccess.ActionsFor(form.Events, FormEvents.Inactivity).Count > 0)
        {
            int seconds = Math.Max(1, FormAccess.ToInt(form.Get("inactivitySeconds"), 60));
            if ((DateTime.UtcNow - _lastInput).TotalSeconds >= seconds)
            {
                _lastInput = DateTime.UtcNow;
                _ = Session.RaiseIfIdleAsync(FormEvents.Inactivity, CancellationToken.None);
            }
        }
        if (Session.IsRunning) return;
        var now = Session.Snapshot();
        if (now.Count != _lastValues.Count || now.Any(p => !_lastValues.TryGetValue(p.Key, out var v) || v != p.Value)) RefreshValues();
    }

    // ================= Serielle Schnittstellen =================

    /// <summary>Größter Empfangspuffer je Schnittstelle (Zeichen) bis zum Endezeichen; darüber wird verworfen (SEC-021).</summary>
    internal const int MaxSerialBuffer = 64 * 1024;

    /// <summary>
    /// Startet die seriellen Empfänger des Formulars: empfangene Daten (gefiltert) in die Variable, dann Ereignis „serielle
    /// Daten“. SEC-021: Jede Schnittstelle erst nach der Richtlinie „Geräte“ (Rückfrage mit Schnittstelle und Startdaten).
    /// </summary>
    private async Task StartSerialAsync()
    {
        if (Session?.Current is not { } form || form.SerialPorts.Count == 0) return;
        if (_services.Serial is not { } serial)
        {
            _ = ShowMessageAsync(FormStrings.Form_Run_ErrorTitle, FormStrings.Form_Run_SerialUnavailable, "ok", "warning", CancellationToken.None);
            return;
        }
        foreach (var port in form.SerialPorts)
        {
            try
            {
                var probe = new FormAction { Type = FormActionTypes.SendSerial, Id = "serial:" + port.Port };
                var text = string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Policy_SerialStart, FormRun.Clean(port.Port, 40),
                    FormRun.Clean(port.InitData, 200));
                await Session!.CheckPolicyAsync(probe, FormRisk.Device, text, CancellationToken.None);
            }
            catch (FormActionException ex)
            {
                _ = ShowMessageAsync(FormStrings.Form_Run_ErrorTitle, ex.Message, "ok", "warning", CancellationToken.None);
                continue;
            }
            try
            {
                var connection = serial.Open(port);
                if (port.InitData.Length > 0) connection.Write(Encoding.UTF8.GetBytes(SpecialCharacters.Decode(port.InitData)));
                var buffer = new StringBuilder();
                string start = SpecialCharacters.Decode(port.FilterStart), end = SpecialCharacters.Decode(port.FilterEnd);
                connection.Received += data =>
                {
                    string? complete = null;
                    lock (buffer)
                    {
                        buffer.Append(Encoding.UTF8.GetString(data));
                        if (buffer.Length > MaxSerialBuffer)
                        {
                            // Ohne Endezeichen in Sicht: verwerfen statt den Speicher zu füllen
                            System.Diagnostics.Trace.TraceWarning($"Plakette: serielle Daten von {port.Port} ohne Endezeichen verworfen ({buffer.Length} Zeichen)");
                            buffer.Clear();
                            return;
                        }
                        string text = buffer.ToString();
                        if (end.Length == 0 || text.Contains(end, StringComparison.Ordinal))
                        {
                            complete = SerialFilter(text, start, end);
                            buffer.Clear();
                        }
                    }
                    if (complete is not null) Post(() => _ = OnSerialAsync(port, complete));
                };
                _serial.Add(connection);
            }
            catch (IOException ex)
            {
                _ = ShowMessageAsync(FormStrings.Form_Run_ErrorTitle, ex.Message, "ok", "warning", CancellationToken.None);
            }
        }
    }

    private static string SerialFilter(string text, string start, string end)
    {
        if (start.Length > 0)
        {
            int at = text.IndexOf(start, StringComparison.Ordinal);
            if (at >= 0) text = text[(at + start.Length)..];
        }
        if (end.Length > 0 && text.IndexOf(end, StringComparison.Ordinal) is var e and >= 0) text = text[..e];
        return text;
    }

    private async Task OnSerialAsync(FormSerialPort port, string data)
    {
        if (Session is null || _closed) return;
        await Session.SetValueAsync(port.Variable, data, CancellationToken.None);
        await Session.RaiseAsync(null, FormEvents.SerialData, CancellationToken.None);
    }

    // ================= IFormHost =================

    /// <inheritdoc/>
    public Task<string> ShowMessageAsync(string title, string text, string buttons, string icon, CancellationToken ct) =>
        OnUi(() => FormUi.MessageAsync(this, title, text, buttons, icon));

    /// <inheritdoc/>
    public Task<bool> ConfirmAsync(FormRisk risk, string text, CancellationToken ct) => OnUi(() => FormUi.ConfirmRiskAsync(this, risk, text));

    /// <inheritdoc/>
    public Task<string?> BrowseAsync(bool folder, string filter, string startFolder, string title, bool allowNonExisting, CancellationToken ct) => OnUi(async () =>
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return null;
        IStorageFolder? start = null;
        if (startFolder.Length > 0 && Directory.Exists(startFolder)) start = await storage.TryGetFolderFromPathAsync(startFolder);
        if (folder)
        {
            var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, SuggestedStartLocation = start });
            return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
        }
        var patterns = filter.Split([';', ','], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var types = patterns.Length == 0 ? null : new[] { new FilePickerFileType(filter) { Patterns = patterns } };
        if (allowNonExisting)
        {
            var file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions { Title = title, SuggestedStartLocation = start, FileTypeChoices = types });
            return file?.TryGetLocalPath();
        }
        var files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions { Title = title, SuggestedStartLocation = start, FileTypeFilter = types });
        return files.Count > 0 ? files[0].TryGetLocalPath() : null;
    });

    /// <inheritdoc/>
    public Task<bool> EditPrinterSettingsAsync(string printerName, CancellationToken ct) => OnUi(async () =>
    {
        if (_state is null) return false;
        var printer = _state.Settings.Printers.FirstOrDefault(p => string.Equals(p.Name, printerName, StringComparison.OrdinalIgnoreCase));
        if (printer is null) return false;
        return await FormPrinterSettingsDialog.ShowAsync(this, _state, printer);
    });

    /// <inheritdoc/>
    public void FormChanged() => Post(Rebuild);

    /// <inheritdoc/>
    public void CloseForm() => Post(() => CloseRequested?.Invoke());

    /// <inheritdoc/>
    public void MoveFocus(string? objectId) => Post(() =>
    {
        if (objectId is not null && _controls.TryGetValue(objectId, out var control))
        {
            control.Focus();
            return;
        }
        var first = Session?.Current?.AllObjects().Where(o => FormAccess.IsTrue(o.Get("tabStop")))
            .OrderBy(o => FormAccess.ToInt(o.Get("tabOrder")) <= 0 ? int.MaxValue : FormAccess.ToInt(o.Get("tabOrder")))
            .Select(o => _controls.GetValueOrDefault(o.Id)).FirstOrDefault(c => c is not null && c.Focusable);
        first?.Focus();
    });

    /// <inheritdoc/>
    public void ObjectChanged(string objectId) => Post(Rebuild);

    /// <inheritdoc/>
    public void ValuesChanged() => Post(RefreshValues);

    /// <inheritdoc/>
    public void Busy(bool running) => Post(() =>
    {
        _busy.IsVisible = running && _progressObject is not null;
    });

    /// <inheritdoc/>
    public bool AddPrinter(PrinterDefinition printer)
    {
        if (_state is null) return false;
        Post(() => _state.UpdateSettings(s => PrinterSetup.Add(s, printer with { Id = PrinterSetup.NewId(s.Printers) })));
        return true;
    }
}

/// <summary>Druckereinstellungen eines Druckers aus einem Formular (Aktion „Druckereinstellungen festlegen“): Auflösung, Standarddrucker.</summary>
internal static class FormPrinterSettingsDialog
{
    /// <summary>Zeigt den Dialog; true bei „OK“.</summary>
    public static async Task<bool> ShowAsync(Visual owner, AppState state, PrinterDefinition printer)
    {
        var dialog = Databases.DatabaseUi.NewWindow(string.Format(CultureInfo.CurrentCulture, FormStrings.Form_Ui_PrinterSettingsTitle, printer.Name), 380, 220);
        dialog.SizeToContent = SizeToContent.Height;
        var dpi = new ComboBox { ItemsSource = new[] { 203, 300, 600 }, SelectedItem = printer.Dpi, MinWidth = 120 };
        var standard = new CheckBox { Content = FormStrings.Form_Ui_DefaultPrinter, IsChecked = state.Settings.DefaultPrinterId == printer.Id };
        bool ok = false;
        var accept = FormUi.Button(FormStrings.Form_Ui_Answer_ok, accent: true);
        accept.IsDefault = true;
        accept.Click += (_, _) =>
        {
            ok = true;
            int chosen = dpi.SelectedItem is int d ? d : printer.Dpi;
            state.UpdateSettings(s =>
            {
                var next = PrinterSetup.SetDpi(s, printer.Id, chosen);
                return standard.IsChecked == true ? PrinterSetup.SetDefault(next, printer.Id) : next;
            });
            dialog.Close();
        };
        var cancel = FormUi.Button(FormStrings.Form_Ui_Answer_cancel);
        cancel.IsCancel = true;
        cancel.Click += (_, _) => dialog.Close();
        var root = new StackPanel { Margin = new Thickness(20), Spacing = 10 };
        root.Children.Add(FormUi.Text(FormStrings.Form_Ui_Resolution));
        root.Children.Add(dpi);
        root.Children.Add(standard);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(accept);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        dialog.Content = root;
        await Databases.DatabaseUi.ShowAsync(dialog, owner);
        return ok;
    }
}
