// SPDX-License-Identifier: MIT
using Plakette.Core.Data;

namespace Plakette.Core.Format;

// Normalisieren des Datenmodells (Variablen, Funktionen, Datenbanken)
public static partial class LabelValidator
{
    private static void NormalizeVariable(Variable variable)
    {
        variable.Name = variable.Name?.Trim() ?? "";
        variable.Description ??= "";
        variable.Allowed = Defined(variable.Allowed, AllowedCharacters.Any);
        if (variable.MaxLength is { } max) variable.MaxLength = max < 1 ? null : Math.Min(max, Variable.MaxLengthLimit);
        variable.MinLength = PositiveLength(variable.MinLength);
        variable.Padding = Defined(variable.Padding, PaddingMode.None);
        if (string.IsNullOrEmpty(variable.PadCharacter)) variable.PadCharacter = " ";
        if (variable.Multiline is { } multiline)
        {
            multiline.Lines = Math.Clamp(multiline.Lines, 1, 999);
            multiline.LineLength = Math.Clamp(multiline.LineLength, 1, Variable.MaxLengthLimit);
        }
        variable.Culture = NullIfBlank(variable.Culture);
        variable.Mask = string.IsNullOrEmpty(variable.Mask) ? null : variable.Mask;
        if (string.IsNullOrEmpty(variable.MaskCharacter)) variable.MaskCharacter = "*";
        variable.ValueFrom = NullIfBlank(variable.ValueFrom?.Trim());
        variable.OnChange = Forms.FormNormalizer.NormalizeActions(variable.OnChange);
        switch (variable)
        {
            case PromptVariable prompt:
                prompt.Prompt ??= "";
                prompt.DefaultValue ??= "";
                prompt.DataType = Defined(prompt.DataType, InputDataType.Text);
                prompt.InputFormat = NullIfBlank(prompt.InputFormat);
                prompt.OutputFormat = NullIfBlank(prompt.OutputFormat);
                NormalizeNumberFormat(prompt.InputNumberFormat);
                NormalizeNumberFormat(prompt.OutputNumberFormat);
                prompt.Choices = (prompt.Choices ?? []).Where(c => c is not null).ToList();
                break;
            case CounterVariable counter:
                if (counter.Step == 0) counter.Step = 1;
                counter.RepeatEach = Math.Max(1, counter.RepeatEach);
                counter.Digits = Math.Clamp(counter.Digits, 0, CounterVariable.MaxDigits);
                counter.Mode = Defined(counter.Mode, CounterMode.Numeric);
                counter.ResetOnChangeOf = NullIfBlank(counter.ResetOnChangeOf?.Trim());
                if (counter.DateReset is { } reset) reset.Kind = Defined(reset.Kind, CounterResetKind.Date);
                counter.PrinterCounter = Defined(counter.PrinterCounter, PrinterResourceUse.Never);
                break;
            case DateTimeVariable date:
                if (string.IsNullOrEmpty(date.Format)) date.Format = DateTimeVariable.DefaultFormat;
                date.Kind = Defined(date.Kind, DateTimeContent.DateTime);
                date.OffsetDays = Math.Clamp(date.OffsetDays, -DateTimeVariable.MaxOffsetDays, DateTimeVariable.MaxOffsetDays);
                date.PrinterClock = Defined(date.PrinterClock, PrinterResourceUse.Never);
                break;
            case ConstantVariable constant:
                constant.Value ??= "";
                break;
            case SpecialVariable special:
                special.Value = Defined(special.Value, SpecialValue.LabelNumber);
                break;
            case GlobalVariableReference global:
                global.GlobalName = global.GlobalName?.Trim() ?? "";
                break;
        }
    }

    private static void NormalizeNumberFormat(NumberFormatSettings? format)
    {
        if (format?.Decimals is { } decimals) format.Decimals = Math.Clamp(decimals, 0, 15);
    }

    private static void NormalizeFunction(DataFunction function)
    {
        function.Name = function.Name?.Trim() ?? "";
        function.Description ??= "";
        switch (function)
        {
            case ConcatenateFunction concatenate:
                concatenate.Parts = (concatenate.Parts ?? []).Select(p => p ?? "").ToList();
                concatenate.Separator ??= "";
                break;
            case SubstringFunction substring:
                substring.Input ??= "";
                substring.Mode = Defined(substring.Mode, SubstringMode.FixedPosition);
                substring.Offset = Math.Max(0, substring.Offset);
                substring.Length = Math.Max(0, substring.Length);
                substring.Delimiter ??= ",";
                substring.Qualifier ??= "";
                substring.FieldNumber = Math.Max(1, substring.FieldNumber);
                break;
            case LinearFunction linear:
                linear.Input ??= "";
                linear.Operation = Defined(linear.Operation, LinearOperation.MultiplyAdd);
                NormalizeNumberFormat(linear.OutputFormat);
                break;
            case DateOffsetFunction offset:
                offset.Input ??= "";
                offset.Days = string.IsNullOrWhiteSpace(offset.Days) ? "0" : offset.Days;
                offset.Months = string.IsNullOrWhiteSpace(offset.Months) ? "0" : offset.Months;
                offset.Years = string.IsNullOrWhiteSpace(offset.Years) ? "0" : offset.Years;
                if (string.IsNullOrEmpty(offset.OutputFormat)) offset.OutputFormat = DateTimeVariable.DefaultFormat;
                offset.InputFormat = NullIfBlank(offset.InputFormat);
                break;
            case Gs1Function gs1:
                gs1.Elements = (gs1.Elements ?? []).Where(e => e is not null).ToList();
                foreach (var element in gs1.Elements)
                {
                    element.Ai = element.Ai?.Trim() ?? "";
                    element.Value ??= "";
                }
                gs1.LeftBracket ??= "(";
                gs1.RightBracket ??= ")";
                gs1.Output = Defined(gs1.Output, Gs1Output.Bracketed);
                if (string.IsNullOrWhiteSpace(gs1.DigitalLinkBase)) gs1.DigitalLinkBase = "https://id.gs1.org";
                break;
            case HibcFunction hibc:
                hibc.Version = Defined(hibc.Version, HibcVersion.V25);
                hibc.Mode = Defined(hibc.Mode, HibcMode.Concatenated);
                hibc.SecondaryFormat = Defined(hibc.SecondaryFormat, HibcSecondaryFormat.PlusDollarDollar);
                hibc.DateFormat = Defined(hibc.DateFormat, HibcDateFormat.Yyjjj);
                hibc.LabelerId ??= "";
                hibc.Product ??= "";
                hibc.UnitOfMeasure ??= "";
                hibc.Quantity ??= "";
                hibc.Date ??= "";
                hibc.Lot ??= "";
                hibc.Serial ??= "";
                hibc.ProductionDate ??= "";
                hibc.PrimaryFunction = NullIfBlank(hibc.PrimaryFunction);
                break;
            case Mh10Function mh10:
                mh10.Elements = (mh10.Elements ?? []).Where(e => e is not null).ToList();
                foreach (var element in mh10.Elements)
                {
                    element.Identifier = element.Identifier?.Trim() ?? "";
                    element.Value ??= "";
                }
                break;
            case TransferSyntaxFunction transfer:
                transfer.Blocks = (transfer.Blocks ?? []).Where(b => b is not null).ToList();
                foreach (var block in transfer.Blocks)
                {
                    block.Format = Defined(block.Format, TransferSyntaxFormat.Mh10);
                    block.Elements = (block.Elements ?? []).Select(e => e ?? "").ToList();
                }
                break;
            case NfcFunction nfc:
                nfc.Records = (nfc.Records ?? []).Where(r => r is not null).ToList();
                foreach (var record in nfc.Records)
                {
                    record.Kind = Defined(record.Kind, NdefRecordKind.Uri);
                    record.Action = Defined(record.Action, SmartPosterAction.None);
                    record.TypeNameFormat = Defined(record.TypeNameFormat, NdefTypeNameFormat.External);
                    record.Titles = (record.Titles ?? []).Where(t => t is not null).ToList();
                    foreach (var title in record.Titles)
                    {
                        title.Language = title.Language?.Trim() ?? "";
                        title.Text ??= "";
                    }
                }
                break;
            case FormulaFunction formula:
                formula.Expression ??= "";
                break;
            case FileLinkFunction file:
                file.FileName ??= "";
                file.Encoding = Defined(file.Encoding, FileEncoding.Auto);
                file.Content = Defined(file.Content, FileLinkContent.Text);
                break;
            case ObjectLinkFunction link:
                link.ObjectId = link.ObjectId?.Trim() ?? "";
                break;
            case MaxiCodeFunction maxi:
                maxi.Mode = Math.Clamp(maxi.Mode, 2, 6);
                maxi.PostalCodeType = Defined(maxi.PostalCodeType, MaxiCodePostalCode.FiveOrNine);
                break;
            case EpcFunction epc:
                epc.Scheme = Defined(epc.Scheme, EpcScheme.Sgtin96);
                epc.Filter = Math.Clamp(epc.Filter, 0, 7);
                epc.Fields ??= new SortedDictionary<string, string>(StringComparer.Ordinal);
                break;
        }
    }

    private static void NormalizeDatabase(DatabaseSource database)
    {
        database.Name = database.Name?.Trim() ?? "";
        database.Description ??= "";
        database.Kind = Defined(database.Kind, DatabaseKind.Csv);
        var connection = database.Connection ??= new DatabaseConnection();
        connection.FilePath = NullIfBlank(connection.FilePath);
        connection.Authentication = Defined(connection.Authentication, DatabaseAuthentication.None);
        if (connection.Port is { } port) connection.Port = port is > 0 and <= 65535 ? port : null;
        connection.Parameters ??= new SortedDictionary<string, string>(StringComparer.Ordinal);
        // B9: Zeitlimit 1 … 600 s, Codepage 1 … 65535 (sonst Standard)
        if (connection.TimeoutSeconds is { } timeout) connection.TimeoutSeconds = Math.Clamp(timeout, 1, 600);
        if (database.TextFile is { CodePage: { } codePage } withCodePage) withCodePage.CodePage = codePage is > 0 and <= 65535 ? codePage : null;
        if (database.TextFile is { } text)
        {
            text.Encoding = Defined(text.Encoding, FileEncoding.Auto);
            text.Structure = Defined(text.Structure, TextFileStructure.Delimited);
            text.Delimiter ??= ",";
            text.Qualifier ??= "";
            text.StartRow = Math.Max(1, text.StartRow);
        }
        database.Tables = (database.Tables ?? []).Where(t => t is not null).ToList();
        foreach (var table in database.Tables)
        {
            table.Name ??= "";
            table.Fields = (table.Fields ?? []).Where(f => f is not null).ToList();
            foreach (var field in table.Fields)
            {
                field.Name = field.Name?.Trim() ?? "";
                field.Column = NullIfBlank(field.Column);
                field.Type = Defined(field.Type, DatabaseFieldType.Text);
                if (field.Offset is { } offset) field.Offset = Math.Max(0, offset);
                if (field.Width is { } width) field.Width = Math.Max(1, width);
            }
        }
        database.Query = NullIfBlank(database.Query);
        database.QueryParameters = (database.QueryParameters ?? []).Where(p => p is not null).ToList();
        if (database.Filter is { } filter) NormalizeFilter(filter, 0);
        database.Sort = (database.Sort ?? []).Where(s => s is not null).ToList();
        var records = database.Records ??= new RecordSelection();
        records.Mode = Defined(records.Mode, RecordSelectionMode.All);
        records.Skip = Math.Max(0, records.Skip);
        records.CopiesPerRecord = string.IsNullOrWhiteSpace(records.CopiesPerRecord) ? "1" : records.CopiesPerRecord;
        database.SearchField = NullIfBlank(database.SearchField);
        database.PreviewLimit = Math.Clamp(database.PreviewLimit, 1, 1_000_000);
    }

    /// <summary>Tiefe von Filtergruppen, über die hinaus Untergruppen wegfallen (Schutz vor bösartigen Dateien).</summary>
    private const int MaxFilterDepth = 32;

    private static void NormalizeFilter(FilterGroup group, int depth)
    {
        group.Logic = Defined(group.Logic, FilterLogic.And);
        group.Conditions = (group.Conditions ?? []).Where(c => c is not null).ToList();
        foreach (var condition in group.Conditions)
        {
            condition.Field ??= "";
            condition.Operator = Defined(condition.Operator, FilterOperator.Equal);
            condition.Value ??= "";
        }
        group.Groups = depth >= MaxFilterDepth ? [] : (group.Groups ?? []).Where(g => g is not null).ToList();
        foreach (var child in group.Groups) NormalizeFilter(child, depth + 1);
    }
}
