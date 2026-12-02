// SPDX-License-Identifier: MIT
using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Plakette.Core.Data;
using Plakette.Core.Data.Databases;
using Plakette.Tests.TestSupport;

namespace Plakette.Tests.Data.Databases;

/// <summary>Excel (.xlsx, .xls) ohne Office und dBASE (.dbf) mit eigenem Leser; Schutz gegen ZIP-Bomben.</summary>
public sealed class FileReaderTests
{
    private static string Asset(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "Databases", "Files", name);

    [Fact]
    public void Xlsx_Arbeitsblaetter_und_Werte_wie_angezeigt_mit_fuehrenden_Nullen()
    {
        using var folder = new TempFolder();
        var path = folder.File("artikel.xlsx");
        TestWorkbooks.Articles(path);
        var context = new DatabaseContext();

        Assert.Equal(["Artikel", "Lager"], ExcelReader.Sheets(path, context));
        var records = ExcelReader.Read(path, "Artikel", context, null, default);
        Assert.Equal(["Nr", "Name", "Menge"], records.Columns);
        Assert.Equal(["00123", "0045", "00007"], records.Rows.Select(r => r[0]));
        Assert.Equal("2", records.Value(0, 2));

        var lager = ExcelReader.Read(path, "lager", context, null, default);
        Assert.Equal("A-1", lager.Value(0, 0));
        var first = ExcelReader.Read(path, null, context, 1, default);
        Assert.True(first.Truncated);
        Assert.Single(first.Rows);
    }

    [Fact]
    public void Xls_aus_Excel_97_ohne_Office()
    {
        var path = Asset("artikel.xls");
        var context = new DatabaseContext();
        Assert.Equal(["Artikel", "Lager"], ExcelReader.Sheets(path, context));
        var records = ExcelReader.Read(path, "Artikel", context, null, default);
        Assert.Equal(["Nr", "Name", "Menge", "Preis"], records.Columns);
        Assert.Equal("00123", records.Value(0, 0));
        Assert.Equal("1,50", records.Value(0, 3));
        Assert.Equal("007", ExcelReader.Read(path, "Lager", context, null, default).Value(0, 0));
    }

    [Fact]
    public void Fehlendes_Blatt_kaputte_Datei_und_falsches_Format_melden_uebersetzt()
    {
        using var folder = new TempFolder();
        var path = folder.File("artikel.xlsx");
        TestWorkbooks.Articles(path);
        var context = new DatabaseContext();
        var missing = Assert.Throws<DatabaseException>(() => ExcelReader.Read(path, "Fehlt", context, null, default));
        Assert.Equal(DatabaseErrorKind.TableNotOpened, missing.Kind);
        Assert.Contains("„Fehlt“", missing.Message);

        var broken = folder.File("kaputt.xlsx");
        File.WriteAllBytes(broken, [0x50, 0x4B, 0x03, 0x04, 1, 2, 3]);
        Assert.Contains(Assert.Throws<DatabaseException>(() => ExcelReader.Read(broken, null, context, null, default)).Kind,
            new[] { DatabaseErrorKind.InvalidFormat, DatabaseErrorKind.UnknownFormat });

        var text = folder.File("text.xls");
        File.WriteAllText(text, "kein Excel");
        Assert.Contains(Assert.Throws<DatabaseException>(() => ExcelReader.Read(text, null, context, null, default)).Kind,
            new[] { DatabaseErrorKind.InvalidFormat, DatabaseErrorKind.UnknownFormat });
    }

    [Fact]
    public void Xlsx_Bombe_wird_vor_dem_Entpacken_abgelehnt()
    {
        using var folder = new TempFolder();
        var path = folder.File("bombe.xlsx");
        using (var zip = new ZipArchive(File.Create(path), ZipArchiveMode.Create))
        {
            using var stream = zip.CreateEntry("xl/worksheets/sheet1.xml", CompressionLevel.SmallestSize).Open();
            var zeros = new byte[1024 * 1024];
            for (int i = 0; i < 20; i++) stream.Write(zeros);
        }
        var ex = Assert.Throws<DatabaseException>(() => ExcelReader.Read(path, null, new DatabaseContext(), null, default));
        Assert.Equal(DatabaseErrorKind.TooLarge, ex.Kind);
        var limited = Assert.Throws<DatabaseException>(() => ExcelReader.Read(path, null, new DatabaseContext { MaxUnpackedBytes = 1000 }, null, default));
        Assert.Equal(DatabaseErrorKind.TooLarge, limited.Kind);
    }

    /// <summary>Baut eine dBASE-III-Datei mit Zeichen-, Zahl-, Datums- und Logikfeld; der zweite Datensatz ist gelöscht.</summary>
    internal static byte[] DbaseFile()
    {
        var fields = new (string Name, char Type, int Length, int Decimals)[] { ("NR", 'C', 6, 0), ("NAME", 'C', 10, 0), ("MENGE", 'N', 5, 0), ("DATUM", 'D', 8, 0), ("AKTIV", 'L', 1, 0) };
        int recordLength = 1 + fields.Sum(f => f.Length);
        int headerLength = 32 + 32 * fields.Length + 1;
        var records = new[] { (" ", "000123", "Grüße", "    2", "20261128", "T"), ("*", "000999", "Weg", "    1", "20260101", "F"), (" ", "000045", "Mutter", "   10", "        ", "?") };
        var data = new byte[headerLength + recordLength * records.Length + 1];
        data[0] = 0x03;
        BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), (uint)records.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(8), (ushort)headerLength);
        BinaryPrimitives.WriteUInt16LittleEndian(data.AsSpan(10), (ushort)recordLength);
        data[29] = 0x03; // Windows-1252
        for (int f = 0; f < fields.Length; f++)
        {
            int at = 32 + 32 * f;
            Encoding.ASCII.GetBytes(fields[f].Name).CopyTo(data, at);
            data[at + 11] = (byte)fields[f].Type;
            data[at + 16] = (byte)fields[f].Length;
            data[at + 17] = (byte)fields[f].Decimals;
        }
        data[headerLength - 1] = 0x0D;
        var ansi = Encoding.GetEncoding(1252);
        for (int r = 0; r < records.Length; r++)
        {
            int at = headerLength + r * recordLength;
            var (flag, nr, name, menge, datum, aktiv) = records[r];
            var values = new[] { flag, nr.PadRight(6), name.PadRight(10), menge, datum, aktiv };
            int offset = at;
            foreach (var value in values)
            {
                ansi.GetBytes(value).CopyTo(data, offset);
                offset += value.Length;
            }
        }
        data[^1] = 0x1A;
        return data;
    }

    [Fact]
    public void Dbase_liest_Felder_ueberspringt_geloeschte_Datensaetze()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        using var folder = new TempFolder();
        var path = folder.File("artikel.dbf");
        File.WriteAllBytes(path, DbaseFile());
        var records = DbaseReader.Read(path, new DatabaseContext { Culture = TestCulture.German }, null, default);
        Assert.Equal(["NR", "NAME", "MENGE", "DATUM", "AKTIV"], records.Columns);
        Assert.Equal(2, records.Count);
        Assert.Equal(new string?[] { "000123", "Grüße", "2", "28.11.2026", "TRUE" }, records.Rows[0]);
        Assert.Equal("000045", records.Value(1, 0));
        Assert.Null(records.Value(1, 3));
        Assert.Null(records.Value(1, 4));

        var broken = folder.File("kaputt.dbf");
        File.WriteAllBytes(broken, [3, 0, 0]);
        Assert.Equal(DatabaseErrorKind.InvalidFormat, Assert.Throws<DatabaseException>(() => DbaseReader.Read(broken, new DatabaseContext(), null, default)).Kind);
    }

    [Fact]
    public void Dateiart_folgt_der_Endung()
    {
        Assert.Equal(DatabaseKind.Csv, DatabasePaths.KindFor("a.CSV"));
        Assert.Equal(DatabaseKind.Csv, DatabasePaths.KindFor("a.txt"));
        Assert.Equal(DatabaseKind.Excel, DatabasePaths.KindFor("a.xlsm"));
        Assert.Equal(DatabaseKind.Excel, DatabasePaths.KindFor("a.xls"));
        Assert.Equal(DatabaseKind.Access, DatabasePaths.KindFor("a.accdb"));
        Assert.Equal(DatabaseKind.Sqlite, DatabasePaths.KindFor("a.db"));
        Assert.Equal(DatabaseKind.Dbase, DatabasePaths.KindFor("a.dbf"));
        Assert.Equal(DatabaseKind.SqlServer, DatabasePaths.KindFor("a.mdf"));
        Assert.Null(DatabasePaths.KindFor("a.pdf"));
    }
}
