using System.Diagnostics;
using System.IO;
using System.Security;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using PasswordManager.Core;

namespace PasswordManager.App;

/// <summary>
/// Expiry alerts on this PC. The vault is locked when the daily check runs, so names, expiry dates and the sending
/// key are kept in alerts.dat, encrypted for this Windows account. The file has one feed per vault, by VaultData.AlertId.
/// </summary>
static class Alerts
{
    public const string CheckArgument = "--check-expiry";
    static string FilePath => Path.Combine(AppConfig.Dir, "alerts.dat");

    public static string? TestServer => Environment.GetEnvironmentVariable("PASSWORDMANAGER_ALERT_TEST_SERVER");

    static Dictionary<Guid, AlertFeed> Load()
    {
        try
        {
            var plain = ProtectedData.Unprotect(File.ReadAllBytes(FilePath), null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<Dictionary<Guid, AlertFeed>>(plain) ?? new();
        }
        // Missing, damaged, or copied from another Windows account: alerts are simply off here.
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException or CryptographicException or JsonException) { return new(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw Failed(e); }
    }

    static VaultException Failed(Exception e) => new("The expiry alerts could not be updated: " + e.Message, e);

    /// <summary>The app and the daily check can run at the same time, so every change is read-modify-write under a lock.</summary>
    static void Change(Action<Dictionary<Guid, AlertFeed>> change)
    {
        using var mutex = new Mutex(false, @"Local\PasswordManagerAlerts");
        try { mutex.WaitOne(); }
        catch (AbandonedMutexException) { /* the other process died; the lock is ours now */ }
        try
        {
            var feeds = Load();
            change(feeds);
            Directory.CreateDirectory(AppConfig.Dir);
            if (feeds.Count == 0)
            {
                File.Delete(FilePath);
                return;
            }
            var temp = FilePath + ".tmp";
            File.WriteAllBytes(temp, ProtectedData.Protect(JsonSerializer.SerializeToUtf8Bytes(feeds), null, DataProtectionScope.CurrentUser));
            File.Move(temp, FilePath, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException) { throw Failed(e); }
        finally { mutex.ReleaseMutex(); }
    }

    public static AlertFeed? Find(VaultData data) => data.AlertId is { } id ? Load().GetValueOrDefault(id) : null;

    /// <summary>Copies the vault's current names and dates to its feed. Does nothing when alerts are off.</summary>
    public static void Sync(VaultData data)
    {
        if (Find(data) == null) return;
        Change(feeds => feeds.GetValueOrDefault(data.AlertId!.Value)?.Update(data.Entries, DateTime.Today));
    }

    public static void TurnOn(VaultData data, AlertTarget target)
    {
        var time = CheckTime(Load());
        DailyTask.Register(time);
        Change(feeds =>
        {
            if (!feeds.TryGetValue(data.AlertId!.Value, out var feed)) feeds[data.AlertId.Value] = feed = new AlertFeed { CheckTime = time };
            feed.Update(data.Entries, DateTime.Today);
            feed.SetTarget(target, DateTime.Today);
        });
    }

    static TimeSpan CheckTime(Dictionary<Guid, AlertFeed> feeds) => feeds.Values.FirstOrDefault()?.CheckTime ?? AlertFeed.DefaultCheckTime;

    public static void SetCheckTime(TimeSpan time)
    {
        DailyTask.Register(time);
        Change(feeds =>
        {
            foreach (var feed in feeds.Values) feed.CheckTime = time;
        });
    }

    /// <summary>Repairs the task after the exe was moved, or the task was deleted or edited.</summary>
    public static void EnsureTask() => DailyTask.Ensure(CheckTime(Load()));

    public static void TurnOff(VaultData data, AlertChannel channel)
    {
        var last = false;
        Change(feeds =>
        {
            if (feeds.GetValueOrDefault(data.AlertId!.Value) is { } feed)
            {
                feed.RemoveTarget(channel);
                if (feed.Targets.Count == 0) feeds.Remove(data.AlertId.Value);
            }
            last = feeds.Count == 0;
        });
        if (last) DailyTask.Remove();
    }

    /// <summary>The daily check. Returns false if anything could not be sent; it stays due and is tried again tomorrow.</summary>
    public static async Task<bool> CheckAll()
    {
        var allSent = true;
        var today = DateTime.Today;
        foreach (var (id, feed) in Load())
        {
            foreach (var target in feed.Targets)
            {
                var channel = target.Channel;
                string? error = null;
                try
                {
                    foreach (var batch in feed.DueBatches(channel, today))
                    {
                        await SendWithRetry(target, AlertFeed.Message(batch, today));
                        // Saved after each message, so a later failure does not repeat this one.
                        var sent = batch.Select(i => (i.EntryId, i.Expires)).ToHashSet();
                        Change(feeds => feeds.GetValueOrDefault(id)?.Items
                            .Where(i => sent.Contains((i.EntryId, i.Expires))).ToList().ForEach(i => i.SentBy.Add(channel)));
                    }
                }
                catch (VaultException e)
                {
                    error = e.Message;
                    allSent = false;
                }
                Change(feeds =>
                {
                    if (feeds.GetValueOrDefault(id) is not { } current) return;
                    current.LastCheck = DateTime.Now;
                    if (error == null) current.Errors.Remove(channel);
                    else if (current.Targets.Any(t => t.Channel == channel)) current.Errors[channel] = error;
                });
            }
        }
        return allSent;
    }

    static async Task SendWithRetry(AlertTarget target, string text)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await AlertSender.Send(target, text);
                return;
            }
            // The network is often not ready yet just after the PC wakes up.
            catch (VaultException) when (attempt < 3) { }
            await Task.Delay(TimeSpan.FromSeconds(target.TestServer == null ? 30 : 1));
        }
    }
}

/// <summary>The Windows scheduled task that starts the check every day at the chosen time, or as soon as possible afterwards.</summary>
static class DailyTask
{
    static string Name => "Password Manager expiry alerts" + (AppConfig.IsOverridden ? " (test)" : "");

    static string Escape(string text) => SecurityElement.Escape(text)!;

    static string StartBoundary(TimeSpan time) => $"<StartBoundary>2026-01-01T{time:hh\\:mm}:00</StartBoundary>";

    public static void Register(TimeSpan time)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var xml = $@"<?xml version=""1.0"" encoding=""UTF-16""?>
<Task version=""1.2"" xmlns=""http://schemas.microsoft.com/windows/2004/02/mit/task"">
  <RegistrationInfo>
    <Description>Sends a message 7 days before a saved password expires. Turn it off in Password Manager: Settings, Alerts.</Description>
  </RegistrationInfo>
  <Triggers>
    <CalendarTrigger>
      {StartBoundary(time)}
      <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
    </CalendarTrigger>
  </Triggers>
  <Principals>
    <Principal id=""Author"">
      <UserId>{identity.User!.Value}</UserId>
      <LogonType>InteractiveToken</LogonType>
      <RunLevel>LeastPrivilege</RunLevel>
    </Principal>
  </Principals>
  <Settings>
    <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
    <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
    <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
    <StartWhenAvailable>true</StartWhenAvailable>
    <RunOnlyIfNetworkAvailable>true</RunOnlyIfNetworkAvailable>
    <ExecutionTimeLimit>PT30M</ExecutionTimeLimit>
  </Settings>
  <Actions Context=""Author"">
    <Exec>
      <Command>{Escape(Environment.ProcessPath!)}</Command>
      <Arguments>{Alerts.CheckArgument} ""{Escape(AppConfig.Dir)}""</Arguments>
    </Exec>
  </Actions>
</Task>";
        var file = Path.GetTempFileName();
        try
        {
            File.WriteAllText(file, xml, Encoding.Unicode);
            var (ok, output) = Run("/create", "/tn", Name, "/xml", file, "/f");
            if (!ok) throw new VaultException("Windows did not allow the daily check to be scheduled: " + output.Trim());
        }
        finally { File.Delete(file); }
    }

    public static void Ensure(TimeSpan time)
    {
        var (ok, output) = Run("/query", "/tn", Name, "/xml");
        if (!ok || !output.Contains(Escape(Environment.ProcessPath!), StringComparison.OrdinalIgnoreCase) || !output.Contains(StartBoundary(time))) Register(time);
    }

    public static void Remove() => Run("/delete", "/tn", Name, "/f");

    static (bool Ok, string Output) Run(params string[] arguments)
    {
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"))
        {
            CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync();
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode == 0, output + error.Result);
    }
}
