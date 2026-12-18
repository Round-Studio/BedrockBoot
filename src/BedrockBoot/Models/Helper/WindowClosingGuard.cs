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
using System.Linq;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Task;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
#if WINDOWS
using System.Windows.Forms;
#endif

namespace BedrockBoot.Models.Helper;

/// <summary>
///     主窗口关闭守卫：有未完成任务时拦截关闭并询问用户。
///     Windows 用 Win32 MessageBox 同步询问（平台消息框，跨窗口置顶），
///     其他平台回落到应用内 DialogHost 异步询问，文案与判定逻辑一致。
/// </summary>
public static class WindowClosingGuard
{
    /// <summary>
    ///     询问是否允许关闭。没有未完成任务时不弹任何窗，直接放行。
    /// </summary>
    /// <param name="owner">触发关闭的窗口（用于 Windows 置顶定位）</param>
    /// <param name="onConfirmed">用户确认退出后的回调（UI 线程触发）</param>
    /// <returns>true = 放行关闭（无任务，或用户已确认）；false = 拦截关闭</returns>
    public static bool TryConfirmClose(Window owner, Action? onConfirmed)
    {
        var runningCount = GetRunningTaskCount();
        if (runningCount == 0) return true;

#if WINDOWS
        var title = I18nManager.Instance["MainWindow.Exit.TaskRunning.Title"];
        var content = string.Format(I18nManager.Instance["MainWindow.Exit.TaskRunning.Content"], runningCount);
        var confirm = ShowWindowsMessageBox(owner, title, content);
        if (!confirm) return false;

        onConfirmed?.Invoke();
        return true;
#else
        ShowAvaloniaConfirmDialog(runningCount, onConfirmed);
        return false;
#endif
    }

    /// <summary>任务列表中未完成的任务数</summary>
    public static int GetRunningTaskCount()
    {
        var tasks = GlobalModel.TaskManager.Tasks;
        return tasks.Count(t => t.TaskItem is { IsCompleted: false });
    }

#if WINDOWS
    /// <summary>
    ///     WinForms TaskDialog（Vista 起的现代任务对话框，Win10/11 自动跟随系统主题）：
    ///     以启动器窗口为 owner 模态弹出（父子关系，弹窗期间启动器不可操作）。
    ///     Yes=确认退出，No/Esc=留在启动器。默认按钮放「否」，回车误触不会直接退出。
    /// </summary>
    private static bool ShowWindowsMessageBox(Window owner, string title, string content)
    {
        var page = new TaskDialogPage
        {
            Caption = title,
            Text = content,
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true,
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No },
            DefaultButton = TaskDialogButton.No
        };

        var hwndOwner = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        return TaskDialog.ShowDialog(hwndOwner, page) == TaskDialogButton.Yes;
    }
#else
    /// <summary>
    ///     非 Windows 平台用应用内对话框异步确认：确认后先取消本次关闭，
    ///     等用户在对话框里点确认再走退出回调
    /// </summary>
    private static void ShowAvaloniaConfirmDialog(int runningCount, Action? onConfirmed)
    {
        Dispatcher.UIThread.Post(() =>
        {
            DialogHost.Show(new DialogInfo
            {
                Title = I18nManager.Instance["MainWindow.Exit.TaskRunning.Title"],
                Content = string.Format(I18nManager.Instance["MainWindow.Exit.TaskRunning.Content"], runningCount),
                CloseButtonText = I18nManager.Instance["MainWindow.Common.Cancel"],
                PrimaryButtonText = I18nManager.Instance["MainWindow.Common.Confirm"],
                AccountButton = DialogButtons.PrimaryButton,
                PrimaryAction = () => Dispatcher.UIThread.Post(() => onConfirmed?.Invoke())
            });
        });
    }
#endif
}
