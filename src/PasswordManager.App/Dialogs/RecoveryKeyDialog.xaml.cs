using System.Windows;
using PasswordManager.Core;

namespace PasswordManager.App.Dialogs;

public partial class RecoveryKeyDialog : Window
{
    public RecoveryKeyDialog(string key)
    {
        InitializeComponent();
        KeyBox.Text = key;
        Closing += (_, e) =>
        {
            if (StoredCheck.IsChecked == true) return;
            e.Cancel = !Ui.Confirm("Close without storing the recovery key? It cannot be shown again.");
        };
    }

    /// <summary>Shows the key, then warns if the old backup is still there.</summary>
    public static void ShowFor(VaultSession session, string key, Window owner)
    {
        new RecoveryKeyDialog(key) { Owner = owner }.ShowDialog();
        if (session.LeftoverBackup is { } path)
            Ui.Error($"The old backup could not be deleted. It still opens with the old password or recovery key. Please delete it yourself:\n\n{path}");
    }

    void OnCopy(object sender, RoutedEventArgs e) => SecretClipboard.Copy(KeyBox.Text, 60);

    void OnContinue(object sender, RoutedEventArgs e) => Close();
}
