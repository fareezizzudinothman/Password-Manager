using System.Security.Cryptography;

namespace PasswordManager.Core;

public sealed class PasswordPolicy
{
    public static readonly int[] AllowedLengths = { 12, 14, 18, 20 };
    public const string UpperChars = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    public const string LowerChars = "abcdefghijklmnopqrstuvwxyz";
    public const string DigitChars = "0123456789";
    public const string SymbolChars = "!@#$%^&*()-_=+[]{};:,.?";

    public int Length { get; set; } = 20;
    public bool Upper { get; set; } = true;
    public bool Lower { get; set; } = true;
    public bool Digits { get; set; } = true;
    public bool Symbols { get; set; } = true;
    /// <summary>Also apply the rules to passwords the user types.</summary>
    public bool EnforceOnTyped { get; set; } = true;

    public string Generate()
    {
        if (!AllowedLengths.Contains(Length)) throw new VaultException("Password length must be 12, 14, 18 or 20.");
        var sets = new List<string>();
        if (Upper) sets.Add(UpperChars);
        if (Lower) sets.Add(LowerChars);
        if (Digits) sets.Add(DigitChars);
        if (Symbols) sets.Add(SymbolChars);
        if (sets.Count == 0) throw new VaultException("Choose at least one character type.");

        var all = string.Concat(sets);
        var result = new char[Length];
        // One from every set guarantees compliance; the shuffle hides which positions those are.
        for (var i = 0; i < Length; i++)
        {
            var set = i < sets.Count ? sets[i] : all;
            result[i] = set[RandomNumberGenerator.GetInt32(set.Length)];
        }
        for (var i = Length - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (result[i], result[j]) = (result[j], result[i]);
        }
        return new string(result);
    }

    /// <summary>Lists what a typed password lacks. Length only has to reach the shortest allowed length.</summary>
    public IReadOnlyList<string> Missing(string password)
    {
        var missing = new List<string>();
        if (password.Length < AllowedLengths[0]) missing.Add($"at least {AllowedLengths[0]} characters");
        if (Upper && !password.Any(char.IsUpper)) missing.Add("a capital letter");
        if (Lower && !password.Any(char.IsLower)) missing.Add("a small letter");
        if (Digits && !password.Any(char.IsDigit)) missing.Add("a number");
        if (Symbols && !password.Any(c => !char.IsLetterOrDigit(c) && !char.IsWhiteSpace(c))) missing.Add("a symbol");
        return missing;
    }
}
