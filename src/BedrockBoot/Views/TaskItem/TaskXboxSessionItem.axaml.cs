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
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Task;
using BedrockBoot.Models.Global;
#if WINDOWS
using BedrockBoot.Windows.Models.Xbox;
#endif

namespace BedrockBoot.Views.TaskItem;

/// <summary>
///     多账户启动前的 Xbox 会话申请任务项：走完整条 Xbox 认证链，生成交给游戏内 XUser 桥的会话载荷。
///     令牌申请一律经由这里进行——任务列表里能看到走到哪一步，也能取消，不在后台静默跑。
/// </summary>
public partial class TaskXboxSessionItem : UserControl, ITaskItem
{
    /// <summary>访问令牌只交给认证链，Update 一开始就从这个字段取走并清掉</summary>
    private string? _msaAccessToken;

    private Action _removeCallBack = () => { };
    private CancellationTokenSource? _cts;
    private CancellationTokenRegistration _externalCancellation;
    private TaskCompletionSource<XboxSessionResult>? _tcs;

    /// <summary>没有任务界面可看时（快捷启动窗口），把进度转报给启动器自己的进度回调</summary>
    private Action<double, string>? _reportToLauncher;

    private double _taskProgress;
    private string _taskStatusText = "";
    private readonly string _taskTitle;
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

        ProgressUpdated?.Invoke(this);
    }

    /// <summary>XAML 编译器需要的无参构造；业务入口一律用 <see cref="StartAndWait"/>。</summary>
    public TaskXboxSessionItem()
    {
        InitializeComponent();
        _taskTitle = I18nManager.Instance["Task.XboxSession.Title"];
    }

    /// <summary>
    ///     派发会话申请任务并等它结束：成功时结果带会话载荷（调用方负责清零），
    ///     失败带原因，被取消时 <see cref="XboxSessionResult.IsCancelled"/>。
    ///     <paramref name="reportProgress"/> 每一步都收到百分比和已国际化的步骤名，可为 null。
    ///     <paramref name="cancellationToken"/> 取消时任务项一并收掉。
    /// </summary>
    public static async Task<XboxSessionResult> StartAndWait(
        string msaAccessToken,
        CancellationToken cancellationToken,
        Action<double, string>? reportProgress)
    {
        // 启动器可能在后台线程调用本入口，UserControl 必须在 UI 线程构造，
        // 否则样式/动画关键帧归属后台线程，绑定回调时抛跨线程访问异常
        var body = await Dispatcher.UIThread.InvokeAsync(() =>
        {
            var item = new TaskXboxSessionItem
            {
                _msaAccessToken = msaAccessToken,
                _reportToLauncher = reportProgress,
                _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously)
            };
            var taskId = GlobalModel.TaskManager.AddTask(item);

            item.Update(() => GlobalModel.TaskManager.RemoveTask(taskId), cancellationToken);
            return item;
        }).GetTask();

        return await body._tcs!.Task;
    }

    public void Update(Action removeCallBack, CancellationToken cancellationToken = default)
    {
        _removeCallBack = removeCallBack;
        CardTitle.Text = _taskTitle;
        ProgressBar.IsIndeterminate = false;
        _taskIsIndeterminate = false;

        _cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        // 外层（启动任务）被取消时同样收掉这张卡片；取消可能发生在任何线程，回 UI 线程再动任务列表
        _externalCancellation = cancellationToken.Register(() => Dispatcher.UIThread.Post(() => TryCancelCore()));

        CancellationToken token = _cts.Token;
        string? accessToken = _msaAccessToken;
        _msaAccessToken = null;

        if (string.IsNullOrEmpty(accessToken))
        {
            Fail(new InvalidDataException("Microsoft 账户缺少访问令牌。"));
            _ = RemoveAfterDelayAsync();
            return;
        }

#if WINDOWS
        // Progress<T> 在 UI 线程上创建，回调才会回到 UI 线程更新控件
        var progress = new Progress<XboxAuthProgress>(OnAuthProgress);
        Task.Run(() => RunAsync(accessToken, progress, token), token);
#else
        Fail(new InvalidOperationException("Xbox 会话申请仅支持 Windows。"));
        _ = RemoveAfterDelayAsync();
#endif
    }

    /// <summary>让用户看到结果再移除任务项。任务列表只在 UI 线程上增删。</summary>
    private async Task RemoveAfterDelayAsync()
    {
        await Task.Delay(1500, CancellationToken.None);
        _externalCancellation.Dispose();
        if (Dispatcher.UIThread.CheckAccess()) _removeCallBack.Invoke();
        else Dispatcher.UIThread.Post(() => _removeCallBack.Invoke());
    }

#if WINDOWS
    private async Task RunAsync(string accessToken, IProgress<XboxAuthProgress> progress, CancellationToken token)
    {
        try
        {
            byte[] payload = await XboxSessionAuth
                .CreateSessionPayloadAsync(accessToken, progress, token).ConfigureAwait(false);

            Console.WriteLine($@"Xbox 会话就绪（{payload.Length} 字节）");
            ReportProgress(100, I18nManager.Instance["Task.XboxSession.Done"]);
            ApplyProgressToCard();
            _tcs?.TrySetResult(new XboxSessionResult(payload, null));
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            Console.WriteLine(@"Xbox 会话申请已取消");
            // 卡片已由 TryCancel 移除，这里只负责放行等待方
            _tcs?.TrySetResult(XboxSessionResult.Cancelled);
            return;
        }
        catch (Exception ex)
        {
            // 异常信息里只有阶段名和 HTTP/XErr 码（认证链不把响应正文放进异常）
            Fail(ex);
        }

        await RemoveAfterDelayAsync();
    }

    private void OnAuthProgress(XboxAuthProgress progress)
    {
        string text = StageText(progress.Stage);
        ReportProgress(progress.Percent, text);
        ApplyProgressToCard();
        _reportToLauncher?.Invoke(progress.Percent, text);
    }

    private static string StageText(XboxAuthStage stage) => stage switch
    {
        XboxAuthStage.Preparing => I18nManager.Instance["Task.XboxSession.Step.Preparing"],
        XboxAuthStage.DeviceToken => I18nManager.Instance["Task.XboxSession.Step.DeviceToken"],
        XboxAuthStage.UserToken => I18nManager.Instance["Task.XboxSession.Step.UserToken"],
        XboxAuthStage.DeviceTicket => I18nManager.Instance["Task.XboxSession.Step.DeviceTicket"],
        XboxAuthStage.TitleToken => I18nManager.Instance["Task.XboxSession.Step.TitleToken"],
        XboxAuthStage.XstsToken => I18nManager.Instance["Task.XboxSession.Step.XstsToken"],
        XboxAuthStage.Achievements => I18nManager.Instance["Task.XboxSession.Step.Achievements"],
        XboxAuthStage.PlayFab => I18nManager.Instance["Task.XboxSession.Step.PlayFab"],
        XboxAuthStage.Multiplayer => I18nManager.Instance["Task.XboxSession.Step.Multiplayer"],
        XboxAuthStage.Realms => I18nManager.Instance["Task.XboxSession.Step.Realms"],
        XboxAuthStage.Licensing => I18nManager.Instance["Task.XboxSession.Step.Licensing"],
        XboxAuthStage.Profile => I18nManager.Instance["Task.XboxSession.Step.Profile"],
        _ => I18nManager.Instance["Task.XboxSession.Title"],
    };
#endif

    private void ApplyProgressToCard()
    {
        void Apply()
        {
            ProgressBar.Value = Math.Clamp(_taskProgress, 0, 100);
            ProgressText.Text = _taskStatusText;
        }

        if (Dispatcher.UIThread.CheckAccess()) Apply();
        else Dispatcher.UIThread.Post(Apply);
    }

    /// <summary>失败：卡片切到失败状态，并把原因交给等待方（启动流程据此中止并提示）。</summary>
    private void Fail(Exception exception)
    {
        Console.WriteLine($@"Xbox 会话申请失败：{exception}");
        ShowFailure(string.Format(I18nManager.Instance["Task.XboxSession.Failed"], exception.Message));
        _tcs?.TrySetResult(new XboxSessionResult(null, exception.Message));
    }

    /// <summary>
    ///     切到失败状态：标题换成"申请失败"，停掉进度条并把原因写到卡片上。
    ///     这里不再弹对话框——启动流程拿到原因后会统一弹"启动失败"，避免同一个原因提示两遍。
    /// </summary>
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

        CardTitle.Text = I18nManager.Instance["Task.XboxSession.Failed.Title"];
        ProgressBar.IsIndeterminate = false;
        ProgressBar.IsVisible = false;
        ProgressText.Text = message;
        if (!ProgressText.Classes.Contains("critical"))
            ProgressText.Classes.Add("critical");

        CancelBtn.IsEnabled = false;

        ProgressUpdated?.Invoke(this);
    }

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e)
    {
        TryCancel();
    }

    public bool TryCancel()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => TryCancelCore());
            return true;
        }

        return TryCancelCore();
    }

    private bool TryCancelCore()
    {
        if (_cts == null || _cts.IsCancellationRequested) return false;
        _cts.Cancel();
        _externalCancellation.Dispose();
        _tcs?.TrySetResult(XboxSessionResult.Cancelled);
        _removeCallBack.Invoke();
        return true;
    }
}
