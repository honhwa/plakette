// SPDX-License-Identifier: MIT
using System.Reflection;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Tests.TestSupport;
using Plakette.UI;

namespace Plakette.Tests.Ui;

/// <summary>
/// Tastenkürzel Öffnen (Strg+O) und Speichern unter (Strg+Umschalt+S) aus Spezifikation §9.2 – über Dateidialoge, die
/// nur Pfade im Temp-Ordner des Tests liefern.
/// </summary>
public sealed class ShortcutUiTests
{
    // Unter macOS mit ⌘, sonst mit Strg (wie MainWindow)
    private static RawInputModifiers Command => OperatingSystem.IsMacOS() ? RawInputModifiers.Meta : RawInputModifiers.Control;

    /// <summary>Lässt den UI-Thread laufen, bis <paramref name="done"/> gilt (höchstens etwa 5 s).</summary>
    private static async Task WaitUntil(Func<bool> done)
    {
        for (int i = 0; i < 500 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
        Assert.True(done(), "Bedingung nicht erreicht");
    }

    [Fact]
    public void Strg_O_oeffnet_das_Etikett_aus_dem_Dialog_und_zeigt_den_Designer()
    {
        using var temp = new TempFolder();
        var path = temp.File("offen.plakette");
        var doc = new LabelDocument { Setup = { WidthMm = 30, HeightMm = 15 } };
        doc.Items.Add(new TextItem { Name = "Zeile", Content = "Aus dem Dialog", X = 1, Y = 1 });
        LabelFile.Save(doc, path);
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            var storage = new FakeStorage { OpenPath = path };
            state.Storage = () => storage.Provider;
            window.Show();
            try
            {
                Assert.Equal("start", window.CurrentSlug);
                window.KeyPressQwerty(PhysicalKey.O, Command);
                await WaitUntil(() => state.DocumentPath is not null);

                Assert.Equal(1, storage.OpenCalls);
                Assert.Equal(Path.GetFullPath(path), state.DocumentPath);
                Assert.Equal("Aus dem Dialog", Assert.IsType<TextItem>(Assert.Single(state.Document.Items)).Content);
                Assert.Equal("designer", window.CurrentSlug);
                Assert.Equal("Plakette – Demo – offen.plakette", window.Title);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    [Fact]
    public void Strg_Umschalt_S_speichert_unter_dem_Pfad_aus_dem_Dialog()
    {
        using var temp = new TempFolder();
        var path = temp.File("neu.plakette");
        UiSession.Run(async () =>
        {
            using var state = AppState.OpenDemo(strict: false);
            var window = new MainWindow(state);
            var storage = new FakeStorage { SavePath = path };
            state.Storage = () => storage.Provider;
            window.Show();
            try
            {
                state.MarkEdited();
                Assert.EndsWith("*", window.Title, StringComparison.Ordinal);

                window.KeyPressQwerty(PhysicalKey.S, Command | RawInputModifiers.Shift);
                await WaitUntil(() => !state.IsDirty);

                Assert.Equal(1, storage.SaveCalls);
                // 1.5: der Dialog bietet das offene Format zuerst an, dazu die Exporte
                Assert.Equal(Core.Resources.Strings.App_FileType_Label, storage.SaveTypes[0]);
                Assert.Contains(Core.Resources.ExportStrings.Export_SaveAs_TypeTemplate, storage.SaveTypes);
                Assert.Contains(Core.Resources.ExportStrings.Export_SaveAs_TypePdf, storage.SaveTypes);
                Assert.Equal(0, storage.OpenCalls);
                Assert.True(File.Exists(path));
                Assert.Equal(Path.GetFullPath(path), state.DocumentPath);
                Assert.Equal("Plakette – Demo – neu.plakette", window.Title);
                Assert.DoesNotContain("*", window.Title, StringComparison.Ordinal);
                // Inhalt ist das offene Etikett
                Assert.Equal(state.Document.Items.Count, LabelFile.Load(path).Items.Count);

                // Ein zweites Strg+Umschalt+S fragt wieder nach dem Ziel (anders als Strg+S)
                window.KeyPressQwerty(PhysicalKey.S, Command | RawInputModifiers.Shift);
                await WaitUntil(() => storage.SaveCalls == 2);
            }
            finally
            {
                window.CloseDiscarding();
            }
        });
    }

    /// <summary>
    /// Dateidialoge ohne Fenster: liefern die vorgegebenen Pfade (nur im Temp-Ordner des Tests). Avalonia erlaubt keine
    /// eigene Klasse für <see cref="IStorageProvider"/>, deshalb ein <see cref="DispatchProxy"/> zur Laufzeit.
    /// </summary>
    private sealed class FakeStorage
    {
        public string? OpenPath { get; init; }

        public string? SavePath { get; init; }

        public int OpenCalls { get; private set; }

        public int SaveCalls { get; private set; }

        public IStorageProvider Provider => CallProxy.Create<IStorageProvider>((method, args) => method.Name switch
        {
            "get_CanOpen" or "get_CanSave" => true,
            "get_CanPickFolder" => false,
            nameof(IStorageProvider.OpenFilePickerAsync) => Open(),
            nameof(IStorageProvider.SaveFilePickerAsync) => Save(),
            // 1.5: „Speichern unter“ fragt auch nach dem gewählten Dateityp
            nameof(IStorageProvider.SaveFilePickerWithResultAsync) => SaveWithResult((FilePickerSaveOptions)args![0]!),
            nameof(IStorageProvider.TryGetFolderFromPathAsync) => Task.FromResult<IStorageFolder?>(null),
            nameof(IStorageProvider.TryGetFileFromPathAsync) => Task.FromResult<IStorageFile?>(null),
            _ => throw new NotSupportedException(method.Name),
        });

        private Task<IReadOnlyList<IStorageFile>> Open()
        {
            OpenCalls++;
            return Task.FromResult<IReadOnlyList<IStorageFile>>(OpenPath is null ? [] : [File(OpenPath)]);
        }

        private Task<IStorageFile?> Save()
        {
            SaveCalls++;
            return Task.FromResult(SavePath is null ? null : File(SavePath));
        }

        /// <summary>Die Dateitypen des letzten Speichern-Dialogs.</summary>
        public IReadOnlyList<string> SaveTypes { get; private set; } = [];

        private async Task<SaveFilePickerResult> SaveWithResult(FilePickerSaveOptions options)
        {
            SaveTypes = [.. (options.FileTypeChoices ?? []).Select(t => t.Name)];
            var file = await Save();
            return new SaveFilePickerResult { File = file };
        }

        /// <summary>Eine Datei mit lokalem Pfad (für <c>TryGetLocalPath</c>).</summary>
        private static IStorageFile File(string path) => CallProxy.Create<IStorageFile>((method, args) => method.Name switch
        {
            "get_Name" => Path.GetFileName(path),
            "get_Path" => new Uri(path),
            "get_CanBookmark" => false,
            nameof(IDisposable.Dispose) => null,
            _ => throw new NotSupportedException(method.Name),
        });
    }

    /// <summary>Leitet jeden Aufruf einer Schnittstelle an eine Funktion weiter.</summary>
    public class CallProxy : DispatchProxy
    {
        private Func<MethodInfo, object?[]?, object?> _handler = (method, _) => throw new NotSupportedException(method.Name);

        public static T Create<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
        {
            var proxy = Create<T, CallProxy>();
            ((CallProxy)(object)proxy)._handler = handler;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => _handler(targetMethod!, args);
    }
}
