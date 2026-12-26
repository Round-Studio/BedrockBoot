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
using System.Buffers;
using System.Collections.Generic;
using ICSharpCode.SharpZipLib.Checksum;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using BedrockBoot.Standard.Entity.Game.Pack.Integration;
using SkiaSharp;

namespace BedrockBoot.Models.Pack.Game.Integration;

internal sealed record IntegrationPreview(PackInfo Info, string Readme, string Licence, byte[]? Icon,
    bool HasWorlds, bool HasMods, string Metadata, PortableSettings Settings);

// 外层整合包和所有嵌套包共用一个展开预算。只在本次任务独占的空目录中解压。
internal sealed class IntegrationArchive
{
    internal const int TextLimit = 1024 * 1024;
    internal const int IconLimit = 8 * TextLimit;
    private long _bytesLeft = 32L * 1024 * TextLimit;
    private int _entriesLeft = 200000;
    internal static readonly JsonSerializerOptions Json = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true,
        AllowDuplicateProperties = false, WriteIndented = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    internal static InvalidDataException Invalid(string name) =>
        new(string.Format(I18nManager.Instance["Integration.Invalid"], name));

    internal static bool IsName(string? name) => !string.IsNullOrWhiteSpace(name) && name.Length <= 255 &&
        name == name.Trim() && !name.EndsWith('.') && name.IndexOfAny("<>:\"/\\|?*".ToCharArray()) < 0 &&
        !name.Any(char.IsControl) && !IsDevice(name.Split('.')[0].TrimEnd().ToUpperInvariant());

    private static bool IsDevice(string stem) => stem is "CON" or "NUL" or "AUX" or "PRN" or "CONIN$" or "CONOUT$" ||
        stem.Length == 4 && stem[..3] is "COM" or "LPT" && "0123456789¹²³".Contains(stem[3]);

    internal static void ValidatePath(string path)
    {
        var parts = path.Split('/');
        if (parts.Length > 64 || parts.Any(p => !IsName(p))) throw Invalid(path);
    }

    internal Dictionary<string, ZipArchiveEntry> Index(ZipArchive zip, CancellationToken token = default)
    {
        var result = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var path = entry.FullName.Replace('\\', '/');
            var directory = path.EndsWith('/');
            if (directory) path = path[..^1];
            ValidatePath(path);
            if (!seen.Add(path) || (entry.ExternalAttributes & 0xF0000000) == 0xA0000000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0 || directory && entry.Length != 0)
                throw Invalid(path);
            // 多个模组各自解压独立 ZIP，但共用整合包的展开预算。
            if (Interlocked.Decrement(ref _entriesLeft) < 0 || entry.Length < 0 ||
                Interlocked.Add(ref _bytesLeft, -entry.Length) < 0)
                throw new InvalidDataException(I18nManager.Instance["Integration.Limit"]);
            if (!directory) result.Add(path, entry);
        }
        return result;
    }

    internal static byte[] Read(ZipArchiveEntry entry, int limit = TextLimit)
    {
        if (entry.Length > limit) throw Invalid(entry.FullName);
        using var stream = entry.Open();
        var bytes = new byte[(int)entry.Length];
        stream.ReadExactly(bytes);
        var crc = new Crc32();
        crc.Update(bytes);
        if (stream.ReadByte() != -1 || crc.Value != entry.Crc32) throw Invalid(entry.FullName);
        return bytes;
    }

    internal static string Text(ZipArchiveEntry entry) => new UTF8Encoding(false, true).GetString(Read(entry)).TrimStart('\uFEFF');

    internal static byte[] ValidateIcon(byte[] icon, bool convertInstanceIcon = false)
    {
        using var data = SKData.CreateCopy(icon);
        using var codec = SKCodec.Create(data);
        if (codec == null || codec.Info.Width > 4096 || codec.Info.Height > 4096 ||
            !convertInstanceIcon && codec.EncodedFormat != SKEncodedImageFormat.Png)
            throw new InvalidDataException(I18nManager.Instance["Integration.Image"]);
        using var bitmap = new SKBitmap(codec.Info);
        if (codec.GetPixels(bitmap.Info, bitmap.GetPixels()) != SKCodecResult.Success)
            throw new InvalidDataException(I18nManager.Instance["Integration.Image"]);
        if (codec.EncodedFormat == SKEncodedImageFormat.Png) return icon;
        using var png = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return png?.ToArray() ?? throw new InvalidDataException(I18nManager.Instance["Integration.Image"]);
    }

    internal static async Task ExtractAsync(ZipArchiveEntry entry, string file, CancellationToken token,
        Action<double>? progress = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        await using var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        await using var input = entry.Open();
        var crc = new Crc32();
        var buffer = ArrayPool<byte>.Shared.Rent(81920);
        try
        {
            int count;
            while ((count = await input.ReadAsync(buffer.AsMemory(), token)) > 0)
            {
                if (count > entry.Length - output.Position) throw Invalid(entry.FullName);
                crc.Update(new ArraySegment<byte>(buffer, 0, count));
                await output.WriteAsync(buffer.AsMemory(0, count), token);
                progress?.Invoke((double)output.Position / entry.Length);
            }
            if (output.Position != entry.Length || crc.Value != entry.Crc32) throw Invalid(entry.FullName);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    internal static Action<double> Throttle(Action<double> report)
    {
        long next = 0;
        return value =>
        {
            var now = Environment.TickCount64;
            if (value < 1 && now < next) return;
            next = now + 80;
            report(value);
        };
    }

    internal Task ExtractZipAsync(string file, string directory, CancellationToken token) =>
        ExtractZipAsync(file, directory, token, null);

    internal async Task ExtractZipAsync(string file, string directory, CancellationToken token, Action<double>? report)
    {
        using var archive = ZipFile.OpenRead(file);
        var entries = Index(archive, token);
        var total = Math.Max(1, entries.Values.Sum(e => e.Length));
        long done = 0;
        var update = report == null ? null : Throttle(report);
        foreach (var (name, entry) in entries)
        {
            await ExtractAsync(entry, Path.Combine(directory, name), token,
                update == null ? null : fraction => update((done + fraction * entry.Length) / total));
            done += entry.Length;
        }
        update?.Invoke(1);
    }

    internal static int[]? Numbers(string? text)
    {
        if (string.IsNullOrEmpty(text)) return null;
        var parts = text.Split('.');
        if (parts.Length is < 2 or > 4) return null;
        var result = new int[parts.Length];
        for (var i = 0; i < parts.Length; i++)
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out result[i])) return null;
        return result;
    }

    // 商店版本 1.26.6002.0 与展示版本 1.26.60.02 是同一构建；不能直接删掉所有点号或零。
    internal static string GameVersion(string id)
    {
        var parts = id.Split('.');
        if (parts.Length == 3 && parts[2].Length <= 2) return id + ".00";
        if (parts.Length is 3 or 4 && parts[2].Length > 2 && (parts.Length == 3 || parts[3] == "0"))
            return $"{parts[0]}.{parts[1]}.{parts[2][..^2]}.{parts[2][^2..]}";
        return id;
    }

    internal static void Validate(PackInfo info, string licence)
    {
        if (info.PackVersion != 2) throw new InvalidDataException(I18nManager.Instance["Integration.Unsupported"]);
        if (string.IsNullOrWhiteSpace(info.Name) || info.Name.Length > 256 || info.Name.Any(char.IsControl) ||
            info.Version is not { Length: 4 } || info.Version.Any(x => x < 0) ||
            info.Authors == null || info.Authors.Any(a => string.IsNullOrWhiteSpace(a?.Name) || a.Links == null) ||
            info.VersionInfo?.BuildType is not ("GDK" or "UWP") || info.VersionInfo.Version == null ||
            Numbers(info.VersionInfo.VersionStr) is not { } numbers || !numbers.SequenceEqual(info.VersionInfo.Version))
            throw Invalid("pack.json");
        if (info.MostAllowLicence && string.IsNullOrWhiteSpace(licence))
            throw new InvalidDataException(I18nManager.Instance["Integration.LicenceRequired"]);
    }

    internal static IntegrationPreview Preview(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        return Preview(new IntegrationArchive().Index(zip));
    }

    internal static IntegrationPreview Preview(Dictionary<string, ZipArchiveEntry> entries)
    {
        if (!entries.TryGetValue("pack.json", out var root)) throw Invalid("pack.json");
        var json = Text(root);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
        if (!doc.RootElement.TryGetProperty("packVersion", out var version) || version.GetInt32() != 2)
            throw new InvalidDataException(I18nManager.Instance["Integration.Unsupported"]);
        var info = JsonSerializer.Deserialize<PackInfo>(json, Json) ?? throw Invalid("pack.json");
        var licence = entries.TryGetValue("LICENCE", out var terms) ? Text(terms) : "";
        Validate(info, licence);
        var readme = entries.TryGetValue("README.md", out var description) ? Text(description) : "";
        var icon = entries.TryGetValue("pack_icon.png", out var png) ? Read(png, IconLimit) : null;
        if (icon != null) ValidateIcon(icon);
        var mods = entries.TryGetValue("mods/manifest.json", out var manifest) ? Text(manifest) : "";
        var hasMods = entries.Keys.Any(p => p.StartsWith("mods/", StringComparison.OrdinalIgnoreCase) &&
            !p.Equals("mods/manifest.json", StringComparison.OrdinalIgnoreCase));
        if (hasMods && manifest == null) throw Invalid("mods/manifest.json");
        if (manifest != null)
        {
            var parsed = ParseMods(mods);
            hasMods |= parsed.Dll.Count + parsed.Levi.Count > 0;
        }
        return new(info, readme, licence, icon, entries.Keys.Any(p => p.StartsWith("worlds/", StringComparison.OrdinalIgnoreCase)),
            hasMods, json + "\n" + mods, ReadSettings(entries));
    }

    private static PortableSettings ReadSettings(Dictionary<string, ZipArchiveEntry> entries)
    {
        if (!entries.TryGetValue(IntegrationPackager.SettingsFile, out var file)) return new();
        var settings = JsonSerializer.Deserialize<PortableSettings>(Text(file), Json) ?? throw Invalid(file.FullName);
        if (settings.DisabledDlls == null || settings.Visual != null && !Enum.IsDefined(settings.Visual.RenderBackend))
            throw Invalid(file.FullName);
        return settings;
    }

    internal static PackMods ParseMods(string json)
    {
        var mods = new PackMods();
        var root = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(json, Json) ?? throw Invalid("mods/manifest.json");
        ReadGroup("dll.mods", mods.Dll, m => m.File);
        ReadGroup("ll.mods", mods.Levi, m => m.Name);
        if (mods.Dll.Any(pair => !IsName(pair.Value.File) || !pair.Value.File.EndsWith(".dll", StringComparison.OrdinalIgnoreCase) ||
                pair.Value.Type is not ("hotInject" or "preload") || pair.Value.Delay < 0) ||
            mods.Levi.Values.Any(m => !IsName(m.Name) || m.MinLeviLaminaVersion?.Any(n => n < 0) == true))
            throw Invalid("mods/manifest.json");
        return mods;

        // 规范示例在数组内写键值对。兼容对象、条目数组和单键对象数组，导出统一保留键名。
        void ReadGroup<T>(string group, Dictionary<string, T> destination, Func<T, string> key) where T : class
        {
            if (!root.TryGetValue(group, out var value)) return;
            if (value.ValueKind == JsonValueKind.Array)
                foreach (var item in value.EnumerateArray())
                {
                    if (item.TryGetProperty(group == "dll.mods" ? "file" : "name", out _)) Add(null, item);
                    else foreach (var property in item.EnumerateObject()) Add(property.Name, property.Value);
                }
            else foreach (var property in value.EnumerateObject()) Add(property.Name, property.Value);

            void Add(string? id, JsonElement element)
            {
                var item = element.Deserialize<T>(Json) ?? throw Invalid(group);
                var name = id ?? key(item);
                if (string.IsNullOrWhiteSpace(name) || !destination.TryAdd(name, item)) throw Invalid(group);
            }
        }
    }
}
