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
using System.Text.Json.Serialization;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Enum.Type;
using BedrockLauncher.Core;

namespace BedrockBoot.Standard.Entity.Game;

public class VersionConfig
{
    [JsonPropertyName("info")] public VersionInfo Info { get; set; }
    [JsonPropertyName("config")] public VersionConfigEntry Config { get; set; } = new();
    [JsonPropertyName("playerData")] public PlayerDataEntry PlayerData { get; set; } = new();
    [JsonPropertyName("gameStatus")] public VersionStatusEntry VersionStatus { get; set; } = new();

    [JsonIgnore] public string? VersionPath { get; set; } = string.Empty;
    [JsonIgnore] public string? VersionsRootPath { get; set; } = string.Empty;
    [JsonIgnore] public string? FolderName { get; set; } = string.Empty;
    [JsonIgnore] public string? BodyFile { get; set; } = string.Empty;
    [JsonIgnore] public string? VersionHash { get; set; } = string.Empty;
    [JsonIgnore] public List<string> GameTags { get; set; } = new();

    public class SysWindowsConfig
    {
        [JsonPropertyName("isUseAdminRun")] public bool IsUseAdminRun { get; set; } = false;
    }

    public class VersionInfo
    {
        [JsonPropertyName("version")] public string Version { get; set; }
        [JsonPropertyName("buildType")] public MinecraftBuildTypeVersion BuildType { get; set; }
        [JsonPropertyName("versionName")] public string VersionName { get; set; }
        [JsonPropertyName("versionType")] public MinecraftGameTypeVersion VersionType { get; set; }
        [JsonPropertyName("coverImage")] public string? CoverImage { get; set; } = null;
        [JsonPropertyName("gameIconType")] public GameIconType GameIconType { get; set; } = GameIconType.Default;
        [JsonPropertyName("gameIconPath")] public string GameIconPath { get; set; } = string.Empty;
    }

    public class VersionStatusEntry
    {
        [JsonPropertyName("gameInputInstalled")]
        public bool GameInputInstalled { get; set; } = false;
    }

    public class VersionConfigEntry
    {
        [JsonPropertyName("isEditModel")] public bool IsEditModel { get; set; } = false;
        [JsonPropertyName("isModes")] public bool IsModes { get; set; } = true;
        [JsonPropertyName("isShortWatermark")] public bool IsShortWatermark { get; set; } = false;
        [JsonPropertyName("isConsole")] public bool IsConsole { get; set; } = false;
        // Wine 下重定向存档可能导致新世界的数据库无法完成初始化。保留已有实例显式保存的选择。
        [JsonPropertyName("isVersionIsolated")] public bool IsVersionIsolated { get; set; } = !OperatingSystem.IsMacOS();
        [JsonPropertyName("isNativeException")] public bool IsNativeException { get; set; } = true;
        [JsonPropertyName("isDetailedLog")] public bool IsDetailedLog { get; set; } = false;
        [JsonPropertyName("isSyncPubOptions")] public bool IsSyncPublicOptions { get; set; } = true;
        [JsonPropertyName("otherCommand")] public string OtherCommand { get; set; } = "";
        [JsonPropertyName("sysWindowsConfig")] public SysWindowsConfig SysWindowsConfig { get; set; } = new();
        [JsonPropertyName("modsLoaderSelectIndex")] public int ModsLoaderSelectIndex { get; set; } = 0;
        [JsonPropertyName("isEnableHttpPatch")] public bool IsEnableHttpPatch { get; set; } = true;
        [JsonPropertyName("isEnableUiOverlay")] public bool IsEnableUiOverlay { get; set; } = true;
        [JsonPropertyName("uiOverlayScale")] public float UiOverlayScale { get; set; } = 0.0f;
        [JsonPropertyName("httpPatchConfig")] public HttpPatchEntry HttpPatchConfig { get; set; } = new();
        [JsonPropertyName("visualConfig")] public VisualEntry VisualConfig { get; set; } = new();
        [JsonPropertyName("isolatedConfig")] public IsolatedConfig IsolatedConfig { get; set; } = new();
    }

    public class VisualEntry
    {
        [JsonPropertyName("renderBackend")] public RenderBackend RenderBackend { get; set; } = RenderBackend.Direct3D12;
        [JsonPropertyName("isEnableMotionBlur")] public bool IsEnableMotionBlur { get; set; } = false;
        [JsonPropertyName("motionBlurStrength")] public int MotionBlurStrength { get; set; } = 60;
        [JsonPropertyName("isEnableHighContrast")] public bool IsEnableHighContrast { get; set; } = false;
        [JsonPropertyName("highContrastStrength")] public int HighContrastStrength { get; set; } = 150;
        [JsonPropertyName("isEnableRetroTv")] public bool IsEnableRetroTv { get; set; } = false;
        [JsonPropertyName("retroTvStrength")] public int RetroTvStrength { get; set; } = 60;
        [JsonPropertyName("isEnableDistortion")] public bool IsEnableDistortion { get; set; } = false;
        [JsonPropertyName("distortionStrength")] public int DistortionStrength { get; set; } = 40;
    }
    
    public class HttpPatchEntry
    {
        [JsonPropertyName("isEnableServerDiscoveryBlock")] public bool IsEnableServerDiscoveryBlock { get; set; } = false;
        [JsonPropertyName("isEnableCustomCapePack")] public bool IsEnableCustomCapePack { get; set; } = true;
    }

    public class PlayerDataEntry
    {
        [JsonPropertyName("totalPlayTime")] public long TotalPlayTime { get; set; }
        [JsonPropertyName("lastPlayTime")] public DateTime? LastPlayTime { get; set; }
        [JsonPropertyName("totalSessions")] public int TotalSessions { get; set; }
        [JsonPropertyName("firstPlayTime")] public DateTime? FirstPlayTime { get; set; }
    }
    
    public class IsolatedConfig
    {
        [JsonPropertyName("isolatedType")] public ConfigType IsolatedType { get; set; } = ConfigType.Public;
        [JsonPropertyName("isolatedInstanceConfig")] public GameConfig InstanceFolderConfig { get; set; } = new();
        [JsonPropertyName("isolatedFolderStr")] public string IsolatedFolderString { get; set; }
    }
}

public enum RenderBackend
{
    Direct3D12,
    Vulkan
}