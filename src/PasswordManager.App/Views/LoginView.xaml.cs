using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Win32;
using PasswordManager.App.Dialogs;
using PasswordManager.Core;

namespace PasswordManager.App.Views;

public partial class LoginView : UserControl
{
    const string Filter = "Password Manager vault (*.pmvault)|*.pmvault";
    const int MaxCodeAttempts = 5;

    readonly MainWindow _main;
    string? _path;
    VaultSession? _awaitingCode;
    int _failedCodes;

    public LoginView(MainWindow main, string? vaultPath)
    {
        InitializeComponent();
        _main = main;
        _path = vaultPath;
        // The vault is already decrypted while waiting for the code, so drop it if the app closes.
        main.Closed += (_, _) => _awaitingCode?.Dispose();
        foreach (var field in new[] { CreatePassword, CreateRepeat, RecoveryPassword, RecoveryRepeat })
            field.TextChanged += (_, _) => ErrorText.Text = "";
        if (vaultPath == null) ShowWelcome();
        else if (!VaultIsMissing()) ShowUnlock();
    }

    void Show(StackPanel panel, string heading, string detail, Action focus)
    {
        foreach (var p in new[] { WelcomePanel, CreatePanel, UnlockPanel, CodePanel, RecoveryPanel })
            p.Visibility = p == panel ? Visibility.Visible : Visibility.Collapsed;
        UnlockButton.IsDefault = panel == UnlockPanel;
        CreateButton.IsDefault = panel == CreatePanel;
        CodeButton.IsDefault = panel == CodePanel;
        RecoveryButton.IsDefault = panel == RecoveryPanel;
        (Heading.Text, Detail.Text, ErrorText.Text) = (heading, detail, "");
        Dispatcher.BeginInvoke(focus, DispatcherPriority.Input);
    }

    void ShowWelcome() => Show(WelcomePanel, "Password Manager", "Your passwords are kept in one encrypted file on this PC.", () => CreateNew.Focus());

    /// <summary>A vault that was deleted, moved or is on an unplugged drive cannot be unlocked, so forget it and show the first page.</summary>
    bool VaultIsMissing()
    {
        if (File.Exists(_path)) return false;
        _path = null;
        AppConfig.LastVault = null;
        ShowWelcome();
        return true;
    }

    void ShowUnlock() => Show(UnlockPanel, "Unlock vault", _path!, UnlockPassword.FocusInput);

    void OnHelp(object sender, RoutedEventArgs e) => new HelpDialog { Owner = _main }.ShowDialog();

    void OnBack(object sender, RoutedEventArgs e) => ShowWelcome();

    void OnBackToUnlock(object sender, RoutedEventArgs e) => ShowUnlock();

    void OnShowCreate(object sender, RoutedEventArgs e)
    {
        CreatePath.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "MyPasswords" + VaultSession.Extension);
        Show(CreatePanel, "Create a vault", "Choose where to save it and set the one password you must remember. Five random words work well.", CreatePassword.FocusInput);
    }

    void OnShowRecovery(object sender, RoutedEventArgs e) =>
        Show(RecoveryPanel, "Recover vault", "This sets a new master password, turns off 2FA and gives you a new recovery key.", () => RecoveryBox.Focus());

    void OnBrowseNew(object sender, RoutedEventArgs e)
    {
        // Overwriting is refused when creating, so the dialog must not offer it.
        var dialog = new SaveFileDialog { Filter = Filter, FileName = "MyPasswords", OverwritePrompt = false };
        if (dialog.ShowDialog(_main) == true) CreatePath.Text = dialog.FileName;
    }

    void OnBrowseExisting(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Filter = Filter + "|All files (*.*)|*.*" };
        if (dialog.ShowDialog(_main) != true) return;
        _path = dialog.FileName;
        ShowUnlock();
    }

    async void OnCreate(object sender, RoutedEventArgs e)
    {
        var (path, password) = (CreatePath.Text.Trim(), CreatePassword.Text);
        string recovery = "";
        VaultSession? session = null;
        var ok = await Ui.Guard(CreatePanel, ErrorText, async () =>
        {
            if (!Path.IsPathFullyQualified(path)) throw new VaultException("Choose a full file path, for example with Browse.");
            if (!path.EndsWith(VaultSession.Extension, StringComparison.OrdinalIgnoreCase)) path += VaultSession.Extension;
            if (password != CreateRepeat.Text) throw new VaultException("The two passwords are not the same.");
            (session, recovery) = await Task.Run(() => VaultSession.Create(path, password));
        });
        if (ok) Finish(session!, recovery);
    }

    async void OnUnlock(object sender, RoutedEventArgs e)
    {
        var (path, password) = (_path!, UnlockPassword.Text);
        if (VaultIsMissing())
        {
            UnlockPassword.Text = "";
            return;
        }
        VaultSession? session = null;
        var ok = await Ui.Guard(UnlockPanel, ErrorText, async () => session = await Task.Run(() => VaultSession.Open(path, password)));
        UnlockPassword.Text = "";
        if (!ok)
        {
            UnlockPassword.FocusInput();
            return;
        }
        if (session!.Data.TotpSecret == null)
        {
            _main.ShowDashboard(session);
            return;
        }
        _awaitingCode = session;
        _failedCodes = 0;
        CodeBox.Clear();
        Show(CodePanel, "Two-step verification", "Enter the code for Password Manager shown in Microsoft Authenticator.", () => CodeBox.Focus());
    }

    void OnVerifyCode(object sender, RoutedEventArgs e)
    {
        var session = _awaitingCode!;
        if (Totp.Verify(session.Data.TotpSecret!, CodeBox.Text, DateTimeOffset.UtcNow))
        {
            _awaitingCode = null;
            _main.ShowDashboard(session);
            return;
        }
        CodeBox.Clear();
        CodeBox.Focus();
        if (++_failedCodes < MaxCodeAttempts)
        {
            ErrorText.Text = "That code is not correct. Check that the clock on this PC and your phone are right.";
            return;
        }
        CancelCode();
        ErrorText.Text = "Too many wrong codes. Enter the master password again.";
    }

    /// <summary>The decrypted vault while the app waits for the 2FA code; auto-lock covers it too.</summary>
    public VaultSession? AwaitingCode => _awaitingCode;

    void OnCancelCode(object sender, RoutedEventArgs e) => CancelCode();

    public void CancelCode()
    {
        if (_awaitingCode == null) return;
        _awaitingCode.Dispose();
        _awaitingCode = null;
        ShowUnlock();
    }

    async void OnRecover(object sender, RoutedEventArgs e)
    {
        if (VaultIsMissing()) return;
        var (path, key, password) = (_path!, RecoveryBox.Text, RecoveryPassword.Text);
        string newKey = "";
        VaultSession? session = null;
        var ok = await Ui.Guard(RecoveryPanel, ErrorText, async () =>
        {
            MasterPasswordRules.Check(password);
            if (password != RecoveryRepeat.Text) throw new VaultException("The two passwords are not the same.");
            await Task.Run(() =>
            {
                session = VaultSession.OpenWithRecoveryKey(path, key);
                try { newKey = session.ResetAfterRecovery(password); }
                catch
                {
                    session.Dispose();
                    throw;
                }
            });
        });
        if (ok) Finish(session!, newKey);
    }

    void Finish(VaultSession session, string recoveryKey)
    {
        RecoveryKeyDialog.ShowFor(session, recoveryKey, _main);
        _main.ShowDashboard(session);
    }
}
