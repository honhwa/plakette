// SPDX-License-Identifier: MIT
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.UI;
using Plakette.UI.Pages;
using Plakette.UI.Theme;

namespace Plakette.Tests.Ui;

/// <summary>
/// UX-008/UX-030: Der Akzentknopf „Drucken“ hat in beiden Themes mindestens 4,5:1 Kontrast (WCAG AA) – im dunklen Theme
/// schwarze Schrift auf hellem Akzent; Tertiärtext im hellen Theme ebenso.
/// </summary>
public sealed class ThemeContrastUiTests
{
    private static double Luminance(Color c)
    {
        static double Channel(byte v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(c.R) + 0.7152 * Channel(c.G) + 0.0722 * Channel(c.B);
    }

    private static Color Over(Color fg, Color bg)
    {
        double a = fg.A / 255.0;
        return Color.FromRgb((byte)Math.Round(fg.R * a + bg.R * (1 - a)), (byte)Math.Round(fg.G * a + bg.G * (1 - a)), (byte)Math.Round(fg.B * a + bg.B * (1 - a)));
    }

    internal static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [Fact]
    public void Druckknopf_und_Tertiaertext_haben_genug_Kontrast_in_beiden_Themes()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                foreach (bool dark in new[] { true, false })
                {
                    ThemeManager.Force(dark);
                    window.ShowPage("drucken");
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var print = (PrintPage)window.PageFor("drucken");
                    var presenter = print.PrintButton.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
                    var background = Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color;
                    var foreground = Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Foreground).Color;
                    double ratio = Contrast(foreground, background);
                    Assert.True(ratio >= 4.5, $"{(dark ? "dunkel" : "hell")}: Druckknopf {foreground} auf {background} = {ratio:0.00}:1");

                    Assert.True(window.TryFindResource("TextFillColorTertiaryBrush", window.ActualThemeVariant, out var tertiary));
                    Assert.True(window.TryFindResource("ApplicationBackgroundBrush", window.ActualThemeVariant, out var back));
                    var bg = ((ISolidColorBrush)back!).Color;
                    double tertiaryRatio = Contrast(Over(((ISolidColorBrush)tertiary!).Color, bg), bg);
                    Assert.True(tertiaryRatio >= 4.5, $"{(dark ? "dunkel" : "hell")}: Tertiärtext {tertiaryRatio:0.00}:1");
                }
            }
            finally
            {
                ThemeManager.Force(dark: false);
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Gesperrter_Akzentknopf_sieht_in_beiden_Themes_gesperrt_aus()
    {
        // C13 (Hinweis aus C1): Button.accent hatte keinen Zustand :disabled, ein gesperrtes „Drucken“ wirkte aktiv
        UiSession.Run(() =>
        {
            var enabled = new Button { Content = "A" };
            enabled.Classes.Add("accent");
            var disabled = new Button { Content = "B", IsEnabled = false };
            disabled.Classes.Add("accent");
            var window = new Window { Width = 300, Height = 200, Content = new StackPanel { Children = { enabled, disabled } } };
            window.Show();
            try
            {
                foreach (bool dark in new[] { true, false })
                {
                    ThemeManager.Force(dark);
                    Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var on = Presenter(enabled);
                    var off = Presenter(disabled);
                    Assert.True(window.TryFindResource("AccentButtonBackgroundDisabled", window.ActualThemeVariant, out var background));
                    Assert.True(window.TryFindResource("AccentButtonForegroundDisabled", window.ActualThemeVariant, out var foreground));
                    Assert.Equal(((ISolidColorBrush)background!).Color, Assert.IsAssignableFrom<ISolidColorBrush>(off.Background).Color);
                    Assert.Equal(((ISolidColorBrush)foreground!).Color, Assert.IsAssignableFrom<ISolidColorBrush>(off.Foreground).Color);
                    Assert.NotEqual(Assert.IsAssignableFrom<ISolidColorBrush>(on.Background).Color, Assert.IsAssignableFrom<ISolidColorBrush>(off.Background).Color);
                }
            }
            finally
            {
                ThemeManager.Force(dark: false);
                window.Close();
            }
        });

        static ContentPresenter Presenter(Button button) =>
            button.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
    }
}
