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

namespace BedrockBoot.Core.Models.Helper;

internal static class PclSeConfig
{
    // 配置文件与解析结果都设上限：PCLSE 配置由外部程序写入，不能假定其体积和条目数量可控。
    private const int MaxConfigFileBytes = 512 * 1024;
    private const int MaxConfigLines = 4096;
    private const int MaxConfigLineLength = 2048;
    private const int MaxConfigEntries = 256;
    private const int MaxConfigValueLength = 1024;

    private static readonly string[] ConfigKeys = { "BedrockFolder", "BedrockExternalFolders" };

    /// <summary>
    /// 只解析 PCLSE 的基岩目录相关键，并限制读取的行数、条目数与单个值的长度。
    /// </summary>
    public static Dictionary<string, List<string>> Read(Stream stream)
    {
        var result = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in ConfigKeys) result[key] = new List<string>();

        string? sequenceKey = null;
        foreach (var line in ReadBoundedLines(stream))
        {
            var trimmed = line.Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith('#')) continue;

            // YAML 序列项归属到上一个取值为空的键（例如 BedrockExternalFolders）。
            if (trimmed == "-") continue;
            if (trimmed.Length > 1 && trimmed[0] == '-' && char.IsWhiteSpace(trimmed[1]))
            {
                if (sequenceKey != null)
                    AddBoundedValue(result[sequenceKey], ParseValue(StripComment(trimmed[1..].Trim())));
                continue;
            }

            var separator = trimmed.IndexOf(':');
            if (separator <= 0)
            {
                sequenceKey = null;
                continue;
            }

            var key = trimmed[..separator].Trim();
            if (!result.TryGetValue(key, out var values))
            {
                // 不需要的键直接跳过，避免把整份配置读进内存。
                sequenceKey = null;
                continue;
            }

            var value = StripComment(trimmed[(separator + 1)..].Trim());
            sequenceKey = value.Length == 0 ? key : null;

            if (value.StartsWith("[") && value.EndsWith("]"))
            {
                foreach (var item in SplitFlowSequence(value[1..^1]))
                    AddBoundedValue(values, ParseValue(item));
            }
            else if (value.Length > 0)
            {
                AddBoundedValue(values, ParseValue(value));
            }
        }

        return result;
    }

    private static IEnumerable<string> ReadBoundedLines(Stream stream)
    {
        // 从同一个已打开的句柄读取有限快照，文件增长也无法绕过字节上限。
        if (stream.CanSeek && stream.Length > MaxConfigFileBytes)
            throw new InvalidDataException("PCLSE 配置文件过大。");

        var bytes = new byte[MaxConfigFileBytes + 1];
        var count = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        if (count > MaxConfigFileBytes)
            throw new InvalidDataException("PCLSE 配置文件过大。");

        using var snapshot = new MemoryStream(bytes, 0, count, writable: false);
        using var reader = new StreamReader(snapshot, Encoding.UTF8, true);
        var line = new StringBuilder();
        for (var i = 0; i < MaxConfigLines; i++)
        {
            line.Clear();
            int ch;
            while ((ch = reader.Read()) != -1 && ch != '\r' && ch != '\n')
            {
                if (line.Length == MaxConfigLineLength)
                    throw new InvalidDataException("PCLSE 配置行过长。");
                line.Append((char)ch);
            }

            if (ch == '\r' && reader.Peek() == '\n') reader.Read();
            if (ch == -1 && line.Length == 0) yield break;
            yield return line.ToString();
            if (ch == -1) yield break;
        }

        if (reader.Peek() != -1) throw new InvalidDataException("PCLSE 配置行数过多。");
    }

    private static void AddBoundedValue(List<string> values, string value)
    {
        if (values.Count >= MaxConfigEntries) return;

        var trimmed = value.Trim();
        if (trimmed.Length == 0) return;
        if (trimmed.Length > MaxConfigValueLength) return;
        values.Add(trimmed);
    }

    private static string ParseValue(string value)
    {
        if (value.Length >= 2 && value[0] == '"' && value[^1] == '"')
            return value[1..^1].Replace("\\\\", "\\").Replace("\\\"", "\"");
        if (value.Length >= 2 && value[0] == '\'' && value[^1] == '\'')
            return value[1..^1].Replace("''", "'");
        return value;
    }

    private static string StripComment(string value)
    {
        if (value.Length == 0) return value;

        char quote = '\0';
        for (var i = 0; i < value.Length; i++)
        {
            var ch = value[i];
            if (quote != '\0')
            {
                if (ch == quote) quote = '\0';
                continue;
            }

            if (ch == '"' || ch == '\'')
            {
                quote = ch;
                continue;
            }

            if (ch == '#' && (i == 0 || char.IsWhiteSpace(value[i - 1])))
                return value[..i].TrimEnd();
        }

        return value;
    }

    private static IEnumerable<string> SplitFlowSequence(string value)
    {
        var items = new List<string>();
        if (value.Length == 0) return items;

        var buffer = new StringBuilder();
        char quote = '\0';
        foreach (var ch in value)
        {
            if (quote != '\0')
            {
                buffer.Append(ch);
                if (ch == quote) quote = '\0';
                continue;
            }

            if (ch == '"' || ch == '\'')
            {
                quote = ch;
                buffer.Append(ch);
                continue;
            }

            if (ch == ',')
            {
                if (buffer.Length > 0) items.Add(buffer.ToString().Trim());
                buffer.Clear();
                continue;
            }

            buffer.Append(ch);
        }

        if (buffer.Length > 0) items.Add(buffer.ToString().Trim());
        return items;
    }
}
