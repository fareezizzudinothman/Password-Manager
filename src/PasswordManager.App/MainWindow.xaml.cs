using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Win32;
using PasswordManager.App.Dialogs;
using PasswordManager.App.Views;
using PasswordManager.Core;

namespace PasswordManager.App;

/// <summary>Owns the unlocked session and decides when to lock it.</summary>
public partial class MainWindow : Window
{
    readonly DispatcherTimer _idleTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    DateTime _lastInput = DateTime.UtcNow;
    Point _lastMouse;
    VaultSession? _session;

    public MainWindow()
    {
        InitializeComponent();
        InputManager.Current.PreProcessInput += (_, e) =>
        {
            // WPF also raises mouse moves when the layout changes under a still mouse; those are not activity.
            var position = Mouse.GetPosition(this);
            if (e.StagingItem.Input is KeyEventArgs or MouseButtonEventArgs or MouseWheelEventArgs
                || (e.StagingItem.Input is MouseEventArgs && position != _lastMouse)) _lastInput = DateTime.UtcNow;
            _lastMouse = position;
        };
        _idleTimer.Tick += (_, _) =>
        {
            if ((_session ?? (Host.Content as LoginView)?.AwaitingCode) is { } s && s.Data.Settings.AutoLockMinutes is > 0 and var minutes
                && DateTime.UtcNow - _lastInput > TimeSpan.FromMinutes(minutes)) Lock();
        };
        _idleTimer.Start();
        SystemEvents.SessionSwitch += OnSessionSwitch;
        Closed += (_, _) =>
        {
            SystemEvents.SessionSwitch -= OnSessionSwitch;
            SecretClipboard.Clear();
            _session?.Dispose();
        };
    }

    void OnSessionSwitch(object sender, SessionSwitchEventArgs e)
    {
        if (e.Reason == SessionSwitchReason.SessionLock) Dispatcher.Invoke(Lock);
    }

    public void ShowLogin(string? vaultPath) => Host.Content = new LoginView(this, vaultPath);

    public void ShowDashboard(VaultSession session)
    {
        AppConfig.LastVault = session.FilePath;
        _lastInput = DateTime.UtcNow;
        _session = session;
        Host.Content = new DashboardView(this, session);
    }

    public void Lock()
    {
        (Host.Content as LoginView)?.CancelCode();
        // Locking mid-operation, or while a new recovery key is on screen, could lose that key for good.
        if (_session == null || Ui.Busy > 0 || Application.Current.Windows.OfType<RecoveryKeyDialog>().Any()) return;
        var path = _session.FilePath;
        _session.Dispose();
        _session = null;
        SecretClipboard.Clear();
        foreach (var dialog in Application.Current.Windows.OfType<Window>().Where(w => w != this).ToList()) dialog.Close();
        ShowLogin(path);
    }
}
