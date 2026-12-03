// SPDX-License-Identifier: MIT
using Plakette.Core.Data;
using Plakette.Core.Format;
using Plakette.Core.Model;
using Plakette.Core.Printing;
using Plakette.Core.Printing.TestLabels;
using Plakette.Core.Resources;
using Plakette.Core.Settings;

namespace Plakette.Demo;

/// <summary>Demo-Etikett und Demo-Drucker für <c>--demo</c> und <c>--screenshots</c>.</summary>
internal static class DemoData
{
    /// <summary>Kennung des Demo-Druckers.</summary>
    public const string PrinterId = "demo";

    /// <summary>
    /// Ein eigener, neu angelegter Ordner für die Ausgabe des Demo-Druckers (unter Linux und macOS nur für den Benutzer)
    /// – nicht unter festem Namen im gemeinsamen Temp-Ordner. Wird beim Beenden entfernt.
    /// </summary>
    public static string CreateFolder()
    {
        var folder = Directory.CreateTempSubdirectory("plakette-demo-");
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try { folder.Delete(recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        };
        return folder.FullName;
    }

    /// <summary>Standard-Einstellungen mit dem Demo-Drucker (schreibt ZPL in <paramref name="folder"/>).</summary>
    public static PlaketteSettings Settings(string folder) => SettingsStore.Normalize(new PlaketteSettings
    {
        Printers = [new PrinterDefinition(PrinterId, PrinterStrings.Printers_Demo_Name, PrinterKind.File, Path.Combine(folder, "demo.zpl"))],
        DefaultPrinterId = PrinterId,
    });

    /// <summary>
    /// Beispiel einer gespeicherten Datenquelle (Seite Datenquellen): eine CSV-Liste im Ordner der Demo. Mit
    /// <paramref name="write"/> wird die Datei angelegt (Demo), sonst nur genannt (Screenshots schreiben nichts).
    /// </summary>
    public static Core.Data.Databases.SavedDataSource DataSource(string folder, bool write)
    {
        var path = Path.Combine(folder, "items.csv");
        if (write)
        {
            try
            {
                File.WriteAllText(path, string.Join('\n', "Sku;Ean;Size;Stock", "A-1001;4006381333931;S;12", "A-1002;4006381333948;M;4",
                    "A-1003;4006381333955;L;0", "B-2001;4006381333962;XL;31") + "\n");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning($"Plakette: Beispiel-Datenquelle nicht angelegt: {ex.Message}");
            }
        }
        return new Core.Data.Databases.SavedDataSource
        {
            Id = "ds-demo00000001",
            Name = DatabaseStrings.Database_Saved_DemoName,
            Description = DatabaseStrings.Database_Saved_DemoDescription,
            Definition = new DatabaseSource
            {
                Name = "Items",
                Kind = DatabaseKind.Csv,
                // Screenshots nennen nur den Dateinamen (kein Benutzerordner im Bild)
                Connection = new DatabaseConnection { FilePath = write ? path : Path.GetFileName(path) },
                TextFile = new TextFileSettings { Delimiter = ";" },
                Tables = [new DatabaseTable { Fields = [new DatabaseField { Name = "Sku" }, new DatabaseField { Name = "Ean" }, new DatabaseField { Name = "Size" }, new DatabaseField { Name = "Stock" }] }],
                SearchField = "Ean",
            },
        };
    }

    /// <summary>
    /// Das Beispieletikett 100 × 50 mm im Stil des ICT-Baden-Testetiketts (<see cref="TestLabelDesigner"/>, Gestaltung
    /// „mittel“): Logo, Überschrift und Werbetext, QR-Code auf die Plakette-Seite, Fußzeile – dazu Eingabe, Zähler und Datum
    /// mit EAN-13, damit die Demo Variablen und Druckabfrage zeigt. Die ersten sechs Objekte (Rahmen, Überschrift, Linie,
    /// Zähler und Datum, EAN-13, QR-Code) bleiben in dieser Reihenfolge.
    /// </summary>
    public static LabelDocument Document()
    {
        var document = new LabelDocument
        {
            Description = Strings.App_Demo_Description,
            Setup = new LabelSetup { WidthMm = 100, HeightMm = 50, Dpi = 203 },
            Variables =
            [
                new PromptVariable
                {
                    Name = "Code", Prompt = Strings.App_Demo_PromptCode, DefaultValue = "4006381333931", Required = true,
                    MaxLength = 13, Allowed = AllowedCharacters.Digits,
                },
                new CounterVariable { Name = "Serial", Description = Strings.App_Demo_Serial, Start = 1, Digits = 4 },
                new DateTimeVariable { Name = "Date" },
            ],
            Items =
            [
                new RectangleItem { X = 1, Y = 1, WidthMm = 98, HeightMm = 48, ThicknessMm = 0.4, Rounding = 2 },
                new TextItem
                {
                    X = 31, Y = 4, Content = Template.Escape(PrinterStrings.Printers_TestLabel_Headline), Font = TextFont.Graphic, Bold = true,
                    FontHeightMm = 3.4, BoxWidthMm = 42, MaxLines = 2,
                },
                new LineItem { X = 4, Y = 40.5, LengthMm = 92, ThicknessMm = 0.3 },
                new TextItem { X = 4, Y = 20, Content = "{Serial} · {Date}", FontHeightMm = 3 },
                new BarcodeItem { X = 5, Y = 25.5, Symbology = Symbology.Ean13, Content = "{Code}", HeightMm = 8 },
                new BarcodeItem
                {
                    X = 77, Y = 4, Symbology = Symbology.QrCode, Content = Template.Escape(TestLabelBrand.Url), ModuleWidthDots = 4,
                    HumanReadable = HumanReadablePosition.None,
                },
                TestLabelBrand.Logo(4, 4, 24),
                new TextItem
                {
                    X = 31, Y = 13, Content = Template.Escape(PrinterStrings.Printers_TestLabel_Promo), Font = TextFont.Graphic,
                    FontHeightMm = 2.1, BoxWidthMm = 42, MaxLines = 2,
                },
                new TextItem
                {
                    X = 4, Y = 42.5, Content = Template.Escape(PrinterStrings.Printers_TestLabel_Footer), Font = TextFont.Graphic,
                    FontHeightMm = 2.6, BoxWidthMm = 92, Alignment = TextAlign.Center,
                },
                new TextItem
                {
                    X = 75, Y = 25, Content = Template.Escape(TestLabelBrand.Domain), Font = TextFont.Graphic,
                    FontHeightMm = 2.4, BoxWidthMm = 22.5, Alignment = TextAlign.Center,
                },
            ],
        };
        return LabelValidator.Normalize(document);
    }

    /// <summary>
    /// Plattform für <c>--screenshots</c>: zwei erfundene System-Warteschlangen, damit die Seite Drucker auf jedem
    /// Rechner gleich aussieht. Senden geht nie (es gibt keinen Drucker dahinter): der Auftrag wird nur als
    /// <see cref="LastScreenshotJob"/> gemerkt und dann mit <c>Printers_Demo_NoSend</c> abgelehnt.
    /// </summary>
    public static Core.Platform.IPlatform ScreenshotPlatform { get; } = new DemoPlatform();

    /// <summary>Ein Auftrag, den die Demo-Plattform angenommen (und danach abgelehnt) hat: Warteschlange, Daten, Auftragsname.</summary>
    internal sealed record DemoJob(string Queue, byte[] Data, string JobName);

    /// <summary>Der zuletzt an <see cref="ScreenshotPlatform"/> gesendete Auftrag (Tests: kam er wirklich dort an?); sonst null.</summary>
    internal static DemoJob? LastScreenshotJob => ((DemoPlatform)ScreenshotPlatform).LastJob;

    private sealed class DemoPlatform : Core.Platform.IPlatform, Core.Platform.IPrinterProvider
    {
        private DemoJob? _lastJob;

        public DemoJob? LastJob => Volatile.Read(ref _lastJob);

        public string Name => PrinterStrings.Printers_Demo_PlatformName;

        public Core.Platform.IPrinterProvider Printers => this;

        public bool IsSupported => true;

        public string? UnsupportedReason => null;

        public string? DefaultPrinterName => PrinterStrings.Printers_Demo_QueueShipping;

        public IReadOnlyList<Core.Platform.SystemPrinter> List() =>
        [
            new(PrinterStrings.Printers_Demo_QueueShipping, true, null),
            new(PrinterStrings.Printers_Demo_QueueStock, false, null),
        ];

        public Task SendRawAsync(string queueName, byte[] data, string jobName, CancellationToken ct)
        {
            // Nur merken (Kopie), nie weitergeben: hinter den Demo-Warteschlangen steht kein Drucker
            Volatile.Write(ref _lastJob, new DemoJob(queueName, data.ToArray(), jobName));
            return Task.FromException(new NotSupportedException(PrinterStrings.Printers_Demo_NoSend));
        }
    }

    /// <summary>Beispiel-Netzwerkadresse der Demo-Drucker (privater Bereich; Screenshots senden nie).</summary>
    public const string ScreenshotNetworkAddress = "192.168.1.50";

    /// <summary>
    /// Drucker für den Screenshot der Seite Drucker: der Demo-Drucker (bleibt Standard) mit einem neutralen Pfad statt
    /// des Temp-Ordners (gleiches Bild auf jedem Rechner, kein Benutzername), ein Netzwerkdrucker mit 300 dpi (zeigt
    /// den Hinweis auf abweichende dpi) und eine der Demo-Warteschlangen. Es wird nichts gedruckt und nichts
    /// gespeichert.
    /// </summary>
    public static PlaketteSettings ScreenshotPrinters(PlaketteSettings settings)
    {
        string root = Path.GetPathRoot(Path.GetTempPath()) is { Length: > 0 } drive ? drive : "/";
        return settings with
        {
            Printers =
            [
                new PrinterDefinition(PrinterId, PrinterStrings.Printers_Demo_Name, PrinterKind.File, Path.Combine(root, "Plakette", "demo.zpl")),
                // Einrichtung durch die KI: eine gemerkte geladene Rolle, damit das Bild die Zeile „Geladene Rolle“ gefüllt zeigt
                new PrinterDefinition("demo-net", PrinterStrings.Printers_Demo_NetworkName, PrinterKind.Network, ScreenshotNetworkAddress, Dpi: 300)
                {
                    LoadedMedia = new LoadedMedia { WidthMm = 100, LengthMm = 50, Media = MediaType.Gap, Method = PrintMethod.ThermalTransfer },
                },
                new PrinterDefinition("demo-queue", PrinterStrings.Printers_Demo_QueueShipping, PrinterKind.System, PrinterStrings.Printers_Demo_QueueShipping),
            ],
            DefaultPrinterId = PrinterId,
        };
    }
}
