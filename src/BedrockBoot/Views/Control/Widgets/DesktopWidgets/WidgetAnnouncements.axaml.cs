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
    private IDisposable? _expiryTimer;

    public WidgetAnnouncements()
    {
        SupportWidgetSize =
        [
            WidgetSize.Medium, WidgetSize.ExtraLarge,
            WidgetSize.OneByThree, WidgetSize.TwoByThree,
            WidgetSize.OneByFour, WidgetSize.TwoByFour
        ];
        InitializeComponent();
        SizeChanged += (_, e) => Grid.SetRow(PagerBox, e.NewSize.Width < 240 ? 1 : 0);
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
        if (_items.Count == 0) return;
        _index = (index + _items.Count) % _items.Count;
        var item = _items[_index];
        var text = item.Localize(LanguageService.Current.Culture);
        Badge.Child = AnnouncementDialogs.CreateBadge(item, compact: true);
        TitlePreview.SetText(text.Title);
        BodyPreview.SetText(text.Content, formatted: true);
        DateLabel.Text = item.PublishedAt.ToLocalTime().ToString("yyyy-MM-dd");
        if (!Pager.IsVisible) return;
        Pager.Update(string.Empty, _items.Count, _index + 1);
        // LotsPageFrame disables the end buttons for search results. Only announcements wrap.
        Pager.FindControl<Button>("LeftBtn")!.IsEnabled = true;
        Pager.FindControl<Button>("RightBtn")!.IsEnabled = true;
    }
}
