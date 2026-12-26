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

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using BedrockBoot.Standard.Entity.Progress;
using BedrockLauncher.Core;
using BedrockLauncher.Core.CoreOption;
using static BedrockBoot.Models.Pack.Game.Integration.IntegrationArchive;

namespace BedrockBoot.Models.Pack.Game.Integration;

internal sealed record IntegrationInstall(string File, IntegrationPreview Preview, string Folder, string Name,
    bool AcceptLicence, bool TrustMods, string? User, string? PlayerXuid = null);

internal static class IntegrationInstaller
{
    internal static bool Available(string folder, string name) => IsName(name) &&
        GameInfoHelper.GetExistingGameDirectory(folder) != null && !Path.Exists(Path.Combine(GameInfoHelper.GetVersionsPath(folder), name));

    internal static BuildInfo Resolve(IEnumerable<BuildInfo> builds, PackInfo.GameVersionInfo version, string? channel)
    {
        var wanted = Numbers(GameVersion(version.VersionStr));
        var matches = builds.Where(b => b.BuildType.ToString() == version.BuildType &&
            (channel == null || b.Type.ToString() == channel) && !string.IsNullOrWhiteSpace(b.ID) &&
            Numbers(GameVersion(b.ID)) is { } id && wanted != null && id.SequenceEqual(wanted));
        return matches.OrderByDescending(x => x.ID == version.VersionStr).ThenByDescending(x => x.Type == MinecraftGameTypeVersion.Release)
            .FirstOrDefault() ?? throw new InvalidDataException(I18nManager.Instance["Task.IntegrationPack.Error.NoVersion"]);
    }

    internal static async Task InstallAsync(IntegrationInstall request, IProgress<IntegrationProgress> progress,
        CancellationToken token, Func<string, CancellationToken, Task<VersionConfig>> installGame)
    {
        token.ThrowIfCancellationRequested();
        if (!Available(request.Folder, request.Name)) throw new IOException(I18nManager.Instance["Integration.Conflict"]);
        var uwp = request.Preview.Info.VersionInfo.BuildType == "UWP";
        if (uwp && !OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("UWP");
        var root = GameInfoHelper.ResolveGamePath(request.Folder);
        var versions = GameInfoHelper.GetVersionsPath(request.Folder);
        CacheFiles.EnsurePlainDirectory(versions);
        var target = Path.Combine(versions, request.Name);
        var temp = Path.Combine(root, $".mcpint-{Guid.NewGuid():N}");
        if (Path.Exists(temp)) throw Invalid(temp);
        Directory.CreateDirectory(temp);
        try
        {
            progress.Report(new(1, I18nManager.Instance["Integration.Checking"]));
            var contents = new IntegrationContents(temp, progress, token);
            await contents.PrepareAsync(request, target);
            token.ThrowIfCancellationRequested();
            var stage = Directory.CreateDirectory(Path.Combine(temp, "game")).FullName;
            progress.Report(new(25, I18nManager.Instance["Task.IntegrationPack.Step.Download"]));
            var instance = await installGame(stage, token);
            token.ThrowIfCancellationRequested();
            // UWP 注册绑定最终路径；GDK 在所有内容还原完成后才发布到实例列表。
            if (!CacheFiles.PathComparer.Equals(instance.VersionPath, uwp ? target : stage)) throw Invalid(request.Name);
            await contents.ApplyAsync(instance, target, request.User);
            progress.Report(new(95, I18nManager.Instance["Integration.Saving"]));
            token.ThrowIfCancellationRequested();
            if (!uwp) Directory.Move(stage, target);
            await StorageRefresh.InstalledAsync(request.Folder, request.Name,
                File.Exists(Path.Combine(target, "config", "BedrockBoot2", "assets_index.json")));
        }
        finally
        {
            try { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
            catch (Exception ex) when (CacheFiles.IsFileError(ex)) { Console.WriteLine(ex); }
        }
    }
}
