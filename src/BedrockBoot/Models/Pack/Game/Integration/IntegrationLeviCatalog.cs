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
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.Loaders;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using static BedrockBoot.Models.Pack.Game.Integration.IntegrationArchive;

namespace BedrockBoot.Models.Pack.Game.Integration;

// 每次导出只取一次索引。来源标记只帮助识别仓库，不能证明当前版本仍有客户端发布。
internal sealed class IntegrationLeviCatalog
{
    internal Func<Task<LeviModsIndexResponse>> Index { get; init; } = LeviModsSource.GetDataAsync;
    internal Func<string, Task<LeviModDetail>> Detail { get; init; } = LeviModsSource.GetModDetailAsync;
    internal Func<Task<LeviLaminaVersionDb?>> LoaderVersions { get; init; } = () => LeviLaminaVersionDb.FetchAsync();
    internal Func<string, Task<ToothJson?>> LoaderManifest { get; init; } = LeviLamina.FetchToothJsonAsync;
    private Task<LeviModsIndexResponse>? _index;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    internal static bool SameVersion(string? a, string? b)
    {
        if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
        a = a.Trim().TrimStart('v', 'V');
        b = b.Trim().TrimStart('v', 'V');
        if (a == b) return true;
        return Numbers(a.Split('-', '+')[0]) != null && Numbers(b.Split('-', '+')[0]) != null &&
               LeviLaminaVersionDb.CompareVersions(a, b) == 0;
    }

    internal static LeviModVersion? FindRelease(LeviModDetail? detail, string version) =>
        detail?.Versions?.FirstOrDefault(v => SameVersion(v.Version, version) && ClientLabel(v) != null &&
            IntegrationMods.IsDownloadUrl(v.ManifestUrl));

    internal static string? ClientLabel(LeviModVersion release)
    {
        if (release.Variants == null) return null;
        return release.Variants.OrderByDescending(pair => pair.Key == "client")
            .Where(pair => pair.Value?.Any(v => (v.Side == "client" || v.Side == null && pair.Key == "client") &&
                v.Platform is "win-x64" or "windows-x64" or null or "") == true)
            .Select(pair => pair.Key).FirstOrDefault();
    }

    internal async Task<PackModSource?> FindAsync(LocalManifest local, string? savedId, bool core, string game,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var version = local.Version?.Trim().TrimStart('v', 'V');
        if (!IntegrationMods.ValidTag(version) || Numbers(version!.Split('-', '+')[0]) == null) return null;
        try
        {
            if (core)
            {
                // 本体不在普通模组列表中。优先查客户端版本库，未收录的新版本再查发行清单。
                var db = await LoaderVersions().WaitAsync(Timeout, token);
                var exact = db?.GetLeviLaminaVersions(game).FirstOrDefault(v => SameVersion(v, version));
                if (exact == null)
                {
                    var tooth = await LoaderManifest(version).WaitAsync(Timeout, token);
                    if (tooth?.Variants?.Any(v => (v.Side == "client" || v.Label == "client") && v.Platform == "win-x64" &&
                            v.Dependencies?.ContainsKey("github.com/LiteLDev/PreLoader") == true &&
                            v.Dependencies.ContainsKey("github.com/LiteLDev/bedrock-runtime-data")) != true) return null;
                }
                return Source(LeviModsSource.LeviLaminaModId, exact ?? version);
            }

            string? id = savedId;
            if (!IntegrationMods.ValidRepo(id))
            {
                var index = await (_index ??= Index()).WaitAsync(Timeout, token);
                var named = index.Mods.Where(m => IntegrationMods.ValidRepo(m.Id) &&
                    (string.Equals(m.Name, local.Name, StringComparison.OrdinalIgnoreCase) ||
                     string.Equals(m.Id.Split('/')[^1], local.Name, StringComparison.OrdinalIgnoreCase))).ToList();
                if (named.Count > 1 && !string.IsNullOrWhiteSpace(local.Author))
                    named = named.Where(m => string.Equals(m.Owner, local.Author, StringComparison.OrdinalIgnoreCase)).ToList();
                if (named.Count != 1) return null;
                id = named[0].Id;
            }
            var detail = await Detail(id!).WaitAsync(Timeout, token);
            var release = FindRelease(detail, version);
            if (release == null || !IntegrationMods.ValidRepo(detail.Id)) return null;
            return Source(detail.Id, release.Version);
        }
        catch (Exception ex) when (!token.IsCancellationRequested)
        {
            Console.WriteLine($"[Integration] {local.Name} {version}: {ex.Message}");
            return null;
        }
    }

    private static PackModSource Source(string id, string version)
    {
        version = version.TrimStart('v', 'V');
        return new PackModSource
        {
            Source = id, Manifest = $"https://levimc.org/api/v4/mods/{id}/index.json",
            Version = Numbers(version.Split('-', '+')[0]), ReleaseTag = "v" + version
        };
    }
}
