using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace MonoMaint.Plugin.MasterImport;

public sealed record MasterRow(int Order, IReadOnlyList<string> Cells);

public sealed class CsvImportResult
{
    internal MasterDefinition Definition { get; }
    public IReadOnlyList<MasterRow> Rows { get; }
    public IReadOnlyList<string> Errors { get; }
    public bool IsValid => Rows.Count > 0 && Errors.Count == 0;

    internal CsvImportResult(MasterDefinition definition, IReadOnlyList<MasterRow> rows, IReadOnlyList<string> errors)
    {
        Definition = definition;
        Rows = rows;
        Errors = errors;
    }
}

public sealed class CsvMasterReader
{
    public const int Capacity = 1000;
    public const int MaxUploadBytes = 128 * 1024;

    public CsvImportResult Read(Stream stream, MasterDefinition master)
    {
        CsvMasterDefinition csv = master.Csv;
        int sequenceIndex = master.FindColumn(csv.RowOrder.Column);
        int sourceIndex = master.SourceColumnIndex;
        int elementMaxLength = master.OpcUa.Arrays[0].ElementMaxLength;
        using var input = new StreamReader(stream, new UTF8Encoding(false, true), false, leaveOpen: true);
        var errors = new List<string>();
        var rows = new List<MasterRow>();
        var orderNumbers = new HashSet<int>();
        try
        {
            // Skip only an initial UTF-8 BOM, including in headerless CSV.
            if (input.Peek() == '\uFEFF')
                input.Read();

            using var parser = new TextFieldParser(input)
            {
                TextFieldType = FieldType.Delimited,
                Delimiters = [","],
                HasFieldsEnclosedInQuotes = true,
                TrimWhiteSpace = false
            };
            if (csv.HasHeader && !(parser.ReadFields() ?? []).SequenceEqual(csv.Columns.Select(column => column.Name)))
                return new(master, [], [$"ヘッダーを {string.Join(",", csv.Columns.Select(column => column.Name))} にしてください。"]);

            int record = 0;
            while (!parser.EndOfData)
            {
                long line = parser.LineNumber;
                if (++record > csv.MaxRows)
                {
                    errors.Add($"{csv.MaxRows}件を超えています。");
                    break;
                }

                string[]? fields = parser.ReadFields();
                if (fields is null || fields.Length != csv.Columns.Length)
                {
                    errors.Add($"{line}行目: {csv.Columns.Length}項目が必要です。");
                    continue;
                }

                int order = record;
                string? error = null;
                for (int index = 0; index < fields.Length; index++)
                {
                    error = ValidateCell(csv.Columns[index], fields[index], out int intValue);
                    if (error is not null)
                        break;
                    if (index == sequenceIndex)
                        order = intValue;
                }

                if (error is null && fields[sourceIndex].Length > elementMaxLength)
                    error = $"{csv.Columns[sourceIndex].Name} は転送先配列の要素上限 {elementMaxLength} 文字以内にしてください。";
                if (error is not null)
                {
                    errors.Add($"{line}行目: {error}");
                    continue;
                }

                if (sequenceIndex >= 0 && !orderNumbers.Add(order))
                    errors.Add($"{line}行目: {csv.RowOrder.Column} {order} が重複しています。");
                else
                    rows.Add(new(order, Array.AsReadOnly(fields)));
            }
        }
        catch (MalformedLineException ex)
        {
            errors.Add($"{ex.LineNumber}行目: CSV の引用符または区切りが不正です。");
        }
        catch (DecoderFallbackException)
        {
            errors.Add("CSV を UTF-8 で保存してください。");
        }

        if (sequenceIndex >= 0)
            rows.Sort((left, right) => left.Order.CompareTo(right.Order));
        if (errors.Count == 0 && rows.Count == 0)
            errors.Add("データがありません。");
        if (errors.Count == 0 && sequenceIndex >= 0 && rows.Where((row, index) => row.Order != index + 1).Any())
            errors.Add($"{csv.RowOrder.Column} は 1 から件数まで連番にしてください。");

        return new(master, rows.AsReadOnly(), errors.AsReadOnly());
    }

    private static string? ValidateCell(CsvMasterColumn column, string value, out int number)
    {
        number = 0;
        if (value.Length == 0)
            return column.Required ? $"{column.Name} は必須です。" : null;

        if (column.Type == "Integer")
        {
            if (value[0] == '+' || !int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out number))
                return $"{column.Name} は整数を指定してください。";
            if (number < column.Min || number > column.Max)
                return $"{column.Name} が指定範囲外です。";
        }
        else
        {
            if (value.Length > column.MaxLength)
                return $"{column.Name} は {column.MaxLength} 文字以内にしてください。";
            if (column.Validation == "AsciiAlphanumeric" && !value.All(char.IsAsciiLetterOrDigit))
                return $"{column.Name} は半角英数字で指定してください。";
        }

        return null;
    }
}