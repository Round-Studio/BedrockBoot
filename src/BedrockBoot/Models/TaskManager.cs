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
using System.Threading;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Task;

namespace BedrockBoot.Models;

public class TaskManager
{
    public List<TaskEntry> Tasks { get; } = new();
    public Action? OnChanged { get; set; }
    internal event Action<TaskEntry>? TaskAdded;
    internal event Action<TaskEntry, bool>? TaskRemoved;

    public double OverallProgress { get; private set; }
    public bool HasRunningTasks { get; private set; }

    private int _pendingProgress;
    private event Action<double>? OverallProgressChanged;

    public void AddOverallProgressCallback(Action<double> callback) => OverallProgressChanged += callback;
    public void RemoveOverallProgressCallback(Action<double> callback) => OverallProgressChanged -= callback;

    public string AddTask(Control item)
    {
        if (!Dispatcher.UIThread.CheckAccess()) return Dispatcher.UIThread.Invoke(() => AddTask(item));
        var entry = new TaskEntry
        {
            Item = item
        };

        if (entry.TaskItem is { } taskItem)
            taskItem.ProgressUpdated += OnTaskProgressUpdated;

        Tasks.Add(entry);
        TaskAdded?.Invoke(entry);
        OnChanged?.Invoke();
        RecalculateOverallProgress();

        return entry.TUID;
    }

    // Only the final business result is authoritative; several stages can report 100%.
    public void RemoveTask(string tuid, bool succeeded = false)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Invoke(() => RemoveTask(tuid, succeeded));
            return;
        }

        var entry = Tasks.FirstOrDefault(x => x.TUID == tuid);
        if (entry == null) return;
        if (entry.TaskItem is { } taskItem)
            taskItem.ProgressUpdated -= OnTaskProgressUpdated;

        Tasks.Remove(entry);
        TaskRemoved?.Invoke(entry, succeeded);
        OnChanged?.Invoke();
        RecalculateOverallProgress();
    }

    private void OnTaskProgressUpdated(ITaskItem taskItem)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            RecalculateOverallProgress();
            return;
        }

        // Coalesce worker reports. Only the UI thread reads the live control list.
        if (Interlocked.Exchange(ref _pendingProgress, 1) != 0) return;
        Dispatcher.UIThread.Post(() =>
        {
            Interlocked.Exchange(ref _pendingProgress, 0);
            RecalculateOverallProgress();
        });
    }

    private void RecalculateOverallProgress()
    {
        var count = 0;
        var total = 0d;
        HasRunningTasks = false;
        foreach (var entry in Tasks)
        {
            if (entry.TaskItem is not { } task) continue;
            var completed = task.IsCompleted;
            HasRunningTasks |= !completed;
            total += completed ? 100 : task.Progress;
            count++;
        }

        OverallProgress = count == 0 ? 0 : total / count;
        OverallProgressChanged?.Invoke(OverallProgress);
    }
}
