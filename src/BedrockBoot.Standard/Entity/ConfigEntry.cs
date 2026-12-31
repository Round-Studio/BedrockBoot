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

using System.Collections.Generic;
using System.Text.Json.Serialization;
using Avalonia.Media;
using BedrockBoot.Localization;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Standard.Enum.Config;

namespace BedrockBoot.Standard.Entity
{
    public class ConfigEntry
    {
        [JsonPropertyName("configVersion")] public Version? ConfigVersion { get; set; } = null;
        [JsonPropertyName("windowInfo")] public WindowInfo WindowInfo { get; set; } = new();
        [JsonPropertyName("gameFolders")] public List<GameFolderInfo> GameFolders { get; set; } = new();

        [JsonPropertyName("gameFolderSelIndex")]
        public int GameFolderSelIndex { get; set; } = -1;

        [JsonPropertyName("downloadChunkCount")]
        public int DownloadChunkCount { get; set; } = 4;

        /// <summary>使用旧版固定分片下载（false = 自适应并发调度）</summary>
        [JsonPropertyName("isUseStaticChunkDownload")]
        public bool IsUseStaticChunkDownload { get; set; }

        [JsonPropertyName("cacheAutoCleanupDays")]
        public int CacheAutoCleanupDays { get; set; } = 30;

        [JsonPropertyName("cacheAutoCleanupCategories")]
        public CacheCleanupCategories CacheAutoCleanupCategories { get; set; } = CacheCleanupCategories.All;

        [JsonPropertyName("githubDownloadMode")]
        public GithubDownloadMode GithubDownloadMode { get; set; } = GithubDownloadMode.Auto;

        [JsonPropertyName("httpProxyMode")]
        public HttpProxyMode HttpProxyMode { get; set; } = HttpProxyMode.System;

        [JsonPropertyName("httpProxyAddress")]
        public string? HttpProxyAddress { get; set; }

        [JsonPropertyName("versionSourceIndex")]
        public int VersionSourceIndex { get; set; } = 0;

        [JsonPropertyName("curseForgeSourceIndex")]
        public int CurseForgeSourceIndex { get; set; } = 0;

        [JsonPropertyName("styleConfig")] public StyleConfig StyleConfig { get; set; } = new();
        [JsonPropertyName("homeConfig")] public HomeConfig HomeConfig { get; set; } = new();

        [JsonPropertyName("announcementLevel")]
        public AnnouncementLevel AnnouncementLevel { get; set; } = AnnouncementLevel.Important;

        [JsonPropertyName("readAnnouncements")]
        public HashSet<string> ReadAnnouncements { get; set; } = new();

        [JsonPropertyName("mutedSecurityAnnouncements")]
        public HashSet<string> MutedSecurityAnnouncements { get; set; } = new();

        [JsonPropertyName("isAutoCheckUpdate")]
        public bool IsAutoCheckUpdate { get; set; } = true;

        [JsonPropertyName("isFirstRun")] public bool IsFirstRun { get; set; } = true;
        [JsonPropertyName("isAgreeTerms")] public bool IsAgreeTerms { get; set; } = false;
        [JsonPropertyName("isConsole")] public bool IsConsole { get; set; } = false;

        [JsonPropertyName("isTaskBarJumpItem")]
        public bool IsTaskBarJumpItem { get; set; } = true;

        [JsonPropertyName("isUseHardwareDecode")]
        public bool IsUseHardwareDecode { get; set; } = true;

        [JsonPropertyName("isCheckDeveloperModeAtStartup")]
        public bool IsCheckDeveloperModeAtStartup { get; set; } = true;

        [JsonPropertyName("isCheckAppSdkAtStartup")]
        public bool IsCheckAppSdkAtStartup { get; set; } = true;

        [JsonPropertyName("isCheckUwpDependenceAtLaunch")]
        public bool IsCheckUwpDependenceAtLaunch { get; set; } = true;

        [JsonPropertyName("isPlayBackgroundMusic")]
        public bool IsPlayBackgroundMusic { get; set; } = true;

        [JsonPropertyName("isUrlProtocolEnabled")] public bool IsUrlProtocolEnabled { get; set; } = true;
        [JsonPropertyName("isLeviLauncherProtocolEnabled")] public bool IsLeviLauncherProtocolEnabled { get; set; } = true;

        [JsonPropertyName("autoTranslateCurseForgeSummaries")]
        public bool AutoTranslateCurseForgeSummaries { get; set; } = true;

        [JsonPropertyName("isEnableFuzzySearch")]
        public bool IsEnableFuzzySearch { get; set; } = true;

        [JsonPropertyName("updateType")] public UpdateType UpdateType { get; set; } = UpdateType.Release;
        [JsonPropertyName("isolationModel")] public IsolationType IsolationModel { get; set; } = IsolationType.Hook;

        [JsonPropertyName("isolationPriority")]
        public IsolationModelEnum IsolationPriority { get; set; } = IsolationModelEnum.Plus;

        /// <summary>
        ///     界面语言键；<c>auto</c> 表示跟随系统（解析见 I18nManager.ResolveLanguage），默认跟随系统。
        /// </summary>
        [JsonPropertyName("languageKey")] public string Language { get; set; } = "auto";

        /// <summary>当前语言没有译文时的显示策略，见 <see cref="Localization.MissingKeyStyle" />。</summary>
        [JsonPropertyName("missingKeyStyle")]
        public MissingKeyStyle MissingKeyStyle { get; set; } = MissingKeyStyle.Silent;

        [JsonPropertyName("gatherInfo")] public bool GatherInfo { get; set; } = true;

        [JsonPropertyName("isShowConnectPage")]
        public bool IsShowConnectPage { get; set; } = false;

        [JsonPropertyName("isChooseAccountBeforeLaunch")]
        public bool IsChooseAccountBeforeLaunch { get; set; } = false;

        [JsonPropertyName("hideAccountDetailsInSwitcher")]
        public bool HideAccountDetailsInSwitcher { get; set; } = false;

        [JsonPropertyName("isUseMultipleUsers")]
        public bool IsUseMultipleUsers { get; set; } = false;

        [JsonPropertyName("isUseBeta")] public bool IsUseBeta { get; set; } = false;
        [JsonPropertyName("isMouseLock")] public bool IsMouseLock { get; set; } = false;

        [JsonPropertyName("isMouseLockForGdk")]
        public bool IsMouseLockForGdk { get; set; } = false;

        [JsonPropertyName("isMouseLockReserve")]
        public bool IsMouseLockReserve { get; set; } = false;

        [JsonPropertyName("mouseLockWindowTrimming")]
        public int MouseLockWindowTrimming { get; set; } = 2;

        [JsonPropertyName("isMouseLockGetFrame")]
        public bool IsMouseLockGetFrame { get; set; } = true;

        [JsonPropertyName("mouseLockHotkey")] public string MouseLockHotkey { get; set; } = "Ctrl+Alt";

        [JsonPropertyName("isUseSystemWindow")]
        public bool IsUseSystemWindow { get; set; } = false;

        [JsonPropertyName("isRightLaunchButton")]
        public bool IsRightLaunchButton { get; set; } = false;

        [JsonPropertyName("launchBehavior")]
        public LaunchBehaviorEnum LaunchBehavior { get; set; } = LaunchBehaviorEnum.Normal;

        [JsonPropertyName("restoreWhenAllGamesExited")]
        public bool RestoreWhenAllGamesExited { get; set; } = true;

        [JsonPropertyName("mediaVolume")] public double MediaVolume { get; set; } = 0.2;
        [JsonPropertyName("pubOptionsConfig")] public PublicOptionsConfig? PublicOptionsConfig { get; set; } = null;

        [JsonPropertyName("launchCommandConfig")]
        public LaunchCommandConfig LaunchCommandConfig { get; set; } = new();

        [JsonPropertyName("isUseNeoLaunch")] public bool IsUseNeoLaunch { get; set; } = true;

        [JsonPropertyName("isAutoBackupArchive")]
        public bool IsAutoBackupArchive { get; set; } = true;

        [JsonPropertyName("autoBackupMaxCount")]
        public int AutoBackupMaxCount { get; set; } = 5;

        [JsonPropertyName("isAutoBackupNotice")]
        public bool IsAutoBackupNotice { get; set; } = true;

        [JsonPropertyName("isAutoBackupOnLaunch")]
        public bool IsAutoBackupOnLaunch { get; set; } = true;

        [JsonPropertyName("isAutoBackupOnExit")]
        public bool IsAutoBackupOnExit { get; set; } = true;

        [JsonPropertyName("uiZoom")] public UIZoom UIZoom { get; set; } = UIZoom.Percent100;
        [JsonPropertyName("pubGameConfig")] public GameConfig PublicGameConfig { get; set; } = new();
    }

    public class LaunchCommandConfig
    {
        [JsonPropertyName("isEnable")] public bool IsEnable { get; set; } = false;
        [JsonPropertyName("preLaunchCommand")] public string PreLaunchCommand { get; set; } = string.Empty;
        [JsonPropertyName("postExitCommand")] public string PostExitCommand { get; set; } = string.Empty;
        [JsonPropertyName("wrapperCommand")] public string WrapperCommand { get; set; } = string.Empty;

        [JsonPropertyName("isWaitForPreLaunch")]
        public bool IsWaitForPreLaunch { get; set; } = true;

        [JsonPropertyName("preLaunchTimeout")] public int PreLaunchTimeout { get; set; } = 30;

        [JsonPropertyName("isAbortOnPreLaunchFailure")]
        public bool IsAbortOnPreLaunchFailure { get; set; } = false;
    }

    public class PublicOptionsConfig
    {
        [JsonPropertyName("pubOptionsInstance")]
        public string? PubOptionsInstancePath { get; set; } = string.Empty;

        [JsonPropertyName("pubUser")] public string? PubUser { get; set; } = string.Empty;
    }

    public class StyleConfig
    {
        [JsonPropertyName("isUseThemePack")] public bool IsUseThemePack { get; set; } = false;
        [JsonPropertyName("selectThemePackHash")] public string SelectThemePackHash { get; set; } = string.Empty;
        [JsonPropertyName("lightThemeType")] public ThemeModelEnum LightThemeType { get; set; } = ThemeModelEnum.Dark;
        [JsonPropertyName("backgroundMusic")] public string BackgroundMusic { get; set; } = string.Empty;
        [JsonPropertyName("backgroundImage")] public string BackgroundImage { get; set; } = string.Empty;
        [JsonPropertyName("backgroundImageOpacity")] public int BackgroundImageOpacity { get; set; } = 100;
        [JsonPropertyName("backgroundImageBlur")] public int BackgroundImageBlur { get; set; } = 1;
        [JsonPropertyName("backgroundAnimation")] public bool BackgroundAnimation { get; set; } = false;
        [JsonPropertyName("background3d")] public bool Background3D { get; set; } = false;
        [JsonPropertyName("liveOpacity")] public int LiveOpacity { get; set; } = 40;
        [JsonPropertyName("liveBlur")] public bool LiveBlur { get; set; } = false;
        [JsonPropertyName("styleType")] public StyleType StyleType { get; set; } = StyleType.Default;
        [JsonPropertyName("accentColorIndex")] public int AccentColorIndex { get; set; } = 36;
        [JsonPropertyName("baseAccentColor")] public string? BaseAccentColor { get; set; }
        [JsonPropertyName("recentAccentColors")] public List<string> RecentAccentColors { get; set; } = [];
        [JsonPropertyName("useSystemAccentColor")] public bool UseSystemAccentColor { get; set; }
        [JsonPropertyName("useAdaptiveAccentColors")] public bool UseAdaptiveAccentColors { get; set; } = true;
        [JsonPropertyName("mediaSource")] public MediaSourceEnum MediaSource { get; set; } = MediaSourceEnum.PriorityThemePack;
        [JsonPropertyName("mainFont")] public string MainFont { get; set; } = "DINPro";
        [JsonPropertyName("fallbackFont")] public string FallbackFont { get; set; } = "Noto Sans SC";
        [JsonPropertyName("imageQuality")] public ImageQuality ImageQuality { get; set; } = ImageQuality.Medium;
        [JsonPropertyName("micaType")] public MicaType MicaType { get; set; } = MicaType.MicaAlt;
        [JsonPropertyName("isBlackTextForegroundColor")] public bool IsBlackTextForegroundColor { get; set; } = true;
        [JsonPropertyName("isUseBlurBackdrop")] public bool IsUseBlurBackdrop { get; set; } = true;
        [JsonPropertyName("blurBackdropRadius")] public int BlurBackdropRadius { get; set; } = 20;
    }

    public class HomeConfig
    {
        [JsonPropertyName("homeType")] public HomeType HomeType { get; set; } = HomeType.None;
        [JsonPropertyName("homeXmlFiles")] public List<string> HomeXmlFiles { get; set; } = new();
        [JsonPropertyName("homeXmlSelIndex")] public int HomeXmlSelIndex { get; set; } = -1;
    }

    public class GameConfig
    {
        [JsonPropertyName("userGameDataFolder")] public List<string> UserGameDataFolder { get; set; } = new();
        [JsonPropertyName("userDataType")] public GamePublicDataFolderType PublicDataFolderType { get; set; } = GamePublicDataFolderType.Instance;
        [JsonPropertyName("userDataSelectFolder")] public string PublicSelectFolder { get; set; } = string.Empty;
    }
}

public enum MicaType
{
    MicaBase = 0,
    MicaAlt = 1,
}

public enum GamePublicDataFolderType
{
    Instance,
    ProcessFolder,
    GameRootFolder,
    LauncherPublicFolder,
    OriginalGameCatalog,
    Custom
}

public enum ConfigType
{
    Public,
    Instance
}
