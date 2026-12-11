using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using Avalonia.Styling;
using BedrockBoot.Models.Style;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Colors;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;

public partial class AccentThemePreview : UserControl
{
    public static readonly StyledProperty<bool> AreButtonsEnabledProperty =
        AvaloniaProperty.Register<AccentThemePreview, bool>(nameof(AreButtonsEnabled), defaultValue: true);

    public bool AreButtonsEnabled
    {
        get => GetValue(AreButtonsEnabledProperty);
        set => SetValue(AreButtonsEnabledProperty, value);
    }

    public AccentThemePreview() => InitializeComponent();

    private void PreviewButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { IsEffectivelyEnabled: true })
            return;

        DialogHost.Show(new DialogInfo
        {
            Title = this.TryFindResource("Settings.Color.Preview.Dialog.Title", out var title) ? title as string : null,
            Content = new TextBlock
            {
                Text = this.TryFindResource("Settings.Color.Preview.Dialog.Message", out var message) ? message as string : null,
                MaxWidth = 320,
                TextWrapping = TextWrapping.Wrap
            },
            CloseButtonText = this.TryFindResource("Shared.Action.Close", out var close) ? close as string : null
        });
    }

    internal void Update(AccentPalette palette, bool dark, bool adaptive)
    {
        var theme = dark ? ThemeVariant.Dark : ThemeVariant.Light;
        PreviewScope.RequestedThemeVariant = theme;
        DarkHeading.IsVisible = dark;
        LightHeading.IsVisible = !dark;
        ThemeIcon.Glyph = dark ? "\uE708" : "\uE706";
        if (Application.Current?.Resources[dark ? "DarkTheme" : "LightTheme"] is ResourceDictionary neutral)
        {
            Resources["BackgroundBrush"] = neutral["BackgroundBrush"];
            Resources["BackgroundSecondaryBrush"] = neutral["BackgroundSecondaryBrush"];
            Resources["PrimaryBorderBrush"] = neutral["PrimaryBorderBrush"];
            Resources["ControlStrokeBrush"] = neutral["ControlStrokeBrush"];
            Resources["ControlElevationBorderBrush"] = neutral["ControlElevationBorderBrush"];
            Resources["ControlElevationBorderHoverBrush"] = neutral["ControlElevationBorderHoverBrush"];
            Resources["SurfaceControlBrush"] = neutral["SurfaceControlBrush"];
            Resources["SurfaceControlDisabledBrush"] = neutral["SurfaceControlDisabledBrush"];
            Resources["SurfaceSubtleHoverBrush"] = neutral["SurfaceSubtleHoverBrush"];
            Resources["SurfaceSubtlePressedBrush"] = neutral["SurfaceSubtlePressedBrush"];
            Resources["PrimaryForegroundSecondaryBrush"] = neutral["PrimaryForegroundSecondaryBrush"];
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
        // OnePointUI converts the brush to a foreground when the brush instance changes.
        if (!Resources.TryGetValue("AccentBackgroundBrush", out var background) ||
            background is not ImmutableSolidColorBrush brush || brush.Color != color)
            Resources["AccentBackgroundBrush"] = new ImmutableSolidColorBrush(color);
        AccentResources.SetBrush(Resources, "AccentBackgroundHoverBrush", dark ? color.Lighten(0.12) : color.Darken(0.08));
        AccentResources.SetBrush(Resources, "AccentBackgroundPressedBrush", dark ? color.Lighten(0.20) : color.Darken(0.16));
        AccentResources.SetBrush(Resources, "AccentBorderBrush", color.Darken(dark ? 0.25 : 0.15));
        AccentResources.SetBrush(Resources, "AccentBorderHoverBrush", color.Darken(dark ? 0.15 : 0.05));
        AccentResources.SetBrush(Resources, "AccentForegroundBrush", color.GetContrastColor(0.6));
        AccentResources.SetBrush(Resources, "AccentDarkestBrush", color.Darken(0.55));
        AccentResources.SetBrush(Resources, "AccentTextBrush", color);
    }
}
