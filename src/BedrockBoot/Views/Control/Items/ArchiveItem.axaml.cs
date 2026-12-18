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
using System.Diagnostics;
using System.IO;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform.Storage;
using BedrockBoot.Standard.Entity.Game.Pack.Archive;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Archive;
using BedrockBoot.Standard.Core;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Helper;

namespace BedrockBoot.Views.Control.Items;

public partial class ArchiveItem : UserControl
{
    private Bitmap? _worldIconBitmap;

    public ArchiveItem()
    {
        InitializeComponent();
    }

    public ArchiveItem(ArchiveInfo info, bool isView = false) : this()
    {
        ArchiveInfo = info;
        UpdateUI();

        ControlPanel.IsVisible = !isView;
    }

    private static I18nManager i18n => I18nManager.Instance;
    public ArchiveInfo? ArchiveInfo { get; set; }
    public Action? BackupAction { get; set; }
    private void BackupBtn_OnClick(object? sender, RoutedEventArgs e) => BackupAction?.Invoke();

    public Action? EditAction { get; set; }
    public Action? RefreshCallBack { get; set; }

    /// <summary>
    ///     更新存档卡片 UI
    /// </summary>
    public void UpdateUI()
    {
        if (ArchiveInfo == null) return;

        ArchiveCheck.EnsureLevelData(ArchiveInfo);

        UpdateSize(ArchiveInfo);
        WorldName.Text = ArchiveInfo.LevelWorldData.LevelName;

        // 时间转换与格式化
        var lastPlayedTime = UnixTimeConverter.UnixTimeStampToDateTime(ArchiveInfo.LevelWorldData.LastPlayed);
        WorldLastPlayed.Text = lastPlayedTime.ToString("yyyy/MM/dd HH:mm");

        // 标记是否为项目实例
        ProjectLabel.IsVisible = ArchiveInfo.IsProject;

        // 异步或流式加载图标，防止文件占用
        LoadWorldIcon(ArchiveInfo.IconPath);
    }

    private async void UpdateSize(ArchiveInfo info)
    {
        try
        {
        var result = await global::System.Threading.Tasks.Task.Run(() =>
        {
            var world = BedrockBoot.Core.Models.Helper.InstalledGameStorage.FolderBytes(info.Path);
            var uuidFile = Path.Combine(info.Path, ".bb", "uuid");
            var id = File.Exists(uuidFile) ? File.ReadAllText(uuidFile).Trim() : null;
            var backups = Guid.TryParse(id, out _) ? BedrockBoot.Core.Models.Helper.InstalledGameStorage.FolderBytes(
                Path.Combine(BedrockBoot.Models.Global.PathsList.ArchiveBackup, "backups", id)) : 0;
            return string.Format(i18n["Archive.SizeWithBackups"], SizeHelper.FormatBytes(world), SizeHelper.FormatBytes(world + backups));
        });
        if (ReferenceEquals(ArchiveInfo, info)) WorldSize.Text = result;
        }
        catch (Exception ex) when (BedrockBoot.Core.Models.Helper.CacheFiles.IsFileError(ex)) { WorldSize.Text = "—"; }
    }

    private void LoadWorldIcon(string? path)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

        try
        {
            _worldIconBitmap?.Dispose();
            _worldIconBitmap = null;

            using var stream = File.OpenRead(path);
            var bitmap = Bitmap.DecodeToWidth(stream, 256);
            _worldIconBitmap = bitmap;
            SettingExpander.ImageIcon = bitmap;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"Failed to load world icon: {ex.Message}");
        }
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        base.OnUnloaded(e);

        _worldIconBitmap?.Dispose();
        _worldIconBitmap = null;
    }

    /// <summary>
    ///     在资源管理器中打开存档目录
    /// </summary>
    private void OpenFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ArchiveInfo == null || !Directory.Exists(ArchiveInfo.Path)) return;

        PlatformCore.OpenFolder!.Open(ArchiveInfo.Path);
    }

    /// <summary>
    ///     导出存档为 .mcworld 包
    /// </summary>
    private async void SaveBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (ArchiveInfo == null) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = i18n["Archive.Export.Title"],
            DefaultExtension = "mcworld",
            SuggestedFileName = $"{ArchiveInfo.Name}.mcworld",
            FileTypeChoices = new[]
            {
                new FilePickerFileType(i18n["Archive.Export.FileType"])
                {
                    Patterns = new[] { "*.mcworld" }
                }
            }
        });

        var localPath = file?.TryGetLocalPath();
        if (string.IsNullOrEmpty(localPath)) return;

        try
        {
            ArchiveInfo.Save(localPath);
            GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
            {
                Title = i18n["Common.Success"],
                Message = i18n["Archive.Export.Success"],
                NoticeType = NoticeType.Info
            });
        }
        catch (Exception ex)
        {
            GlobalModel.MainWindow.Notice.AddNotice(new NoticeInfo
            {
                Title = i18n["MainWindow.Dialog.Error.Title"],
                Message = ex.Message,
                NoticeType = NoticeType.Error
            });
        }
    }

    private void EditBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        EditAction?.Invoke();
    }

    private void DeleteBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = I18nManager.Instance["Archive.Delete.Warn.Title"],
            Content = I18nManager.Instance["Archive.Delete.Warn.Content.Save"],
            PrimaryButtonText = I18nManager.Instance["Archive.Delete.Warn.Confirm"],
            CloseButtonText = I18nManager.Instance["Shared.Action.Cancel"],
            AccountButton = DialogButtons.PrimaryButton,
            PrimaryAction = () =>
            {
                ArchiveInfo.Delete();
                _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(ArchiveInfo.VersionInfo?.VersionPath);

                RefreshCallBack?.Invoke();
            }
        });
    }
}