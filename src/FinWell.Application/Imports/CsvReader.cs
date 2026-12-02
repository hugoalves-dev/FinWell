using System.Text;

namespace FinWell.Application.Imports;

/// <summary>Minimal RFC 4180 reader: quoted fields, escaped quotes, CRLF/LF, custom delimiter.</summary>
public static class CsvReader
{
    public static List<string[]> Parse(string text, char delimiter)
    {
        var rows = new List<string[]>();
        var row = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else inQuotes = false;
                }
                else field.Append(c);
                continue;
            }
            switch (c)
            {
                case '"' when field.Length == 0:
                    inQuotes = true;
                    break;
                case '\r':
                    break;
                case '\n':
                    row.Add(field.ToString());
                    field.Clear();
                    AddRow();
                    break;
                default:
                    if (c == delimiter) { row.Add(field.ToString()); field.Clear(); }
                    else field.Append(c);
                    break;
            }
        }
        if (field.Length > 0 || row.Count > 0)
        {
            row.Add(field.ToString());
            AddRow();
        }
        return rows;

        void AddRow()
        {
            if (row.Count > 1 || row.Any(f => f.Trim().Length > 0)) rows.Add([.. row]);
            row.Clear();
        }
    }
}
