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
using System.Text.Json;
using System.Text.RegularExpressions;
using Windows.Management.Deployment;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Core.Models.Pack.Game.Mods;
using BedrockBoot.Localization;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Helper;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Windows.Models.Helper;
using BedrockBoot.Windows.Models.Helper.Gdk;
using BedrockBoot.Windows.Models.Helper.Uwp;
using BedrockLauncher.Core;
using BedrockLauncher.Core.CoreOption;
using Round.SDK.Plugin.BedrockBoot.Register;
using XUserLauncher.Core;

namespace BedrockBoot.Windows.Models.Game;

public sealed class MultiAccountLaunchException(string message, Exception innerException)
    : Exception(message, innerException);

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
    private static string DescribeXboxError(Exception error)
    {
        // 只提取状态码，避免把账户信息或服务端响应原文带入弹窗。
        for (Exception? current = error; current != null; current = current.InnerException)
        {
            var http = Regex.Match(current.Message, @"\bHTTP\s+([1-5][0-9]{2})\b", RegexOptions.IgnoreCase);
            var xbox = Regex.Match(current.Message, @"\bXErr(?:Code)?\s*[:=]\s*(0x[0-9a-f]{1,8}|[0-9]{1,10})\b", RegexOptions.IgnoreCase);
            if (http.Success || xbox.Success)
                return string.Join(" · ", new[] { http.Value, xbox.Value }.Where(value => value.Length > 0));

            if (current is HttpRequestException { StatusCode: { } status })
                return $"HTTP {(int)status} {status}";
        }

        var cause = error.GetBaseException();
        return $"{cause.GetType().Name} (0x{cause.HResult:X8})";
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

            if (VersionInfo.Info.BuildType == MinecraftBuildTypeVersion.UWP ||
                !GlobalModel.Config.Data.IsUseMultipleUsers)
            {
                MinecraftProcess = await CoreGlobal.BedrockCore.LaunchGameAsync(new LaunchOptions
                {
                    GameFolder = VersionInfo.VersionPath,
                    GameType = VersionInfo.Info.VersionType,
                    MinecraftBuildType = VersionInfo.Info.BuildType,
                    RunAsAdministrator = VersionInfo.Config.SysWindowsConfig.IsUseAdminRun &&
                                         !GlobalModel.Config.Data.IsUseMultipleUsers,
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
            else
            {
                var account = PlatformCore.GetMsAccountConfig!.Invoke();
                var accountInfo = account == null ? null : await PlatformCore.OnRefreshAccount!.Invoke(account);
                if (accountInfo == null)
                {
                    // 取消选择或刷新失败时，账户界面已负责提示。
                    LaunchingCount--;
                    LaunchCompleted?.Invoke();
                    return;
                }

                var launchCore = new XUserLauncher.Core.XUserLauncher(Path.Combine(VersionInfo.VersionPath, "config",
                    "BedrockBoot2", "config.json"));
                launchCore.LoadDll();
                UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.LoggingIn"));
                XboxPreauth auth;
                try
                {
                    auth = await launchCore.AuthenticateAsync(JsonSerializer.Serialize(accountInfo.AuthResult));
                }
                catch (Exception ex)
                {
                    throw new MultiAccountLaunchException(Localizer.Get("Core.Launch.Error.XboxAuth") +
                        Environment.NewLine + DescribeXboxError(ex), ex);
                }

                using (auth)
                {
                    var process = await launchCore.LaunchAndInjectAsync(
                        Path.Combine(VersionInfo.VersionPath, VersionInfo.BodyFile),
                        null,
                        VersionInfo.VersionPath,
                        auth,
                        TimeSpan.FromSeconds(60));
                    MinecraftProcess = Process.GetProcessById((int)process.ProcessId);
                }

                UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.Launched"));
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
        catch (Exception ex) when (MinecraftProcess == null &&
                                   VersionInfo.Info.BuildType != MinecraftBuildTypeVersion.UWP &&
                                   GlobalModel.Config.Data.IsUseMultipleUsers)
        {
            LaunchingCount--;
            if (ex is MultiAccountLaunchException or OperationCanceledException) throw;
            throw new MultiAccountLaunchException(Localizer.Get("Core.Launch.Error.MultiAccount", $"0x{ex.HResult:X8}"), ex);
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
        catch (Exception ex)
        {
            Console.WriteLine($@"启动游戏时发生错误 (0x{ex.HResult:X8}): {ex}");

            // 确保计时器停止
            if (_gameplayStopwatch.IsRunning)
                _gameplayStopwatch.Stop();

            LaunchCompleted?.Invoke();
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