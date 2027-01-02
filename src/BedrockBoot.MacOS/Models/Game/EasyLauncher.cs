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
using System.Text.Json.Nodes;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.MacOS.Models.Pack.GDK;
using BedrockBoot.MacOS.Models.Pack.Xbox;
using BedrockBoot.MacOS.Models.Runtime;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Account.Microsoft;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Interface.Platform.Game;
using PeNet;
using Round.SDK.Plugin.BedrockBoot.Register;

namespace BedrockBoot.MacOS.Models.Game;

public class EasyLauncher : ILauncher
{
    private static readonly SemaphoreSlim LaunchSessionLock = new(1, 1);

    public EasyLauncher(VersionConfig options) : base(options)
    {
    }

    public override async Task LaunchGame()
    {
        // Wine Prefix 和认证端点由所有实例共享，不能在游戏运行时切换另一启动会话。
        if (!await LaunchSessionLock.WaitAsync(0))
            throw new InvalidOperationException("已有 macOS 游戏正在启动或运行，请退出游戏后再启动其他实例。");
        try
        {
            await LaunchGameCoreAsync();
        }
        finally
        {
            LaunchSessionLock.Release();
        }
    }

    private async Task LaunchGameCoreAsync()
    {
        UpdateProgressText?.Invoke("正在检查 macrock-engine 运行环境...");
        var report = MacrockEngineManager.CheckEnvironment();
        foreach (var warning in report.Warnings)
            Console.WriteLine($@"[macrock] 警告: {warning}");

        var gameDir = VersionInfo.VersionPath ?? throw new InvalidOperationException("实例游戏目录为空。");
        if (!report.RuntimeInstalled)
        {
            var systemWine = MacrockPaths.FindSystemWineBinary();
            if (systemWine != null)
            {
                await LaunchWithSystemWineAsync(systemWine, gameDir);
                return;
            }

            throw new InvalidOperationException(
                "尚未安装 macOS Wine 运行环境。请前往「设置 → 游戏 → macOS Wine 运行环境」一键安装并配置。");
        }

        var exePath = Path.Combine(gameDir, "Minecraft.Windows.exe");
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"游戏目录下未找到 Minecraft.Windows.exe：{gameDir}", exePath);

        if (report.GptkLibDir == null)
            throw new PlatformNotSupportedException(
                "未检测到 Apple Game Porting Toolkit (D3DMetal)。请通过 MACROCK_GPTK_LIB 环境变量指定包含 external/libd3dshared.dylib 的 lib 目录。");

        UpdateProgressText?.Invoke("正在准备 Wine Prefix...");
        var setup = await MacrockEngineManager.PreparePrefixAsync(gameDir, Console.WriteLine);
        if (!XodusServiceManager.IsInstalled)
            await XodusServiceManager.TryInstallFromBundleAsync();
        if (!XodusServiceManager.IsInstalled)
            throw new InvalidOperationException("未找到 Xodus 认证组件，请在设置中补齐 macOS 运行环境后再启动。");
        var xodusSocket = await PrepareXodusAccountAsync(MacrockPaths.WineBinary, useTcpEndpoint: false);

        Directory.CreateDirectory(MacrockPaths.LogsDir);
        var logFile = Path.Combine(MacrockPaths.LogsDir, $"minecraft-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        var driveLetter = setup.GameDrive.TrimEnd(':').ToUpperInvariant();
        var winExe = $@"{driveLetter}:\Minecraft.Windows.exe";

        var psi = new ProcessStartInfo
        {
            FileName = MacrockPaths.WineBinary,
            WorkingDirectory = gameDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add(winExe);
        AppendOtherCommandArgs(psi, VersionInfo.Config?.OtherCommand);

        MacrockEngineManager.ApplyGraphicsEnvironment(
            psi,
            setup,
            report.GptkLibDir,
            xodusSocket);
        ApplyMacOSAppNameOverride(psi, MacrockPaths.WineBinary, "Minecraft");

        WineGameDockIcon.TryApply(exePath, VersionInfo, Console.WriteLine);

        UpdateProgressText?.Invoke("正在启动 Minecraft.Windows.exe (macrock-engine)...");
        Console.WriteLine($@"[macrock] 启动命令: {psi.FileName} {winExe} (log: {logFile})");

        var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 macrock-engine Wine 进程。");
        MinecraftProcess = process;
        Launched?.Invoke(process);
        LaunchedBehavior?.Invoke();
        OnGameLaunched?.Invoke(VersionInfo);

        var gameStartTime = DateTime.Now;
        var gameplayStopwatch = Stopwatch.StartNew();

        await using var writer = new StreamWriter(logFile, append: false) { AutoFlush = true };
        var outTask = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
                await writer.WriteLineAsync(line);
        });
        var errTask = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync() is { } line)
                await writer.WriteLineAsync(line);
        });

        try
        {
            await process.WaitForExitAsync();
            await Task.WhenAll(outTask, errTask);
        }
        finally
        {
            gameplayStopwatch.Stop();
            UpdatePlayerPlayTime(gameplayStopwatch.Elapsed, gameStartTime);
        }

        OnGameExited?.Invoke(VersionInfo);
        LaunchCompleted?.Invoke();
    }

    private async Task LaunchWithSystemWineAsync(string wineBinary, string gameDir)
    {
        var exePath = Path.Combine(gameDir, "Minecraft.Windows.exe");
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"游戏目录下未找到 Minecraft.Windows.exe：{gameDir}", exePath);

        Directory.CreateDirectory(MacrockPaths.PrefixDir);
        Directory.CreateDirectory(MacrockPaths.LogsDir);

        await MacOSWineInstaller.EnsureGameInputServiceDisabledAsync(wineBinary);

        var workDir = PrepareGameDirectory(gameDir);
        if (VersionInfo.Config?.IsVersionIsolated == true)
            TryMigrateOptionsFromPrefixIfEmpty(Path.Combine(workDir, "config", "BedrockBoot2", "isolation"), VersionInfo);
        TriggerLaunchingEvents(workDir);

        var bbVersionFile = Path.Combine(workDir, "config", "BedrockBoot2", ".bb.version");
        if (!File.Exists(bbVersionFile))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(bbVersionFile)!);
            File.WriteAllText(bbVersionFile,
                typeof(EasyLauncher).Assembly.GetName().Version?.ToString() ?? "macOS");
        }

        var dosDevicesDir = Path.Combine(MacrockPaths.PrefixDir, "dosdevices");
        Directory.CreateDirectory(dosDevicesDir);
        var driveLink = Path.Combine(dosDevicesDir, "g:");
        DeleteLinkOrEmpty(driveLink);
        Directory.CreateSymbolicLink(driveLink, workDir);

        // Do NOT disable TLS 1.3 via GNUTLS_SYSTEM_PRIORITY_FILE on macOS Wine Staging 11.23 (GnuTLS 3.8.7):
        // forcing NORMAL:-VERS-TLS1.3:%COMPAT causes schan_DecryptMessage TLS fatal alerts (0x80090304 / 0x80072F78)
        // on login.live.com, discovery, playfab, and signals endpoints.

        var logFile = Path.Combine(MacrockPaths.LogsDir, $"minecraft-wine-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        const string winExe = @"G:\Minecraft.Windows.exe";

        if (!MacOSWineInstaller.IsMacrockXGameRuntimeInstalled || !XodusServiceManager.IsInstalled)
        {
            await XodusServiceManager.TryInstallFromBundleAsync();
        }

        var useMacrockXodus = MacOSWineInstaller.IsMacrockXGameRuntimeInstalled && XodusServiceManager.IsInstalled;
        string? preauthDevicePath = null;
        string? xodusSocket = null;
        if (useMacrockXodus)
        {
            xodusSocket = await PrepareXodusAccountAsync(wineBinary, useTcpEndpoint: true);
        }
        else
        {
            preauthDevicePath = await TryPrepareXboxPreauthAsync(wineBinary);
        }

        GdkFixups.BumpStackReserve(Path.Combine(workDir, "Minecraft.Windows.exe"));

        var dxvkDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RoundStudio", "BedrockBoot2", "DXVK");
        Directory.CreateDirectory(dxvkDir);
        var dxvkConf = Path.Combine(dxvkDir, "dxvk-custom.conf");
        if (!File.Exists(dxvkConf))
        {
            File.WriteAllText(dxvkConf,
                "dxgi.syncInterval = 1\n" +
                "dxgi.numBackBuffers = 3\n" +
                "d3d11.maxFrameLatency = 2\n" +
                "dxvk.enableAsync = False\n" +
                "d3d11.constantBufferRangeCheck = True\n" +
                "d3d11.invariantPosition = True\n");
        }

        var psi = new ProcessStartInfo
        {
            FileName = wineBinary,
            WorkingDirectory = workDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add(winExe);
        AppendOtherCommandArgs(psi, VersionInfo.Config?.OtherCommand);
        psi.Environment["WINEPREFIX"] = MacrockPaths.PrefixDir;
        ApplyMacOSAppNameOverride(psi, wineBinary, "Minecraft");
        psi.Environment["WINEARCH"] = "win64";
        psi.Environment["WINEDEBUG"] = "-all";
        psi.Environment["LC_ALL"] = "en_US.UTF-8";
        psi.Environment["MVK_CONFIG_USE_MTLHEAP"] = "0";
        psi.Environment["MVK_CONFIG_USE_METAL_ARGUMENT_BUFFERS"] = "0";
        psi.Environment["MVK_CONFIG_FULL_IMAGE_VIEW_SWIZZLE"] = "1";
        // Stabilize CAMetalLayer swapchain recreation during live window resize on macOS
        psi.Environment["MVK_CONFIG_SYNCHRONOUS_QUEUE_SUBMITS"] = "1";
        psi.Environment["MVK_CONFIG_RESUME_LOST_DEVICE"] = "1";
        psi.Environment["DXVK_ASYNC"] = "0";
        psi.Environment["DXVK_LOG_LEVEL"] = "warn";
        psi.Environment["DXVK_CONFIG_FILE"] = dxvkConf;
        psi.Environment["WINEDLLOVERRIDES"] = "mscoree,mshtml=,amd_ags_x64=;xgameruntime=n,b;d3d10core,d3d11=n,b;dxgi=b";
        if (useMacrockXodus)
        {
            if (!string.IsNullOrEmpty(xodusSocket))
                psi.Environment["XODUS_SOCKET"] = xodusSocket;
            psi.Environment["XGAMERUNTIME_LOG_LEVEL"] = "fixme";
        }
        else if (!string.IsNullOrEmpty(preauthDevicePath))
        {
            psi.Environment["WINEGDK_PREAUTH_DEVICE"] = preauthDevicePath;
        }

        WineGameDockIcon.TryApply(Path.Combine(workDir, "Minecraft.Windows.exe"), VersionInfo, Console.WriteLine);

        UpdateProgressText?.Invoke($"正在使用系统 Wine + DXVK 启动 Minecraft.Windows.exe...");
        Console.WriteLine($@"[wine] 启动命令: {wineBinary} {winExe} (dir: {workDir}, log: {logFile})");

        var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Wine 进程。");
        MinecraftProcess = process;
        SetProgressIndeterminate?.Invoke(false);
        UpdateProgressText?.Invoke($"游戏 {VersionInfo.Info.VersionName} 运行中...");
        Launched?.Invoke(process);
        LaunchedBehavior?.Invoke();
        OnGameLaunched?.Invoke(VersionInfo);

        var gameStartTime = DateTime.Now;
        var gameplayStopwatch = Stopwatch.StartNew();

        await using var writer = new StreamWriter(logFile, append: false) { AutoFlush = true };
        var outTask = Task.Run(async () =>
        {
            while (await process.StandardOutput.ReadLineAsync() is { } line)
                await writer.WriteLineAsync(line);
        });
        var errTask = Task.Run(async () =>
        {
            while (await process.StandardError.ReadLineAsync() is { } line)
                await writer.WriteLineAsync(line);
        });

        try
        {
            await process.WaitForExitAsync();
            await Task.WhenAll(outTask, errTask);
        }
        finally
        {
            gameplayStopwatch.Stop();
            UpdatePlayerPlayTime(gameplayStopwatch.Elapsed, gameStartTime);
        }

        OnGameExited?.Invoke(VersionInfo);
        LaunchCompleted?.Invoke();
    }

    private async Task<string> PrepareXodusAccountAsync(string wineBinary, bool useTcpEndpoint)
    {
        Stage = LaunchStage.Account;
        MsUserConfig? selectedAccount = null;
        if (PlatformCore.GetMsAccountConfig != null)
        {
            try
            {
                UpdateProgressText?.Invoke("正在选择启动账号...");
                selectedAccount = PlatformCore.GetMsAccountConfig.Invoke()
                    ?? throw new OperationCanceledException("已取消选择启动账号。", new CancellationToken(true));
            }
            catch (LaunchFailure ex) when (ex.Code == "NO_ACCOUNT")
            {
                // 兼容尚未导入启动器账户、仅在 Xodus 登录过的历史用户。
            }
        }

        var profile = selectedAccount == null
            ? XodusServiceManager.GetActiveProfile()
            : XodusServiceManager.GetProfileForAccount(selectedAccount.BUID, selectedAccount.UserName);
        var service = profile.KeychainService;
        var gamertag = selectedAccount?.UserName ?? profile.Name;
        Console.WriteLine($"[xodus] 本次启动账户: {gamertag} (profile={profile.Id})");

        var authRefused = XodusServiceManager.LastSessionHadAuthRefusal(service);
        var needsSignIn = !XodusServiceManager.HasKeychainCredentials(service) || authRefused;
        if (needsSignIn)
        {
            if (!XodusServiceManager.IsCliInstalled)
            {
                UpdateProgressText?.Invoke("正在补齐 Xodus 登录组件 (xodus-cli)...");
                await XodusServiceManager.EnsureCliInstalledAsync();
            }

            UpdateProgressText?.Invoke($"请在微软登录窗口中登录所选账户「{gamertag}」...");
            var signIn = await XodusServiceManager.InteractiveSignInDetailedAsync(
                msg => UpdateProgressText?.Invoke(msg), keychainService: service);
            if (!signIn.Succeeded)
            {
                XodusServiceManager.ClearKeychainCredentials(service);
                throw new InvalidOperationException($"所选账户登录未完成：{signIn.Error}");
            }
        }

        if (needsSignIn || (selectedAccount != null &&
            (!string.Equals(profile.BoundBuid, selectedAccount.BUID, StringComparison.Ordinal) ||
             string.IsNullOrWhiteSpace(profile.VerifiedXuid) ||
             !string.Equals(profile.VerifiedXuid, selectedAccount.Xuid, StringComparison.Ordinal))))
        {
            UpdateProgressText?.Invoke("正在验证所选账户的 Xbox 身份...");
            var xbox = await XodusServiceManager.TryGetXboxTokensFromKeychainAsync(service);
            if (xbox == null)
                throw new InvalidOperationException("暂时无法验证所选账户的 Xbox 身份，请重试；若仍失败，请在账户管理中重新登录该账户。");
            if (selectedAccount != null)
            {
                try
                {
                    XodusAccountSelection.EnsureMatchingXboxAccount(selectedAccount.Xuid, xbox.Xuid);
                }
                catch (InvalidOperationException)
                {
                    XodusServiceManager.ClearKeychainCredentials(service);
                    throw;
                }
                XodusServiceManager.ConfirmProfileForAccount(
                    profile.Id, selectedAccount.BUID, selectedAccount.UserName, selectedAccount.Xuid, xbox.Xuid);
            }
            else
            {
                gamertag = xbox.Gamertag ?? gamertag;
            }
        }

        UpdateProgressText?.Invoke("正在启动 Xodus Xbox 认证服务...");
        var socket = useTcpEndpoint
            ? await XodusServiceManager.EnsureTcpEndpointAsync(
                msg => UpdateProgressText?.Invoke(msg), keychainService: service)
            : await XodusServiceManager.EnsureRunningAsync(
                msg => UpdateProgressText?.Invoke(msg), keychainService: service);
        if (string.IsNullOrWhiteSpace(socket))
            throw new InvalidOperationException("无法启动所选账户的 Xodus 认证服务，请查看 xodus-service 日志。");

        await SetOverlayGamertagValueAsync(wineBinary, gamertag);
        Stage = LaunchStage.Process;
        return socket;
    }

    private void UpdatePlayerPlayTime(TimeSpan playTime, DateTime gameStartTime)
    {
        try
        {
            var playerData = VersionInfo.PlayerData;
            playerData.TotalPlayTime += (long)playTime.TotalSeconds;
            playerData.LastPlayTime = DateTime.Now;
            playerData.FirstPlayTime ??= gameStartTime;
            playerData.TotalSessions++;
            VersionInfo.PlayerData = playerData;
            GameInfoHelper.SaveVersionConfig(VersionInfo);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 保存游玩时间失败: {ex.Message}");
        }
    }

    private static void AppendOtherCommandArgs(ProcessStartInfo psi, string? rawArgs)
    {
        if (string.IsNullOrWhiteSpace(rawArgs)) return;
        foreach (var arg in SplitCommandLine(rawArgs))
            psi.ArgumentList.Add(arg);
    }

    private static IEnumerable<string> SplitCommandLine(string commandLine)
    {
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        char quoteChar = '\0';

        for (var i = 0; i < commandLine.Length; i++)
        {
            var c = commandLine[i];
            if (inQuotes)
            {
                if (c == quoteChar)
                    inQuotes = false;
                else
                    current.Append(c);
            }
            else if (c is '"' or '\'')
            {
                inQuotes = true;
                quoteChar = c;
            }
            else if (char.IsWhiteSpace(c))
            {
                if (current.Length > 0)
                {
                    yield return current.ToString();
                    current.Clear();
                }
            }
            else
            {
                current.Append(c);
            }
        }

        if (current.Length > 0)
            yield return current.ToString();
    }

    private static void TryMigrateOptionsFromPrefixIfEmpty(string isolationDir, VersionConfig versionInfo)
    {
        try
        {
            var dataFolderName = versionInfo.Info?.VersionType == BedrockLauncher.Core.MinecraftGameTypeVersion.Preview
                ? "Minecraft Bedrock Preview"
                : "Minecraft Bedrock";
            var prefixUsersDir = Path.Combine(
                MacrockPaths.PrefixDir, "drive_c", "users", Environment.UserName,
                "AppData", "Roaming", dataFolderName, "Users");
            var isoUsersDir = Path.Combine(isolationDir, "Users");
            if (!Directory.Exists(prefixUsersDir) || !Directory.Exists(isoUsersDir))
                return;

            foreach (var isoUserDir in Directory.EnumerateDirectories(isoUsersDir))
            {
                var userId = Path.GetFileName(isoUserDir);
                var prefixOptions = Path.Combine(prefixUsersDir, userId, "games", "com.mojang", "minecraftpe", "options.txt");
                if (!File.Exists(prefixOptions))
                    continue;

                var isoOptions = Path.Combine(isoUserDir, "games", "com.mojang", "minecraftpe", "options.txt");
                if (!IsOptionsLanguageEmpty(isoOptions) || IsOptionsLanguageEmpty(prefixOptions))
                    continue;

                var isoMcpeDir = Path.GetDirectoryName(isoOptions)!;
                Directory.CreateDirectory(isoMcpeDir);
                if (File.Exists(isoOptions))
                    File.Copy(isoOptions, isoOptions + ".bak", overwrite: true);
                File.Copy(prefixOptions, isoOptions, overwrite: true);
                Console.WriteLine($"[wine] 已从 Wine 前缀恢复空配置: {userId}/options.txt");
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 检查/恢复 options.txt 失败: {ex.Message}");
        }
    }

    private static bool IsOptionsLanguageEmpty(string optionsPath)
    {
        if (!File.Exists(optionsPath))
            return true;

        foreach (var rawLine in File.ReadLines(optionsPath))
        {
            var line = rawLine.Trim();
            if (line.StartsWith("game_language:", StringComparison.Ordinal))
                return string.IsNullOrWhiteSpace(line["game_language:".Length..]);
        }

        return true;
    }

    private static string PrepareGameDirectory(string gameDir)
    {
        var configDir = Path.Combine(gameDir, "config");
        var bbConfigDir = Path.Combine(configDir, "BedrockBoot2");
        Directory.CreateDirectory(bbConfigDir);
        Directory.CreateDirectory(Path.Combine(bbConfigDir, "isolation"));

        // Ensure .launcher.info exists for PreLoad.NET.dll
        var launcherInfoPath = Path.Combine(configDir, ".launcher.info");
        if (!File.Exists(launcherInfoPath))
            File.WriteAllText(launcherInfoPath, "BedrockBoot");

        // Ensure isolatedFolderStr points to G:\config\BedrockBoot2\isolation when version isolation is enabled
        var bbConfigPath = Path.Combine(bbConfigDir, "config.json");
        EnsureIsolationFolderStr(bbConfigPath);

        // Sync the Wine-compatible PreLoad.NET.dll directly into the instance directory
        var cachedPreload = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RoundStudio", "BedrockBoot2", "BedrockBoot.PreLoad", "PreLoad.NET.dll");
        var gamePreload = Path.Combine(gameDir, "PreLoad.NET.dll");
        if (File.Exists(cachedPreload))
            CopyWritableIfNewer(cachedPreload, gamePreload);

        SyncPreLoadMods(gameDir, bbConfigDir, gameDir);

        // Patch Minecraft.Windows.exe directly in the instance directory to import PreLoad.NET.dll
        var gameExe = Path.Combine(gameDir, "Minecraft.Windows.exe");
        if (File.Exists(gamePreload) && File.Exists(gameExe))
            EnsurePreLoadImport(gameExe);

        return gameDir;
    }

    private static void EnsureIsolationFolderStr(string configPath)
    {
        try
        {
            if (!File.Exists(configPath)) return;
            var root = JsonNode.Parse(File.ReadAllText(configPath)) as JsonObject;
            if (root?["config"] is not JsonObject cfg) return;
            if (cfg["isVersionIsolated"]?.GetValue<bool>() != true) return;

            var iso = (cfg["isolatedConfig"] ??= new JsonObject()).AsObject();
            if (string.IsNullOrWhiteSpace(iso["isolatedFolderStr"]?.GetValue<string>()))
            {
                iso["isolatedFolderStr"] = @"G:\config\BedrockBoot2\isolation";
                File.WriteAllText(configPath, root.ToJsonString(new System.Text.Json.JsonSerializerOptions
                {
                    WriteIndented = true
                }));
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 更新 isolation 配置失败: {ex.Message}");
        }
    }

    private static void SyncPreLoadMods(string targetDir, string bbConfigDir, string gameDir)
    {
        try
        {
            var modsJsonPath = Path.Combine(bbConfigDir, "mods.json");
            if (!File.Exists(modsJsonPath))
                return;

            var array = JsonNode.Parse(File.ReadAllText(modsJsonPath)) as JsonArray;
            if (array == null)
                return;

            var preloadDir = Path.Combine(targetDir, "preload");
            var preloadDirInfo = new DirectoryInfo(preloadDir);
            if (preloadDirInfo.LinkTarget != null)
                Directory.Delete(preloadDir);
            Directory.CreateDirectory(preloadDir);

            // Clear stale DLLs so disabled or removed mods no longer load
            foreach (var oldFile in Directory.EnumerateFiles(preloadDir, "*.dll", SearchOption.TopDirectoryOnly))
            {
                try { File.Delete(oldFile); }
                catch { /* ignore */ }
            }

            var synced = 0;
            foreach (var item in array)
            {
                if (item is not JsonObject obj) continue;
                var isEnabled = obj["isEnabled"]?.GetValue<bool>() ?? true;
                var isPreLoad = obj["isPreLoad"]?.GetValue<bool>() ?? false;
                var rawPath = obj["file"]?.GetValue<string>();
                if (!isEnabled || string.IsNullOrWhiteSpace(rawPath))
                    continue;

                var fileName = Path.GetFileName(rawPath);
                if (!isPreLoad)
                {
                    Console.WriteLine($"[wine] 跳过热注入模组（macOS Wine 仅支持预加载模式）: {fileName}");
                    continue;
                }

                var source = File.Exists(rawPath)
                    ? rawPath
                    : Path.Combine(gameDir, "config", "BedrockBoot2", "mods", fileName);
                if (!File.Exists(source))
                    continue;

                File.Copy(source, Path.Combine(preloadDir, fileName), overwrite: true);
                synced++;
            }

            Console.WriteLine($"[wine] 已同步 {synced} 个 PreLoad 模组到 {preloadDir}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 同步 PreLoad 模组失败: {ex.Message}");
        }
    }

    private static void SyncOverlayConfigSubdir(string overlayBbConfigDir, string gameDir, string subDirName)
    {
        try
        {
            var srcDir = Path.Combine(gameDir, "config", "BedrockBoot2", subDirName);
            if (!Directory.Exists(srcDir))
                return;

            var dstDir = Path.Combine(overlayBbConfigDir, subDirName);
            var dstInfo = new DirectoryInfo(dstDir);
            if (dstInfo.LinkTarget != null)
            {
                if (string.Equals(dstInfo.LinkTarget, srcDir, StringComparison.Ordinal))
                    return;
                DeleteLinkOrEmpty(dstDir);
            }
            else if (dstInfo.Exists)
            {
                if (Directory.EnumerateFileSystemEntries(dstDir).Any())
                    return;
                Directory.Delete(dstDir, recursive: false);
            }

            Directory.CreateSymbolicLink(dstDir, srcDir);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 同步 config/BedrockBoot2/{subDirName} 失败: {ex.Message}");
        }
    }

    private static void SyncLeviLamina(string overlayDir, string overlayBbConfigDir, string gameDir)
    {
        try
        {
            var gameLlDir = Path.Combine(gameDir, "config", "BedrockBoot2", "levilamina");
            var overlayLlDir = Path.Combine(overlayBbConfigDir, "levilamina");
            var overlayModsLink = Path.Combine(overlayDir, "mods");
            var overlayRuntimeData = Path.Combine(overlayDir, "bedrock_runtime_data");
            var preloadDir = Path.Combine(overlayDir, "preload");
            var overlayPreLoaderDll = Path.Combine(preloadDir, "PreLoader.dll");

            var preLoaderSrc = Path.Combine(gameLlDir, "preloader", "bin", "PreLoader.dll");
            var runtimeDataSrc = Path.Combine(gameLlDir, "bedrock_runtime_data");
            var llModsSrc = Path.Combine(gameLlDir, "ll.mods");
            var llConfigPath = Path.Combine(gameLlDir, "config.json");

            var installed = File.Exists(preLoaderSrc) && Directory.Exists(llModsSrc);
            var enabled = installed;
            if (installed && File.Exists(llConfigPath))
            {
                var obj = JsonNode.Parse(File.ReadAllText(llConfigPath)) as JsonObject;
                if (obj?["isEnable"] is JsonValue val && val.TryGetValue<bool>(out var flag))
                    enabled = flag;
            }

            if (!enabled)
            {
                if (new DirectoryInfo(overlayModsLink).LinkTarget != null)
                    DeleteLinkOrEmpty(overlayModsLink);
                if (File.Exists(overlayPreLoaderDll))
                    File.Delete(overlayPreLoaderDll);
                return;
            }

            // Link overlay/config/BedrockBoot2/levilamina -> gameDir/.../levilamina
            // so TriggerLaunchingEvents(overlayDir) sees the real LeviLamina installation.
            if (Directory.Exists(gameLlDir))
            {
                var overlayLlInfo = new DirectoryInfo(overlayLlDir);
                if (overlayLlInfo.LinkTarget != null)
                {
                    if (!string.Equals(overlayLlInfo.LinkTarget, gameLlDir, StringComparison.Ordinal))
                    {
                        DeleteLinkOrEmpty(overlayLlDir);
                        Directory.CreateSymbolicLink(overlayLlDir, gameLlDir);
                    }
                }
                else if (!overlayLlInfo.Exists)
                {
                    Directory.CreateSymbolicLink(overlayLlDir, gameLlDir);
                }
                else if (!Directory.EnumerateFileSystemEntries(overlayLlDir).Any())
                {
                    Directory.Delete(overlayLlDir, recursive: false);
                    Directory.CreateSymbolicLink(overlayLlDir, gameLlDir);
                }
            }

            // Link overlay/mods -> gameDir/.../levilamina/ll.mods
            var modsInfo = new DirectoryInfo(overlayModsLink);
            if (modsInfo.LinkTarget != null)
            {
                if (!string.Equals(modsInfo.LinkTarget, llModsSrc, StringComparison.Ordinal))
                {
                    DeleteLinkOrEmpty(overlayModsLink);
                    Directory.CreateSymbolicLink(overlayModsLink, llModsSrc);
                }
            }
            else if (modsInfo.Exists)
            {
                Directory.Delete(overlayModsLink, recursive: true);
                Directory.CreateSymbolicLink(overlayModsLink, llModsSrc);
            }
            else
            {
                Directory.CreateSymbolicLink(overlayModsLink, llModsSrc);
            }

            // Copy PreLoader.dll into overlay/preload/ so PreLoad.NET.dll loads LeviLamina
            Directory.CreateDirectory(preloadDir);
            File.Copy(preLoaderSrc, overlayPreLoaderDll, overwrite: true);

            // Copy bedrock_runtime_data into overlayDir (unlink first if it was a symlink)
            if (File.Exists(runtimeDataSrc))
            {
                if (new FileInfo(overlayRuntimeData).LinkTarget != null)
                    DeleteLinkOrEmpty(overlayRuntimeData);
                File.Copy(runtimeDataSrc, overlayRuntimeData, overwrite: true);
            }

            Console.WriteLine($"[wine] 已接入 LeviLamina: PreLoader.dll -> {overlayPreLoaderDll}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 接入 LeviLamina 失败: {ex.Message}");
        }
    }

    private static void TriggerLaunchingEvents(string targetDir)
    {
        foreach (var action in RegisterService.API.LaunchingEvent)
        {
            try
            {
                action.Invoke(targetDir);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[wine] 执行启动前事件失败: {ex.Message}");
            }
        }
    }

    private static void CopyWritableIfNewer(string source, string dest, bool checkLength = true)
    {
        var existing = new FileInfo(dest);
        if (existing.LinkTarget != null)
            File.Delete(dest);

        if (!File.Exists(dest) ||
            (checkLength && new FileInfo(dest).Length != new FileInfo(source).Length) ||
            File.GetLastWriteTimeUtc(dest) < File.GetLastWriteTimeUtc(source))
        {
            File.Copy(source, dest, overwrite: true);
        }
    }

    private static void EnsurePreLoadImport(string exePath)
    {
        try
        {
            using var fs = new FileStream(exePath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            using var peFile = new PeFile(fs);
            var alreadyImported = peFile.ImportedFunctions?.Any(f =>
                string.Equals(f.DLL, "PreLoad.NET.dll", StringComparison.OrdinalIgnoreCase)) == true;
            if (alreadyImported)
                return;

            peFile.AddImport("PreLoad.NET.dll", "DllMain");
            peFile.Flush();
            Console.WriteLine($"[wine] 已向 Overlay 副本注入 PreLoad.NET.dll 导入项: {exePath}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 注入 PreLoad.NET.dll 导入项失败: {ex.Message}");
        }
    }

    private static string? EnsureMinecraftUnixLoaderApp(string wineBinary)
    {
        try
        {
            var binDir = Path.GetDirectoryName(wineBinary);
            if (string.IsNullOrEmpty(binDir))
                return null;

            var wineRoot = Path.GetFullPath(Path.Combine(binDir, ".."));
            var unixDir = Path.Combine(wineRoot, "lib", "wine", "x86_64-unix");
            var unixWine = Path.Combine(unixDir, "wine");
            var ntdll = Path.Combine(unixDir, "ntdll.so");
            if (!File.Exists(unixWine) || !File.Exists(ntdll))
                return null;

            var appDir = Path.Combine(MacrockPaths.RootDir, "Minecraft.app");
            var contentsDir = Path.Combine(appDir, "Contents");
            var macOsDir = Path.Combine(contentsDir, "MacOS");
            var launcherPath = Path.Combine(macOsDir, "Minecraft");
            var ntdllLink = Path.Combine(macOsDir, "ntdll.so");
            var plistPath = Path.Combine(contentsDir, "Info.plist");

            Directory.CreateDirectory(macOsDir);
            var updated = false;

            var srcInfo = new FileInfo(unixWine);
            var dstInfo = new FileInfo(launcherPath);
            if (dstInfo.LinkTarget != null || !dstInfo.Exists || dstInfo.Length != srcInfo.Length)
            {
                DeleteLinkOrEmpty(launcherPath);
                File.Copy(unixWine, launcherPath, overwrite: true);
                File.SetUnixFileMode(launcherPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                    UnixFileMode.GroupRead | UnixFileMode.GroupExecute |
                    UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
                updated = true;
            }

            var ntdllInfo = new FileInfo(ntdllLink);
            if (ntdllInfo.LinkTarget != ntdll)
            {
                DeleteLinkOrEmpty(ntdllLink);
                File.CreateSymbolicLink(ntdllLink, ntdll);
            }

            const string plist = """
                <?xml version="1.0" encoding="UTF-8"?>
                <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                <plist version="1.0">
                <dict>
                    <key>CFBundleExecutable</key>
                    <string>Minecraft</string>
                    <key>CFBundleIdentifier</key>
                    <string>com.roundstudio.bedrockboot.minecraft</string>
                    <key>CFBundleName</key>
                    <string>Minecraft</string>
                    <key>CFBundleDisplayName</key>
                    <string>Minecraft</string>
                    <key>CFBundlePackageType</key>
                    <string>APPL</string>
                    <key>CFBundleShortVersionString</key>
                    <string>1.0</string>
                    <key>CFBundleVersion</key>
                    <string>1.0</string>
                    <key>NSPrincipalClass</key>
                    <string>WineApplication</string>
                    <key>LSUIElement</key>
                    <true/>
                </dict>
                </plist>
                """;
            if (!File.Exists(plistPath) || !string.Equals(File.ReadAllText(plistPath), plist, StringComparison.Ordinal))
            {
                File.WriteAllText(plistPath, plist);
                updated = true;
            }

            if (updated)
            {
                try
                {
                    var signPsi = new ProcessStartInfo
                    {
                        FileName = "/usr/bin/codesign",
                        UseShellExecute = false,
                        RedirectStandardOutput = true,
                        RedirectStandardError = true,
                        CreateNoWindow = true
                    };
                    signPsi.ArgumentList.Add("--force");
                    signPsi.ArgumentList.Add("--sign");
                    signPsi.ArgumentList.Add("-");
                    signPsi.ArgumentList.Add(appDir);
                    using var proc = Process.Start(signPsi);
                    proc?.WaitForExit(10000);
                }
                catch { /* ignore codesign errors */ }
            }

            return launcherPath;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 构建 Minecraft.app loader 失败: {ex.Message}");
            return null;
        }
    }

    private static void ApplyMacOSAppNameOverride(ProcessStartInfo psi, string wineBinary, string appName)
    {
        try
        {
            var baseDir = AppContext.BaseDirectory;
            var candidates = new[]
            {
                Path.Combine(baseDir, "Native", "libbb_appname.dylib"),
                Path.GetFullPath(Path.Combine(baseDir, "..", "Resources", "Native", "libbb_appname.dylib"))
            };
            var dylib = candidates.FirstOrDefault(File.Exists);
            if (string.IsNullOrEmpty(dylib))
                return;

            if (psi.Environment.TryGetValue("DYLD_INSERT_LIBRARIES", out var existing) &&
                !string.IsNullOrWhiteSpace(existing))
            {
                psi.Environment["DYLD_INSERT_LIBRARIES"] = $"{dylib}:{existing}";
            }
            else
            {
                psi.Environment["DYLD_INSERT_LIBRARIES"] = dylib;
            }

            psi.Environment["BB_APP_NAME"] = appName;
            psi.Environment["BB_LAUNCHER_PID"] = Environment.ProcessId.ToString();
            psi.Environment["BB_SHOW_LAUNCHER_FILE"] = Path.Combine(MacrockPaths.RootDir, ".show-launcher");

            var unixAppExec = EnsureMinecraftUnixLoaderApp(wineBinary);
            if (!string.IsNullOrEmpty(unixAppExec))
            {
                psi.Environment["BB_MINECRAFT_EXEC"] = unixAppExec;

                var binDir = Path.GetDirectoryName(wineBinary);
                if (!string.IsNullOrEmpty(binDir))
                {
                    var wineserver = Path.Combine(binDir, "wineserver");
                    if (File.Exists(wineserver))
                        psi.Environment["WINESERVER"] = wineserver;

                    var wineLibDir = Path.GetFullPath(Path.Combine(binDir, "..", "lib", "wine"));
                    if (Directory.Exists(wineLibDir))
                    {
                        if (psi.Environment.TryGetValue("WINEDLLPATH", out var existingDllPath) &&
                            !string.IsNullOrWhiteSpace(existingDllPath))
                        {
                            psi.Environment["WINEDLLPATH"] = $"{wineLibDir}:{existingDllPath}";
                        }
                        else
                        {
                            psi.Environment["WINEDLLPATH"] = wineLibDir;
                        }
                    }
                }
            }

            var normalizedBase = baseDir.TrimEnd(Path.DirectorySeparatorChar);
            const string macOsMarker = ".app/Contents/MacOS";
            var markerIdx = normalizedBase.IndexOf(macOsMarker, StringComparison.OrdinalIgnoreCase);
            if (markerIdx >= 0)
            {
                psi.Environment["BB_LAUNCHER_APP"] = normalizedBase[..(markerIdx + 4)];
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 跳过应用名注入: {ex.Message}");
        }
    }

    private static void DeleteLinkOrEmpty(string path)
    {
        var fi = new FileInfo(path);
        var di = new DirectoryInfo(path);
        if (fi.LinkTarget != null || fi.Exists)
        {
            try { File.Delete(path); }
            catch { /* ignore */ }
        }
        else if (di.LinkTarget != null || di.Exists)
        {
            try { Directory.Delete(path); }
            catch { /* ignore */ }
        }
    }

    private async Task<string?> TryPrepareXboxPreauthAsync(string wineBinary)
    {
        try
        {
            if (PlatformCore.GetMsAccountConfig == null || PlatformCore.OnRefreshAccount == null)
            {
                Console.WriteLine("[wine] 未注册微软账户回调，将以离线模式启动。");
                return null;
            }

            UpdateProgressText?.Invoke("正在刷新微软/Xbox 账号凭证...");
            var accountOld = PlatformCore.GetMsAccountConfig.Invoke();
            if (accountOld == null)
            {
                Console.WriteLine("[wine] 当前未登录微软账号，将以离线模式启动。");
                return null;
            }

            var account = await PlatformCore.OnRefreshAccount.Invoke(accountOld);
            if (account?.AuthResult == null || string.IsNullOrWhiteSpace(account.AuthResult.AccessToken))
            {
                Console.WriteLine("[wine] 微软账号凭证刷新失败，将以离线模式启动。");
                return null;
            }

            UpdateProgressText?.Invoke("正在执行 Xbox Live 预认证...");
            var xbl = new XblAuth();
            if (!xbl.RunPreauth(account.AuthResult.AccessToken))
            {
                Console.WriteLine("[wine] Xbox Live 预认证失败，将以离线模式启动。");
                return null;
            }

            if (!string.IsNullOrWhiteSpace(account.AuthResult.RefreshToken))
            {
                await SetWineGdkRefreshTokenAsync(wineBinary, account.AuthResult.RefreshToken);
            }

            await SetOverlayGamertagAsync(wineBinary, PathsList.DeviceJsonPath);

            return "Z:" + PathsList.DeviceJsonPath.Replace("/", "\\");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] Xbox 预认证跳过（将离线启动）: {ex.Message}");
            return null;
        }
    }

    private static async Task SetWineGdkRefreshTokenAsync(string wineBinary, string refreshToken)
    {
        var psi = new ProcessStartInfo
        {
            FileName = wineBinary,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("reg");
        psi.ArgumentList.Add("add");
        psi.ArgumentList.Add($@"HKLM\{PathsList.WinegdkReg}");
        psi.ArgumentList.Add("/v");
        psi.ArgumentList.Add("RefreshToken");
        psi.ArgumentList.Add("/t");
        psi.ArgumentList.Add("REG_SZ");
        psi.ArgumentList.Add("/d");
        psi.ArgumentList.Add(refreshToken);
        psi.ArgumentList.Add("/f");
        psi.ArgumentList.Add("/reg:64");
        psi.Environment["WINEPREFIX"] = MacrockPaths.PrefixDir;
        psi.Environment["WINEARCH"] = "win64";
        psi.Environment["WINEDEBUG"] = "-all";

        using var proc = Process.Start(psi);
        if (proc != null)
        {
            await proc.WaitForExitAsync();
        }

        var wineserver = Path.Combine(Path.GetDirectoryName(wineBinary)!, "wineserver");
        if (File.Exists(wineserver))
        {
            var wsPsi = new ProcessStartInfo
            {
                FileName = wineserver,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            wsPsi.ArgumentList.Add("-w");
            wsPsi.Environment["WINEPREFIX"] = MacrockPaths.PrefixDir;
            using var ws = Process.Start(wsPsi);
            if (ws != null)
                await ws.WaitForExitAsync();
        }

        Console.WriteLine("[wine] RefreshToken 已写入 Wine 注册表。");
    }

    private static async Task SetOverlayGamertagAsync(string wineBinary, string deviceJsonPath)
    {
        try
        {
            if (!File.Exists(deviceJsonPath))
                return;

            var root = JsonNode.Parse(await File.ReadAllTextAsync(deviceJsonPath));
            var gamertag = root?["xbl_gamertag"]?.GetValue<string>()?.Trim();
            await SetOverlayGamertagValueAsync(wineBinary, gamertag);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 读取设备 Gamertag 失败: {ex.Message}");
        }
    }

    private static async Task SetOverlayGamertagValueAsync(string wineBinary, string? gamertag)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(gamertag))
                return;

            foreach (var keyPath in new[] { @"HKCU\Software\Microsoft\XboxLive", @"HKCU\Software\Microsoft\Xbox\Identity" })
            {
                var psi = new ProcessStartInfo
                {
                    FileName = wineBinary,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };
                psi.ArgumentList.Add("reg");
                psi.ArgumentList.Add("add");
                psi.ArgumentList.Add(keyPath);
                psi.ArgumentList.Add("/v");
                psi.ArgumentList.Add("Gamertag");
                psi.ArgumentList.Add("/t");
                psi.ArgumentList.Add("REG_SZ");
                psi.ArgumentList.Add("/d");
                psi.ArgumentList.Add(gamertag);
                psi.ArgumentList.Add("/f");
                psi.Environment["WINEPREFIX"] = MacrockPaths.PrefixDir;
                psi.Environment["WINEARCH"] = "win64";
                psi.Environment["WINEDEBUG"] = "-all";
                using var proc = Process.Start(psi);
                if (proc != null)
                    await proc.WaitForExitAsync();
            }

            Console.WriteLine($"[wine] Gamertag ({gamertag}) 已写入 Wine 注册表。");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[wine] 写入 Gamertag 到注册表失败: {ex.Message}");
        }
    }

    private static string SanitizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "default";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        return new string(chars);
    }
}
