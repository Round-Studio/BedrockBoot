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
using System.IO.Compression;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.MacOS.Models.Runtime;

public sealed record MacOSEnvStatus(
    bool WineInstalled,
    string? WineBinaryPath,
    bool PrefixReady,
    bool DxvkInstalled,
    bool XGameRuntimeInstalled,
    bool ConfigReady,
    bool XodusInstalled = false)
{
    public bool IsReady =>
        WineInstalled && PrefixReady && DxvkInstalled && XGameRuntimeInstalled && ConfigReady;
}

public static class MacOSWineInstaller
{
    public const string WineStagingUrl =
        "https://github.com/Gcenx/macOS_Wine_builds/releases/download/11.23/wine-staging-11.23-macos-x64.tar.xz";

    public const string DxvkMacOsUrl =
        "https://github.com/Gcenx/DXVK-macOS/releases/download/v1.10.3-20230507/dxvk-macOS-async-v1.10.3-20230507.tar.gz";

    public const string XodusBundleUrl =
        "https://github.com/Round-Studio/BedrockBoot.Mac/releases/download/xodus-v1.0.0/xodus-macos-v1.0.0.zip";

    public const string ProtonGdkXUserUrl =
        "https://github.com/RoundMCDev/ProtonGDK-Release/releases/download/Release10-32/GDK-Proton-xuser.tar.gz";

    public static string AppDataRoot => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "RoundStudio", "BedrockBoot2");

    public static string WineDir => Path.Combine(AppDataRoot, "Wine");

    public static string BundledWineBinary =>
        Path.Combine(WineDir, "Wine Staging.app", "Contents", "Resources", "wine", "bin", "wine");

    public static string DxvkConfPath => Path.Combine(AppDataRoot, "DXVK", "dxvk-custom.conf");
    public static string Sys32Dir => Path.Combine(MacrockPaths.PrefixDir, "drive_c", "windows", "system32");
    public static string XGameRuntimeFlavorPath => Path.Combine(Sys32Dir, ".xgameruntime-flavor");

    public static bool IsMacrockXGameRuntimeInstalled =>
        File.Exists(Path.Combine(Sys32Dir, "xgameruntime.dll")) &&
        File.Exists(XGameRuntimeFlavorPath) &&
        string.Equals(File.ReadAllText(XGameRuntimeFlavorPath).Trim(), "macrock-xodus",
            StringComparison.OrdinalIgnoreCase);

    private static readonly byte[] GdkGsVerOriginal = [0x81, 0xfb, 0x67, 0x18, 0x00, 0x00, 0x76, 0xca];
    private static readonly byte[] GdkGsVerPatched = [0x81, 0xfb, 0xff, 0x7f, 0x00, 0x00, 0x76, 0xca];
    private static readonly byte[] GdkGsVerTargetBytes = [0xff, 0x7f, 0x00, 0x00];
    private const int GdkGsVerCheckOffset = 0x38c1;
    private const int GdkGsVerImmOffset = 0x38c3;

    public static MacOSEnvStatus CheckStatus()
    {
        var wineBin = MacrockPaths.FindSystemWineBinary();
        var prefixReady =
            File.Exists(Path.Combine(MacrockPaths.PrefixDir, "system.reg")) &&
            File.Exists(Path.Combine(MacrockPaths.PrefixDir, "user.reg"));

        var d3d11 = Path.Combine(Sys32Dir, "d3d11.dll");
        var d3d10core = Path.Combine(Sys32Dir, "d3d10core.dll");
        var dxvkInstalled =
            File.Exists(d3d11) &&
            File.Exists(d3d10core) &&
            new FileInfo(d3d11).Length > 500_000;

        var xgrInstalled =
            IsMacrockXGameRuntimeInstalled ||
            (File.Exists(Path.Combine(Sys32Dir, "xgameruntime.dll")) &&
             File.Exists(Path.Combine(Sys32Dir, "xgameruntime.dll.threading")));

        var configReady = File.Exists(DxvkConfPath);
        var xodusInstalled = XodusServiceManager.IsInstalled && IsMacrockXGameRuntimeInstalled;

        return new MacOSEnvStatus(
            wineBin != null,
            wineBin,
            prefixReady,
            dxvkInstalled,
            xgrInstalled,
            configReady,
            xodusInstalled);
    }

    public static async Task SetupAllAsync(
        Action<string, double, string>? onProgress = null,
        bool forceReinstall = false,
        CancellationToken token = default)
    {
        var status = CheckStatus();

        // 1. Wine Staging 11.23
        if (forceReinstall || !status.WineInstalled)
        {
            onProgress?.Invoke("wine", 0, "连接中...");
            Directory.CreateDirectory(WineDir);
            var appPath = Path.Combine(WineDir, "Wine Staging.app");
            if (forceReinstall && Directory.Exists(appPath))
                Directory.Delete(appPath, recursive: true);

            await DownloadAndExtractTarAsync(
                WineStagingUrl,
                ["-xJf", "-", "-C", WineDir],
                "wine",
                onProgress,
                token);

            if (Directory.Exists(appPath))
            {
                onProgress?.Invoke("wine", 99, "99% · 清理隔离标记...");
                try
                {
                    await RunProcessAsync("/usr/bin/xattr", ["-dr", "com.apple.quarantine", appPath], token,
                        ignoreExitCode: true);
                }
                catch
                {
                    // best effort
                }
            }

            if (MacrockPaths.FindSystemWineBinary() == null)
                throw new FileNotFoundException($"解压后未找到 Wine 可执行文件：{BundledWineBinary}");

            onProgress?.Invoke("wine", 100, "已完成");
        }
        else
        {
            onProgress?.Invoke("wine", 100, "已就绪");
        }

        var wineBin = MacrockPaths.FindSystemWineBinary()
            ?? throw new InvalidOperationException("未找到可用的 Wine 可执行文件。");
        var wineserverBin = Path.Combine(Path.GetDirectoryName(wineBin)!, "wineserver");

        // 2. Wine Prefix (win64)
        status = CheckStatus();
        if (forceReinstall || !status.PrefixReady)
        {
            onProgress?.Invoke("prefix", 20, "正在初始化 64 位 Wine Prefix...");
            Directory.CreateDirectory(MacrockPaths.PrefixDir);
            await RunWineAsync(wineBin, wineserverBin, ["wineboot", "-u"], token);
            onProgress?.Invoke("prefix", 100, "已完成");
        }
        else
        {
            onProgress?.Invoke("prefix", 100, "已就绪");
        }

        Directory.CreateDirectory(Sys32Dir);

        // 3. DXVK-macOS (d3d11 + d3d10core only, keep Wine builtin dxgi)
        status = CheckStatus();
        if (forceReinstall || !status.DxvkInstalled)
        {
            onProgress?.Invoke("dxvk", 0, "连接中...");
            var tmpDxvk = Path.Combine(MacrockPaths.RootDir, "tmp_dxvk");
            try
            {
                if (Directory.Exists(tmpDxvk)) Directory.Delete(tmpDxvk, recursive: true);
                Directory.CreateDirectory(tmpDxvk);

                await DownloadAndExtractTarAsync(
                    DxvkMacOsUrl,
                    ["-xzf", "-", "-C", tmpDxvk],
                    "dxvk",
                    onProgress,
                    token);

                var d3d11Src = FindFileInSubdir(tmpDxvk, "x64", "d3d11.dll")
                    ?? throw new FileNotFoundException("DXVK 压缩包中未找到 x64/d3d11.dll");
                var d3d10Src = FindFileInSubdir(tmpDxvk, "x64", "d3d10core.dll")
                    ?? throw new FileNotFoundException("DXVK 压缩包中未找到 x64/d3d10core.dll");

                File.Copy(d3d11Src, Path.Combine(Sys32Dir, "d3d11.dll"), overwrite: true);
                File.Copy(d3d10Src, Path.Combine(Sys32Dir, "d3d10core.dll"), overwrite: true);
            }
            finally
            {
                TryDeleteDirectory(tmpDxvk);
            }

            onProgress?.Invoke("dxvk", 100, "已完成");
        }
        else
        {
            onProgress?.Invoke("dxvk", 100, "已就绪");
        }

        // 4. WineGDK Runtime (prefer local bundle, otherwise auto-download Xodus Release)
        status = CheckStatus();
        if (forceReinstall || !status.XodusInstalled)
        {
            onProgress?.Invoke("xodus", 5, "正在检查本地 Xodus 联机认证组件...");
            if (await XodusServiceManager.TryInstallFromBundleAsync(token))
            {
                onProgress?.Invoke("xgameruntime", 100, "已就绪（macrock-xodus）");
                onProgress?.Invoke("xodus", 100, "已完成（已从本地包安装）");
            }
            else
            {
                onProgress?.Invoke("xodus", 0, "连接中...");
                await DownloadAndInstallXodusAsync(onProgress, token);
                onProgress?.Invoke("xgameruntime", 100, "已就绪（macrock-xodus）");
                onProgress?.Invoke("xodus", 100, "已完成");
            }
        }
        else
        {
            onProgress?.Invoke("xodus", 100, "已就绪");
        }

        status = CheckStatus();
        if (forceReinstall && !status.XodusInstalled || !status.XGameRuntimeInstalled)
        {
            onProgress?.Invoke("xgameruntime", 0, "连接中...");
            var tmpXgr = Path.Combine(MacrockPaths.RootDir, "tmp_xgr");
            try
            {
                if (Directory.Exists(tmpXgr)) Directory.Delete(tmpXgr, recursive: true);
                Directory.CreateDirectory(tmpXgr);

                await DownloadAndExtractTarAsync(
                    ProtonGdkXUserUrl,
                    ["-xzf", "-", "-C", tmpXgr, "*xgameruntime*"],
                    "xgameruntime",
                    onProgress,
                    token);

                var xgrDllSrc = FindFileInSubdir(tmpXgr, "x86_64-windows", "xgameruntime.dll")
                    ?? throw new FileNotFoundException("GDK-Proton-xuser 中未找到 x86_64-windows/xgameruntime.dll");
                var xgrThrSrc = FindFileInSubdir(tmpXgr, "x86_64-windows", "xgameruntime.dll.threading")
                    ?? throw new FileNotFoundException("GDK-Proton-xuser 中未找到 x86_64-windows/xgameruntime.dll.threading");

                var xgrDst = Path.Combine(Sys32Dir, "xgameruntime.dll");
                var xgrThrDst = Path.Combine(Sys32Dir, "xgameruntime.dll.threading");
                File.Copy(xgrDllSrc, xgrDst, overwrite: true);
                File.Copy(xgrThrSrc, xgrThrDst, overwrite: true);

                onProgress?.Invoke("xgameruntime", 85, "正在应用 GamingServices 版本兼容补丁...");
                PatchXGameRuntimeGsVersion(xgrDst);
            }
            finally
            {
                TryDeleteDirectory(tmpXgr);
            }

            onProgress?.Invoke("xgameruntime", 100, "已完成");
        }
        else
        {
            if (!IsMacrockXGameRuntimeInstalled)
            {
                // Ensure existing GDK-Proton-xuser xgameruntime.dll has the version check patch applied if it matches the known stock bytes.
                var xgrDst = Path.Combine(Sys32Dir, "xgameruntime.dll");
                TryPatchXGameRuntimeGsVersionIfMatched(xgrDst);
            }
            onProgress?.Invoke("xgameruntime", 100, "已就绪");
        }

        // 5. Registry, GnuTLS and DXVK config (always ensure)
        onProgress?.Invoke("config", 30, "正在写入注册表与图形配置...");
        Directory.CreateDirectory(MacrockPaths.RootDir);
        Directory.CreateDirectory(Path.GetDirectoryName(DxvkConfPath)!);

        var tempRegPath = Path.Combine(MacrockPaths.RootDir, "macos-env-setup.reg");
        try
        {
            await File.WriteAllTextAsync(tempRegPath, BuildRegistryContent(), token);
            var winRegPath = "Z:" + tempRegPath.Replace('/', '\\');
            await RunWineAsync(wineBin, wineserverBin, ["reg", "import", winRegPath], token);
        }
        finally
        {
            if (File.Exists(tempRegPath))
            {
                try { File.Delete(tempRegPath); }
                catch { /* ignore */ }
            }
        }

        var legacyGnutlsCfg = Path.Combine(MacrockPaths.RootDir, "gnutls-no-tls13.cfg");
        if (File.Exists(legacyGnutlsCfg))
        {
            try { File.Delete(legacyGnutlsCfg); }
            catch { /* ignore */ }
        }

        await File.WriteAllTextAsync(
            DxvkConfPath,
            "dxgi.syncInterval = 1\n" +
            "dxgi.numBackBuffers = 3\n" +
            "d3d11.maxFrameLatency = 2\n" +
            "dxvk.enableAsync = False\n" +
            "d3d11.constantBufferRangeCheck = True\n" +
            "d3d11.invariantPosition = True\n",
            token);

        onProgress?.Invoke("config", 100, "已完成");
    }

    public static async Task InstallMacrockXGameRuntimeAsync(
        Action<string, double, string>? onProgress = null,
        CancellationToken token = default)
    {
        var tmpDir = Path.Combine(MacrockPaths.RootDir, "tmp_macrock_xgr");
        try
        {
            if (Directory.Exists(tmpDir))
                Directory.Delete(tmpDir, recursive: true);
            Directory.CreateDirectory(tmpDir);
            Directory.CreateDirectory(Sys32Dir);

            var aarPath = Path.Combine(tmpDir, $"macrock-engine-{MacrockPaths.MacrockEngineVersion}.aar");
            onProgress?.Invoke("xgameruntime", 15, "正在下载 macrock-engine xgameruntime.dll...");
            await RunProcessAsync(
                "/usr/bin/curl",
                ["-fSL", MacrockPaths.MacrockEngineArchiveUrl, "-o", aarPath],
                token);

            onProgress?.Invoke("xgameruntime", 60, "正在解压 macrock-engine 运行时...");
            var extractDir = Path.Combine(tmpDir, "extract");
            Directory.CreateDirectory(extractDir);
            await RunProcessAsync("/usr/bin/aa", ["extract", "-i", aarPath, "-d", extractDir], token);

            var xgrSrc = FindFileInSubdir(extractDir, "x86_64-windows", "xgameruntime.dll")
                ?? throw new FileNotFoundException("macrock-engine 压缩包中未找到 x86_64-windows/xgameruntime.dll");

            File.Copy(xgrSrc, Path.Combine(Sys32Dir, "xgameruntime.dll"), overwrite: true);
            var threadingDst = Path.Combine(Sys32Dir, "xgameruntime.dll.threading");
            if (File.Exists(threadingDst))
            {
                try { File.Delete(threadingDst); }
                catch { /* ignore */ }
            }

            await File.WriteAllTextAsync(XGameRuntimeFlavorPath, "macrock-xodus", token);
            onProgress?.Invoke("xgameruntime", 100, "已完成（macrock-xodus）");
        }
        finally
        {
            TryDeleteDirectory(tmpDir);
        }
    }

    private static string BuildRegistryContent() =>
        """
        Windows Registry Editor Version 5.00

        [HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsRuntime\ActivatableClassId\Microsoft.Windows.Storage.Pickers.FileOpenPicker]
        "DllPath"="G:\\Microsoft.WindowsAppRuntime.dll"
        "ActivationType"=dword:00000000
        "Threading"=dword:00000000

        [HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsRuntime\ActivatableClassId\Microsoft.Windows.Storage.Pickers.FileSavePicker]
        "DllPath"="G:\\Microsoft.WindowsAppRuntime.dll"
        "ActivationType"=dword:00000000
        "Threading"=dword:00000000

        [HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsRuntime\ActivatableClassId\Microsoft.Windows.Storage.Pickers.FolderPicker]
        "DllPath"="G:\\Microsoft.WindowsAppRuntime.dll"
        "ActivationType"=dword:00000000
        "Threading"=dword:00000000

        [HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsRuntime\ActivatableClassId\Microsoft.Windows.ApplicationModel.Resources.ResourceManager]
        "DllPath"="G:\\Microsoft.Windows.ApplicationModel.Resources.dll"
        "ActivationType"=dword:00000000
        "Threading"=dword:00000000

        [HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsRuntime\ActivatableClassId\Microsoft.Windows.ApplicationModel.Resources.ResourceLoader]
        "DllPath"="G:\\Microsoft.Windows.ApplicationModel.Resources.dll"
        "ActivationType"=dword:00000000
        "Threading"=dword:00000000

        [HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsRuntime\ActivatableClassId\Microsoft.Windows.ApplicationModel.Resources.ResourceCandidate]
        "DllPath"="G:\\Microsoft.Windows.ApplicationModel.Resources.dll"
        "ActivationType"=dword:00000000
        "Threading"=dword:00000000

        [HKEY_LOCAL_MACHINE\Software\Microsoft\WindowsRuntime\ActivatableClassId\Microsoft.Windows.ApplicationModel.Resources.KnownResourceQualifierName]
        "DllPath"="G:\\Microsoft.Windows.ApplicationModel.Resources.dll"
        "ActivationType"=dword:00000000
        "Threading"=dword:00000000

        [HKEY_LOCAL_MACHINE\Software\Microsoft\Windows NT\CurrentVersion\OEM]
        "ConsoleMode"=dword:00000008

        [HKEY_LOCAL_MACHINE\Software\Microsoft\Windows\CurrentVersion\Internet Settings\WinHttp]
        "DefaultSecureProtocols"=dword:00000a00

        [HKEY_LOCAL_MACHINE\Software\Microsoft\GamingServices]
        "IgnoreVersionMismatch"=dword:00000001

        [HKEY_LOCAL_MACHINE\System\CurrentControlSet\Services\GameInputRedistService]
        "Start"=dword:00000004

        [HKEY_CURRENT_USER\Software\Wine\Mac Driver]
        "RetinaMode"="Y"

        [HKEY_LOCAL_MACHINE\Software\Microsoft\Windows NT\CurrentVersion\FontSubstitutes]
        "Microsoft YaHei UI"="STHeiti"
        "Microsoft YaHei"="STHeiti"
        "Segoe UI"="STHeiti"

        [HKEY_CURRENT_USER\Software\Wine\DllOverrides]
        "amd_ags_x64"=""

        [HKEY_CURRENT_USER\Environment]
        "MICROSOFT_WINDOWSAPPRUNTIME_BOOTSTRAP_INITIALIZE_SHOWUI"="0"
        "MICROSOFT_WINDOWSAPPRUNTIME_BOOTSTRAP_INITIALIZE_FAILFAST"="0"
        "MICROSOFT_WINDOWSAPPRUNTIME_DEPLOYMENT_INITIALIZE_ONERRORSHOWUI"="0"
        """;

    private static void PatchXGameRuntimeGsVersion(string dllPath)
    {
        var data = File.ReadAllBytes(dllPath);
        if (data.Length < GdkGsVerCheckOffset + GdkGsVerOriginal.Length)
            throw new InvalidDataException("xgameruntime.dll 文件长度异常，无法应用版本兼容补丁。");

        var slice = data.AsSpan(GdkGsVerCheckOffset, GdkGsVerOriginal.Length);
        if (slice.SequenceEqual(GdkGsVerPatched))
            return;

        if (!slice.SequenceEqual(GdkGsVerOriginal))
            throw new InvalidDataException(
                $"xgameruntime.dll 偏移 0x{GdkGsVerCheckOffset:x} 字节不匹配：{Convert.ToHexString(slice)}");

        GdkGsVerTargetBytes.CopyTo(data.AsSpan(GdkGsVerImmOffset, GdkGsVerTargetBytes.Length));
        File.WriteAllBytes(dllPath, data);
    }

    private static void TryPatchXGameRuntimeGsVersionIfMatched(string dllPath)
    {
        if (!File.Exists(dllPath)) return;
        try
        {
            var data = File.ReadAllBytes(dllPath);
            if (data.Length < GdkGsVerCheckOffset + GdkGsVerOriginal.Length) return;
            var slice = data.AsSpan(GdkGsVerCheckOffset, GdkGsVerOriginal.Length);
            if (!slice.SequenceEqual(GdkGsVerOriginal)) return;
            GdkGsVerTargetBytes.CopyTo(data.AsSpan(GdkGsVerImmOffset, GdkGsVerTargetBytes.Length));
            File.WriteAllBytes(dllPath, data);
        }
        catch
        {
            // ignore if read-only or unexpected
        }
    }

    private static string? FindFileInSubdir(string rootDir, string parentDirName, string fileName)
    {
        foreach (var path in Directory.EnumerateFiles(rootDir, fileName, SearchOption.AllDirectories))
        {
            var parent = Path.GetFileName(Path.GetDirectoryName(path));
            if (string.Equals(parent, parentDirName, StringComparison.OrdinalIgnoreCase))
                return path;
        }
        return null;
    }

    internal static async Task DownloadAndInstallXodusAsync(
        Action<string, double, string>? onProgress,
        CancellationToken token)
    {
        Directory.CreateDirectory(MacrockPaths.RootDir);
        var zipPath = Path.Combine(MacrockPaths.RootDir, $".tmp-xodus-{Guid.NewGuid():N}.zip");
        var extractDir = Path.Combine(MacrockPaths.RootDir, $".tmp-xodus-extract-{Guid.NewGuid():N}");
        try
        {
            await DownloadWithProgressAsync(XodusBundleUrl, zipPath, "xodus", onProgress, token);
            onProgress?.Invoke("xodus", 92, "92% · 正在解压安装...");
            ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);
            await XodusServiceManager.InstallFromDirectoryAsync(extractDir, token);
        }
        finally
        {
            if (File.Exists(zipPath))
            {
                try { File.Delete(zipPath); }
                catch { /* ignore */ }
            }
            TryDeleteDirectory(extractDir);
        }
    }

    private static async Task DownloadAndExtractTarAsync(
        string url,
        string[] tarArgs,
        string stepKey,
        Action<string, double, string>? onProgress,
        CancellationToken token)
    {
        Directory.CreateDirectory(MacrockPaths.RootDir);
        var archivePath = Path.Combine(MacrockPaths.RootDir, $".tmp-{stepKey}-{Guid.NewGuid():N}.archive");
        try
        {
            await DownloadWithProgressAsync(url, archivePath, stepKey, onProgress, token);
            onProgress?.Invoke(stepKey, 92, "92% · 正在解压...");
            var resolvedArgs = tarArgs.Select(a => a == "-" ? archivePath : a).ToArray();
            await RunProcessAsync("/usr/bin/tar", resolvedArgs, token);
        }
        finally
        {
            if (File.Exists(archivePath))
            {
                try { File.Delete(archivePath); }
                catch { /* ignore */ }
            }
        }
    }

    private static async Task DownloadWithProgressAsync(
        string url,
        string savePath,
        string stepKey,
        Action<string, double, string>? onProgress,
        CancellationToken token)
    {
        var sw = Stopwatch.StartNew();
        long lastTickMs = 0;
        long lastBytes = 0;
        double smoothedSpeed = 0;

        var downloader = new GithubFilesDownloader(maxConcurrency: 4);
        var progress = new Progress<DownloadProgress>(p =>
        {
            var nowMs = sw.ElapsedMilliseconds;
            if (p.TotalBytes > 0)
            {
                if (nowMs - lastTickMs < 150 && p.DownloadedBytes < p.TotalBytes)
                    return;

                // MultiThreadDownloader/SingleThreadDownloader may leave BytesPerSecond as 0.
                var speed = p.BytesPerSecond;
                if (speed <= 0)
                {
                    var dtSec = (nowMs - lastTickMs) / 1000.0;
                    if (dtSec > 0 && p.DownloadedBytes >= lastBytes)
                    {
                        var instant = (p.DownloadedBytes - lastBytes) / dtSec;
                        smoothedSpeed = smoothedSpeed <= 0 ? instant : smoothedSpeed * 0.65 + instant * 0.35;
                    }
                    speed = smoothedSpeed;
                }
                else
                {
                    smoothedSpeed = speed;
                }

                lastBytes = p.DownloadedBytes;
                lastTickMs = nowMs;

                var pct = Math.Clamp(p.DownloadedBytes * 90.0 / p.TotalBytes, 0, 90);
                onProgress?.Invoke(
                    stepKey,
                    pct,
                    $"{pct:F0}% · {FormatSize(p.DownloadedBytes)}/{FormatSize(p.TotalBytes)} · {FormatSpeed(speed)}");
            }
            else if (!string.IsNullOrWhiteSpace(p.Message))
            {
                onProgress?.Invoke(stepKey, 0, p.Message);
            }
        });

        var ok = await downloader.DownloadAsync(url, savePath, progress, token);
        if (!ok)
        {
            token.ThrowIfCancellationRequested();
            throw new IOException($"下载失败：{url}");
        }
    }

    private static string FormatSize(long bytes) =>
        bytes >= 1024 * 1024
            ? $"{bytes / (1024.0 * 1024.0):F1} MB"
            : $"{bytes / 1024.0:F0} KB";

    private static string FormatSpeed(double bytesPerSec) =>
        bytesPerSec >= 1024 * 1024
            ? $"{bytesPerSec / (1024.0 * 1024.0):F1} MB/s"
            : $"{bytesPerSec / 1024.0:F0} KB/s";

    private static void TryDeleteDirectory(string path)
    {
        if (!Directory.Exists(path)) return;
        try { Directory.Delete(path, recursive: true); }
        catch { /* ignore */ }
    }

    // 游戏附带的 GameInput 安装器会把服务改回按需启动。Wine 缺少该服务使用的
    // NtQueryWnfStateData，恢复初次配置的 Start=4 即可，保留 GameInputRedist.dll。
    internal static async Task EnsureGameInputServiceDisabledAsync(string wineBin)
    {
        var registry = Path.Combine(MacrockPaths.PrefixDir, "system.reg");
        if (!File.Exists(registry) || !NeedsGameInputRepair(File.ReadLines(registry)))
            return;

        // 只通过 Wine 更新当前前缀中的这一项，不直接改写 system.reg，也不等待其他游戏退出。
        await RunWineAsync(wineBin, null,
            ["reg", "add", @"HKLM\System\CurrentControlSet\Services\GameInputRedistService",
                "/v", "Start", "/t", "REG_DWORD", "/d", "4", "/f"], CancellationToken.None);
    }

    private static bool NeedsGameInputRepair(IEnumerable<string> lines)
    {
        const string section = @"[System\\ControlSet001\\Services\\GameInputRedistService]";
        const string start = "\"Start\"=dword:";
        var inService = false;
        foreach (var line in lines)
        {
            if (line.StartsWith('['))
                inService = line.StartsWith(section, StringComparison.OrdinalIgnoreCase);
            else if (inService && line.StartsWith(start, StringComparison.OrdinalIgnoreCase))
                return uint.TryParse(line.AsSpan(start.Length), System.Globalization.NumberStyles.HexNumber,
                    System.Globalization.CultureInfo.InvariantCulture, out var mode) && mode < 4;
        }
        return false;
    }

    private static async Task RunWineAsync(
        string wineBin,
        string? wineserverBin,
        string[] args,
        CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = wineBin,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        psi.Environment["WINEPREFIX"] = MacrockPaths.PrefixDir;
        psi.Environment["WINEARCH"] = "win64";
        psi.Environment["WINEDEBUG"] = "-all";
        psi.Environment["LC_ALL"] = "en_US.UTF-8";
        psi.Environment["WINEDLLOVERRIDES"] = "mscoree,mshtml=";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 wine 进程。");
        var outTask = proc.StandardOutput.ReadToEndAsync(token);
        var errTask = proc.StandardError.ReadToEndAsync(token);
        await proc.WaitForExitAsync(token);
        var err = await errTask;
        _ = await outTask;

        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"wine {string.Join(' ', args)} 失败 (exit {proc.ExitCode}): {err}");

        if (File.Exists(wineserverBin))
        {
            await RunProcessAsync(wineserverBin, ["-w"], token, env =>
            {
                env["WINEPREFIX"] = MacrockPaths.PrefixDir;
            }, ignoreExitCode: true);
        }
    }

    private static async Task RunProcessAsync(
        string fileName,
        string[] args,
        CancellationToken token,
        Action<IDictionary<string, string?>>? configureEnv = null,
        bool ignoreExitCode = false)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        configureEnv?.Invoke(psi.Environment);

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException($"无法启动 {fileName}");
        var outTask = proc.StandardOutput.ReadToEndAsync(token);
        var errTask = proc.StandardError.ReadToEndAsync(token);
        await proc.WaitForExitAsync(token);
        var err = await errTask;
        _ = await outTask;

        if (!ignoreExitCode && proc.ExitCode != 0)
            throw new InvalidOperationException($"{fileName} 退出码 {proc.ExitCode}: {err.Trim()}");
    }
}
