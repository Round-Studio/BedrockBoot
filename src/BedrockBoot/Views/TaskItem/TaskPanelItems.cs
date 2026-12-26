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
using System.Threading.Tasks;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls;
using BedrockBoot.Models;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Views.Helper;

namespace BedrockBoot.Views.TaskItem;

// The manager owns running jobs. Only the panel owns their short-lived success cards.
internal sealed class TaskPanelItems : IDisposable
{
    private readonly TaskManager _manager;
    private readonly StackPanel _list;
    private readonly Func<bool> _isOpen;
    private readonly Action _refresh;
    private readonly Action _showBadge;
    private readonly Dictionary<TaskSuccessCard, IDisposable> _pending = new();
    private bool _disposed;

    public TaskPanelItems(TaskManager manager, StackPanel list, Func<bool> isOpen, Action refresh, Action showBadge)
    {
        _manager = manager;
        _list = list;
        _isOpen = isOpen;
        _refresh = refresh;
        _showBadge = showBadge;
        foreach (var entry in manager.Tasks) Attach(entry);
        manager.TaskAdded += Add;
        manager.TaskRemoved += Remove;
        _refresh();
    }

    private void Attach(TaskEntry entry)
    {
        entry.Item.Margin = new Thickness(5);
        _list.Children.Add(entry.Item);
    }

    private void Add(TaskEntry entry)
    {
        Attach(entry);
        _refresh();
        if (_isOpen()) UiMotion.Enter(entry.Item);
    }

    private void Remove(TaskEntry entry, bool succeeded)
    {
        var index = _list.Children.IndexOf(entry.Item);
        if (index < 0) return;
        if (!succeeded || entry.TaskItem is not { } task)
        {
            _list.Children.RemoveAt(index);
            _refresh();
            return;
        }

        var card = new TaskSuccessCard(task.Title) { Margin = entry.Item.Margin };
        _list.Children[index] = card;
        _refresh();
        if (_isOpen()) _ = PresentAsync(card);
        else
        {
            // Keep a short window for opening the drawer after seeing the title-bar check.
            _pending[card] = DispatcherTimer.RunOnce(() =>
            {
                if (!_pending.Remove(card)) return;
                _list.Children.Remove(card);
                _refresh();
            }, TimeSpan.FromSeconds(5));
            _showBadge();
        }
    }

    public void OnOpened()
    {
        foreach (var (card, timer) in _pending)
        {
            timer.Dispose();
            _ = PresentAsync(card, opening: true);
        }
        _pending.Clear();
    }

    private async Task PresentAsync(TaskSuccessCard card, bool opening = false)
    {
        if (opening && UiMotion.Enabled) await Task.Delay(100);
        if (_disposed) return;
        await card.ShowCheckAsync();
        await Task.Delay(1150);
        if (_disposed) return;
        if (_isOpen()) await UiMotion.ExitAsync(card);
        if (_disposed) return;
        _list.Children.Remove(card);
        _refresh();
    }

    public void Dispose()
    {
        _disposed = true;
        _manager.TaskAdded -= Add;
        _manager.TaskRemoved -= Remove;
        foreach (var timer in _pending.Values) timer.Dispose();
        _pending.Clear();
        _list.Children.Clear();
    }
}
