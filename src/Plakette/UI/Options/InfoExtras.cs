// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Plakette.Core.Extensibility;
using Plakette.Core.Resources;

namespace Plakette.UI.Options;

/// <summary>
/// Was B18 auf der Seite Info ergänzt (Kapitel 14 UI-069, UI-869 … UI-873, Spezifikation §7.4): Liesmich (die Hilfe,
/// offline), Hilfe, die geladenen Module mit ihren Formaten und Problemen, und die Versionsabfrage mit dem Hinweis auf
/// eine neue Version.
/// </summary>
internal static class InfoExtras
{
    /// <summary>Hängt die Karten an <paramref name="host"/>.</summary>
    public static void Attach(Control page, AppState state, Panel host)
    {
        ArgumentNullException.ThrowIfNull(state);
        Help.SetTopic(page, "support");
        var builder = new OptionsBuilder(state, host);
        builder.Card("", OptionsStrings.Options_Info_Readme, OptionsStrings.Options_Info_ReadmeText,
            OptionsBuilder.Button("", OptionsStrings.Options_Info_ReadmeOpen, () => OpenHelp(page, state, "start")));
        builder.Card("", OptionsStrings.Options_Help_Open, OptionsStrings.Options_Help_OpenTip,
            OptionsBuilder.Button("", OptionsStrings.Options_Help_Open, () => OpenHelp(page, state, "support")));

        var catalog = PlaketteModules.Current;
        var lines = new StackPanel { Spacing = 4 };
        void Line(string text)
        {
            var block = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap };
            block.Classes.Add("caption");
            lines.Children.Add(block);
        }
        if (catalog.Modules.Count == 0) Line(OptionsStrings.Options_Info_NoModules);
        else Line(string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Info_ModuleList, string.Join(", ", catalog.Modules)));
        var formats = catalog.Importers.SelectMany(i => i.Extensions).Distinct(StringComparer.OrdinalIgnoreCase).Prepend(".plakette").ToArray();
        Line(string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Info_Formats, string.Join(", ", formats)));
        // UX-006: wie man Vorlagen anderer Programme öffnen kann, wenn das Modul fehlt
        if (Core.Extensibility.LabelImport.MissingModuleExtensions(catalog) is { Count: > 0 } missing) Line(Core.Extensibility.LabelImport.ModuleHint(missing));
        foreach (var problem in catalog.Problems)
            Line(string.Format(CultureInfo.CurrentCulture, OptionsStrings.Options_Info_ModuleProblem, Path.GetFileName(problem.Path), problem.Message));
        builder.Group("", OptionsStrings.Options_Info_Modules, null, lines);

        if (UpdateNotice.Forbidden(state)) return;
        var update = new StackPanel { Spacing = 6 };
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap };
        text.Classes.Add("caption");
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        buttons.Children.Add(OptionsBuilder.Button("", OptionsStrings.Options_Update_CheckNow,
            () => Ui.Run(state, async () => await UpdateNotice.CheckNowAsync(state), OptionsStrings.Options_Update_CheckNow)));
        var download = OptionsBuilder.Button("", OptionsStrings.Options_Start_Download, () =>
        {
            var url = UpdateNotice.Last?.Url is { } own ? new Uri(own) : Help.Link(state.Settings, "Download");
            if (url is not null && Services.Shell.OpenLink(url) is { } error) state.Report(NoticeKind.Warning, error);
        });
        buttons.Children.Add(download);
        update.Children.Add(text);
        update.Children.Add(buttons);
        builder.Group("", OptionsStrings.Options_Info_Updates, OptionsStrings.Options_Update_WhatIsSent, update);
        void Show()
        {
            text.Text = UpdateNotice.Last?.Message ?? OptionsStrings.Options_Update_NotChecked;
            download.IsVisible = UpdateNotice.Last is { NewerAvailable: true };
        }
        Show();
        void OnUpdate() => Dispatcher.UIThread.Post(Show);
        page.WhileAttached(() => UpdateNotice.Changed += OnUpdate, () => UpdateNotice.Changed -= OnUpdate);
    }

    private static void OpenHelp(Control page, AppState state, string topic)
    {
        if (TopLevel.GetTopLevel(page) is Window window) HelpWindow.Show(window, state, topic);
    }
}
