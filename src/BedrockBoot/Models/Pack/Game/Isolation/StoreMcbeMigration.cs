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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.Models.Pack.Game.Isolation;

public class StoreMcbeUserInfo
{
    public required string Xuid { get; init; }
    public int WorldCount { get; init; }
}

public class StoreMcbeSourceInfo
{
    public required string SourcePath { get; init; }
    public required bool IsPreview { get; init; }
    public int WorldCount { get; init; }
    public int UserFolderCount { get; init; }
    public bool HasSharedPacks { get; init; }
    public bool HasPremiumCache { get; init; }
    public List<StoreMcbeUserInfo> Users { get; init; } = new();
}

public class StoreMcbeMigrationConfig
{
    public required string SourcePath { get; init; }
    public required VersionConfig TargetVersionConfig { get; init; }
    public bool IncludeUsersData { get; init; } = true;
    public bool IncludeSharedPacks { get; init; } = true;
    public bool IncludePremiumCache { get; init; } = true;
    public IReadOnlyList<string>? SelectedUserXuids { get; init; }
    public string? TargetUserXuid { get; init; }
}

public class StoreMcbeMigrationResult
{
    public int CopiedFiles { get; init; }
    public int FailedFiles { get; init; }
}

public static class StoreMcbeMigration
{
    public static List<StoreMcbeSourceInfo> DetectSources()
    {
        var results = new List<StoreMcbeSourceInfo>();
        if (!OperatingSystem.IsWindows()) return results;

        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrWhiteSpace(appData)) return results;

        var candidates = new (string FolderName, bool IsPreview)[]
        {
            ("Minecraft Bedrock", false),
            ("Minecraft Bedrock Preview", true)
        };

        foreach (var (folderName, isPreview) in candidates)
        {
            var sourcePath = Path.Combine(appData, folderName);
            if (!Directory.Exists(sourcePath)) continue;

            var usersDir = Path.Combine(sourcePath, "Users");
            var premiumDir = Path.Combine(sourcePath, "premium_cache");
            var hasEntFiles = SafeGetFiles(sourcePath, "*.ent", SearchOption.TopDirectoryOnly).Length > 0;

            if (!Directory.Exists(usersDir) && !Directory.Exists(premiumDir) && !hasEntFiles)
                continue;

            var users = EnumerateUsers(usersDir);
            var worldCount = users.Sum(u => u.WorldCount);

            var hasShared = Directory.Exists(Path.Combine(usersDir, "Shared"));
            var hasPremium = Directory.Exists(premiumDir) || hasEntFiles;

            results.Add(new StoreMcbeSourceInfo
            {
                SourcePath = sourcePath,
                IsPreview = isPreview,
                WorldCount = worldCount,
                UserFolderCount = users.Count,
                HasSharedPacks = hasShared,
                HasPremiumCache = hasPremium,
                Users = users
            });
        }

        return results;
    }

    public static List<StoreMcbeUserInfo> GetTargetUsers(VersionConfig target)
    {
        var targetRoot = IsolationCore.GetRealPath(target);
        return EnumerateUsers(Path.Combine(targetRoot, "Users"));
    }

    private static List<StoreMcbeUserInfo> EnumerateUsers(string usersDir)
    {
        var users = new List<StoreMcbeUserInfo>();
        if (!Directory.Exists(usersDir)) return users;

        foreach (var userDir in SafeGetDirectories(usersDir))
        {
            var xuid = Path.GetFileName(userDir);
            if (string.Equals(xuid, "Shared", StringComparison.OrdinalIgnoreCase)) continue;

            var worldCount = 0;
            var worldsDir = Path.Combine(userDir, "games", "com.mojang", "minecraftWorlds");
            if (Directory.Exists(worldsDir))
            {
                foreach (var worldDir in SafeGetDirectories(worldsDir))
                {
                    if (File.Exists(Path.Combine(worldDir, "level.dat")) ||
                        File.Exists(Path.Combine(worldDir, "levelname.txt")))
                        worldCount++;
                }
            }

            users.Add(new StoreMcbeUserInfo
            {
                Xuid = xuid,
                WorldCount = worldCount
            });
        }

        return users
            .OrderByDescending(u => u.WorldCount)
            .ThenBy(u => u.Xuid, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static bool IsMinecraftRunning()
    {
        try
        {
            return Process.GetProcessesByName("Minecraft.Windows").Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsSameDirectory(string pathA, string pathB)
    {
        if (string.IsNullOrWhiteSpace(pathA) || string.IsNullOrWhiteSpace(pathB)) return false;

        try
        {
            var normalizedA = Path.GetFullPath(pathA).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var normalizedB = Path.GetFullPath(pathB).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            return string.Equals(normalizedA, normalizedB, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }

    public static async Task<StoreMcbeMigrationResult> MigrateAsync(
        StoreMcbeMigrationConfig config,
        IProgress<MigrationProgress>? progress = null)
    {
        if (!Directory.Exists(config.SourcePath))
            throw new DirectoryNotFoundException($"Source directory not found: {config.SourcePath}");

        var targetRoot = IsolationCore.GetRealPath(config.TargetVersionConfig);
        if (IsSameDirectory(config.SourcePath, targetRoot))
            throw new InvalidOperationException("Source and target directories are the same.");

        Directory.CreateDirectory(targetRoot);

        var copyPlan = await Task.Run(() => BuildCopyPlan(config, targetRoot));
        var totalFiles = copyPlan.Count;

        progress?.Report(new MigrationProgress
        {
            FileCountTotal = totalFiles,
            CurrentFile = 0,
            Status = I18nManager.Instance["Isolation.Migration.Start"],
            CurrentType = "",
            Percentage = totalFiles == 0 ? 100 : 0
        });

        var copiedFiles = 0;
        var failedFiles = 0;
        var processedFiles = 0;

        const int batchSize = 50;
        for (var i = 0; i < totalFiles; i += batchSize)
        {
            var batch = copyPlan.Skip(i).Take(batchSize).ToList();
            await Task.Run(() =>
            {
                foreach (var (sourceFile, targetFile, category) in batch)
                {
                    try
                    {
                        var targetDir = Path.GetDirectoryName(targetFile);
                        if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                            Directory.CreateDirectory(targetDir);

                        File.Copy(sourceFile, targetFile, true);
                        copiedFiles++;
                    }
                    catch (Exception ex)
                    {
                        failedFiles++;
                        Console.WriteLine($@"Store MCBE migration copy failed: {sourceFile} -> {targetFile}, error: {ex.Message}");
                    }
                    finally
                    {
                        processedFiles++;
                        if (processedFiles % 25 == 0 || processedFiles == totalFiles)
                        {
                            progress?.Report(new MigrationProgress
                            {
                                FileCountTotal = totalFiles,
                                CurrentFile = processedFiles,
                                Status = string.Format(
                                    I18nManager.Instance["Isolation.Migration.MigratingFile"],
                                    category,
                                    Path.GetFileName(sourceFile)),
                                CurrentType = category,
                                Percentage = totalFiles > 0 ? (double)processedFiles / totalFiles * 100 : 100
                            });
                        }
                    }
                }
            });
        }

        progress?.Report(new MigrationProgress
        {
            FileCountTotal = totalFiles,
            CurrentFile = processedFiles,
            Status = I18nManager.Instance["Isolation.Migration.AllDone"],
            IsCompleted = true,
            Percentage = 100
        });

        return new StoreMcbeMigrationResult
        {
            CopiedFiles = copiedFiles,
            FailedFiles = failedFiles
        };
    }

    private static List<(string SourceFile, string TargetFile, string Category)> BuildCopyPlan(
        StoreMcbeMigrationConfig config,
        string targetRoot)
    {
        var items = new List<(string SourceFile, string TargetFile, string Category)>();
        var i18n = I18nManager.Instance;

        var usersDir = Path.Combine(config.SourcePath, "Users");
        if (config.IncludeUsersData && Directory.Exists(usersDir))
        {
            var category = i18n["Isolation.Migration.Type.Saves"];
            var selectedSet = config.SelectedUserXuids != null
                ? new HashSet<string>(config.SelectedUserXuids, StringComparer.OrdinalIgnoreCase)
                : null;

            var matchedDirs = SafeGetDirectories(usersDir)
                .Where(d =>
                {
                    var name = Path.GetFileName(d);
                    if (string.Equals(name, "Shared", StringComparison.OrdinalIgnoreCase)) return false;
                    return selectedSet == null || selectedSet.Contains(name);
                })
                .ToList();

            var overrideTargetXuid = matchedDirs.Count == 1 && !string.IsNullOrWhiteSpace(config.TargetUserXuid)
                ? config.TargetUserXuid.Trim()
                : null;

            foreach (var userDir in matchedDirs)
            {
                var targetFolderName = overrideTargetXuid ?? Path.GetFileName(userDir);
                var targetUserDir = Path.Combine(targetRoot, "Users", targetFolderName);
                AddDirectoryFiles(userDir, targetUserDir, category, items);
            }
        }

        if (config.IncludeSharedPacks)
        {
            var sharedDir = Path.Combine(usersDir, "Shared");
            if (Directory.Exists(sharedDir))
            {
                var category = i18n["Isolation.Migration.Type.Resources"];
                var targetSharedDir = Path.Combine(targetRoot, "Users", "Shared");
                AddDirectoryFiles(sharedDir, targetSharedDir, category, items);
            }
        }

        if (config.IncludePremiumCache)
        {
            var otherCategory = i18n["Isolation.Migration.Type.Other"];
            var premiumDir = Path.Combine(config.SourcePath, "premium_cache");
            if (Directory.Exists(premiumDir))
            {
                var targetPremiumDir = Path.Combine(targetRoot, "premium_cache");
                AddDirectoryFiles(premiumDir, targetPremiumDir, otherCategory, items);
            }

            foreach (var entFile in SafeGetFiles(config.SourcePath, "*.ent", SearchOption.TopDirectoryOnly))
            {
                items.Add((entFile, Path.Combine(targetRoot, Path.GetFileName(entFile)), otherCategory));
            }
        }

        return items;
    }

    private static void AddDirectoryFiles(
        string sourceDir,
        string targetDir,
        string category,
        List<(string SourceFile, string TargetFile, string Category)> items)
    {
        foreach (var file in SafeGetFiles(sourceDir, "*", SearchOption.AllDirectories))
        {
            var relativePath = Path.GetRelativePath(sourceDir, file);
            items.Add((file, Path.Combine(targetDir, relativePath), category));
        }
    }

    private static string[] SafeGetDirectories(string path)
    {
        try
        {
            return Directory.GetDirectories(path);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static string[] SafeGetFiles(string path, string searchPattern, SearchOption searchOption)
    {
        try
        {
            return Directory.GetFiles(path, searchPattern, searchOption);
        }
        catch
        {
            return Array.Empty<string>();
        }
    }
}
