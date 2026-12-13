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

using System.Text.Json;
using System.Xml;
using Round.SDK.Global;
using BedrockBoot.Standard.Entity.Game;
using BedrockLauncher.Core;

namespace BedrockBoot.Core.Models.Helper;

public static class PclSeImport
{
    private const int MaxDirectoryScan = 256;
    private const int MaxSources = 256;
    private static readonly StringComparer Comparer = OperatingSystem.IsWindows()
        ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static bool PathsEqual(string left, string right) =>
        PclSeDirectory.Normalize(left) is { } normalized && Comparer.Equals(normalized, PclSeDirectory.Normalize(right));

    public static List<string> Discover(string launcherRoot)
    {
        var roots = new HashSet<string>(Comparer);
        var current = PclSeDirectory.Normalize(launcherRoot);
        for (var i = 0; i < 5 && current != null; i++, current = Path.GetDirectoryName(current))
        {
            using var pcl = PclSeDirectory.Open(Path.Combine(current, "PCL"));
            using var config = pcl?.OpenFile("config.v1.yml");
            if (config == null) continue;

            var values = PclSeConfig.Read(config);
            var sources = new List<string>();
            if (values["BedrockFolder"].FirstOrDefault() is { } primary)
                sources.Add(primary);
            else
            {
                sources.Add(Path.Combine(".minecraft", "bedrock"));
                sources.Add(Path.Combine(".minecraft", "bedrock_versions"));
                sources.Add("bedrock_versions");
            }

            foreach (var external in values["BedrockExternalFolders"])
                sources.AddRange(external.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries));

            foreach (var source in sources.Distinct(Comparer).Take(MaxSources))
            {
                var path = PclSeDirectory.Normalize(source, current);
                if (path == null) continue;
                using var folder = PclSeDirectory.Open(path);
                if (folder == null) continue;
                var root = GetDataRoot(path);
                if (root != null && !roots.Contains(root) && FindInstances(root).Any())
                    roots.Add(root);
            }
        }

        return roots.ToList();
    }

    private static bool IsVersionContainer(string path) =>
        Comparer.Equals(Path.GetFileName(path), "versions") || Comparer.Equals(Path.GetFileName(path), "bedrock_versions");

    private static string? GetDataRoot(string path)
    {
        // 配置也可以直接指定 versions、extracted、单个版本或其 inner。
        if (Path.GetDirectoryName(path) == null) return null;
        if (Comparer.Equals(Path.GetFileName(path), "inner") && IsInstance(path))
            path = Path.GetDirectoryName(path)!;
        if (!IsVersionContainer(path) && !Comparer.Equals(Path.GetFileName(path), "extracted") &&
            (IsInstance(path) || IsInstance(Path.Combine(path, "inner"))))
        {
            if (Path.GetDirectoryName(path) is not { } parent) return null;
            path = parent;
        }
        if (Comparer.Equals(Path.GetFileName(path), "extracted"))
            path = Path.GetDirectoryName(path)!;
        return IsVersionContainer(path) ? Path.GetDirectoryName(path) : path;
    }

    // 导入与列表扫描共用入口。返回可执行文件所在的真实目录，启动、备份、更新都使用同一路径。
    internal static IEnumerable<string> FindInstances(string root)
    {
        var found = false;
        foreach (var name in new[] { "versions", "bedrock_versions", "" })
        {
            // 两种版本目录可以共存。仅在都无实例时，才检查根目录的直接子项。
            if (name.Length == 0 && found) yield break;
            var container = Path.Combine(root, name);
            foreach (var parent in new[] { container, Path.Combine(container, "extracted") })
            {
                foreach (var child in GetChildren(parent))
                {
                    var leaf = Path.GetFileName(child);
                    if (Comparer.Equals(leaf, "cache") || Comparer.Equals(leaf, "loaders") ||
                        Comparer.Equals(leaf, "extracted") || IsVersionContainer(child)) continue;

                    var path = child;
                    if (!IsInstance(path))
                    {
                        path = Path.Combine(child, "inner");
                        if (!IsInstance(path)) continue;
                    }
                    found = true;
                    yield return path;
                }
            }
        }
    }

    private static string[] GetChildren(string path)
    {
        using var directory = PclSeDirectory.Open(path);
        if (directory == null) return [];
        try
        {
            return Directory.EnumerateDirectories(directory.FullName).Take(MaxDirectoryScan).ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"枚举 PCLSE 目录失败（{path}）：{ex.Message}");
            return [];
        }
    }

    // 自动扫描不创建配置文件。启动或编辑时，调用方仍通过 SaveVersionConfig 保存。
    internal static VersionConfig ReadSavedConfig(string directory, string fileName)
    {
        using var folder = PclSeDirectory.Open(directory);
        using var file = folder?.OpenFile(fileName);
        if (file == null) return new VersionConfig();
        try
        {
            return JsonSerializer.Deserialize<VersionConfig>(file, JsonSerializerOption.Options) ?? new VersionConfig();
        }
        catch (JsonException)
        {
            return new VersionConfig();
        }
    }

    private static bool IsInstance(string path)
    {
        using var directory = PclSeDirectory.Open(path);
        return directory != null && ReadInstance(directory, out _) != null;
    }

    internal static VersionConfig.VersionInfo? ReadInstance(PclSeDirectory directory, out string bodyFile)
    {
        bodyFile = string.Empty;
        try
        {
            var path = directory.FullName;
            var exe = Directory.EnumerateFiles(path, "Minecraft*.exe").FirstOrDefault();
            if (exe == null) return null;
            using var executable = directory.OpenFile(Path.GetFileName(exe));
            if (executable == null) return null;

            using var gdk = directory.OpenFile("MicrosoftGame.Config");
            using var manifest = directory.OpenFile("appxmanifest.xml");
            PackageIdentity? identity = null;
            if (manifest != null && manifest.Length <= 2 * 1024 * 1024)
            {
                using var reader = new StreamReader(manifest);
                try
                {
                    identity = PackageIdentity.ParseFromXml(reader.ReadToEnd());
                }
                catch (XmlException) when (gdk != null)
                {
                    // GDK 可以只依靠 MicrosoftGame.Config 和版本目录名。
                }
            }

            if (gdk == null && string.IsNullOrEmpty(identity?.Version)) return null;
            var name = Comparer.Equals(Path.GetFileName(path), "inner")
                ? Path.GetFileName(Path.GetDirectoryName(path)) : Path.GetFileName(path);
            if (string.IsNullOrEmpty(name)) return null;
            bodyFile = Path.GetFileName(exe);
            return new VersionConfig.VersionInfo
            {
                VersionName = name,
                Version = string.IsNullOrEmpty(identity?.Version) ? name : identity.Version,
                BuildType = gdk != null ? MinecraftBuildTypeVersion.GDK : MinecraftBuildTypeVersion.UWP,
                VersionType = GameInfoHelper.GetVersionTypeWithPackName(identity?.Name ?? name)
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or XmlException)
        {
            Console.WriteLine($"检查 PCLSE 实例失败（{directory.FullName}）：{ex.Message}");
            return null;
        }
    }
}
