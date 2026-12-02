// SPDX-License-Identifier: MIT
using System.Diagnostics;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;
using Plakette.UI;
using Plakette.UI.Pages;
using Xunit.Abstractions;

namespace Plakette.Tests.Ui;

/// <summary>
/// UX-002: Der Designer bleibt bei 2.000 Objekten bedienbar (Doku 14 verlangt die 2.000 Objekte ausdrücklich). Gemessen
/// wird ohne Bildschirm mit einem gezeichneten Bild je Schritt; Ziel sind Öffnen unter 2 s und Strg+A, Pfeiltaste,
/// Rückgängig und Gruppieren unter 300 ms. Die Grenzen im Test sind großzügig (Testrechner unter Last), sie fangen
/// aber jeden Rückfall in quadratischen Aufwand (vorher: Strg+A 44 s, Rückgängig 175 s, Gruppieren 495 s).
/// </summary>
public sealed class LargeLabelPerfUiTests(ITestOutputHelper output)
{
    private static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    /// <summary>2.000 Objekte ohne eigene Namen: je 500 Texte, Rechtecke, Linien und Barcodes auf 200 × 150 mm.</summary>
    internal static LabelDocument Many(int count = 2000)
    {
        var doc = new LabelDocument { Setup = { WidthMm = 200, HeightMm = 150 } };
        for (int i = 0; i < count; i++)
        {
            double x = 2 + i % 40 * 4.8, y = 2 + i / 40 % 50 * 2.9;
            LabelItem item = (i % 4) switch
            {
                0 => new TextItem { Content = "T" + i, X = x, Y = y },
                1 => new RectangleItem { X = x, Y = y, WidthMm = 3, HeightMm = 2 },
                2 => new LineItem { X = x, Y = y, LengthMm = 3 },
                _ => new BarcodeItem { Symbology = Symbology.Code128, Content = "B" + i, X = x, Y = y, HeightMm = 2, HumanReadable = HumanReadablePosition.None },
            };
            doc.Items.Add(item);
        }
        return doc;
    }

    private static void Frame(MainWindow window)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize(1400, 900));
        bitmap.Render(window);
    }

    private long Step(MainWindow window, string what, Action action)
    {
        var watch = Stopwatch.StartNew();
        action();
        Dispatcher.UIThread.RunJobs();
        Frame(window);
        long ms = watch.ElapsedMilliseconds;
        output.WriteLine($"{what}: {ms} ms");
        return ms;
    }

    [Fact]
    public void Designer_bleibt_bei_2000_Objekten_bedienbar()
    {
        using var temp = new TempFolder();
        var path = temp.File("viele.plakette");
        const int count = 2000;
        LabelFile.Save(Many(count), path);
        UiSession.Run(() =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state) { Width = 1400, Height = 900 };
            window.Show();
            try
            {
                window.ShowPage("designer");
                Dispatcher.UIThread.RunJobs();
                var page = (DesignerPage)window.PageFor("designer");
                // Aufwärmen (JIT, Schriften, Einstellungen) mit einem kleinen Etikett – wie nach dem ersten Öffnen in der App
                var small = temp.File("klein.plakette");
                LabelFile.Save(Many(40), small);
                Assert.True(state.OpenFile(small));
                Dispatcher.UIThread.RunJobs();
                Frame(window);
                window.KeyPressQwerty(PhysicalKey.A, Command);
                window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
                window.KeyPressQwerty(PhysicalKey.Z, Command);
                Dispatcher.UIThread.RunJobs();

                // C13: Robust unter Last – bis zu drei Versuche mit je einer frischen Datei; die Zeiten eines Versuchs müssen
                // alle innerhalb der Grenzen liegen. Ein langsamer Weg ist in jedem Versuch langsam; eine kurze Last auf dem
                // Testrechner trifft nicht alle drei.
                string? failure = null;
                for (int attempt = 1; attempt <= 3; attempt++)
                {
                    var file = temp.File($"viele{attempt}.plakette");
                    File.Copy(path, file);
                    var times = Measure(file);
                    failure = Slow(times);
                    if (failure is null) break;
                    output.WriteLine($"Versuch {attempt}: {failure}");
                }
                Assert.Null(failure);

                Dictionary<string, long> Measure(string file)
                {
                    var times = new Dictionary<string, long>
                    {
                        ["open"] = Step(window, "Öffnen mit erstem Bild", () => Assert.True(state.OpenFile(file))),
                    };
                    Assert.Equal(count, state.Document.Items.Count);
                    page.Canvas.Focus();
                    times["selectAll"] = Step(window, "Strg+A", () => window.KeyPressQwerty(PhysicalKey.A, Command));
                    Assert.Equal(count, page.Session.Selection.Count);
                    times["move"] = Step(window, "Pfeiltaste (alle)", () => window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None));
                    times["undo"] = Step(window, "Strg+Z", () => window.KeyPressQwerty(PhysicalKey.Z, Command));
                    times["selectOne"] = Step(window, "Ein Objekt wählen", () => page.Session.Select([page.Session.Items[count / 2].Id]));
                    times["moveOne"] = Step(window, "Pfeiltaste (eins)", () => window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None));
                    times["delete"] = Step(window, "Entf", () => window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None));
                    times["group"] = Step(window, "Strg+A, Strg+G", () =>
                    {
                        window.KeyPressQwerty(PhysicalKey.A, Command);
                        window.KeyPressQwerty(PhysicalKey.G, Command);
                    });
                    Assert.IsType<GroupItem>(Assert.Single(page.Session.Items));
                    times["undoGroup"] = Step(window, "Strg+Z (Gruppe)", () => window.KeyPressQwerty(PhysicalKey.Z, Command));
                    Assert.Equal(count - 1, page.Session.Items.Count);
                    return times;
                }

                // Großzügig (Testrechner unter Last, jedes Mal ein ganzes Fensterbild ohne Grafikkarte): Öffnen 10 s, jeder
                // Schritt 4 s. Gemessen am Entwicklerrechner: Öffnen etwa 1,5 s, Schritte 0,4–1,4 s (vorher bis 495 s).
                static string? Slow(Dictionary<string, long> times)
                {
                    if (times["open"] >= 10_000) return $"Öffnen dauerte {times["open"]} ms";
                    foreach (var (what, ms) in times.Where(t => t.Key != "open"))
                        if (ms >= 4_000) return $"{what} dauerte {ms} ms";
                    return null;
                }
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }
}
