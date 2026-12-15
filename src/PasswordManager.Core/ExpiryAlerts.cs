using System.Globalization;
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

public sealed class AlertItem
{
    public Guid EntryId { get; set; }
    public string Name { get; set; } = "";
    public DateTime Expires { get; set; }
    /// <summary>Tracked per service, so one that fails is retried without repeating the others.</summary>
    public HashSet<AlertChannel> SentBy { get; set; } = new();
}

/// <summary>What the daily check may know about one vault while it is locked. Never holds passwords.</summary>
public sealed class AlertFeed
{
    public static readonly TimeSpan DefaultCheckTime = TimeSpan.FromHours(9);
    public const int DaysBefore = 7;
    const int NamesPerMessage = 15;
    const int MaxNameLength = 60;

    /// <summary>At most one per channel. Every alert goes to all of them.</summary>
    public List<AlertTarget> Targets { get; set; } = new();
    public List<AlertItem> Items { get; set; } = new();
    public DateTime? LastCheck { get; set; }
    /// <summary>Local time of the daily check. One task serves every vault on the PC, so all feeds hold the same time.</summary>
    public TimeSpan CheckTime { get; set; } = DefaultCheckTime;
    public Dictionary<AlertChannel, string> Errors { get; set; } = new();

    /// <summary>Reads files from the first version, which had a single target. Never written.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public AlertTarget? Target
    {
        get => null;
        set { if (value != null) Targets.Add(value); }
    }

    /// <summary>Adds or replaces a channel. Dates already past are not news, so they are not sent to it.</summary>
    public void SetTarget(AlertTarget target, DateTime today)
    {
        RemoveTarget(target.Channel);
        Targets.Add(target);
        foreach (var item in Items.Where(i => i.Expires < today)) item.SentBy.Add(target.Channel);
    }

    public void RemoveTarget(AlertChannel channel)
    {
        Targets.RemoveAll(t => t.Channel == channel);
        Errors.Remove(channel);
        foreach (var item in Items) item.SentBy.Remove(channel);
    }

    /// <summary>
    /// Takes over the vault's current expiry dates. A new date is alerted again. Entries that had already
    /// expired when first seen are left out, so turning alerts on does not report years-old ones.
    /// </summary>
    public void Update(IEnumerable<Entry> entries, DateTime today)
    {
        var old = Items.ToDictionary(i => (i.EntryId, i.Expires));
        Items = entries.Where(e => e.Expires != null)
            .Select(e => (Entry: e, Expires: e.Expires!.Value.Date, Old: old.GetValueOrDefault((e.Id, e.Expires.Value.Date))))
            .Where(x => x.Old != null || x.Expires >= today)
            .Select(x => new AlertItem { EntryId = x.Entry.Id, Name = x.Entry.Name, Expires = x.Expires, SentBy = x.Old?.SentBy ?? new() })
            .ToList();
    }

    public DateTime NextCheck(DateTime now) => now.TimeOfDay < CheckTime ? now.Date + CheckTime : now.Date.AddDays(1) + CheckTime;

    /// <summary>Unsent items stay due after their date, in case the PC was off all week.</summary>
    public IEnumerable<AlertItem[]> DueBatches(AlertChannel channel, DateTime today) =>
        Items.Where(i => !i.SentBy.Contains(channel) && i.Expires <= today.AddDays(DaysBefore)).OrderBy(i => i.Expires).ThenBy(i => i.Name).Chunk(NamesPerMessage);

    public static string Message(IEnumerable<AlertItem> items, DateTime today) =>
        "Password Manager: time to change these passwords\n" + string.Join("\n", items.Select(i =>
        {
            var name = string.Join(" ", i.Name.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (name.Length > MaxNameLength) name = name[..MaxNameLength] + "...";
            var when = (i.Expires - today).Days switch
            {
                < 0 => "already expired",
                0 => "today",
                1 => "tomorrow",
                var days => $"in {days} days"
            };
            return $"- {name}: {i.Expires.ToString("d MMM yyyy", CultureInfo.InvariantCulture)} ({when})";
        }));
}
