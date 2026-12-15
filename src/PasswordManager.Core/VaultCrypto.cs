using System.Security.Cryptography;
using System.Text;
using Konscious.Security.Cryptography;

namespace PasswordManager.Core;

public sealed class SealedBox
{
    public byte[] Nonce { get; set; } = Array.Empty<byte>();
    public byte[] Tag { get; set; } = Array.Empty<byte>();
    public byte[] Data { get; set; } = Array.Empty<byte>();
}

public sealed class KdfParams
{
    public int MemoryKiB { get; set; } = 64 * 1024;
    public int Iterations { get; set; } = 3;
    public int Parallelism { get; set; } = 4;

    /// <summary>Bounds stop a crafted file from exhausting memory or CPU.</summary>
    internal bool IsSane() =>
        MemoryKiB is >= 19 * 1024 and <= 1024 * 1024 && Iterations is >= 1 and <= 20 && Parallelism is >= 1 and <= 16;
}

/// <summary>The vault key, wrapped by a key derived from one secret (master password or recovery key).</summary>
public sealed class KeySlot
{
    public KdfParams Kdf { get; set; } = new();
    public byte[] Salt { get; set; } = Array.Empty<byte>();
    public SealedBox Key { get; set; } = new();
}

static class VaultCrypto
{
    public const int KeySize = 32;

    public static SealedBox Encrypt(byte[] key, byte[] plain, byte[] aad)
    {
        var box = new SealedBox { Nonce = RandomNumberGenerator.GetBytes(12), Tag = new byte[16], Data = new byte[plain.Length] };
        using var aes = new AesGcm(key);
        aes.Encrypt(box.Nonce, plain, box.Data, box.Tag, aad);
        return box;
    }

    public static byte[] Decrypt(byte[] key, SealedBox box, byte[] aad)
    {
        // A shortened tag would weaken authentication, so insist on the full size.
        if (box.Nonce is not { Length: 12 } || box.Tag is not { Length: 16 } || box.Data == null)
            throw new CryptographicException("Malformed encrypted data.");
        var plain = new byte[box.Data.Length];
        using var aes = new AesGcm(key);
        aes.Decrypt(box.Nonce, box.Data, box.Tag, plain, aad);
        return plain;
    }

    public static KeySlot Wrap(string purpose, string secret, byte[] vaultKey)
    {
        var slot = new KeySlot { Salt = RandomNumberGenerator.GetBytes(16) };
        var kek = Derive(secret, slot);
        try { slot.Key = Encrypt(kek, vaultKey, Encoding.UTF8.GetBytes(purpose)); }
        finally { CryptographicOperations.ZeroMemory(kek); }
        return slot;
    }

    /// <summary>Returns null when the secret is wrong.</summary>
    public static byte[]? Unwrap(string purpose, string secret, KeySlot slot)
    {
        var kek = Derive(secret, slot);
        try { return Decrypt(kek, slot.Key, Encoding.UTF8.GetBytes(purpose)); }
        catch (CryptographicException) { return null; }
        finally { CryptographicOperations.ZeroMemory(kek); }
    }

    static byte[] Derive(string secret, KeySlot slot)
    {
        // Normalizing makes accented characters match across keyboards and input methods.
        var bytes = Encoding.UTF8.GetBytes(secret.Normalize(NormalizationForm.FormKC));
        // Argon2 rejects an empty secret; an empty one is simply wrong.
        if (bytes.Length == 0) bytes = new byte[1];
        try
        {
            using var argon = new Argon2id(bytes)
            {
                Salt = slot.Salt,
                MemorySize = slot.Kdf.MemoryKiB,
                Iterations = slot.Kdf.Iterations,
                DegreeOfParallelism = slot.Kdf.Parallelism
            };
            return argon.GetBytes(KeySize);
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }
}
