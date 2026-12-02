// SPDX-License-Identifier: MIT
using Plakette.Import.NiceLabel.Container;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Nlbl;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Security;
using Plakette.Import.NiceLabel.Xml;

namespace Plakette.Import.NiceLabel;

/// <summary>
/// Liest Bestandsetiketten aus ZebraDesigner 3/NiceLabel (<c>.nlbl</c>, <c>.nsln</c>, entpackt <c>.slnx</c>)
/// und NiceLabel 5/6 bzw. ZebraDesigner 2 (<c>.lbl</c>, <c>.xff</c>) in ein eigenes Zwischenmodell.
/// Nur Lesen; es wird nie eine Datei dieser Formate geschrieben.
/// </summary>
public static class NiceLabelImporter
{
    /// <summary>Unterstützte Endungen.</summary>
    public static IReadOnlyList<string> SupportedExtensions { get; } = [".nlbl", ".nsln", ".slnz", ".slnx", ".lbl", ".xff"];

    /// <summary>True, wenn die Endung unterstützt wird.</summary>
    public static bool CanImport(string path)
        => SupportedExtensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Importiert eine Datei (bzw. eine entpackte Lösung über ihre <c>.slnx</c> oder ihren Ordner).</summary>
    public static ImportResult Import(string path, ImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new ImportOptions();
        var fileName = Path.GetFileName(path.TrimEnd('/', '\\'));
        return Run(fileName, options, cancellationToken, (ctx, report) =>
        {
            if (Directory.Exists(path))
            {
                var manifests = Directory.GetFiles(path, "*.slnx", SearchOption.TopDirectoryOnly);
                if (manifests.Length != 1)
                    throw new ImportAbortException(ImportFailure.UnsupportedFormat, "Ordner enthält nicht genau eine .slnx-Datei.");
                path = manifests[0];
            }
            if (!File.Exists(path))
                throw new ImportAbortException(ImportFailure.Corrupt, "Datei nicht gefunden.");
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".slnx")
            {
                report.SourceFormat = "slnx";
                var content = FolderContainerReader.Read(path, options.Limits, report, ctx.Cancellation);
                return SolutionReader.Read(ctx, content, SourceFormat.ExpandedSolution, fileName);
            }
            var info = new FileInfo(path);
            if (info.Length > options.Limits.MaxInputBytes)
                throw new ImportAbortException(ImportFailure.LimitExceeded, $"Datei ist größer als {options.Limits.MaxInputBytes} Byte.");
            using var fs = File.OpenRead(path);
            var data = EntryRules.ReadLimited(fs, options.Limits.MaxInputBytes, fileName, ctx.Cancellation);
            return FromBytes(ctx, report, data, fileName);
        });
    }

    /// <summary>Importiert aus einem Datenstrom; <paramref name="fileName"/> bestimmt das Format (Endung), sonst die ersten Bytes.</summary>
    public static ImportResult Import(Stream stream, string fileName, ImportOptions? options = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= new ImportOptions();
        return Run(fileName, options, cancellationToken, (ctx, report) =>
        {
            var data = EntryRules.ReadLimited(stream, options.Limits.MaxInputBytes, fileName, ctx.Cancellation);
            return FromBytes(ctx, report, data, fileName);
        });
    }

    private static ImportedDocument FromBytes(ReadContext ctx, ImportReport report, byte[] data, string fileName)
    {
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var kind = ext switch
        {
            ".nlbl" => "nlbl",
            ".nsln" or ".slnz" => "nsln",
            ".lbl" => "lbl",
            ".xff" => "xff",
            _ => Sniff(data),
        };
        report.SourceFormat = kind;
        ctx.Log($"Import „{fileName}“ als {kind}");
        switch (kind)
        {
            case "nlbl":
            case "nsln":
                var content = ZipContainerReader.Read(data, ctx.ZipPassword, ctx.Limits, report, ctx.Cancellation);
                return SolutionReader.Read(ctx, content, kind == "nlbl" ? SourceFormat.Nlbl : SourceFormat.Nsln, fileName);
            case "lbl":
                return Lbl.LblReader.Read(ctx, data, fileName);
            case "xff":
                return Xff.XffReader.Read(ctx, data, fileName);
            default:
                throw new ImportAbortException(ImportFailure.UnsupportedFormat, "Dateiformat nicht erkannt.");
        }
    }

    private static string Sniff(byte[] d)
    {
        if (d.Length >= 4 && d[0] == 0x50 && d[1] == 0x4B && d[2] == 3 && d[3] == 4) return "nlbl";
        if (d.Length >= 8 && d[0] == 0xD0 && d[1] == 0xCF && d[2] == 0x11 && d[3] == 0xE0) return "lbl";
        var head = System.Text.Encoding.UTF8.GetString(d, 0, Math.Min(d.Length, 512)).TrimStart('﻿', ' ', '\r', '\n', '\t');
        if (head.StartsWith('<') && head.Contains("<Form", StringComparison.Ordinal)) return "xff";
        return "unknown";
    }

    private static ImportResult Run(string fileName, ImportOptions options, CancellationToken ct,
        Func<ReadContext, ImportReport, ImportedDocument> body)
    {
        var scrubber = SecretScrubber.For(options.ZipPassword, options.LabelPassword, options.LblPasswordKey);
        var report = new ImportReport { FileName = fileName, Scrubber = scrubber };
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        // Ein Zeitlimit von null oder weniger ist sofort abgelaufen: CancelAfter(0) bricht nicht sofort ab, sondern erst,
        // wenn der Zeitgeber im Thread-Pool läuft – ein kleiner Import wäre dann je nach Rechner schon fertig.
        if (options.Timeout <= TimeSpan.Zero) cts.Cancel();
        else cts.CancelAfter(options.Timeout);
        var ctx = new ReadContext(report, options, scrubber, cts.Token);
        try
        {
            cts.Token.ThrowIfCancellationRequested();
            var doc = body(ctx, report);
            ctx.Log($"Import „{fileName}“ fertig: {report.CountUebernommen} übernommen, {report.CountAngenaehert} angenähert, {report.CountNichtUebernommen} nicht übernommen");
            return new ImportResult { Status = ImportStatus.Importiert, Document = doc, Report = report };
        }
        catch (ImportAbortException ex)
        {
            return Fail(ctx, report, ex.IsRejection ? ImportStatus.Abgelehnt : ImportStatus.Fehlerhaft, ex.Failure, ex.Message);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail(ctx, report, ImportStatus.Abgelehnt, ImportFailure.Timeout, $"Zeitlimit von {options.Timeout.TotalSeconds:0.#} s überschritten.");
        }
        catch (SecretProviderFailure failure)
        {
            // Fehler der Passwortquelle gehören dem Aufrufer (z. B. unlesbare Passwortdatei), nicht dem Bericht über die Datei
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failure.InnerException!);
            throw;
        }
        catch (OutOfMemoryException)
        {
            return Fail(ctx, report, ImportStatus.Abgelehnt, ImportFailure.LimitExceeded, "Zu wenig Speicher für diese Datei.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Unerwarteter Fehler: im Bericht nur der Typ, Details (bereinigt) nur im Ablauf-Log.
            ctx.Log($"Interner Fehler: {ex.GetType().Name}: {ex.Message}");
            return Fail(ctx, report, ImportStatus.Fehlerhaft, ImportFailure.Corrupt, $"Datei konnte nicht gelesen werden ({ex.GetType().Name}).");
        }
    }

    private static ImportResult Fail(ReadContext ctx, ImportReport report, ImportStatus status, ImportFailure failure, string message)
    {
        var msg = ctx.Scrubber.Scrub(message);
        report.Add(ReportStatus.NichtUebernommen, failure is ImportFailure.Corrupt or ImportFailure.UnsupportedFormat ? ReportCategory.Datei : ReportCategory.Sicherheit,
            report.FileName, (status == ImportStatus.Abgelehnt ? "abgelehnt: " : "fehlerhaft: ") + msg, ctx.Entry);
        ctx.Log($"Import „{report.FileName}“ {(status == ImportStatus.Abgelehnt ? "abgelehnt" : "fehlerhaft")}: {msg}");
        return new ImportResult { Status = status, Failure = failure, Message = msg, Report = report };
    }
}
