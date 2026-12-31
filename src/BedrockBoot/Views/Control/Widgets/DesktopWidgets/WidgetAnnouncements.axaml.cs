using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Localization.Avalonia;
using BedrockBoot.Models.Announcements;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Standard.Interface;

namespace BedrockBoot.Views.Control.Widgets.DesktopWidgets;

public partial class WidgetAnnouncements : IWidgetTemplated
{
    private List<Announcement> _items = [];
    private int _index;
    private IDisposable? _badgeBinding;
    private IDisposable? _expiryTimer;

    public WidgetAnnouncements()
    {
        SupportWidgetSize = [WidgetSize.Large, WidgetSize.ExtraLarge];
        InitializeComponent();
        Pager.UpAction = () => GoTo(_index - 1);
        Pager.DownAction = () => GoTo(_index + 1);
        Loaded += async (_, _) =>
        {
            LanguageService.Current.CultureChanged += OnCultureChanged;
            var items = await AnnouncementService.GetAsync();
            if (IsLoaded) SetItems(items);
        };
        Unloaded += (_, _) =>
        {
            _expiryTimer?.Dispose();
            LanguageService.Current.CultureChanged -= OnCultureChanged;
        };
    }

    internal void SetItems(IReadOnlyList<Announcement> items)
    {
        _expiryTimer?.Dispose();
        var selected = _items.Count > 0 ? _items[_index].Id : null;
        _items = items.Where(item => !item.IsExpired).ToList();
        Empty.IsVisible = _items.Count == 0;
        Details.IsVisible = Badge.IsVisible = DateLabel.IsVisible = _items.Count > 0;
        Pager.IsVisible = _items.Count > 1;
        if (_items.Count == 0) return;

        var index = _items.FindIndex(item => item.Id == selected);
        GoTo(index >= 0 ? index : Math.Min(_index, _items.Count - 1));
        if (IsLoaded && _items.Min(item => item.ExpiresAt) is { } next)
            _expiryTimer = AnnouncementExpiry.Schedule(next, () => SetItems(_items));
    }

    private void OnCultureChanged(object? sender, string culture) => SetItems(_items);
    private void ShowDetails(object? sender, RoutedEventArgs e)
    {
        if (_items.Count > 0) _ = AnnouncementDialogs.ShowAsync(_items[_index]);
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
        if (Pager.IsVisible) Pager.Update(string.Empty, _items.Count, index + 1);
    }
}
