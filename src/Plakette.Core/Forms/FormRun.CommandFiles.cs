// SPDX-License-Identifier: MIT
using System.Globalization;
using Plakette.Core.Data;
using Plakette.Core.Model;
using Plakette.Core.Production;
using Plakette.Core.Resources;

namespace Plakette.Core.Forms;

// Zusammenführung B16/B19: Befehlsdateien als Formularaktion über die Auftragsdateien und den Auftragslauf von B19
internal sealed partial class FormRun
{
    /// <summary>
    /// „Befehlsdatei ausführen“ (Kapitel 14 FO-265 … FO-267): liest die Datei mit <see cref="CommandFiles"/> (JOB, XML, CSV,
    /// JSON, Oracle WMS XML, SAP AII XML …) und druckt die Aufträge mit <see cref="JobRunner"/> – Vorlagen nur aus dem
    /// Vorlagenordner (Standard: Ordner der Befehlsdatei), mit Druckprotokoll und Freigabesperre wie jeder Druck.
    /// Ergebnisvariable: Zahl der gedruckten Etiketten.
    /// </summary>
    private async Task RunCommandFileAsync(FormAction action, CancellationToken ct)
    {
        string raw = Text(action, "file").Trim();
        if (raw.Length == 0) throw new FormActionException(FormStrings.Form_Run_FileMissing);
        string path = PathOf(raw);
        if (!File.Exists(path)) throw new FormActionException(Format(FormStrings.Form_Run_FileNotFound, path));
        var format = Choice(action, "format") switch
        {
            "csv" => CommandFileFormat.Csv,
            "json" => CommandFileFormat.Json,
            "xml" => CommandFileFormat.Xml,
            "job" => CommandFileFormat.Job,
            "oracleXml" => CommandFileFormat.OracleXml,
            "sapXml" => CommandFileFormat.SapXml,
            "xmlRecords" => CommandFileFormat.XmlRecords,
            "keyValue" => CommandFileFormat.KeyValue,
            _ => CommandFileFormat.Auto,
        };
        string folder = Text(action, "templateFolder").Trim() is { Length: > 0 } given ? PathOf(given) : Path.GetDirectoryName(path) ?? "";
        IReadOnlyList<JobOutcome> outcomes;
        try
        {
            var text = CommandFiles.Decode(await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false));
            var jobs = CommandFiles.Parse(text, Path.GetFileName(path), format, null, ct);
            var runner = new JobRunner(new JobRunnerOptions
            {
                TemplateFolder = folder,
                DefaultTemplate = Text(action, "defaultTemplate").Trim() is { Length: > 0 } template ? template : null,
                ForceTemplate = Flag(action, "forceTemplate"),
                DefaultPrinter = Text(action, "printer").Trim() is { Length: > 0 } printer ? printer : context.PrinterName,
                Settings = Services.Settings ?? new Settings.PlaketteSettings(),
                Source = ProductionSource.Other,
                Trigger = session.Special(SpecialValue.FormName, context),
                DataFile = path,
                Clock = Services.Clock,
            });
            outcomes = await runner.RunAsync(jobs, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is CommandFileException or ProductionException or IOException or UnauthorizedAccessException)
        {
            throw new FormActionException(ex.Message);
        }
        int labels = outcomes.Where(o => o.Success).Sum(o => o.Labels);
        if (Raw(action, "resultVariable") is { Length: > 0 } variable)
            await SetAsync(variable, labels.ToString(CultureInfo.InvariantCulture), ct).ConfigureAwait(false);
        var failed = outcomes.Where(o => !o.Success).Select(o => o.Message).ToList();
        if (failed.Count > 0) throw new FormActionException(string.Join(" ", failed.Take(3)));
    }
}
