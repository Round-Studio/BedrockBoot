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
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Models.Pack.Game.ResourcePack;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using BedrockBoot.Standard.Entity.Game.Pack.ResourcePack;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Standard.Enum.Type;
using BedrockLauncher.Core;
using static BedrockBoot.Models.Pack.Game.Integration.IntegrationArchive;

namespace BedrockBoot.Models.Pack.Game.Integration;

internal sealed class IntegrationContents(string temp, IProgress<IntegrationProgress> progress, CancellationToken token)
{
    private readonly IntegrationArchive _archive = new();
    private readonly string _config = Path.Combine(temp, "payload", "config", "BedrockBoot2");
    private readonly List<(string Folder, InstanceFolderType Type, string Name)> _packs = [];
    internal PortableSettings Settings { get; private set; } = new();

    internal async Task PrepareAsync(IntegrationInstall request, string target)
    {
        token.ThrowIfCancellationRequested();
        using var zip = ZipFile.OpenRead(request.File);
        var entries = _archive.Index(zip, token);
        var preview = Preview(entries);
        // 重新打开后确认用户看到的说明、协议及模组清单仍然对应这份包。
        if (preview.Metadata != request.Preview.Metadata || preview.Licence != request.Preview.Licence ||
            preview.Readme != request.Preview.Readme || preview.HasMods != request.Preview.HasMods ||
            preview.HasWorlds != request.Preview.HasWorlds) throw Invalid("pack.json");
        if (preview.Info.MostAllowLicence && !request.AcceptLicence) throw Invalid("LICENCE");
        if (preview.HasMods && !request.TrustMods) throw Invalid("mods");
        if (preview.HasWorlds && preview.Info.VersionInfo.BuildType == "GDK" &&
            (!ulong.TryParse(request.User, out _) || !IsName(request.User)))
            throw new InvalidDataException(I18nManager.Instance["Integration.NoPlayer"]);

        Directory.CreateDirectory(_config);
        Settings = preview.Settings;
        if (Settings.GameChannel != request.Preview.Settings.GameChannel) throw Invalid(IntegrationPackager.SettingsFile);
        if (preview.Icon != null) await File.WriteAllBytesAsync(Path.Combine(_config, "pack_icon.png"), preview.Icon, token);
        var done = 0;
        foreach (var (name, entry) in entries)
        {
            token.ThrowIfCancellationRequested();
            done++;
            var parts = name.ToLowerInvariant().Split('/');
            if (parts[0] is not ("packs" or "worlds")) continue;
            progress.Report(new(2 + 20d * done / entries.Count, $"{I18nManager.Instance["Integration.Checking"]} · {name}"));
            var stem = Path.GetFileNameWithoutExtension(name);
            if (!IsName(stem)) throw Invalid(name);
            var file = Path.Combine(temp, Path.GetRandomFileName());
            await ExtractAsync(entry, file, token);
            var directory = Path.Combine(temp, Path.GetRandomFileName());
            await _archive.ExtractZipAsync(file, directory, token);
            File.Delete(file);
            switch (parts)
            {
                case ["worlds", var world] when world.EndsWith(".mcworld"):
                    var level = SingleRoot(directory, "level.dat");
                    _packs.Add((level, InstanceFolderType.ArchiveFolder, stem));
                    break;
                case ["packs", "cape_packs", var cape] when cape.EndsWith(".mccapes"):
                    var root = SingleRoot(directory, "manifest.json");
                    ReadManifest(root);
                    if (!File.Exists(Path.Combine(root, "cape.json"))) throw Invalid(name);
                    MoveUnique(root, Path.Combine(_config, "capes"), stem);
                    break;
                case ["packs", "resource_packs" or "behavior_packs" or "skin_packs", var pack] when IsPack(pack):
                    await CollectPacksAsync(directory, stem, 0);
                    break;
                default: throw Invalid(name);
            }
        }
        if (preview.HasMods)
        {
            progress.Report(new(23, I18nManager.Instance["Integration.Mods"]));
            var mods = ParseMods(Text(entries["mods/manifest.json"]));
            await new IntegrationMods(_archive, temp, _config, token).RestoreAsync(entries, mods, Settings, target, preview.Info.VersionInfo);
        }
    }

    private static bool IsPack(string name) => Path.GetExtension(name).ToLowerInvariant() is ".mcpack" or ".mcaddon" or ".mcappx";

    private static string SingleRoot(string directory, string marker)
    {
        if (File.Exists(Path.Combine(directory, marker))) return directory;
        var child = Directory.EnumerateDirectories(directory).SingleOrDefault();
        if (child == null || !File.Exists(Path.Combine(child, marker))) throw Invalid(marker);
        return child;
    }

    private static JsonElement ReadManifest(string root)
    {
        var file = Path.Combine(root, "manifest.json");
        if (new FileInfo(file).Length > TextLimit) throw Invalid(file);
        var manifest = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(file), Json);
        if (manifest.ValueKind != JsonValueKind.Object || !manifest.TryGetProperty("header", out var header) ||
            header.ValueKind != JsonValueKind.Object || !header.TryGetProperty("uuid", out var uuid) || !uuid.TryGetGuid(out _))
            throw Invalid(file);
        return manifest;
    }

    private async Task CollectPacksAsync(string root, string name, int depth)
    {
        token.ThrowIfCancellationRequested();
        if (depth > 6 || !IsName(name)) throw Invalid(name);
        if (File.Exists(Path.Combine(root, "manifest.json")))
        {
            var manifest = ReadManifest(root);
            var modules = manifest.GetProperty("modules").Deserialize<List<ResourcePackManifest.Module>>(Json);
            var type = ResourcePackAnalysis.GetPackType(new ResourcePackManifest { Modules = modules! }) switch
            {
                ResourcePackType.Resource => InstanceFolderType.ResourcePackFolder,
                ResourcePackType.Behavior => InstanceFolderType.BehaviorPackFolder,
                ResourcePackType.Skin => InstanceFolderType.SkinPackFolder,
                _ => throw Invalid(name)
            };
            _packs.Add((root, type, name));
            return;
        }
        // mcaddon 可以是多个目录，也可以再次套入 .mcpack。
        var start = _packs.Count;
        foreach (var child in Directory.EnumerateDirectories(root))
        {
            if (Path.GetFileName(child) == "__MACOSX") continue;
            await CollectPacksAsync(child, Path.GetFileName(child), depth + 1);
        }
        foreach (var file in Directory.EnumerateFiles(root).Where(IsPack))
        {
            var child = Path.Combine(temp, Path.GetRandomFileName());
            await _archive.ExtractZipAsync(file, child, token);
            await CollectPacksAsync(child, Path.GetFileNameWithoutExtension(file), depth + 1);
        }
        if (_packs.Count == start) throw Invalid(name);
    }

    private static void MoveUnique(string from, string parent, string name)
    {
        CacheFiles.EnsurePlainDirectory(parent);
        var to = Path.Combine(parent, name);
        for (var i = 2; Path.Exists(to); i++) to = Path.Combine(parent, $"{name} ({i})");
        Directory.Move(from, to);
    }

    internal async Task ApplyAsync(VersionConfig instance, string target, string? user)
    {
        var config = instance.Config;
        config.IsVersionIsolated = instance.Info.BuildType == MinecraftBuildTypeVersion.GDK && !OperatingSystem.IsLinux();
        config.IsolatedConfig.IsolatedType = ConfigType.Instance;
        config.IsolatedConfig.InstanceFolderConfig.PublicDataFolderType = GamePublicDataFolderType.Instance;
        config.IsModes = Settings.ModsEnabled ?? config.IsModes;
        config.IsConsole = Settings.ShowConsole ?? config.IsConsole;
        config.IsEnableUiOverlay = Settings.Overlay ?? config.IsEnableUiOverlay;
        config.VisualConfig = Settings.Visual ?? config.VisualConfig;
        config.HttpPatchConfig = Settings.HttpPatch ?? config.HttpPatchConfig;
        if (File.Exists(Path.Combine(_config, "pack_icon.png")))
        {
            instance.Info.GameIconType = GameIconType.Customization;
            instance.Info.GameIconPath = Path.Combine(target, "config", "BedrockBoot2", "pack_icon.png");
        }
        var destination = Path.Combine(instance.VersionPath!, "config", "BedrockBoot2");
        CacheFiles.EnsurePlainDirectory(destination);
        foreach (var item in Directory.GetFileSystemEntries(_config))
        {
            token.ThrowIfCancellationRequested();
            var to = Path.Combine(destination, Path.GetFileName(item));
            if (Directory.Exists(item)) Directory.Move(item, to);
            else File.Move(item, to);
        }
        var done = 0;
        foreach (var (folder, type, name) in _packs)
        {
            token.ThrowIfCancellationRequested();
            progress.Report(new(85 + 9d * done++ / _packs.Count, $"{I18nManager.Instance["Integration.Installing"]} · {name}"));
            var owner = type == InstanceFolderType.ArchiveFolder && instance.Info.BuildType == MinecraftBuildTypeVersion.GDK ? user! : "Shared";
            var parent = Path.Combine(IsolationCore.GetMojangFolder(instance, owner), type switch
            {
                InstanceFolderType.ResourcePackFolder => "resource_packs",
                InstanceFolderType.BehaviorPackFolder => "behavior_packs",
                InstanceFolderType.SkinPackFolder => "skin_packs",
                InstanceFolderType.ArchiveFolder => "minecraftWorlds",
                _ => throw Invalid(name)
            });
            if (config.IsVersionIsolated) MoveUnique(folder, parent, name);
            else await PublishSharedAsync(folder, parent, name);
        }
        token.ThrowIfCancellationRequested();
        CacheFiles.WriteAtomically(Path.Combine(destination, "config.json"), JsonSerializer.SerializeToUtf8Bytes(instance, Json));
    }

    // UWP 和 Linux 游戏使用公共数据目录，可能跨卷；不覆盖已有世界或包。
    private async Task PublishSharedAsync(string folder, string parent, string name)
    {
        CacheFiles.EnsurePlainDirectory(parent);
        var stage = Path.Combine(parent, $".mcpint-{Guid.NewGuid():N}");
        if (Path.Exists(stage)) throw Invalid(name);
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories))
            {
                var to = Path.Combine(stage, Path.GetRelativePath(folder, file));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                await using var input = File.OpenRead(file);
                await using var output = File.Open(to, FileMode.CreateNew);
                await input.CopyToAsync(output, token);
            }
            token.ThrowIfCancellationRequested();
            MoveUnique(stage, parent, name);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }
}
