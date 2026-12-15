namespace PasswordManager.Core;

/// <summary>Everything in here is stored only inside the encrypted payload.</summary>
public sealed class VaultData
{
    public List<Folder> Folders { get; set; } = new();
    public List<Entry> Entries { get; set; } = new();
    public VaultSettings Settings { get; set; } = new();
    /// <summary>Base32 TOTP secret; null when 2FA is off.</summary>
    public string? TotpSecret { get; set; }

    /// <summary>Links the vault to its expiry alerts on this PC; set when alerts are first turned on.</summary>
    public Guid? AlertId { get; set; }

    public static VaultData CreateDefault() => new()
    {
        Folders = new[] { "Server", "Website", "Network", "Homelab" }
            .Select(n => new Folder { Name = n }).ToList()
    };
}

public sealed class Folder
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
}

public sealed class Entry
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid FolderId { get; set; }
    public string Name { get; set; } = "";
    public string Password { get; set; } = "";
    public string? Username { get; set; }
    public string? Url { get; set; }
    public string? Hostname { get; set; }
    public DateTime? Expires { get; set; }
    public string? Remarks { get; set; }
    public DateTime ModifiedUtc { get; set; } = DateTime.UtcNow;
}

public sealed class VaultSettings
{
    public PasswordPolicy Password { get; set; } = new();
    /// <summary>0 disables auto-lock.</summary>
    public int AutoLockMinutes { get; set; } = 5;
    public int ClipboardClearSeconds { get; set; } = 20;
}

/// <summary>An error whose message is safe and useful to show to the user.</summary>
public class VaultException : Exception
{
    public VaultException(string message, Exception? inner = null) : base(message, inner) { }
}

public sealed class WrongKeyException : VaultException
{
    public WrongKeyException(string message) : base(message) { }
}

public sealed class VaultConflictException : VaultException
{
    public VaultConflictException() : base("The vault file was changed by another program or PC since it was opened.") { }
}
