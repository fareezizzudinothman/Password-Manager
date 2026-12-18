using System.Globalization;
using System.Text;

namespace PasswordManager.Core;

public sealed class CsvImport
{
    public List<(string Folder, Entry Entry)> Rows { get; } = new();
    public List<string> Skipped { get; } = new();

    /// <summary>Adds the rows, creating folders as needed. Returns (added, identical rows left out).</summary>
    public (int Added, int Duplicates) ApplyTo(VaultData data)
    {
        int added = 0, duplicates = 0;
        foreach (var (folderName, e) in Rows)
        {
            var folder = data.Folders.FirstOrDefault(f => f.Name.Equals(folderName, StringComparison.OrdinalIgnoreCase));
            if (folder == null) data.Folders.Add(folder = new Folder { Name = folderName });
            if (data.Entries.Any(x => x.FolderId == folder.Id && x.Name == e.Name && x.Password == e.Password && x.Username == e.Username
                && x.Url == e.Url && x.Hostname == e.Hostname && x.Expires == e.Expires && x.Remarks == e.Remarks && x.Tags.SequenceEqual(e.Tags)))
            {
                duplicates++;
                continue;
            }
            e.FolderId = folder.Id;
            data.Entries.Add(e);
            added++;
        }
        return (added, duplicates);
    }
}

public static class CsvTransfer
{
    const string DefaultFolder = "Imported";
    static readonly string[] Columns = { "Folder", "Name", "Username", "Password", "URL", "Hostname", "Expiry Date", "Remarks", "Tags" };

    // Includes the headers KeePass and KeePassXC export.
    static readonly Dictionary<string, string[]> Aliases = new()
    {
        ["Folder"] = new[] { "folder", "group" },
        ["Name"] = new[] { "name", "title", "account" },
        ["Username"] = new[] { "username", "user name", "login name", "login" },
        ["Password"] = new[] { "password" },
        ["URL"] = new[] { "url", "web site", "website" },
        ["Hostname"] = new[] { "hostname", "host", "host name" },
        ["Expiry Date"] = new[] { "expiry date", "expired date", "expires", "expiry" },
        ["Remarks"] = new[] { "remarks", "notes", "comments" },
        ["Tags"] = new[] { "tags", "labels" }
    };

    /// <summary>The result contains passwords in plain text.</summary>
    public static string Export(VaultData data)
    {
        var sb = new StringBuilder();
        void Line(IEnumerable<string?> values) => sb.Append(string.Join(",", values.Select(Quote))).Append("\r\n");
        Line(Columns);
        foreach (var e in data.Entries)
            Line(new[]
            {
                data.Folders.FirstOrDefault(f => f.Id == e.FolderId)?.Name, e.Name, e.Username, e.Password,
                e.Url, e.Hostname, e.Expires?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), e.Remarks, Tags.Join(e.Tags)
            });
        return sb.ToString();
    }

    static string Quote(string? value) => "\"" + (value ?? "").Replace("\"", "\"\"") + "\"";

    public static CsvImport Import(string text)
    {
        text = text.TrimStart('﻿');
        var firstLine = text.Split('\n', 2)[0];
        var delimiter = firstLine.Count(c => c == ';') > firstLine.Count(c => c == ',') ? ';' : ',';
        var records = Parse(text, delimiter);
        if (records.Count == 0) throw new VaultException("The CSV file is empty.");

        var header = records[0].Fields.Select(h => h.Trim().ToLowerInvariant()).ToList();
        var index = Aliases.ToDictionary(a => a.Key, a => header.FindIndex(h => a.Value.Contains(h)));
        if (index["Name"] < 0 || index["Password"] < 0)
            throw new VaultException("The first row of the CSV must have column titles, including Name and Password.");

        var result = new CsvImport();
        foreach (var (line, fields) in records.Skip(1))
        {
            string Raw(string column) => index[column] is var i && i >= 0 && i < fields.Count ? fields[i] : "";
            string? Optional(string column) => Raw(column).Trim() is { Length: > 0 } v ? v : null;

            if (fields.All(string.IsNullOrWhiteSpace)) continue;
            var name = Optional("Name");
            if (name == null)
            {
                result.Skipped.Add($"Line {line}: no name");
                continue;
            }
            if (Raw("Password").Length == 0)
            {
                result.Skipped.Add($"Line {line}: no password");
                continue;
            }
            DateTime? expires = null;
            if (Optional("Expiry Date") is { } dateText)
            {
                // Excel may rewrite dates in the local format when the file is edited there.
                if (!DateTime.TryParseExact(dateText, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)
                    && !DateTime.TryParse(dateText, CultureInfo.CurrentCulture, DateTimeStyles.None, out d))
                {
                    result.Skipped.Add($"Line {line}: expiry date not understood");
                    continue;
                }
                expires = d.Date;
            }
            result.Rows.Add((Optional("Folder") ?? DefaultFolder, new Entry
            {
                Name = name, Password = Raw("Password"), Username = Optional("Username"), Url = Optional("URL"),
                Hostname = Optional("Hostname"), Expires = expires, Remarks = Optional("Remarks"), Tags = Tags.Parse(Raw("Tags"))
            }));
        }
        return result;
    }

    static List<(int Line, List<string> Fields)> Parse(string text, char delimiter)
    {
        var records = new List<(int, List<string>)>();
        var fields = new List<string>();
        var field = new StringBuilder();
        int line = 1, startLine = 1;
        var quoted = false;

        void EndRecord()
        {
            fields.Add(field.ToString());
            field.Clear();
            if (fields.Count > 1 || fields[0].Length > 0) records.Add((startLine, fields));
            fields = new List<string>();
        }

        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (c == '\n') line++;
            if (quoted)
            {
                if (c != '"') field.Append(c);
                else if (i + 1 < text.Length && text[i + 1] == '"')
                {
                    field.Append('"');
                    i++;
                }
                else quoted = false;
            }
            else if (c == '"' && field.Length == 0) quoted = true;
            else if (c == delimiter)
            {
                fields.Add(field.ToString());
                field.Clear();
            }
            else if (c == '\n')
            {
                EndRecord();
                startLine = line;
            }
            else if (c != '\r' || i + 1 >= text.Length || text[i + 1] != '\n') field.Append(c);
        }
        if (quoted) throw new VaultException($"The CSV has an unclosed quote in the record starting on line {startLine}.");
        if (field.Length > 0 || fields.Count > 0) EndRecord();
        return records;
    }
}
