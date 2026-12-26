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

using System.IO.Compression;
using BedrockBoot.Standard.Core;
using BedrockLauncher.Core;
using BedrockLauncher.Core.CoreOption;

namespace BedrockBoot.Core.Models.Helper;

public static class GamePackageInstaller
{
    private const string ManifestName = "AppxManifest.xml";
    private static readonly object InstanceGate = new();

    private static readonly char[] InvalidInstanceNameChars = "<>:\"/\\|?*".ToCharArray();
    private static readonly HashSet<string> WindowsDeviceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "NUL", "AUX", "PRN", "CONIN$", "CONOUT$"
    };

    public static bool IsValidInstanceName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name) || name.Length > 255) return false;
        if (name != name.Trim() || name is "." or ".." || name.EndsWith('.')) return false;
        if (Path.GetFileName(name) != name) return false;
        if (name.IndexOfAny(InvalidInstanceNameChars) >= 0 || name.Any(char.IsControl)) return false;

        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (WindowsDeviceNames.Contains(stem)) return false;
        if (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) ||
                                 stem.StartsWith("LPT", StringComparison.Ordinal)) &&
            "0123456789¹²³".Contains(stem[3]))
            return false;

        return true;
    }

    public static string GetInstallDirectory(string folder, string name, bool requireNew)
    {
        var versions = GameInfoHelper.GetVersionsPath(folder);
        var target = Path.Combine(versions, name);
        if (!requireNew) return target;
        lock (InstanceGate)
        {
            if (!IsValidInstanceName(name) ||
                !CacheFiles.IsPlainDirectory(versions) || !CacheFiles.IsKnownMissing(target))
                throw new IOException(BedrockBoot.Localization.Localizer.Get("Integration.Conflict"));
            CacheFiles.EnsurePlainDirectory(target);
        }
        return target;
    }

    public static Task InstallAsync(LocalGamePackageOptions options)
    {
#if WINDOWS
        if (options.Type == MinecraftBuildTypeVersion.UWP)
            options.InstallStates = new UwpInstallProgress(options, options.InstallStates);
#endif
        return CoreGlobal.BedrockCore.InstallPackageAsync(options);
    }

    public static string ReadUwpManifest(string packagePath)
    {
        using var archive = ZipFile.OpenRead(packagePath);
        using var reader = new StreamReader(GetManifestEntry(archive).Open());
        return reader.ReadToEnd();
    }

    private static ZipArchiveEntry GetManifestEntry(ZipArchive archive) =>
        archive.Entries.SingleOrDefault(entry => entry.FullName.Equals(ManifestName, StringComparison.OrdinalIgnoreCase))
        ?? throw new InvalidDataException($"{ManifestName} not found in the package root.");

#if WINDOWS
    // BLC 2.0.4.9 在 EditManifest 之后、RegisterAppxAsync 之前报告 Registering。
    // 必须同步恢复，不能用会异步派发的 Progress<T>，恢复失败则直接中止注册。
    private sealed class UwpInstallProgress(LocalGamePackageOptions options, IProgress<InstallStates>? progress)
        : IProgress<InstallStates>
    {
        public void Report(InstallStates state)
        {
            if (state == InstallStates.Registering)
            {
                using var archive = ZipFile.OpenRead(options.FileFullPath);
                var manifest = GetManifestEntry(archive);
                var staging = Path.Combine(options.InstallDstFolder, Path.GetRandomFileName());
                try
                {
                    manifest.ExtractToFile(staging);
                    File.Move(staging, Path.Combine(options.InstallDstFolder, ManifestName), overwrite: true);
                }
                finally
                {
                    File.Delete(staging);
                }
            }

            progress?.Report(state);
        }
    }
#endif
}
