using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using PasswordManager.App.Dialogs;
using PasswordManager.Core;

namespace PasswordManager.App.Views;

/// <summary>A sidebar line. A null Id means "All passwords".</summary>
sealed record FolderItem(Guid? Id, string Name, int Count)
{
    public string Icon => Id == null ? "" : "";
}

/// <summary>A choice in the tag filter. A null Tag means "All tags".</summary>
sealed record TagItem(string? Tag, string Label);

sealed class EntryRow : INotifyPropertyChanged
{
    readonly Entry _entry;
    bool _revealed;

    public EntryRow(Entry entry, string? folderLabel)
    {
        _entry = entry;
        FolderLabel = folderLabel;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public Entry Entry => _entry;
    public Guid Id => _entry.Id;
    public string Name => _entry.Name;
    public string Password => _entry.Password;
    public string? Username => _entry.Username;
    public string? Url => _entry.Url;
    public string? Hostname => _entry.Hostname;
    public DateTime? Expires => _entry.Expires;
    public string? Tip => _entry.Remarks;
    public string? FolderLabel { get; }
    public IReadOnlyList<string> Tags => _entry.Tags;
    /// <summary>The folder (in All passwords) and the tags, under the name.</summary>
    public string SubLine => string.Join("  ·  ", new[] { FolderLabel, Tags.Count > 0 ? "# " + string.Join("  # ", Tags) : null }.Where(s => s != null));
    public Visibility SubLineVisibility => SubLine.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public bool HasTag(string tag) => Tags.Contains(tag, StringComparer.CurrentCultureIgnoreCase);
    public string ShownPassword => _revealed ? Password : "••••••••••••";

    public bool IsExpired => Expires < DateTime.Today;
    public bool IsExpiringSoon => Expires >= DateTime.Today && Expires <= DateTime.Today.AddDays(30);
    public string ExpiryLabel => IsExpired ? "Expired" : "Expires soon";
    public Visibility ExpiryVisibility => IsExpired || IsExpiringSoon ? Visibility.Visible : Visibility.Collapsed;

    public void ToggleReveal()
    {
        _revealed = !_revealed;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShownPassword)));
    }

    public bool Matches(string text) =>
        new[] { Name, Username, Url, Hostname, _entry.Remarks }.Concat(Tags).Any(v => v?.Contains(text, StringComparison.CurrentCultureIgnoreCase) == true);
}

/// <summary>Which of the three counts at the top is filtering the list.</summary>
enum ExpiryFilter { All, Soon, Expired }

public partial class DashboardView : UserControl
{
    const string CsvFilter = "CSV file (*.csv)|*.csv";
    readonly MainWindow _main;
    readonly VaultSession _session;
    Guid? _folderId;
    ExpiryFilter _expiry = ExpiryFilter.All;
    bool _refreshing;

    public DashboardView(MainWindow main, VaultSession session)
    {
        InitializeComponent();
        _main = main;
        _session = session;
        Refresh();
        Loaded += OnFirstLoaded;
    }

    /// <summary>Brings the alerts up to date after unlocking, and reports a failed alert.</summary>
    async void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        Loaded -= OnFirstLoaded;
        try
        {
            Alerts.Sync(_session.Data);
            if (Alerts.Find(_session.Data) is not { } feed) return;
            if (feed.Errors.Count > 0) StatusText.Text = $"An expiry alert was not sent: {string.Join(" ", feed.Errors.Values)} See Settings, Alerts.";
            await Task.Run(Alerts.EnsureTask);
        }
        catch (VaultException ex) { StatusText.Text = ex.Message; }
    }

    Folder? CurrentFolder => _session.Data.Folders.FirstOrDefault(f => f.Id == _folderId);

    void Refresh()
    {
        var data = _session.Data;
        if (CurrentFolder == null) _folderId = null;

        _refreshing = true;
        var items = new List<FolderItem> { new(null, "All passwords", data.Entries.Count) };
        items.AddRange(data.Folders.Select(f => new FolderItem(f.Id, f.Name, data.Entries.Count(e => e.FolderId == f.Id))));
        FolderList.ItemsSource = items;
        FolderList.SelectedItem = items.First(i => i.Id == _folderId);
        _refreshing = false;

        FolderTitle.Text = CurrentFolder?.Name ?? "All passwords";
        FolderActions.Visibility = _folderId == null ? Visibility.Collapsed : Visibility.Visible;
        AddEntryButton.IsEnabled = data.Folders.Count > 0;
        ShowEntries();
    }

    void ShowEntries()
    {
        var data = _session.Data;
        var rows = data.Entries.Where(e => _folderId == null || e.FolderId == _folderId)
            .OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => new EntryRow(e, _folderId == null ? data.Folders.FirstOrDefault(f => f.Id == e.FolderId)?.Name : null)).ToList();
        TotalText.Text = rows.Count.ToString();
        SoonText.Text = rows.Count(r => r.IsExpiringSoon).ToString();
        ExpiredText.Text = rows.Count(r => r.IsExpired).ToString();

        var tag = ShowTagFilter(rows);
        var search = SearchBox.Text.Trim();
        var shown = rows.Where(r => (tag == null || r.HasTag(tag)) && (search.Length == 0 || r.Matches(search))
            && _expiry switch { ExpiryFilter.Soon => r.IsExpiringSoon, ExpiryFilter.Expired => r.IsExpired, _ => true }).ToList();
        AllCard.Tag = _expiry == ExpiryFilter.All ? "on" : null;
        SoonCard.Tag = _expiry == ExpiryFilter.Soon ? "on" : null;
        ExpiredCard.Tag = _expiry == ExpiryFilter.Expired ? "on" : null;
        EntryGrid.ItemsSource = shown;
        EmptyText.Text = shown.Count > 0 ? ""
            : data.Folders.Count == 0 ? "Add a folder to start saving passwords."
            : rows.Count == 0 ? "No passwords here yet. Choose “Add password” to save one."
            : search.Length > 0 ? "Nothing matches your search."
            : _expiry == ExpiryFilter.Expired ? "No expired passwords here."
            : _expiry == ExpiryFilter.Soon ? "No passwords here expire within 30 days."
            : tag != null ? "No passwords here have that tag."
            : "Nothing matches your search.";
    }

    /// <summary>Lists the tags used in this folder, keeping the chosen one if it is still there. Returns the chosen tag.</summary>
    string? ShowTagFilter(List<EntryRow> rows)
    {
        var chosen = (TagFilter.SelectedItem as TagItem)?.Tag;
        var inUse = Tags.InUse(rows.Select(r => r.Entry));
        var items = new List<TagItem> { new(null, "All tags") };
        items.AddRange(inUse.Select(t => new TagItem(t.Tag, $"# {t.Tag}  ({t.Count})")));
        // Replacing the list on every keystroke would close the drop-down, so only when it changed.
        if (TagFilter.ItemsSource is not List<TagItem> old || !old.SequenceEqual(items))
        {
            _refreshing = true;
            TagFilter.ItemsSource = items;
            TagFilter.SelectedItem = items.FirstOrDefault(i => i.Tag != null && chosen != null && i.Tag.Equals(chosen, StringComparison.CurrentCultureIgnoreCase)) ?? items[0];
            _refreshing = false;
        }
        TagFilter.Visibility = inUse.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        return (TagFilter.SelectedItem as TagItem)?.Tag;
    }

    // Clicking the active count again goes back to all passwords.
    void ShowExpiry(ExpiryFilter filter)
    {
        _expiry = _expiry == filter ? ExpiryFilter.All : filter;
        ShowEntries();
    }

    void OnAllCard(object sender, RoutedEventArgs e) => ShowExpiry(ExpiryFilter.All);

    void OnSoonCard(object sender, RoutedEventArgs e) => ShowExpiry(ExpiryFilter.Soon);

    void OnExpiredCard(object sender, RoutedEventArgs e) => ShowExpiry(ExpiryFilter.Expired);

    void OnTagSelected(object sender, SelectionChangedEventArgs e)
    {
        if (!_refreshing) ShowEntries();
    }

    // Hyperlink is a FrameworkContentElement; buttons are FrameworkElements.
    static EntryRow Row(object sender) =>
        (EntryRow)(sender is FrameworkContentElement link ? link.DataContext : ((FrameworkElement)sender).DataContext);

    void OnFolderSelected(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || FolderList.SelectedItem is not FolderItem item) return;
        _folderId = item.Id;
        SearchBox.Clear();
        StatusText.Text = "";
        Refresh();
    }

    void OnSearch(object sender, TextChangedEventArgs e) => ShowEntries();

    // ---- Folders ----

    string? CheckFolderName(string name, Guid? self) =>
        name.Trim().Length == 0 ? "Enter a name."
        : _session.Data.Folders.Any(f => f.Id != self && f.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase)) ? "A folder with that name already exists."
        : null;

    void OnAddFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new PromptDialog("Add folder", "Folder name", "Add", validate: n => Task.FromResult(CheckFolderName(n, null))) { Owner = _main };
        if (dialog.ShowDialog() != true) return;
        var folder = new Folder { Name = dialog.Value.Trim() };
        if (!Ui.Commit(_session, d => d.Folders.Add(folder))) return;
        _folderId = folder.Id;
        Refresh();
    }

    void OnRenameFolder(object sender, RoutedEventArgs e)
    {
        var folder = CurrentFolder!;
        var dialog = new PromptDialog("Rename folder", "Folder name", "Rename", initial: folder.Name,
            validate: n => Task.FromResult(CheckFolderName(n, folder.Id))) { Owner = _main };
        if (dialog.ShowDialog() != true) return;
        if (Ui.Commit(_session, d => d.Folders.First(f => f.Id == folder.Id).Name = dialog.Value.Trim())) Refresh();
    }

    void OnDeleteFolder(object sender, RoutedEventArgs e)
    {
        var folder = CurrentFolder!;
        var count = _session.Data.Entries.Count(x => x.FolderId == folder.Id);
        var detail = count == 0 ? "It is empty." : $"This also deletes the {count} password(s) inside it. This cannot be undone.";
        if (!Ui.Confirm($"Delete the folder “{folder.Name}”?\n\n{detail}")) return;
        if (!Ui.Commit(_session, d =>
            {
                d.Folders.RemoveAll(f => f.Id == folder.Id);
                d.Entries.RemoveAll(x => x.FolderId == folder.Id);
            })) return;
        _folderId = null;
        Refresh();
    }

    // ---- Entries ----

    void OnAddEntry(object sender, RoutedEventArgs e) => EditEntry(null);

    void OnEditEntry(object sender, RoutedEventArgs e) => EditEntry(Row(sender).Id);

    void OnGridDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // Ignore double-clicks on headers and on the buttons inside a row.
        for (var o = e.OriginalSource as DependencyObject; o is Visual; o = VisualTreeHelper.GetParent(o))
        {
            if (o is Button) return;
            if (o is not DataGridRow { DataContext: EntryRow row }) continue;
            EditEntry(row.Id);
            return;
        }
    }

    void EditEntry(Guid? id)
    {
        var existing = _session.Data.Entries.FirstOrDefault(x => x.Id == id);
        if (new EntryDialog(_session, existing, _folderId) { Owner = _main }.ShowDialog() != true) return;
        Refresh();
        StatusText.Text = "Saved.";
    }

    void OnDeleteEntry(object sender, RoutedEventArgs e)
    {
        var row = Row(sender);
        if (!Ui.Confirm($"Delete the password for “{row.Name}”? This cannot be undone.")) return;
        if (Ui.Commit(_session, d => d.Entries.RemoveAll(x => x.Id == row.Id))) Refresh();
    }

    void OnReveal(object sender, RoutedEventArgs e) => Row(sender).ToggleReveal();

    void OnCopy(object sender, RoutedEventArgs e)
    {
        var seconds = _session.Data.Settings.ClipboardClearSeconds;
        if (SecretClipboard.Copy(Row(sender).Password, seconds))
            StatusText.Text = $"Password copied. It will be cleared from the clipboard in {seconds} seconds.";
    }

    void OnOpenUrl(object sender, RoutedEventArgs e)
    {
        var text = Row(sender).Url ?? "";
        if (!text.Contains("://")) text = "https://" + text;
        // Only web links: a stored value must never be able to start a program.
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            Ui.Error("Only http and https addresses can be opened.");
            return;
        }
        Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true });
    }

    // ---- CSV, settings, lock ----

    void OnExport(object sender, RoutedEventArgs e)
    {
        var dialog = PromptDialog.ForMasterPassword(_session, "Export CSV",
            "The CSV file will contain every password in plain, readable text. Delete it as soon as you no longer need it.\n\nEnter your master password to continue.");
        dialog.Owner = _main;
        if (dialog.ShowDialog() != true) return;
        var save = new SaveFileDialog { Filter = CsvFilter, FileName = $"passwords-{DateTime.Today:yyyy-MM-dd}.csv" };
        if (save.ShowDialog(_main) != true) return;
        try
        {
            var count = _session.Data.Entries.Count;
            // The byte order mark makes Excel read accented characters correctly.
            File.WriteAllText(save.FileName, CsvTransfer.Export(_session.Data), new UTF8Encoding(true));
            StatusText.Text = $"Exported {count} password(s) to {save.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultException)
        {
            Ui.Error("The export failed: " + ex.Message);
        }
    }

    void OnImport(object sender, RoutedEventArgs e)
    {
        var open = new OpenFileDialog { Filter = CsvFilter };
        if (open.ShowDialog(_main) != true) return;
        CsvImport import;
        try { import = CsvTransfer.Import(File.ReadAllText(open.FileName)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or VaultException)
        {
            Ui.Error("The import failed: " + ex.Message);
            return;
        }
        (int Added, int Duplicates) result = default;
        if (import.Rows.Count > 0 && !Ui.Commit(_session, d => result = import.ApplyTo(d))) return;
        Refresh();

        var message = $"Imported {result.Added} password(s).";
        if (result.Duplicates > 0) message += $"\nLeft out {result.Duplicates} already in the vault.";
        if (import.Skipped.Count > 0)
            message += $"\n\nSkipped {import.Skipped.Count} row(s):\n" + string.Join("\n", import.Skipped.Take(10)) + (import.Skipped.Count > 10 ? "\n…" : "");
        Ui.Info(message + "\n\nThe CSV file still holds readable passwords. Delete it when you are done.");
    }

    void OnHelp(object sender, RoutedEventArgs e) => new HelpDialog { Owner = _main }.ShowDialog();

    void OnSettings(object sender, RoutedEventArgs e) => new SettingsDialog(_session) { Owner = _main }.ShowDialog();

    void OnLock(object sender, RoutedEventArgs e) => _main.Lock();
}
