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

namespace BedrockBoot.Windows.Models.Game;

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

    // 进度报告回调
    public Action<string, DownloadProgressInfo> DownloadProgress { get; set; } // 修改：整合下载进度和速度
    public Action<string, double> MergeProgress { get; set; }
    public Action<string, double> ExtractionProgress { get; set; }
    public Action<string, DeploymentProgressInfo> DeploymentProgress { get; set; }
    public Action<string> StatusText { get; set; }
    public Action<InstallStates> InstallStateChanged { get; set; }
    public Action<string, string, Exception> ErrorOccurred { get; set; }
    public Action<VersionConfig> Completed { get; set; }
    
    // 安装锁定
    public bool IsCanInstall { get; set; } = false;

    public VersionConfig GameConfig { get; private set; }

    public async Task InstallAsync(string url, CancellationToken token = default, bool receiveDownloadLock = false)
    {
        Console.WriteLine($@"下载游戏，地址：{url}");
        try
        {
            using var cacheLease = await GamePackageCacheLease.AcquireForInstallAsync(token);
            // 1. 准备下载目录
            PrepareDownloadDirectory();

            // 2. 下载游戏包
            var packagePath = await DownloadPackageAsync(url, token);
            token.ThrowIfCancellationRequested();

            MergeProgress?.Invoke(Localizer.Get("Core.Download.Status.VerifyingPackage"), 80);

            // 3. 验证包完整性
            if (!await ValidatePackageAsync(packagePath, token)) return;
            token.ThrowIfCancellationRequested();

            // 校验通过后登记到全局缓存索引（与配置文件同目录），
            // 供任意安装目录复用该缓存包
            GamePackageCacheIndex.Register(BuildInfo.ID, BuildInfo.BuildType.ToString(),
                packagePath, LastComputedMd5 ?? string.Empty);

            // 4. 标记合并完成
            OnMergeComplete();
            token.ThrowIfCancellationRequested();

            if (receiveDownloadLock)
            {
                while (!IsCanInstall)
                {
                    token.ThrowIfCancellationRequested();
                    await Task.Delay(100, token);
                }
            } // 外部控制是否开始安装

            // 5. 安装包
            await InstallPackageAsync(packagePath, token);
            token.ThrowIfCancellationRequested();

            Completed?.Invoke(GameConfig);
        }
        catch (OperationCanceledException)
        {
            // 取消操作，不显示错误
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
            // 1) 优先使用当前安装目录下的缓存包
            if (File.Exists(packagePath) &&
                await CheckMD5(packagePath, token, false))
            {
                ReportCacheUsed();
                return packagePath;
            }

            // 2) 自动检测全局缓存索引：其他安装目录可能已缓存同版本的包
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
        var downloadCount = BedrockBoot.Core.Global.GlobalModel.Config == null ? 4 : BedrockBoot.Core.Global.GlobalModel.Config.Data.DownloadChunkCount;
        var downloader = new MultiThreadDownloader(downloadCount, 256 * 1024);
        var speedCalculator = new DownloadSpeedCalculator();

        var downloaded = await downloader.DownloadAsync(url, packagePath, new Progress<DownloadProgress>(progress =>
        {
            // 计算下载速度
            var speedBytes = speedCalculator.UpdateSpeed(progress.DownloadedBytes, progress.TotalBytes);
            var speedFormatted = SizeHelper.FormatBytes(speedBytes);

            // 创建整合的进度信息
            var progressInfo = new DownloadProgressInfo(
                progress.ProgressPercentage,
                speedFormatted,
                progress.DownloadedBytes,
                progress.TotalBytes
            ) { Segments = progress.Segments };

            // 更新整合的下载进度
            DownloadProgress?.Invoke(Localizer.Get("Core.Download.Progress.Downloading", progress.ProgressPercentage), progressInfo);
        }), token);

        token.ThrowIfCancellationRequested();
        if (!downloaded) throw new IOException(Localizer.Get("Download.Source.Failed"));
        return packagePath;
    }

    /// <summary>上报"使用缓存包"的进度状态</summary>
    private void ReportCacheUsed()
    {
        StatusText?.Invoke(Localizer.Get("Core.Download.Status.UsingCache"));

        // 使用缓存时，报告100%进度
        var progressInfo = new DownloadProgressInfo(100, Localizer.Get("Core.Download.Progress.Cache"), 0, 0);
        DownloadProgress?.Invoke(Localizer.Get("Core.Download.Progress.UsingCache"), progressInfo);

        OnMergeComplete(); // 使用缓存时也触发合并完成
    }

    private async Task<bool> ValidatePackageAsync(string packagePath, CancellationToken token)
    {
        StatusText?.Invoke(Localizer.Get("Core.Download.Status.Verifying"));

        if (!await CheckMD5(packagePath, token))
        {
            ErrorOccurred?.Invoke(Localizer.Get("Core.Download.Error.InvalidPackageTitle"),
                Localizer.Get("Core.Download.Error.InvalidPackage"), null);
            return false;
        }

        return true;
    }

    private void OnMergeComplete()
    {
        // 合并完成回调
        MergeProgress?.Invoke(Localizer.Get("Core.Download.Status.MergeComplete"), 100);
        StatusText?.Invoke(Localizer.Get("Core.Download.Status.LocalInstalling"));
    }

    private async Task InstallPackageAsync(string packagePath, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var installDir = GamePackageInstaller.GetInstallDirectory(InstallFolder, GameName, RequireNewInstance);

        await GamePackageInstaller.InstallAsync(new LocalGamePackageOptions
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
            InstallStates = new Progress<InstallStates>(states =>
            {
                InstallStateChanged?.Invoke(states);
                if (!RequireNewInstance) HandleInstallState(states, installDir);
            }),
            CancellationToken = token
        });
        // 整合包安装必须在返回前写完配置，避免异步状态回调覆盖整合包设置。
        if (RequireNewInstance) SaveVersionConfig(installDir);
    }

    private void HandleInstallState(InstallStates state, string installDir)
    {
        switch (state)
        {
            case InstallStates.Extracted:
                if (BuildInfo.BuildType == MinecraftBuildTypeVersion.GDK)
                {
                    SaveVersionConfig(installDir);
                    Completed?.Invoke(GameConfig);
                }

                break;

            case InstallStates.Registering:
                // 对于非GDK版本，在注册时保存配置
                if (BuildInfo.BuildType != MinecraftBuildTypeVersion.GDK) SaveVersionConfig(installDir);
                break;

            case InstallStates.Registered:
                if (BuildInfo.BuildType != MinecraftBuildTypeVersion.GDK) Completed?.Invoke(GameConfig);
                break;
        }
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
        GameConfig = conf;

        GameInfoHelper.SaveVersionConfig(conf);
    }

    /// <summary>最近一次 CheckMD5 计算出的文件哈希，用于登记缓存索引时避免二次哈希</summary>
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
                    Localizer.Get("Core.Download.Error.InvalidPackage"), null);

            return false;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            ErrorOccurred?.Invoke(Localizer.Get("Core.Download.Error.MD5Title"),
                Localizer.Get("Core.Download.Error.MD5Failed"), ex);
            return false;
        }
    }

    public static async Task<List<GameDownloadUrlInfo>> GetPackageUrls(BuildInfo buildInfo)
    {
        try
        {
            var url = await CoreGlobal.BedrockCore.GetPackageUri(buildInfo, Architecture.X64);
            Console.WriteLine($@"原始地址：{url}");

            var res = new List<GameDownloadUrlInfo>();
            var uri = new Uri(url);

            if (buildInfo.BuildType == MinecraftBuildTypeVersion.GDK)
            {
                var router = uri.AbsolutePath;

                SourceList.GameFileDownloadSource.ForEach(s =>
                {
                    res.Add(new GameDownloadUrlInfo
                    {
                        Host = s.Host,
                        Url = s.Url.Replace("{router}", router)
                    });
                });
            }
            else
            {
                res.Add(new GameDownloadUrlInfo
                {
                    Host = uri.Host,
                    Url = url
                });
            }

            return res;
        }
        catch (Exception exception)
        {
            Console.WriteLine(exception);
            return null;
        }
    }
}