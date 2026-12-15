using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using PasswordManager.Core;

namespace PasswordManager.App;

static class Ui
{
    /// <summary>Above zero while a key operation runs; auto-lock waits for it.</summary>
    public static int Busy { get; private set; }

    static Window? Owner => Application.Current.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive) ?? Application.Current.MainWindow;

    public static void Error(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Warning);

    public static void Info(string message) => Show(message, MessageBoxButton.OK, MessageBoxImage.Information);

    public static bool Confirm(string message) => Show(message, MessageBoxButton.YesNo, MessageBoxImage.Warning) == MessageBoxResult.Yes;

    static MessageBoxResult Show(string message, MessageBoxButton buttons, MessageBoxImage image)
    {
        var fallback = buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : MessageBoxResult.OK;
        return Owner is { IsLoaded: true } owner
            ? MessageBox.Show(owner, message, "Password Manager", buttons, image, fallback)
            : MessageBox.Show(message, "Password Manager", buttons, image, fallback);
    }

    /// <summary>Runs work with the area disabled and shows any expected failure in <paramref name="error"/>.</summary>
    public static async Task<bool> Guard(UIElement area, TextBlock error, Func<Task> work)
    {
        error.Text = "";
        area.IsEnabled = false;
        Busy++;
        try
        {
            await work();
            return true;
        }
        catch (VaultException e)
        {
            error.Text = e.Message;
            return false;
        }
        finally
        {
            Busy--;
            area.IsEnabled = true;
        }
    }

    // The vault itself is already saved at this point, so a failure here is only reported.
    static void SyncAlerts(VaultSession session)
    {
        try { Alerts.Sync(session.Data); }
        catch (VaultException e) { Error("Your change was saved. " + e.Message); }
    }

    /// <summary>Saves a change. Returns false, after telling the user, if nothing was saved.</summary>
    public static bool Commit(VaultSession session, Action<VaultData> change)
    {
        try
        {
            try { session.Commit(change); }
            catch (VaultConflictException e)
            {
                if (!Confirm(e.Message + "\n\nReplace that version with yours? The other version is kept as a .bak file.\n\nChoose No to keep it; then lock and unlock to load it."))
                    return false;
                session.Commit(change, overwriteExternalChanges: true);
            }
            SyncAlerts(session);
            return true;
        }
        catch (VaultException e)
        {
            Error(e.Message);
            return false;
        }
    }
}

static class SecretClipboard
{
    static readonly DispatcherTimer Timer = new();
    static string? _copied;

    static SecretClipboard() => Timer.Tick += (_, _) => Clear();

    public static bool Copy(string text, int clearAfterSeconds)
    {
        var data = new DataObject();
        data.SetText(text);
        // Documented formats that keep the value out of Win+V history and cloud clipboard.
        foreach (var format in new[] { "ExcludeClipboardContentFromMonitorProcessing", "CanIncludeInClipboardHistory", "CanUploadToCloudClipboard" })
            data.SetData(format, new MemoryStream(new byte[4]));
        try { Clipboard.SetDataObject(data, false); }
        catch (COMException)
        {
            Ui.Error("Another program is using the clipboard. Please try again.");
            return false;
        }
        _copied = text;
        Timer.Stop();
        Timer.Interval = TimeSpan.FromSeconds(clearAfterSeconds);
        Timer.Start();
        return true;
    }

    /// <summary>Clears the clipboard only if it still holds what we put there.</summary>
    public static void Clear()
    {
        if (_copied == null) return;
        try
        {
            if (Clipboard.ContainsText() && Clipboard.GetText() == _copied) Clipboard.Clear();
            _copied = null;
            Timer.Stop();
        }
        catch (COMException)
        {
            // Clipboard busy: try again shortly.
            Timer.Interval = TimeSpan.FromSeconds(1);
            Timer.Start();
        }
    }
}
