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
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.ShareData;

namespace BedrockBoot.Views.DialogContent;

/// <summary>
///     资源共享构建/还原进度对话框：总进度条 + 当前实例名，不支持取消，
///     启动器处理完成后自动关闭。
/// </summary>
public partial class DialogShareDataProgressContent : UserControl
{
    private readonly DispatcherTimer? _refreshTimer;
    private double _progress = -1;
    private string? _status;

    /// <param name="isEnable">true 为构建引索并迁移，false 为还原</param>
    /// <param name="completed">处理完成（成功或失败都会触发，在 UI 线程回调）</param>
    public DialogShareDataProgressContent(string root, bool isEnable, Action<List<string>> completed) : this()
    {
        _refreshTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background,
            (_, _) => Refresh());
        _refreshTimer.Start();

        Task.Run(() =>
        {
            var failed = new List<string>();
            var started = false;
            try
            {
                using var lease = SharedAssetStorage.BeginChange(root);
                var core = new ShareCore(root);
                started = true;
                if (isEnable) core.MigrateAllInstanceToShareData(ReportProgress, ReportStatus, failed);
                else core.RestoreAllInstanceFromShareData(ReportProgress, ReportStatus, failed);
            }
            catch (Exception ex)
            {
                failed.Add(ex.Message);
            }

            Dispatcher.UIThread.Post(() =>
            {
                _refreshTimer?.Stop();
                completed(failed);
                // Both migration and restoration change every instance and the shared store.
                if (started) _ = StorageRefresh.DirectoryAsync(root);
            });
        });
    }

    public DialogShareDataProgressContent()
    {
        InitializeComponent();
    }

    /// <summary>更新总进度（0~1），可从工作线程调用。</summary>
    public void ReportProgress(double value) => _progress = value;

    /// <summary>更新状态行文字（当前处理的实例），可从工作线程调用。</summary>
    public void ReportStatus(string text) => _status = text;

    /// <summary>
    ///     进度回调是逐文件触发的，这里用定时器合流，避免刷爆 UI 线程。
    /// </summary>
    private void Refresh()
    {
        if (_status != null) StatusText.Text = _status;

        if (_progress < 0) return;

        OverallProgress.IsIndeterminate = false;
        OverallProgress.Value = Math.Clamp(_progress, 0, 1);
        CountText.Text = $"{OverallProgress.Value * 100:F0} %";
    }
}
