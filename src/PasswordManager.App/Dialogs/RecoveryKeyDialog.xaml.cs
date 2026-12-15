using System.Windows;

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

    void OnCopy(object sender, RoutedEventArgs e) => SecretClipboard.Copy(KeyBox.Text, 60);

    void OnContinue(object sender, RoutedEventArgs e) => Close();
}
