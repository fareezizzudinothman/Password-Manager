using System.Windows;
using PasswordManager.Core;

namespace PasswordManager.App.Dialogs;

/// <summary>Asks for one value. The validator returns an error message, or null to accept.</summary>
public partial class PromptDialog : Window
{
    readonly bool _secret;
    readonly Func<string, Task<string?>> _validate;

    public string Value => _secret ? SecretBox.Text : PlainBox.Text;

    public PromptDialog(string title, string message, string okText, Func<string, Task<string?>> validate, string initial = "", bool secret = false)
    {
        InitializeComponent();
        (Title, MessageText.Text, OkButton.Content, PlainBox.Text) = (title, message, okText, initial);
        _validate = validate;
        _secret = secret;
        PlainBox.Visibility = secret ? Visibility.Collapsed : Visibility.Visible;
        SecretBox.Visibility = secret ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => FocusInput();
    }

    public static PromptDialog ForMasterPassword(VaultSession session, string title, string message) =>
        new(title, message, "Continue", async p => await Task.Run(() => session.VerifyPassword(p)) ? null : "The master password is not correct.", secret: true);

    void FocusInput()
    {
        if (_secret) SecretBox.FocusInput();
        else
        {
            PlainBox.Focus();
            PlainBox.SelectAll();
        }
    }

    async void OnOk(object sender, RoutedEventArgs e)
    {
        var value = Value;
        var ok = await Ui.Guard(Body, ErrorText, async () =>
        {
            if (await _validate(value) is { } error) throw new VaultException(error);
        });
        if (ok) DialogResult = true;
        else FocusInput();
    }
}
