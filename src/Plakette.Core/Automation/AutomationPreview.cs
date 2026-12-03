// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Core.Export;
using Plakette.Core.Model;
using Plakette.Core.Rendering;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using Plakette.Core.Security;
using SkiaSharp;

namespace Plakette.Core.Automation;

/// <summary>Was <see cref="AutomationPreview.Render"/> zeichnen soll (Spezifikation 0.3 §6.4 <c>label_preview</c>).</summary>
public sealed record AutomationPreviewRequest
{
    /// <summary>Stelle des Etiketts in der Datei (0 = erstes).</summary>
    public int Label { get; init; }

    /// <summary>Seite: Kennung, <c>main</c>, <c>back</c>, <c>header</c>, <c>footer</c>; null = Hauptseite.</summary>
    public string? Page { get; init; }

    /// <summary>Längste Kante in Pixeln (höchstens <see cref="AutomationLimits.MaxImagePixels"/>); null = die Grenze.</summary>
    public int? MaxPixels { get; init; }

    /// <summary>Werte der Abfragen (Name → Wert); fehlende nehmen ihren Standardwert und stehen in <see cref="AutomationPreviewResult.Missing"/>.</summary>
    public IReadOnlyDictionary<string, string>? Values { get; init; }

    /// <summary>Datensatz der ersten Datenbank (1 = erster, nach Filter und Sortierung); null = Platzhalter statt Daten. Nur mit <c>ai.readData</c>.</summary>
    public int? Record { get; init; }

    /// <summary>Umschließende Rechtecke der Objekte rot einzeichnen.</summary>
    public bool ShowBounds { get; init; }

    /// <summary>
    /// Ordner, Anmeldungen, Zeitlimits und Größengrenzen der Datenbanken; null = Ordner des Etiketts. Nur diese Angaben gelten:
    /// <see cref="DatabaseContext.AllowRemote"/>, <see cref="DatabaseContext.AllowCustomQueries"/> und
    /// <see cref="DatabaseContext.ConfirmedTargets"/> werden nie übernommen (über die KI gibt es keine Bestätigung, §6.8).
    /// </summary>
    public DatabaseContext? Databases { get; init; }
}

/// <summary>Ergebnis von <see cref="AutomationPreview.Render"/>.</summary>
/// <param name="Png">Das Bild als PNG (höchstens <see cref="AutomationLimits.MaxPngBytes"/>).</param>
/// <param name="Width">Breite in Pixeln.</param>
/// <param name="Height">Höhe in Pixeln.</param>
/// <param name="Dpi">Auflösung des Etiketts.</param>
/// <param name="Scale">Pixel je Druckerpunkt.</param>
/// <param name="Missing">
/// Datenquellen ohne echten Wert: Abfragen ohne Wert (Standardwert gezeigt), Datenbanken ohne Datensatz und verknüpfte Textdateien
/// ohne <c>ai.readData</c> (Platzhalter).
/// </param>
/// <param name="Errors">Fehler an Objekten und in den Daten (übersetzt).</param>
public sealed record AutomationPreviewResult(byte[] Png, int Width, int Height, int Dpi, double Scale, IReadOnlyList<string> Missing, IReadOnlyList<string> Errors);

/// <summary>
/// Vorschau eines Etiketts als PNG für KI-Assistenten (Spezifikation 0.3 §6.4, §6.5): das Druckbild (1 Bit wie gedruckt, Vorschau
/// = Druck) so skaliert, dass die längste Kante höchstens <see cref="AutomationLimits.MaxImagePixels"/> Pixel hat (kleine
/// Etiketten bis zum Vierfachen vergrößert) und das PNG höchstens <see cref="AutomationLimits.MaxPngBytes"/> groß ist.
/// Dateien auf anderen Rechnern, die das Etikett nennt (Bilder, verknüpfte Dateien, Datenbankdateien), werden nur aus
/// <c>files.trustedHosts</c> gelesen (<see cref="PathGuard.TrustedHostsOnly"/>, SEC-044); Datenbankserver auf anderen Rechnern
/// und eigenes SQL nie. Datensätze und der Text verknüpfter Dateien nur mit <c>ai.readData</c> und nur nach den Regeln von
/// <see cref="AutomationLinkedFiles"/> (feste Namen, passende Endung, keine versteckten Ordner; SEC-039).
/// </summary>
public static class AutomationPreview
{
    /// <summary>Größte Vergrößerung kleiner Etiketten.</summary>
    public const double MaxUpscale = 4;

    /// <summary>Zeichnet die Vorschau.</summary>
    /// <exception cref="AutomationException">
    /// <see cref="AutomationCodes.DataDisabled"/> (Datensatz ohne <c>ai.readData</c>), <see cref="AutomationCodes.OperationNotFound"/> (Etikett, Seite),
    /// <see cref="AutomationCodes.DataError"/> (Datensatz fehlt, Datenbank nicht lesbar, Server auf einem anderen Rechner),
    /// <see cref="AutomationCodes.PathRemote"/> (Datenbankdatei auf einem nicht vertrauenswürdigen Rechner), <see cref="AutomationCodes.Size"/> (Bild zu groß).
    /// </exception>
    public static AutomationPreviewResult Render(LabelDocument document, AutomationPreviewRequest request, AutomationPolicy policy, IClock? clock = null,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(policy);
        policy.Demand(AutomationAction.Read);
        if (request.Record is not null) policy.Demand(AutomationAction.ReadData);
        clock ??= SystemClock.Instance;
        using var scope = PathGuard.TrustedHostsOnly();

        int count = document.Labels?.Count ?? 0;
        if (request.Label < 0 || request.Label >= count)
            throw new AutomationException(AutomationCodes.OperationNotFound, Format(AutomationStrings.Automation_Label_NotFound, request.Label, count));
        // Verknüpfte Textdateien: ohne ai.readData bzw. ohne bestandene Prüfung ein Platzhalter, ohne die Datei zu lesen (§6.8)
        var linked = AutomationLinkedFiles.Guard(LabelExport.View(document, request.Label, null), policy.Settings.AiReadData);
        var view = linked.Document;
        var page = LabelOutline.FindPage(view.PrimaryLabel, request.Page);
        var values = new Dictionary<string, string>(request.Values ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
        var missing = LabelDataEngine.PromptedVariables(view).Select(v => v.Name).Where(n => !values.ContainsKey(n)).ToList();
        missing.AddRange(linked.Withheld);
        var errors = linked.Denied.Select(d => d.Message).ToList();

        var databases = Databases(view, request, policy, values, clock, missing, ct);
        var job = DataJob.Prepare(view, 1, 1, values, new Dictionary<string, long>(), clock,
            new DataJobOptions { LabelFilePath = null, Databases = databases }, reserve: false);
        errors.AddRange(job.Engine.Validate(1).Select(e => e.Message));
        var data = job.Engine.Resolve(0);

        var setup = view.PrimaryLabel.Setup;
        int dpi = Units.SupportedDpi.Contains(setup.Dpi) ? setup.Dpi : 203;
        int width = Math.Max(1, LabelLayout.Dots(setup.WidthMm, dpi)), height = Math.Max(1, LabelLayout.Dots(page.HeightMm ?? setup.HeightMm, dpi));
        int limit = Math.Clamp(request.MaxPixels ?? AutomationLimits.MaxImagePixels, 16, AutomationLimits.MaxImagePixels);
        double scale = FitScale(Math.Max(width, height), limit);

        List<DotRect> bounds = [];
        using (var arrangement = LabelArrangement.Arrange(view.PrimaryLabel, page, data, RenderTarget.Print, view))
        {
            foreach (var placed in arrangement.Items)
            {
                bounds.Add(placed.Bounds);
                if (placed.Error is { } error) errors.Add(Format(Strings.Data_Item_ContentError, ItemKinds.MessageName(placed.Item), error));
            }
        }

        for (int attempt = 0; ; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            byte[] png;
            int w, h;
            try
            {
                using var bitmap = LabelRenderer.RenderPage(view, page, data, new RenderOptions { Scale = scale, MonochromeThreshold = 128, Target = RenderTarget.Print });
                if (request.ShowBounds) DrawBounds(bitmap, bounds, scale);
                using var image = SKImage.FromBitmap(bitmap);
                using var encoded = image.Encode(SKEncodedImageFormat.Png, 100);
                png = encoded.ToArray();
                (w, h) = (bitmap.Width, bitmap.Height);
            }
            catch (Exception ex) when (ex is ArgumentOutOfRangeException or InsufficientMemoryException or InvalidOperationException)
            {
                throw new AutomationException(AutomationCodes.Size, AutomationStrings.Automation_Preview_Failed, ex);
            }
            if (AutomationLimits.FitsPng(png.Length))
                return new AutomationPreviewResult(png, w, h, dpi, scale, missing.Distinct(StringComparer.OrdinalIgnoreCase).ToList(), errors.Distinct(StringComparer.Ordinal).ToList());
            if (attempt >= 12)
                throw new AutomationException(AutomationCodes.Size, Format(AutomationStrings.Automation_Size_Image, png.Length, AutomationLimits.MaxPngBytes));
            scale *= 0.75;
        }
    }

    /// <summary>
    /// Maßstab, mit dem die längste Kante (<paramref name="longest"/> Punkte, aufgerundet wie im Renderer) höchstens
    /// <paramref name="limit"/> Pixel hat; höchstens <see cref="MaxUpscale"/>.
    /// </summary>
    internal static double FitScale(int longest, int limit)
    {
        double scale = Math.Min(MaxUpscale, limit / (double)longest);
        // Fließkomma: 1568 / 2400 · 2400 kann knapp über 1568 liegen und würde aufgerundet
        while (Math.Ceiling(longest * scale) > limit) scale = Math.BitDecrement(scale);
        return scale;
    }

    private static DatabaseJob Databases(LabelDocument view, AutomationPreviewRequest request, AutomationPolicy policy, IReadOnlyDictionary<string, string> values,
        IClock clock, List<string> missing, CancellationToken ct)
    {
        var sources = (view.PrimaryLabel.Databases ?? []).Where(d => d is not null && !string.IsNullOrEmpty(d.Name)).ToList();
        if (sources.Count == 0) return DatabaseJob.None;
        if (request.Record is not { } record)
        {
            missing.AddRange(sources.Select(s => s.Name));
            return DatabaseJob.Placeholders(view);
        }
        if (record < 1)
            throw new AutomationException(AutomationCodes.DataError, Format(AutomationStrings.Automation_Preview_RecordInvalid, record));
        var context = Context(view, request.Databases, policy);
        // Verweise auf gespeicherte Datenquellen: geprüft wird das Ziel, das wirklich geöffnet wird
        CheckTargets(sources.Select(s => context.DataSources.Resolve(s).Effective).ToList(), context);
        var selections = new Dictionary<string, DatabaseSelection>(StringComparer.OrdinalIgnoreCase) { [sources[0].Name] = new DatabaseSelection { Rows = [record - 1] } };
        var job = DatabaseJob.Load(view, context, values, new Dictionary<string, long>(), clock, selections, ct);
        if (job.Data.Databases.TryGetValue(sources[0].Name, out var loaded) && loaded.Records is { } records && record > records.Count)
            throw new AutomationException(AutomationCodes.DataError, Format(AutomationStrings.Automation_Preview_Record, record, records.Count));
        if (job.Errors.Count > 0)
            throw new AutomationException(AutomationCodes.DataError, string.Join(Environment.NewLine, job.Errors.Select(e => e.Message)));
        return job;
    }

    /// <summary>
    /// Der Kontext der Datenbanken für die KI: aus der Anfrage nur Ordner, Anmeldungen, Zeitlimits und Größengrenzen; nie
    /// fremde Rechner ohne Prüfung, nie eigenes SQL, keine Bestätigungen.
    /// </summary>
    internal static DatabaseContext Context(LabelDocument view, DatabaseContext? requested, AutomationPolicy policy)
    {
        var defaults = new DatabaseContext();
        return new DatabaseContext
        {
            LabelFolder = requested is null ? LabelImages.BaseDirectory(view) : requested.LabelFolder,
            Logins = requested?.Logins ?? defaults.Logins,
            ConnectTimeout = requested?.ConnectTimeout ?? defaults.ConnectTimeout,
            CommandTimeout = requested?.CommandTimeout ?? defaults.CommandTimeout,
            MaxFileBytes = requested?.MaxFileBytes ?? defaults.MaxFileBytes,
            MaxUnpackedBytes = requested?.MaxUnpackedBytes ?? defaults.MaxUnpackedBytes,
            MaxRecords = requested?.MaxRecords ?? defaults.MaxRecords,
            Culture = requested?.Culture ?? defaults.Culture,
            AllowRemote = false,
            AllowCustomQueries = false,
            AllowUnencrypted = policy.Settings.AllowUnencryptedDatabases,
            ConfirmedTargets = new HashSet<string>(),
            DataSources = requested?.DataSources ?? defaults.DataSources,
        };
    }

    /// <summary>
    /// Vor dem Laden, ohne Zugriff: Datenbankdateien auf anderen Rechnern nur aus <c>files.trustedHosts</c>
    /// (<see cref="AutomationCodes.PathRemote"/>), Datenbankdateien nur mit der Endung ihrer Art und nicht in versteckten Ordnern
    /// (<see cref="AutomationLinkedFiles.DatabaseDenial"/>, <see cref="AutomationCodes.PathDenied"/>), Datenbankserver auf
    /// anderen Rechnern nie (über die KI gibt es keine Rückfrage).
    /// </summary>
    private static void CheckTargets(IEnumerable<DatabaseSource> sources, DatabaseContext context)
    {
        foreach (var source in sources)
        {
            if (DatabaseFile(source, context) is { } file)
            {
                bool remote = PathGuard.Classify(file).Kind == PathKind.Remote;
                if (remote && PathGuard.Denial(file) is { } denial) throw new AutomationException(AutomationCodes.PathRemote, denial);
                if (AutomationLinkedFiles.DatabaseDenial(source, context.LabelFolder) is { } refused)
                    throw new AutomationException(AutomationCodes.PathDenied, Format(AutomationStrings.Automation_LinkedFile_Denied, source.Name, refused));
                if (remote) continue;
            }
            if (DatabaseConnector.RemoteTarget(source, context) is { } server)
                throw new AutomationException(AutomationCodes.DataError, Format(AutomationStrings.Automation_Preview_RemoteServer, source.Name, server));
        }
    }

    // Die Datei der Verbindung als voller Pfad (ohne Zugriff); null = keine
    private static string? DatabaseFile(DatabaseSource source, DatabaseContext context)
    {
        var path = source.Connection?.FilePath?.Trim();
        if (string.IsNullOrEmpty(path)) return null;
        try
        {
            return DatabasePaths.Resolve(path, context.LabelFolder);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private static void DrawBounds(SKBitmap bitmap, List<DotRect> bounds, double scale)
    {
        using var canvas = new SKCanvas(bitmap);
        using var paint = new SKPaint { Color = new SKColor(0xD1, 0x34, 0x38), Style = SKPaintStyle.Stroke, StrokeWidth = 1, IsAntialias = false };
        foreach (var r in bounds)
        {
            if (r.IsEmpty) continue;
            canvas.DrawRect((float)(r.X * scale) + 0.5f, (float)(r.Y * scale) + 0.5f, Math.Max(1, (float)(r.Width * scale) - 1), Math.Max(1, (float)(r.Height * scale) - 1), paint);
        }
        canvas.Flush();
    }

    private static string Format(string pattern, params object[] args) => string.Format(CultureInfo.CurrentCulture, pattern, args);
}
