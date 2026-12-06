using Avalonia.Controls;
using Avalonia.Media;

namespace BedrockBoot.Models.Style;

internal static class AccentResources
{
    public static void Apply(IResourceDictionary resources, AccentPalette palette, bool dark)
    {
        var roles = palette.Map(dark);
        resources["AccentLight3"] = palette.AccentLight3;
        resources["AccentLight2"] = palette.AccentLight2;
        resources["AccentLight1"] = palette.AccentLight1;
        resources["Accent"] = palette.Accent;
        resources["AccentDark1"] = palette.AccentDark1;
        resources["AccentDark2"] = palette.AccentDark2;
        resources["AccentDark3"] = palette.AccentDark3;

        SetBrush(resources, "AccentBackgroundBrush", roles.Fill);
        SetBrush(resources, "AccentVersionLabelBrush", roles.LabelFill);
        SetBrush(resources, "AccentBackgroundHoverBrush", roles.Hover);
        SetBrush(resources, "AccentBackgroundPressedBrush", roles.Pressed);
        SetBrush(resources, "AccentBackgroundOverBrush", roles.Pressed);
        SetBrush(resources, "AccentBackgroundDisabledBrush", roles.Disabled);
        SetBrush(resources, "AccentForegroundBrush", roles.Foreground);
        SetBrush(resources, "AccentForegroundSecondaryBrush", roles.Foreground);
        SetBrush(resources, "AccentDisabledForegroundBrush", roles.DisabledForeground);
        SetBrush(resources, "AccentTextBrush", roles.Text);
        SetBrush(resources, "PrimaryAccentForegroundBrush", roles.Text);
        SetBrush(resources, "AccentBorderBrush", roles.Border);
        SetBrush(resources, "AccentBorderHoverBrush", roles.Fill);
        SetBrush(resources, "AccentLightBrush", palette.AccentLight1);
        SetBrush(resources, "AccentLighterBrush", palette.AccentLight2);
        SetBrush(resources, "AccentDarkBrush", palette.AccentDark1);
        SetBrush(resources, "AccentDarkerBrush", palette.AccentDark2);
        SetBrush(resources, "AccentDarkestBrush", palette.AccentDark3);
        SetBrush(resources, "AccentSubtleBrush", Alpha(roles.Fill, dark ? 46 : 31));
        SetBrush(resources, "AccentSubtleHoverBrush", Alpha(roles.Fill, dark ? 71 : 46));
        SetBrush(resources, "AccentSubtlePressedBrush", Alpha(roles.Fill, dark ? 92 : 61));
    }

    public static void SetBrush(IResourceDictionary resources, string key, Color color)
    {
        if (resources.TryGetValue(key, out var value) && value is SolidColorBrush brush)
            brush.Color = color;
        else
            resources[key] = new SolidColorBrush(color);
    }

    private static Color Alpha(Color color, int alpha) => Color.FromArgb((byte)alpha, color.R, color.G, color.B);
}
