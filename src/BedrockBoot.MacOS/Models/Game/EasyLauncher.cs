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

        var overlayDir = PrepareWritableOverlay(gameDir);
        var dosDevicesDir = Path.Combine(MacrockPaths.PrefixDir, "dosdevices");
        Directory.CreateDirectory(dosDevicesDir);
        var driveLink = Path.Combine(dosDevicesDir, "g:");
        DeleteLinkOrEmpty(driveLink);
        Directory.CreateSymbolicLink(driveLink, overlayDir);

        var gnutlsCfg = Path.Combine(MacrockPaths.RootDir, "gnutls-no-tls13.cfg");
        if (!File.Exists(gnutlsCfg))
        {
            File.WriteAllText(gnutlsCfg, "[priorities]\nSYSTEM = NORMAL:-VERS-TLS1.3:%COMPAT\n");
        }

        var logFile = Path.Combine(MacrockPaths.LogsDir, $"minecraft-wine-{DateTime.Now:yyyyMMdd-HHmmss}.log");
        const string winExe = @"G:\Minecraft.Windows.exe";

        var dxvkDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RoundStudio", "BedrockBoot2", "DXVK");
        Directory.CreateDirectory(dxvkDir);
        var dxvkConf = Path.Combine(dxvkDir, "dxvk-custom.conf");
        if (!File.Exists(dxvkConf))
        {
            File.WriteAllText(dxvkConf,
                "dxgi.syncInterval = 1\n" +
                "d3d11.maxFrameLatency = 1\n" +
                "dxvk.enableAsync = False\n" +
                "d3d11.constantBufferRangeCheck = True\n" +
                "d3d11.invariantPosition = True\n");
        }

        var psi = new ProcessStartInfo
        {
            FileName = wineBinary,
            WorkingDirectory = overlayDir,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add(winExe);
        psi.Environment["WINEPREFIX"] = MacrockPaths.PrefixDir;
        psi.Environment["WINEARCH"] = "win64";
        psi.Environment["WINEDEBUG"] = "-all";
        psi.Environment["LC_ALL"] = "en_US.UTF-8";
        psi.Environment["GNUTLS_SYSTEM_PRIORITY_FILE"] = gnutlsCfg;
        psi.Environment["MVK_CONFIG_USE_MTLHEAP"] = "0";
        psi.Environment["MVK_CONFIG_USE_METAL_ARGUMENT_BUFFERS"] = "0";
        psi.Environment["MVK_CONFIG_FULL_IMAGE_VIEW_SWIZZLE"] = "1";
        psi.Environment["DXVK_ASYNC"] = "0";
        psi.Environment["DXVK_LOG_LEVEL"] = "warn";
        psi.Environment["DXVK_CONFIG_FILE"] = dxvkConf;
        psi.Environment["WINEDLLOVERRIDES"] = "mscoree,mshtml=,amd_ags_x64=;xgameruntime=n,b;d3d10core,d3d11=n,b;dxgi=b";

        UpdateProgressText?.Invoke($"正在使用系统 Wine + DXVK 启动 Minecraft.Windows.exe...");
        Console.WriteLine($@"[wine] 启动命令: {wineBinary} {winExe} (overlay: {overlayDir}, log: {logFile})");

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

    // 1,536-byte PE32+ x86-64 no-op DLL exporting DllMain (mov eax, 1; ret) to avoid
    // PreLoad.NET.dll deadlocking Wine's ntdll loader_section on macOS.
    private const string PreLoadNoOpStubBase64 =
        "TVoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAABQRQAAZIYCAAAAAAAAAAAAAAAAAPAAIiALAg4AAAIAAAACAAAAAAAAABAAAAAQAAAAAACAAQAAAAAQAAAAAgAABgAAAAAAAAAGAAAAAAAAAAAwAAAAAgAAAAAAAAMAYAEAABAAAAAAAAAQAAAAAAAAAAAQAAAAAAAAEAAAAAAAAAAAAAAQAAAAACAAAFoAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAudGV4dAAAAAYAAAAAEAAAAAIAAAACAAAAAAAAAAAAAAAAAAAgAABgLnJkYXRhAABaAAAAACAAAAACAAAABAAAAAAAAAAAAAAAAAAAQAAAQAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAC4AQAAAMMAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAADogAAABAAAAAQAAAAEAAAAoIAAALCAAADAgAAAAEAAASiAAAAAAAAAAAAAAAABQcmVMb2FkLk5FVC5kbGwARGxsTWFpbgAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";

    private static string PrepareWritableOverlay(string gameDir)
    {
        var rawName = Path.GetFileName(gameDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        var overlayDir = Path.Combine(MacrockPaths.RootDir, $"game_overlay_{SanitizeName(rawName)}");
        Directory.CreateDirectory(overlayDir);

        foreach (var entry in Directory.EnumerateFileSystemEntries(gameDir))
        {
            var name = Path.GetFileName(entry);
            var dest = Path.Combine(overlayDir, name);
            var isDir = Directory.Exists(entry);

            if (string.Equals(name, "PreLoad.NET.dll", StringComparison.OrdinalIgnoreCase))
            {
                var stubBytes = Convert.FromBase64String(PreLoadNoOpStubBase64);
                var existing = new FileInfo(dest);
                if (existing.LinkTarget != null)
                {
                    File.Delete(dest);
                    File.WriteAllBytes(dest, stubBytes);
                }
                else if (!existing.Exists || existing.Length != stubBytes.Length)
                {
                    File.WriteAllBytes(dest, stubBytes);
                }
                continue;
            }

            FileSystemInfo destInfo = isDir ? new DirectoryInfo(dest) : new FileInfo(dest);
            if (destInfo.Exists && destInfo.LinkTarget == null)
                continue;

            if (destInfo.LinkTarget != null)
            {
                if (string.Equals(destInfo.LinkTarget, entry, StringComparison.Ordinal))
                    continue;
                DeleteLinkOrEmpty(dest);
            }

            if (isDir)
                Directory.CreateSymbolicLink(dest, entry);
            else
                File.CreateSymbolicLink(dest, entry);
        }

        return overlayDir;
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

    private static string SanitizeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "default";
        var invalid = Path.GetInvalidFileNameChars();
        var chars = name.Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) ? '_' : c).ToArray();
        return new string(chars);
    }
}
