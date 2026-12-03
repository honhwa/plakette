// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;

namespace Plakette.UI;

/// <summary>Eine Einstellungszeile im Windows-11-Stil: Symbol, Titel, Beschreibung, Steuerelement rechts.</summary>
public class SettingCard : ContentControl
{
    /// <summary>Titel.</summary>
    public static readonly StyledProperty<string> HeaderProperty = AvaloniaProperty.Register<SettingCard, string>(nameof(Header), "");
    /// <summary>Beschreibung unter dem Titel (leer = keine).</summary>
    public static readonly StyledProperty<string?> DescriptionProperty = AvaloniaProperty.Register<SettingCard, string?>(nameof(Description));
    /// <summary>Zeichen der Symbolschrift links (leer = keins).</summary>
    public static readonly StyledProperty<string?> GlyphProperty = AvaloniaProperty.Register<SettingCard, string?>(nameof(Glyph));

    /// <summary>Titel.</summary>
    public string Header { get => GetValue(HeaderProperty); set => SetValue(HeaderProperty, value); }
    /// <summary>Beschreibung unter dem Titel.</summary>
    public string? Description { get => GetValue(DescriptionProperty); set => SetValue(DescriptionProperty, value); }
    /// <summary>Zeichen der Symbolschrift links.</summary>
    public string? Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(SettingCard);
}

/// <summary>Eintrag der Navigation links: Symbol, Text, Abzeichen (leer = keins).</summary>
public class NavButton : RadioButton
{
    /// <summary>Zeichen der Symbolschrift.</summary>
    public static readonly StyledProperty<string?> GlyphProperty = AvaloniaProperty.Register<NavButton, string?>(nameof(Glyph));
    /// <summary>Abzeichen rechts (z. B. „!“).</summary>
    public static readonly StyledProperty<string?> BadgeProperty = AvaloniaProperty.Register<NavButton, string?>(nameof(Badge));
    /// <summary>Eigene Geometrie statt eines Zeichens der Symbolschrift (16 × 16, als Linie gezeichnet).</summary>
    public static readonly StyledProperty<Avalonia.Media.Geometry?> ShapeProperty = AvaloniaProperty.Register<NavButton, Avalonia.Media.Geometry?>(nameof(Shape));

    /// <summary>Zeichen der Symbolschrift.</summary>
    public string? Glyph { get => GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    /// <summary>Abzeichen rechts.</summary>
    public string? Badge { get => GetValue(BadgeProperty); set => SetValue(BadgeProperty, value); }
    /// <summary>Eigene Geometrie statt <see cref="Glyph"/> (für Symbole, die die Symbolschrift nicht hat).</summary>
    public Avalonia.Media.Geometry? Shape { get => GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }

    private bool _warning;

    /// <summary>Abzeichen als Warnung (gelb) statt neutral.</summary>
    public bool BadgeWarning
    {
        get => _warning;
        set
        {
            _warning = value;
            PseudoClasses.Set(":warning", value);
        }
    }

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(NavButton);
}

/// <summary>Umwandler für XAML.</summary>
public static class Converters
{
    /// <summary>Inhalt eines Knopfs als Text (für Link-Knöpfe).</summary>
    public static readonly IValueConverter ToText = new FuncValueConverter<object?, string>(o => o?.ToString() ?? "");
}
