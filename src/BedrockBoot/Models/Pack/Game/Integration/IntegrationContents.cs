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

    internal async Task PrepareAsync(IntegrationInstall request, string target,
        Func<Func<IProgress<IntegrationProgress>, Task>, Task>? runWithGame = null)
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
        var packages = entries.Where(pair => pair.Key.StartsWith("packs/", StringComparison.OrdinalIgnoreCase) ||
            pair.Key.StartsWith("worlds/", StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var (name, entry) in packages)
        {
            token.ThrowIfCancellationRequested();
            var parts = name.ToLowerInvariant().Split('/');
            var start = 2 + 15d * done++ / packages.Length;
            var step = 15d / packages.Length;
            var status = $"{I18nManager.Instance["Task.Game.Step.Unzip"]} · {name}";
            progress.Report(new(start, status));
            var stem = Path.GetFileNameWithoutExtension(name);
            if (!IsName(stem)) throw Invalid(name);
            var file = Path.Combine(temp, Path.GetRandomFileName());
            var report = IntegrationArchive.Throttle(value => progress.Report(new(start + step * value, status)));
            await ExtractAsync(entry, file, token, value => report(value * .3));
            var directory = Path.Combine(temp, Path.GetRandomFileName());
            await _archive.ExtractZipAsync(file, directory, token, value => report(.3 + value * .7));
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
        // 资源包预检完成后再启动游戏安装，保持外层 ZIP 打开直至模组读取完毕。
        async Task RestoreMods(IProgress<IntegrationProgress> modProgress)
        {
            if (!preview.HasMods) return;
            modProgress.Report(new(0, I18nManager.Instance["Integration.Mods"]));
            var mods = ParseMods(Text(entries["mods/manifest.json"]));
            await new IntegrationMods(_archive, temp, _config, token).RestoreAsync(entries, mods, Settings, target,
                preview.Info.VersionInfo, modProgress);
        }
        if (runWithGame == null) await RestoreMods(progress);
        else await runWithGame(RestoreMods);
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
        config.IsVersionIsolated = instance.Info.BuildType == MinecraftBuildTypeVersion.GDK && OperatingSystem.IsWindows();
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
        var items = Directory.GetFileSystemEntries(_config);
        var count = Math.Max(1, items.Length + _packs.Count);
        var done = 0;
        foreach (var item in items)
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(item);
            var to = Path.Combine(destination, name);
            if (Path.Exists(to)) throw Invalid(name);
            var report = CopyProgress(name, done++, count);
            if (Directory.Exists(item)) await PublishDirectoryAsync(item, destination, name, false, report);
            else await CopyFileAsync(item, to, report);
        }
        foreach (var (folder, type, name) in _packs)
        {
            token.ThrowIfCancellationRequested();
            var report = CopyProgress(name, done++, count);
            var owner = type == InstanceFolderType.ArchiveFolder && instance.Info.BuildType == MinecraftBuildTypeVersion.GDK ? user! : "Shared";
            var parent = Path.Combine(IsolationCore.GetMojangFolder(instance, owner), type switch
            {
                InstanceFolderType.ResourcePackFolder => "resource_packs",
                InstanceFolderType.BehaviorPackFolder => "behavior_packs",
                InstanceFolderType.SkinPackFolder => "skin_packs",
                InstanceFolderType.ArchiveFolder => "minecraftWorlds",
                _ => throw Invalid(name)
            });
            await PublishDirectoryAsync(folder, parent, name, true, report);
        }
        token.ThrowIfCancellationRequested();
        progress.Report(new(97, I18nManager.Instance["Integration.Saving"]));
        CacheFiles.WriteAtomically(Path.Combine(destination, "config.json"), JsonSerializer.SerializeToUtf8Bytes(instance, Json));
    }

    private Action<double> CopyProgress(string name, int index, int count)
    {
        var text = $"{I18nManager.Instance["Shared.Action.Copy"]} · {name}";
        var report = Throttle(p => progress.Report(new(85 + 11 * (index + p) / count, text)));
        report(0);
        return report;
    }

    // 临时文件在启动器缓存目录，游戏可在另一块磁盘。只复制整合包内容，不搬运游戏本体。
    private async Task PublishDirectoryAsync(string folder, string parent, string name, bool unique, Action<double> report)
    {
        CacheFiles.EnsurePlainDirectory(parent);
        var destination = Path.Combine(parent, name);
        if (unique)
            for (var i = 2; Path.Exists(destination); i++) destination = Path.Combine(parent, $"{name} ({i})");
        if (Path.Exists(destination)) throw Invalid(name);
        if (CacheFiles.PathComparer.Equals(Path.GetPathRoot(folder), Path.GetPathRoot(destination)))
        {
            try
            {
                Directory.Move(folder, destination);
                report(1);
                return;
            }
            catch (IOException) when (!Path.Exists(destination) && Directory.Exists(folder)) { }
        }
        var files = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => new FileInfo(f)).ToArray();
        var total = Math.Max(1, files.Sum(f => f.Length));
        long done = 0;
        var stage = Path.Combine(parent, $".mcpint-{Guid.NewGuid():N}");
        if (Path.Exists(stage)) throw Invalid(name);
        Directory.CreateDirectory(stage);
        try
        {
            foreach (var file in files)
            {
                token.ThrowIfCancellationRequested();
                var to = Path.Combine(stage, Path.GetRelativePath(folder, file.FullName));
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                await CopyFileAsync(file.FullName, to, p => report((done + file.Length * p) / total));
                done += file.Length;
            }
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, destination);
            report(1);
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    private async Task CopyFileAsync(string from, string to, Action<double> report)
    {
        await using var input = File.OpenRead(from);
        await using var output = File.Open(to, FileMode.CreateNew);
        var buffer = global::System.Buffers.ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            int bytes;
            while ((bytes = await input.ReadAsync(buffer.AsMemory(), token)) > 0)
            {
                await output.WriteAsync(buffer.AsMemory(0, bytes), token);
                report((double)input.Position / input.Length);
            }
        }
        finally { global::System.Buffers.ArrayPool<byte>.Shared.Return(buffer); }
    }
}
