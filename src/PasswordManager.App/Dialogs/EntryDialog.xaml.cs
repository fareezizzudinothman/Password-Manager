using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using PasswordManager.Core;

namespace PasswordManager.App.Dialogs;

/// <summary>Adds or edits one entry and saves it before closing, so a failed save keeps the form open.</summary>
public partial class EntryDialog : Window
{
    readonly VaultSession _session;
    readonly Entry? _existing;
    readonly PasswordPolicy _policy;
    readonly List<string> _tagsInUse;

    public EntryDialog(VaultSession session, Entry? existing, Guid? folderId)
    {
        InitializeComponent();
        _session = session;
        _existing = existing;
        var saved = session.Data.Settings.Password;
        // A copy, so choosing another length here does not change the default.
        _policy = new PasswordPolicy
        {
            Length = saved.Length, Upper = saved.Upper, Lower = saved.Lower, Digits = saved.Digits, Symbols = saved.Symbols, EnforceOnTyped = saved.EnforceOnTyped
        };

        Title = existing == null ? "Add password" : "Edit password";
        var folders = session.Data.Folders;
        FolderBox.ItemsSource = folders;
        FolderBox.SelectedItem = folders.FirstOrDefault(f => f.Id == (existing?.FolderId ?? folderId)) ?? folders[0];
        LengthBox.ItemsSource = PasswordPolicy.AllowedLengths;
        LengthBox.SelectedItem = _policy.Length;
        PasswordBox.TextChanged += (_, _) =>
        {
            ErrorText.Text = "";
            ShowRules();
        };
        NameBox.TextChanged += (_, _) => ErrorText.Text = "";
        _tagsInUse = Tags.InUse(session.Data.Entries).Select(t => t.Tag).ToList();
        TagsBox.TextChanged += (_, _) => ShowTagSuggestions();

        if (existing == null) AutoMode.IsChecked = true;
        else
        {
            TypedMode.IsChecked = true;
            NameBox.Text = existing.Name;
            PasswordBox.Text = existing.Password;
            UsernameBox.Text = existing.Username ?? "";
            UrlBox.Text = existing.Url ?? "";
            HostnameBox.Text = existing.Hostname ?? "";
            ExpiresBox.SelectedDate = existing.Expires;
            RemarksBox.Text = existing.Remarks ?? "";
            TagsBox.Text = Tags.Join(existing.Tags);
        }
        ShowTagSuggestions();
        AddExpiryChoices();
        Loaded += (_, _) => NameBox.Focus();
    }

    /// <summary>Quick choices that set the expiry date counted from today, the day the password is changed.</summary>
    static readonly (string Label, int Months)[] ExpiryChoices =
        { ("Expires in...", -1), ("1 month", 1), ("2 months", 2), ("3 months", 3), ("6 months", 6), ("1 year", 12), ("No expiry", 0) };

    void AddExpiryChoices()
    {
        ExpiryChoice.ItemsSource = ExpiryChoices.Select(c => c.Label).ToList();
        ExpiryChoice.SelectedIndex = 0;
    }

    // The drop-down only fills in the date, so it goes back to its title, ready to be used again.
    void OnExpiryChoice(object sender, SelectionChangedEventArgs e)
    {
        if (ExpiryChoice.SelectedIndex <= 0) return;
        var months = ExpiryChoices[ExpiryChoice.SelectedIndex].Months;
        ExpiresBox.SelectedDate = months == 0 ? null : DateTime.Today.AddMonths(months);
        Dispatcher.BeginInvoke(() => ExpiryChoice.SelectedIndex = 0);
    }

    /// <summary>Offers tags used on other entries, so the same spelling is reused.</summary>
    void ShowTagSuggestions()
    {
        var chosen = Tags.Parse(TagsBox.Text);
        TagSuggestions.Children.Clear();
        foreach (var tag in _tagsInUse.Where(t => !chosen.Contains(t, StringComparer.CurrentCultureIgnoreCase)).Take(12))
        {
            var button = new Button { Content = "+ " + tag, Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 0, 6, 6), ToolTip = "Add this tag" };
            AutomationProperties.SetName(button, "Add tag " + tag);
            button.Click += (_, _) =>
            {
                TagsBox.Text = Tags.Join(Tags.Parse(TagsBox.Text).Append(tag));
                TagsBox.CaretIndex = TagsBox.Text.Length;
            };
            TagSuggestions.Children.Add(button);
        }
        TagSuggestions.Visibility = TagSuggestions.Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    bool IsAuto => AutoMode.IsChecked == true;

    void OnModeChanged(object sender, RoutedEventArgs e)
    {
        GeneratorPanel.Visibility = IsAuto ? Visibility.Visible : Visibility.Collapsed;
        PasswordBox.IsReadOnly = IsAuto;
        if (IsAuto)
        {
            PasswordBox.SetRevealed(true);
            PasswordBox.Text = _policy.Generate();
        }
        else
        {
            PasswordBox.SetRevealed(false);
            PasswordBox.Text = _existing?.Password ?? "";
        }
        ShowRules();
    }

    void OnLengthChanged(object sender, SelectionChangedEventArgs e)
    {
        _policy.Length = (int)LengthBox.SelectedItem;
        if (IsAuto) PasswordBox.Text = _policy.Generate();
    }

    void OnRegenerate(object sender, RoutedEventArgs e) => PasswordBox.Text = _policy.Generate();

    void ShowRules()
    {
        if (IsAuto)
        {
            RuleText.Text = "Change the character types in Settings.";
            return;
        }
        var missing = _policy.Missing(PasswordBox.Text);
        RuleText.Text = missing.Count == 0 ? "Meets your password rules." : "Still needs " + string.Join(", ", missing) + ".";
    }

    void OnSave(object sender, RoutedEventArgs e)
    {
        ErrorText.Text = Validate() ?? "";
        if (ErrorText.Text.Length > 0) return;

        static string? Optional(string text) => text.Trim() is { Length: > 0 } t ? t : null;
        var entry = new Entry
        {
            Id = _existing?.Id ?? Guid.NewGuid(),
            FolderId = ((Folder)FolderBox.SelectedItem).Id,
            Name = NameBox.Text.Trim(),
            Password = PasswordBox.Text,
            Username = Optional(UsernameBox.Text),
            Url = Optional(UrlBox.Text),
            Hostname = Optional(HostnameBox.Text),
            Expires = ExpiresBox.SelectedDate?.Date,
            Remarks = Optional(RemarksBox.Text),
            Tags = Tags.Parse(TagsBox.Text)
        };
        if (Ui.Commit(_session, d =>
            {
                var index = d.Entries.FindIndex(x => x.Id == entry.Id);
                if (index >= 0) d.Entries[index] = entry;
                else d.Entries.Add(entry);
            })) DialogResult = true;
    }

    string? Validate()
    {
        if (NameBox.Text.Trim().Length == 0) return "Enter a name.";
        if (PasswordBox.Text.Length == 0) return "Enter a password.";
        // An unchanged password may predate the rules, or come from a CSV file.
        if (IsAuto || !_policy.EnforceOnTyped || PasswordBox.Text == _existing?.Password) return null;
        var missing = _policy.Missing(PasswordBox.Text);
        return missing.Count == 0 ? null
            : $"The password needs {string.Join(", ", missing)}. You can change these rules in Settings.";
    }
}
