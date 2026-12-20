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
///     Windows 用 TaskDialog 模态询问（父子窗口，跟随系统主题），
///     其他平台回落到应用内 DialogHost 异步询问，文案与判定逻辑一致。
///     三个出路：留在启动器 / 直接退出（任务随进程终止）/ 终止所有任务并退出。
/// </summary>
public static class WindowClosingGuard
{
    /// <summary>
    ///     询问是否允许关闭。没有未完成任务时不弹任何窗，直接放行。
    /// </summary>
    /// <param name="owner">触发关闭的窗口（用于 Windows 模态父子）</param>
    /// <param name="onConfirmed">用户选「退出」后的回调（UI 线程触发）</param>
    /// <param name="onForceQuit">用户选「终止所有任务并退出」后的回调（UI 线程触发；任务已全部 TryCancel）</param>
    /// <returns>true = 放行关闭（无任务，或用户已选任一退出方式）；false = 拦截关闭</returns>
    public static bool TryConfirmClose(Window owner, Action? onConfirmed, Action? onForceQuit = null)
    {
        var runningCount = GetRunningTaskCount();
        if (runningCount == 0) return true;

#if WINDOWS
        var title = I18nManager.Instance["MainWindow.Exit.TaskRunning.Title"];
        var content = string.Format(I18nManager.Instance["MainWindow.Exit.TaskRunning.Content"], runningCount);
        var result = ShowWindowsDialog(owner, title, content);
        if (result == WindowsDialogChoice.Stay) return false;

        if (result == WindowsDialogChoice.KillAllAndExit) CancelAllRunningTasks();

        var callback = result == WindowsDialogChoice.KillAllAndExit ? onForceQuit : onConfirmed;
        callback?.Invoke();
        return true;
#else
        ShowAvaloniaConfirmDialog(runningCount, onConfirmed, onForceQuit);
        return false;
#endif
    }

    /// <summary>任务列表中未完成的任务数</summary>
    public static int GetRunningTaskCount()
    {
        var tasks = GlobalModel.TaskManager.Tasks;
        return tasks.Count(t => t.TaskItem is { IsCompleted: false });
    }

    /// <summary>
    ///     对所有未完成任务发出取消请求（置令牌、杀游戏进程等）。
    ///     只请求不等待：调用方随后退出进程，收尾动作由各任务在自己线程上尽力完成
    /// </summary>
    public static void CancelAllRunningTasks()
    {
        // TryCancel 会同步触发移除回调直接改 Tasks（如 LaunchCompleted → RemoveTask），
        // 必须先快照再遍历，否则枚举中途列表被改抛 InvalidOperationException
        var tasks = GlobalModel.TaskManager.Tasks.ToList();
        foreach (var entry in tasks)
        {
            if (entry.TaskItem is not { IsCompleted: false } task) continue;
            try
            {
                task.TryCancel();
            }
            catch (Exception e)
            {
                Console.WriteLine($@"[ClosingGuard] Failed to cancel task ""{task.Title}"": {e.Message}");
            }
        }
    }

#if WINDOWS
    private enum WindowsDialogChoice
    {
        Stay,
        Exit,
        KillAllAndExit
    }

    /// <summary>
    ///     WinForms TaskDialog（Vista 起的现代任务对话框，Win10/11 自动跟随系统主题）：
    ///     以启动器窗口为 owner 模态弹出（父子关系，弹窗期间启动器不可操作）。
    ///     否=留在启动器，是=退出，自定义按钮=终止所有任务并退出。
    ///     默认按钮放「否」，回车误触不会退出。
    /// </summary>
    private static WindowsDialogChoice ShowWindowsDialog(Window owner, string title, string content)
    {
        var killAll = new TaskDialogButton(I18nManager.Instance["MainWindow.Exit.TaskRunning.KillAllAndExit"], true, true);

        var page = new TaskDialogPage
        {
            Caption = title,
            Text = content,
            Icon = TaskDialogIcon.Warning,
            AllowCancel = true,
            Buttons = { TaskDialogButton.Yes, TaskDialogButton.No, killAll },
            DefaultButton = TaskDialogButton.No
        };

        var hwndOwner = owner.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var clicked = TaskDialog.ShowDialog(hwndOwner, page);

        if (clicked == killAll) return WindowsDialogChoice.KillAllAndExit;
        if (clicked == TaskDialogButton.Yes) return WindowsDialogChoice.Exit;
        return WindowsDialogChoice.Stay;
    }
#else
    /// <summary>
    ///     非 Windows 平台用应用内对话框异步确认：确认后先取消本次关闭，
    ///     等用户在对话框里选好出路再走对应回调
    /// </summary>
    private static void ShowAvaloniaConfirmDialog(int runningCount, Action? onConfirmed, Action? onForceQuit)
    {
        Dispatcher.UIThread.Post(() =>
        {
            DialogHost.Show(new DialogInfo
            {
                Title = I18nManager.Instance["MainWindow.Exit.TaskRunning.Title"],
                Content = string.Format(I18nManager.Instance["MainWindow.Exit.TaskRunning.Content"], runningCount),
                CloseButtonText = I18nManager.Instance["MainWindow.Common.Cancel"],
                PrimaryButtonText = I18nManager.Instance["MainWindow.Exit.TaskRunning.Exit"],
                SecondaryButtonText = I18nManager.Instance["MainWindow.Exit.TaskRunning.KillAllAndExit"],
                AccountButton = DialogButtons.PrimaryButton,
                PrimaryAction = () => Dispatcher.UIThread.Post(() => onConfirmed?.Invoke()),
                SecondaryAction = () =>
                {
                    CancelAllRunningTasks();
                    Dispatcher.UIThread.Post(() => onForceQuit?.Invoke());
                }
            });
        });
    }
#endif
}
