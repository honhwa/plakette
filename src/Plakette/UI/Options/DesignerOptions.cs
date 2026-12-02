// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text.Json;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Resources;
using Plakette.Core.Settings.Policies;
using Plakette.UI.Designer;

namespace Plakette.UI.Options;

/// <summary>Die Optionen im Designer: neue Objekte mit den Vorgaben, Funktionsschalter, zuletzt benutzter Stil.</summary>
internal static class DesignerOptions
{
    /// <summary>
    /// Ein neues Objekt mit den Vorgaben der Einstellungen; null (mit Meldung), wenn eine Richtlinie die Objektart
    /// abgeschaltet hat (Kapitel 14 SE-099).
    /// </summary>
    public static LabelItem? CreateNew(this DesignerSession session, ItemKind kind)
    {
        ArgumentNullException.ThrowIfNull(session);
        var item = NewObjectDefaults.Apply(DesignerSession.Create(kind), session.State.Settings);
        var feature = FeatureSwitches.ForItem(item);
        if (FeatureSwitches.IsEnabled(session.State.Settings, feature)) return item;
        session.State.Report(NoticeKind.Warning, string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Feature_DisabledInsert,
            ItemKinds.DisplayName(item)));
        return null;
    }

    /// <summary>
    /// Merkt die Stilwerte, sobald der Benutzer sie an einem gewählten Objekt ändert (UI-1128): Beim Wechsel der
    /// Auswahl wird der Stil des Objekts festgehalten; ändert eine Bearbeitung ihn, wird er Vorgabe für neue Objekte.
    /// Verschieben allein ändert nichts.
    /// </summary>
    public static void RememberStyles(this DesignerSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        string? seenId = null, seenStyle = null;
        void Capture()
        {
            var item = session.SingleItem;
            seenId = item?.Id;
            seenStyle = item is null ? null : StyleOf(item);
        }
        session.SelectionChanged += Capture;
        session.Replaced += Capture;
        session.Edited += () =>
        {
            if (session.SingleItem is not { } item || item.Id != seenId) { Capture(); return; }
            var style = StyleOf(item);
            if (style == seenStyle) return;
            seenStyle = style;
            session.State.UpdateSettings(s => NewObjectDefaults.Remember(s, item));
        };
        Capture();
    }

    /// <summary>Die Stilwerte als Text (zum Vergleichen): was <see cref="NewObjectDefaults.Remember"/> übernimmt.</summary>
    internal static string? StyleOf(LabelItem item)
    {
        var remembered = NewObjectDefaults.Remember(new Core.Settings.PlaketteSettings(), item);
        return JsonSerializer.Serialize(new object[]
        {
            remembered.NewTextFont, remembered.NewTextFontFamily, remembered.NewTextHeightMm, remembered.NewTextBold, remembered.NewTextItalic,
            remembered.NewLineThicknessMm, remembered.NewLineStyle, remembered.NewLineColor,
            remembered.NewRectangleThicknessMm, remembered.NewRectangleOutlineStyle, remembered.NewRectangleFillStyle,
            remembered.NewRectangleLineColor, remembered.NewRectangleFillColor, remembered.NewRectangleRounding,
            remembered.NewEllipseThicknessMm, remembered.NewEllipseOutlineStyle, remembered.NewEllipseFillStyle,
            remembered.NewEllipseLineColor, remembered.NewEllipseFillColor,
        }, LabelFile.JsonOptions);
    }
}
