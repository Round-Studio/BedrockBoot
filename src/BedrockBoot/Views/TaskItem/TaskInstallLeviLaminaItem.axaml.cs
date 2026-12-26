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
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using OnePointUI.Avalonia.Base.Entry;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskInstallLeviLaminaItem : UserControl, ITaskItem
{
    private readonly Dictionary<string, (DownloadBar Bar, TextBlock Percent)> _rows = new();
    private readonly Dictionary<string, double> _fileProgress = new();
    private CancellationTokenSource? _cts;

    public TaskInstallLeviLaminaItem() => InitializeComponent();

    private TaskInstallLeviLaminaItem(string version) : this()
    {
        var format = I18nManager.Instance["Task.LeviLamina.Title.Version.Format"];
        Title = format.Contains("{0}") ? string.Format(format, version) : $"LeviLamina v{version}";
        CardTitle.Text = Title;
    }

    public double Progress { get; private set; }
    public string StatusText { get; private set; } = I18nManager.Instance["Task.LeviLamina.Step.Manifest"];
    public string Title { get; } = "LeviLamina";
    public bool IsCompleted { get; private set; }
    public bool IsIndeterminate { get; private set; } = true;
    public event Action<ITaskItem>? ProgressUpdated;

    public static void Install(VersionConfig instance, string version) => _ = InstallStandaloneAsync(instance, version);

    private static async Task InstallStandaloneAsync(VersionConfig instance, string version)
    {
        try
        {
            Notify("Task.LeviLamina.Notice.Added", NoticeType.Info);
            await EnqueueAsync(instance, version, null, CancellationToken.None);
            _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(instance.VersionPath);
            Notify("Task.LeviLamina.Notice.Success", NoticeType.Success);
        }
        catch (OperationCanceledException ex) when (ex.CancellationToken.IsCancellationRequested)
        {
            Notify("Integration.Cancelled", NoticeType.Info);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"LeviLamina 安装失败: {ex}");
            Notify("Task.LeviLamina.Notice.Failed", NoticeType.Error);
        }
    }

    private static void Notify(string key, NoticeType type) => GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
    {
        Title = I18nManager.Instance["Task.LeviLamina.Notice.Title"],
        Message = I18nManager.Instance[key], NoticeType = type
    });

    // 整合包会在暂存目录中继续安装模组，最终通知、实例刷新和存储统计由父任务负责。
    internal static Task InstallForPackAsync(VersionConfig instance, string version, LeviLamina.PackInstall pack,
        CancellationToken token) => EnqueueAsync(instance, version, pack, token);

    private static async Task EnqueueAsync(VersionConfig instance, string version, LeviLamina.PackInstall? pack,
        CancellationToken token)
    {
        await Dispatcher.UIThread.InvokeAsync(async () =>
        {
            token.ThrowIfCancellationRequested();
            var item = new TaskInstallLeviLaminaItem(version);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token);
            item._cts = linked;
            var manager = GlobalModel.TaskManager;
            var id = manager.AddTask(item);
            var succeeded = false;
            try
            {
                var ok = await Task.Run(() => LeviLamina.InstallVersionCoreAsync(instance, version,
                    item.ReportFile, linked.Token, pack, item.FileInstalled), linked.Token);
                linked.Token.ThrowIfCancellationRequested();
                if (!ok) throw new IOException(I18nManager.Instance["Task.LeviLamina.Notice.Failed"]);
                succeeded = true;
                item.Progress = item.OverallBar.Value = 100;
                item.StatusText = I18nManager.Instance["Task.LeviLamina.Status.Completed"];
            }
            catch (Exception ex) when (linked.IsCancellationRequested)
            {
                item.StatusText = I18nManager.Instance["Integration.Cancelled"];
                throw new OperationCanceledException(item.StatusText, ex, linked.Token);
            }
            catch
            {
                item.StatusText = I18nManager.Instance["Task.LeviLamina.Notice.Failed"];
                throw;
            }
            finally
            {
                item.IsCompleted = true;
                item.IsIndeterminate = item.OverallBar.IsIndeterminate = false;
                item.CancelButton.IsEnabled = false;
                item.CardTitle.Text = item.StatusText;
                item._cts = null;
                item.ProgressUpdated?.Invoke(item);
                manager.RemoveTask(id, succeeded);
            }
        });
    }

    private void Cancel_OnClick(object? sender, RoutedEventArgs e) => TryCancel();

    public bool TryCancel()
    {
        if (!Dispatcher.UIThread.CheckAccess()) return Dispatcher.UIThread.Invoke(TryCancel);
        if (_cts == null || _cts.IsCancellationRequested || IsCompleted) return false;
        CancelButton.IsEnabled = false;
        CardTitle.Text = StatusText = I18nManager.Instance["Task.Game.Status.Cancelling"];
        _cts.Cancel();
        ProgressUpdated?.Invoke(this);
        return true;
    }

    // 所有进度字典和控件都由 UI 线程维护。忽略任务结束后迟到的下载回调。
    private void FileInstalled(string name) => Dispatcher.UIThread.Post(() =>
    {
        if (!IsCompleted && _cts?.IsCancellationRequested == false && _rows.TryGetValue(name, out var row))
            TaskSuccessCard.CompleteRow(row.Percent);
    });

    private void ReportFile(string name, DownloadProgress transfer) => Dispatcher.UIThread.Post(() =>
    {
        if (IsCompleted || _cts?.IsCancellationRequested != false) return;
        if (!_rows.TryGetValue(name, out var row))
        {
            row = BuildFileRow(name);
            _rows.Add(name, row);
        }
        var percent = transfer.ProgressPercentage;
        if (percent < _fileProgress.GetValueOrDefault(name)) return;
        _fileProgress[name] = percent;
        row.Bar.Update(transfer);
        row.Percent.Text = $"{percent:F0}%";
        StatusText = name;
        IsIndeterminate = OverallBar.IsIndeterminate = false;
        Progress = OverallBar.Value = _fileProgress.Values.Average();
        ProgressUpdated?.Invoke(this);
    });

    private (DownloadBar, TextBlock) BuildFileRow(string name)
    {
        var nameText = new TextBlock
        {
            Text = name, FontSize = 12,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left,
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var bar = new DownloadBar { IsIndeterminate = true };
        var percent = new TextBlock
        {
            FontSize = 12, TextAlignment = TextAlignment.Right,
            VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Opacity = 0.7
        };
        Grid.SetColumn(percent, 1);
        var row = new StackPanel { Margin = new Avalonia.Thickness(0, 0, 0, 6) };
        row.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            Children = { nameText, percent }
        });
        row.Children.Add(bar);
        FileProgressList.Children.Add(row);
        return (bar, percent);
    }
}
