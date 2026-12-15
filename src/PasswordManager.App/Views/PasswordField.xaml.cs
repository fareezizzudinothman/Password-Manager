using System.Windows;
using System.Windows.Controls;

namespace PasswordManager.App.Views;

/// <summary>A password box with a show/hide button.</summary>
public partial class PasswordField : UserControl
{
    public event EventHandler? TextChanged;

    public PasswordField() => InitializeComponent();

    public bool IsRevealed => Plain.Visibility == Visibility.Visible;

    public string Text
    {
        get => IsRevealed ? Plain.Text : Hidden.Password;
        set
        {
            if (IsRevealed) Plain.Text = value;
            else Hidden.Password = value;
        }
    }

    public bool IsReadOnly
    {
        // PasswordBox has no read-only mode.
        set
        {
            Plain.IsReadOnly = value;
            Hidden.IsEnabled = !value;
        }
    }

    public void FocusInput()
    {
        if (IsRevealed) Plain.Focus();
        else Hidden.Focus();
    }

    public void SetRevealed(bool reveal)
    {
        if (reveal == IsRevealed) return;
        var text = Text;
        Plain.Visibility = reveal ? Visibility.Visible : Visibility.Collapsed;
        Hidden.Visibility = reveal ? Visibility.Collapsed : Visibility.Visible;
        Text = text;
        if (!reveal) Plain.Clear();
    }

    void OnReveal(object sender, RoutedEventArgs e) => SetRevealed(!IsRevealed);

    void OnChanged(object sender, RoutedEventArgs e) => TextChanged?.Invoke(this, EventArgs.Empty);
}
