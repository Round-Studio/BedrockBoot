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
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.VisualTree;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Core;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Pack.DllMods;
using BedrockBoot.Models.Pack.DllMods.LeviLamina;
using BedrockBoot.Standard.Interface.ModLoader;
using BedrockBoot.Views.Control.Items;
using BedrockBoot.Views.TaskItem;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.View;
using BedrockBoot.Models.Helper;
using HostDialog = OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog.DialogContent;

namespace BedrockBoot.Views.DialogContent.Install;

public partial class DialogGameInstallInfoContent : UserControl
{
    public DialogGameInstallInfoContent()
    {
        InitializeComponent();
        SourceSelBox.SelectionChanged += (_, _) => UpdateInstallButton();
        InstallName.TextChanged += (_, _) => ValidateInstallTarget();
        InstallName.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.TextProperty)
                ValidateInstallTarget();
        };
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // 小窗口下高度由弹窗外边距限制，左右间距保持不变。
        this.FindAncestorOfType<DialogBorder>()?.SetCurrentValue(MarginProperty, new Thickness(50, 30));
        // OnePointUI 的弹窗默认在外层接管滚轮。此处由左右两列独立滚动。
        this.FindAncestorOfType<ScrollViewer>()?.SetCurrentValue(
            ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        ValidateInstallTarget();
        UpdateInstallButton();
    }

    private DialogAddGameInstanceConfigContent? _pack;
    private bool _validateTarget;
    private bool _hasTargetError;

    // 整合包只替换右侧实例选项；选源、测速和缓存沿用普通安装流程。
    internal void SetPackOptionsLoading(DialogAddGameInstanceConfigContent pack)
    {
        _pack = pack;
        InstanceOptions.Children.Clear();
        InstanceOptions.Children.Add(pack);
        pack.OptionsChanged += UpdateInstallButton;
        pack.FolderChanged += () => { if (BuildInfo != null) CheckPack(); };
        UpdateInstallButton();
    }

    internal void SetPackBuild(BuildInfo info, bool changeSource = false)
    {
        BuildInfo = info;
        CheckPack();
        if (changeSource) IsUsePackIns.IsChecked = false;
        UpdateInstallButton();
    }

    internal void ShowSourceError(string message)
    {
        LoadRing.IsVisible = false;
        NoSourcesText.Text = message;
        NoSourcesText.IsVisible = true;
    }

    private void UpdateInstallButton()
    {
        // InstanceInstaller 将“安装”放在 OnePointUI 的 CloseBtn 槽位。
        var install = this.FindAncestorOfType<HostDialog>()?.FindControl<Button>("CloseBtn");
        if (install != null)
            install.IsEnabled = (UsePack || !string.IsNullOrWhiteSpace(SelectedSource?.Url)) &&
                                (_pack?.CanInstall ?? !_hasTargetError);
    }

    private readonly string? _preferredLeviLaminaVersion;

    public DialogGameInstallInfoContent(BuildInfo info) : this(info, null)
    {
    }

    internal DialogGameInstallInfoContent(BuildInfo info, string? preferredLeviLaminaVersion) : this()
    {
        BuildInfo = info;
        _preferredLeviLaminaVersion = preferredLeviLaminaVersion;
        UpdateUI();
    }

    private static I18nManager i18n => I18nManager.Instance;
    public List<GameDownloadUrlInfo>? Sources { get; set; }
    public BuildInfo BuildInfo { get; set; } = null!;

    internal GameDownloadUrlInfo? SelectedSource => GameDownloadSourceItem.GetSelectedSource(SourceSelBox);

    public string InstanceName => InstallName.Text;

    public int SelectedFolderIndex => InstallFolder.SelectedIndex;

    public int SelectedSourceIndex => SelectedSource is { } source ? Sources?.IndexOf(source) ?? -1 : -1;

    public bool UsePack => IsUsePackIns.IsChecked ?? false;

    public bool SourcesReady => SelectedSource != null;

    public void UpdateUI()
    {
        _validateTarget = true;
        InstallFolder.Items.Clear();
        var folders = GlobalModel.Config.Data.GameFolders;
        if (folders is { Count: > 0 })
        {
            foreach (var folder in folders)
                InstallFolder.Items.Add($"[{GameFolderHelper.GetDisplayName(folder)}] {GameFolderHelper.GetDisplayPath(folder)}");
            InstallFolder.SelectedIndex = Math.Clamp(GlobalModel.Config.Data.GameFolderSelIndex, 0, folders.Count - 1);
        }

        InstallName.Text = BuildInfo.Key;
        CheckPack();
        ValidateInstallTarget();
        _ = LoadSourcesAsync(() => PlatformCore.GetPackageUrls(BuildInfo));
        _ = PopulateLoadersAsync();
    }

    internal void RestoreDownloadSettings(string gameName, string installFolder)
    {
        _validateTarget = true;
        InstallName.Text = gameName;
        var index = GlobalModel.Config?.Data?.GameFolders?.FindIndex(f => f.GameFolderPath == installFolder) ?? -1;
        if (index >= 0) InstallFolder.SelectedIndex = index;
        // 更换下载源时先展示线路，即使本地有上一次下载的缓存包。
        IsUsePackIns.IsChecked = false;
        ValidateInstallTarget();
    }

    internal bool ValidateInstallTarget()
    {
        if (_pack != null || !_validateTarget)
        {
            _hasTargetError = false;
            TargetErrorText.IsVisible = false;
            TargetErrorText.Text = string.Empty;
            return true;
        }

        string? errorKey = null;
        var folder = GlobalModel.Config?.Data?.GameFolders?.ElementAtOrDefault(InstallFolder.SelectedIndex)?.GameFolderPath;
        var name = InstallName.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(folder) || GameInfoHelper.GetExistingGameDirectory(folder) == null ||
            !GamePackageInstaller.IsValidInstanceName(name))
        {
            errorKey = "Integration.Conflict";
        }
        else
        {
            try
            {
                var targetPath = Path.Combine(GameInfoHelper.GetVersionsPath(folder), name);
                if (Path.Exists(targetPath))
                    errorKey = "Dialog.GameInstallInfo.DirectoryExists";
            }
            catch (Exception ex) when (CacheFiles.IsFileError(ex))
            {
                errorKey = "Integration.Conflict";
            }
        }

        _hasTargetError = errorKey != null;
        TargetErrorText.IsVisible = _hasTargetError;
        TargetErrorText.Text = errorKey == null ? string.Empty : i18n[errorKey];
        UpdateInstallButton();
        return !_hasTargetError;
    }

    internal async Task LoadSourcesAsync(Func<Task<List<GameDownloadUrlInfo>>> fetch)
    {
        Sources = null;
        SourceSelBox.Items.Clear();
        FailedSources.IsVisible = NoSourcesText.IsVisible = false;
        LoadRing.IsVisible = true;
        try
        {
            var sources = await Task.Run(fetch).WaitAsync(TimeSpan.FromSeconds(20));
            await PopulateSourcesAsync(sources);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"获取下载源失败：{ex.Message}");
            NoSourcesText.IsVisible = true;
        }
        finally
        {
            LoadRing.IsVisible = false;
        }
    }

    internal async Task PopulateSourcesAsync(List<GameDownloadUrlInfo>? sources,
        Func<GameDownloadSourceItem, Task<bool>>? probe = null)
    {
        Sources = sources?.Where(s => !string.IsNullOrWhiteSpace(s?.Url)).ToList() ?? [];
        var failures = 0;
        await GameDownloadSourceItem.PopulateAsync(SourceSelBox, Sources, () => LoadRing.IsVisible = false,
            new Thickness(8), probe: probe, onFailure: count =>
            {
                failures = count;
                FailedSourceCount.Text = count.ToString();
                FailedSources.IsVisible = true;
            });
        // 全部测速失败时仍保留线路供手动选择。
        NoSourcesText.IsVisible = failures == Sources.Count;
        LoadRing.IsVisible = false;
    }

    private async Task PopulateLoadersAsync()
    {
        foreach (var entry in LoadersManager.AllLoaders)
        {
            var isLevi = entry.Key == "levilamina";
            var isPreferredLoader = isLevi && _preferredLeviLaminaVersion != null;
            var item = new ModLoaderInstallItem(entry.Create());
            bool enabled;
            if (isLevi)
            {
                List<string> versions = isPreferredLoader
                    ? [_preferredLeviLaminaVersion!]
                    : (await LeviLaminaVersionDb.FetchAsync())?.GetLeviLaminaVersions(BuildInfo.ID) ?? [];
                ConfigureLeviLamina(item, versions);
                enabled = versions.Count > 0;
            }
            else
            {
                enabled = entry.Key == "preload.net" || await entry.AbleToInstallAsync(BuildInfo.ID);
            }

            var row = new ItemViewItem
            {
                Content = item,
                Padding = new Thickness(12),
                Tag = entry.Key,
                IsEnabled = enabled
            };
            // 默认禁用样式会把整个卡片（含红色提示）降至 30% 不透明度。
            if (isLevi && !enabled) row.Opacity = 1;
            ModLoadersBox.Items.Add(row);
            if (isPreferredLoader)
                ModLoadersBox.SelectedIndex = ModLoadersBox.Items.Count - 1;
            else if (ModLoadersBox.SelectedIndex < 0 && _preferredLeviLaminaVersion == null)
                ModLoadersBox.SelectedIndex = 0;
        }
    }

    internal void ConfigureLeviLamina(ModLoaderInstallItem item, List<string> versions)
    {
        LeviLaminaVersionChooseBox.ItemsSource = versions;
        LeviLaminaVersionChooseBox.SelectedIndex = versions.Count > 0 ? 0 : -1;
        item.ShowVersion(LeviLaminaVersionChooseBox, i18n["Dialog.GameInstallInfo.NoAvailableVersion"]);
    }

    /// <summary>用户选中的加载器注册键；null 表示走默认（不装加载器）。</summary>
    public string? SelectedLoaderKey =>
        (ModLoadersBox.SelectedItem as ItemViewItem)?.Tag as string;

    /// <summary>选中的 LeviLamina 版本；仅 SelectedLoaderKey == "levilamina" 时有意义。</summary>
    public string? SelectedLeviLaminaVersion =>
        LeviLaminaVersionChooseBox.SelectedItem as string;

    private void ModLoadersBox_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        ModLoaderVersionChoosePanel.IsVisible = SelectedLoaderKey == "levilamina";
    }

    public void ExecuteInstallTask()
    {
        var usePack = UsePack;
        var hasLocalPack = usePack && HasAnyCachedPack();
        // 点击安装会先关闭弹窗。无源或仍在查询时不要再向 DialogHost 排队弹窗。
        if (!hasLocalPack && SelectedSource == null && (LoadRing.IsVisible || NoSourcesText.IsVisible)) return;

        if ((_preferredLeviLaminaVersion != null && SelectedLoaderKey == null) ||
            (SelectedLoaderKey == "levilamina" && SelectedLeviLaminaVersion == null))
        {
            ShowErrorDialogAsync(i18n["Download.Prerequisite.NoLevi.BuildUnavailable"]);
            return;
        }

        if (!hasLocalPack)
        {
            if (SelectedSource is not { } selectedSource)
            {
                ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.NoValidSource"]);
                return;
            }

            if (string.IsNullOrEmpty(selectedSource.Url))
            {
                ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.InvalidSource"]);
                return;
            }
        }

        if (_pack == null && !ValidateInstallTarget())
        {
            ShowErrorDialogAsync(string.IsNullOrEmpty(TargetErrorText.Text)
                ? i18n["Integration.Conflict"]
                : TargetErrorText.Text);
            return;
        }

        if (InstallFolder.SelectedIndex < 0 || InstallFolder.SelectedIndex >= InstallFolder.Items.Count)
        {
            ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.NoValidFolder"]);
            return;
        }

        var gameFolders = GlobalModel.Config.Data.GameFolders;
        if (gameFolders == null || InstallFolder.SelectedIndex >= gameFolders.Count)
        {
            ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.InvalidGameFolder"]);
            return;
        }

        var targetFolder = gameFolders[InstallFolder.SelectedIndex];
        if (targetFolder == null || string.IsNullOrEmpty(targetFolder.GameFolderPath))
        {
            ShowErrorDialogAsync(I18nManager.Instance["UI.Dialog.Install.InvalidInstallPath"]);
            return;
        }

        var targetPath = targetFolder.GameFolderPath;

        try
        {
            Directory.CreateDirectory(GameInfoHelper.ResolveGamePath(targetPath));
        }
        catch (Exception ex)
        {
            ShowErrorDialogAsync(string.Format(I18nManager.Instance["UI.Dialog.Install.CreateFolderFailed"], ex.Message));
            return;
        }

        TaskDownloadGameItem.Install(
            BuildInfo,
            SelectedSource?.Url,
            usePack,
            targetPath,
            InstallName.Text?.Trim() ?? string.Empty,
            installedCallBack: null,
            installLeviLaminaVersion: SelectedLoaderKey == "levilamina"
                ? SelectedLeviLaminaVersion
                : null
        );
    }

    private async void ShowErrorDialogAsync(string message)
    {
        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            DialogHost.Show(new DialogInfo
            {
                Title = i18n["MainWindow.Dialog.Error.Title"],
                Content = message,
                CloseButtonText = i18n["MainWindow.Common.Confirm"],
                CloseAction = () => Models.Global.GlobalModel.MainWindow?.CloseDraw()
            });
        });
    }

    private void IsUsePackIns_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        SourceGrid.IsVisible = !UsePack;
        UpdateInstallButton();
    }

    private void InstallFolder_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (InstallFolder.SelectedIndex < 0)
        {
            ValidateInstallTarget();
            return;
        }

        try
        {
            CheckPack();
        }
        catch
        {
        }

        ValidateInstallTarget();
    }

    private bool HasAnyCachedPack()
    {
        var folder = _pack != null ? _pack.Folder : GlobalModel.Config?.Data?.GameFolders?
            .ElementAtOrDefault(InstallFolder.SelectedIndex)?.GameFolderPath;
        if (string.IsNullOrWhiteSpace(folder)) return false;

        var packagePath = Path.Combine(GameInfoHelper.ResolveGamePath(folder),
            "version_save", $"{BuildInfo.ID}.insPack");
        if (File.Exists(packagePath)) return true;

        return Core.Models.Helper.GamePackageCacheIndex.Find(
            BuildInfo.ID, BuildInfo.BuildType.ToString()) != null;
    }

    private bool CheckPack()
    {
        var hasPack = HasAnyCachedPack();
        IsUsePackIns.IsChecked = hasPack;
        IsUsePackIns.IsVisible = hasPack;

        return hasPack;
    }
}