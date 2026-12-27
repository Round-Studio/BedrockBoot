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

using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockLauncher.Core;
using BedrockLauncher.Core.CoreOption;

namespace BedrockBoot.MacOS.Models.Game;

public class EasyDownload : IDownload
{
    public EasyDownload(BuildInfo buildInfo, bool isUsePack, string installFolder, string gameName,
        bool isUpdate = false)
    {
        BuildInfo = buildInfo;
        IsUsePack = isUsePack;
        InstallFolder = installFolder;
        GameName = gameName;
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

    public bool IsCanInstall { get; set; } = true;
    public VersionConfig GameConfig { get; } = new();
    public string? LastComputedMd5 => null;

    public static Task<List<GameDownloadUrlInfo>> GetPackageUrls(BuildInfo buildInfo)
    {
        return Task.FromResult(new List<GameDownloadUrlInfo>());
    }

    public Task InstallAsync(string url, CancellationToken token = default, bool receiveDownloadLock = false)
    {
        throw new PlatformNotSupportedException("macOS 暂不支持下载安装游戏实例。");
    }

    public Task<bool> CheckMD5(string file, CancellationToken token = default, bool showError = true)
    {
        return Task.FromResult(false);
    }
}
