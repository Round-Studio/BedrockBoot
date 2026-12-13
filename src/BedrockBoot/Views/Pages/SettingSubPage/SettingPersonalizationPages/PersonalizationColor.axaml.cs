/*
 * BedrockBoot - A launcher for Minecraft Bedrock Edition.
 * Copyright (C) 2025-2026 Round-Studio
 *
 * This program is free software: you can redistribute it and/or modify
 * it under the terms of the GNU General Public License as published by
 * the Free Software Foundation, either version 3 of the License, or
 * (at your option) any later version.
 *
 * This program is distributed in the hope that it will be useful,
 * but WITHOUT ANY WARRANTY; without even the implied warranty of
 * MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the
 * GNU General Public License for more details.
 *
 * You should have received a copy of the GNU General Public License
 * along with this program.  If not, see <https://www.gnu.org/licenses/>.
 */

using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BedrockBoot.Models.Style;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.Control.Widgets;
using BedrockBoot.Views.Pages.MainSubPage;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.Pages.SettingSubPage.SettingPersonalizationPages;

public partial class PersonalizationColor : ISettingPage
{
    private readonly AccentThemeService _accentTheme;
    private bool _updating = true;
    private CustomAccentEditor? _editor;
    private DialogHost? _editorHost;

    public PersonalizationColor() : this(App.AccentTheme) { }

    internal PersonalizationColor(AccentThemeService accentTheme)
    {
        _accentTheme = accentTheme;
        InitializeComponent();
        ColorsView.SetColors(AccentColor.Colors);
        AccentExpander.PropertyChanged += AccentExpander_OnPropertyChanged;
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
        CloseEditor();
        base.OnDetachedFromVisualTree(e);
    }

    private void Refresh()
    {
        _updating = true;
        try
        {
            var color = _accentTheme.CurrentColor;
            var palette = AccentPalette.Create(color);
            AdaptiveColors.IsChecked = _accentTheme.UsesAdaptiveColors;
            CurrentSwatch.Background = new SolidColorBrush(color);
            CurrentHex.Text = AccentThemeService.Hex(color);
            ChooseTheme.SelectedIndex = (int)_accentTheme.Mode;
            AccentSource.SelectedItem = _accentTheme.UsesSystemAccent ? SystemAccentOption : CustomAccentOption;
            var selectedColor = _accentTheme.UsesSystemAccent ? (Color?)null : color;
            RecentColorsView.SetColors(_accentTheme.RecentColors);
            RecentColorsView.SelectColor(selectedColor);
            RecentColorsPanel.IsVisible = _accentTheme.RecentColors.Count > 0;
            ColorsView.SelectColor(selectedColor);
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

    private void AccentSource_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_updating && _editor == null && AccentSource.SelectedItem is ComboBoxItem selected)
            _accentTheme.SetSystemAccent(selected == SystemAccentOption);
    }

    private void AdaptiveColors_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!_updating)
            _accentTheme.SetAdaptiveColors(AdaptiveColors.IsChecked == true);
    }

    private void ColorsView_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_updating && _editor == null && sender is AccentPresetPicker { SelectedColor: { } color })
            _accentTheme.Commit(color);
    }

    private void CustomButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_editor != null)
            return;

        var editor = new CustomAccentEditor();
        _editor = editor;
        editor.AttachedToVisualTree += Editor_OnAttached;
        editor.DetachedFromVisualTree += Editor_OnDetached;
        editor.PreviewChanged += color => _accentTheme.Preview(color);
        editor.Confirmed += color => CloseEditor(color);
        editor.Canceled += () => CloseEditor();

        DialogHost.Show(new DialogInfo
        {
            Title = this.TryFindResource("Settings.Color.Custom", out var title) ? title as string : null,
            Content = editor
        });
    }

    private void Editor_OnAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        var editor = (CustomAccentEditor)sender!;
        if (!ReferenceEquals(editor, _editor))
        {
            // The dialog may have been queued when the settings page closed.
            Dispatcher.UIThread.Post(() =>
            {
                if (editor.IsAttachedToVisualTree())
                    _ = DialogHost.Close();
            });
            return;
        }

        editor.Begin(_accentTheme.CurrentColor);
        _editorHost = editor.FindAncestorOfType<DialogHost>();
        if (_editorHost != null)
            _editorHost.PointerPressed += EditorHost_OnPointerPressed;
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(editor, _editor))
                editor.FocusSpectrum();
        }, DispatcherPriority.Loaded);
    }

    private void Editor_OnDetached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_editorHost != null)
        {
            _editorHost.PointerPressed -= EditorHost_OnPointerPressed;
            _editorHost = null;
        }

        if (ReferenceEquals(sender, _editor))
        {
            _editor = null;
            _accentTheme.Preview(null);
        }

        if (AccentExpander.IsExpanded && CustomButton.IsEffectivelyVisible)
            CustomButton.Focus();
    }

    private void EditorHost_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && source is not DialogBorder && source.FindAncestorOfType<DialogBorder>() == null)
        {
            e.Handled = true;
            CloseEditor();
        }
    }

    private void CloseEditor(Color? color = null)
    {
        if (_editor is not { } editor)
            return;

        _editor = null;
        if (!editor.IsAttachedToVisualTree())
            return;

        if (color is { } selected)
            _accentTheme.Commit(selected);
        else
            _accentTheme.Preview(null);

        _ = DialogHost.Close();
    }

    private void AccentExpander_OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Expander.IsExpandedProperty && !AccentExpander.IsExpanded)
            CloseEditor();
    }
}
