// SPDX-License-Identifier: MIT
using System.Diagnostics;
using Plakette.Core.Resources;

namespace Plakette.Services;

/// <summary>Browser, Dateimanager und Standardprogramme – mit Fehlermeldung statt Ausnahme.</summary>
internal static class Shell
{
    /// <summary>Öffnet einen http(s)-Link im Standardbrowser. Andere Schemas werden nie geöffnet. Fehlermeldung oder null.</summary>
    public static string? OpenLink(Uri link)
    {
        if (!link.IsAbsoluteUri || (link.Scheme != Uri.UriSchemeHttps && link.Scheme != Uri.UriSchemeHttp) || link.IsUnc)
            return Strings.App_Shell_OnlyHttpLinks;
        try
        {
            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                var info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "/usr/bin/open" : "xdg-open") { UseShellExecute = false };
                info.ArgumentList.Add(link.AbsoluteUri);
                Process.Start(info)?.Dispose();
            }
            else Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true })?.Dispose();
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return string.Format(Strings.App_Shell_BrowserFailed, ex.Message);
        }
    }

    /// <summary>Ordner im Dateimanager zeigen (Datei markiert, wenn es sie gibt und das System das kann). Fehlermeldung oder null.</summary>
    public static string? ShowInExplorer(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // explorer.exe liest seine Befehlszeile selbst (/select,"pfad") – nicht über ArgumentList
                var arguments = File.Exists(path) ? $"/select,\"{path}\"" : $"\"{(Directory.Exists(path) ? path : Path.GetDirectoryName(path))}\"";
                Process.Start(new ProcessStartInfo("explorer.exe", arguments) { UseShellExecute = true })?.Dispose();
            }
            else if (OperatingSystem.IsMacOS())
            {
                var info = new ProcessStartInfo("/usr/bin/open") { UseShellExecute = false };
                if (File.Exists(path)) info.ArgumentList.Add("-R");
                info.ArgumentList.Add(path);
                Process.Start(info)?.Dispose();
            }
            else
            {
                var folder = Directory.Exists(path) ? path : Path.GetDirectoryName(path) ?? path;
                var info = new ProcessStartInfo("xdg-open") { UseShellExecute = false };
                info.ArgumentList.Add(folder);
                Process.Start(info)?.Dispose();
            }
            return null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return string.Format(Strings.App_Shell_FolderFailed, ex.Message);
        }
    }

    /// <summary>Öffnet eine Datei mit dem zugehörigen Programm (Lizenztexte im Texteditor).</summary>
    public static void OpenFile(string path)
    {
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            var info = new ProcessStartInfo(OperatingSystem.IsMacOS() ? "/usr/bin/open" : "xdg-open") { UseShellExecute = false };
            info.ArgumentList.Add(path);
            Process.Start(info)?.Dispose();
        }
        else Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
    }
}
