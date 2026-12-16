using System.Security.Cryptography;
using System.Text.Json;

namespace PasswordManager.Core;

/// <summary>
/// An unlocked vault. Every change goes through <see cref="Commit"/>, which works on a copy and
/// only replaces <see cref="Data"/> once the file is safely written, so memory and disk never diverge.
/// Methods that take or make a password or recovery key run Argon2: call them off the UI thread.
/// </summary>
public sealed class VaultSession : IDisposable
{
    const string FormatName = "PasswordManagerVault";
    const string PasswordSlot = "pmvault-1-password";
    const string RecoverySlot = "pmvault-1-recovery";
    const string NotAVault = "This is not a Password Manager vault, or it is damaged.";
    const string WrongPassword = "The master password is not correct.";
    public const string Extension = ".pmvault";

    sealed class Header
    {
        public string Format { get; set; } = FormatName;
        public int Version { get; set; } = 1;
        public KeySlot Password { get; set; } = new();
        public KeySlot Recovery { get; set; } = new();
    }

    sealed class VaultFile
    {
        public Header Header { get; set; } = new();
        public SealedBox Payload { get; set; } = new();
    }

    readonly object _gate = new();
    Header _header;
    byte[] _key;
    byte[]? _fileHash;
    VaultData _data;
    bool _disposed;

    public string FilePath { get; }

    /// <summary>Set when a credential change could not delete the .bak file, which still opens with the old credentials.</summary>
    public string? LeftoverBackup { get; private set; }

    /// <summary>Treat as read-only; change it through <see cref="Commit"/>.</summary>
    public VaultData Data => _disposed ? throw Locked() : _data;

    VaultSession(string path, Header header, byte[] key, VaultData data, byte[]? fileHash)
    {
        FilePath = path;
        _header = header;
        _key = key;
        _data = data;
        _fileHash = fileHash;
    }

    public static (VaultSession Session, string RecoveryKey) Create(string path, string password)
    {
        MasterPasswordRules.Check(password);
        if (File.Exists(path)) throw new VaultException("A file with that name already exists. Choose another name, or open it instead.");
        var key = RandomNumberGenerator.GetBytes(VaultCrypto.KeySize);
        var (header, recovery) = NewHeader(password, key);
        var session = new VaultSession(path, header, key, VaultData.CreateDefault(), null);
        session.Save(session._data, header, key, false);
        return (session, FormatRecoveryKey(recovery));
    }

    public static VaultSession Open(string path, string password) =>
        Open(path, PasswordSlot, password, h => h.Password, WrongPassword);

    public static VaultSession OpenWithRecoveryKey(string path, string recoveryKey) =>
        Open(path, RecoverySlot, NormalizeRecoveryKey(recoveryKey), h => h.Recovery, "The recovery key is not correct.");

    static VaultSession Open(string path, string purpose, string secret, Func<Header, KeySlot> slot, string wrongKeyMessage)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw new VaultException("The vault file could not be read: " + e.Message, e);
        }

        VaultFile? file;
        try { file = JsonSerializer.Deserialize<VaultFile>(bytes); }
        catch (JsonException e) { throw new VaultException(NotAVault, e); }
        if (file?.Header?.Format != FormatName || file.Payload == null || !IsValid(file.Header.Password) || !IsValid(file.Header.Recovery))
            throw new VaultException(NotAVault);
        if (file.Header.Version != 1) throw new VaultException("This vault was made by a newer version of Password Manager.");

        var key = VaultCrypto.Unwrap(purpose, secret, slot(file.Header)) ?? throw new WrongKeyException(wrongKeyMessage);
        try
        {
            var plain = VaultCrypto.Decrypt(key, file.Payload, Aad(file.Header));
            var data = JsonSerializer.Deserialize<VaultData>(plain) ?? throw new JsonException();
            CryptographicOperations.ZeroMemory(plain);
            return new VaultSession(path, file.Header, key, data, SHA256.HashData(bytes));
        }
        catch (Exception e) when (e is CryptographicException or JsonException)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new VaultException("The vault file is damaged or has been tampered with. Try the .bak file next to it.", e);
        }
    }

    static bool IsValid(KeySlot? slot) => slot is { Key: not null, Kdf: not null, Salt.Length: 16 } && slot.Kdf.IsSane();

    public void Commit(Action<VaultData> change, bool overwriteExternalChanges = false)
    {
        lock (_gate)
        {
            ThrowIfLocked();
            var copy = Clone(_data);
            change(copy);
            Save(copy, _header, _key, overwriteExternalChanges);
            _data = copy;
        }
    }

    public bool VerifyPassword(string password)
    {
        lock (_gate)
        {
            ThrowIfLocked();
            var key = VaultCrypto.Unwrap(PasswordSlot, password, _header.Password);
            if (key == null) return false;
            CryptographicOperations.ZeroMemory(key);
            return true;
        }
    }

    /// <summary>
    /// Changes the master password. The vault key and recovery key are replaced too: otherwise an old copy of
    /// the file, opened with the old password, would give the key to every later version. Returns the new recovery key.
    /// </summary>
    public string ChangePassword(string newPassword)
    {
        MasterPasswordRules.Check(newPassword);
        lock (_gate) return Rekey(newPassword, _ => { });
    }

    /// <summary>Replaces the recovery key and the vault key. Needs the master password, to wrap the new vault key with it.</summary>
    public string ReplaceRecoveryKey(string password)
    {
        lock (_gate)
        {
            if (!VerifyPassword(password)) throw new WrongKeyException(WrongPassword);
            return Rekey(password, _ => { });
        }
    }

    /// <summary>After recovery: new vault key, password and recovery key, and 2FA off. Returns the new recovery key.</summary>
    public string ResetAfterRecovery(string newPassword)
    {
        MasterPasswordRules.Check(newPassword);
        lock (_gate) return Rekey(newPassword, d => d.TotpSecret = null);
    }

    string Rekey(string password, Action<VaultData> change)
    {
        ThrowIfLocked();
        var key = RandomNumberGenerator.GetBytes(VaultCrypto.KeySize);
        var (header, recovery) = NewHeader(password, key);
        var copy = Clone(_data);
        change(copy);
        Save(copy, header, key, false);
        CryptographicOperations.ZeroMemory(_key);
        (_key, _header, _data) = (key, header, copy);
        DeleteBackup();
        return FormatRecoveryKey(recovery);
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            CryptographicOperations.ZeroMemory(_key);
            _data = new VaultData();
        }
    }

    static (Header Header, string Recovery) NewHeader(string password, byte[] key)
    {
        var recovery = NewRecoverySecret();
        return (new Header
        {
            Password = VaultCrypto.Wrap(PasswordSlot, password, key),
            Recovery = VaultCrypto.Wrap(RecoverySlot, recovery, key)
        }, recovery);
    }

    static VaultData Clone(VaultData data) => JsonSerializer.Deserialize<VaultData>(JsonSerializer.SerializeToUtf8Bytes(data))!;

    // Binding the header to the payload means swapped or edited key slots are detected.
    static byte[] Aad(Header header) => JsonSerializer.SerializeToUtf8Bytes(header);

    void Save(VaultData data, Header header, byte[] key, bool overwriteExternalChanges)
    {
        var temp = FilePath + ".tmp";
        try
        {
            var exists = File.Exists(FilePath);
            if (exists && !overwriteExternalChanges &&
                (_fileHash == null || !SHA256.HashData(File.ReadAllBytes(FilePath)).AsSpan().SequenceEqual(_fileHash)))
                throw new VaultConflictException();

            var plain = JsonSerializer.SerializeToUtf8Bytes(data);
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new VaultFile { Header = header, Payload = VaultCrypto.Encrypt(key, plain, Aad(header)) });
            CryptographicOperations.ZeroMemory(plain);

            // Write fully to a temp file first, so a crash never leaves a half-written vault.
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            if (exists) File.Replace(temp, FilePath, BackupPath, true);
            else File.Move(temp, FilePath);
            _fileHash = SHA256.HashData(bytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            try { File.Delete(temp); } catch (Exception) { /* the original error matters more */ }
            throw new VaultException("The vault could not be saved: " + e.Message, e);
        }
    }

    string BackupPath => FilePath + ".bak";

    // The backup still opens with the old credentials, so it must not outlive a credential change.
    // Never throws, because that would hide a newly made recovery key; the app reports LeftoverBackup instead.
    void DeleteBackup()
    {
        LeftoverBackup = null;
        try { File.Delete(BackupPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { LeftoverBackup = BackupPath; }
    }

    void ThrowIfLocked()
    {
        if (_disposed) throw Locked();
    }

    static VaultException Locked() => new("The vault is locked.");

    static string NewRecoverySecret() => Base32.Encode(RandomNumberGenerator.GetBytes(20));

    static string FormatRecoveryKey(string key) => string.Join("-", key.Chunk(4).Select(c => new string(c)));

    static string NormalizeRecoveryKey(string key) =>
        new string(key.ToUpperInvariant().Where(char.IsLetterOrDigit).ToArray()).Replace('0', 'O').Replace('1', 'I').Replace('8', 'B');
}
