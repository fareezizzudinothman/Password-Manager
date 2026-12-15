namespace PasswordManager.Core;

/// <summary>
/// One colour scheme. Every property of type string except <see cref="Name"/> is a colour, and becomes the
/// brush with the same key in the app. Kept out of the UI project so the tests can check that all text is readable.
/// </summary>
public sealed class Theme
{
    public string Name { get; init; } = "";
    public bool Dark { get; init; }

    /// <summary>Main buttons, links and the selected folder.</summary>
    public string Accent { get; init; } = "";
    public string AccentHover { get; init; } = "";
    /// <summary>Text on top of <see cref="Accent"/>.</summary>
    public string OnAccent { get; init; } = "#FFFFFF";

    /// <summary>Behind everything.</summary>
    public string Page { get; init; } = "";
    /// <summary>Cards, dialogs, boxes and the table.</summary>
    public string Surface { get; init; } = "#FFFFFF";
    /// <summary>Buttons and rows under the mouse, and the table header.</summary>
    public string SurfaceHover { get; init; } = "";
    /// <summary>Selected table row.</summary>
    public string Selected { get; init; } = "";
    public string Line { get; init; } = "";
    public string InputLine { get; init; } = "";

    public string Text { get; init; } = "";
    public string Muted { get; init; } = "";
    public string Danger { get; init; } = "#B91C1C";
    public string Warning { get; init; } = "#8F4F05";

    public string Sidebar { get; init; } = "";
    public string SidebarHover { get; init; } = "";
    public string SidebarText { get; init; } = "";

    public override string ToString() => Name;

    public IEnumerable<(string Key, string Color)> Colors => typeof(Theme).GetProperties()
        .Where(p => p.PropertyType == typeof(string) && p.Name != nameof(Name))
        .Select(p => (p.Name, (string)p.GetValue(this)!));

    /// <summary>The first is the default.</summary>
    public static IReadOnlyList<Theme> All { get; } = new Theme[]
    {
        new()
        {
            Name = "Classic Blue", Accent = "#2563EB", AccentHover = "#1D4ED8",
            Page = "#F3F5F9", SurfaceHover = "#EEF2F9", Selected = "#EAF1FE", Line = "#D5DAE3", InputLine = "#848EA1",
            Text = "#172033", Muted = "#5B6579", Sidebar = "#172033", SidebarHover = "#27324A", SidebarText = "#DCE3F0"
        },
        new()
        {
            Name = "Emerald", Accent = "#047857", AccentHover = "#065F46",
            Page = "#F0F7F4", SurfaceHover = "#E8F4EE", Selected = "#D6F0E3", Line = "#CBDDD4", InputLine = "#7A9388",
            Text = "#10261D", Muted = "#4B6358", Sidebar = "#0B3B2E", SidebarHover = "#155242", SidebarText = "#D5EDE2"
        },
        new()
        {
            Name = "Sunset", Accent = "#C2410C", AccentHover = "#9A3412",
            Page = "#FDF6F0", SurfaceHover = "#FCEFE4", Selected = "#FFEEE0", Line = "#EAD8C8", InputLine = "#A38872",
            Text = "#331C10", Muted = "#755A48", Sidebar = "#4A1D1F", SidebarHover = "#672C2C", SidebarText = "#F8DFD2"
        },
        new()
        {
            Name = "Sakura", Accent = "#BE185D", AccentHover = "#9D174D",
            Page = "#FDF4F8", SurfaceHover = "#FBEAF2", Selected = "#FCE1EC", Line = "#EED3DF", InputLine = "#A9849A",
            Text = "#35132A", Muted = "#75546A", Sidebar = "#5A1A43", SidebarHover = "#75285A", SidebarText = "#FADCEA"
        },
        new()
        {
            Name = "Lavender", Accent = "#6D28D9", AccentHover = "#5B21B6",
            Page = "#F7F5FD", SurfaceHover = "#F0ECFB", Selected = "#E9E1FC", Line = "#DBD4EC", InputLine = "#8F86A8",
            Text = "#221A38", Muted = "#62597A", Sidebar = "#2E1F57", SidebarHover = "#432F78", SidebarText = "#E4DBF8"
        },
        new()
        {
            Name = "Midnight", Dark = true, Accent = "#6EA8FE", AccentHover = "#93BFFF", OnAccent = "#0B1426",
            Page = "#0F1624", Surface = "#182133", SurfaceHover = "#222E45", Selected = "#25365A", Line = "#2E3B54", InputLine = "#6A7A99",
            Text = "#E6ECF7", Muted = "#A3B0C8", Danger = "#FF9A9A", Warning = "#F6C260",
            Sidebar = "#0A101B", SidebarHover = "#1B2639", SidebarText = "#CBD6EA"
        },
        new()
        {
            Name = "Neon Purple", Dark = true, Accent = "#FF7AC6", AccentHover = "#FF9DD5", OnAccent = "#2A0B20",
            Page = "#1B1728", Surface = "#262038", SurfaceHover = "#332B4B", Selected = "#43335F", Line = "#41375C", InputLine = "#8577AB",
            Text = "#F3EEFC", Muted = "#BBAFD6", Danger = "#FF9C9C", Warning = "#F7CB6B",
            Sidebar = "#130F1F", SidebarHover = "#2A2240", SidebarText = "#DDD2F3"
        },
        new()
        {
            Name = "Terminal", Dark = true, Accent = "#3DDC84", AccentHover = "#6BE8A3", OnAccent = "#04170C",
            Page = "#0B0F0D", Surface = "#121916", SurfaceHover = "#1B2621", Selected = "#173A28", Line = "#26362E", InputLine = "#5C7A6B",
            Text = "#DDF5E7", Muted = "#93B3A2", Danger = "#FF8F8F", Warning = "#F0C75E",
            Sidebar = "#060907", SidebarHover = "#15211B", SidebarText = "#BFE5CF"
        }
    };

    public static Theme Find(string? name) => All.FirstOrDefault(t => t.Name == name) ?? All[0];
}
