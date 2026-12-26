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
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Platform;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using BedrockBoot.Standard.Entity.Game.Pack.Mods;
using BedrockBoot.Standard.Entity.Progress;
using BedrockLauncher.Core;
using static BedrockBoot.Models.Pack.Game.Integration.IntegrationArchive;

namespace BedrockBoot.Models.Pack.Game.Integration;

internal sealed record IntegrationExport(PackInfo Info, PackEnableConfig Include, string Readme = "",
    string Licence = "", string? Icon = null, string? User = null);

// 不序列化 VersionConfig：其中包含账号相关统计、本机路径、启动参数和提权选项。
internal sealed class PortableSettings
{
    public bool? ModsEnabled { get; set; }
    public bool? ShowConsole { get; set; }
    public bool? Overlay { get; set; }
    public VersionConfig.VisualEntry? Visual { get; set; }
    public VersionConfig.HttpPatchEntry? HttpPatch { get; set; }
    public bool? LeviEnabled { get; set; }
    public string[] DisabledDlls { get; set; } = [];
    public string? GameChannel { get; set; }
}

internal sealed class IntegrationPackager(VersionConfig instance, IntegrationLeviCatalog? catalog = null)
{
    private static readonly HashSet<string> IgnoredModDirectories = new(StringComparer.OrdinalIgnoreCase)
    {
        ".bb", ".git", "cache", "caches", ".cache", "__pycache__", "log", "logs", "tmp", "temp", "crashlogs", "crash-reports", "dumps"
    };
    internal const string SettingsFile = "config/bedrockboot2/config.json";
    internal const string LeviPath = "config/bedrockboot2/levilamina/";
    private readonly string _config = Path.Combine(instance.VersionPath!, "config", "BedrockBoot2");

    internal static PackInfo.GameVersionInfo Describe(VersionConfig.VersionInfo source)
    {
        var version = GameVersion(source.Version);
        return new()
        {
            BuildType = source.BuildType.ToString(), VersionStr = version,
            Version = Numbers(version) ?? throw Invalid(source.Version)
        };
    }

    internal async Task ExportAsync(IntegrationExport request, string destination, IProgress<IntegrationProgress> progress,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Validate(request.Info, request.Licence);
        destination = Path.GetFullPath(destination);
        if (!destination.EndsWith(".mcpint", StringComparison.OrdinalIgnoreCase)) throw Invalid(Path.GetFileName(destination));
        var temp = Path.Combine(Path.GetDirectoryName(destination)!, $".mcpint-{Guid.NewGuid():N}.tmp");
        var jobs = new Dictionary<string, Func<ZipArchiveEntry, Task>>(StringComparer.OrdinalIgnoreCase);
        var include = request.Include;
        var settings = new PortableSettings();
        if (include.IsEnableConfig)
        {
            settings.GameChannel = instance.Info.VersionType.ToString();
            settings.ModsEnabled = instance.Config.IsModes;
            settings.ShowConsole = instance.Config.IsConsole;
            settings.Overlay = instance.Config.IsEnableUiOverlay;
            settings.Visual = instance.Config.VisualConfig;
            settings.HttpPatch = instance.Config.HttpPatchConfig;
        }

        void AddBytes(string path, byte[] bytes, int limit = TextLimit)
        {
            if (bytes.Length > limit) throw Invalid(path);
            jobs.Add(path, async entry =>
            {
                await using var stream = entry.Open();
                await stream.WriteAsync(bytes, token);
            });
        }

        void AddFile(string path, string source)
        {
            ValidatePath(path);
            jobs.Add(path, entry => CopyAsync(source, entry, token));
        }

        void AddPacks(string root, string prefix, string suffix)
        {
            foreach (var folder in Folders(root))
            {
                token.ThrowIfCancellationRequested();
                var marker = suffix == ".mcworld" ? "level.dat" : "manifest.json";
                // 游戏中断建世界后会留下只有空子目录的壳；缺标记文件就不是完整的包，游戏不认、导入侧也不收，跳过。
                if (!File.Exists(Path.Combine(folder, marker)))
                {
                    Console.WriteLine($"[Integration] skipped {Path.GetRelativePath(root, folder)}: {marker} missing");
                    continue;
                }
                if (destination.StartsWith(Path.GetFullPath(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    throw Invalid(destination);
                var name = prefix + "/" + Path.GetFileName(folder);
                var path = name + suffix;
                for (var i = 2; jobs.ContainsKey(path); i++) path = $"{name} ({i}){suffix}";
                ValidatePath(path);
                jobs.Add(path, async entry =>
                {
                    await using var stream = entry.Open();
                    using var inner = new ZipArchive(stream, ZipArchiveMode.Create, true);
                    foreach (var file in Files(folder, token))
                    {
                        var relative = Path.GetRelativePath(folder, file).Replace('\\', '/');
                        ValidatePath(relative);
                        await CopyAsync(file, inner.CreateEntry(relative, CompressionLevel.Fastest), token);
                    }
                });
            }
        }

        progress.Report(new(1, I18nManager.Instance["Integration.Exporting"]));
        AddBytes("pack.json", JsonSerializer.SerializeToUtf8Bytes(request.Info, Json));
        if (request.Readme.Length > 0) AddBytes("README.md", Encoding.UTF8.GetBytes(request.Readme));
        if (request.Licence.Length > 0) AddBytes("LICENCE", Encoding.UTF8.GetBytes(request.Licence));
        var icon = await ReadIconAsync(request.Icon, token);
        if (icon != null) AddBytes("pack_icon.png", icon, IconLimit);

        if (include.IsEnableResourcePack || include.IsEnableBehaviorPack || include.IsEnableSkinPack || include.IsEnableArchive)
        {
            var uwp = instance.Info.BuildType == MinecraftBuildTypeVersion.UWP;
            var users = uwp ? ["Shared"] : request.User == null ? IsolationCore.GetInstanceUsers(instance) :
                new[] { "Shared", request.User }.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            foreach (var user in users)
            {
                if (!IsName(user)) throw Invalid(user);
                var mojang = IsolationCore.GetMojangFolder(instance, user);
                if (include.IsEnableResourcePack) AddPacks(Path.Combine(mojang, "resource_packs"), "packs/resource_packs", ".mcpack");
                if (include.IsEnableBehaviorPack) AddPacks(Path.Combine(mojang, "behavior_packs"), "packs/behavior_packs", ".mcpack");
                if (include.IsEnableSkinPack) AddPacks(Path.Combine(mojang, "skin_packs"), "packs/skin_packs", ".mcpack");
                if (include.IsEnableArchive && (uwp || user != "Shared")) AddPacks(Path.Combine(mojang, "minecraftWorlds"), "worlds", ".mcworld");
            }
        }
        if (include.IsEnableCapes) AddPacks(Path.Combine(_config, "capes"), "packs/cape_packs", ".mccapes");
        var mods = new PackMods();
        if (include.IsEnableDllFile) AddDlls(mods, settings, AddFile, token);
        if (include.IsEnableLeviLamina) await AddLeviAsync(mods, settings, AddFile, progress, token);
        AddBytes("mods/manifest.json", JsonSerializer.SerializeToUtf8Bytes(mods, Json));
        if (include.IsEnableConfig || settings.DisabledDlls.Length > 0 || settings.LeviEnabled.HasValue)
            AddBytes(SettingsFile, JsonSerializer.SerializeToUtf8Bytes(settings, Json));

        try
        {
            using (var zip = new ZipArchive(new FileStream(temp, FileMode.CreateNew, FileAccess.Write), ZipArchiveMode.Create))
            {
                var done = 0;
                foreach (var (name, write) in jobs)
                {
                    token.ThrowIfCancellationRequested();
                    progress.Report(new(5 + 93d * done++ / jobs.Count, $"{I18nManager.Instance["Integration.Exporting"]} · {name}"));
                    var nested = name.StartsWith("packs/") || name.StartsWith("worlds/");
                    await write(zip.CreateEntry(name, nested ? CompressionLevel.NoCompression : CompressionLevel.Fastest));
                }
            }
            Preview(temp);
            token.ThrowIfCancellationRequested();
            File.Move(temp, destination, true);
        }
        finally { File.Delete(temp); }
    }

    private async Task<byte[]?> ReadIconAsync(string? selected, CancellationToken token)
    {
        var inherit = string.IsNullOrWhiteSpace(selected);
        var path = inherit ? IconHelper.GetGameIconUrl(instance) : selected!;
        if (inherit && path.StartsWith("avares://", StringComparison.OrdinalIgnoreCase))
        {
            using var stream = new StandardAssetLoader().Open(new Uri(path));
            using var buffer = new MemoryStream();
            await stream.CopyToAsync(buffer, token);
            return ValidateIcon(buffer.ToArray());
        }
        if (inherit)
        {
            if (!File.Exists(path)) path = Uri.UnescapeDataString(path);
            if (!Path.IsPathRooted(path)) path = Path.Combine(instance.VersionPath!, path);
            if (!File.Exists(path)) path = Path.Combine(_config, "pack_icon.png");
            if (!File.Exists(path)) return null;
        }
        if (new FileInfo(path).Length > IconLimit) throw Invalid("pack_icon.png");
        return ValidateIcon(await File.ReadAllBytesAsync(path, token), inherit);
    }

    private void AddDlls(PackMods mods, PortableSettings settings, Action<string, string> add, CancellationToken token)
    {
        var folder = Path.Combine(_config, "mods");
        if (!Directory.Exists(folder)) return;
        var saved = ReadLocal<List<ModInfo>>(Path.Combine(_config, "mods.json")) ?? [];
        var disabled = new List<string>();
        foreach (var file in Directory.EnumerateFiles(folder).Where(f => f.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)))
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(file);
            var mod = saved.FirstOrDefault(m => string.Equals(Path.GetFileName(m.File), name, StringComparison.OrdinalIgnoreCase));
            if (mod?.IsEnabled == false) disabled.Add(name);
            mods.Dll.Add(name, new() { File = name, Type = mod?.IsPreLoad == true ? "preload" : "hotInject", Delay = mod?.InjectDelay ?? 0 });
            add("mods/dll.mods/" + name, file);
        }
        settings.DisabledDlls = disabled.ToArray();
    }

    private async Task AddLeviAsync(PackMods mods, PortableSettings settings, Action<string, string> add,
        IProgress<IntegrationProgress> progress, CancellationToken token)
    {
        var root = Path.Combine(_config, "levilamina");
        var folder = Path.Combine(root, "ll.mods");
        var directories = Folders(folder, true).ToList();
        if (directories.Count == 0) return;
        var core = ReadLocal<LocalManifest>(Path.Combine(folder, "LeviLamina", "manifest.json"));
        var version = Numbers(core?.Version?.TrimStart('v', 'V').Split('-', '+')[0]);
        if (version == null || !LeviLamina.IsInstallModLoader(instance.VersionPath!)) throw Invalid("LeviLamina");
        settings.LeviEnabled = ReadLocal<LeviLaminaLoaderConfig>(Path.Combine(root, "config.json"))?.IsEnable ?? true;
        var sources = catalog ?? new IntegrationLeviCatalog();
        var game = GameVersion(instance.Info.Version);
        var done = 0;
        foreach (var dir in directories)
        {
            token.ThrowIfCancellationRequested();
            var name = Path.GetFileName(dir);
            progress.Report(new(2 + 3d * done++ / directories.Count, $"{I18nManager.Instance["Integration.Mods"]} · {name}"));
            var manifest = ReadLocal<LocalManifest>(Path.Combine(dir, "manifest.json")) ?? throw Invalid(name);
            var isCore = name.Equals("LeviLamina", StringComparison.OrdinalIgnoreCase);
            string? savedId = null;
            try { savedId = ReadLocal<ModSourceInfo>(Path.Combine(dir, ".bb", "source.json"))?.Id; }
            catch (JsonException ex) { Console.WriteLine($"[Integration] {name}: {ex.Message}"); }
            var source = await sources.FindAsync(manifest, savedId, isCore, game, token);
            if (isCore && source == null)
            {
                add(LeviPath + "preloader/bin/PreLoader.dll", Path.Combine(root, "preloader", "bin", "PreLoader.dll"));
                add(LeviPath + "bedrock_runtime_data", Path.Combine(root, "bedrock_runtime_data"));
            }
            var key = source?.Source[11..] ?? $"{manifest.Author}/{name}";
            if (mods.Levi.ContainsKey(key)) key += "/" + name;
            mods.Levi.Add(key, new() { Name = name, MinLeviLaminaVersion = isCore ? null : version, Info = source });
            foreach (var file in Files(dir, token, true))
            {
                if (source != null && file.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
                var relative = Path.GetRelativePath(dir, file).Replace('\\', '/');
                add($"mods/ll.mods/{name}/{relative}", file);
            }
        }
    }

    private static T? ReadLocal<T>(string file) where T : class
    {
        if (!File.Exists(file)) return null;
        if (CacheFiles.Describe(Path.GetDirectoryName(file)!, file) is not { Bytes: <= TextLimit }) throw Invalid(file);
        return JsonSerializer.Deserialize<T>(File.ReadAllText(file), Json);
    }

    private static IEnumerable<string> Folders(string root, bool mod = false)
    {
        if (!Directory.Exists(root)) yield break;
        if (!CacheFiles.IsPlainDirectory(root)) throw Invalid(root);
        foreach (var child in Directory.EnumerateDirectories(root))
        {
            if (mod && IgnoredModDirectories.Contains(Path.GetFileName(child))) continue;
            if (!CacheFiles.IsPlainDirectory(child)) throw Invalid(child);
            yield return child;
        }
    }

    private static IEnumerable<string> Files(string root, CancellationToken token, bool mod = false)
    {
        foreach (var file in Directory.EnumerateFiles(root))
        {
            token.ThrowIfCancellationRequested();
            if (mod && Path.GetExtension(file).ToLowerInvariant() is ".log" or ".tmp" or ".dmp" or ".pdb") continue;
            yield return file;
        }
        foreach (var dir in Folders(root, mod))
            foreach (var file in Files(dir, token, mod)) yield return file;
    }

    private static async Task CopyAsync(string source, ZipArchiveEntry entry, CancellationToken token)
    {
        if (CacheFiles.Describe(Path.GetDirectoryName(source)!, source) == null) throw Invalid(source);
        await using var file = File.OpenRead(source);
        await using var stream = entry.Open();
        await file.CopyToAsync(stream, token);
    }
}
