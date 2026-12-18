using System.Text;
using System.Text.Json.Nodes;
using Konscious.Security.Cryptography;
using PasswordManager.Core;
using Xunit;

namespace PasswordManager.Tests;

public sealed class VaultTests : IDisposable
{
    const string Master = "correct horse battery";
    readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pmtest-" + Guid.NewGuid())).FullName;
    string VaultPath => Path.Combine(_dir, "v.pmvault");
    public void Dispose() => Directory.Delete(_dir, true);

    static void AddEntry(VaultSession s, string name = "web01", string password = "S3cret!Value") =>
        s.Commit(d => d.Entries.Add(new Entry { FolderId = d.Folders[0].Id, Name = name, Password = password, Remarks = "private-remark" }));

    [Fact]
    public void Argon2id_matches_rfc9106_vector()
    {
        static byte[] Fill(byte v, int n) => Enumerable.Repeat(v, n).ToArray();
        using var a = new Argon2id(Fill(1, 32))
        {
            Salt = Fill(2, 16), KnownSecret = Fill(3, 8), AssociatedData = Fill(4, 12),
            MemorySize = 32, Iterations = 3, DegreeOfParallelism = 4
        };
        Assert.Equal("0D640DF58D78766C08C037A34A8B53C9D01EF0452D75B65EB52520E96B01E659", Convert.ToHexString(a.GetBytes(32)));
    }

    [Fact]
    public void Round_trips_and_stores_nothing_readable()
    {
        using (var s = VaultSession.Create(VaultPath, Master).Session) AddEntry(s);
        var raw = File.ReadAllText(VaultPath);
        foreach (var secret in new[] { "web01", "S3cret!Value", "private-remark", "Homelab", Master }) Assert.DoesNotContain(secret, raw);

        using var opened = VaultSession.Open(VaultPath, Master);
        Assert.Equal("S3cret!Value", Assert.Single(opened.Data.Entries).Password);
        Assert.Equal(new[] { "Server", "Website", "Network", "Homelab" }, opened.Data.Folders.Select(f => f.Name));
    }

    [Fact]
    public void Wrong_empty_and_short_passwords_are_rejected()
    {
        Assert.Throws<VaultException>(() => VaultSession.Create(VaultPath, "short"));
        VaultSession.Create(VaultPath, Master).Session.Dispose();
        Assert.Throws<WrongKeyException>(() => VaultSession.Open(VaultPath, Master + "x"));
        Assert.Throws<WrongKeyException>(() => VaultSession.Open(VaultPath, ""));
    }

    [Fact]
    public void Create_never_overwrites_an_existing_file()
    {
        File.WriteAllText(VaultPath, "precious");
        Assert.Throws<VaultException>(() => VaultSession.Create(VaultPath, Master));
        Assert.Equal("precious", File.ReadAllText(VaultPath));
    }

    [Fact]
    public void Tampering_with_payload_or_recovery_slot_is_detected()
    {
        VaultSession.Create(VaultPath, Master).Session.Dispose();
        var original = File.ReadAllText(VaultPath);
        foreach (var edit in new Action<JsonNode>[] { n => Flip(n["Payload"]!, "Data"), n => Flip(n["Header"]!["Recovery"]!, "Salt") })
        {
            var node = JsonNode.Parse(original)!;
            edit(node);
            File.WriteAllText(VaultPath, node.ToJsonString());
            Assert.Contains("tampered", Assert.Throws<VaultException>(() => VaultSession.Open(VaultPath, Master)).Message);
        }

        static void Flip(JsonNode parent, string name)
        {
            var b = Convert.FromBase64String((string)parent[name]!);
            b[0] ^= 1;
            parent[name] = Convert.ToBase64String(b);
        }
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("{\"Header\":null}")]
    public void Garbage_files_give_a_clear_error(string content)
    {
        File.WriteAllText(VaultPath, content);
        Assert.Throws<VaultException>(() => VaultSession.Open(VaultPath, Master));
    }

    [Fact]
    public void Changing_password_invalidates_old_one_and_removes_backup()
    {
        using var s = VaultSession.Create(VaultPath, Master).Session;
        AddEntry(s);
        Assert.True(File.Exists(VaultPath + ".bak"));
        var recovery = s.ChangePassword("another long password");
        Assert.False(File.Exists(VaultPath + ".bak"));
        Assert.False(s.VerifyPassword(Master));
        Assert.Throws<WrongKeyException>(() => VaultSession.Open(VaultPath, Master));
        using var opened = VaultSession.Open(VaultPath, "another long password");
        Assert.Single(opened.Data.Entries);
        VaultSession.OpenWithRecoveryKey(VaultPath, recovery).Dispose();
    }

    [Fact]
    public void Every_credential_change_replaces_the_vault_key()
    {
        var field = typeof(VaultSession).GetField("_key", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        using var s = VaultSession.Create(VaultPath, Master).Session;
        var keys = new List<string>();
        void Remember() => keys.Add(Convert.ToHexString((byte[])field.GetValue(s)!));
        Remember();
        s.ChangePassword("another long password");
        Remember();
        s.ReplaceRecoveryKey("another long password");
        Remember();
        Assert.Equal(3, keys.Distinct().Count());
        // The session must keep saving with the new key.
        AddEntry(s);
        using var opened = VaultSession.Open(VaultPath, "another long password");
        Assert.Single(opened.Data.Entries);
    }

    [Fact]
    public void New_recovery_key_needs_the_password_and_ends_the_old_key()
    {
        var (s, old) = VaultSession.Create(VaultPath, Master);
        using var _ = s;
        Assert.Throws<WrongKeyException>(() => s.ReplaceRecoveryKey("not the password"));
        var next = s.ReplaceRecoveryKey(Master);
        Assert.Throws<WrongKeyException>(() => VaultSession.OpenWithRecoveryKey(VaultPath, old));
        VaultSession.OpenWithRecoveryKey(VaultPath, next).Dispose();
        VaultSession.Open(VaultPath, Master).Dispose();
    }

    [Theory]
    [InlineData("aaaaaaaaaaaa")]
    [InlineData("123456789012")]
    [InlineData("abcabcabcabc")]
    [InlineData("P@ssw0rd1234!")]
    [InlineData("MyPasswords2026!")]
    [InlineData("qwertyuiop12")]
    public void Weak_master_passwords_are_refused(string password) =>
        Assert.Throws<VaultException>(() => MasterPasswordRules.Check(password));

    [Theory]
    [InlineData(Master)]
    [InlineData("k7#Vq2!mZx9Lp")]
    public void Good_master_passwords_are_accepted(string password) => MasterPasswordRules.Check(password);

    [Fact]
    public void Recovery_key_opens_resets_and_works_only_once()
    {
        var (s, recovery) = VaultSession.Create(VaultPath, Master);
        AddEntry(s);
        s.Commit(d => d.TotpSecret = Totp.NewSecret());
        s.Dispose();

        string next;
        using (var r = VaultSession.OpenWithRecoveryKey(VaultPath, recovery.ToLowerInvariant().Replace("-", " ")))
            next = r.ResetAfterRecovery("brand new password");
        Assert.Throws<WrongKeyException>(() => VaultSession.OpenWithRecoveryKey(VaultPath, recovery));
        Assert.Throws<WrongKeyException>(() => VaultSession.Open(VaultPath, Master));
        using (var o = VaultSession.Open(VaultPath, "brand new password"))
        {
            Assert.Null(o.Data.TotpSecret);
            Assert.Single(o.Data.Entries);
        }
        VaultSession.OpenWithRecoveryKey(VaultPath, next).Dispose();
    }

    [Fact]
    public void External_change_is_a_conflict_and_failed_commit_leaves_data_unchanged()
    {
        using var a = VaultSession.Create(VaultPath, Master).Session;
        using (var b = VaultSession.Open(VaultPath, Master)) AddEntry(b, "from-b");
        Assert.Throws<VaultConflictException>(() => AddEntry(a, "from-a"));
        Assert.Empty(a.Data.Entries);
        a.Commit(d => d.Folders.Add(new Folder { Name = "X" }), overwriteExternalChanges: true);
        using var backup = VaultSession.Open(VaultPath + ".bak", Master);
        Assert.Equal("from-b", Assert.Single(backup.Data.Entries).Name);
    }

    [Fact]
    public void Locked_session_refuses_access()
    {
        var s = VaultSession.Create(VaultPath, Master).Session;
        s.Dispose();
        Assert.Throws<VaultException>(() => s.Data);
        Assert.Throws<VaultException>(() => s.Commit(_ => { }));
    }
}

public class PolicyTests
{
    [Fact]
    public void Default_is_20_characters_with_every_type()
    {
        var p = new PasswordPolicy();
        Assert.Equal(20, p.Length);
        for (var i = 0; i < 500; i++)
        {
            var pw = p.Generate();
            Assert.Equal(20, pw.Length);
            Assert.Empty(p.Missing(pw));
        }
    }

    [Fact]
    public void Every_length_and_type_combination_is_respected()
    {
        foreach (var length in new[] { 12, 14, 18, 20 })
            for (var mask = 1; mask < 16; mask++)
            {
                var p = new PasswordPolicy { Length = length, Upper = (mask & 1) > 0, Lower = (mask & 2) > 0, Digits = (mask & 4) > 0, Symbols = (mask & 8) > 0 };
                var pw = p.Generate();
                Assert.Equal(length, pw.Length);
                Assert.Equal(p.Upper, pw.Any(PasswordPolicy.UpperChars.Contains));
                Assert.Equal(p.Lower, pw.Any(PasswordPolicy.LowerChars.Contains));
                Assert.Equal(p.Digits, pw.Any(PasswordPolicy.DigitChars.Contains));
                Assert.Equal(p.Symbols, pw.Any(PasswordPolicy.SymbolChars.Contains));
            }
        Assert.Throws<VaultException>(() => new PasswordPolicy { Upper = false, Lower = false, Digits = false, Symbols = false }.Generate());
        Assert.Throws<VaultException>(() => new PasswordPolicy { Length = 13 }.Generate());
    }

    [Fact]
    public void Missing_reports_each_gap()
    {
        Assert.Equal(4, new PasswordPolicy().Missing("abc").Count);
        Assert.Empty(new PasswordPolicy { Symbols = false }.Missing("Abcdefghijk1"));
    }
}

public class TotpTests
{
    [Theory] // RFC 6238 appendix B, last six digits
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1234567890, "005924")]
    [InlineData(20000000000, "353130")]
    public void Matches_rfc6238(long unix, string expected) =>
        Assert.Equal(expected, Totp.Code(Base32.Encode(Encoding.ASCII.GetBytes("12345678901234567890")), DateTimeOffset.FromUnixTimeSeconds(unix)));

    [Fact]
    public void Verify_allows_one_step_of_drift_only()
    {
        var secret = Totp.NewSecret();
        var now = DateTimeOffset.FromUnixTimeSeconds(1_700_000_000);
        var code = Totp.Code(secret, now);
        Assert.True(Totp.Verify(secret, code[..3] + " " + code[3..], now));
        Assert.True(Totp.Verify(secret, code, now.AddSeconds(30)));
        Assert.False(Totp.Verify(secret, code, now.AddSeconds(90)));
        Assert.False(Totp.Verify(secret, "", now));
    }
}

public class CsvTests
{
    [Fact]
    public void Round_trips_awkward_values()
    {
        var data = VaultData.CreateDefault();
        data.Entries.Add(new Entry
        {
            FolderId = data.Folders[2].Id, Name = "Switch, \"core\"", Password = " =a,\"b;é ", Username = "admin",
            Url = "https://x.test", Hostname = "sw1", Expires = new DateTime(2027, 3, 4), Remarks = "line1\r\nline2", Tags = new() { "core", "office" }
        });
        data.Entries.Add(new Entry { FolderId = data.Folders[0].Id, Name = "minimal", Password = "p" });
        var target = new VaultData();
        var import = CsvTransfer.Import("﻿" + CsvTransfer.Export(data));
        Assert.Empty(import.Skipped);
        Assert.Equal((2, 0), import.ApplyTo(target));
        Assert.Equal(CsvTransfer.Export(data), CsvTransfer.Export(target));
        Assert.Equal((0, 2), CsvTransfer.Import(CsvTransfer.Export(data)).ApplyTo(target));
    }

    [Fact]
    public void Tags_are_tidied_and_survive_saving_and_old_csv_files()
    {
        Assert.Equal(new[] { "web", "Prod" }, Tags.Parse(" web, ,Prod; WEB "));
        Assert.Equal(Tags.MaxLength, Tags.Parse(new string('x', 99)).Single().Length);
        // Files from before tags existed still import, with no tags.
        Assert.Empty(CsvTransfer.Import("Name,Password\na,p\n").Rows[0].Entry.Tags);
        var entries = new[] { new Entry { Tags = new() { "web" } }, new Entry { Tags = new() { "WEB", "lab" } } };
        Assert.Equal(new[] { ("web", 2), ("lab", 1) }, Tags.InUse(entries));
    }

    [Fact]
    public void Reads_keepass_headers_and_semicolons_and_reports_bad_rows()
    {
        var keepass = CsvTransfer.Import("\"Account\",\"Login Name\",\"Password\",\"Web Site\",\"Comments\"\r\n\"a\",\"u\",\"p\",\"w\",\"c\"\r\n");
        Assert.Equal(("Imported", "u"), (keepass.Rows[0].Folder, keepass.Rows[0].Entry.Username));

        var r = CsvTransfer.Import("Name;Password;Expiry Date\nok;p1;2027-01-02\n;p2;\nnopass;;\nbad;p;someday\n\n");
        Assert.Single(r.Rows);
        Assert.Equal(new[] { "Line 3: no name", "Line 4: no password", "Line 5: expiry date not understood" }, r.Skipped);
        Assert.Throws<VaultException>(() => CsvTransfer.Import("foo,bar\n1,2"));
        Assert.Throws<VaultException>(() => CsvTransfer.Import("Name,Password\n\"open,1"));
    }
}

public class TagVaultTests : IDisposable
{
    readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "pmtest-" + Guid.NewGuid())).FullName;
    string VaultPath => Path.Combine(_dir, "v.pmvault");
    public void Dispose() => Directory.Delete(_dir, true);

    [Fact]
    public void Tags_are_saved_and_a_vault_without_them_opens()
    {
        const string master = "correct horse battery";
        using (var s = VaultSession.Create(VaultPath, master).Session)
            s.Commit(d => d.Entries.Add(new Entry { Name = "a", Password = "p", FolderId = d.Folders[0].Id, Tags = new() { "web", "prod" } }));
        using (var s = VaultSession.Open(VaultPath, master))
        {
            Assert.Equal(new[] { "web", "prod" }, s.Data.Entries.Single().Tags);
            s.Commit(d => d.Entries.Add(new Entry { Name = "b", Password = "p", FolderId = d.Folders[0].Id }));
        }
        using var o = VaultSession.Open(VaultPath, master);
        Assert.Empty(o.Data.Entries.Single(e => e.Name == "b").Tags);
    }
}
