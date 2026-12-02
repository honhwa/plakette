// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using Plakette.UI.Designer;

namespace Plakette.UI.Pages;

// B7: Bilder einfügen, laden, verknüpfen, speichern, aus der Zwischenablage, bearbeiten – und der Hintergrund
public partial class DesignerPage
{
    /// <summary>Eine gewählte Bilddatei: Daten, Name und – wenn es eine Datei auf diesem Rechner ist – ihr Pfad.</summary>
    private sealed record PickedImage(byte[] Data, string Name, string? LocalPath);

    private void InsertLinkedImage_Click(object? sender, RoutedEventArgs e) => Ui.Run(_state, async () =>
    {
        if (await PickImageAsync() is not { } file) return;
        if (file.LocalPath is null)
        {
            _state.Report(NoticeKind.Error, ImageStrings.Image_Designer_LinkLocalOnly);
            return;
        }
        _session.InsertLinkedImage(file.LocalPath);
    }, ImageStrings.Image_Insert_Linked);

    private void PasteImage_Click(object? sender, RoutedEventArgs e) => Ui.Run(_state, async () =>
    {
        if (await ClipboardImageAsync() is { } file) _session.InsertImage(file.Data, file.Name);
    }, ImageStrings.Image_Insert_Paste);

    /// <summary>Bilddatei wählen und lesen (alle lesbaren Formate); null bei Abbruch oder Fehler (mit Meldung).</summary>
    private async Task<PickedImage?> PickImageAsync(string? title = null)
    {
        if (_state.Storage?.Invoke() is not { CanOpen: true } storage)
        {
            _state.Report(NoticeKind.Error, Strings.App_Document_DialogUnavailable);
            return null;
        }
        IReadOnlyList<IStorageFile> files;
        try
        {
            files = await storage.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title ?? DesignerStrings.Designer_Image_DialogTitle,
                AllowMultiple = false,
                // B18: Startort ist der Ordner für Bilder aus den Optionen
                SuggestedStartLocation = await Options.WindowOptions.StartFolderAsync(storage, _state.Settings.PicturesFolder),
                FileTypeFilter =
                [
                    // „Alle Bilder“ für alle Formate gemeinsam (Kapitel 14 DF-036)
                    new FilePickerFileType(ImageStrings.Image_Designer_FileType)
                    {
                        Patterns = [.. LabelImages.FilePatterns],
                        MimeTypes = [.. Enum.GetValues<ImageFormat>().Select(ImageFormats.MediaType).Where(m => m.Length > 0).Distinct()],
                    },
                    FilePickerFileTypes.All,
                ],
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _state.Report(NoticeKind.Error, string.Format(CultureInfo.CurrentCulture, Strings.App_Document_DialogFailed, ex.Message));
            return null;
        }
        if (files.Count == 0) return null;
        var file = files[0];
        try
        {
            await using var stream = await file.OpenReadAsync();
            long limit = DesignerSession.MaxImageMegabytes * 1024L * 1024;
            using var memory = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while ((read = await stream.ReadAsync(buffer)) > 0)
            {
                memory.Write(buffer, 0, read);
                if (memory.Length > limit)
                {
                    _state.Report(NoticeKind.Error, string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_Error_ImageTooLarge, DesignerSession.MaxImageMegabytes));
                    return null;
                }
            }
            return new PickedImage(memory.ToArray(), file.Name, file.TryGetLocalPath());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _state.Report(NoticeKind.Error, string.Format(CultureInfo.CurrentCulture, DesignerStrings.Designer_Error_ImageRead, file.Name, ex.Message));
            return null;
        }
    }

    /// <summary>„Bild laden“: Datei wählen und in das Bildobjekt einbetten.</summary>
    private async Task LoadImageAsync(ImageItem image)
    {
        string id = image.Id;
        if (await PickImageAsync() is not { } file) return;
        // Während der Dateiauswahl kann das Etikett ersetzt worden sein (Rückgängig, Neu, Öffnen): das Objekt neu suchen
        if (FindImage(id) is { } current) _session.ReplaceImage(current, file.Data, file.Name);
        else _state.Report(NoticeKind.Warning, DesignerStrings.Designer_Error_ImageItemGone);
    }

    private ImageItem? FindImage(string id) =>
        ItemTree.All(_session.Document).Select(l => l.Item).OfType<ImageItem>().FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.Ordinal));

    /// <summary>Aufgaben der Bildseite, die einen Dialog oder die Zwischenablage brauchen.</summary>
    private async Task HandleImageRequestAsync(ImageRequestKind kind, ImageItem? image)
    {
        string? id = image?.Id;
        switch (kind)
        {
            case ImageRequestKind.Load when image is not null:
                await LoadImageAsync(image);
                break;
            case ImageRequestKind.Link when image is not null:
            {
                if (await PickImageAsync(ImageStrings.Image_Designer_LinkTitle) is not { } file) return;
                if (file.LocalPath is null) _state.Report(NoticeKind.Error, ImageStrings.Image_Designer_LinkLocalOnly);
                else if (FindImage(id!) is { } current) _session.LinkImage(current, file.LocalPath);
                else _state.Report(NoticeKind.Warning, DesignerStrings.Designer_Error_ImageItemGone);
                break;
            }
            case ImageRequestKind.Paste when image is not null:
            {
                if (await ClipboardImageAsync() is not { } file) return;
                if (FindImage(id!) is { } current) _session.ReplaceImage(current, file.Data, file.Name);
                break;
            }
            case ImageRequestKind.SaveEmbedded when image is not null:
                if (LabelImages.EmbeddedData(_session.Document, image) is { } embedded) await SaveImageAsync(embedded.Data, embedded.FileName);
                break;
            case ImageRequestKind.Edit when image is not null:
                await EditImageAsync(image);
                break;
            case ImageRequestKind.LoadBackground:
                if (await PickImageAsync() is { } background) _session.LoadBackground(background.Data, background.Name);
                break;
            case ImageRequestKind.LinkBackground:
            {
                if (await PickImageAsync(ImageStrings.Image_Designer_LinkTitle) is not { } file) return;
                if (file.LocalPath is null) _state.Report(NoticeKind.Error, ImageStrings.Image_Designer_LinkLocalOnly);
                else _session.LinkBackground(file.LocalPath);
                break;
            }
            case ImageRequestKind.SaveBackground:
                if (_session.Document.Setup.Background is { } bg && LabelImages.EmbeddedData(_session.Document, bg) is { } data)
                    await SaveImageAsync(data.Data, data.FileName);
                break;
        }
        _panel.RequestRebuild();
    }

    /// <summary>„Eingebettetes Bild als Datei speichern“ (Kapitel 14 OB-654, UI-819).</summary>
    private async Task SaveImageAsync(byte[] data, string fileName)
    {
        if (_state.Storage?.Invoke() is not { CanSave: true } storage)
        {
            _state.Report(NoticeKind.Error, Strings.App_Document_DialogUnavailable);
            return;
        }
        IStorageFile? file;
        try
        {
            file = await storage.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = ImageStrings.Image_Designer_SaveTitle,
                SuggestedFileName = fileName,
                DefaultExtension = Path.GetExtension(fileName).TrimStart('.'),
                ShowOverwritePrompt = true,
            });
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _state.Report(NoticeKind.Error, string.Format(CultureInfo.CurrentCulture, Strings.App_Document_DialogFailed, ex.Message));
            return;
        }
        if (file is null) return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            await stream.WriteAsync(data);
            _state.Report(NoticeKind.Success, string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Designer_Saved, file.Name));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            _state.Report(NoticeKind.Error, string.Format(CultureInfo.CurrentCulture, ImageStrings.Image_Error_FileRead, file.Name, ex.Message));
        }
    }

    /// <summary>Ein Bild aus der Zwischenablage (Bild oder Bilddatei) als PNG bzw. Dateiinhalt; null mit Meldung, wenn keins da ist.</summary>
    private async Task<PickedImage?> ClipboardImageAsync()
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard is null)
        {
            _state.Report(NoticeKind.Error, ImageStrings.Image_Designer_ClipboardEmpty);
            return null;
        }
        try
        {
            if (await clipboard.TryGetFileAsync() is IStorageFile copied && copied.TryGetLocalPath() is { } path
                && ImageFormats.FromExtension(path) != ImageFormat.Unknown && new FileInfo(path).Length <= ImageLimits.MaxFileBytes)
                return new PickedImage(await File.ReadAllBytesAsync(path), Path.GetFileName(path), path);
            using var bitmap = await clipboard.TryGetBitmapAsync();
            if (bitmap is not null)
            {
                using var png = new MemoryStream();
                bitmap.Save(png, Avalonia.Media.Imaging.PngBitmapEncoderOptions.Default);
                return new PickedImage(png.ToArray(), ImageStrings.Image_Designer_ClipboardName, null);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            _state.Report(NoticeKind.Error, ex.Message);
            return null;
        }
        _state.Report(NoticeKind.Warning, ImageStrings.Image_Designer_ClipboardEmpty);
        return null;
    }

    /// <summary>Bild-Editor (Kapitel 14 UI-998): das Ergebnis wird als PNG eingebettet.</summary>
    private async Task EditImageAsync(ImageItem image)
    {
        if (LabelImages.EmbeddedData(_session.Document, image) is not { } embedded) return;
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        string id = image.Id;
        var result = await ImageEditorDialog.ShowAsync(owner, embedded.Data, embedded.FileName, image.Page);
        if (result is null) return;
        if (FindImage(id) is { } current)
            _session.ReplaceImage(current, result, Path.GetFileNameWithoutExtension(embedded.FileName) + ".png");
    }
}
