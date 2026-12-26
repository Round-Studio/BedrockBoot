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
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Account.Microsoft;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Models.Account.Microsoft;
using BedrockBoot.Models.Global;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.TaskItem;

/// <summary>
///     微软账户凭证刷新任务项。启动器启动与启动游戏前共用这一个入口，
///     上次刷新时间落在阈值内时直接跳过网络请求。
/// </summary>
public partial class TaskRefreshAccountItem : UserControl, ITaskItem
{
    /// <summary>两次刷新的最小间隔：access_token 有效期内不必重复请求令牌端点</summary>
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromHours(24);

    /// <summary>刷新必须串行：并发请求同一 refresh_token 可能导致先返回的令牌被后写入的覆盖回滚</summary>
    private static readonly SemaphoreSlim RefreshGate = new(1, 1);

    private readonly MsUserConfig _account;
    private bool _forLaunch;
    private Action<bool> _removeCallBack = _ => { };
    private CancellationTokenSource? _cts;
    private TaskCompletionSource<MsUserConfig?>? _tcs;
    private double _taskProgress;
    private string _taskStatusText = "";
    private string _taskTitle = "";
    private bool _taskIsCompleted;
    private bool _taskIsIndeterminate = true;

    public double Progress => _taskProgress;
    public string StatusText => _taskStatusText;
    public string Title => _taskTitle;
    public bool IsCompleted => _taskIsCompleted;
    public bool IsIndeterminate => _taskIsIndeterminate;

    public event Action<ITaskItem>? ProgressUpdated;

    protected void ReportProgress(double progress, string statusText, bool isIndeterminate = false)
    {
        _taskProgress = progress;
        _taskStatusText = statusText;
        _taskIsIndeterminate = isIndeterminate;
        if (progress >= 100) _taskIsCompleted = true;

        if (!Dispatcher.UIThread.CheckAccess())
            Dispatcher.UIThread.Post(() => ProgressText.Text = statusText);
        else
            ProgressText.Text = statusText;

        ProgressUpdated?.Invoke(this);
    }

    /// <summary>XAML 编译器需要的无参构造；业务入口一律用带账户的构造。</summary>
    public TaskRefreshAccountItem()
    {
        InitializeComponent();
    }

    public TaskRefreshAccountItem(MsUserConfig account)
    {
        InitializeComponent();
        _account = account;
        _taskTitle = I18nManager.Instance["Task.AccountRefresh.Title"];
    }

    public void Update(Action<bool> removeCallBack)
    {
        _removeCallBack = removeCallBack;
        CardTitle.Text = _taskTitle;

        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        Task.Run(async () =>
        {
            try
            {
                // 凭证字段落盘是密文、内存是明文：刷新直接走 MsAccountManager，落盘同样由它加密
                var refreshedSuccessfully = false;
                await RefreshGate.WaitAsync(token);
                try
                {
                    if (!NeedRefresh(_account))
                    {
                        // 上次刷新还在阈值内：没有网络动作也要让用户看到结果再移除
                        ReportProgress(100, I18nManager.Instance["Task.AccountRefresh.Skipped"]);
                        if (_tcs?.TrySetResult(_account) == true)
                            Dispatcher.UIThread.Post(() =>
                            {
                                if (token.IsCancellationRequested) return;
                                ProgressBar.IsVisible = false;
                                TaskSuccessCard.ShowStatusCheck(RefreshIcon);
                            });
                    }
                    else
                    {
                        ReportProgress(10, I18nManager.Instance["Task.AccountRefresh.Refreshing"]);
                        var refreshed = await MsAccountManager.RefreshAccountAsync(_account)
                            .ConfigureAwait(false);

                        if (refreshed != null)
                        {
                            ReportProgress(100, I18nManager.Instance["Task.AccountRefresh.Done"]);
                            refreshedSuccessfully = _tcs?.TrySetResult(refreshed) == true;
                        }
                        else
                        {
                            ShowFailure(I18nManager.Instance["Task.AccountRefresh.Failed"]);
                            CompleteFailure();
                        }
                    }
                }
                finally
                {
                    RefreshGate.Release();
                }

                if (!refreshedSuccessfully) await Task.Delay(1500, CancellationToken.None);
                _removeCallBack(refreshedSuccessfully && !token.IsCancellationRequested);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                Console.WriteLine(@"账户刷新任务已取消");
                _tcs?.TrySetResult(null);
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"账户刷新失败: {ex}");
                ShowFailure(string.Format(I18nManager.Instance["Task.Update.Error.FailFormat"], ex.Message));
                CompleteFailure(ex);
            }
        }, token);
    }

    /// <summary>切到失败状态：停止进度动画并把错误文案写到卡片上</summary>
    private void ShowFailure(string message)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowFailure(message));
            return;
        }

        _taskProgress = 100;
        _taskStatusText = message;
        _taskIsCompleted = true;
        _taskIsIndeterminate = false;

        ProgressBar.IsIndeterminate = false;
        ProgressBar.IsVisible = false;
        ProgressText.Text = message;
        if (!ProgressText.Classes.Contains("critical"))
            ProgressText.Classes.Add("critical");

        ProgressUpdated?.Invoke(this);
        if (!_forLaunch) ShowFailureDialog(message);
    }

    private void CompleteFailure(Exception? error = null)
    {
        if (_forLaunch)
            _tcs?.TrySetException(new LaunchFailure("ACCOUNT_REFRESH", "Task.AccountRefresh.Failed", error));
        else
            _tcs?.TrySetResult(null);
    }

    private void ShowFailureDialog(string message)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowFailureDialog(message));
            return;
        }

        // 启动器刚打开时 DialogHost 可能还没装配好，此时退回 Notice 提示
        if (GlobalModel.MainWindow == null) return;

        try
        {
            DialogHost.Show(new DialogInfo
            {
                Title = I18nManager.Instance["Task.AccountRefresh.Failed.Title"],
                Content = message,
                CloseButtonText = I18nManager.Instance["Shared.Action.Confirm"]
            });
        }
        catch (NullReferenceException)
        {
            GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
            {
                Title = I18nManager.Instance["Task.AccountRefresh.Failed.Title"],
                Message = message,
                NoticeType = NoticeType.Error
            });
        }
    }

    /// <summary>
    ///     上次刷新时间在阈值内则本次跳过。SavedAt 缺失（旧数据或未记录）视为需要刷新。
    /// </summary>
    public static bool NeedRefresh(MsUserConfig account)
    {
        var savedAt = account.AuthResult?.SavedAt;
        if (savedAt == default) return true;
        return DateTime.Now - savedAt >= RefreshInterval;
    }

    /// <summary>是否至少有一个账户需要刷新（用于启动阶段决定要不要挂任务项）</summary>
    public static bool NeedRefreshAny()
    {
        var accounts = MsAccountManager.Accounts?.Accounts;
        if (accounts == null) return false;
        return accounts.Where(a => a.AuthResult != null).Any(NeedRefresh);
    }

    /// <summary>
    ///     派发刷新任务并等待结果：成功返回刷新后的账户，跳过时返回原账户，取消时返回 null，启动游戏时将失败传给调用方。
    ///     启动守卫用它阻塞等待凭证就绪。
    /// </summary>
    public static async Task<MsUserConfig?> StartRefreshAndWait(MsUserConfig account, bool forLaunch = false)
    {
        // 启动守卫可能在后台线程调用本入口，UserControl 必须在 UI 线程构造，
        // 否则样式/动画关键帧归属后台线程，绑定回调时抛跨线程访问异常
        var body = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var item = new TaskRefreshAccountItem(account) { _forLaunch = forLaunch };
            item._tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var taskId = GlobalModel.TaskManager.AddTask(item);

            item.Update(succeeded => GlobalModel.TaskManager.RemoveTask(taskId, succeeded));
            return item;
        }).GetTask();

        return await body._tcs!.Task.ConfigureAwait(false);
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        TryCancel();
    }

    public bool TryCancel()
    {
        if (_cts == null || _cts.IsCancellationRequested) return false;
        _cts.Cancel();
        _tcs?.TrySetResult(null);
        _removeCallBack(false);
        return true;
    }
}
