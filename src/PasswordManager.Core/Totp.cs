using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace PasswordManager.Core;

/// <summary>RFC 6238 with the parameters Microsoft Authenticator uses: SHA-1, 6 digits, 30 seconds.</summary>
public static class Totp
{
    public static string NewSecret() => Base32.Encode(RandomNumberGenerator.GetBytes(20));

    public static string Code(string secret, DateTimeOffset time) => Code(Base32.Decode(secret), time.ToUnixTimeSeconds() / 30);

    static string Code(byte[] key, long step)
    {
        var counter = new byte[8];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        var hash = HMACSHA1.HashData(key, counter);
        var value = BinaryPrimitives.ReadInt32BigEndian(hash.AsSpan(hash[^1] & 0xf)) & 0x7fffffff;
        return (value % 1_000_000).ToString("D6");
    }

    /// <summary>Accepts the previous and next code too, to tolerate small clock differences.</summary>
    public static bool Verify(string secret, string code, DateTimeOffset time)
    {
        var entered = Encoding.UTF8.GetBytes(code.Replace(" ", ""));
        var key = Base32.Decode(secret);
        var ok = false;
        for (var d = -1; d <= 1; d++)
            ok |= CryptographicOperations.FixedTimeEquals(entered, Encoding.UTF8.GetBytes(Code(key, time.ToUnixTimeSeconds() / 30 + d)));
        return ok;
    }

    public static string Uri(string secret, string account) =>
        $"otpauth://totp/{System.Uri.EscapeDataString("Password Manager:" + account)}?secret={secret}&issuer={System.Uri.EscapeDataString("Password Manager")}";
}

public static class Base32
{
    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    public static string Encode(byte[] data)
    {
        var sb = new StringBuilder();
        int buffer = 0, bits = 0;
        foreach (var b in data)
        {
            buffer = ((buffer << 8) | b) & 0xffff;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                sb.Append(Alphabet[(buffer >> bits) & 31]);
            }
        }
        if (bits > 0) sb.Append(Alphabet[(buffer << (5 - bits)) & 31]);
        return sb.ToString();
    }

    public static byte[] Decode(string text)
    {
        var result = new List<byte>();
        int buffer = 0, bits = 0;
        foreach (var c in text.ToUpperInvariant())
        {
            var v = Alphabet.IndexOf(c);
            if (v < 0) throw new FormatException("Invalid Base32 character.");
            buffer = ((buffer << 5) | v) & 0xffff;
            bits += 5;
            if (bits >= 8)
            {
                bits -= 8;
                result.Add((byte)(buffer >> bits));
            }
        }
        return result.ToArray();
    }
}
