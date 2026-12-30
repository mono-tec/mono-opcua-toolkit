using System.Globalization;
using System.Text;
using Microsoft.VisualBasic.FileIO;

namespace MonoMaint.Plugin.MasterImport;

public sealed record MasterRow(int No, string Value);

public sealed record CsvImportResult(IReadOnlyList<MasterRow> Rows, IReadOnlyList<string> Errors)
{
    public bool IsValid => Rows.Count > 0 && Errors.Count == 0;
}

public sealed class CsvMasterReader
{
    public const int Capacity = 1000;
    public const int MaxUploadBytes = 128 * 1024;

    public CsvImportResult Read(Stream stream)
    {
        using var input = new StreamReader(stream, new UTF8Encoding(false, true), false, leaveOpen: true);
        var errors = new List<string>();
        var rows = new Dictionary<int, MasterRow>();
        try
        {
            using var parser = new TextFieldParser(input)
            {
                TextFieldType = FieldType.Delimited,
                Delimiters = [","],
                HasFieldsEnclosedInQuotes = true,
                TrimWhiteSpace = false
            };
            string[]? header = parser.ReadFields();
            if (header is not { Length: 2 } || header[0].TrimStart('\uFEFF') != "No" || header[1] != "Value")
                return new([], ["ヘッダーを No,Value にしてください。"]);

            int record = 0;
            while (!parser.EndOfData)
            {
                long line = parser.LineNumber;
                if (++record > Capacity)
                {
                    errors.Add($"{Capacity}件を超えています。");
                    break;
                }

                string[]? fields = parser.ReadFields();
                if (fields is not { Length: 2 } || fields.Any(string.IsNullOrEmpty))
                {
                    errors.Add($"{line}行目: No と Value の2項目が必要です。");
                    continue;
                }

                if (!int.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out int no) ||
                    no is < 1 or > Capacity)
                {
                    errors.Add($"{line}行目: No は 1～{Capacity} の整数が必要です。");
                    continue;
                }

                string value = fields[1];
                if (value.Length > 5 || !value.All(char.IsAsciiLetterOrDigit))
                {
                    errors.Add($"{line}行目: Value は半角英数字1～5文字が必要です。");
                    continue;
                }

                if (!rows.TryAdd(no, new(no, value)))
                    errors.Add($"{line}行目: No {no} が重複しています。");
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

        MasterRow[] sorted = rows.Values.OrderBy(row => row.No).ToArray();
        if (errors.Count == 0 && sorted.Length == 0)
            errors.Add("データがありません。");
        if (errors.Count == 0 && sorted.Where((row, index) => row.No != index + 1).Any())
            errors.Add("No は 1 から件数まで連番にしてください。");

        return new(Array.AsReadOnly(sorted), errors.AsReadOnly());
    }
}
