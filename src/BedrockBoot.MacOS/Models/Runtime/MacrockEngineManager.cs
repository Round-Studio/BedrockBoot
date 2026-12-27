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
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BedrockBoot.MacOS.Models.Runtime;

public sealed record MacrockIndexInfo(
    [property: JsonPropertyName("schema")] int Schema,
    [property: JsonPropertyName("version")] string Version,
    [property: JsonPropertyName("service_protocol")] int ServiceProtocol,
    [property: JsonPropertyName("bundle")] MacrockBundleAsset Bundle,
    [property: JsonPropertyName("helper")] MacrockHelperAsset? Helper);

public sealed record MacrockBundleAsset(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("size")] long Size,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("path")] string Path);

public sealed record MacrockHelperAsset(
    [property: JsonPropertyName("file")] string File,
    [property: JsonPropertyName("arch")] string Arch);

public sealed record MacrockPrefixSetup(
    [property: JsonPropertyName("schema")] int Schema,
    [property: JsonPropertyName("revision")] int Revision,
    [property: JsonPropertyName("dll_overrides")] string DllOverrides,
    [property: JsonPropertyName("game_drive")] string GameDrive,
    [property: JsonPropertyName("steps")] List<MacrockPrefixStep> Steps);

public sealed record MacrockPrefixStep(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("copy")] string? Copy,
    [property: JsonPropertyName("to")] string? To,
    [property: JsonPropertyName("reg")] string? Reg);

public sealed record MacrockEnvironmentReport(
    bool RuntimeInstalled,
    string Architecture,
    string OsVersion,
    string? GptkLibDir,
    bool XodusSocketPresent,
    IReadOnlyList<string> Warnings);

public static class MacrockEngineManager
{
    private const string PrefixStateFileName = ".macrock-engine.json";

    public static bool IsInstalled() =>
        File.Exists(MacrockPaths.WineBinary) &&
        File.Exists(MacrockPaths.WineServerBinary) &&
        File.Exists(MacrockPaths.SetupJsonPath);

    public static MacrockEnvironmentReport CheckEnvironment()
    {
        var warnings = new List<string>();
        var arch = RuntimeInformation.OSArchitecture.ToString();
        var osVersion = Environment.OSVersion.VersionString;
        var runtimeInstalled = IsInstalled();
        var gptkLibDir = MacrockPaths.FindGptkLibDir();
        var xodusPresent = File.Exists(MacrockPaths.DefaultXodusSocket);

        if (!runtimeInstalled)
            warnings.Add($"未安装 macrock-engine 运行时（预期位置：{MacrockPaths.ActiveBundleLink}）。");

        if (RuntimeInformation.OSArchitecture != Architecture.Arm64)
            warnings.Add($"当前系统架构为 {arch}。macrock-engine 官方发行版针对 Apple Silicon (arm64 + Rosetta 2)，x86_64 下 D3DMetal 与预编译 arm64 版 xodus-service 均无法直接使用。");

        if (gptkLibDir == null)
            warnings.Add("未检测到 Apple Game Porting Toolkit (D3DMetal) 的 external/libd3dshared.dylib，可通过环境变量 MACROCK_GPTK_LIB 指定。");

        if (!xodusPresent)
            warnings.Add($"未检测到运行中的 xodus-service socket（{MacrockPaths.DefaultXodusSocket}），Xbox Live 登录与商店功能将不可用。");

        return new MacrockEnvironmentReport(
            runtimeInstalled,
            arch,
            osVersion,
            gptkLibDir,
            xodusPresent,
            warnings);
    }

    public static async Task<MacrockIndexInfo> FetchLatestIndexAsync(CancellationToken token = default)
    {
        using var http = new HttpClient();
        var json = await http.GetStringAsync(MacrockPaths.LatestIndexUrl, token);
        return JsonSerializer.Deserialize<MacrockIndexInfo>(json)
               ?? throw new InvalidDataException("无法解析 macrock-engine 的 index.json");
    }

    public static async Task InstallLatestAsync(
        IProgress<string>? status = null,
        CancellationToken token = default)
    {
        status?.Report("正在获取 macrock-engine 最新版本信息...");
        var index = await FetchLatestIndexAsync(token);
        var url = $"{MacrockPaths.ReleaseDownloadBaseUrl}/v{index.Version}/{index.Bundle.File}";

        Directory.CreateDirectory(MacrockPaths.BundlesDir);
        var archivePath = Path.Combine(MacrockPaths.BundlesDir, index.Bundle.File);

        status?.Report($"正在下载 {index.Bundle.File} ({index.Bundle.Size / 1024.0 / 1024.0:F1} MB)...");
        using (var http = new HttpClient())
        await using (var src = await http.GetStreamAsync(url, token))
        await using (var dst = File.Create(archivePath))
        {
            await src.CopyToAsync(dst, token);
        }

        status?.Report("正在校验 SHA-256...");
        var actualSha = await ComputeSha256Async(archivePath, token);
        if (!string.Equals(actualSha, index.Bundle.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(archivePath);
            throw new InvalidDataException($"SHA-256 校验失败：期望 {index.Bundle.Sha256}，实际 {actualSha}");
        }

        var extractDir = Path.Combine(MacrockPaths.BundlesDir, $"v{index.Version}");
        if (Directory.Exists(extractDir))
            Directory.Delete(extractDir, recursive: true);
        Directory.CreateDirectory(extractDir);

        status?.Report("正在使用 AppleArchive 解压运行时...");
        await RunProcessAsync("/usr/bin/aa", ["extract", "-i", archivePath, "-d", extractDir], token);

        var bundlePath = Path.Combine(extractDir, index.Bundle.Path);
        if (!Directory.Exists(bundlePath))
            throw new DirectoryNotFoundException($"解压后未找到 bundle：{bundlePath}");

        status?.Report("正在校验 bundle 签名...");
        await RunProcessAsync("/usr/bin/codesign", ["--verify", "--strict", bundlePath], token);

        if (File.Exists(MacrockPaths.ActiveBundleLink) || Directory.Exists(MacrockPaths.ActiveBundleLink))
        {
            try { File.Delete(MacrockPaths.ActiveBundleLink); }
            catch { Directory.Delete(MacrockPaths.ActiveBundleLink, recursive: true); }
        }

        Directory.CreateSymbolicLink(MacrockPaths.ActiveBundleLink, bundlePath);
        File.Delete(archivePath);
        status?.Report($"macrock-engine v{index.Version} 安装完成。");
    }

    public static MacrockPrefixSetup LoadPrefixSetup()
    {
        var json = File.ReadAllText(MacrockPaths.SetupJsonPath);
        var setup = JsonSerializer.Deserialize<MacrockPrefixSetup>(json)
                    ?? throw new InvalidDataException("无法解析 prefix/setup.json");
        if (setup.Schema != 1)
            throw new NotSupportedException($"不支持的 prefix setup schema：{setup.Schema}");
        return setup;
    }

    public static async Task<MacrockPrefixSetup> PreparePrefixAsync(
        string gameDir,
        Action<string>? log = null,
        CancellationToken token = default)
    {
        var setup = LoadPrefixSetup();
        var prefixDir = MacrockPaths.PrefixDir;
        var dosDevicesDir = Path.Combine(prefixDir, "dosdevices");
        Directory.CreateDirectory(dosDevicesDir);

        // 将 setup.json 声明的 game_drive（默认 g:）映射到游戏目录
        var driveLink = Path.Combine(dosDevicesDir, setup.GameDrive.ToLowerInvariant());
        if (File.Exists(driveLink) || Directory.Exists(driveLink))
        {
            try { File.Delete(driveLink); }
            catch { /* ignore */ }
        }
        Directory.CreateSymbolicLink(driveLink, gameDir);

        var statePath = Path.Combine(prefixDir, PrefixStateFileName);
        var state = LoadState(statePath);

        foreach (var step in setup.Steps)
        {
            var relPath = step.Copy ?? step.Reg
                ?? throw new InvalidDataException($"prefix step {step.Id} 缺少 copy/reg 字段");
            var sourcePath = Path.Combine(MacrockPaths.ActiveRuntimeDir, relPath);
            var digest = await ComputeSha256Async(sourcePath, token);

            if (state.TryGetValue(step.Id, out var applied) && applied == digest)
                continue;

            if (step.Copy != null && step.To != null)
            {
                var targetPath = Path.Combine(prefixDir, step.To);
                Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
                File.Copy(sourcePath, targetPath, overwrite: true);
                log?.Invoke($"[macrock] prefix copy: {step.Id} -> {step.To}");
            }
            else if (step.Reg != null)
            {
                var winPath = "Z:" + sourcePath.Replace('/', '\\');
                await RunWineToolAsync(prefixDir, ["reg", "import", winPath], token);
                log?.Invoke($"[macrock] prefix reg: {step.Id}");
            }

            state[step.Id] = digest;
            SaveState(statePath, setup.Revision, state);
        }

        return setup;
    }

    public static void ApplyGraphicsEnvironment(
        ProcessStartInfo psi,
        MacrockPrefixSetup setup,
        string? gptkLibDir,
        string? xodusSocket)
    {
        psi.Environment["WINEPREFIX"] = MacrockPaths.PrefixDir;
        psi.Environment["WINEARCH"] = "win64";
        psi.Environment["WINEMSYNC"] = "1";
        psi.Environment["WINEDEBUG"] = "-all";
        psi.Environment["LC_ALL"] = "en_US.UTF-8";
        psi.Environment["ROSETTA_ADVERTISE_AVX"] = "1";
        psi.Environment["XGAMERUNTIME_LOG_LEVEL"] = "fixme";
        psi.Environment["MACROCK_WINDOW_TITLE_SUFFIX"] = " (BedrockBoot)";

        if (!string.IsNullOrEmpty(xodusSocket))
            psi.Environment["XODUS_SOCKET"] = xodusSocket;

        if (!string.IsNullOrEmpty(gptkLibDir))
        {
            psi.Environment["CX_ACTIVE_GRAPHICS_BACKEND"] = "d3dmetal";
            psi.Environment["CX_APPLEGPTK_LIBD3DSHARED_PATH"] =
                Path.Combine(gptkLibDir, "external", "libd3dshared.dylib");
            psi.Environment["WINEDLLPATH_PREPEND"] =
                Path.Combine(gptkLibDir, "wine", "x86_64-windows");
            psi.Environment["WINEDLLOVERRIDES"] =
                $"{setup.DllOverrides};d3d12,d3d11,d3d10,dxgi=b;nvapi64=";
        }
        else
        {
            psi.Environment["WINEDLLOVERRIDES"] = setup.DllOverrides;
        }
    }

    private static Dictionary<string, string> LoadState(string path)
    {
        if (!File.Exists(path)) return new Dictionary<string, string>();
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        if (!doc.RootElement.TryGetProperty("steps", out var steps))
            return new Dictionary<string, string>();
        return steps.Deserialize<Dictionary<string, string>>() ?? new Dictionary<string, string>();
    }

    private static void SaveState(string path, int revision, Dictionary<string, string> steps)
    {
        var payload = new { revision, steps };
        File.WriteAllText(path, JsonSerializer.Serialize(payload, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static async Task<string> ComputeSha256Async(string filePath, CancellationToken token)
    {
        await using var stream = File.OpenRead(filePath);
        var hash = await SHA256.HashDataAsync(stream, token);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task RunWineToolAsync(string prefixDir, string[] args, CancellationToken token)
    {
        var psi = new ProcessStartInfo
        {
            FileName = MacrockPaths.WineBinary,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var arg in args) psi.ArgumentList.Add(arg);
        psi.Environment["WINEPREFIX"] = prefixDir;
        psi.Environment["WINEARCH"] = "win64";
        psi.Environment["WINEDEBUG"] = "-all";
        psi.Environment["LC_ALL"] = "en_US.UTF-8";
        psi.Environment["WINEDLLOVERRIDES"] = "mscoree,mshtml=";

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("无法启动 wine");
        await proc.WaitForExitAsync(token);
        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(token);
            throw new InvalidOperationException($"wine {string.Join(' ', args)} 失败 (exit {proc.ExitCode}): {err}");
        }

        await RunProcessAsync(MacrockPaths.WineServerBinary, ["-w"], token, env =>
        {
            env["WINEPREFIX"] = prefixDir;
        });
    }

    private static async Task RunProcessAsync(
        string fileName,
        string[] args,
        CancellationToken token,
        Action<IDictionary<string, string?>>? configureEnv = null)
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
        await proc.WaitForExitAsync(token);
        if (proc.ExitCode != 0)
        {
            var err = await proc.StandardError.ReadToEndAsync(token);
            throw new InvalidOperationException($"{fileName} 退出码 {proc.ExitCode}: {err}");
        }
    }
}
