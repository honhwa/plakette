// SPDX-License-Identifier: MIT
using Avalonia.Input;
using Avalonia.Input.Platform;

namespace Plakette.UI.Designer;

/// <summary>Was in der Zwischenablage liegt: Objekte bzw. ein Etikett im eigenen Format, Text, HTML oder ein Bild (PNG).</summary>
/// <param name="Items">Objekte im eigenen Format (<see cref="DesignerSession.ItemsFormat"/>), sonst null.</param>
/// <param name="Document">Ein ganzes Etikett im eigenen Format (<see cref="DesignerSession.DocumentFormat"/>), sonst null.</param>
/// <param name="Text">Einfacher Text, sonst null.</param>
/// <param name="Html">HTML, sonst null.</param>
/// <param name="Image">Bilddaten als PNG bzw. JPEG, sonst null.</param>
internal sealed record ClipboardContent(string? Items = null, string? Document = null, string? Text = null, string? Html = null, byte[]? Image = null)
{
    /// <summary>Nichts Brauchbares.</summary>
    public bool IsEmpty => Items is null && Document is null && string.IsNullOrEmpty(Text) && string.IsNullOrEmpty(Html) && Image is null;
}

/// <summary>Die Zwischenablage des Designers (System oder – in Tests und ohne System – im Speicher).</summary>
internal interface IDesignerClipboard
{
    /// <summary>Legt Inhalt ab (alle Formate gleichzeitig, z. B. Objekte und ihr Text).</summary>
    Task SetAsync(ClipboardContent content);

    /// <summary>Liest den Inhalt (leer, wenn nichts lesbar ist).</summary>
    Task<ClipboardContent> GetAsync();
}

/// <summary>Zwischenablage im Speicher (Tests; Rückfall, wenn das System keine bietet).</summary>
internal sealed class MemoryClipboard : IDesignerClipboard
{
    /// <summary>Der abgelegte Inhalt.</summary>
    public ClipboardContent Content { get; set; } = new();

    /// <inheritdoc/>
    public Task SetAsync(ClipboardContent content)
    {
        Content = content;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<ClipboardContent> GetAsync() => Task.FromResult(Content);
}

/// <summary>
/// Die Zwischenablage des Systems über Avalonia: eigene Formate für Objekte und Etiketten (zwischen Plakette-Fenstern und
/// -Instanzen austauschbar, UI-539/UI-541), dazu Text, HTML und PNG-Bilder anderer Programme.
/// </summary>
internal sealed class SystemClipboard(Func<IClipboard?> clipboard) : IDesignerClipboard
{
    // Kennungen eigener Formate: nur Buchstaben, Ziffern, Punkt und Bindestrich
    private static readonly DataFormat<string> s_items = DataFormat.CreateStringApplicationFormat("plakette-items");
    private static readonly DataFormat<string> s_document = DataFormat.CreateStringApplicationFormat("plakette-document");
    private static readonly DataFormat<string> s_html = DataFormat.CreateStringPlatformFormat(
        OperatingSystem.IsWindows() ? "HTML Format" : OperatingSystem.IsMacOS() ? "public.html" : "text/html");
    private static readonly DataFormat<byte[]> s_png = DataFormat.CreateBytesPlatformFormat(
        OperatingSystem.IsWindows() ? "PNG" : OperatingSystem.IsMacOS() ? "public.png" : "image/png");

    /// <inheritdoc/>
    public async Task SetAsync(ClipboardContent content)
    {
        if (clipboard() is not { } target) return;
        var item = new DataTransferItem();
        if (content.Items is { } items) item.Set(s_items, items);
        if (content.Document is { } document) item.Set(s_document, document);
        if (content.Text is { } text) item.SetText(text);
        // B13: Bild (PNG) für andere Programme, dazu als Bitmap des Systems
        if (content.Image is { } image)
        {
            item.Set(s_png, image);
            using var stream = new MemoryStream(image);
            item.SetBitmap(new Avalonia.Media.Imaging.Bitmap(stream));
        }
        var transfer = new DataTransfer();
        transfer.Add(item);
        await target.SetDataAsync(transfer);
    }

    /// <inheritdoc/>
    public async Task<ClipboardContent> GetAsync()
    {
        if (clipboard() is not { } source) return new ClipboardContent();
        using var data = await source.TryGetDataAsync();
        if (data is null) return new ClipboardContent();
        string? items = data.Contains(s_items) ? await data.TryGetValueAsync(s_items) : null;
        string? document = data.Contains(s_document) ? await data.TryGetValueAsync(s_document) : null;
        string? html = data.Contains(s_html) ? await data.TryGetValueAsync(s_html) : null;
        byte[]? image = data.Contains(s_png) ? await data.TryGetValueAsync(s_png) : null;
        if (image is null && data.Contains(DataFormat.Bitmap) && await data.TryGetBitmapAsync() is { } bitmap)
        {
            using (bitmap)
            {
                using var stream = new MemoryStream();
                bitmap.Save(stream, new Avalonia.Media.Imaging.PngBitmapEncoderOptions());
                image = stream.ToArray();
            }
        }
        string? text = data.Contains(DataFormat.Text) ? await data.TryGetTextAsync() : null;
        return new ClipboardContent(items, document, text, html, image);
    }
}
