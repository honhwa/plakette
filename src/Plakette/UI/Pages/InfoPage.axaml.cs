// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Plakette.Core.Resources;
using Plakette.Services;

namespace Plakette.UI.Pages;

/// <summary>
/// Info (Spezifikation §9.3): Version und Build, Herausgeber, Lizenz MIT, Fremdlizenzen (eingebettete
/// THIRD-PARTY-NOTICES.txt), Repository.
/// </summary>
public partial class InfoPage : UserControl, IPage
{
    private readonly AppState _state = null!;

    /// <summary>Für den XAML-Vorschauer.</summary>
    public InfoPage() => InitializeComponent();

    internal InfoPage(AppState state)
    {
        InitializeComponent();
        _state = state;
        VersionText.Text = AppInfo.Build.Length > 0
            ? string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Info_VersionBuild, AppInfo.Version, AppInfo.Build, Environment.Version.ToString(3))
            : string.Format(CultureInfo.CurrentCulture, PageStrings.Page_Info_Version, AppInfo.Version, Environment.Version.ToString(3));
        Options.InfoExtras.Attach(this, state, ExtrasHost);
    }

    /// <inheritdoc/>
    public void OnShown() { }

    /// <inheritdoc/>
    public void OnHidden() { }

    /// <inheritdoc/>
    public Task PrepareScreenshotAsync() => Ui.IdleAsync();

    private void OpenWebsite_Click(object? sender, RoutedEventArgs e) => Open(AppInfo.WebsiteUrl);

    private void OpenRepository_Click(object? sender, RoutedEventArgs e) => Open(AppInfo.RepositoryUrl);

    private void OpenFileFormat_Click(object? sender, RoutedEventArgs e) => Open(AppInfo.FileFormatUrl);

    /// <summary>Die eigene Lizenz (LICENSE.txt neben dem Programm, sonst eingebettet) – ohne Browser und Netz.</summary>
    private void OpenLicense_Click(object? sender, RoutedEventArgs e)
    {
        if (ThirdPartyNotices.Open(ThirdPartyNotices.LicenseFileName) is { } error) _state.Report(NoticeKind.Warning, error);
    }

    /// <summary>Die Lizenztexte der mitgelieferten Bibliotheken (THIRD-PARTY-NOTICES.txt).</summary>
    private void OpenNotices_Click(object? sender, RoutedEventArgs e)
    {
        if (ThirdPartyNotices.Open() is { } error) _state.Report(NoticeKind.Warning, error);
    }

    private void Open(string url)
    {
        if (Shell.OpenLink(new Uri(url)) is { } error) _state.Report(NoticeKind.Warning, error);
    }
}
