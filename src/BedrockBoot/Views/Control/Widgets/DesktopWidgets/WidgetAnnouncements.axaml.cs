using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using BedrockBoot.Localization.Avalonia;
using BedrockBoot.Models.Announcements;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Standard.Interface;

namespace BedrockBoot.Views.Control.Widgets.DesktopWidgets;

public partial class WidgetAnnouncements : IWidgetTemplated
{
    private IReadOnlyList<Announcement> _items = [];
    private int _index;
    private IDisposable? _badgeBinding;

    public WidgetAnnouncements()
    {
        SupportWidgetSize = [WidgetSize.Large, WidgetSize.ExtraLarge];
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            LanguageService.Current.CultureChanged += OnCultureChanged;
            var items = await AnnouncementService.GetAsync();
            if (IsLoaded) SetItems(items);
        };
        Unloaded += (_, _) => LanguageService.Current.CultureChanged -= OnCultureChanged;
    }

    internal void SetItems(IReadOnlyList<Announcement> items)
    {
        _items = items;
        Empty.IsVisible = items.Count == 0;
        Details.IsVisible = Badge.IsVisible = DateLabel.IsVisible = items.Count > 0;
        Pager.IsVisible = items.Count > 1;
        if (items.Count == 0) return;
        PageSlider.Maximum = Math.Max(1, items.Count - 1);
        GoTo(Math.Min(_index, items.Count - 1));
    }

    private void OnCultureChanged(object? sender, string culture) => SetItems(_items);
    private void GoPrevious(object? sender, RoutedEventArgs e) => GoTo(_index - 1);
    private void GoNext(object? sender, RoutedEventArgs e) => GoTo(_index + 1);
    private void ShowDetails(object? sender, RoutedEventArgs e) => _ = AnnouncementDialogs.ShowAsync(_items[_index]);

    private void OnPageChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        var index = (int)Math.Round(e.NewValue);
        if (_index != index) GoTo(index);
    }

    private void GoTo(int index)
    {
        if (index < 0 || index >= _items.Count) return;
        _index = index;
        var item = _items[index];
        var text = item.Localize(LanguageService.Current.Culture);
        _badgeBinding?.Dispose();
        _badgeBinding = AnnouncementDialogs.SetBadge(Badge, item);
        Headline.Text = text.Title;
        Summary.Text = text.Content.Replace("**", "").Replace("### ", "").ReplaceLineEndings(" ");
        DateLabel.Text = item.PublishedAt.ToLocalTime().ToString("yyyy-MM-dd");
        Previous.IsEnabled = index > 0;
        Next.IsEnabled = index + 1 < _items.Count;
        PageSlider.Value = index;
        ToolTip.SetTip(PageSlider, $"{index + 1} / {_items.Count}");
    }
}
