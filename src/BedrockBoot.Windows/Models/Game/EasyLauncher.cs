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

using System.Diagnostics;
using System.Security.Cryptography;
using Windows.Management.Deployment;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Core.Models.Pack.Game.Mods;
using BedrockBoot.Localization;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Account.Microsoft;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Helper;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Windows.Models.Helper;
using BedrockBoot.Windows.Models.Helper.Gdk;
using BedrockBoot.Windows.Models.Helper.Uwp;
using BedrockBoot.Windows.Models.Xbox;
using BedrockLauncher.Core;
using BedrockLauncher.Core.CoreOption;
using Round.SDK.Plugin.BedrockBoot.Register;

namespace BedrockBoot.Windows.Models.Game;

public class EasyLauncher : ILauncher
{
    private ModsCore? _core;
    private Stopwatch? _gameplayStopwatch; // 计时器
    private DateTime _gameStartTime; // 游戏开始时间
    private string? _playerDataFilePath; // 玩家数据文件路径
    private ProcessMouseLocker? _mouseLocker;
    private FrameMonitor? _frameMonitor;
    private Task? _frameMonitorTask;
    IntPtr _frameHwnd = IntPtr.Zero;

    public EasyLauncher(VersionConfig versionConfig) : base(versionConfig)
    {
        VersionInfo = versionConfig;
        _gameplayStopwatch = new Stopwatch();
        _playerDataFilePath = Path.Combine(versionConfig.VersionPath, "playerdata.json"); // 玩家数据文件路径
    }

    /// <summary>
    /// 强制走 XUser 会话启动（-xuser-host 调试入口用），不看设置里的多账户开关。
    /// 只对 GDK 实例有效，其它构建类型照常启动。所选账户就是本机 Xbox 玩家时同样照常启动：
    /// 桥在会话与本机账户相同时不会接管。
    /// </summary>
    public bool ForceXboxSession { get; set; }
    
    private void UpdatePlayerPlayTime(TimeSpan playTime)
    {
        var playerData = VersionInfo.PlayerData;
        playerData.TotalPlayTime += (long)playTime.TotalSeconds;
        playerData.LastPlayTime = DateTime.Now;
        if (playerData.FirstPlayTime == null)
            playerData.FirstPlayTime = _gameStartTime;

        playerData.TotalSessions++;
        VersionInfo.PlayerData = playerData;
        GameInfoHelper.SaveVersionConfig(VersionInfo);
    }
    private async Task Launch()
    {
        LaunchingCount++;
        if (CoreGlobal.BedrockCore == null)
        {
            CoreGlobal.BedrockCore = new BedrockCore
            {
                Options = new CoreOptions
                {
                    IsAutoCompleteVC = true,
                    IsAutoOpenDevelopment = false,
                    IsCheckMD5 = true
                }
            };
            await CoreGlobal.BedrockCore.InitAsync();
        }

        VersionInfo.Config.FolderPolicyStr =
            IsolationPolicyHelper.ParsePolicyConfig(VersionInfo.Config.IsolationFolderPolicy);

        if (VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.UWP) // 为了兼容 UWP 不能被 hook 的傻逼设定，详见 #74
        {
            VersionInfo.Config.IsVersionIsolated = false;
            GameInfoHelper.SaveVersionConfig(VersionInfo);
        }

        GameInfoHelper.SaveVersionConfig(VersionInfo);

        Console.WriteLine(@"已同步策略状态");

        Console.WriteLine(@"开始检测 GameService 安装状态");

        var gameServiceInstallStatue = IsGamingServicesInstalled();
        Console.WriteLine($@"GameService 安装状态：{gameServiceInstallStatue}");

        if (!gameServiceInstallStatue)
        {
            LaunchCompleted?.Invoke();
            GameServiceNotice.UnInstallGameService();
            return;
        }

        if (VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.UWP)
        {
            Console.WriteLine(@"当前实例为 UWP 构建类型，需要检测开发者模式。");
            var devModeCheck = DeveloperModeHelper.IsDeveloperModeViaPowerShell();

            Console.WriteLine(@"开发者模式检测状态: " + devModeCheck.Status);
            if (devModeCheck.Status == DeveloperModeHelper.DeveloperModeCheckStatus.Disabled)
            {
                var noticeResult = await DeveloperModeHelper.ShowNotice();
                if (noticeResult != DeveloperModeHelper.DeveloperModeNoticeResult.Ignore)
                {
                    LaunchCompleted?.Invoke();
                    return;
                }
            }
            else if (devModeCheck.Status == DeveloperModeHelper.DeveloperModeCheckStatus.Failed)
            {
                LaunchCompleted?.Invoke();
                await DeveloperModeHelper.ShowNotice(checkFailed: true);
                return;
            }
        }

        _core = new ModsCore(VersionInfo);

        var args = "";

        if (VersionInfo.Config.IsEditModel) args += "minecraft://creator/?Editor=true ";
        args += VersionInfo.Config.OtherCommand;

        _core.PreLoad(); // 启动 PreLoad

        if (!VersionInfo.VersionStatus.GameInputInstalled &&
            VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.GDK)
        {
            Console.WriteLine(@"正在运行 GameInput 安装，请等待安装完成...");

            var startInfo = new ProcessStartInfo
            {
                FileName = "msiexec.exe",
                // 使用 /qb 显示基本进度界面，/qn 是完全静默
                Arguments = $"/i \"{Path.Combine(VersionInfo.VersionPath, "Installers", "GameInputRedist.msi")}\" /qb",
                UseShellExecute = true,
                Verb = "runas"
            };

            using (var process = Process.Start(startInfo))
            {
                process?.WaitForExit();
                if (process?.ExitCode == 0)
                {
                    Console.WriteLine(@"GameInput 安装完毕");
                }
                else
                {
                    Console.WriteLine($@"GameInput 安装失败，错误码: {process?.ExitCode}");
                }
            }

            VersionInfo.VersionStatus.GameInputInstalled = true;
            GameInfoHelper.SaveVersionConfig(VersionInfo);
        }

        RegisterService.API.LaunchingEvent.ForEach(action =>
        {
            try
            {
                if (VersionInfo.VersionPath != null) action.Invoke(VersionInfo.VersionPath);
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"执行启动前方法失败：{ex}");
            }
        });

        // 执行用户自定义的启动前命令
        var launchCommandConfig = BedrockBoot.Core.Global.GlobalModel.Config.Data.LaunchCommandConfig;
        if (launchCommandConfig.IsEnable && !string.IsNullOrWhiteSpace(launchCommandConfig.PreLaunchCommand))
        {
            UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.PreLaunchCommand"));

            var exitCode = await LaunchCommandHelper.RunHookAsync(
                launchCommandConfig.PreLaunchCommand,
                VersionInfo,
                launchCommandConfig.IsWaitForPreLaunch,
                launchCommandConfig.PreLaunchTimeout,
                "启动前命令");

            // 命令返回非零退出码且用户要求中止时，取消本次启动
            if (launchCommandConfig.IsAbortOnPreLaunchFailure && exitCode is not null and not 0)
            {
                Console.WriteLine($@"启动前命令返回非零退出码 {exitCode}，已中止启动");
                LaunchingCount--;
                LaunchCompleted?.Invoke();
                return;
            }
        }

        try
        {
            // 重置计时器
            _gameplayStopwatch.Reset();
            _gameStartTime = DateTime.Now;

            if (VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.UWP)
            {
                // 开始监视 ApplicationFrameHost 窗口信息
                _frameMonitor = new FrameMonitor();
                _frameMonitor.GameName = VersionInfo.Info.VersionName;

                _frameMonitorTask = Task.Run(async () =>
                {
                    _frameHwnd = await _frameMonitor.StartFrameMonitorAsync();
                });
            }

            // XUser 会话只对 GDK 实例有意义（xgameruntime.dll 是 GDK 的）；其它构建类型一律照常启动
            if (VersionInfo.Info.BuildType != MinecraftBuildTypeVersion.GDK)
            {
                if (ForceXboxSession)
                    throw new XboxSessionLaunchException("-xuser-host 只支持 GDK 实例。");

                MinecraftProcess = await LaunchStandardAsync(args, allowAdministrator: true);
            }
            else if (!GlobalModel.Config.Data.IsUseMultipleUsers && !ForceXboxSession)
            {
                MinecraftProcess = await LaunchStandardAsync(args, allowAdministrator: true);
            }
            else
            {
                var account = PlatformCore.GetMsAccountConfig.Invoke();

                if (account == null)
                {
                    // 强制会话时没有"用户取消了选择框"这回事：查不到账户就是真的没有，得让人看见原因
                    if (ForceXboxSession)
                        throw new XboxSessionLaunchException("启动器里没有可用的 Microsoft 账户。");

                    LaunchCompleted?.Invoke();
                    return;
                }

                if (XboxSessionAuth.IsLocalAccount(account.Xuid))
                {
                    // 所选账户就是本机 Xbox 玩家：不用切换。官方链路自带设备/标题令牌，
                    // 走会话接管反而会在游戏里显示离线。
                    Console.WriteLine($@"所选账户与本机 Xbox 账户相同，无需切换会话");
                    MinecraftProcess = await LaunchStandardAsync(args, allowAdministrator: false);
                }
                else
                {
                    MinecraftProcess = await LaunchWithXboxSessionAsync(args, account);
                }
            }

            if (MinecraftProcess != null)
            {
                Console.WriteLine($@"检测到游戏启动成功 PID：{MinecraftProcess.Id}");

                // GDK 实例监视 PreLoad.NET 的崩溃报告（游戏进程内自行捕获，需实例开启 isNativeException）
                if (VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.GDK)
                {
                    GameCrashReportWatcher.BeginCapture(MinecraftProcess,
                        Path.Combine(VersionInfo.VersionPath, "config", "BedrockBoot2", "bb.crash"),
                        VersionInfo.Info.VersionName);
                }

                LaunchingCount--;
                if (LaunchingCount == 0) LaunchedBehavior?.Invoke();

                // 开始计时
                _gameplayStopwatch.Start();
                Console.WriteLine($@"游戏计时开始：{_gameStartTime:yyyy-MM-dd HH:mm:ss}");

                Launched?.Invoke(MinecraftProcess);
                OnGameLaunched?.Invoke(VersionInfo);
                UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.WaitingWindow"));
                SetProgressIndeterminate?.Invoke(true);

                if (BedrockBoot.Core.Global.GlobalModel.Config.Data.IsMouseLock)
                {
                    // 正常情况下 GDK 窗口是不需要锁的呜
                    if (VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.UWP ||
                        BedrockBoot.Core.Global.GlobalModel.Config.Data.IsMouseLockForGdk)
                    {
                        // 等待 FrameMonitor 完成，等待 10 秒
                        if (_frameMonitorTask != null)
                        {
                            var timeoutTask = Task.Delay(TimeSpan.FromSeconds(10));

                            var completedTask = await Task.WhenAny(_frameMonitorTask, timeoutTask);

                            if (completedTask == _frameMonitorTask)
                            {
                                Console.WriteLine($@"FrameMonitor 完成，HWND：{_frameHwnd}");
                            }
                            else
                            {
                                Console.WriteLine(@"FrameMonitor 等待超过 10 秒，给个 IntPtr.Zero 进去闯荡闯荡");
                                _frameHwnd = IntPtr.Zero;
                            }
                        }

                        _mouseLocker = new ProcessMouseLocker(MinecraftProcess.Id, _frameHwnd);

                        _mouseLocker.Start();
                    }
                }

                // if (VersionInfo.Config.IsModes) _core.LoadAll(MinecraftProcess.Id);

                MinecraftProcess.EnableRaisingEvents = true;

                await WaitForProcessExitAsync(MinecraftProcess);
            }
            else
            {
                LaunchCompleted?.Invoke();
            }
        }
        catch (Exception ex) when (VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.UWP &&
                                   MinecraftProcess == null &&
                                   ex is not OperationCanceledException)
        {
            LaunchingCount--;
            var failure = new UwpLaunchException(ex);
            Console.WriteLine($"UWP 启动失败: {failure.Message}");
            Console.WriteLine(ex);
            throw failure;
        }
        catch (XboxSessionLaunchException)
        {
            LaunchingCount--;

            // 确保计时器停止
            if (_gameplayStopwatch.IsRunning)
                _gameplayStopwatch.Stop();

            // 原样交给任务项 / 快捷启动窗口去提示用户
            throw;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"启动游戏时发生错误 (0x{ex.HResult:X8}): {ex}");

            // 确保计时器停止
            if (_gameplayStopwatch.IsRunning)
                _gameplayStopwatch.Stop();

            LaunchCompleted?.Invoke();
        }
    }
    /// <summary>照常启动（不切换账户）。多账户模式下所选账户与本机相同时也走这里。</summary>
    private async Task<Process?> LaunchStandardAsync(string args, bool allowAdministrator)
    {
        return await CoreGlobal.BedrockCore.LaunchGameAsync(new LaunchOptions
        {
            GameFolder = VersionInfo.VersionPath,
            GameType = VersionInfo.Info.VersionType,
            MinecraftBuildType = VersionInfo.Info.BuildType,
            RunAsAdministrator = VersionInfo.Config.SysWindowsConfig.IsUseAdminRun && allowAdministrator,
            RegisterProgress = new Progress<DeploymentProgress>(progress =>
            {
                Console.WriteLine($@"registerProcess_percent: {progress.percentage} - {progress.state}");

                // 使用回调更新进度，而不是直接操作 UI
                UpdateProgress?.Invoke(Localizer.Get("Core.Launch.Step.Format", progress.state), progress.percentage);
            }),
            Progress = new Progress<LaunchState>(state =>
            {
                Console.WriteLine(state);
                UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.Format", state));

                // 当游戏启动状态变化时，更新进度文本
                if (state == LaunchState.Launched)
                {
                    UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.Launched"));
                }
            }),
            LaunchArgs = string.IsNullOrEmpty(args) ? null : args
        });
    }

    /// <summary>
    /// 多账户启动（GDK）：为所选账户申请 Xbox 令牌，挂起创建游戏，把会话经一次性管道交给
    /// 游戏内的 XUser 桥（内置于 PreLoad.NET.dll）。桥在会话与本机账户相同时会自己跳过接管。
    /// 账户刷新和令牌申请都走任务项，在任务列表里可见、可取消。
    /// 失败一律抛 <see cref="XboxSessionLaunchException"/>：启动中止，不回退到本机账户。
    /// </summary>
    private async Task<Process> LaunchWithXboxSessionAsync(string args, MsUserConfig account)
    {
        byte[]? payload = null;
        try
        {
            // 先确认实例归启动器管：这类失败没必要等一轮令牌申请之后才暴露
            var sessionLauncher = new XboxSessionLauncher(Path.Combine(VersionInfo.VersionPath, "config",
                "BedrockBoot2", "config.json"));

            var accountInfo = await PlatformCore.OnRefreshAccount?.Invoke(account)!;
            if (accountInfo?.AuthResult?.AccessToken is not { Length: > 0 } accessToken)
                throw new InvalidOperationException("未能取得所选 Microsoft 账户的访问令牌。");

            if (PlatformCore.CreateXboxSession is not { } createSession)
                throw new InvalidOperationException("平台没有接入 Xbox 会话申请。");

            // 令牌申请不在后台静默进行：交给任务项去跑。任务列表不可见时（快捷启动窗口）
            // 把它的进度透传给启动器自己的进度回调。
            XboxSessionResult session = await createSession(accessToken, CancellationToken.None, (percent, text) =>
            {
                UpdateProgress?.Invoke(text, percent);
                UpdateProgressText?.Invoke(text);
            });

            payload = session.Payload;
            if (payload is not { Length: > 0 })
                throw new XboxSessionLaunchException(
                    session.IsCancelled ? "Xbox 会话申请已取消。" : session.Error ?? "Xbox 会话申请没有完成。")
                {
                    IsCancelled = session.IsCancelled,
                };

            // 会话载荷是启动器和游戏之间唯一的一次性交换，里面没有 MSA 令牌
            using SuspendedProcess process = await sessionLauncher.LaunchAndInjectAsync(
                Path.Combine(VersionInfo.VersionPath, VersionInfo.BodyFile),
                string.IsNullOrEmpty(args) ? null : args,
                VersionInfo.VersionPath,
                payload,
                TimeSpan.FromSeconds(60));

            UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.Launched"));
            return Process.GetProcessById((int)process.ProcessId);
        }
        catch (XboxSessionLaunchException)
        {
            // 本方法自己给出的结论（含"用户取消"）原样往上带，不再包一层
            throw;
        }
        catch (Exception exception)
        {
            Console.WriteLine($@"Xbox 会话启动失败：{exception}");
            throw new XboxSessionLaunchException(exception.Message, exception);
        }
        finally
        {
            // 载荷里是设备私钥和各依赖方的令牌：不管用没用到都清零
            if (payload is not null) CryptographicOperations.ZeroMemory(payload);
        }
    }

    private async Task WaitForProcessExitAsync(Process process)
    {
        try
        {
            await Task.Run(() => process.WaitForExit());

            // 停止计时并记录数据
            if (_gameplayStopwatch.IsRunning)
            {
                _gameplayStopwatch.Stop();
                TimeSpan playTime = _gameplayStopwatch.Elapsed;

                // 更新玩家数据
                UpdatePlayerPlayTime(playTime);

                // 记录本次会话到独立文件
                SessionStoreHelper.AddSession(VersionInfo.VersionPath, _gameStartTime, (long)playTime.TotalSeconds);
            }

            Console.WriteLine(@"游戏进程已退出（异步等待）");
            if (BedrockBoot.Core.Global.GlobalModel.Config.Data.IsMouseLock)
            {
                if (VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.UWP ||
                    BedrockBoot.Core.Global.GlobalModel.Config.Data.IsMouseLockForGdk)
                {
                    _mouseLocker?.Stop();
                    _mouseLocker = null;
                }
            }

            await RunPostExitCommandAsync();
            OnGameExited?.Invoke(VersionInfo);
            LaunchCompleted?.Invoke();
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"等待进程退出时发生错误: {ex.Message}");

            // 确保计时器停止
            if (_gameplayStopwatch.IsRunning)
                _gameplayStopwatch.Stop();

            LaunchCompleted?.Invoke();
        }
    }
    /// <summary>执行用户自定义的启动后（游戏退出后）命令</summary>
    private async Task RunPostExitCommandAsync()
    {
        var config = BedrockBoot.Core.Global.GlobalModel.Config.Data.LaunchCommandConfig;
        if (!config.IsEnable || string.IsNullOrWhiteSpace(config.PostExitCommand)) return;

        await LaunchCommandHelper.RunHookAsync(
            config.PostExitCommand,
            VersionInfo,
            true,
            config.PreLaunchTimeout,
            "启动后命令");
    }
    public static bool IsGamingServicesInstalled()
    {
        try
        {
            using (var process = new Process())
            {
                process.StartInfo.FileName = "powershell.exe";

                process.StartInfo.Arguments = "-NoProfile -Command \"Get-AppxPackage Microsoft.GamingServices\"";
                process.StartInfo.RedirectStandardOutput = true;
                process.StartInfo.UseShellExecute = false;
                process.StartInfo.CreateNoWindow = true;

                process.Start();
                string output = process.StandardOutput.ReadToEnd();
                process.WaitForExit();

                return output.Contains("Microsoft.GamingServices");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"检测失败: {ex.StackTrace}");
            return false;
        }
    }

    public override async Task LaunchGame()
    {
        await Launch();
    }
}