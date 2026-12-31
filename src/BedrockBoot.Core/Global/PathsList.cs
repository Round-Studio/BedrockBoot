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

using BedrockBoot.Standard.Entity;

namespace BedrockBoot.Models.Global;

public class PathsList
{
    public static readonly string RootConfigPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RoundStudio",
#if ANNOUNCEMENT_PREVIEW
            "BedrockBoot2.AnnouncementPreview");
#else
            "BedrockBoot2");
#endif
    public static readonly string ConfigFolderPath = Path.Combine(RootConfigPath, "BedrockBoot.Config");

    public static readonly string ConfigPath = Path.Combine(RootConfigPath, "BedrockBoot.Config", "Config.json");

    public static readonly string GithubAccount =
        Path.Combine(RootConfigPath, "BedrockBoot.Config", "account", "GithubAccount.json");

    public static readonly string ProtonConfigPath =
        Path.Combine(RootConfigPath, "BedrockBoot.Config", "ProtonConfig.json");

    public static readonly string WidgetsConfigPath =
        Path.Combine(RootConfigPath, "BedrockBoot.Config", "WidgetsConfig.json");

    public static readonly string
        HistoryPath = Path.Combine(RootConfigPath, "BedrockBoot.Config", "SearchHistory.json");
    public static readonly string MsAccountPath = Path.Combine(ConfigFolderPath, "account", "MsAccounts.json");
    public static readonly string LogPath = Path.Combine(RootConfigPath, "BedrockBoot.Log");
    public static readonly string ProtonPath = Path.Combine(RootConfigPath, "BedrockBoot.Linux", "ProtonGDK");
    public static readonly string UpdatePath = Path.Combine(RootConfigPath, "BedrockBoot.Update");
    public static readonly string TempPath = Path.Combine(RootConfigPath, "BedrockBoot.Temp");
    public static readonly string ImageCachePath = Path.Combine(RootConfigPath, "BedrockBoot.Cache", "images");
    public static readonly string ThemePath = Path.Combine(RootConfigPath, "BedrockBoot.Theme", "packs");
    public static readonly string PluginPath = Path.Combine(RootConfigPath, "BedrockBoot.Plugin");
    public static readonly string GamePublicRootPath = Path.Combine(RootConfigPath, "BedrockBoot.GamePublic");
    public static readonly string GameBackup = Path.Combine(RootConfigPath, "BedrockBoot.GameBackup");
    public static readonly string ArchiveBackup = Path.Combine(GameBackup, "archive_backup");
    public static readonly string ReportPath = Path.Combine(RootConfigPath, "BedrockBoot.ErrorReport");
    public static readonly string RenderBackendPath = Path.Combine(RootConfigPath, "BedrockBoot.RenderBackend");
    public static readonly string PaperConnectPath = Path.Combine(RootConfigPath, "BedrockBoot.PaperConnect");
    
    public static readonly string NeoProtonPath = Path.Combine(RootConfigPath, "BedrockBoot.Linux", "xuserProject");
    public static readonly string PreFixPath = Path.Combine(ProtonPath, "game_prefix");

    /// <summary>
    ///     真实 Wine 前缀目录。
    ///     Proton/umu 以 STEAM_COMPAT_DATA_PATH/pfx 作为前缀（STEAM_COMPAT_DATA_PATH 即 PreFixPath），
    ///     而 PreFixPath 自身只是 compat data 目录，里面没有 drive_c/system.reg。
    ///     因此注册表改动、cryptbase、GameInput、wineboot 都必须作用于 WinePrefixPath。
    /// </summary>
    public static readonly string WinePrefixPath = Path.Combine(PreFixPath, "pfx");
    public static readonly string GamePatch = Path.Combine(NeoProtonPath, "GamePatch");

    public static readonly string EasyTierPath = Path.Combine(PaperConnectPath, "EasyTier");

    public static readonly string EasyTierCorePath =
        Path.Combine(PaperConnectPath, "EasyTier", "easytier-windows-x86_64", "easytier-core.exe");

    public static readonly string EasyTierCliPath =
        Path.Combine(PaperConnectPath, "EasyTier", "easytier-windows-x86_64", "easytier-cli.exe");

    public static readonly string PreauthDir = Path.Combine(NeoProtonPath, "winegdk-preauth");

    /// <summary>
    ///     PreLoad.NET 组件的更新存放目录。
    ///     启动时从 PreLoad.NET-Release 仓库 Release 静默下载的新版 DLL 落在这里，
    ///     ModsCore.PreLoad / PreLoaderNet 释放实例文件时优先取用，缺失则回退内嵌资源。
    /// </summary>
    public static readonly string PreLoadPath = Path.Combine(RootConfigPath, "BedrockBoot.PreLoad");
    public static readonly string PreLoadDllPath = Path.Combine(PreLoadPath, "PreLoad.NET.dll");
    public static readonly string PreLoadVersionFile = Path.Combine(PreLoadPath, "version.json");

    public static readonly string DeviceJsonPath = Path.Combine(PreauthDir, "device.json");
    public static readonly string DeviceKeyPath = Path.Combine(PreauthDir, "device-key.pem");
    public static readonly string DeviceIdPath = Path.Combine(PreauthDir, "device-id.txt");
    public const string WinegdkReg = @"Software\Wine\WineGDK";
}