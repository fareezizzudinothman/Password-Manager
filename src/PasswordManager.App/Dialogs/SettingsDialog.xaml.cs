using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using PasswordManager.Core;

namespace PasswordManager.App.Dialogs;

public partial class SettingsDialog : Window
{
    sealed record Choice(int Value, string Label);

    // Not a record: WPF's accessibility tree loses a row's buttons when an equal row replaces it.
    sealed class AlertRow
    {
        public AlertRow(AlertTarget target, string error) => (Target, Error) = (target, error);
        public AlertTarget Target { get; }
        public string Error { get; }
        // Screen readers announce this.
        public override string ToString() => Title;
        public string Title => $"{Target.Channel}: {Target.Label}";
        public string TestName => $"Send test by {Target.Channel}";
        public string OffName => $"Turn off {Target.Channel}";
    }

    readonly VaultSession _session;

    public SettingsDialog(VaultSession session)
    {
        InitializeComponent();
        _session = session;
        var s = session.Data.Settings;
        LengthBox.ItemsSource = PasswordPolicy.AllowedLengths;
        LengthBox.SelectedItem = s.Password.Length;
        UpperCheck.IsChecked = s.Password.Upper;
        LowerCheck.IsChecked = s.Password.Lower;
        DigitsCheck.IsChecked = s.Password.Digits;
        SymbolsCheck.IsChecked = s.Password.Symbols;
        EnforceCheck.IsChecked = s.Password.EnforceOnTyped;

        var locks = new Choice[] { new(1, "1 minute"), new(5, "5 minutes"), new(15, "15 minutes"), new(30, "30 minutes"), new(0, "Never") };
        AutoLockBox.ItemsSource = locks;
        AutoLockBox.SelectedItem = locks.FirstOrDefault(c => c.Value == s.AutoLockMinutes) ?? locks[1];
        var clears = new[] { 10, 20, 30, 60 }.Select(n => new Choice(n, $"{n} seconds")).ToArray();
        ClipboardBox.ItemsSource = clears;
        ClipboardBox.SelectedItem = clears.FirstOrDefault(c => c.Value == s.ClipboardClearSeconds) ?? clears[1];
        ThemeList.ItemsSource = Theme.All;
        ThemeList.SelectedItem = Themes.Current;
        ShowTotpStatus();
        // Hours follow the Windows setting: "9 PM" or "21".
        var hourFormat = CultureInfo.CurrentCulture.DateTimeFormat.ShortTimePattern.Contains('H') ? "HH" : "h tt";
        HourBox.ItemsSource = Enumerable.Range(0, 24).Select(h => new Choice(h, DateTime.Today.AddHours(h).ToString(hourFormat))).ToList();
        MinuteBox.ItemsSource = Enumerable.Range(0, 60).Select(m => new Choice(m, m.ToString("00"))).ToList();
        try { ShowAlertStatus(); }
        catch (VaultException e) { AlertsError.Text = e.Message; }
    }

    void OnThemeChosen(object sender, SelectionChangedEventArgs e)
    {
        if (ThemeList.SelectedItem is Theme theme && theme != Themes.Current) Themes.Choose(theme);
    }

    void OnSave(object sender, RoutedEventArgs e)
    {
        var policy = new PasswordPolicy
        {
            Length = (int)LengthBox.SelectedItem,
            Upper = UpperCheck.IsChecked == true,
            Lower = LowerCheck.IsChecked == true,
            Digits = DigitsCheck.IsChecked == true,
            Symbols = SymbolsCheck.IsChecked == true,
            EnforceOnTyped = EnforceCheck.IsChecked == true
        };
        if (!(policy.Upper || policy.Lower || policy.Digits || policy.Symbols))
        {
            RulesError.Text = "Choose at least one character type.";
            return;
        }
        var settings = new VaultSettings
        {
            Password = policy,
            AutoLockMinutes = ((Choice)AutoLockBox.SelectedItem).Value,
            ClipboardClearSeconds = ((Choice)ClipboardBox.SelectedItem).Value
        };
        if (Ui.Commit(_session, d => d.Settings = settings)) DialogResult = true;
    }

    void ShowTotpStatus()
    {
        var on = _session.Data.TotpSecret != null;
        TotpStatus.Text = on ? "On. A code is needed after the master password." : "Off. Only the master password is needed.";
        TotpButton.Content = on ? "Turn off 2FA" : "Set up 2FA";
    }

    bool AskMasterPassword(string title, string message) => AskForMasterPassword(title, message) != null;

    /// <summary>Returns the correct master password, or null if the user cancelled.</summary>
    string? AskForMasterPassword(string title, string message)
    {
        var dialog = PromptDialog.ForMasterPassword(_session, title, message);
        dialog.Owner = this;
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    void OnTotp(object sender, RoutedEventArgs e)
    {
        if (_session.Data.TotpSecret == null) new TotpSetupDialog(_session) { Owner = this }.ShowDialog();
        else if (AskMasterPassword("Turn off 2FA", "Enter your master password to turn off two-step verification."))
            Ui.Commit(_session, d => d.TotpSecret = null);
        else return;
        // Auto-lock may have closed this window while the dialog was open.
        if (IsLoaded) ShowTotpStatus();
    }

    async void OnChangePassword(object sender, RoutedEventArgs e)
    {
        var (current, next) = (CurrentPassword.Text, NewPassword.Text);
        var key = "";
        var ok = await Ui.Guard(SecurityPanel, SecurityError, async () =>
        {
            MasterPasswordRules.Check(next);
            if (next != RepeatPassword.Text) throw new VaultException("The two new passwords are not the same.");
            await Task.Run(() =>
            {
                if (!_session.VerifyPassword(current)) throw new WrongKeyException("The current master password is not correct.");
                key = _session.ChangePassword(next);
            });
        });
        if (!ok) return;
        CurrentPassword.Text = NewPassword.Text = RepeatPassword.Text = "";
        RecoveryKeyDialog.ShowFor(_session, key, this);
        Ui.Info("The master password was changed and the old recovery key no longer works. Copies of the vault made earlier still open with the old ones, so replace those copies.");
    }

    async void OnNewRecoveryKey(object sender, RoutedEventArgs e)
    {
        if (AskForMasterPassword("New recovery key", "Enter your master password to replace the recovery key.") is not { } password) return;
        string key = "";
        if (await Ui.Guard(SecurityPanel, SecurityError, async () => key = await Task.Run(() => _session.ReplaceRecoveryKey(password))))
            RecoveryKeyDialog.ShowFor(_session, key, this);
    }

    // ---- Alerts ----

    static readonly AlertMessage TestMessage = AlertMessage.Plain(AlertMessage.SubjectStart + "test message",
        "🔑 Password Manager: this is a test. Expiry alerts will arrive here, every day while a password is expired or expires within a week.");

    void OnChannelChanged(object sender, SelectionChangedEventArgs e)
    {
        // Nothing is selected while the list is being replaced.
        if (ChannelBox.SelectedItem is not AlertChannel channel) return;
        (ChannelSteps.Text, AddressLabel.Text, AlertSecretLabel.Text) = channel switch
        {
            AlertChannel.Telegram => ("1. In Telegram, open @BotFather and send /newbot. Follow its questions.\n2. Open your new bot, press Start and send it any message.\n3. Paste the token from BotFather here.",
                "", "Bot token"),
            AlertChannel.Gmail => ("Your Gmail account sends the message to itself.\n1. Turn on 2-Step Verification for your Google account.\n2. Open myaccount.google.com/apppasswords and make an app password.\n3. Enter it here. Do not use your normal Gmail password.\nIf Google says app passwords are not available, 2-Step Verification is off, or your account does not allow them (common with work and school accounts). Use Telegram instead.",
                "Gmail address", "App password (16 letters)"),
            _ => ("Uses CallMeBot, a free unofficial service that can read these messages.\n1. Follow the steps at callmebot.com to get a key. New sign-ups are sometimes closed because the service is full.\n2. Enter your number and the key here.",
                "WhatsApp number, with + and country code", "CallMeBot API key")
        };
        AddressPanel.Visibility = channel == AlertChannel.Telegram ? Visibility.Collapsed : Visibility.Visible;
        AlertAddress.Text = AlertSecret.Text = AlertsError.Text = "";
    }

    void ShowAlertStatus()
    {
        var feed = Alerts.Find(_session.Data);
        var targets = feed?.Targets ?? new();
        AlertsStatus.Text = targets.Count == 0 ? "Alerts are off. Set up a service below to turn them on."
            : $"Alerts are on. Next check: {feed!.NextCheck(DateTime.Now):g}." + (feed.LastCheck is { } last ? $"\nLast daily check: {last:g}." : "");
        CheckTimePanel.Visibility = targets.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        HourBox.SelectedIndex = feed?.CheckTime.Hours ?? 0;
        MinuteBox.SelectedIndex = feed?.CheckTime.Minutes ?? 0;
        AlertsList.ItemsSource = targets.Select(t => new AlertRow(t, feed!.Errors.TryGetValue(t.Channel, out var error) ? "Not sent: " + error : "")).ToList();

        var left = Enum.GetValues<AlertChannel>().Where(c => targets.All(t => t.Channel != c)).ToList();
        AddLabel.Text = targets.Count == 0 ? "Send by" : "Also send by";
        AlertsForm.Visibility = left.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ChannelBox.ItemsSource = left;
        ChannelBox.SelectedIndex = left.Count > 0 ? 0 : -1;
    }

    async void OnAlertsOn(object sender, RoutedEventArgs e)
    {
        var channel = (AlertChannel)ChannelBox.SelectedItem;
        var (address, secret) = (AlertAddress.Text, AlertSecret.Text);
        var on = false;
        await Ui.Guard(AlertsPanel, AlertsError, async () =>
        {
            var target = await AlertSender.Prepare(channel, address, secret, Alerts.TestServer);
            // Anyone can write to a Telegram bot, so make sure it found the right person.
            if (channel == AlertChannel.Telegram && !Ui.Confirm($"Send the alerts to {target.Label} on Telegram?")) return;
            await AlertSender.Send(target, TestMessage);
            if (_session.Data.AlertId == null && !Ui.Commit(_session, d => d.AlertId = Guid.NewGuid())) return;
            var data = _session.Data;
            await Task.Run(() => Alerts.TurnOn(data, target));
            ShowAlertStatus();
            on = true;
        });
        if (!on) return;
        Ui.Info($"Alerts by {channel} are on, and a test message was sent. If it does not arrive in a few minutes, turn {channel} off and check the details.");
    }

    async void OnCheckTime(object sender, RoutedEventArgs e)
    {
        var time = new TimeSpan(HourBox.SelectedIndex, MinuteBox.SelectedIndex, 0);
        await Ui.Guard(AlertsPanel, AlertsError, async () =>
        {
            await Task.Run(() => Alerts.SetCheckTime(time));
            ShowAlertStatus();
        });
    }

    static AlertRow Row(object sender) => (AlertRow)((FrameworkElement)sender).DataContext;

    async void OnAlertsTest(object sender, RoutedEventArgs e)
    {
        var target = Row(sender).Target;
        if (await Ui.Guard(AlertsPanel, AlertsError, () => AlertSender.Send(target, TestMessage))) Ui.Info("The test message was sent.");
    }

    async void OnAlertsOff(object sender, RoutedEventArgs e)
    {
        var (data, channel) = (_session.Data, Row(sender).Target.Channel);
        await Ui.Guard(AlertsPanel, AlertsError, async () =>
        {
            await Task.Run(() => Alerts.TurnOff(data, channel));
            ShowAlertStatus();
        });
    }
}
