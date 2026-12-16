namespace PasswordManager.Core;

/// <summary>
/// Refuses master passwords an attacker would try first. It is a floor, not a strength meter:
/// common words, years, repeats and runs such as 1234 count as one character each.
/// </summary>
public static class MasterPasswordRules
{
    public const int MinLength = 12;
    const int MinEffectiveLength = 8;
    const int MinRun = 4;
    static readonly string[] Sequences = { "abcdefghijklmnopqrstuvwxyz", "01234567890", "qwertyuiop", "asdfghjkl", "zxcvbnm" };
    static readonly string[] CommonWords = { "password", "passw", "admin", "welcome", "letmein", "master", "iloveyou", "login", "secret", "changeme", "default", "qwerty" };

    /// <summary>Throws with advice for the user. Only for new passwords: an existing vault must always open.</summary>
    public static void Check(string password)
    {
        if (password.Length < MinLength)
            throw new VaultException($"The master password must have at least {MinLength} characters.");
        if (EffectiveLength(password.ToLowerInvariant()) < MinEffectiveLength)
            throw new VaultException("That master password is too easy to guess. Avoid common words, years, repeats and runs such as 1234. Five random words work well.");
    }

    static int EffectiveLength(string text)
    {
        // A repeated block adds nothing after its first copy.
        for (var size = 1; size <= text.Length / 2; size++)
        {
            if (!Enumerable.Range(size, text.Length - size).All(i => text[i] == text[i - size])) continue;
            text = text[..size];
            break;
        }

        var plain = new string(text.Select(Unleet).ToArray());
        var count = 0;
        for (var i = 0; i < text.Length;)
        {
            var skip = Math.Max(Math.Max(RunLength(text, i), YearLength(text, i)),
                CommonWords.Where(w => string.CompareOrdinal(plain, i, w, 0, w.Length) == 0).Select(w => w.Length).DefaultIfEmpty(0).Max());
            if (skip > 0 || !char.IsWhiteSpace(text[i])) count++;
            i += Math.Max(skip, 1);
        }
        return count;
    }

    static char Unleet(char c) => c switch { '@' or '4' => 'a', '0' => 'o', '1' or '!' => 'i', '3' => 'e', '5' or '$' => 's', '7' => 't', _ => c };

    /// <summary>Length of a run of equal, alphabetical, numeric or keyboard-row characters, or 0 when it is too short to matter.</summary>
    static int RunLength(string text, int start)
    {
        var best = 1;
        while (start + best < text.Length && text[start + best] == text[start]) best++;
        foreach (var sequence in Sequences)
            foreach (var step in new[] { 1, -1 })
            {
                var at = step == 1 ? sequence.IndexOf(text[start]) : sequence.LastIndexOf(text[start]);
                if (at < 0) continue;
                var length = 1;
                while (start + length < text.Length && at + step * length is var next && next >= 0 && next < sequence.Length
                    && text[start + length] == sequence[next]) length++;
                best = Math.Max(best, length);
            }
        return best >= MinRun ? best : 0;
    }

    static int YearLength(string text, int start) =>
        start + 4 <= text.Length && text.Substring(start, 4) is var year && (year.StartsWith("19") || year.StartsWith("20")) && year.All(char.IsDigit) ? 4 : 0;
}
