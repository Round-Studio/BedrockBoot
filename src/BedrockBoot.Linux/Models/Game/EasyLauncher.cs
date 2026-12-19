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
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Core.Models.Pack.Game.Mods;
using BedrockBoot.Linux.Models.Helper;
using BedrockBoot.Linux.Models.Pack.GDK;
using BedrockBoot.Linux.Models.Pack.Wine;
using BedrockBoot.Linux.Models.Pack.Xbox;
using BedrockBoot.Localization;
using BedrockBoot.Models.Global;
using BedrockBoot.Proton;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Helper;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockLauncher.Core;
using Round.SDK.Entity;
using Round.SDK.Plugin.BedrockBoot.Register;

namespace BedrockBoot.Linux.Models.Game;

public class EasyLauncher : ILauncher
{
    private ModsCore _core;
    private readonly Stopwatch _gameplayStopwatch = new();
    private DateTime _gameStartTime;
    private readonly string _playerDataFilePath;
    private readonly ProtonInfo? _linuxLaunchInfo;

    public static void MakeAllFilesExecutableByChmod(string directoryPath)
    {
        string arguments = $"-R 755 \"{directoryPath}\"";

        var processInfo = new ProcessStartInfo("chmod", arguments)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(processInfo);
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            string error = process.StandardError.ReadToEnd();
            throw new Exception($"chmod 命令执行失败: {error}");
        }
    }

    public EasyLauncher(VersionConfig versionConfig) : base(versionConfig ?? throw new ArgumentNullException(nameof(versionConfig)))
    {
        _playerDataFilePath = Path.Combine(versionConfig.VersionPath, "playerdata.json");

        _linuxLaunchInfo = new ProtonInfo
        {
            PrefixPath = PathsList.PreFixPath,
            ProtonPath = ProtonCore.Config.Data.SelectProtonPath
        };

        // 隔离配置处理
        var confPath = Path.Combine(VersionInfo.VersionPath, "config", "BedrockBoot2", "config.json");
        var conf = new ConfigEntity<VersionConfig>(confPath);
        conf.Data.Config.IsVersionIsolated = false;
        conf.Save();
    }

    #region Properties & Events

    public static bool IsUseNeoLaunch { get; set; } = false;

    #endregion

    #region Public Methods

    public override async Task LaunchGame()
    {
        Stage = LaunchStage.Dependencies;
        MakeAllFilesExecutableByChmod(PathsList.NeoProtonPath);

        // 校验 Linux Proton 环境
        if (string.IsNullOrEmpty(_linuxLaunchInfo?.ProtonPath) ||
            ProtonCore.GetInstalledVersions()?.Count <= 0 ||
            (ProtonNeoCore.IsInstalledKits() && IsUseNeoLaunch))
        {
            if (!IsUseNeoLaunch)
            {
                NoRunTool?.Invoke();
                LaunchCompleted?.Invoke();
                return;
            }
        }

        LaunchingCount++;
        bool launchingCountDecremented = false;

        try
        {
            // NeoLaunch 专属前置准备
            if (IsUseNeoLaunch)
            {
                if (!await PrepareNeoLaunchEnvironment())
                {
                    LaunchCompleted?.Invoke();
                    return;
                }
            }

            Stage = LaunchStage.Prepare;
            // 初始化 BedrockCore 全局实例
            CoreGlobal.BedrockCore ??= new BedrockCore();

            // 更新策略配置
            VersionInfo.Config.FolderPolicyStr =
                IsolationPolicyHelper.ParsePolicyConfig(VersionInfo.Config.IsolationFolderPolicy);
            GameInfoHelper.SaveVersionConfig(VersionInfo);
            Console.WriteLine(@"已同步策略状态");

            Stage = LaunchStage.PreLoad;
            _core = new ModsCore(VersionInfo);
            _core.PreLoad();

            // 检查并安装 GameInput 依赖
            Stage = LaunchStage.GameInput;
            EnsureGameInputInstalled();
            Stage = LaunchStage.PreLoad;

            // 触发 SDK 注册的 LaunchingEvent 回调
            TriggerPluginLaunchingEvents();

            if (IsUseNeoLaunch)
            {
                var gameFix = Path.Combine(PathsList.NeoProtonPath, "gameFix");
                var gamePatch = Path.Combine(PathsList.GamePatch, "gdk", "mcpatcher_core.dll");

                try
                {
                    Console.WriteLine("开始复制 Patch 文件");
                    File.Copy(gamePatch, Path.Combine(VersionInfo.VersionPath, "preload", "mcpatcher_core.dll"));
                    Console.WriteLine("Patch 文件处理完毕");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"Patch 文件处理失败: {ex}");
                }

                try
                {
                    Console.WriteLine("开始复制 OpenSSL 文件");
                    CopyDirectory(gameFix, VersionInfo.VersionPath, true);
                    Console.WriteLine("OpenSSL 文件处理完毕");
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"OpenSSL 文件处理失败: {ex}");
                }
            }

            // 执行用户自定义启动前 Hook 命令
            Stage = LaunchStage.Command;
            await ExecutePreLaunchCommandAsync();

            Stage = LaunchStage.Process;
            // 启动游戏主进程
            try
            {
                _gameplayStopwatch.Reset();
                _gameStartTime = DateTime.Now;

                var gameExecutablePath = Path.Combine(VersionInfo.VersionPath, VersionInfo.BodyFile);
                MinecraftProcess = LaunchWithProton(gameExecutablePath, allowWrapper: true);

                if (MinecraftProcess != null)
                {
                    Console.WriteLine($@"检测到游戏启动成功 PID：{MinecraftProcess.Id}");

                    LaunchingCount--;
                    launchingCountDecremented = true;
                    Stage = LaunchStage.Monitor;

                    if (LaunchingCount == 0)
                        LaunchedBehavior?.Invoke();

                    _gameplayStopwatch.Start();
                    Console.WriteLine($@"游戏计时开始：{_gameStartTime:yyyy-MM-dd HH:mm:ss}");

                    Launched?.Invoke(MinecraftProcess);
                    OnGameLaunched?.Invoke(VersionInfo);
                    UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.WaitingWindow"));
                    SetProgressIndeterminate?.Invoke(true);

                    // 鼠标锁定处理
                    if (BedrockBoot.Core.Global.GlobalModel.Config.Data.IsMouseLock)
                    {
                        var mouse = new ProcessMouseLocker(MinecraftProcess.Id);
                        mouse.Start();
                    }

                    // Mod 载入
                    /*if (VersionInfo.Config.IsModes)
                    {
                        _core.LoadAll(MinecraftProcess.Id);
                    }*/

                    MinecraftProcess.EnableRaisingEvents = true;

                    // 异步监听进程退出
                    await WaitForProcessExitAsync(MinecraftProcess);
                }
                else
                {
                    throw new LaunchFailure("NO_PROCESS", "Launch.Failure.NoProcess");
                }
            }
            catch
            {
                StopAndResetTimer();
                throw;
            }
        }
        finally
        {
            if (!launchingCountDecremented)
            {
                LaunchingCount--;
            }
        }
    }

    #endregion

    #region Proton / Wine Launch Logic

    private Process? LaunchWithProton(string filePath, bool allowWrapper = false)
    {
        if (_linuxLaunchInfo == null) return null;

        return IsUseNeoLaunch
            ? LaunchWithNeoProton(filePath, allowWrapper)
            : LaunchWithStandardProton(filePath, allowWrapper);
    }

    private Process? LaunchWithStandardProton(string filePath, bool allowWrapper)
    {
        if (!Directory.Exists(_linuxLaunchInfo!.PrefixPath))
            Directory.CreateDirectory(_linuxLaunchInfo.PrefixPath);

        string dosDevicesPath = Path.Combine(_linuxLaunchInfo.PrefixPath, "pfx", "dosdevices");
        if (!Directory.Exists(dosDevicesPath))
        {
            Directory.CreateDirectory(dosDevicesPath);
            Console.WriteLine($"已创建 dosdevices 目录: {dosDevicesPath}");
        }

        string protonScript = Path.Combine(_linuxLaunchInfo.ProtonPath, "proton");

        var startInfo = new ProcessStartInfo
        {
            FileName = protonScript,
            Arguments = $"run \"{filePath}\"",
            WorkingDirectory = _linuxLaunchInfo.ProtonPath,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        // 注入 Proton 环境变量
        startInfo.EnvironmentVariables["STEAM_COMPAT_DATA_PATH"] = _linuxLaunchInfo.PrefixPath;
        startInfo.EnvironmentVariables["STEAM_COMPAT_CLIENT_INSTALL_PATH"] =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local/share/Steam");

        string libPath =
            $"{Path.Combine(_linuxLaunchInfo.ProtonPath, "files/lib64")}:{Path.Combine(_linuxLaunchInfo.ProtonPath, "files/lib")}";
        string currentLdPath = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? "";

        startInfo.EnvironmentVariables["LD_LIBRARY_PATH"] = $"{libPath}:{currentLdPath}";
        startInfo.EnvironmentVariables["WINEDLLOVERRIDES"] = "dxgi,d3d11,d3d10core,d3d9=b";

        // 应用用户包装器命令（如 gamemoderun）
        if (allowWrapper)
        {
            var launchCommandConfig = BedrockBoot.Core.Global.GlobalModel.Config.Data.LaunchCommandConfig;
            if (launchCommandConfig.IsEnable && !string.IsNullOrWhiteSpace(launchCommandConfig.WrapperCommand))
            {
                LaunchCommandHelper.TryApplyWrapper(startInfo, launchCommandConfig.WrapperCommand, VersionInfo);
            }
        }

        try
        {
            var process = new Process { StartInfo = startInfo };

            process.OutputDataReceived += (_, e) =>
            {
                if (e.Data != null) Console.WriteLine(e.Data);
            };
            process.ErrorDataReceived += (_, e) =>
            {
                if (e.Data != null) Console.WriteLine(e.Data);
            };

            process.Start();
            process.BeginOutputReadLine();
            process.BeginErrorReadLine();

            return process;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"FATAL: Launching Game failed: {ex}");
            throw;
        }
    }

    private Process? LaunchWithNeoProton(string filePath, bool allowWrapper)
    {
        var umu = Path.Combine(PathsList.NeoProtonPath, "umu", "umu-run");
        if (!File.Exists(umu))
        {
            throw new FileNotFoundException(null, umu);
        }

        if (!File.GetUnixFileMode(umu).HasFlag(UnixFileMode.UserExecute))
        {
            Console.WriteLine($"umu-run at {umu} is not executable, setting execute permission");
            File.SetUnixFileMode(umu,
                File.GetUnixFileMode(umu) | UnixFileMode.UserExecute | UnixFileMode.GroupExecute |
                UnixFileMode.OtherExecute);
        }

        var steamCompat = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".steam",
            "steam");
        Directory.CreateDirectory(steamCompat);

        var prioPath = Path.Combine(PathsList.NeoProtonPath, "etc", "gnutls-no-tls13.cfg");
        string dllOverrides = "dxgi,d3d11,d3d10core,d3d9,advapi32=b";

        var env = new Dictionary<string, string>
        {
            ["PROTONPATH"] = ProtonNeoCore.ProtonRootPath,
            ["PROTON_VERB"] = "run",
            ["WINEPREFIX"] = PathsList.PreFixPath,
            ["STEAM_COMPAT_CLIENT_INSTALL_PATH"] = steamCompat,
            ["UMU_FOLDERS_PATH"] = PathsList.NeoProtonPath,
            ["UMU_RUNTIME_UPDATE"] = "0",
            ["GAMEID"] = "umu-default",
            ["WINEGDK_PREAUTH_DEVICE"] = "Z:" + PathsList.DeviceJsonPath.Replace("/", "\\"),
            ["GNUTLS_SYSTEM_PRIORITY_FILE"] = prioPath,
            ["WINEDEBUG"] = "-all",
            ["WINEDLLOVERRIDES"] = dllOverrides
        };

        Console.WriteLine("Launching Minecraft...");
        var psi = new ProcessStartInfo(umu, filePath)
        {
            UseShellExecute = false
        };

        foreach (var (k, v) in env)
        {
            psi.EnvironmentVariables[k] = v;
        }

        string libPath =
            $"{Path.Combine(ProtonNeoCore.ProtonRootPath, "files/lib64")}:{Path.Combine(ProtonNeoCore.ProtonRootPath, "files/lib")}";
        string currentLdPath = Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? "";

        psi.EnvironmentVariables["LD_LIBRARY_PATH"] = $"{libPath}:{currentLdPath}";
        psi.EnvironmentVariables["WINEDLLOVERRIDES"] = "dxgi,d3d11,d3d10core,d3d9=b";

        if (allowWrapper)
        {
            var launchCommandConfig = BedrockBoot.Core.Global.GlobalModel.Config.Data.LaunchCommandConfig;
            if (launchCommandConfig.IsEnable && !string.IsNullOrWhiteSpace(launchCommandConfig.WrapperCommand))
            {
                LaunchCommandHelper.TryApplyWrapper(psi, launchCommandConfig.WrapperCommand, VersionInfo);
            }
        }

        var proc = Process.Start(psi);
        if (proc == null)
        {
            Console.WriteLine("Failed to start process");
            return null;
        }

        Console.WriteLine("Minecraft is running");
        return proc;
    }

    #endregion

    #region Helper & Auxiliary Methods

    private async Task<bool> PrepareNeoLaunchEnvironment()
    {
        Stage = LaunchStage.Account;
        var accountOld = PlatformCore.GetMsAccountConfig?.Invoke();
        if (accountOld == null)
        {
            return false;
        }

        var account = await PlatformCore.OnRefreshAccount!.Invoke(accountOld);
        if (account == null) return false;

        Stage = LaunchStage.Xbox;

        UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.LoggingIn"));
        var xbl = new XblAuth();
        if (!xbl.RunPreauth(account.AuthResult.AccessToken))
            throw new LaunchFailure("XBOX_PREAUTH", "Core.Launch.Error.XboxAuth");

        Stage = LaunchStage.Dependencies;

        UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.PreparingProton"));

        try
        {
            if (!WinePrefix.Boot())
                Console.WriteLine("Could not initialise Wine prefix");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"WinePrefix.Boot failed: {ex.Message}");
        }

        try
        {
            WinePrefix.ApplyWinegdkPrereqs();
        }
        catch (Exception ex)
        {
            Console.WriteLine($"ApplyWinegdkPrereqs failed: {ex.Message}");
        }

        InstallCryptbase();
        // InstallD3d8();

        try
        {
            WinePrefix.SetRefreshToken(account.AuthResult.RefreshToken);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"SetRefreshToken failed: {ex.Message}");
        }

        ProtonPatcher.Patch(ProtonNeoCore.ProtonRootPath);
        Stage = LaunchStage.GameInput;
        GameInputInstaller.Install(PathsList.WinePrefixPath, VersionInfo.VersionPath);

        Stage = LaunchStage.PreLoad;
        GdkFixups.PatchLhcXcurlGate(VersionInfo.VersionPath);
        GdkFixups.BumpStackReserve(Path.Combine(VersionInfo.VersionPath, VersionInfo.BodyFile));

        var prioDir = Path.Combine(PathsList.NeoProtonPath, "etc");
        Directory.CreateDirectory(prioDir);
        var prioPath = Path.Combine(prioDir, "gnutls-no-tls13.cfg");
        File.WriteAllText(prioPath, "[priorities]\nSYSTEM = NORMAL:-VERS-TLS1.3:%COMPAT\n");
        return true;
    }

    private void EnsureGameInputInstalled()
    {
        var protonConfig = ProtonCore.GetVersionConfig(_linuxLaunchInfo!.ProtonPath);

        bool isInstalled = VersionInfo.VersionStatus.GameInputInstalled
                           && Path.Exists(PathsList.WinePrefixPath)
                           && protonConfig.IsGameInputInstalled;

        if (isInstalled) return;

        Console.WriteLine("正在运行 GameInput 安装...");
        var msiPath = Path.Combine(VersionInfo.VersionPath, "Installers", "GameInputRedist.msi");

        if (!IsUseNeoLaunch)
        {
            using var proc = LaunchWithProton(msiPath)
                ?? throw new LaunchFailure("GAMEINPUT_START", "Launch.Failure.GameInput");
            proc.WaitForExit();
            if (proc.ExitCode != 0) throw new LaunchFailure(proc.ExitCode.ToString(), "Launch.Failure.GameInput");
        }
        else
        {
            InstallGameInputWithWine(PathsList.WinePrefixPath, msiPath);
        }

        Console.WriteLine("GameInput 安装完毕");

        VersionInfo.VersionStatus.GameInputInstalled = true;
        protonConfig.IsGameInputInstalled = true;

        GameInfoHelper.SaveVersionConfig(VersionInfo);
        ProtonCore.SaveVersionConfig(protonConfig);
    }

    private void InstallGameInputWithWine(string prefix, string msiPath)
    {
        if (!File.Exists(msiPath)) throw new FileNotFoundException(null, msiPath);

        var wineBin = Path.Combine(ProtonNeoCore.ProtonRootPath, "files", "bin", "wine");
        if (!File.Exists(wineBin))
        {
            throw new FileNotFoundException(null, wineBin);
        }

        var psi = new ProcessStartInfo
        {
            FileName = wineBin,
            Arguments = $"msiexec /i \"{msiPath}\" /quiet /norestart",
            WorkingDirectory = Path.GetDirectoryName(wineBin),
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };

        psi.EnvironmentVariables["WINEPREFIX"] = prefix;
        psi.EnvironmentVariables["WINEDEBUG"] = "-all";
        psi.EnvironmentVariables["WINEDLLOVERRIDES"] = "advapi32=n,b";
        psi.EnvironmentVariables["LD_LIBRARY_PATH"] =
            $"{Path.Combine(ProtonNeoCore.ProtonRootPath, "files", "lib64")}:{Path.Combine(ProtonNeoCore.ProtonRootPath, "files", "lib")}:{Environment.GetEnvironmentVariable("LD_LIBRARY_PATH") ?? ""}";

        using var proc = Process.Start(psi)
            ?? throw new LaunchFailure("GAMEINPUT_START", "Launch.Failure.GameInput");
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        if (!proc.WaitForExit(300000)) throw new TimeoutException();
        if (proc.ExitCode != 0) throw new LaunchFailure(proc.ExitCode.ToString(), "Launch.Failure.GameInput");
    }

    private static void InstallCryptbase()
    {
        try
        {
            var builtin = Path.Combine(ProtonNeoCore.ProtonRootPath, "files", "lib", "wine", "x86_64-windows",
                "cryptbase.dll");
            var dst = Path.Combine(PathsList.WinePrefixPath, "drive_c", "windows", "system32", "cryptbase.dll");

            if (File.Exists(builtin) && !File.Exists(dst))
            {
                var directoryName = Path.GetDirectoryName(dst);
                if (directoryName != null) Directory.CreateDirectory(directoryName);

                File.Copy(builtin, dst);
                Console.WriteLine("cryptbase installed in prefix");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"安装 cryptbase.dll 失败: {ex.Message}");
        }
    }

    private static void InstallD3d8()
    {
        try
        {
            var defaultPfx = Path.Combine(ProtonNeoCore.ProtonRootPath, "files", "share", "default_pfx");
            var sys32 = Path.Combine(defaultPfx, "drive_c", "windows", "system32");
            var syswow64 = Path.Combine(defaultPfx, "drive_c", "windows", "syswow64");

            var src64 = Path.Combine(ProtonNeoCore.ProtonRootPath, "files", "lib", "wine", "x86_64-windows",
                "d3d8.dll");
            var src32 = Path.Combine(ProtonNeoCore.ProtonRootPath, "files", "lib", "wine", "i386-windows", "d3d8.dll");

            if (File.Exists(src64))
            {
                var dst = Path.Combine(sys32, "d3d8.dll");
                if (!File.Exists(dst))
                {
                    Directory.CreateDirectory(sys32);
                    File.Copy(src64, dst);
                    Console.WriteLine("d3d8.dll installed in default_pfx system32");
                }
            }

            if (File.Exists(src32))
            {
                var dst = Path.Combine(syswow64, "d3d8.dll");
                if (!File.Exists(dst))
                {
                    Directory.CreateDirectory(syswow64);
                    File.Copy(src32, dst);
                    Console.WriteLine("d3d8.dll installed in default_pfx syswow64");
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"安装 d3d8.dll 失败: {ex.Message}");
        }
    }

    private async Task ExecutePreLaunchCommandAsync()
    {
        var launchCommandConfig = BedrockBoot.Core.Global.GlobalModel.Config.Data.LaunchCommandConfig;
        if (!launchCommandConfig.IsEnable || string.IsNullOrWhiteSpace(launchCommandConfig.PreLaunchCommand))
            return;

        UpdateProgressText?.Invoke(Localizer.Get("Core.Launch.Status.PreLaunchCommand"));

        var exitCode = await LaunchCommandHelper.RunHookAsync(
            launchCommandConfig.PreLaunchCommand,
            VersionInfo,
            launchCommandConfig.IsWaitForPreLaunch,
            launchCommandConfig.PreLaunchTimeout,
            "启动前命令", launchCommandConfig.IsAbortOnPreLaunchFailure);

        if (launchCommandConfig.IsAbortOnPreLaunchFailure && exitCode is not null and not 0)
        {
            throw new LaunchFailure(exitCode.Value.ToString(), "Launch.Failure.Command");
        }
    }

    private void TriggerPluginLaunchingEvents()
    {
        foreach (var action in RegisterService.API.LaunchingEvent)
        {
            new Thread(() =>
            {
                try
                {
                    if (VersionInfo.VersionPath != null)
                        action.Invoke(VersionInfo.VersionPath);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($@"执行启动前方法失败：{ex}");
                }
            }).Start();
        }
    }

    private async Task WaitForProcessExitAsync(Process process)
    {
        try
        {
            // 在 .NET 6+ 使用 WaitForExitAsync，性能优于 Task.Run(() => process.WaitForExit())
            await process.WaitForExitAsync();

            if (_gameplayStopwatch.IsRunning)
            {
                _gameplayStopwatch.Stop();
                TimeSpan playTime = _gameplayStopwatch.Elapsed;

                UpdatePlayerPlayTime(playTime);
                SessionStoreHelper.AddSession(VersionInfo.VersionPath, _gameStartTime, (long)playTime.TotalSeconds);
            }

            Console.WriteLine(@"游戏进程已退出（异步等待）");
            await RunPostExitCommandAsync();
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"等待进程退出时发生错误: {ex.Message}");
            StopAndResetTimer();
        }
        finally
        {
            OnGameExited?.Invoke(VersionInfo);
            LaunchCompleted?.Invoke();
        }
    }

    private async Task RunPostExitCommandAsync()
    {
        var config = BedrockBoot.Core.Global.GlobalModel.Config.Data.LaunchCommandConfig;
        if (!config.IsEnable || string.IsNullOrWhiteSpace(config.PostExitCommand)) return;

        await LaunchCommandHelper.RunHookAsync(
            config.PostExitCommand,
            VersionInfo,
            waitForExit: true,
            0,
            "启动后命令");
    }

    private void UpdatePlayerPlayTime(TimeSpan playTime)
    {
        var playerData = VersionInfo.PlayerData;
        playerData.TotalPlayTime += (long)playTime.TotalSeconds;
        playerData.LastPlayTime = DateTime.Now;
        playerData.FirstPlayTime ??= _gameStartTime;

        playerData.TotalSessions++;
        VersionInfo.PlayerData = playerData;
        GameInfoHelper.SaveVersionConfig(VersionInfo);
    }

    private void StopAndResetTimer()
    {
        if (_gameplayStopwatch.IsRunning)
            _gameplayStopwatch.Stop();
    }

    private static void CopyDirectory(string sourceDir, string destDir, bool overwrite = true)
    {
        // 1. 创建目标根目录
        Directory.CreateDirectory(destDir);

        // 2. 复制当前目录下所有文件
        foreach (string file in Directory.GetFiles(sourceDir))
        {
            string fileName = Path.GetFileName(file);
            string destFile = Path.Combine(destDir, fileName);
            File.Copy(file, destFile, overwrite);
        }

        // 3. 递归复制所有子目录
        foreach (string subDir in Directory.GetDirectories(sourceDir))
        {
            string dirName = Path.GetFileName(subDir);
            string destSubDir = Path.Combine(destDir, dirName);
            CopyDirectory(subDir, destSubDir, overwrite);
        }
    }

    #endregion
}