// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Plakette.UI;
using Plakette.UI.Designer;
using Plakette.UI.Pages;

namespace Plakette.Tests.Ui;

/// <summary>
/// Oberfläche bei der kleinsten Fenstergröße (900 × 600) und in langen Sprachen: nichts überlappt oder wird mitten im
/// Wort abgeschnitten (Gesamtprüfung).
/// </summary>
public sealed class LayoutUiTests
{
    /// <summary>Hauptfenster in fester Größe und Sprache <paramref name="language"/>; die Kultur wird danach zurückgesetzt.</summary>
    private static void WithWindow(string language, double width, double height, Func<AppState, MainWindow, Task> test)
    {
        UiSession.Run(async () =>
        {
            var previous = CultureInfo.CurrentUICulture;
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
            try
            {
                using var state = AppState.OpenDemo(strict: false);
                var window = new MainWindow(state)
                {
                    SizeToContent = SizeToContent.Manual,
                    Width = width,
                    Height = height,
                };
                window.Show();
                try
                {
                    await test(state, window);
                }
                finally
                {
                    window.CloseDiscarding();
                }
            }
            finally
            {
                CultureInfo.CurrentUICulture = previous;
            }
        });
    }

    /// <summary>Lage eines Steuerelements im Fenster.</summary>
    private static Rect InWindow(Visual visual, Window window) =>
        visual.TranslatePoint(default, window) is { } at ? new Rect(at, visual.Bounds.Size) : throw new InvalidOperationException($"{visual.GetType().Name} {(visual as Control)?.Name} nicht im Fenster");

    /// <summary>Breite, die der Text ohne Begrenzung bräuchte.</summary>
    private static double NaturalWidth(TextBlock text)
    {
        var probe = new TextBlock { Text = text.Text, FontFamily = text.FontFamily, FontSize = text.FontSize, FontWeight = text.FontWeight };
        probe.Measure(Size.Infinity);
        return probe.DesiredSize.Width;
    }

    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("en")]
    public void Befehlsleiste_des_Designers_ueberlappt_bei_900_Punkten_nicht_das_Zoomfeld(string language)
    {
        WithWindow(language, 900, 600, (state, window) =>
        {
            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var page = (DesignerPage)window.PageFor("designer");
            var zoom = InWindow(page.ZoomPanel, window);
            var bar = InWindow(page.CommandPanel.FindAncestorOfType<Border>()!, window);
            // UX-005: eine Zeile – was nicht passt, steht im Menü „Weitere Befehle“
            var all = page.CommandPanel.Children.OfType<Button>().Where(b => !ReferenceEquals(b, page.CommandPanel.MoreButton)).ToList();
            Assert.True(all.Count >= 12, "Befehlsknöpfe fehlen");
            var commands = all.Where(b => !page.CommandPanel.Hidden.Contains(b)).Append(page.CommandPanel.MoreButton).ToList();
            Assert.NotEmpty(page.CommandPanel.Hidden);
            Assert.True(page.CommandPanel.Bounds.Height < 60, $"Befehlsleiste hat mehrere Zeilen ({page.CommandPanel.Bounds.Height})");
            foreach (var command in commands)
            {
                var at = InWindow(command, window);
                Assert.False(at.Intersects(zoom), $"{command.Name} überlappt das Zoomfeld ({at} / {zoom})");
                Assert.True(bar.Contains(at), $"{command.Name} liegt außerhalb der Befehlsleiste ({at} / {bar})");
            }
            // Keine zwei Knöpfe übereinander
            for (int i = 0; i < commands.Count; i++)
                for (int j = i + 1; j < commands.Count; j++)
                    Assert.False(InWindow(commands[i], window).Intersects(InWindow(commands[j], window)), $"{commands[i].Name} / {commands[j].Name}");
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    public void Knopf_Etikett_anlegen_ist_bei_900_Punkten_ganz_zu_sehen(string language)
    {
        WithWindow(language, 900, 600, (state, window) =>
        {
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var page = (StartPage)window.PageFor("start");
            // C15: der bisherige Bereich steht hinter „Überspringen“
            page.Chooser.Show(Plakette.UI.PrinterUx.ChooserStep.Classic);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            var button = page.CreateButton;
            var label = button.GetVisualDescendants().OfType<TextBlock>().Last();
            Assert.True(label.Bounds.Width + 0.5 >= NaturalWidth(label), $"„{label.Text}“ ist gekürzt ({label.Bounds.Width} < {NaturalWidth(label)})");
            // Der Text liegt ganz im Knopf, der Knopf ganz in der Karte (sonst schneidet der Knopf ihn ab)
            var at = InWindow(button, window);
            var text = InWindow(label, window);
            Assert.True(text.Left >= at.Left - 0.5 && text.Right <= at.Right + 0.5, $"„{label.Text}“ ragt aus dem Knopf ({text} / {at})");
            var card = InWindow(button.FindAncestorOfType<Border>(includeSelf: false)!, window);
            Assert.True(card.Contains(at), $"Knopf ragt aus der Karte ({at} / {card})");
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("en")]
    [InlineData("zh-Hans")]
    public void Platzhalter_der_Zeichenbreite_passt_bei_900_Punkten_ganz_ins_Feld(string language)
    {
        WithWindow(language, 900, 600, (state, window) =>
        {
            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            var page = (DesignerPage)window.PageFor("designer");
            var text = state.Document.Items.OfType<Plakette.Core.Model.TextItem>().First();
            page.Session.Edit(_ => text.FontWidthMm = null);
            page.Session.Select([text.Id]);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var box = page.Properties.GetVisualDescendants().OfType<TextBox>()
                .Single(b => b.PlaceholderText == Plakette.Core.Resources.DesignerStrings.Designer_Props_SameAsHeight);
            Assert.Equal("", box.Text ?? "");
            var placeholder = box.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_Placeholder");
            Assert.True(placeholder.IsEffectivelyVisible);
            // Zu lang würde mit Auslassungspunkten gekürzt (zentraler Stil), nie mitten im Wort abgeschnitten – hier passt er ganz
            Assert.Equal(TextTrimming.CharacterEllipsis, placeholder.TextTrimming);
            Assert.True(placeholder.Bounds.Width + 0.5 >= NaturalWidth(placeholder),
                $"„{placeholder.Text}“ passt nicht ({placeholder.Bounds.Width} < {NaturalWidth(placeholder)})");
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData("es", "Insertar marcador de posición")]
    [InlineData("fr", "Insérer un espace réservé")]
    [InlineData("de", "Platzhalter einfügen")]
    [InlineData("en", "Insert placeholder")]
    [InlineData("zh-Hans", "插入占位符")]
    public void Knopf_Platzhalter_einfuegen_nutzt_den_Glossarbegriff_und_kuerzt_mit_Tooltip(string language, string expected)
    {
        WithWindow(language, 900, 600, (state, window) =>
        {
            window.ShowPage("designer");
            Dispatcher.UIThread.RunJobs();
            var page = (DesignerPage)window.PageFor("designer");
            var text = state.Document.Items.OfType<Plakette.Core.Model.TextItem>().First();
            page.Session.Select([text.Id]);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            var button = page.Properties.GetVisualDescendants().OfType<DropDownButton>()
                .Single(b => Equals(ToolTip.GetTip(b), expected));
            var label = Assert.IsType<TextBlock>(button.Content);
            Assert.Equal(expected, label.Text);
            Assert.Equal(TextTrimming.CharacterEllipsis, label.TextTrimming);
            // Ganz in der Karte: zu lang wird gekürzt (voller Text im Tooltip), nie über den Rand hinaus
            var card = InWindow(button.FindAncestorOfType<Border>(includeSelf: false)!, window);
            Assert.True(card.Contains(InWindow(button, window)), $"Knopf ragt aus der Karte ({InWindow(button, window)} / {card})");
            Assert.True(InWindow(button, window).Contains(InWindow(label, window)), "Text ragt aus dem Knopf");
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Gesperrter_Pfeil_eines_Zahlenfelds_hat_keine_graue_Flaeche(bool dark)
    {
        UiSession.Run(() =>
        {
            Plakette.UI.Theme.ThemeManager.Force(dark);
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            window.Show();
            try
            {
                window.ShowPage("drucken");
                Dispatcher.UIThread.RunJobs();
                var page = (PrintPage)window.PageFor("drucken");
                page.CopiesBox.Value = 1;
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var decrease = page.CopiesBox.GetVisualDescendants().OfType<RepeatButton>().Single(b => b.Name == "PART_DecreaseButton");
                var increase = page.CopiesBox.GetVisualDescendants().OfType<RepeatButton>().Single(b => b.Name == "PART_IncreaseButton");
                Assert.False(decrease.IsEffectivelyEnabled);
                Assert.True(increase.IsEffectivelyEnabled);
                var presenter = decrease.GetVisualDescendants().OfType<ContentPresenter>().First(p => p.Name == "PART_ContentPresenter");
                Assert.Equal(Colors.Transparent, Assert.IsAssignableFrom<ISolidColorBrush>(presenter.Background).Color);
            }
            finally
            {
                window.CloseDiscarding();
                Plakette.UI.Theme.ThemeManager.Force(false);
            }
        });
    }

    [Theory]
    // Waagerecht: Zahl rechts vom Strich
    [InlineData(10, 20, 100, true, true)]
    [InlineData(-5, 20, 100, true, false)]
    [InlineData(85, 20, 100, true, false)]
    [InlineData(77, 20, 100, true, true)]
    // Senkrecht: Zahl gedreht über dem Strich
    [InlineData(50, 20, 100, false, true)]
    [InlineData(20, 20, 100, false, false)]
    [InlineData(102, 20, 100, false, true)]
    [InlineData(104, 20, 100, false, false)]
    public void Lineal_beschriftet_nur_ganz_sichtbare_Zahlen(double at, double textWidth, double length, bool horizontal, bool fits) =>
        Assert.Equal(fits, RulerBar.LabelFits(at, textWidth, length, horizontal));
}
