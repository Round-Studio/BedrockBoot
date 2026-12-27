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
using BedrockBoot.MacOS.Models.Runtime;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Interface.Platform.Game;

namespace BedrockBoot.MacOS.Models.Game;

public class EasyLauncher : ILauncher
{
    public EasyLauncher(VersionConfig options) : base(options)
    {
    }

    public override async Task LaunchGame()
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
                "尚未安装 macrock-engine 运行时，也未检测到系统 Wine (Wine Stable / CrossOver / Homebrew wine)。");
        }

        var exePath = Path.Combine(gameDir, "Minecraft.Windows.exe");
        if (!File.Exists(exePath))
            throw new FileNotFoundException($"游戏目录下未找到 Minecraft.Windows.exe：{gameDir}", exePath);

        if (report.GptkLibDir == null)
            throw new PlatformNotSupportedException(
                "未检测到 Apple Game Porting Toolkit (D3DMetal)。请通过 MACROCK_GPTK_LIB 环境变量指定包含 external/libd3dshared.dylib 的 lib 目录。");

        UpdateProgressText?.Invoke("正在准备 Wine Prefix...");
        var setup = await MacrockEngineManager.PreparePrefixAsync(gameDir, Console.WriteLine);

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

        MacrockEngineManager.ApplyGraphicsEnvironment(
            psi,
            setup,
            report.GptkLibDir,
            report.XodusSocketPresent ? MacrockPaths.DefaultXodusSocket : null);

        UpdateProgressText?.Invoke("正在启动 Minecraft.Windows.exe (macrock-engine)...");
        Console.WriteLine($@"[macrock] 启动命令: {psi.FileName} {winExe} (log: {logFile})");

        var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 macrock-engine Wine 进程。");
        MinecraftProcess = process;
        Launched?.Invoke(process);
        OnGameLaunched?.Invoke(VersionInfo);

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

        await process.WaitForExitAsync();
        await Task.WhenAll(outTask, errTask);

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
        var logFile = Path.Combine(MacrockPaths.LogsDir, $"minecraft-wine-{DateTime.Now:yyyyMMdd-HHmmss}.log");

        var psi = new ProcessStartInfo
        {
            FileName = wineBinary,
            WorkingDirectory = gameDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add(exePath);
        psi.Environment["WINEPREFIX"] = MacrockPaths.PrefixDir;
        psi.Environment["WINEARCH"] = "win64";
        psi.Environment["WINEDEBUG"] = "-all";
        psi.Environment["LC_ALL"] = "en_US.UTF-8";
        psi.Environment["MVK_CONFIG_USE_MTLHEAP"] = "0";
        psi.Environment["WINEDLLOVERRIDES"] = "mscoree,mshtml=;xgameruntime=n";
        psi.Environment["XGAMERUNTIME_LOG_LEVEL"] = "fixme";

        UpdateProgressText?.Invoke($"正在使用系统 Wine 启动 Minecraft.Windows.exe...");
        Console.WriteLine($@"[wine] 启动命令: {wineBinary} {exePath} (log: {logFile})");

        var process = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 Wine 进程。");
        MinecraftProcess = process;
        Launched?.Invoke(process);
        OnGameLaunched?.Invoke(VersionInfo);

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

        await process.WaitForExitAsync();
        await Task.WhenAll(outTask, errTask);

        OnGameExited?.Invoke(VersionInfo);
        LaunchCompleted?.Invoke();
    }
}
