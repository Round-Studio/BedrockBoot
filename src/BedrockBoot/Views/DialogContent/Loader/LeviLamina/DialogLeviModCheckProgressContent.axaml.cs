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

namespace BedrockBoot.Views.DialogContent.Loader.LeviLamina;

/// <summary>
///     模组更新检查进度对话框：总进度（完成数/总数）+ 当前状态文字，支持随时取消。
///     取消只是信号——由检查循环通过 CancellationToken 自行结束并关对话框。
/// </summary>
public partial class DialogLeviModCheckProgressContent : UserControl
{
    /// <summary>取消令牌；检查循环与网络调用据此提前退出。由宿主把 DialogInfo 的
    /// SecondaryAction（DialogHost 自带取消按钮）接到这里。</summary>
    private readonly CancellationTokenSource _cts = new();

    /// <summary>用户是否请求过取消（点按钮后为 true，直到实例丢弃）。</summary>
    public bool IsCancelRequested { get; private set; }

    public DialogLeviModCheckProgressContent()
    {
        InitializeComponent();
    }

    /// <summary>取消令牌；检查循环与网络调用据此提前退出。</summary>
    public CancellationToken Token => _cts.Token;

    /// <summary>DialogHost 自带"取消"按钮的回调：请求取消（对话框关闭由 DialogHost 完成）。</summary>
    public void RequestCancel()
    {
        IsCancelRequested = true;
        StatusText.Text = I18nManager.Instance["Dialog.ModUpdate.Check.Cancelling"];
        _cts.Cancel();
    }

    /// <summary>更新总进度：done 为已完成模组数，total 为总数。</summary>
    public void ReportProgress(int done, int total)
    {
        Dispatcher.UIThread.Post(() =>
        {
            OverallProgress.IsIndeterminate = false;
            OverallProgress.Maximum = Math.Max(1, total);
            OverallProgress.Value = Math.Min(done, total);
            CountText.Text = string.Format(I18nManager.Instance["Dialog.ModUpdate.Check.Count"], done, total);
        });
    }

    /// <summary>更新状态行文字（如"正在匹配 BetterF3…"）。</summary>
    public void ReportStatus(string text)
    {
        Dispatcher.UIThread.Post(() => StatusText.Text = text);
    }

    /// <summary>进入收尾状态：转圈停掉，状态行换成"正在汇总"。</summary>
    public void ReportFinishing()
    {
        Dispatcher.UIThread.Post(() =>
        {
            CheckRing.IsVisible = false;
            StatusText.Text = I18nManager.Instance["Dialog.ModUpdate.Check.Finishing"];
        });
    }
}
