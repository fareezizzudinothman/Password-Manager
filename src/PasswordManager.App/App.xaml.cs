using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Markup;

namespace PasswordManager.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        // WPF otherwise formats dates as en-US regardless of the Windows setting.
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(CultureInfo.CurrentCulture.IetfLanguageTag)));
        DispatcherUnhandledException += (_, args) =>
        {
            args.Handled = true;
            Ui.Error(args.Exception.Message);
        };
        if (e.Args.FirstOrDefault() == Alerts.CheckArgument)
        {
            RunDailyCheck(e.Args.ElementAtOrDefault(1));
            return;
        }
        Themes.Start();
        var window = new MainWindow();
        MainWindow = window;
        window.ShowLogin(e.Args.FirstOrDefault(File.Exists) ?? AppConfig.LastVault);
        window.Show();
    }

    /// <summary>Started by the scheduled task: no window, no questions.</summary>
    async void RunDailyCheck(string? configDir)
    {
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        if (configDir != null) AppConfig.Dir = configDir;
        var ok = false;
        try { ok = await Alerts.CheckAll(); }
        catch (Exception) { /* the exit code shows in Task Scheduler */ }
        Shutdown(ok ? 0 : 1);
    }
}

/// <summary>Remembers where the last vault is and the chosen theme. Apart from this and <see cref="Alerts"/>, everything lives inside the vault.</summary>
static class AppConfig
{
    // The override keeps automated UI tests away from the user's real settings.
    static readonly string? Override = Environment.GetEnvironmentVariable("PASSWORDMANAGER_CONFIG_DIR");
    public static bool IsOverridden => Override != null;
    public static string Dir { get; set; } = Override
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PasswordManager");

    public static string? LastVault
    {
        get => Read("last-vault.json");
        set => Write("last-vault.json", value);
    }

    // Not in the vault, because the login page needs it before anything is unlocked.
    public static string? ThemeName
    {
        get => Read("theme.json");
        set => Write("theme.json", value);
    }

    static string? Read(string file)
    {
        try { return JsonSerializer.Deserialize<string>(File.ReadAllText(Path.Combine(Dir, file))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    static void Write(string file, string? value)
    {
        try
        {
            Directory.CreateDirectory(Dir);
            File.WriteAllText(Path.Combine(Dir, file), JsonSerializer.Serialize(value));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* only a convenience */ }
    }
}
