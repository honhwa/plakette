// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Security;

namespace Plakette.UI;

/// <summary>
/// SEC-001: Nennt ein geöffnetes Dokument Dateien auf anderen Rechnern (UNC, Netzlaufwerk …), fragt Plakette einmal je
/// Dokument, ob diese Rechner in dieser Sitzung geöffnet werden dürfen – sonst bleiben die Zugriffe gesperrt und die
/// Objekte zeigen den Grund. Mit der Einstellung <c>files.remote</c> = Allow bzw. Deny wird nicht gefragt.
/// </summary>
internal sealed class RemoteFilesPrompt(AppState state, Visual owner)
{
    private LabelDocument? _asked;
    private bool _busy;

    /// <summary>Hängt die Rückfrage an das Öffnen von Dokumenten.</summary>
    public void Attach() => state.DocumentChanged += OnDocumentChanged;

    /// <summary>Löst die Rückfrage wieder.</summary>
    public void Detach() => state.DocumentChanged -= OnDocumentChanged;

    private async void OnDocumentChanged()
    {
        var document = state.Document;
        if (_busy || ReferenceEquals(document, _asked) || state.IsDemo) return;
        _asked = document;
        IReadOnlyList<string> hosts;
        try
        {
            hosts = RemoteReferences.Unconfirmed(document);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.Text.Json.JsonException)
        {
            System.Diagnostics.Trace.TraceWarning($"Plakette: Pfade des Dokuments nicht durchsucht: {ex.GetType().Name}");
            return;
        }
        if (hosts.Count == 0) return;
        _busy = true;
        try
        {
            var text = string.Format(CultureInfo.CurrentCulture, Strings.App_RemoteFiles_Text, string.Join(Environment.NewLine, hosts));
            if (!await Dialogs.ConfirmAsync(owner, Strings.App_RemoteFiles_Title, text, warning: true)) return;
            foreach (var host in hosts) PathGuard.Confirm(host);
            // Neu zeichnen und neu laden, jetzt mit den bestätigten Rechnern
            if (ReferenceEquals(state.Document, document)) state.ReplaceDocument(document, edited: false);
        }
        finally
        {
            _busy = false;
        }
    }
}
