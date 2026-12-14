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
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BedrockBoot.Core.Global;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Helper;
using BedrockBoot.Standard.Entity;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.DialogContent;

public partial class DialogAddGameFolderContent : UserControl
{
    public DialogAddGameFolderContent()
    {
        InitializeComponent();
    }

    public bool ShowLauncherDirectoryOption { get; set; } = true;

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        if (!ShowLauncherDirectoryOption) return;

        GlobalModel.Config.AfterSave += OnConfigAfterSave;
        RefreshLauncherDirectoryOption();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        GlobalModel.Config.AfterSave -= OnConfigAfterSave;
        base.OnUnloaded(e);
    }

    private void OnConfigAfterSave(object? sender, EventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (IsLoaded) RefreshLauncherDirectoryOption();
    });

    private void RefreshLauncherDirectoryOption()
    {
        var isAvailable = !GameInfoHelper.IsGameFolderRegistered(GameInfoHelper.LauncherDirectoryEntry);
        if (!isAvailable) UseLauncherDirectoryCheckBox.IsChecked = false;
        UseLauncherDirectoryCheckBox.IsVisible = isAvailable;
    }

    private string? _manualPath;
    private string? _manualName;

    private void UseLauncherDirectory_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        var useLauncherDirectory = UseLauncherDirectoryCheckBox.IsChecked == true;
        if (useLauncherDirectory)
        {
            _manualPath = PathInputBox.Text;
            _manualName = PathNameInputBox.Text;
            PathInputBox.Text = GameInfoHelper.ResolveGamePath(GameInfoHelper.LauncherDirectoryEntry);
            PathNameInputBox.Text = GameFolderHelper.LauncherDirectoryName;
        }
        else
        {
            PathInputBox.Text = _manualPath;
            PathNameInputBox.Text = _manualName;
        }

        PathInputBox.IsEnabled = !useLauncherDirectory;
        PathNameInputBox.IsEnabled = !useLauncherDirectory;
        OpenChooseFolderBtn.IsEnabled = !useLauncherDirectory;
    }

    internal GameFolderInfo? GetNewFolder() => CreateFolderInfo(FolderPath, FolderName);

    internal static GameFolderInfo? CreateFolderInfo(string path, string? name)
    {
        path = path.Trim();
        var fullPath = GameInfoHelper.GetExistingGameDirectory(path);
        if (fullPath == null) return null;

        if (GameInfoHelper.IsLauncherDirectoryEntry(path))
            return new GameFolderInfo
            {
                GameFolderPath = GameInfoHelper.LauncherDirectoryEntry,
                GameFolderName = GameFolderHelper.LauncherDirectoryName
            };

        var folderName = Path.GetFileName(fullPath);
        return new GameFolderInfo
        {
            GameFolderPath = path,
            GameFolderName = string.IsNullOrWhiteSpace(name)
                ? (string.IsNullOrEmpty(folderName) ? fullPath : folderName)
                : name
        };
    }

    private static I18nManager i18n => I18nManager.Instance;

    /// <summary>
    ///     获取或设置选中的文件夹路径
    /// </summary>
    public string FolderPath
    {
        get => UseLauncherDirectoryCheckBox.IsChecked == true
            ? GameInfoHelper.LauncherDirectoryEntry
            : PathInputBox.Text ?? string.Empty;
        set => PathInputBox.Text = value;
    }

    /// <summary>
    ///     获取或设置文件夹的显示名称
    /// </summary>
    public string FolderName
    {
        get => PathNameInputBox.Text ?? string.Empty;
        set => PathNameInputBox.Text = value;
    }

    /// <summary>
    ///     调用系统文件夹选择器
    /// </summary>
    private async void OpenChooseFolderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        // 调用 Avalonia 11+ 标准存储提供程序
        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(
            new FolderPickerOpenOptions
            {
                Title = i18n["Dialog.AddFolder.Picker.Title"],
                AllowMultiple = false
            });

        if (UseLauncherDirectoryCheckBox.IsChecked != true && folders is { Count: > 0 })
            try
            {
                var folder = folders[0];
                var path = folder.Path.LocalPath;

                // 路径合法性初步校验
                if (string.IsNullOrEmpty(path)) throw new InvalidOperationException("Path is null");

                PathInputBox.Text = path;

                // 修正：获取当前选中的文件夹名称（而非其父级名称）
                // 使用 DirectoryInfo 处理路径，能自动适配不同系统的路径分隔符
                var dirInfo = new DirectoryInfo(path);

                // 如果是磁盘根目录（如 C:\），则使用全路径作为名称
                PathNameInputBox.Text = string.IsNullOrEmpty(dirInfo.Name) || dirInfo.Name == dirInfo.Root.Name
                    ? path
                    : dirInfo.Name;
            }
            catch (Exception ex)
            {
                Console.WriteLine($@"Folder selection error: {ex.Message}");

                // 提示用户路径无效
                DialogHost.Close();
                DialogHost.Show(new DialogInfo
                {
                    Title = i18n["MainWindow.Dialog.Error.Title"],
                    Content = i18n["Dialog.AddFolder.Error.InvalidPath"],
                    CloseButtonText = i18n["MainWindow.Common.Confirm"]
                });
            }
    }
}