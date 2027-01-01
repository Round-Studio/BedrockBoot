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
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum;
using BedrockLauncher.Core;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class VersionIsolationTests
{
    [Fact]
    public void DefaultDoesNotOverrideExplicitIsolationSettings()
    {
        Assert.Equal(!OperatingSystem.IsMacOS(), new VersionConfig().Config.IsVersionIsolated);
        Assert.True(JsonSerializer.Deserialize<VersionConfig.VersionConfigEntry>(
            """{"isVersionIsolated":true}""")!.IsVersionIsolated);
        Assert.False(JsonSerializer.Deserialize<VersionConfig.VersionConfigEntry>(
            """{"isVersionIsolated":false}""")!.IsVersionIsolated);
    }

    [Theory]
    [InlineData(MinecraftGameTypeVersion.Release, "Minecraft Bedrock", false)]
    [InlineData(MinecraftGameTypeVersion.Preview, "Minecraft Bedrock Preview", false)]
    [InlineData(MinecraftGameTypeVersion.Beta, "Minecraft Bedrock Preview", false)]
    [InlineData(MinecraftGameTypeVersion.Release, "Minecraft Bedrock", true)]
    [InlineData(MinecraftGameTypeVersion.Preview, "Minecraft Bedrock Preview", true)]
    [InlineData(MinecraftGameTypeVersion.Beta, "Minecraft Bedrock Preview", true)]
    public void MacUsesTheWineProfileForSharedData(MinecraftGameTypeVersion version, string directory, bool isolated)
    {
        if (!OperatingSystem.IsMacOS()) return;
        var instance = new VersionConfig
        {
            Info = new() { BuildType = MinecraftBuildTypeVersion.GDK, VersionType = version },
            Config = new()
            {
                IsVersionIsolated = isolated,
                IsolatedConfig = new()
                {
                    IsolatedType = ConfigType.Instance,
                    InstanceFolderConfig = new() { PublicDataFolderType = GamePublicDataFolderType.OriginalGameCatalog }
                }
            }
        };

        var expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RoundStudio", "BedrockBoot2", "MacrockEngine", "game_prefix", "drive_c", "users",
            Environment.UserName, "AppData", "Roaming", directory);
        Assert.Equal(expected, IsolationCore.GetRealPath(instance));
        Assert.Equal(expected, IsolationCore.GetInstanceConfigRootPath(instance));
        Assert.Equal(expected, IsolationCore.GetInstanceFolderPath(instance, InstanceFolderType.RootFolder));
        Assert.Equal(Path.Combine(expected, "Users", "Shared", "games", "com.mojang"),
            IsolationCore.GetMojangFolder(instance, "Shared"));
        Assert.Equal(Path.Combine(expected, "Users", "test-profile", "games", "com.mojang"),
            IsolationCore.GetMojangFolder(instance, "test-profile"));
    }
}
