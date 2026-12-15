using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using PasswordManager.Core;

namespace PasswordManager.App;

/// <summary>Puts a <see cref="Theme"/> on screen. Each colour becomes a brush that the XAML uses through DynamicResource.</summary>
static class Themes
{
    public static Theme Current { get; private set; } = Theme.All[0];

    /// <summary>Call once, before the first window.</summary>
    public static void Start()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler((w, _) => PaintTitleBar((Window)w)));
        Show(Theme.Find(AppConfig.ThemeName));
    }

    public static void Choose(Theme theme)
    {
        Show(theme);
        AppConfig.ThemeName = theme.Name;
    }

    static void Show(Theme theme)
    {
        Current = theme;
        foreach (var (key, color) in theme.Colors)
        {
            var brush = new SolidColorBrush(Parse(color));
            brush.Freeze();
            Application.Current.Resources[key] = brush;
        }
        foreach (Window window in Application.Current.Windows) PaintTitleBar(window);
    }

    static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);

    static void PaintTitleBar(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        // Older Windows versions do not know these and ignore them.
        Set(20, Current.Dark ? 1 : 0); // light or dark buttons
        Set(35, ColorRef(Current.Surface));
        Set(36, ColorRef(Current.Text));

        void Set(int attribute, int value) => DwmSetWindowAttribute(handle, attribute, ref value, sizeof(int));
        static int ColorRef(string color) { var c = Parse(color); return c.R | c.G << 8 | c.B << 16; }
    }

    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
