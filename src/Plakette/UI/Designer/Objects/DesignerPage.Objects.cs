// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Plakette.Core.Model;
using Plakette.Core.Rendering.Images;
using Plakette.Core.Resources;
using Plakette.UI.Designer;

namespace Plakette.UI.Pages;

// B4 auf der Seite Designer: weitere Objektarten im Menü „Einfügen“, Vorlagenbild laden, Editor für formatierten Text,
// RTF aus der Zwischenablage
public partial class DesignerPage
{
    /// <summary>Hängt die Objektarten von B4 an das Menü „Einfügen“ und verbindet die Aufgaben der Eigenschaften.</summary>
    private void AttachObjects()
    {
        if (InsertButton.Flyout is MenuFlyout flyout)
        {
            flyout.Items.Add(new Separator());
            foreach (var (header, kind) in ObjectKinds.Insertable)
            {
                var entry = new MenuItem { Header = header };
                entry.Click += (_, _) => Insert(kind);
                flyout.Items.Add(entry);
            }
        }
        _panel.LoadTracingImage = tracing => Ui.Run(_state, () => LoadTracingImageAsync(tracing.Id), DesignerStrings.Designer_Props_LoadImage);
        _panel.LinkTracingImage = tracing => Ui.Run(_state, () => LinkTracingImageAsync(tracing.Id), ImageStrings.Image_Background_LinkFile);
        _panel.EditRichText = rich => Ui.Run(_state, () => EditRichTextAsync(rich.Id), ObjectStrings.Object_Props_EditRichText);
        _panel.PasteRichText = rich => Ui.Run(_state, () => PasteRichTextAsync(rich.Id), ObjectStrings.Object_Props_PasteRtf);
    }

    /// <summary>Einfügen von Objektarten mit Dateidialog (Vorlagenbild); false = andere Art.</summary>
    private bool InsertObject(ItemKind kind)
    {
        if (kind is ItemKind.Line or ItemKind.Rectangle or ItemKind.Ellipse or ItemKind.Polygon or ItemKind.Arrow)
        {
            // Formen übernehmen die Vorgaben (B18) und die Einstellung der letzten Form derselben Art (NewItem)
            if (NewItem(kind) is { } shape) _session.Insert(shape);
            Canvas.Focus();
            return true;
        }
        if (kind == ItemKind.RichTextFromClipboard)
        {
            Ui.Run(_state, async () =>
            {
                if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
                if (await RichTextClipboard.ReadAsync(clipboard) is not { } paragraphs)
                {
                    _state.Report(NoticeKind.Warning, ObjectStrings.Object_Editor_NoRtf);
                    return;
                }
                _session.Insert(new RichTextItem { Paragraphs = paragraphs, AutoFit = TextAutoFit.Height });
            }, ObjectStrings.Object_Insert_RichTextClipboard);
            return true;
        }
        if (kind != ItemKind.TracingImage) return false;
        Ui.Run(_state, async () =>
        {
            if (await PickImageAsync() is not { } file) return;
            var data = file.Data;
            if (TracingSize(data) is not { } size) return;
            var tracing = new TracingImageItem { ImageBase64 = Convert.ToBase64String(data), WidthMm = size.Width, HeightMm = size.Height };
            _session.Insert(tracing);
        }, ObjectStrings.Object_Insert_TracingImage);
        return true;
    }

    /// <summary>Größe eines Vorlagenbilds: so breit wie das Etikett, Höhe nach dem Seitenverhältnis; null bei ungeeigneten Daten (mit Meldung).</summary>
    private (double Width, double Height)? TracingSize(byte[] data)
    {
        if (DesignerSession.ImageSize(data, _session.Setup.WidthMm, out var error) is { } size) return size;
        _state.Report(NoticeKind.Error, error!);
        return null;
    }

    private T? Find<T>(string id) where T : LabelItem
    {
        var item = _session.Items.OfType<T>().FirstOrDefault(i => string.Equals(i.Id, id, StringComparison.Ordinal));
        // Während eines Dialogs kann das Etikett ersetzt worden sein (Rückgängig, Neu, Öffnen)
        if (item is null) _state.Report(NoticeKind.Warning, DesignerStrings.Designer_Error_ImageItemGone);
        return item;
    }

    private async Task LoadTracingImageAsync(string id)
    {
        if (await PickImageAsync() is not { } file || TracingSize(file.Data) is not { } size) return;
        var data = file.Data;
        if (Find<TracingImageItem>(id) is not { } tracing) return;
        _session.Edit(_ =>
        {
            tracing.ImageBase64 = Convert.ToBase64String(data);
            tracing.Path = null;
            tracing.AssetId = null;
            tracing.HeightMm = DesignerGeometry.Clean(tracing.WidthMm * size.Height / size.Width);
        });
    }

    /// <summary>„Bilddatei verknüpfen …“: das Vorlagenbild zeigt eine Datei (jedes Format von B7) statt eingebetteter Daten.</summary>
    private async Task LinkTracingImageAsync(string id)
    {
        if (await PickImageAsync(ImageStrings.Image_Designer_LinkTitle) is not { } file) return;
        if (file.LocalPath is null)
        {
            _state.Report(NoticeKind.Error, ImageStrings.Image_Designer_LinkLocalOnly);
            return;
        }
        if (TracingSize(file.Data) is not { } size || Find<TracingImageItem>(id) is not { } tracing) return;
        string? error = null;
        _session.Edit(document =>
        {
            try
            {
                LabelImages.Link(document, tracing, file.LocalPath);
                tracing.HeightMm = DesignerGeometry.Clean(tracing.WidthMm * size.Height / size.Width);
            }
            catch (ImageDecodeException ex)
            {
                error = ex.Message;
            }
        });
        if (error is not null) _state.Report(NoticeKind.Error, error);
    }

    private async Task EditRichTextAsync(string id)
    {
        if (Find<RichTextItem>(id) is not { } rich) return;
        var editor = new RichTextEditor(rich, _session.Analysis.Data, _session.Setup.Dpi);
        if (TopLevel.GetTopLevel(this) is Window window && window.IsVisible) await editor.ShowDialog(window);
        else
        {
            var done = new TaskCompletionSource();
            editor.Closed += (_, _) => done.TrySetResult();
            editor.Show();
            await done.Task;
        }
        if (editor.Result is not { } paragraphs || Find<RichTextItem>(id) is not { } current) return;
        _session.Edit(_ => current.Paragraphs = paragraphs);
    }

    private async Task PasteRichTextAsync(string id)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard) return;
        var paragraphs = await RichTextClipboard.ReadAsync(clipboard);
        if (paragraphs is null)
        {
            _state.Report(NoticeKind.Warning, ObjectStrings.Object_Editor_NoRtf);
            return;
        }
        if (Find<RichTextItem>(id) is not { } rich) return;
        _session.Edit(_ => rich.Paragraphs = paragraphs);
    }
}
