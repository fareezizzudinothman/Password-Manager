using System.Globalization;
using PasswordManager.Core;
using Xunit;

namespace PasswordManager.Tests;

public class ThemeTests
{
    public static IEnumerable<object[]> Names => Theme.All.Select(t => new object[] { t.Name });

    [Theory, MemberData(nameof(Names))]
    public void Text_is_readable(string name)
    {
        var t = Theme.Find(name);
        Assert.All(t.Colors, c => Assert.Matches("^#[0-9A-F]{6}$", c.Color));

        // WCAG AA: 4.5 for text, 3 for the outline of a box.
        var pairs = new List<(string What, string Front, string Back, double Min)>
        {
            ("button text", t.OnAccent, t.Accent, 4.5), ("button text, hover", t.OnAccent, t.AccentHover, 4.5),
            ("text on page", t.Text, t.Page, 4.5), ("hint on page", t.Muted, t.Page, 4.5),
            ("input outline", t.InputLine, t.Surface, 3),
            ("sidebar", t.SidebarText, t.Sidebar, 4.5), ("sidebar hover", t.SidebarText, t.SidebarHover, 4.5)
        };
        foreach (var back in new[] { t.Surface, t.SurfaceHover, t.Selected })
            foreach (var (what, front) in new[] { ("text", t.Text), ("hint", t.Muted), ("link", t.Accent), ("danger", t.Danger), ("warning", t.Warning) })
                pairs.Add(($"{what} on {back}", front, back, 4.5));

        var bad = pairs.Where(p => Contrast(p.Front, p.Back) < p.Min).Select(p => $"{p.What}: {Contrast(p.Front, p.Back):0.00}").ToList();
        Assert.True(bad.Count == 0, $"{name}: {string.Join("; ", bad)}");
    }

    [Fact]
    public void Names_are_unique_and_an_unknown_name_gives_the_default()
    {
        Assert.Equal(Theme.All.Count, Theme.All.Select(t => t.Name).Distinct().Count());
        Assert.Same(Theme.All[0], Theme.Find(null));
        Assert.Same(Theme.All[0], Theme.Find("removed theme"));
    }

    static double Contrast(string a, string b)
    {
        var (x, y) = (Luminance(a), Luminance(b));
        return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
    }

    static double Luminance(string hex)
    {
        double Channel(int at)
        {
            var c = int.Parse(hex.Substring(at, 2), NumberStyles.HexNumber) / 255.0;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Channel(1) + 0.7152 * Channel(3) + 0.0722 * Channel(5);
    }
}
