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
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using BedrockBoot.Models.Pack.DllMods.ModsUpdaters;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using BedrockBoot.Standard.Entity.Game.Pack.Mods;
using BedrockBoot.Views.TaskItem;
using static BedrockBoot.Models.Pack.Game.Integration.IntegrationArchive;

namespace BedrockBoot.Models.Pack.Game.Integration;

internal sealed class IntegrationMods(IntegrationArchive archive, string temp, string config, CancellationToken token,
    IntegrationLeviCatalog? catalog = null, Func<string, string, CancellationToken, Task>? downloadFile = null)
{
    private readonly IntegrationLeviCatalog _catalog = catalog ?? new();
    private readonly string _ll = Path.Combine(config, "levilamina");
    private readonly GithubFilesDownloader _downloader = new();
    private readonly HashSet<string> _resolved = new(StringComparer.OrdinalIgnoreCase);

    internal async Task RestoreAsync(Dictionary<string, ZipArchiveEntry> entries, PackMods mods, PortableSettings settings,
        string target, PackInfo.GameVersionInfo game)
    {
        var files = new List<ModInfo>();
        var dllFolder = Path.Combine(config, "mods");
        foreach (var mod in mods.Dll.Values)
        {
            token.ThrowIfCancellationRequested();
            var file = Path.Combine(dllFolder, mod.File);
            if (File.Exists(file)) throw Invalid(mod.File);
            if (entries.TryGetValue("mods/dll.mods/" + mod.File, out var dll))
                await ExtractAsync(dll, file, token);
            else
            {
                if (mod.Info == null || !ValidRepo(mod.Info.Source) || !ValidTag(mod.Info.ReleaseTag)) throw Missing(mod.File);
                Directory.CreateDirectory(dllFolder);
                await Download($"https://{mod.Info.Source}/releases/download/{mod.Info.ReleaseTag}/{Uri.EscapeDataString(mod.File)}", file);
            }
            if (new FileInfo(file).Length == 0) throw Missing(mod.File);
            files.Add(new ModInfo
            {
                File = Path.Combine(target, "config", "BedrockBoot2", "mods", mod.File),
                IsEnabled = !settings.DisabledDlls.Contains(mod.File, StringComparer.OrdinalIgnoreCase),
                IsPreLoad = mod.Type == "preload", InjectDelay = mod.Delay
            });
        }
        if (files.Count > 0)
            await File.WriteAllBytesAsync(Path.Combine(config, "mods.json"), JsonSerializer.SerializeToUtf8Bytes(files, Json), token);

        var names = mods.Levi.Values.ToDictionary(m => m.Name, StringComparer.OrdinalIgnoreCase);
        var dllNames = mods.Dll.Values.Select(x => x.File).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var llMods = Path.Combine(_ll, "ll.mods");
        // 旧包可能同时携带来源和完整 DLL。仅有 manifest.json 或本地配置不能视为已安装。
        var embedded = entries.Keys.Select(p => p.Split('/'))
            .Where(p => p.Length >= 4 && p[0].Equals("mods", StringComparison.OrdinalIgnoreCase) &&
                p[1].Equals("ll.mods", StringComparison.OrdinalIgnoreCase) && p[^1].EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
            .Select(p => p[2]).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var overlays = new List<(ZipArchiveEntry Entry, string File)>();
        foreach (var (name, entry) in entries)
        {
            var path = name.Split('/');
            if (!path[0].Equals("mods", StringComparison.OrdinalIgnoreCase) || name.Equals("mods/manifest.json", StringComparison.OrdinalIgnoreCase)) continue;
            if (path.Length == 3 && path[1].Equals("dll.mods", StringComparison.OrdinalIgnoreCase) && dllNames.Contains(path[2])) continue;
            if (path.Length < 4 || !path[1].Equals("ll.mods", StringComparison.OrdinalIgnoreCase) || !names.TryGetValue(path[2], out var mod))
                throw Invalid(name);
            if (path[3].Equals(".bb", StringComparison.OrdinalIgnoreCase)) continue;
            var file = Path.Combine(llMods, mod.Name, string.Join('/', path.Skip(3)));
            if (mod.Info != null && !embedded.Contains(mod.Name)) overlays.Add((entry, file));
            else await ExtractAsync(entry, file, token);
        }
        if (names.Count == 0) return;
        var version = await PrepareLoader(entries, names, game);
        foreach (var mod in names.Values)
        {
            if (mod.MinLeviLaminaVersion is { Length: > 0 } min &&
                LeviLaminaVersionDb.CompareVersions(version.Split('-')[0], string.Join('.', min)) < 0) throw Missing(mod.Name);
            var dir = Path.Combine(llMods, mod.Name);
            if (!Directory.Exists(dir))
            {
                if (mod.Info == null || !ValidRepo(mod.Info.Source)) throw Missing(mod.Name);
                await RestoreSource(mod.Info, mod.Name, llMods, version);
            }
        }
        // 先还原发布包，再覆盖本地配置。仅替换本次临时目录内的文件，不对已有实例写入。
        foreach (var (entry, file) in overlays)
        {
            token.ThrowIfCancellationRequested();
            var staged = Path.Combine(temp, Path.GetRandomFileName());
            await ExtractAsync(entry, staged, token);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.Move(staged, file, true);
        }
        foreach (var mod in names.Values)
        {
            var dir = Path.Combine(llMods, mod.Name);
            var manifest = Local(dir);
            if (mod.Info != null && ValidRepo(mod.Info.Source))
                await LeviLaminaModsUpdater.WriteSourceJsonAsync(dir, manifest, new LeviModEntry { Id = mod.Info.Source, Name = manifest.Name });
        }
        await File.WriteAllBytesAsync(Path.Combine(_ll, "config.json"),
            JsonSerializer.SerializeToUtf8Bytes(new LeviLaminaLoaderConfig { IsEnable = settings.LeviEnabled ?? true }, Json), token);
    }

    private async Task<string> PrepareLoader(Dictionary<string, ZipArchiveEntry> entries, Dictionary<string, PackLeviMod> mods,
        PackInfo.GameVersionInfo game)
    {
        var core = Path.Combine(_ll, "ll.mods", "LeviLamina");
        var embedded = Directory.Exists(core);
        var version = embedded ? Local(core).Version?.TrimStart('v') : null;
        if (!embedded && mods.TryGetValue("LeviLamina", out var loader) && loader.Info is { } info)
            version = SourceVersion(info);
        if (string.IsNullOrEmpty(version))
        {
            var db = await _catalog.LoaderVersions().WaitAsync(token);
            version = db?.GetLatestLeviLaminaVersion(game.VersionStr);
        }
        if (!ValidTag(version) || Numbers(version!.Split('-', '+')[0]) == null) throw Missing("LeviLamina");
        var instance = new VersionConfig { VersionPath = Path.Combine(temp, "payload") };
        var preloader = "preloader/bin/PreLoader.dll";
        if (embedded && entries.TryGetValue(IntegrationPackager.LeviPath + preloader, out var pre) &&
            entries.TryGetValue(IntegrationPackager.LeviPath + "bedrock_runtime_data", out var data))
        {
            await ExtractAsync(pre, Path.Combine(_ll, preloader), token);
            await ExtractAsync(data, Path.Combine(_ll, "bedrock_runtime_data"), token);
        }
        else
        {
            var install = new LeviLamina.PackInstall(temp, embedded, archive.ExtractZipAsync, catalog?.LoaderManifest, downloadFile);
            await TaskInstallLeviLaminaItem.InstallForPackAsync(instance, version, install, token);
        }
        if (!LeviLamina.IsInstallModLoader(instance.VersionPath)) throw Missing("LeviLamina");
        return version;
    }

    private static LocalManifest Local(string folder)
    {
        var path = Path.Combine(folder, "manifest.json");
        if (!File.Exists(path) || new FileInfo(path).Length > TextLimit) throw Missing(Path.GetFileName(folder));
        var local = JsonSerializer.Deserialize<LocalManifest>(File.ReadAllText(path), Json) ?? throw Invalid(path);
        if (string.IsNullOrWhiteSpace(local.Name)) throw Invalid(path);
        if (!string.IsNullOrEmpty(local.Entry))
        {
            var entry = local.Entry.Replace('\\', '/');
            if (entry.StartsWith("./")) entry = entry[2..];
            ValidatePath(entry);
            if (!File.Exists(Path.Combine(folder, entry))) throw Missing(local.Name);
        }
        return local;
    }

    internal static (string Folder, LocalManifest Manifest) ResolveModRoot(string extracted, Asset asset,
        string expectedName, CancellationToken token)
    {
        // 只用客户端 placement.src 在已验证的解压目录中匹配，绝不按远端 dest 写文件。
        var sources = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in asset.Placements ?? [])
        {
            if (string.IsNullOrWhiteSpace(rule.Src)) continue;
            var src = rule.Src.Replace('\\', '/').TrimEnd('*').TrimEnd('/');
            if (src.StartsWith("./")) src = src[2..];
            if (rule.Type == "file" && src.EndsWith("/manifest.json", StringComparison.OrdinalIgnoreCase))
                src = src[..^"/manifest.json".Length];
            sources.Add(src.Length == 0 ? "." : src);
        }

        var candidates = new List<(string Folder, LocalManifest Manifest)>();
        foreach (var path in Directory.EnumerateFiles(extracted, "manifest.json", SearchOption.AllDirectories))
        {
            token.ThrowIfCancellationRequested();
            var folder = Path.GetDirectoryName(path)!;
            var relative = Path.GetRelativePath(extracted, folder).Replace('\\', '/');
            // 模组可以内置同名资源包，例如 Advancements/resource_packs/Advancements。
            if (relative.Split('/').Any(s => s.ToLowerInvariant() is "resource_packs" or "behavior_packs" or "skin_packs")) continue;
            LocalManifest manifest;
            try { manifest = Local(folder); }
            catch (Exception ex) when (ex is JsonException or InvalidDataException) { continue; }
            if (string.Equals(manifest.Platform, "server", StringComparison.OrdinalIgnoreCase)) continue;
            candidates.Add((relative, manifest));
        }

        var placed = candidates.Where(c => sources.Contains(c.Folder)).ToList();
        if (placed.Count > 0) candidates = placed;
        if (candidates.Count > 1)
            candidates = candidates.Where(c => string.Equals(c.Manifest.Name, expectedName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(Path.GetFileName(c.Folder), expectedName, StringComparison.OrdinalIgnoreCase)).ToList();
        if (candidates.Count != 1)
        {
            Console.WriteLine($"[Integration] {expectedName}: {string.Join(", ", candidates.Select(c => c.Folder))}");
            throw Missing(expectedName);
        }
        var selected = candidates[0];
        return (Path.GetFullPath(selected.Folder, extracted), selected.Manifest);
    }

    internal static bool ValidRepo(string? source) => source != null && Regex.IsMatch(source, @"\Agithub\.com/[a-zA-Z0-9_-]+/[a-zA-Z0-9_-][a-zA-Z0-9._-]*\z");
    internal static bool ValidTag(string? tag) => IsName(tag) && Regex.IsMatch(tag!, @"\A[a-zA-Z0-9_+.-]+\z");
    private static InvalidDataException Missing(string name) => new(string.Format(I18nManager.Instance["Integration.MissingMod"], name));
    private static string SourceVersion(PackModSource info) => !string.IsNullOrWhiteSpace(info.ReleaseTag)
        ? info.ReleaseTag.TrimStart('v') : string.Join('.', info.Version ?? []);

    internal static bool IsDownloadUrl(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == "https" && uri.IsDefaultPort && uri.UserInfo.Length == 0 &&
        uri.Host is "github.com" or "raw.githubusercontent.com";

    private async Task Download(string url, string file)
    {
        if (!IsDownloadUrl(url)) throw Invalid(url);
        if (downloadFile != null)
        {
            await downloadFile(url, file, token);
            return;
        }
        var success = await _downloader.DownloadAsync(url, file, cancellationToken: token);
        token.ThrowIfCancellationRequested();
        if (!success) throw Missing(url);
    }

    // 普通 LipClient 可执行安装脚本和任意放置规则。整合包只接受目录型模组，且只写入 ll.mods。
    private async Task RestoreSource(PackModSource info, string? name, string llMods, string loader, int depth = 0)
    {
        var id = info.Source;
        var version = SourceVersion(info);
        if (!ValidRepo(id) || !ValidTag(version) || depth > 12 || _resolved.Count > 100) throw Missing(id);
        if (!_resolved.Add(id + "@" + version)) return;
        if (info.Manifest != null && info.Manifest != $"https://levimc.org/api/v4/mods/{id}/index.json") throw Invalid(id);
        var detail = await _catalog.Detail(id).WaitAsync(token);
        var release = IntegrationLeviCatalog.FindRelease(detail, version) ?? throw Missing(id);
        version = release.Version.TrimStart('v', 'V');
        if (!ValidTag(version)) throw Missing(id);
        var label = IntegrationLeviCatalog.ClientLabel(release);
        var file = Path.Combine(temp, Path.GetRandomFileName());
        await Download(release.ManifestUrl.Replace("/blob/", "/raw/"), file);
        if (new FileInfo(file).Length > TextLimit) throw Invalid(id);
        var text = await File.ReadAllTextAsync(file, token);
        var config = LipToml.Parse(text) ?? JsonSerializer.Deserialize<LeviConfig>(text, Json);
        var variant = config?.Variants.FirstOrDefault(x => (x.Label ?? "") == label &&
            x.Side != "server" && x.Platform is "win-x64" or "windows-x64" or null or "") ?? throw Missing(id);
        foreach (var (key, spec) in variant.Dependencies ?? [])
        {
            var dep = key.Split('#')[0];
            if (dep == id) continue;
            if (dep.Equals(LeviModsSource.LeviLaminaModId, StringComparison.OrdinalIgnoreCase))
            {
                if (!LeviVersionSpec.Matches(loader, spec)) throw Missing(key);
                continue;
            }
            if (!ValidRepo(dep)) throw Invalid(key);
            var dependency = await _catalog.Detail(dep).WaitAsync(token);
            var selected = LeviVersionSpec.SelectBest(dependency.Versions
                .Where(v => IntegrationLeviCatalog.ClientLabel(v) != null && IsDownloadUrl(v.ManifestUrl))
                .Select(v => v.Version), spec) ?? throw Missing(dep);
            await RestoreSource(new PackModSource { Source = dep, ReleaseTag = selected }, null, llMods, loader, depth + 1);
        }
        var asset = variant.Assets?.FirstOrDefault(a => a.Urls?.Count > 0) ?? throw Missing(id);
        var url = asset.Urls[0].Replace("{{tooth}}", id).Replace("{{id}}", id).Replace("{{version}}", version);
        var zip = Path.Combine(temp, Path.GetRandomFileName());
        await Download(url, zip);
        var extracted = Path.Combine(temp, Path.GetRandomFileName());
        await archive.ExtractZipAsync(zip, extracted, token);
        var (source, local) = ResolveModRoot(extracted, asset, name ?? detail.Name, token);
        name ??= local.Name;
        if (!IsName(name)) throw Invalid(name);
        var to = Path.Combine(llMods, name);
        if (!Directory.Exists(to)) Directory.Move(source, to);
        else if (Local(to).Version != local.Version) throw Missing(name);
        await LeviLaminaModsUpdater.WriteSourceJsonAsync(to, local, detail);
    }
}
