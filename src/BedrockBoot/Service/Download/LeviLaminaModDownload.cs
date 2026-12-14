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
using System.Linq;
using System.Threading.Tasks;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.Game.Instance;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Views.DialogContent.Loader.LeviLamina;
using BedrockBoot.Views.Pages;
using BedrockLauncher.Core;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using GlobalModel = BedrockBoot.Models.Global.GlobalModel;
using LeviLoader = BedrockBoot.Models.Pack.DllMods.Loaders.LeviLamina;

namespace BedrockBoot.Service.Download;

internal static class LeviLaminaModDownload
{
    internal static async Task OpenAsync(LeviModEntry entry, LeviModVersion version, string label)
    {
        if (!DownloadPrerequisites.RequireGameDirectory()) return;

        var spec = LeviModsSource.GetLeviLaminaSpec(LeviModsSource.GetVariantAsset(version, label));
        var games = await DownloadPrerequisites.ScanInstalledGamesAsync();
        var installed = await Task.Run(() => games
            .Select(game => new LeviLoader { GameInstance = game })
            .Where(loader => loader.IsInstalled())
            .Select(loader => (Game: loader.GameInstance, Version: loader.GetInstalledVersion()))
            .Where(pair => !string.IsNullOrEmpty(pair.Version) && LeviVersionSpec.Matches(pair.Version, spec))
            .ToArray());
        if (installed.Length > 0)
        {
            ShowInstallModDialog(entry, version, label, installed);
            return;
        }

        var database = await LeviLaminaVersionDb.FetchAsync();
        var candidate = FindInstallCandidate(games, database, spec);
        if (DownloadPrerequisites.RequireGameDirectory())
            ShowMissingLoader(spec, candidate, database);
    }

    internal static (VersionConfig? Game, List<string> Versions) FindInstallCandidate(
        IEnumerable<VersionConfig> games, LeviLaminaVersionDb? database, string? spec)
    {
        if (database == null) return (null, []);
        foreach (var game in games.Where(game =>
                     !OperatingSystem.IsLinux() || game.Info.BuildType == MinecraftBuildTypeVersion.GDK))
        {
            var versions = LeviLoader.GetInstallVersions(database, game.Info.Version)
                .Where(version => LeviVersionSpec.Matches(version, spec)).ToList();
            if (versions.Count > 0) return (game, versions);
        }

        return (null, []);
    }

    private static void ShowInstallModDialog(LeviModEntry entry, LeviModVersion version, string label,
        IReadOnlyList<(VersionConfig Game, string Version)> installed)
    {
        var i18n = I18nManager.Instance;
        var dialog = new DialogChooseLeviLaminaModInstallInstanceContent(entry, version, label, installed);
        DialogHost.Show(new DialogInfo
        {
            Title = string.Format(i18n["LeviLamina.Search.Install"], entry.Name, version.Version),
            Content = dialog,
            CloseButtonText = i18n["Shared.Action.Confirm"],
            PrimaryButtonText = i18n["Shared.Action.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = async () =>
            {
                if (dialog.SavePath is { Length: > 0 } path)
                    await new LeviLaminaModsInstaller(entry, version, label).Install(path);
            }
        });
    }

    private static void ShowMissingLoader(string? spec, (VersionConfig? Game, List<string> Versions) candidate,
        LeviLaminaVersionDb? database)
    {
        var i18n = I18nManager.Instance;
        var game = candidate.Game;
        var download = i18n["Download.Prerequisite.DownloadInstance"];
        Action downloadAction = async () => await DownloadInstanceAsync(spec, database);
        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Download.Prerequisite.NoLevi.Title"],
            Content = string.IsNullOrWhiteSpace(spec)
                ? i18n["Download.Prerequisite.NoLevi.Message"]
                : string.Format(i18n["Download.Prerequisite.NoLevi.Requirement"], spec),
            SecondaryButtonText = game != null ? i18n["Shared.Action.Cancel"] : null,
            PrimaryButtonText = game != null ? download : i18n["Shared.Action.Cancel"],
            PrimaryAction = game != null ? downloadAction : null,
            CloseButtonText = game != null ? i18n["Download.Prerequisite.InstallLoader"] : download,
            CloseAction = game != null
                ? () => OpenLoaderPage(game, candidate.Versions)
                : downloadAction,
            AccountButton = DialogButtons.CloseButton
        });
    }

    private static async Task DownloadInstanceAsync(string? spec, LeviLaminaVersionDb? database)
    {
        if (!DownloadPrerequisites.RequireGameDirectory()) return;

        database ??= await LeviLaminaVersionDb.FetchAsync();
        if (database != null)
        {
            var builds = await Task.Run(() => VersionHelper.GetVersions());
            var (build, version) = FindDownloadCandidate(builds, database, spec);
            if (build != null && version != null)
            {
                new InstanceInstaller(build).Install(version);
                return;
            }
        }

        var i18n = I18nManager.Instance;
        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Download.Prerequisite.NoLevi.Title"],
            Content = i18n["Download.Prerequisite.NoLevi.BuildUnavailable"],
            PrimaryButtonText = i18n["Shared.Action.Cancel"],
            CloseButtonText = i18n["Download.Prerequisite.Go"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = DownloadPrerequisites.OpenMinecraftSearch
        });
    }

    internal static (BuildInfo? Build, string? Version) FindDownloadCandidate(IEnumerable<BuildInfo> builds,
        LeviLaminaVersionDb database, string? spec)
    {
        var candidates = builds
            .Where(build => !OperatingSystem.IsLinux() || build.BuildType == MinecraftBuildTypeVersion.GDK)
            .Select(build => (Build: build, Versions: database.GetLeviLaminaVersions(build.ID)))
            .Where(pair => pair.Versions.Count > 0).ToList();
        var version = LeviVersionSpec.SelectBest(candidates.SelectMany(pair => pair.Versions).Distinct(), spec);
        if (version == null) return (null, null);

        var build = candidates.Where(pair => pair.Versions.Contains(version))
            .Select(pair => pair.Build)
            .OrderByDescending(item => item.Type == MinecraftGameTypeVersion.Release)
            .ThenByDescending(item => item.BuildType == MinecraftBuildTypeVersion.GDK)
            .FirstOrDefault();
        return (build, version);
    }

    private static void OpenLoaderPage(VersionConfig game, List<string> versions)
    {
        var window = GlobalModel.MainWindow;
        if (window?.MainFrame.GetCurrentPage() is not MainPage main) return;

        main.SelectTagPage("main:manager");
        window.OpenInstanceLoaders(game, page =>
        {
            var loader = new LeviLoader { GameInstance = game, OnUpdate = page.RefreshLoaders };
            loader.ShowInstallVersionDialog(versions);
        });
    }
}
