using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BedrockBoot.Models.Style;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;

public partial class PersonalizationColor : ISettingPage
{
    private readonly AccentThemeService _accentTheme;
    private bool _updating = true;
    private bool _editing;
    private bool _synchronizingHex;

    public PersonalizationColor() : this(App.AccentTheme) { }

    internal PersonalizationColor(AccentThemeService accentTheme, bool showThemeMode = true)
    {
        _accentTheme = accentTheme;
        InitializeComponent();
        PageTitle.IsVisible = showThemeMode;
        ThemeCard.IsVisible = showThemeMode;
        AccentExpander.PropertyChanged += AccentExpander_OnPropertyChanged;
        Picker.PropertyChanged += Picker_OnPropertyChanged;
        BreadcrumbItem = new List<BreadcrumbItemInfo>
        {
            new()
            {
                ItemName = "Setting.Personalization.Breadcrumb.Root",
                ItemClickAction = _ => MainSettingPage.NavigateTo(new SettingPersonalization())
            },
            new() { ItemName = "Setting.Personalization.Color.Title" }
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _accentTheme.Changed += Refresh;
        Refresh();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _accentTheme.Changed -= Refresh;
        EndEdit(false);
        base.OnDetachedFromVisualTree(e);
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var color = _accentTheme.CurrentColor;
            var palette = AccentPalette.Create(color);
            LightPreview.Update(palette, false, _accentTheme.UsesAdaptiveColors);
            DarkPreview.Update(palette, true, _accentTheme.UsesAdaptiveColors);
            AdaptiveColors.IsChecked = _accentTheme.UsesAdaptiveColors;
            CurrentSwatch.Background = new SolidColorBrush(color);
            CurrentHex.Text = AccentThemeService.Hex(color);
            ChooseTheme.SelectedIndex = (int)_accentTheme.Mode;
            SystemAccent.IsChecked = _accentTheme.UsesSystemAccent;
            ColorsView.SelectColor(_accentTheme.UsesSystemAccent ? null : color);
        }
        finally
        {
            _updating = false;
        }
    }

    private void ChooseTheme_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_updating && ChooseTheme.SelectedIndex >= 0)
            _accentTheme.SetMode((ThemeModelEnum)ChooseTheme.SelectedIndex);
    }

    private void SystemAccent_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!_updating && !_editing)
            _accentTheme.SetSystemAccent(SystemAccent.IsChecked == true);
    }

    private void AdaptiveColors_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!_updating)
            _accentTheme.SetAdaptiveColors(AdaptiveColors.IsChecked == true);
    }

    private void ColorsView_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_updating && !_editing && ColorsView.SelectedColor is { } color)
            _accentTheme.Commit(color);
    }

    private void CustomButton_OnClick(object? sender, RoutedEventArgs e)
    {
        Picker.Color = _accentTheme.CurrentColor;
        SetHexInput(Picker.Color);
        _editing = true;
        SelectionPanel.IsVisible = false;
        CustomButton.IsEnabled = false;
        PreviewCards.Orientation = Orientation.Vertical;
        Editor.IsVisible = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_editing)
                Editor.BringIntoView();
        }, DispatcherPriority.Loaded);
    }

    private void Picker_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ColorView.SelectedIndexProperty)
            ColorModelSelector.IsVisible = Picker.SelectedIndex == (int)ColorViewTab.Components;
    }

    private void ColorModelSelector_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (Picker != null && sender is ListBox { SelectedIndex: 0 or 1 } selector)
            Picker.ColorModel = selector.SelectedIndex == 0 ? ColorModel.Rgba : ColorModel.Hsva;
    }

    private void Picker_OnColorChanged(object? sender, ColorChangedEventArgs e)
    {
        if (!_editing)
            return;

        if (!_synchronizingHex)
            SetHexInput(e.NewColor);
        _accentTheme.Preview(e.NewColor);
    }

    private void HexInput_OnTextChanging(object? sender, TextChangingEventArgs e)
    {
        if (!_editing || _synchronizingHex)
            return;

        var hex = HexInput.Text ?? "";
        if (hex.StartsWith('#'))
            hex = hex[1..];

        Color color = default;
        var valid = hex.Length == 6 && Color.TryParse("#" + hex, out color);
        ConfirmColor.IsEnabled = valid;
        HexInput.Classes.Set("Invalid", !valid);
        if (!valid)
            return;

        _synchronizingHex = true;
        try
        {
            Picker.Color = color;
        }
        finally
        {
            _synchronizingHex = false;
        }
    }

    private void SetHexInput(Color color)
    {
        _synchronizingHex = true;
        try
        {
            HexInput.Text = AccentThemeService.Hex(color);
            HexInput.Classes.Set("Invalid", false);
            ConfirmColor.IsEnabled = true;
        }
        finally
        {
            _synchronizingHex = false;
        }
    }

    private void Confirm_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ConfirmColor.IsEnabled)
            EndEdit(true);
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => EndEdit(false);
    private void AccentExpander_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Expander.IsExpandedProperty && !AccentExpander.IsExpanded)
            EndEdit(false);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _editing)
        {
            EndEdit(false);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private void EndEdit(bool confirm)
    {
        if (!_editing)
            return;

        _editing = false;
        Editor.IsVisible = false;
        PreviewCards.Orientation = Orientation.Horizontal;
        CustomButton.IsEnabled = true;
        SelectionPanel.IsVisible = true;
        if (confirm)
            _accentTheme.Commit(Picker.Color);
        else
            _accentTheme.Preview(null);

        if (AccentExpander.IsExpanded && this.IsAttachedToVisualTree())
            CustomButton.Focus();
    }
}
