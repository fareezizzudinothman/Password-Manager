using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;

namespace PasswordManager.Core;

public enum AlertChannel { Telegram, Gmail, WhatsApp }

/// <param name="Address">Telegram chat id, Gmail address, or phone number with country code.</param>
/// <param name="Secret">Telegram bot token, Google app password, or CallMeBot key.</param>
/// <param name="Label">Who receives it, for display.</param>
/// <param name="TestServer">Automated tests only; must be a loopback address.</param>
public sealed record AlertTarget(AlertChannel Channel, string Address, string Secret, string Label, string? TestServer = null)
{
    // The generated version would include the secret.
    public override string ToString() => $"{Channel}: {Label}";
}

/// <summary>What an alert may tell about one entry: its name, expiry date and tags. Never anything else.</summary>
public sealed class AlertItem
{
    public Guid EntryId { get; set; }
    public string Name { get; set; } = "";
    public DateTime Expires { get; set; }
    public List<string> Tags { get; set; } = new();
}

/// <summary>What the daily check may know about one vault while it is locked. Never holds passwords.</summary>
public sealed class AlertFeed
{
    public static readonly TimeSpan DefaultCheckTime = TimeSpan.FromHours(9);
    /// <summary>An entry this close to its date, or past it, makes the daily message go out.</summary>
    public const int WeekDays = 7;
    /// <summary>Entries up to this far ahead are listed too, for information.</summary>
    public const int MonthDays = 30;

    /// <summary>At most one per channel. Every alert goes to all of them.</summary>
    public List<AlertTarget> Targets { get; set; } = new();
    public List<AlertItem> Items { get; set; } = new();
    public DateTime? LastCheck { get; set; }
    /// <summary>Local time of the daily check. One task serves every vault on the PC, so all feeds hold the same time.</summary>
    public TimeSpan CheckTime { get; set; } = DefaultCheckTime;
    public Dictionary<AlertChannel, string> Errors { get; set; } = new();
    /// <summary>The day each service last received the daily message, so a second run that day sends nothing.</summary>
    public Dictionary<AlertChannel, DateTime> SentOn { get; set; } = new();

    /// <summary>Reads files from the first version, which had a single target. Never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AlertTarget? Target
    {
        get => null;
        set { if (value != null) Targets.Add(value); }
    }

    /// <summary>Adds or replaces a channel.</summary>
    public void SetTarget(AlertTarget target)
    {
        RemoveTarget(target.Channel);
        Targets.Add(target);
    }

    public void RemoveTarget(AlertChannel channel)
    {
        Targets.RemoveAll(t => t.Channel == channel);
        Errors.Remove(channel);
        SentOn.Remove(channel);
    }

    /// <summary>Takes over the vault's current names, expiry dates and tags.</summary>
    public void Update(IEnumerable<Entry> entries) =>
        Items = entries.Where(e => e.Expires != null)
            .Select(e => new AlertItem { EntryId = e.Id, Name = e.Name, Expires = e.Expires!.Value.Date, Tags = e.Tags.ToList() })
            .ToList();

    public DateTime NextCheck(DateTime now) => now.TimeOfDay < CheckTime ? now.Date + CheckTime : now.Date.AddDays(1) + CheckTime;

    /// <summary>
    /// Due every day while an entry is expired or expires within a week, until the user sets a later date.
    /// The check cannot see passwords, so a new expiry date is how it learns that one was changed.
    /// </summary>
    public bool IsDue(AlertChannel channel, DateTime today) =>
        (!SentOn.TryGetValue(channel, out var sent) || sent.Date < today) && Items.Any(i => i.Expires <= today.AddDays(WeekDays));

    public AlertMessage Compose(DateTime today) => AlertMessage.For(Items, today);
}

/// <summary>One section of an alert: expired, within a week, or within a month.</summary>
public sealed record AlertSection(string Icon, string Title, string Colour, IReadOnlyList<AlertItem> Items, int Hidden);

/// <summary>An alert, written out for each service: a table in Gmail, lined-up columns in Telegram and WhatsApp.</summary>
public sealed class AlertMessage
{
    public const string SubjectStart = "SERVER PASSWORD CHANGE: ";
    const string Title = "🔑 SERVER PASSWORD CHANGE";
    const string Footer = "Open Password Manager and change these passwords. When you do, set a new expiry date: this reminder repeats every day until you do.";
    const int RowsPerSection = 20, NameWidth = 14, TagsWidth = 18, MaxNameLength = 60;

    readonly string? _title;
    readonly string _intro;
    readonly IReadOnlyList<AlertSection> _sections;
    readonly string? _footer;
    readonly DateTime _today;

    AlertMessage(string subject, string? title, string intro, IReadOnlyList<AlertSection> sections, string? footer, DateTime today)
    {
        (Subject, _title, _intro, _sections, _footer, _today) = (subject, title, intro, sections, footer, today);
    }

    public string Subject { get; }
    public IReadOnlyList<AlertSection> Sections => _sections;

    /// <summary>A message without a table, such as the test message.</summary>
    public static AlertMessage Plain(string subject, string text) => new(subject, null, text, Array.Empty<AlertSection>(), null, DateTime.Today);

    public static AlertMessage For(IEnumerable<AlertItem> items, DateTime today)
    {
        var sorted = items.OrderBy(i => i.Expires).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        int Days(AlertItem i) => (i.Expires - today).Days;
        var groups = new[]
        {
            new Group("🔴", "EXPIRED", "#B91C1C", "{0} expired", sorted.Where(i => Days(i) < 0).ToList()),
            new Group("🟠", "EXPIRES WITHIN 1 WEEK", "#C2410C", "{0} expire within 1 week", sorted.Where(i => Days(i) is >= 0 and <= AlertFeed.WeekDays).ToList()),
            new Group("🟡", "EXPIRES WITHIN 1 MONTH", "#A16207", "{0} expire within 1 month", sorted.Where(i => Days(i) is > AlertFeed.WeekDays and <= AlertFeed.MonthDays).ToList())
        }.Where(g => g.Items.Count > 0).ToList();

        var summary = groups.Count == 0 ? "nothing is due" : string.Join(", ", groups.Select(g => string.Format(g.Summary, g.Items.Count)));
        var sections = groups.Select(g => new AlertSection(g.Icon, $"{g.Title} ({g.Items.Count})", g.Colour, g.Items.Take(RowsPerSection).ToList(), Math.Max(0, g.Items.Count - RowsPerSection))).ToList();
        return new AlertMessage(SubjectStart + summary, Title, char.ToUpperInvariant(summary[0]) + summary[1..] + ".", sections, Footer, today);
    }

    sealed record Group(string Icon, string Title, string Colour, string Summary, List<AlertItem> Items);

    // ---- Telegram, WhatsApp and the plain part of the email ----

    /// <summary>For WhatsApp: *bold* headings and ``` monospace tables.</summary>
    public string WhatsApp() => Chat(t => $"*{t}*", table => "```\n" + table + "\n```", t => t);

    /// <summary>For Telegram with parse_mode HTML.</summary>
    public string TelegramHtml() => Chat(t => $"<b>{WebUtility.HtmlEncode(t)}</b>", table => $"<pre>{WebUtility.HtmlEncode(table)}</pre>", WebUtility.HtmlEncode);

    /// <summary>For email programs that do not show HTML.</summary>
    public string Text() => Chat(t => t, table => table, t => t);

    string Chat(Func<string, string> bold, Func<string, string> table, Func<string, string> text)
    {
        var parts = new List<string> { _title == null ? text(_intro) : bold(_title) + "\n" + text(_intro) };
        foreach (var section in _sections)
        {
            var rows = new List<string> { Row("Name", "Expires", "When", "Tags") };
            rows.AddRange(section.Items.Select(i => Row(Name(i), i.Expires.ToString("dd MMM yy", CultureInfo.InvariantCulture), ShortWhen(i), string.Join(", ", i.Tags))));
            var more = section.Hidden > 0 ? "\n" + text($"...and {section.Hidden} more. See Password Manager.") : "";
            parts.Add(bold(section.Icon + " " + section.Title) + "\n" + table(string.Join("\n", rows)) + more);
        }
        if (_footer != null) parts.Add(text(_footer));
        return string.Join("\n\n", parts);
    }

    static string Row(string name, string date, string when, string tags) =>
        $"{Fit(name, NameWidth).PadRight(NameWidth)}  {date,-9}  {when,-8}  {Fit(tags, TagsWidth)}".TrimEnd();

    static string Fit(string text, int width) => text.Length <= width ? text : text[..(width - 1)] + "…";

    string ShortWhen(AlertItem i) => (i.Expires - _today).Days switch
    {
        < 0 and var d => $"{-d}d ago",
        0 => "today",
        1 => "tomorrow",
        var d => $"in {d}d"
    };

    string LongWhen(AlertItem i) => (i.Expires - _today).Days switch
    {
        -1 => "yesterday",
        < 0 and var d => $"{-d} days ago",
        0 => "today",
        1 => "tomorrow",
        var d => $"in {d} days"
    };

    /// <summary>One line, no characters that would break a table or its formatting.</summary>
    static string Name(AlertItem i)
    {
        var name = string.Join(" ", i.Name.Replace('`', '\'').Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return name.Length > MaxNameLength ? name[..MaxNameLength] + "…" : name;
    }

    // ---- Gmail ----

    public string Html()
    {
        static string E(string s) => WebUtility.HtmlEncode(s);
        const string cell = "padding:6px 12px;border:1px solid #D1D5DB;text-align:left;vertical-align:top";
        var sb = new StringBuilder("<div style=\"font-family:'Segoe UI',Arial,sans-serif;font-size:14px;color:#1F2937\">");
        if (_title != null) sb.Append($"<h2 style=\"margin:0 0 4px;font-size:20px\">{E(_title)}</h2>");
        sb.Append($"<p style=\"margin:0 0 8px;color:#4B5563\">{E(_intro).Replace("\n", "<br>")}</p>");
        foreach (var section in _sections)
        {
            sb.Append($"<h3 style=\"margin:20px 0 6px;font-size:16px;color:{section.Colour}\">{E(section.Icon + " " + section.Title)}</h3>");
            sb.Append("<table style=\"border-collapse:collapse\"><tr style=\"background:#F3F4F6\">");
            foreach (var header in new[] { "Name", "Expiry date", "When", "Tags" }) sb.Append($"<th style=\"{cell}\">{header}</th>");
            sb.Append("</tr>");
            foreach (var i in section.Items)
                sb.Append($"<tr><td style=\"{cell};font-weight:600\">{E(Name(i))}</td><td style=\"{cell}\">{i.Expires.ToString("d MMM yyyy", CultureInfo.InvariantCulture)}</td>" +
                          $"<td style=\"{cell};color:{section.Colour}\">{LongWhen(i)}</td><td style=\"{cell}\">{E(string.Join(", ", i.Tags))}</td></tr>");
            sb.Append("</table>");
            if (section.Hidden > 0) sb.Append($"<p style=\"margin:6px 0 0;color:#4B5563\">...and {section.Hidden} more. See Password Manager.</p>");
        }
        if (_footer != null) sb.Append($"<p style=\"margin:20px 0 0;color:#4B5563\">{E(_footer)}</p>");
        return sb.Append("</div>").ToString();
    }
}
