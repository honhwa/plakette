// SPDX-License-Identifier: MIT
using System.Globalization;
using System.Text;
using Plakette.Core.Extensibility;
using Plakette.Core.Model;

namespace Plakette.Import.Sample;

/// <summary>Einstieg des Beispielmoduls: meldet den Importer für <c>.sample</c>-Dateien an.</summary>
public sealed class SampleModule : IPlaketteModule
{
    /// <inheritdoc/>
    public string Name => "Plakette.Import.Sample";

    /// <inheritdoc/>
    public void Register(IModuleRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(registry);
        registry.AddImporter(new SampleImporter());
    }
}

/// <summary>
/// Liest ein einfaches Zeilenformat: erste Zeile „SAMPLE“, dann „text:Inhalt“ (übernommen), „font:Name“ (angenähert),
/// „script:…“ (nicht übernommen). Mit dem geheimen Wert „key“ darf eine Zeile „locked“ geöffnet werden.
/// </summary>
public sealed class SampleImporter : ILabelImporter, IImportMessages
{
    /// <inheritdoc/>
    public string Id => "sample";

    /// <inheritdoc/>
    public string DisplayName => "Sample";

    /// <inheritdoc/>
    public IReadOnlyList<string> Extensions { get; } = [".sample"];

    /// <inheritdoc/>
    public IImportMessages? Messages => this;

    /// <inheritdoc/>
    public bool CanImport(string fileName, ReadOnlySpan<byte> header) => header.StartsWith("SAMPLE"u8);

    /// <inheritdoc/>
    public ImportResult Import(Stream input, string sourceName, ImportOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(options);
        using var reader = new StreamReader(input, Encoding.UTF8);
        var report = new ImportReport(Id, sourceName);
        var document = new LabelDocument();
        document.PrimaryLabel.OriginalFileName = sourceName;
        int line = 0;
        for (var text = reader.ReadLine(); text is not null; text = reader.ReadLine())
        {
            cancellationToken.ThrowIfCancellationRequested();
            line++;
            if (line == 1) continue;
            string location = "Zeile " + line.ToString(CultureInfo.InvariantCulture);
            if (text.StartsWith("text:", StringComparison.Ordinal))
            {
                var item = new TextItem { Content = text[5..], Y = line * 5 };
                document.Items.Add(item);
                report.Add(ImportOutcome.Taken, "text", location, item.Id);
            }
            else if (text.StartsWith("font:", StringComparison.Ordinal))
            {
                report.Add(ImportOutcome.Approximated, "font.substituted", location, null, text[5..], "Inter");
            }
            else if (text.StartsWith("script:", StringComparison.Ordinal))
            {
                report.Add(ImportOutcome.Missing, "script", location);
            }
            else if (text == "locked")
            {
                using var secret = options.Secrets?.Get(Id, "key");
                bool unlocked = secret?.Use(value => value.SequenceEqual("geheim")) == true;
                if (!unlocked) throw new LabelImportException("Gesperrt");
            }
        }
        return new ImportResult(document, report);
    }

    /// <inheritdoc/>
    public string? Format(string code, IReadOnlyList<string> arguments, CultureInfo culture) => code switch
    {
        "font.substituted" => string.Format(culture, "Schrift {0} durch {1} ersetzt", [.. arguments]),
        "script" => "Skript nicht übernommen",
        _ => null,
    };
}
