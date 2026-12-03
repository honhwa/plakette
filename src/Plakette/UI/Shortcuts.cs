// SPDX-License-Identifier: MIT
using Avalonia.Input;
using Plakette.Core.Resources;

namespace Plakette.UI;

/// <summary>
/// Die Primärtaste der Tastenkürzel: unter macOS die Befehlstaste (⌘, <see cref="KeyModifiers.Meta"/>), sonst Strg –
/// wie <c>PlatformHotkeyConfiguration.CommandModifiers</c> von Avalonia für Eingabefelder. Kürzel in Menüs zeigen
/// dieselbe Taste an.
/// </summary>
internal static class Shortcuts
{
    /// <summary>Die Primärtaste auf diesem System.</summary>
    public static KeyModifiers Primary => PrimaryFor(OperatingSystem.IsMacOS());

    /// <summary>Die Primärtaste unter macOS (<paramref name="mac"/>) bzw. Windows und Linux.</summary>
    internal static KeyModifiers PrimaryFor(bool mac) => mac ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>Kürzel mit der Primärtaste für ein Menü (<see cref="KeyGesture.Parse"/>), z. B. „Ctrl+C“ bzw. „Cmd+C“.</summary>
    public static string Gesture(string key) => GestureFor(OperatingSystem.IsMacOS(), key);

    /// <summary>Wie <see cref="Gesture"/> für macOS (<paramref name="mac"/>) bzw. Windows und Linux.</summary>
    internal static string GestureFor(bool mac, string key) => (mac ? "Cmd+" : "Ctrl+") + key;

    /// <summary>Kürzel mit der Primärtaste als Text für die Oberfläche: „⌘F“ unter macOS, sonst „Strg+F“ (Sprache der Oberfläche).</summary>
    public static string Display(string key) => DisplayFor(OperatingSystem.IsMacOS(), key);

    /// <summary>Wie <see cref="Display"/> für macOS (<paramref name="mac"/>) bzw. Windows und Linux.</summary>
    internal static string DisplayFor(bool mac, string key) => mac ? "⌘" + key : CanvasStrings.Canvas_Key_Ctrl + "+" + key;

    /// <summary>Primärtaste+F (Suchen)?</summary>
    public static bool IsFind(KeyEventArgs e) => e.Key == Key.F && e.KeyModifiers == Primary;
}

/// <summary>Eine Seite mit Suchfeld: Strg+F (macOS ⌘F) setzt den Fokus hinein.</summary>
internal interface ISearchPage
{
    /// <summary>Setzt den Fokus ins Suchfeld und markiert den Text; false, wenn es gerade keins gibt.</summary>
    bool FocusSearch();
}
