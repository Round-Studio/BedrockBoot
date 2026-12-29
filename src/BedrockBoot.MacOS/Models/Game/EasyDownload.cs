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

using System.Runtime.InteropServices;
using System.Security.Cryptography;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Localization;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockLauncher.Core;
using BedrockLauncher.Core.CoreOption;
using BedrockLauncher.Core.Utils;
using Round.SDK.Helper;
using DownloadProgress = BedrockBoot.Standard.Entity.Progress.DownloadProgress;

namespace BedrockBoot.MacOS.Models.Game;

public class EasyDownload : IDownload
{
    private readonly bool _isUpdate;

    public EasyDownload(BuildInfo info, bool isUsePack, string dir, string gameName, bool isUpdate = false)
    {
        _isUpdate = isUpdate;
        BuildInfo = info;
        InstallFolder = dir;
        GameName = gameName;
        IsUsePack = isUsePack;
    }

    public BuildInfo BuildInfo { get; set; }
    public string InstallFolder { get; set; }
    public string GameName { get; set; }
    public bool IsUsePack { get; set; }
    public bool RequireNewInstance { get; set; }
    public Func<CancellationToken, Task<string>>? ResolveDownloadUrlAsync { get; set; }

    public Action<string, DownloadProgressInfo> DownloadProgress { get; set; } = (_, _) => { };
    public Action<string, double> MergeProgress { get; set; } = (_, _) => { };
    public Action<string, double> ExtractionProgress { get; set; } = (_, _) => { };
    public Action<string, DeploymentProgressInfo> DeploymentProgress { get; set; } = (_, _) => { };
    public Action<string> StatusText { get; set; } = _ => { };
    public Action<InstallStates> InstallStateChanged { get; set; } = _ => { };
    public Action<string, string, Exception> ErrorOccurred { get; set; } = (_, _, _) => { };
    public Action<VersionConfig> Completed { get; set; } = _ => { };

    public bool IsCanInstall { get; set; } = false;

    public VersionConfig GameConfig { get; private set; } = new();

    public async Task InstallAsync(string url, CancellationToken token = default, bool receiveDownloadLock = false)
    {
        Console.WriteLine($@"下载游戏，地址：{url}");
        try
        {
            using var cacheLease = await GamePackageCacheLease.AcquireForInstallAsync(token);
            PrepareDownloadDirectory();

            var packagePath = await DownloadPackageAsync(url, token);
            token.ThrowIfCancellationRequested();

            MergeProgress?.Invoke(Localizer.Get("Core.Download.Status.VerifyingPackage"), 80);

            if (!await ValidatePackageAsync(packagePath, token)) return;
            token.ThrowIfCancellationRequested();

            GamePackageCacheIndex.Register(BuildInfo.ID, BuildInfo.BuildType.ToString(),
                packagePath, LastComputedMd5 ?? string.Empty);

            OnMergeComplete();
            token.ThrowIfCancellationRequested();

            if (receiveDownloadLock)
            {
                while (!IsCanInstall)
                {
                    token.ThrowIfCancellationRequested();
                    await Task.Delay(100, token);
                }
            }

            await InstallPackageAsync(packagePath, token);
            token.ThrowIfCancellationRequested();

            Completed?.Invoke(GameConfig);
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(Localizer.Get("Core.Download.Error.Title"),
                Localizer.Get("Core.Download.Error.GameInstallFailed", GameName), ex);
        }
    }

    private void PrepareDownloadDirectory()
    {
        var versionSavePath = Path.Combine(GameInfoHelper.ResolveGamePath(InstallFolder), "version_save");
        if (!Directory.Exists(versionSavePath)) Directory.CreateDirectory(versionSavePath);
    }

    private async Task<string> DownloadPackageAsync(string url, CancellationToken token)
    {
        var packagePath = Path.Combine(GameInfoHelper.ResolveGamePath(InstallFolder), "version_save", $"{BuildInfo.ID}.insPack");

        if (IsUsePack)
        {
            if (File.Exists(packagePath) &&
                await CheckMD5(packagePath, token, false))
            {
                ReportCacheUsed();
                return packagePath;
            }

            var cached = GamePackageCacheIndex.Find(BuildInfo.ID, BuildInfo.BuildType.ToString());
            if (cached != null &&
                await CheckMD5(cached.FilePath, token, false))
            {
                Console.WriteLine($@"命中全局缓存索引：{cached.FilePath}");
                ReportCacheUsed();
                return cached.FilePath;
            }
        }

        if (ResolveDownloadUrlAsync != null)
            url = await ResolveDownloadUrlAsync(token);
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(url))
            throw new Exception("没有可用的缓存包，且未提供下载地址");

        StatusText?.Invoke(Localizer.Get("Core.Download.Status.DownloadingPackage"));
        var downloadCount = BedrockBoot.Core.Global.GlobalModel.Config == null
            ? 4
            : BedrockBoot.Core.Global.GlobalModel.Config.Data.DownloadChunkCount;
        var downloader = new MultiThreadDownloader(downloadCount, 256 * 1024);
        var speedCalculator = new DownloadSpeedCalculator();

        var downloaded = await downloader.DownloadAsync(url, packagePath, new Progress<DownloadProgress>(progress =>
        {
            var speedBytes = speedCalculator.UpdateSpeed(progress.DownloadedBytes, progress.TotalBytes);
            var speedFormatted = SizeHelper.FormatBytes(speedBytes);

            var progressInfo = new DownloadProgressInfo(
                progress.ProgressPercentage,
                speedFormatted,
                progress.DownloadedBytes,
                progress.TotalBytes
            ) { Segments = progress.Segments };

            DownloadProgress?.Invoke(Localizer.Get("Core.Download.Progress.Downloading", progress.ProgressPercentage), progressInfo);
        }), token);

        token.ThrowIfCancellationRequested();
        if (!downloaded) throw new IOException(Localizer.Get("Download.Source.Failed"));
        return packagePath;
    }

    private void ReportCacheUsed()
    {
        StatusText?.Invoke(Localizer.Get("Core.Download.Status.UsingCache"));

        var progressInfo = new DownloadProgressInfo(100, Localizer.Get("Core.Download.Progress.Cache"), 0, 0);
        DownloadProgress?.Invoke(Localizer.Get("Core.Download.Progress.UsingCache"), progressInfo);
    }

    private Task<bool> ValidatePackageAsync(string packagePath, CancellationToken token)
    {
        StatusText?.Invoke(Localizer.Get("Core.Download.Status.Verifying"));
        return CheckMD5(packagePath, token);
    }

    private void OnMergeComplete()
    {
        MergeProgress?.Invoke(Localizer.Get("Core.Download.Status.MergeComplete"), 100);
        StatusText?.Invoke(Localizer.Get("Core.Download.Status.LocalInstalling"));
    }

    private async Task InstallPackageAsync(string packagePath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        // 普通安装也可能首次创建实例。仅回收本次预留的空目录，保留更新目标和已解压的文件。
        var reserveNew = RequireNewInstance;
        if (!reserveNew && !_isUpdate)
        {
            var versions = GameInfoHelper.GetVersionsPath(InstallFolder);
            Directory.CreateDirectory(versions);
            reserveNew = CacheFiles.IsKnownMissing(Path.Combine(versions, GameName));
        }

        var installDir = GamePackageInstaller.GetInstallDirectory(InstallFolder, GameName, reserveNew);
        try
        {
            var installed = await ExtractPackageAsync(packagePath, installDir, token);
            token.ThrowIfCancellationRequested();
            if (!installed)
                throw new IOException(Localizer.Get("Core.Download.Error.GameInstallFailed", GameName));

            var exe = new FileInfo(Path.Combine(installDir, "Minecraft.Windows.exe"));
            if (!exe.Exists || exe.Length == 0 || exe.LinkTarget != null)
                throw new InvalidDataException($"未找到有效的游戏主程序：{exe.FullName}");

            SaveVersionConfig(installDir);
        }
        catch
        {
            if (reserveNew && CacheFiles.IsPlainDirectory(installDir))
            {
                try { Directory.Delete(installDir, recursive: false); }
                catch (Exception ex) when (CacheFiles.IsFileError(ex)) { }
            }
            throw;
        }
    }

    private Task<bool> ExtractPackageAsync(string packagePath, string installDir, CancellationToken token)
    {
        CoreGlobal.BedrockCore ??= new BedrockCore();
        return CoreGlobal.BedrockCore.InstallPackageAsync(new LocalGamePackageOptions
        {
            FileFullPath = packagePath,
            GameName = GameName,
            InstallDstFolder = installDir,
            GameTypeVersion = BuildInfo.Type,
            Type = BuildInfo.BuildType,
            UseHardwareDecode = PlatformCore.CoreInit!.IsUseHardwareDecode,
            ExtractionProgress = new Progress<DecompressProgress>(progress =>
            {
                ExtractionProgress?.Invoke(Localizer.Get("Core.Download.Progress.Extracting", progress.Percentage),
                    progress.Percentage);
            }),
            // Extracted 仅表示进度，安装结果以核心任务返回值和落盘文件为准。
            InstallStates = new Progress<InstallStates>(states => InstallStateChanged?.Invoke(states)),
            CancellationToken = token
        });
    }

    private void SaveVersionConfig(string installDir)
    {
        if (_isUpdate) return;
        var conf = new VersionConfig
        {
            VersionPath = installDir,
            Info = new VersionConfig.VersionInfo
            {
                BuildType = BuildInfo.BuildType,
                Version = BuildInfo.ID,
                VersionName = GameName,
                VersionType = BuildInfo.Type
            }
        };
        GameInfoHelper.SaveVersionConfig(conf);
        GameConfig = conf;
    }

    public string? LastComputedMd5 { get; private set; }

    public async Task<bool> CheckMD5(string file, CancellationToken token = default, bool showError = true)
    {
        try
        {
            token.ThrowIfCancellationRequested();

            string fileMD5;
            await using (var stream = new FileStream(
                             file,
                             FileMode.Open,
                             FileAccess.Read,
                             FileShare.Read,
                             131072,
                             FileOptions.SequentialScan | FileOptions.Asynchronous))
            {
                byte[] hash = await MD5.HashDataAsync(stream, token);
                fileMD5 = Convert.ToHexString(hash).ToLowerInvariant();
            }

            token.ThrowIfCancellationRequested();
            LastComputedMd5 = fileMD5;

            foreach (var variation in BuildInfo.Variations)
                if (string.Equals(variation.MD5, fileMD5, StringComparison.OrdinalIgnoreCase))
                    return true;

            if (showError)
                ErrorOccurred?.Invoke(Localizer.Get("Core.Download.Error.InvalidPackageTitle"),
                    Localizer.Get("Core.Download.Error.InvalidPackage"), null!);

            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (showError)
                ErrorOccurred?.Invoke(Localizer.Get("Core.Download.Error.MD5Title"),
                    Localizer.Get("Core.Download.Error.MD5Failed"), ex);
            return false;
        }
    }

    public static Task<List<GameDownloadUrlInfo>> GetPackageUrls(BuildInfo buildInfo)
    {
        if (buildInfo == null)
            throw new ArgumentNullException(nameof(buildInfo));

        if (buildInfo.BuildType != MinecraftBuildTypeVersion.GDK)
            throw new Exception("该游戏在此设备上不支持");

        var variation = buildInfo.Variations?.Find(v => v.Arch == Architecture.X64);
        if (variation?.MetaData == null || variation.MetaData.Count == 0 || string.IsNullOrWhiteSpace(variation.MetaData[0]))
            return Task.FromResult(new List<GameDownloadUrlInfo>());

        var uri = new Uri(variation.MetaData[0]);
        var router = uri.AbsolutePath;

        var res = new List<GameDownloadUrlInfo>();
        SourceList.GameFileDownloadSource.ForEach(s =>
        {
            res.Add(new GameDownloadUrlInfo
            {
                Host = s.Host,
                Url = s.Url.Replace("{router}", router)
            });
        });

        return Task.FromResult(res);
    }
}
