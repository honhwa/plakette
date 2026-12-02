// SPDX-License-Identifier: MIT
using System.Globalization;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Avalonia.Threading;
using Plakette.Core.Devices;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Resources;
using Plakette.UI;
using Plakette.UI.Pages;
using Plakette.UI.PrinterUx;

namespace Plakette.Tests.Ui;

/// <summary>
/// Spezifikation 0.3 §7 C16c ohne Bildschirm: (1) Die Warnung „Neu – noch nicht an echten Druckern geprüft“ und gleichbedeutende
/// Hinweise erscheinen nirgends mehr in der App (Kacheln, Neues Etikett, Druckerkarten, Chip, Übersicht); der Prüfstand
/// bleibt nur in Profil und Doku. (2) Eigene Symbole: je Druckerart, Druckergruppe, Anschluss und Material ein lesbares,
/// unterscheidbares Symbol im 24×24-Raster, eingesetzt auf Kacheln, Druckerkarten (mit Abzeichen des Anschlusses), im Chip
/// und in der Übersicht. Nie ein echter Drucker: Warteschlangen nur als Einträge der Einstellungen, Netz nur 127.0.0.1.
/// </summary>
public sealed class PrinterUxSymbolTests
{
    /// <summary>Hauptfenster mit Demo-Zustand und den Druckern aus <see cref="TestPrinters"/>.</summary>
    private static void WithWindow(Action<AppState, MainWindow> test) =>
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            state.UpdateSettings(s => s with { Printers = [.. s.Printers, .. TestPrinters] });
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                Dispatcher.UIThread.RunJobs();
                test(state, window);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });

    /// <summary>Je Anschluss ein Drucker, dazu ungeprüfte Familien (P-touch, QL, cab, Emulation) und eine Gruppe.</summary>
    private static readonly PrinterDefinition[] TestPrinters =
    [
        new("pt", "Beschriftung", PrinterKind.System, "Brother PT-P710BT") { Language = PrinterLanguage.BrotherPt, ProfileId = "brother-pt-p710bt" },
        new("ql", "Adressen", PrinterKind.Network, "127.0.0.1:9100") { Language = PrinterLanguage.BrotherQl, ProfileId = "brotherql-62mm", Dpi = 300 },
        new("cab", "Lager", PrinterKind.File, "C:\\Plakette\\lager.jscript") { Language = PrinterLanguage.Jscript, ProfileId = "jscript-4in" },
        new("emu", "Versand", PrinterKind.Serial, "COM3:9600,8,N,1") { Language = PrinterLanguage.Zpl, ProfileId = "honeywell-zsim" },
        new("grp", "Gruppe", PrinterKind.Group, "") { Members = ["pt", "ql"] },
    ];

    /// <summary>Alle Texte und Tooltips unter <paramref name="root"/>.</summary>
    private static List<string> Texts(ILogical root)
    {
        var texts = new List<string>();
        foreach (var control in root.GetLogicalDescendants().OfType<Control>().Prepend(root as Control).OfType<Control>())
        {
            if (control is TextBlock { Text: { } text }) texts.Add(text);
            if (ToolTip.GetTip(control) is string tip) texts.Add(tip);
        }
        return texts;
    }

    /// <summary>
    /// Kernstücke der entfernten Texte (<c>PrinterUx_Status_NotChecked</c>, <c>…_NewUnchecked</c>, <c>…_NotCheckedTip</c>,
    /// <c>…_Established</c>, <c>Device_Profile_NotChecked</c>) in allen fünf Sprachen; so fällt auch ein Hinweis auf, der
    /// in einer anderen Familie oder mit anderem Anfang zurückkommt.
    /// </summary>
    private static readonly string[] HardwareWarningParts =
    [
        // en
        "real printer", "New –", "Plakette 0.2",
        // de
        "echten Druckern", "echten Drucker", "Neu –",
        // es
        "impresoras reales", "impresora real", "Nuevo:",
        // fr
        "vraies imprimantes", "vraie imprimante", "Nouveau –",
        // zh-Hans
        "真实打印机", "实际打印机", "新增 –",
    ];

    /// <summary>
    /// Kein Text sagt mehr „noch nicht an echten Druckern geprüft“, „Neu – …“ oder „Seit Plakette 0.2“ – in keiner der fünf
    /// Sprachen (der Hinweis der Emulationen, dass ihre Befehle ungeprüft sind, betrifft die Befehlsliste und bleibt).
    /// </summary>
    private static void AssertNoHardwareWarning(ILogical root)
    {
        var texts = Texts(root);
        Assert.NotEmpty(texts);
        foreach (var text in texts)
            AssertNoHardwareWarning(text);
    }

    /// <summary>Ein einzelner Text enthält kein Kernstück der entfernten Hardware-Warnung.</summary>
    private static void AssertNoHardwareWarning(string text)
    {
        foreach (var part in HardwareWarningParts)
            Assert.False(text.Contains(part, StringComparison.OrdinalIgnoreCase), $"„{part}“ in „{text}“");
    }

    [Fact]
    public void Symbole_sind_lesbar_im_Raster_und_unterscheidbar()
    {
        UiSession.Run(() =>
        {
            var all = DeviceIcons.All().ToList();
            // Je Druckerart, Gruppe, Anschluss, Material und das allgemeine Etikett
            Assert.Equal(Enum.GetValues<DeviceType>().Length + 1 + DeviceIcons.Connections.Count + Enum.GetValues<MediaKind>().Length + 1, all.Count);
            Assert.Equal(all.Count, all.Select(i => i.Icon.Outline).Distinct(StringComparer.Ordinal).Count());
            foreach (var (name, icon) in all)
            {
                foreach (var data in new[] { icon.Outline, icon.Accent }.OfType<string>())
                {
                    var bounds = Geometry.Parse(data).Bounds;
                    Assert.True(bounds.Width > 0 || bounds.Height > 0, name);
                    // Strich 1,5 mit runden Enden: die Linien bleiben mindestens 0,75 vom Rand des 24×24-Rasters
                    Assert.True(bounds.Left >= 0.75 && bounds.Top >= 0.75 && bounds.Right <= 23.25 && bounds.Bottom <= 23.25, $"{name}: {bounds}");
                }
            }
            // Jeder Anschluss eines eingerichteten Druckers hat ein Symbol, die Gruppe keins (sie hat ein eigenes Gerät)
            Assert.Equal(ConnectionKinds.SystemQueue, DeviceIcons.ConnectionOf(PrinterKind.System));
            Assert.Equal(ConnectionKinds.Network, DeviceIcons.ConnectionOf(PrinterKind.Network));
            Assert.Equal(ConnectionKinds.File, DeviceIcons.ConnectionOf(PrinterKind.File));
            Assert.Equal(ConnectionKinds.Serial, DeviceIcons.ConnectionOf(PrinterKind.Serial));
            Assert.Equal(ConnectionKinds.None, DeviceIcons.ConnectionOf(PrinterKind.Group));
        });
    }

    [Fact]
    public void Texte_der_Hardware_Warnung_gibt_es_nicht_mehr()
    {
        Assert.Null(PrinterUxStrings.ResourceManager.GetString("PrinterUx_Status_NotChecked"));
        Assert.Null(PrinterUxStrings.ResourceManager.GetString("PrinterUx_Status_NewUnchecked"));
        Assert.Null(PrinterUxStrings.ResourceManager.GetString("PrinterUx_Status_NotCheckedTip"));
        Assert.Null(DeviceStrings.ResourceManager.GetString("Device_Profile_NotChecked"));
        // Der Prüfstand bleibt im Profil (für Doku und Tests)
        Assert.True(PrinterFamilies.Find("brother-pt")!.NotCheckedOnHardware);
    }

    [Fact]
    public void Neues_Etikett_ohne_Hardware_Warnung_mit_Symbolen()
    {
        WithWindow((state, window) =>
        {
            window.ShowPage("start");
            Dispatcher.UIThread.RunJobs();
            var start = (StartPage)window.PageFor("start");
            var chooser = start.Chooser;
            AssertNoHardwareWarning(start);
            // Kacheln: Symbol der Art und Material mit Symbol
            foreach (var (type, tile) in chooser.TypeTiles)
            {
                var tags = tile.GetLogicalDescendants().OfType<Control>().Select(c => c.Tag).ToList();
                Assert.Contains(type, tags);
                Assert.Contains(PrinterFamilies.All.First(f => f.Type == type).Media, tags);
            }
            // Meine Drucker: Symbol der Art mit Abzeichen des Anschlusses
            var ptButton = chooser.PrinterButtons.Single(b => (b.Tag as PrinterDefinition)?.Id == "pt");
            var ptTags = ptButton.GetLogicalDescendants().OfType<Control>().Select(c => c.Tag).ToList();
            Assert.Contains(DeviceType.TapeLabeler, ptTags);
            Assert.Contains(ConnectionKinds.SystemQueue, ptTags);
            var qlButton = chooser.PrinterButtons.Single(b => (b.Tag as PrinterDefinition)?.Id == "ql");
            Assert.Contains(ConnectionKinds.Network, qlButton.GetLogicalDescendants().OfType<Control>().Select(c => c.Tag));

            // Schritt 2 jeder Art: Kopf mit Material und Anschlüssen als Symbole, ohne Warnung
            foreach (var type in PrinterFamilies.Types)
            {
                chooser.ChooseType(type);
                Dispatcher.UIThread.RunJobs();
                AssertNoHardwareWarning(start);
                var family = chooser.Family!;
                var tags = start.GetLogicalDescendants().OfType<Control>().Where(c => c.Classes.Contains("familySymbols"))
                    .SelectMany(r => r.GetLogicalDescendants().OfType<Control>()).Select(c => c.Tag).ToList();
                Assert.Contains(family.Media, tags);
                foreach (var connection in DeviceIcons.Connections)
                    Assert.Equal(family.Connections.HasFlag(connection), tags.Contains(connection));
            }
        });
    }

    [Fact]
    public void Druckerkarten_zeigen_Art_Anschluss_und_keine_Hardware_Warnung()
    {
        WithWindow((state, window) =>
        {
            window.ShowPage("drucker");
            Dispatcher.UIThread.RunJobs();
            var page = (PrintersPage)window.PageFor("drucker");
            AssertNoHardwareWarning(page);
            var expected = new Dictionary<string, (DeviceType? Type, ConnectionKinds Connection)>
            {
                ["pt"] = (DeviceType.TapeLabeler, ConnectionKinds.SystemQueue),
                ["ql"] = (DeviceType.LabelRoll, ConnectionKinds.Network),
                ["cab"] = (DeviceType.Industrial, ConnectionKinds.File),
                ["emu"] = (DeviceType.Industrial, ConnectionKinds.Serial),
                ["grp"] = (null, ConnectionKinds.None),
            };
            foreach (var (id, (type, connection)) in expected)
            {
                var card = page.Cards.Single(c => c.PrinterId == id);
                Assert.Equal(connection, card.ShownConnection);
                var tags = card.KindCircle.GetLogicalDescendants().OfType<Control>().Select(c => c.Tag).ToList();
                if (type is { } t) Assert.Contains(t, tags);
                else Assert.DoesNotContain(tags, tag => tag is DeviceType);
                if (connection != ConnectionKinds.None) Assert.Contains(connection, tags);
                // Hinweis des Profils ja, Prüfstand nein
                AssertNoHardwareWarning(card.NotesText.Text ?? "");
            }

            // Drucker hinzufügen: Erklärung jeder Art ohne Warnung, Knöpfe mit dem Symbol ihres Anschlusses
            foreach (var type in PrinterFamilies.Types)
            {
                page.ChooseGuideType(type);
                AssertNoHardwareWarning(page.GuidePanel);
                var family = page.GuideFamily!;
                var buttonTags = page.GuidePanel.GetLogicalDescendants().OfType<Button>()
                    .SelectMany(b => b.GetLogicalDescendants().OfType<Control>()).Select(c => c.Tag).ToList();
                if (family.Connections.HasFlag(ConnectionKinds.SystemQueue)) Assert.Contains(ConnectionKinds.SystemQueue, buttonTags);
                if (family.Connections.HasFlag(ConnectionKinds.File)) Assert.Contains(ConnectionKinds.File, buttonTags);
            }
            page.ClearGuide();
        });
    }

    [Fact]
    public void Chip_zeigt_Material_als_Symbol_und_keine_Hardware_Warnung()
    {
        WithWindow((state, window) =>
        {
            foreach (var (document, media) in new[]
            {
                (PrinterUxScreenshots.TapeDocument(), MediaKind.LaminatedTape),
                (PrinterUxScreenshots.RollDocument(), MediaKind.RollMedia),
            })
            {
                state.ReplaceDocumentForScreenshot(document);
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var chip = ((DesignerPage)window.PageFor("designer")).MediaChip;
                Assert.Equal(media, chip.MediaShown);
                var tags = chip.Button.GetLogicalDescendants().OfType<Control>().Select(c => c.Tag).ToList();
                Assert.Contains(media, tags);
                Assert.Contains(chip.View.Family!.Type, tags);
                AssertNoHardwareWarning(chip.Button);
                AssertNoHardwareWarning(ToolTip.GetTip(chip.Button) as string ?? "");
            }
        });
    }

    [Fact]
    public void Uebersicht_ohne_Status_mit_Symbolen_fuer_Material_und_Anschluss()
    {
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            foreach (var byMaker in new[] { false, true })
            {
                var overview = new SupportedPrintersWindow(state);
                overview.Group(byMaker);
                AssertNoHardwareWarning(overview.Window);
                foreach (var family in PrinterFamilies.All)
                {
                    var tags = overview.Rows[family.Id].GetLogicalDescendants().OfType<Control>().Select(c => c.Tag).ToList();
                    Assert.Contains(family.Type, tags);
                    Assert.Contains(family.Media, tags);
                    foreach (var connection in DeviceIcons.Connections)
                        Assert.Equal(family.Connections.HasFlag(connection), tags.Contains(connection));
                }
            }
        });
    }

    /// <summary>
    /// In jeder der fünf Sprachen: Kacheln und Schritt 2 von „Neues Etikett“, Druckerkarten, „Drucker hinzufügen“ und die
    /// Übersicht nennen den Prüfstand an echter Hardware nicht. Die Kultur wird danach zurückgesetzt.
    /// </summary>
    [Theory]
    [InlineData("en")]
    [InlineData("de")]
    [InlineData("es")]
    [InlineData("fr")]
    [InlineData("zh-Hans")]
    public void In_jeder_Sprache_keine_Hardware_Warnung(string language)
    {
        var previous = CultureInfo.CurrentUICulture;
        CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(language);
        try
        {
            WithWindow((state, window) =>
            {
                window.ShowPage("start");
                Dispatcher.UIThread.RunJobs();
                var start = (StartPage)window.PageFor("start");
                AssertNoHardwareWarning(start);
                foreach (var type in PrinterFamilies.Types)
                {
                    start.Chooser.ChooseType(type);
                    Dispatcher.UIThread.RunJobs();
                    AssertNoHardwareWarning(start);
                }

                window.ShowPage("drucker");
                Dispatcher.UIThread.RunJobs();
                var page = (PrintersPage)window.PageFor("drucker");
                AssertNoHardwareWarning(page);
                foreach (var card in page.Cards)
                    AssertNoHardwareWarning(card.NotesText.Text ?? "");
                foreach (var type in PrinterFamilies.Types)
                {
                    page.ChooseGuideType(type);
                    AssertNoHardwareWarning(page.GuidePanel);
                }
                page.ClearGuide();

                foreach (var byMaker in new[] { false, true })
                {
                    var overview = new SupportedPrintersWindow(state);
                    overview.Group(byMaker);
                    AssertNoHardwareWarning(overview.Window);
                }
            });
        }
        finally
        {
            CultureInfo.CurrentUICulture = previous;
        }
    }
}
