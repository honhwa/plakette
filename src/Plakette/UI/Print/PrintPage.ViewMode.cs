// SPDX-License-Identifier: MIT
namespace Plakette.UI.Pages;

// Einfache Ansicht auf der Seite Drucken (UI/SimpleView.cs): Drucker, Anzahl, Vorschau, Eingaben und Drucken bleiben
public partial class PrintPage
{
    private bool? _simpleView;

    /// <summary>Gilt auf der Seite gerade die einfache Ansicht (Tests)?</summary>
    internal bool SimpleViewActive => _simpleView == true;

    /// <summary>
    /// Blendet Kopien, Auftragsoptionen, „Als PDF/ZPL speichern“ und Druckwerte aus Dateien in der einfachen Ansicht aus.
    /// Beim Wechsel dorthin gelten die verborgenen Auftragsoptionen wieder mit ihren Vorgaben – sonst druckte ein
    /// unsichtbarer Wert (Kopien, „In Datei“, Sätze) still mit.
    /// </summary>
    private void ApplyViewMode(bool simple)
    {
        bool entering = simple && _simpleView != true;
        _simpleView = simple;
        CopiesLabel.IsVisible = CopiesBox.IsVisible = !simple;
        JobHost.IsVisible = !simple;
        SavePdfButton.IsVisible = SaveZplButton.IsVisible = !simple;
        ValuesButtons.IsVisible = !simple;
        if (entering) ResetHiddenJobOptions();
    }

    /// <summary>
    /// Kopien, Mengenart, Sätze, Überspringen, Etikett der Datei, Druckereinstellungen und „In Datei“/„Abrufen“ auf ihre
    /// Vorgaben. Das Etikett: die Auswahl fehlt in der einfachen Ansicht, gedruckt wird das erste (der Designer weist bei
    /// mehreren Etiketten auf die vollständige Ansicht hin).
    /// </summary>
    private void ResetHiddenJobOptions()
    {
        if (_labelBox.ItemCount > 0) _labelBox.SelectedIndex = 0;
        if (_labelIndex != 0)
        {
            _labelIndex = 0;
            _previewIndex = 0;
            SyncDocument();
            RequestRefresh();
        }
        CopiesBox.Value = 1;
        _labelsMode.IsChecked = true;
        _setsBox.Value = 1;
        _skippedBox.Value = 0;
        _darknessBox.Value = null;
        _speedBox.Value = null;
        _modeBox.SelectedIndex = 0;
        _toFileBox.IsChecked = false;
        _appendBox.IsChecked = false;
        _recallBox.IsChecked = false;
    }
}
