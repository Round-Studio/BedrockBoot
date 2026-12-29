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

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using BedrockBoot.Core.Models.Helper;

namespace BedrockBoot.MacOS.Models.Game;

internal static class WineOverlayConfig
{
    public static void Sync(string instancePath, string overlayConfigDir)
    {
        var overlayPath = Path.Combine(overlayConfigDir, "config.json");
        if (string.Equals(Path.GetFullPath(instancePath), Path.GetFullPath(overlayPath), StringComparison.OrdinalIgnoreCase)
            || new FileInfo(overlayPath).LinkTarget != null)
            throw new IOException("Wine 运行配置不能指向实例配置或符号链接。");

        CacheFiles.EnsurePlainDirectory(overlayConfigDir);
        Directory.CreateDirectory(Path.Combine(overlayConfigDir, "isolation"));

        var instance = Read(instancePath);
        if (instance == null) return;
        if (instance["config"] is not JsonObject settings)
            throw new InvalidDataException($"实例设置无效：{instancePath}");

        // 首次启动保留完整实例描述。之后仅同步设置，不回滚运行副本中的玩家数据和游戏状态。
        var existing = Read(overlayPath);
        var updated = existing?.DeepClone().AsObject() ?? instance;
        var config = (updated["config"] ??= new JsonObject()).AsObject();
        if (existing != null)
            MergeSettings(settings, config);

        if (config["isVersionIsolated"]?.GetValue<bool>() == true)
        {
            var isolation = (config["isolatedConfig"] ??= new JsonObject()).AsObject();
            if (string.IsNullOrWhiteSpace(isolation["isolatedFolderStr"]?.GetValue<string>()))
                isolation["isolatedFolderStr"] = @"G:\config\BedrockBoot2\isolation";
        }

        if (!JsonNode.DeepEquals(existing, updated))
            CacheFiles.WriteAtomically(overlayPath, Encoding.UTF8.GetBytes(updated.ToJsonString()));
    }

    private static void MergeSettings(JsonObject source, JsonObject target)
    {
        foreach (var (key, value) in source)
        {
            // 不用缺省路径覆盖 Wine 中已有的自定义目录。
            if (value == null || (key == "isolatedFolderStr" && string.IsNullOrWhiteSpace(value.GetValue<string>())))
                continue;
            if (value is JsonObject child && target[key] is JsonObject current)
                MergeSettings(child, current);
            else
                target[key] = value.DeepClone();
        }
    }

    private static JsonObject? Read(string path)
    {
        try
        {
            return JsonNode.Parse(File.ReadAllText(path), documentOptions: new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            }) as JsonObject ?? throw new InvalidDataException($"无效的实例配置：{path}");
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }
    }
}
