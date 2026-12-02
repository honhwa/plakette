// SPDX-License-Identifier: MIT
using System.Globalization;
using System.IO.Compression;
using System.Security;
using System.Text;

namespace Plakette.Tests.TestSupport;

/// <summary>
/// Kleine Excel-Dateien (.xlsx) für Tests, von Hand nach dem offenen Format (Office Open XML) gebaut: Arbeitsblätter mit
/// Text- und Zahlenzellen, Zahlen auf Wunsch mit Zahlenformat (z. B. „00000“).
/// </summary>
internal static class TestWorkbooks
{
    /// <summary>Eine Zelle: Text oder Zahl, Zahl optional mit Format.</summary>
    public sealed record Cell(string? Text, double? Number = null, string? Format = null)
    {
        public static implicit operator Cell(string text) => new(text);

        public static implicit operator Cell(double number) => new(null, number);
    }

    /// <summary>Schreibt eine .xlsx-Datei mit den Blättern (Name → Zeilen).</summary>
    public static void Write(string path, params (string Name, Cell[][] Rows)[] sheets)
    {
        var formats = sheets.SelectMany(s => s.Rows).SelectMany(r => r).Where(c => c.Format is not null).Select(c => c.Format!).Distinct().ToList();
        using var file = File.Create(path);
        using var zip = new ZipArchive(file, ZipArchiveMode.Create);
        void Add(string name, string content)
        {
            using var stream = zip.CreateEntry(name).Open();
            var bytes = new UTF8Encoding(false).GetBytes(content);
            stream.Write(bytes);
        }

        var types = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
            + "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>"
            + "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>"
            + "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
        for (int i = 1; i <= sheets.Length; i++)
            types.Append("<Override PartName=\"/xl/worksheets/sheet" + i + ".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        types.Append("</Types>");
        Add("[Content_Types].xml", types.ToString());
        Add("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
            + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");

        var workbook = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
        var rels = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
        for (int i = 1; i <= sheets.Length; i++)
        {
            workbook.Append("<sheet name=\"" + SecurityElement.Escape(sheets[i - 1].Name) + "\" sheetId=\"" + i + "\" r:id=\"rId" + i + "\"/>");
            rels.Append("<Relationship Id=\"rId" + i + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet" + i + ".xml\"/>");
        }
        rels.Append("<Relationship Id=\"rId" + (sheets.Length + 1) + "\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
        workbook.Append("</sheets></workbook>");
        rels.Append("</Relationships>");
        Add("xl/workbook.xml", workbook.ToString());
        Add("xl/_rels/workbook.xml.rels", rels.ToString());

        var styles = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
        if (formats.Count > 0)
        {
            styles.Append("<numFmts count=\"" + formats.Count + "\">");
            for (int i = 0; i < formats.Count; i++) styles.Append("<numFmt numFmtId=\"" + (164 + i) + "\" formatCode=\"" + SecurityElement.Escape(formats[i]) + "\"/>");
            styles.Append("</numFmts>");
        }
        styles.Append("<fonts count=\"1\"><font/></fonts><fills count=\"1\"><fill/></fills><borders count=\"1\"><border/></borders><cellStyleXfs count=\"1\"><xf/></cellStyleXfs>");
        styles.Append("<cellXfs count=\"" + (formats.Count + 1) + "\"><xf numFmtId=\"0\"/>");
        for (int i = 0; i < formats.Count; i++) styles.Append("<xf numFmtId=\"" + (164 + i) + "\" applyNumberFormat=\"1\"/>");
        styles.Append("</cellXfs></styleSheet>");
        Add("xl/styles.xml", styles.ToString());

        for (int s = 0; s < sheets.Length; s++)
        {
            var sheet = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
            var rows = sheets[s].Rows;
            for (int r = 0; r < rows.Length; r++)
            {
                sheet.Append("<row r=\"" + (r + 1) + "\">");
                for (int c = 0; c < rows[r].Length; c++)
                {
                    var cell = rows[r][c];
                    string reference = (char)('A' + c) + (r + 1).ToString(CultureInfo.InvariantCulture);
                    if (cell.Number is { } number)
                    {
                        int style = cell.Format is null ? 0 : formats.IndexOf(cell.Format) + 1;
                        sheet.Append("<c r=\"" + reference + "\" s=\"" + style + "\"><v>" + number.ToString("R", CultureInfo.InvariantCulture) + "</v></c>");
                    }
                    else if (cell.Text is not null)
                    {
                        sheet.Append("<c r=\"" + reference + "\" t=\"inlineStr\"><is><t>" + SecurityElement.Escape(cell.Text) + "</t></is></c>");
                    }
                }
                sheet.Append("</row>");
            }
            sheet.Append("</sheetData></worksheet>");
            Add("xl/worksheets/sheet" + (s + 1) + ".xml", sheet.ToString());
        }
    }

    /// <summary>Das Beispiel „Artikel“: Nummern mit Zahlenformat „00000“, Nummer als Text mit führender Null, Menge.</summary>
    public static void Articles(string path) => Write(path,
        ("Artikel",
        [
            ["Nr", "Name", "Menge"],
            [new Cell(null, 123, "00000"), "Schraube", 2],
            ["0045", "Mutter", 1],
            [new Cell(null, 7, "00000"), "Scheibe", 3],
        ]),
        ("Lager", [["Ort"], ["A-1"]]));
}
