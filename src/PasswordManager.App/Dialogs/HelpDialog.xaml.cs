using System.ComponentModel;
using System.Diagnostics;
using System.Windows;

namespace PasswordManager.App.Dialogs;

public partial class HelpDialog : Window
{
    const string DownloadPage = "https://dotnet.microsoft.com/download/dotnet";

    public HelpDialog()
    {
        InitializeComponent();
        RuntimeText.Text = $"• This PC is ready: the app is running on .NET {Environment.Version}.";
    }

    void OnDownload(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(DownloadPage) { UseShellExecute = true }); }
        catch (Win32Exception) { Ui.Error("The browser could not be opened. Go to " + DownloadPage); }
    }
}
