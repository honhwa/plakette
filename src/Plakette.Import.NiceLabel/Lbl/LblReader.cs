// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Plakette.Import.NiceLabel.Model;
using Plakette.Import.NiceLabel.Reporting;
using Plakette.Import.NiceLabel.Xml;

namespace Plakette.Import.NiceLabel.Lbl;

/// <summary>Primitive des <c>.lbl</c>-Binärformats: Little Endian, drei String-Varianten.</summary>
internal sealed class LblBinaryReader(byte[] data, Encoding ansi, string streamName)
{
    private int _pos;

    internal int Position => _pos;
    internal int Remaining => data.Length - _pos;

    private ReadOnlySpan<byte> Take(int n)
    {
        if (n < 0 || _pos + n > data.Length)
            throw new ImportAbortException(ImportFailure.Corrupt, $"Stream „{streamName}“ endet unerwartet (Position {_pos}).");
        var s = data.AsSpan(_pos, n);
        _pos += n;
        return s;
    }

    internal short Int16() => BinaryPrimitives.ReadInt16LittleEndian(Take(2));
    internal int Int32() => BinaryPrimitives.ReadInt32LittleEndian(Take(4));
    internal double Double() => BinaryPrimitives.ReadDoubleLittleEndian(Take(8));

    /// <summary>bool = int16 ≠ 0.</summary>
    internal bool Bool() => Int16() != 0;

    /// <summary>Variante (a): uint16-Länge + ANSI; 0xBC–0xBF fest als ¼ ½ ¾ ¿.</summary>
    internal string AnsiString()
    {
        var len = BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        return DecodeAnsi(Take(len));
    }

    /// <summary>Rohbytes eines Strings der Variante (a), ohne abschließende NULs.</summary>
    internal byte[] AnsiBytes()
    {
        var len = BinaryPrimitives.ReadUInt16LittleEndian(Take(2));
        var b = Take(len);
        var end = b.Length;
        while (end > 0 && b[end - 1] == 0) end--;
        return b[..end].ToArray();
    }

    /// <summary>Dekodiert ANSI-Bytes mit der gewählten Codepage.</summary>
    internal string Ansi(byte[] b) => DecodeAnsi(b);

    /// <summary>Variante (b): int16-Länge + UTF-8.</summary>
    internal string Utf8String()
    {
        var len = Int16();
        if (len < 0) throw new ImportAbortException(ImportFailure.Corrupt, $"Stream „{streamName}“: negative Stringlänge.");
        return Encoding.UTF8.GetString(Take(len)).TrimEnd('\0');
    }

    /// <summary>Variante (c): int16-Länge + int16-Flag, dann UTF-16LE (Flag gesetzt; Länge in Zeichen) oder ANSI.</summary>
    internal string FlaggedString()
    {
        var len = Int16();
        var unicode = Int16() != 0;
        if (len < 0) throw new ImportAbortException(ImportFailure.Corrupt, $"Stream „{streamName}“: negative Stringlänge.");
        return unicode ? Encoding.Unicode.GetString(Take(len * 2)).TrimEnd('\0') : DecodeAnsi(Take(len));
    }

    private string DecodeAnsi(ReadOnlySpan<byte> b)
    {
        var sb = new StringBuilder(b.Length);
        var start = 0;
        for (var i = 0; i <= b.Length; i++)
        {
            if (i < b.Length && b[i] is < 0xBC or > 0xBF) continue;
            if (i > start) sb.Append(ansi.GetString(b[start..i]));
            if (i < b.Length) sb.Append(b[i] switch { 0xBC => '¼', 0xBD => '½', 0xBE => '¾', _ => '¿' });
            start = i + 1;
        }
        return sb.ToString().TrimEnd('\0');
    }
}

/// <summary>Feste Tabellen des <c>.lbl</c>-Formats für die Dekodierung der Objektsätze.</summary>
internal static class LblTables
{
    /// <summary>ObjectKind-Codes.</summary>
    internal static readonly IReadOnlyDictionary<int, string> ObjectKinds = new Dictionary<int, string>
    {
        [300] = "Null", [301] = "Text", [302] = "Rectangle", [303] = "Bitmap", [304] = "Barcode", [305] = "Line",
        [306] = "Inverse", [307] = "Ole", [308] = "DownloadedGraphic", [309] = "Paragraph", [310] = "Variable",
        [311] = "WeightBlock", [312] = "RtfText", [313] = "Ellipse", [314] = "Line2", [315] = "Inverse2",
        [316] = "HardwareCounter", [317] = "PrinterClock", [318] = "PromptVar", [319] = "Group", [320] = "CurvedText",
        [321] = "ConcatenateVar", [322] = "RfidVar",
    };

    /// <summary>Barcode-Typcodes → Klasse des neuen Modells (ohne Eintrag = nicht unterstützt).</summary>
    internal static readonly IReadOnlyDictionary<int, string> BarcodeCodes = new Dictionary<int, string>
    {
        [1] = "Ean13", [2] = "Ean8", [3] = "UpcA", [4] = "UpcE", [63] = "UpcE", [5] = "Interleaved2of5", [6] = "Code39",
        [7] = "Code128A", [8] = "Code128B", [9] = "Code128C", [10] = "Codabar", [11] = "Code128", [17] = "Bookland",
        [50] = "Bookland", [51] = "Bookland", [19] = "Code93", [22] = "Pdf417", [24] = "Datamatrix", [25] = "MaxiCode",
        [26] = "GS1128", [27] = "Aztec", [28] = "QR", [29] = "Sscc", [30] = "Msi", [33] = "Code39FullAscii", [34] = "Ean14",
        [36] = "Itf14", [38] = "Code32", [39] = "Ean13Addon2", [40] = "Ean13Addon5", [41] = "Ean8Addon2", [42] = "Ean8Addon5",
        [43] = "UpcAAddon2", [44] = "UpcAAddon5", [45] = "UpcEAddon2", [46] = "UpcEAddon5", [47] = "Itf16", [48] = "MicroPDF",
        [49] = "GS1DataBar", [71] = "GS1DataBar", [52] = "Code39TriOptic", [54] = "Plessy", [55] = "Anker", [56] = "Mqr",
        [60] = "UpcCaseCode", [61] = "Dun14", [66] = "Sscc18", [70] = "IntelligentMailBarcode", [72] = "GS1Datamatrix", [76] = "GS1QR",
    };

    /// <summary>Koordinate der Datei (1/100 mm) → µm.</summary>
    internal static double ToMicrometer(int hundredthMm) => hundredthMm * 10.0;

    /// <summary>Drehung: ohne <c>V65 Data</c> in 90°-Schritten (360 − n·90), mit in Grad (360 − n).</summary>
    internal static double Rotation(int n, bool degrees) => ((degrees ? 360 - n : 360 - n * 90) % 360 + 360) % 360;

    /// <summary>Einheit ab Version 8: 0 cm, 1 inch, 2 dot, 3 mm.</summary>
    internal static MeasurementUnit Unit(int code) => code switch
    {
        0 => MeasurementUnit.Centimeter,
        1 => MeasurementUnit.Inch,
        2 => MeasurementUnit.Dot,
        3 => MeasurementUnit.Millimeter,
        _ => MeasurementUnit.Centimeter,
    };
}

/// <summary>
/// Liest <c>.lbl</c> (NiceLabel 2.x–6.5, ZebraDesigner 2): Compound File, Kopf, Version, Schutz und Dokumenttexte.
/// Die übrigen Sätze (Drucker, Datenbanken, Variablen, Funktionen, Objekte) sind im Aufbau nur grob bekannt
/// und ohne Referenzdatei nicht sicher dekodierbar; sie werden gemeldet, nicht geraten.
/// </summary>
internal static class LblReader
{
    /// <summary>Bekannte Erweiterungs-Streams.</summary>
    private static readonly string[] KnownStreams =
    [
        "Contents", "V2R5 Data", "V21R6 Data", "V322 Data", "V30 Data", "V31 Data", "V402 Data", "V65 Data", "OEM Data",
        "Serial number data", "MAX Data", "V32 CP Storages", "V32 Background Picture", "V33 Revision History Data",
        "Justification Stream Data", "Embedded Graphics Data", "Barcodes Data", "GS1 128 CheckDigit Stream Data",
        "RFIDTag Data", "RFID Plugin Data", "Barcode Mils", "GS1 Expanded Stacked", "Barcode Codepage",
        "Barcode Prefered Print", "Label Usage Data", "PO Check", "RTF Variable Height",
    ];

    internal static ImportedDocument Read(ReadContext ctx, byte[] data, string fileName)
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        Encoding ansi;
        try
        {
            ansi = Encoding.GetEncoding(ctx.Options.LblCodePage);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
        {
            throw new ImportAbortException(ImportFailure.UnsupportedFormat, $"Codepage {ctx.Options.LblCodePage} ist nicht verfügbar.");
        }
        ctx.Entry = "Contents";
        if (!CompoundFile.IsCompoundFile(data))
            throw new ImportAbortException(ImportFailure.Corrupt, "Datei ist kein OLE Compound File (.lbl).");
        var cf = new CompoundFile(data, ctx.Limits.MaxEntries, ctx.Limits.MaxEntryBytes, ctx.Cancellation);
        var info = new LblInfo { CodePage = ctx.Options.LblCodePage };
        info.Streams = cf.RootStreams.Select(s => new SourceEntry { Name = s.Name, Size = s.Size }).ToList();
        ctx.Report.Ok(ReportCategory.Datei, fileName, $"Compound File gelesen ({info.Streams.Count} Streams)", "/");

        var contents = cf.ReadStream("Contents") ?? throw new ImportAbortException(ImportFailure.Corrupt, "Stream „Contents“ fehlt.");
        var r = new LblBinaryReader(contents, ansi, "Contents");
        info.Header = r.AnsiString();
        if (info.Header is not ("NicePower" or "NiceLabel"))
            throw new ImportAbortException(ImportFailure.Corrupt, "Kopf von „Contents“ ist weder „NicePower“ noch „NiceLabel“.");
        info.Version = r.Int16();
        if (info.Version is < 0 or > 29)
            throw new ImportAbortException(ImportFailure.UnsupportedVersion, $".lbl-Version {info.Version} wird nicht unterstützt (höchstens 29).");
        Mark(info, "Contents");

        // Nutzungssperre unabhängig vom Kopf ablehnen: die Schutzmaßnahme des Nutzers wird nie umgangen.
        if (cf.RootStreams.Any(s => s.Name.Equals("Label Usage Data", StringComparison.OrdinalIgnoreCase)))
            throw new ImportAbortException(ImportFailure.UsageLocked,
                "Etikett hat eine rechnergebundene Nutzungssperre (Label Usage Data); solche Dateien werden nicht geöffnet.");

        var v2r5 = cf.ReadStream("V2R5 Data");
        if (v2r5 is { Length: >= 2 })
        {
            info.V2R5Version = BinaryPrimitives.ReadInt16LittleEndian(v2r5);
            Mark(info, "V2R5 Data");
            if (info.V2R5Version < 19)
                ctx.Report.Approx(ReportCategory.Datei, fileName, $"Version im Stream „V2R5 Data“ ist {info.V2R5Version} (< 19); Import läuft weiter", "V2R5 Data",
                    "source.lbl.oldVersion", info.V2R5Version.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        CheckPassword(ctx, cf, info, ansi);

        // Dokumenttexte (Anfang des Settings-Blocks).
        var label = new Label { Name = Path.GetFileNameWithoutExtension(fileName), EntryName = "Contents" };
        try
        {
            label.DocumentProperties = new DocumentProperties { Title = r.AnsiString(), Comments = r.AnsiString(), Author = r.AnsiString() };
            label.Description = label.DocumentProperties.Comments;
            ctx.Report.Ok(ReportCategory.Etikett, $"Etikett „{label.Name}“", "Titel, Kommentar und Autor übernommen", "Contents");
        }
        catch (ImportAbortException)
        {
            ctx.Report.Missing(ReportCategory.Etikett, $"Etikett „{label.Name}“", "Dokumenttexte nicht lesbar", "Contents", "source.lbl.texts");
        }
        ctx.Report.Missing(ReportCategory.Etikett, $"Etikett „{label.Name}“",
            "Abmessungen, Drucker, Datenbanken, Variablen, Funktionen und Objekte nicht übernommen: Satzaufbau nicht vollständig " +
            "bekannt und ohne Referenzdatei nicht prüfbar (Rückfallweg: Druck in Datei als ZPL importieren)", $"Contents @ {r.Position}");

        foreach (var s in info.Streams.Where(s => !s.Evaluated))
        {
            var known = KnownStreams.Contains(s.Name, StringComparer.OrdinalIgnoreCase);
            ctx.Report.Missing(ReportCategory.Datei, $"Stream „{s.Name}“",
                known ? $"bekannter Erweiterungs-Stream ({s.Size} Byte) nicht ausgewertet" : $"unbekannter Stream ({s.Size} Byte) nicht ausgewertet", s.Name,
                known ? "source.lbl.stream.known" : "source.lbl.stream.unknown", s.Name, s.Size.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        ctx.Entry = "";
        ctx.Log($".lbl „{fileName}“: Kopf {info.Header}, Version {info.Version}");
        return new ImportedDocument
        {
            SourceFormat = SourceFormat.Lbl,
            FileName = fileName,
            Solution = new SolutionInfo { Name = label.Name, SolutionType = SolutionType.Label },
            Labels = [label],
            Lbl = info,
        };
    }

    private static void Mark(LblInfo info, string name)
    {
        foreach (var s in info.Streams.Where(s => s.Name.Equals(name, StringComparison.OrdinalIgnoreCase))) s.Evaluated = true;
    }

    /// <summary>
    /// Etikettenpasswort (Streams <c>V21R6 Data</c>, <c>V322 Data</c>): nur öffnen, wenn der Aufrufer das Passwort
    /// angibt und es geprüft werden kann. Kein Umgehen des Schutzes; Passwörter erscheinen nirgends.
    /// </summary>
    private static void CheckPassword(ReadContext ctx, CompoundFile cf, LblInfo info, Encoding ansi)
    {
        var flag = cf.ReadStream("V21R6 Data");
        if (flag is null) return;
        Mark(info, "V21R6 Data");
        var protectedLabel = flag.Length >= 2 && BinaryPrimitives.ReadInt16LittleEndian(flag) != 0;
        if (!protectedLabel) return;

        // Ein ungültiger Prüfschlüssel oder ein fehlendes gespeichertes Passwort lässt sich mit keinem Passwort
        // beheben: gleich ablehnen, statt erst nach dem Passwort zu fragen
        var key = ctx.Options.LblPasswordKey;
        var stored = cf.ReadStream("V322 Data");
        if ((!string.IsNullOrEmpty(key) && ansi.GetByteCount(key) != 4) || stored is null)
            throw new ImportAbortException(ImportFailure.LabelPasswordUncheckable,
                "Etikettenpasswort kann nicht geprüft werden; die Datei wird nicht geöffnet.");
        var given = ctx.Options.LabelPassword;
        if (string.IsNullOrEmpty(given))
            throw new ImportAbortException(ImportFailure.LabelPasswordRequired,
                "Etikett ist mit einem Passwort geschützt. Bitte das Etikettenpasswort angeben.");
        if (string.IsNullOrEmpty(key))
            throw new ImportAbortException(ImportFailure.LabelPasswordUncheckable,
                "Etikettenpasswort kann nicht geprüft werden (Prüfschlüssel nicht angegeben); die Datei wird nicht geöffnet.");
        Mark(info, "V322 Data");
        string decoded;
        try
        {
            // Zeichenweise Verschiebung mit festem 4-Zeichen-Schlüssel, byteweise rückgängig gemacht.
            var br = new LblBinaryReader(stored, ansi, "V322 Data");
            var enc = br.AnsiBytes();
            var keyBytes = ansi.GetBytes(key);
            var plain = new byte[enc.Length];
            for (var i = 0; i < enc.Length; i++) plain[i] = (byte)(enc[i] - keyBytes[i % keyBytes.Length]);
            decoded = br.Ansi(plain);
        }
        catch (ImportAbortException)
        {
            throw new ImportAbortException(ImportFailure.LabelPasswordUncheckable, "Gespeichertes Etikettenpasswort ist nicht lesbar.");
        }
        var a = Encoding.UTF8.GetBytes(decoded);
        var b = Encoding.UTF8.GetBytes(given);
        if (a.Length != b.Length || !CryptographicOperations.FixedTimeEquals(a, b))
            throw new ImportAbortException(ImportFailure.LabelPasswordInvalid, "Etikettenpasswort ist falsch.");
        info.WasPasswordProtected = true;
        ctx.Report.Ok(ReportCategory.Sicherheit, "Etikettenpasswort", "angegebenes Passwort geprüft; Inhalt ist nicht verschlüsselt", "V322 Data");
    }
}
