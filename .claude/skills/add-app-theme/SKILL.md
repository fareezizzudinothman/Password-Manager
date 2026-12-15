---
name: add-app-theme
description: Add, change or remove a colour theme in Password Manager, or fix colours that look wrong in one. Use for requests about themes, dark mode, colours or the look of the app.
---

# Add an app theme

1. Add an entry to `Theme.All` in `src/PasswordManager.Core/Theme.cs`. The comments there say where each colour is used. Set `Dark = true` for a dark theme, and then also set `Surface`, `OnAccent`, `Danger` and `Warning`, whose defaults are for light themes. The theme then appears in Settings > Appearance by itself.
2. Run `dotnet test tests/PasswordManager.Tests --filter ThemeTests`. It checks that all text is readable (contrast 4.5, box outlines 3) and names each pair that is too faint. Change the colour, not the limit.
3. Run the app test (`test-password-manager` skill) and look at `theme-<name>.png`.

Rules:

- The first theme is the default. Someone using a theme that is renamed or removed goes back to it.
- The sidebar colour must differ between themes; the app test uses it to see that the theme changed.
- In XAML, write colours as `{DynamicResource Surface}` and so on. `StaticResource` or a fixed colour does not change with the theme.
- A new colour is a new string property on `Theme`; `Themes.cs` makes a brush with the same name. Add it to the readability test.
- A standard control not used before (a slider, for example) needs a style in `Controls.xaml`, as Windows draws it in fixed light colours.
- The calendar, Windows message boxes and file dialogs keep their Windows look.
