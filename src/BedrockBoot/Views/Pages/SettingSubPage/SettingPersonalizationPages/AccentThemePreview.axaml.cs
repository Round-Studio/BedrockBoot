using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using BedrockBoot.Models.Style;
using OnePointUI.Avalonia.Styling.Colors;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;

public partial class AccentThemePreview : UserControl
{
    public AccentThemePreview() => InitializeComponent();

    internal void Update(AccentPalette palette, bool dark, bool adaptive)
    {
        var theme = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        PreviewScope.RequestedThemeVariant = theme;
        DarkHeading.IsVisible = dark;
        LightHeading.IsVisible = !dark;
        if (Application.Current?.Resources[dark ? "DarkTheme" : "LightTheme"] is ResourceDictionary neutral)
        {
            Resources["BackgroundBrush"] = neutral["BackgroundBrush"];
            Resources["PrimaryForegroundBrush"] = neutral["PrimaryForegroundBrush"];
            Resources["PrimaryDisabledBorderBrush"] = neutral["PrimaryDisabledBorderBrush"];
            Resources["PrimaryDisabledForegroundBrush"] = neutral["PrimaryDisabledForegroundBrush"];
            Resources["PrimaryDisabled2ForegroundBrush"] = neutral["PrimaryDisabled2ForegroundBrush"];
        }

        if (adaptive)
        {
            AccentResources.Apply(Resources, palette, dark);
            return;
        }

        var color = palette.Accent;
        AccentResources.SetBrush(Resources, "AccentBackgroundBrush", color);
        AccentResources.SetBrush(Resources, "AccentBackgroundHoverBrush", dark ? color.Lighten(0.12) : color.Darken(0.08));
        AccentResources.SetBrush(Resources, "AccentBackgroundPressedBrush", dark ? color.Lighten(0.20) : color.Darken(0.16));
        AccentResources.SetBrush(Resources, "AccentBorderBrush", color.Darken(dark ? 0.25 : 0.15));
        AccentResources.SetBrush(Resources, "AccentBorderHoverBrush", color.Darken(dark ? 0.15 : 0.05));
        AccentResources.SetBrush(Resources, "AccentForegroundBrush", color.GetContrastColor(0.6));
        AccentResources.SetBrush(Resources, "AccentDarkestBrush", color.Darken(0.55));
        AccentResources.SetBrush(Resources, "AccentTextBrush", color);
    }
}
