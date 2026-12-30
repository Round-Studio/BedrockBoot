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
using System.Text.Json.Nodes;
using BedrockBoot.MacOS.Models.Game;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public sealed class WineOverlayConfigTests : IDisposable
{
    // macOS 的系统临时目录通常经过 /var 软链接，运行副本要求使用真实目录。
    private readonly DirectoryInfo _root = Directory.CreateDirectory(
        Path.Combine(AppContext.BaseDirectory, $"bb-wine-{Guid.NewGuid():N}"));

    private string Source => Path.Combine(_root.FullName, "config.json");
    private string Overlay => Path.Combine(_root.FullName, "overlay", "config", "BedrockBoot2");
    private string Target => Path.Combine(Overlay, "config.json");
    private void Sync() => WineOverlayConfig.Sync(Source, Overlay);
    private JsonNode ReadTarget() => JsonNode.Parse(File.ReadAllText(Target))!;
    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void LaunchRefreshesSettingsWithoutReplacingRuntimeStateOrSaves()
    {
        const string initial = """{"info":{"version":"1.26"},"config":{"isVersionIsolated":true,"isModes":true}}""";
        File.WriteAllText(Source, initial);
        Sync();
        var state = ReadTarget();
        Assert.Equal(initial, File.ReadAllText(Source));
        Assert.Equal("1.26", (string?)state["info"]!["version"]);
        Assert.Equal(@"G:\config\BedrockBoot2\isolation", (string?)state["config"]!["isolatedConfig"]!["isolatedFolderStr"]);

        state["playerData"] = new JsonObject { ["totalSessions"] = 17 };
        state["gameStatus"] = new JsonObject { ["gameInputInstalled"] = true };
        state["config"]!["isolatedConfig"]!["isolatedFolderStr"] = @"D:\Worlds";
        File.WriteAllText(Target, state.ToJsonString());
        var save = Path.Combine(Overlay, "isolation", "world.dat");
        File.WriteAllText(save, "original");

        File.WriteAllText(Source, """
            {"config":{"isVersionIsolated":false,"isModes":false},"playerData":{"totalSessions":0},"gameStatus":{}}
            """);
        Sync();
        var updated = ReadTarget();
        Assert.False((bool)updated["config"]!["isVersionIsolated"]!);
        Assert.False((bool)updated["config"]!["isModes"]!);
        Assert.Equal(17, (int)updated["playerData"]!["totalSessions"]!);
        Assert.True((bool)updated["gameStatus"]!["gameInputInstalled"]!);

        File.WriteAllText(Source, """{"config":{"isVersionIsolated":true,"isolatedConfig":{"isolatedFolderStr":""}}}""");
        Sync();
        Assert.True((bool)ReadTarget()["config"]!["isVersionIsolated"]!);
        Assert.Equal(@"D:\Worlds", (string?)ReadTarget()["config"]!["isolatedConfig"]!["isolatedFolderStr"]);
        File.WriteAllText(Source, """{"config":{"isVersionIsolated":true,"isolatedConfig":{"isolatedFolderStr":"E:\\Other"}}}""");
        Sync();
        Assert.Equal(@"E:\Other", (string?)ReadTarget()["config"]!["isolatedConfig"]!["isolatedFolderStr"]);
        Assert.Equal("original", File.ReadAllText(save));
    }

    [Fact]
    public void MissingOrBrokenSourceDoesNotResetTheRuntimeCopy()
    {
        Directory.CreateDirectory(Overlay);
        const string existing = """{"config":{"isVersionIsolated":false},"playerData":{"totalSessions":5}}""";
        File.WriteAllText(Target, existing);
        Sync();
        Assert.Equal(existing, File.ReadAllText(Target));
        File.WriteAllText(Source, "{");
        Assert.ThrowsAny<JsonException>(Sync);
        Assert.Equal(existing, File.ReadAllText(Target));
    }

    [Fact]
    public void BrokenRuntimeConfigIsNotOverwrittenWithInstanceDefaults()
    {
        Directory.CreateDirectory(Overlay);
        File.WriteAllText(Source, """{"config":{"isVersionIsolated":true}}""");
        const string partial = "{\"playerData\":";
        File.WriteAllText(Target, partial);
        Assert.ThrowsAny<JsonException>(Sync);
        Assert.Equal(partial, File.ReadAllText(Target));
    }

    [Fact]
    public void RefusesLinkedRuntimeDirectoryBeforeWritingAnything()
    {
        File.WriteAllText(Source, """{"config":{"isVersionIsolated":true}}""");
        var outside = _root.CreateSubdirectory("outside");
        Directory.CreateSymbolicLink(Path.Combine(_root.FullName, "overlay"), outside.FullName);
        Assert.Throws<IOException>(Sync);
        Assert.Empty(outside.GetFileSystemInfos());
    }

    [Fact]
    public void RefusesLinkedRuntimeConfig()
    {
        Directory.CreateDirectory(Overlay);
        const string initial = """{"config":{"isVersionIsolated":true}}""";
        File.WriteAllText(Source, initial);
        File.CreateSymbolicLink(Target, Source);
        Assert.Throws<IOException>(Sync);
        Assert.Equal(initial, File.ReadAllText(Source));
        Assert.NotNull(new FileInfo(Target).LinkTarget);
    }
}
