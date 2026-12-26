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
using System.Threading.Tasks;
using Avalonia.Threading;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using BedrockBoot.Views.Helper;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskSuccessCard : UserControl
{
    public TaskSuccessCard()
    {
        InitializeComponent();
        CheckIcon.Opacity = 0;
    }

    internal async Task ShowCheckAsync()
    {
        // A just-inserted card may not have a visual parent until the next layout pass.
        if (!IsLoaded) await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Loaded);
        CheckIcon.Opacity = 1;
        await UiMotion.CheckAsync(CheckIcon);
    }

    internal static void ShowStatusCheck(FontIcon icon)
    {
        icon.Glyph = "\uE73E";
        icon.Bind(FontIcon.ForegroundProperty, icon.GetResourceObservable("SystemFillColorSuccessBrush"));
        UiMotion.Check(icon);
    }

    // Replace only the percentage cell, preserving the row's width and alignment.
    internal static void CompleteRow(TextBlock percent)
    {
        if (percent.Parent is not Panel panel) return;
        var icon = new FontIcon
        {
            FontSize = 14, VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right
        };
        var cell = new Grid { MinWidth = Math.Max(18, Math.Max(percent.MinWidth, percent.Bounds.Width)), Margin = percent.Margin, Children = { icon } };
        Grid.SetColumn(cell, Grid.GetColumn(percent));
        panel.Children[panel.Children.IndexOf(percent)] = cell;
        ShowStatusCheck(icon);
    }

    internal TaskSuccessCard(string title) : this() => TaskTitle.Text = title;
}
