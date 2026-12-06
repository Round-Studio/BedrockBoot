using Avalonia;
using Avalonia.Controls;

namespace BedrockBoot.Models.Style;

public sealed class AccentStyle : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsAdaptiveProperty =
        AvaloniaProperty.RegisterAttached<AccentStyle, Control, bool>("IsAdaptive", inherits: true);

    public static bool GetIsAdaptive(Control control) => control.GetValue(IsAdaptiveProperty);

    public static void SetIsAdaptive(Control control, bool value) => control.SetValue(IsAdaptiveProperty, value);
}
