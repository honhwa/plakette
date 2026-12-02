// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Model;
using Plakette.Core.Printing.Jobs;
using Plakette.Core.Resources;
using Plakette.Core.Zpl;

namespace Plakette.Cli;

/// <summary>B10: Angaben zum Auftrag über Menge und Kopien hinaus (Seiten, unbegrenzt, Sätze, Store/Recall …).</summary>
internal sealed class JobArguments
{
    /// <summary>Mengenart.</summary>
    public QuantityMode Mode { get; set; } = QuantityMode.Labels;

    /// <summary>Seiten bei <see cref="QuantityMode.Pages"/>.</summary>
    public int Pages { get; set; } = 1;

    /// <summary>Sätze.</summary>
    public int Sets { get; set; } = 1;

    /// <summary>Übersprungene Etiketten.</summary>
    public int Skipped { get; set; }

    /// <summary>Testdruck.</summary>
    public bool Test { get; set; }

    /// <summary>Store/Recall.</summary>
    public StoreMode Store { get; set; } = StoreMode.None;

    /// <summary>Name des Formats im Drucker.</summary>
    public string? FormatName { get; set; }

    /// <summary>Speicherort.</summary>
    public PrinterStorage? Storage { get; set; }

    /// <summary>Druckereinstellungen nur für diesen Auftrag.</summary>
    public PrinterOverrides Overrides { get; set; } = new();

    /// <summary>Welches Etikett der Datei (0-basiert); null = das erste; −1 = alle.</summary>
    public int? Label { get; set; }

    /// <summary>An die Datei anhängen.</summary>
    public bool Append { get; set; }

    /// <summary>SEC-026: eigene Druckerbefehle aus der Datei senden (<c>--eigene-zpl-erlauben</c>).</summary>
    public bool AllowCustomCode { get; set; }

    /// <summary>SEC-026: dauerhafte RFID-Sperren und dauerhaftes Speichern im Drucker (<c>--dauerhaft-erlauben</c>).</summary>
    public bool AllowPermanent { get; set; }

    /// <summary>UX-007: <c>--ohne-status</c>/<c>--no-status-check</c> – den Netzwerkdrucker vor dem Senden nicht nach seinem Zustand fragen.</summary>
    public bool NoStatusCheck { get; set; }


    /// <summary>Die Einstellungen des Auftrags.</summary>
    public JobSettings Settings => new()
    {
        Mode = Mode,
        Pages = Pages,
        Sets = Sets,
        SkippedLabels = Skipped,
        Overrides = Overrides.IsEmpty ? null : Overrides,
        Store = Store,
        Storage = Storage,
        FormatName = FormatName,
        TestPrint = Test,
        AppendToFile = Append,
    };
}

internal sealed partial class LabelCommandOptions
{
    /// <summary>B10: Optionen des Auftrags deutsch und englisch; ohne Wert: <c>--unbegrenzt</c>, <c>--test</c>, <c>--anhaengen</c>.</summary>
    private static (string Name, string Key, bool PrintOnly, bool Flag)[] JobOptionNames =>
    [
        ("--seiten", "pages", false, false), ("--pages", "pages", false, false),
        ("--unbegrenzt", "unlimited", false, true), ("--unlimited", "unlimited", false, true),
        ("--saetze", "sets", false, false), ("--sätze", "sets", false, false), ("--sets", "sets", false, false),
        ("--ueberspringen", "skip", false, false), ("--überspringen", "skip", false, false), ("--skip", "skip", false, false),
        ("--test", "test", false, true),
        ("--speichern", "store", false, false), ("--store", "store", false, false),
        ("--abrufen", "recall", false, false), ("--recall", "recall", false, false),
        // B14 IC-571: print --stored NAME druckt das abgelegte Format (Recall von B10)
        ("--gespeichert", "recall", false, false), ("--stored", "recall", false, false),
        ("--speicherort", "storage", false, false), ("--storage", "storage", false, false),
        ("--schwaerzung", "darkness", false, false), ("--schwärzung", "darkness", false, false), ("--darkness", "darkness", false, false),
        ("--geschwindigkeit", "speed", false, false), ("--speed", "speed", false, false),
        ("--druckmodus", "mode", false, false), ("--print-mode", "mode", false, false),
        ("--etikett", "label", false, false), ("--label", "label", false, false),
        ("--anhaengen", "append", false, true), ("--anhängen", "append", false, true), ("--append", "append", false, true),
        // SEC-026: Rückfragen der Oberfläche als ausdrückliche Schalter (sonst wird nicht gesendet)
        ("--eigene-zpl-erlauben", "allowCustom", true, true), ("--allow-custom-zpl", "allowCustom", true, true),
        ("--dauerhaft-erlauben", "allowPermanent", true, true), ("--allow-permanent", "allowPermanent", true, true),
        // UX-007: Statusabfrage vor dem Senden abschalten
        ("--ohne-status", "noStatus", true, true), ("--no-status-check", "noStatus", true, true),
    ];

    /// <summary>B10: die Angaben zum Auftrag.</summary>
    public JobArguments Job { get; private init; } = new();

    /// <summary>Ist <paramref name="name"/> eine Option des Auftrags (B10)?</summary>
    private static (string Name, string Key, bool PrintOnly, bool Flag)? JobOption(string name, LabelCommandKind kind)
    {
        foreach (var option in JobOptionNames)
            if (option.Name.Equals(name, StringComparison.OrdinalIgnoreCase) && (kind == LabelCommandKind.Print || !option.PrintOnly)) return option;
        return null;
    }

    /// <summary>Liest eine Option des Auftrags (mit Wert bzw. als Schalter).</summary>
    /// <exception cref="UsageException">Wert ungültig.</exception>
    private static void ApplyJobOption(JobArguments job, string key, string name, string? value, string usage)
    {
        switch (key)
        {
            case "pages":
                job.Mode = QuantityMode.Pages;
                job.Pages = ParseCount(name, value!, ZplWriter.MaxQuantity, usage);
                break;
            case "unlimited":
                job.Mode = QuantityMode.Unlimited;
                break;
            case "sets": job.Sets = ParseCount(name, value!, JobSettings.MaxSets, usage); break;
            case "skip":
                job.Skipped = int.TryParse(value!.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int skip) && skip <= JobSettings.MaxSkipped
                    ? skip : throw new UsageException(Format(CliStrings.Cli_NumberOutOfRange, name, value, 0, JobSettings.MaxSkipped), usage);
                break;
            case "test": job.Test = true; break;
            case "append": job.Append = true; break;
            case "allowCustom": job.AllowCustomCode = true; break;
            case "allowPermanent": job.AllowPermanent = true; break;
            case "noStatus": job.NoStatusCheck = true; break;
            case "store":
            case "recall":
                job.Store = key == "store" ? StoreMode.Store : StoreMode.Recall;
                job.FormatName = value!.Trim().ToUpperInvariant();
                if (!ZplWriter.IsValidFormatName(job.FormatName))
                    throw new UsageException(Format(JobStrings.Job_Store_NameInvalid, value.Trim(), ZplWriter.MaxFormatNameLength), usage);
                break;
            case "storage":
                job.Storage = value!.Trim().TrimEnd(':').ToUpperInvariant() switch
                {
                    "R" or "RAM" => PrinterStorage.Ram,
                    "E" or "FLASH" => PrinterStorage.Flash,
                    "B" or "KARTE" or "CARD" => PrinterStorage.Card,
                    _ => throw new UsageException(Format(JobStrings.Job_Cli_StorageInvalid, name, value), usage),
                };
                break;
            case "darkness":
                job.Overrides = job.Overrides with { Darkness = ParseRange(name, value!, 0, Core.Format.LabelValidator.MaxDarkness, usage) };
                break;
            case "speed":
                job.Overrides = job.Overrides with { SpeedIps = ParseRange(name, value!, Core.Format.LabelValidator.MinSpeedIps, Core.Format.LabelValidator.MaxSpeedIps, usage) };
                break;
            case "mode":
                job.Overrides = job.Overrides with { PrintMode = ParseMode(name, value!, usage) };
                break;
            case "label":
                if (value!.Trim().Equals("alle", StringComparison.OrdinalIgnoreCase) || value.Trim().Equals("all", StringComparison.OrdinalIgnoreCase)) job.Label = -1;
                else job.Label = ParseCount(name, value, 999, usage) - 1;
                break;
        }
    }

    private static int ParseRange(string option, string value, int min, int max, string usage)
    {
        if (int.TryParse(value.Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var n) && n >= min && n <= max) return n;
        throw new UsageException(Format(CliStrings.Cli_NumberOutOfRange, option, value, min, max), usage);
    }

    /// <summary>Druckmodus deutsch, englisch oder als Buchstabe von <c>^MM</c>.</summary>
    private static PrintMode ParseMode(string option, string value, string usage) => value.Trim().ToLowerInvariant() switch
    {
        "t" or "abreissen" or "abreißen" or "tear-off" or "tearoff" => PrintMode.TearOff,
        "p" or "abziehen" or "peel-off" or "peeloff" => PrintMode.PeelOff,
        "c" or "schneiden" or "cutter" or "cut" => PrintMode.Cutter,
        "d" or "verzoegert" or "verzögert" or "delayed-cut" => PrintMode.DelayedCut,
        "r" or "aufwickeln" or "rueckspulen" or "rückspulen" or "rewind" => PrintMode.Rewind,
        "a" or "applikator" or "applicator" => PrintMode.Applicator,
        "k" or "kiosk" => PrintMode.Kiosk,
        _ => throw new UsageException(Format(JobStrings.Job_Cli_ModeInvalid, option, value), usage),
    };
}

/// <summary>
/// SEC-026: Die Rückfragen des gemeinsamen Druckwegs an der Befehlszeile: Es gibt keinen Dialog, also nur mit ausdrücklichem
/// Schalter (<c>--eigene-zpl-erlauben</c>, <c>--dauerhaft-erlauben</c>); sonst ein Hinweis auf stderr und kein Druck.
/// </summary>
internal sealed class CliPrintConfirmation(JobArguments job, CliContext context) : Core.Printing.IPrintConfirmation
{
    /// <inheritdoc/>
    public Task<bool> ConfirmAsync(Core.Printing.PrintConfirmationRequest request, CancellationToken ct)
    {
        bool allowed = request.Risk == Core.Printing.PrintRisk.CustomCode ? job.AllowCustomCode : job.AllowPermanent;
        if (!allowed)
        {
            string hint = request.Risk == Core.Printing.PrintRisk.CustomCode
                ? string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_CustomZplNeedsOption, request.Text)
                : string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_PermanentNeedsOption, request.Title);
            context.Error.WriteLine(string.Format(CultureInfo.CurrentCulture, CliStrings.Cli_Note, hint));
        }
        return Task.FromResult(allowed);
    }
}
