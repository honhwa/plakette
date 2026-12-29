// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.UI.Options;

/// <summary>Ein Thema der Hilfe.</summary>
/// <param name="Id">Kennung (Schlüssel <c>Options_Help_&lt;Id&gt;_Title</c> und <c>_Body</c>).</param>
internal sealed record HelpTopic(string Id)
{
    /// <summary>Titel in der Sprache der Oberfläche.</summary>
    public string Title => OptionsStrings.ResourceManager.GetString($"Options_Help_{Id}_Title", OptionsStrings.Culture) ?? Id;

    /// <summary>
    /// Text in der Sprache der Oberfläche: Absätze durch Leerzeilen getrennt, „• “ für Aufzählungen, „## “ für Zwischentitel;
    /// <c>{0}</c> = Webseite der Setzerei.
    /// </summary>
    public string Body => string.Format(CultureInfo.InvariantCulture,
        OptionsStrings.ResourceManager.GetString($"Options_Help_{Id}_Body", OptionsStrings.Culture) ?? "", AppInfo.SetzereiUrl);
}

/// <summary>
/// Hilfe in der App (Kapitel 14 UI-179 ff., UI-701, IC-385): offline, in allen fünf Sprachen, als Texte der Sprachdateien.
/// F1 öffnet das Thema der aktuellen Seite bzw. des Bereichs mit <see cref="TopicProperty"/>; Links ins Netz
/// (Anleitungen, Support, Startseite) sind per Einstellung bzw. Richtlinie austauschbar (SE-142).
/// </summary>
internal static class Help
{
    /// <summary>Hilfethema eines Bereichs der Oberfläche (F1 innerhalb des Bereichs öffnet dieses Thema).</summary>
    public static readonly AttachedProperty<string?> TopicProperty =
        AvaloniaProperty.RegisterAttached<Control, string?>("Topic", typeof(Help));

    /// <summary>Setzt das Hilfethema eines Bereichs.</summary>
    public static void SetTopic(Control control, string? topic) => control.SetValue(TopicProperty, topic);

    /// <summary>Das Hilfethema eines Bereichs.</summary>
    public static string? GetTopic(Control control) => control.GetValue(TopicProperty);

    /// <summary>Thema über die Setzerei; fehlt, wenn die Verbindung abgeschaltet ist.</summary>
    public const string ServerTopic = "server";

    /// <summary>Alle Themen in der Reihenfolge der Liste.</summary>
    public static IReadOnlyList<HelpTopic> Topics { get; } =
    [
        new("start"), new("designer"), new("data"), new("print"), new("printers"), new("settings"), new("files"),
        new(ServerTopic), new("shortcuts"), new("commandline"), new("admin"), new("privacy"), new("support"),
    ];

    /// <summary>Die Themen für diese Einstellungen: Ist die Verbindung zur Setzerei abgeschaltet, bietet auch die Hilfe keine an.</summary>
    public static IReadOnlyList<HelpTopic> TopicsFor(PlaketteSettings settings) =>
        settings.ServerDisabled ? [.. Topics.Where(t => t.Id != ServerTopic)] : Topics;

    /// <summary>Thema je Seite (Kürzel aus <see cref="MainWindow.PageSlugs"/>).</summary>
    public static string TopicForPage(string slug) => slug switch
    {
        "designer" or "formulare" => "designer",
        // B14: die Bibliothek gehört zu den Dateien
        "bibliothek" => "files",
        // Gespeicherte Datenquellen gehören zu den Daten
        "datenquellen" => "data",
        "drucken" => "print",
        "drucker" => "printers",
        // B19: der Verlauf gehört zum Drucken
        "verlauf" => "print",
        "einstellungen" => "settings",
        "info" => "support",
        _ => "start",
    };

    /// <summary>Das Thema für F1: das nächste <see cref="TopicProperty"/> über dem fokussierten Element, sonst das der Seite.</summary>
    public static string TopicFor(Visual? focused, string pageSlug)
    {
        for (var visual = focused; visual is not null; visual = visual.GetVisualParent())
            if (visual is Control control && GetTopic(control) is { Length: > 0 } topic) return topic;
        return TopicForPage(pageSlug);
    }

    /// <summary>Thema mit Kennung aus <paramref name="topics"/>, ohne Angabe aus allen (unbekannt: Erste Schritte).</summary>
    public static HelpTopic Find(string? id, IReadOnlyList<HelpTopic>? topics = null) => (topics ?? Topics).FirstOrDefault(t => t.Id == id) ?? Topics[0];

    /// <summary>Die Themen aus <paramref name="topics"/> (ohne Angabe: aus allen), deren Titel oder Text <paramref name="query"/> enthalten (ohne Groß-/Kleinschreibung); leer = alle.</summary>
    public static IReadOnlyList<HelpTopic> Search(string? query, IReadOnlyList<HelpTopic>? topics = null)
    {
        var text = query?.Trim() ?? "";
        topics ??= Topics;
        if (text.Length == 0) return topics;
        return topics.Where(t => t.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                                 || t.Body.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
    }

    // ================= Links =================

    /// <summary>Standardadressen der Links (ohne Eintrag: kein Link, der Knopf fehlt).</summary>
    private static readonly IReadOnlyDictionary<string, string> DefaultLinks = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["UserGuide"] = AppInfo.RepositoryUrl + "/blob/main/docs/usage.md",
        ["KnowledgeBase"] = AppInfo.RepositoryUrl + "/tree/main/docs",
        ["Support"] = AppInfo.RepositoryUrl + "/blob/main/SUPPORT.md",
        ["HomePage"] = AppInfo.WebsiteUrl,
        ["Download"] = AppInfo.RepositoryUrl + "/releases/latest",
    };

    /// <summary>
    /// Adresse eines Links (<see cref="SettingsStore.LinkKeys"/>): aus den Einstellungen bzw. einer Richtlinie, sonst der
    /// Standard; null, wenn es keinen gibt (z. B. „Training“ ohne eigene Adresse).
    /// </summary>
    public static Uri? Link(PlaketteSettings settings, string key)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var url = settings.Links.TryGetValue(key, out var own) ? own : DefaultLinks.GetValueOrDefault(key);
        return url is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps ? uri : null;
    }

    /// <summary>Öffnet einen Link im Browser (mit Meldung bei einem Fehler).</summary>
    public static void OpenLink(AppState state, string key)
    {
        if (Link(state.Settings, key) is not { } uri) return;
        if (Services.Shell.OpenLink(uri) is { } error) state.Report(NoticeKind.Warning, error);
    }
}
