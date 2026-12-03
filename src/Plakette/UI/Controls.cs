// SPDX-License-Identifier: MIT
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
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

    // Rand, Innenabstand, Symbol und Abstand zum Steuerelement, dazu so viel Platz, wie Titel und Beschreibung mindestens behalten
    private const double ReservedForText = 260;
    // Schmaler wird das Steuerelement nie
    private const double MinContentWidth = 120;

    private ContentPresenter? _presenter;

    /// <inheritdoc/>
    protected override Type StyleKeyOverride => typeof(SettingCard);

    /// <inheritdoc/>
    protected override void OnApplyTemplate(TemplateAppliedEventArgs e)
    {
        base.OnApplyTemplate(e);
        _presenter = e.NameScope.Find<ContentPresenter>("CP");
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        // Schmales Fenster: Eine umbrechende Knopfreihe rechts bekommt eine Höchstbreite, damit sie umbricht, statt über den
        // Rand der Karte hinaus abgeschnitten zu werden (Steuerelemente fester Breite behalten ihre Breite)
        if (_presenter is not null && Content is WrapPanel)
        {
            double limit = double.IsFinite(availableSize.Width) ? Math.Max(MinContentWidth, availableSize.Width - ReservedForText) : double.PositiveInfinity;
            if (_presenter.MaxWidth != limit) _presenter.MaxWidth = limit;
        }
        return base.MeasureOverride(availableSize);
    }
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
