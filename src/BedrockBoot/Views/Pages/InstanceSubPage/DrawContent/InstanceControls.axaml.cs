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
using System.Text;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.Integration;
using BedrockBoot.Views.TaskItem;
using BedrockBoot.Standard.Interface;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DrawContent;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using Round.SDK.Plugin.BedrockBoot.Register;

namespace BedrockBoot.Views.Pages.InstanceSubPage.DrawContent;

public partial class InstanceControls : ISetting
{
    public InstanceControls()
    {
        IsEdit = false;
        InitializeComponent();

#if LINUX || OSX
        JumpItemBtn.IsVisible = false;
#endif

        Expansion.IsVisible = RegisterService.API.InstanceControlItems.Count > 0;
        RegisterService.API.InstanceControlItems.ForEach(it =>
        {
            var item = new SettingCard
            {
                Header = it.Header,
                Description = it.Description,
                Glyph = it.ItemGlyph,
                IsClickable = true
            };
            item.Click += (sender, args) => it.Callback?.Invoke(VersionInfo?.VersionPath!);
            ExpansionPanel.Children.Add(item);
            ExpansionPanel.IsVisible = true;
        });
    }

    public InstanceControls(VersionConfig versionInfo) : this()
    {
        VersionInfo = versionInfo;
    }

    private static I18nManager i18n => I18nManager.Instance;

    public VersionConfig VersionInfo { get; set; }

    /// <summary>
    ///     删除实例逻辑
    /// </summary>
    private void DeleteBtn_OnClick(object? sender, RoutedEventArgs e) => ConfirmDelete(VersionInfo);

    internal static void ConfirmDelete(VersionConfig instance, bool closeDrawer = true)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Instance.Control.Delete.Confirm.Title"],
            Content = string.Format(i18n["Instance.Control.Delete.Confirm.Content"],
                instance.Info.VersionName, instance.Info.Version),
            CloseButtonText = i18n["MainWindow.Common.Cancel"],
            PrimaryButtonText = i18n["MainWindow.Common.Delete"],
            PrimaryAction = () =>
            {
                DialogHost.Show(new DialogInfo
                {
                    Title = string.Format(i18n["Instance.Control.Delete.Process.Title"], instance.Info.VersionName),
                    Content = new DialogDeleteGameContent(instance, closeDrawer)
                });
            },
            AccountButton = DialogButtons.PrimaryButton
        });
    }

    /// <summary>
    ///     创建桌面快捷方式
    /// </summary>
    private async void JumpItemBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = i18n["Instance.Control.Shortcut.Save.Title"],
            SuggestedFileName = $"{i18n["Instance.Control.Shortcut.Prefix"]} {VersionInfo.Info.VersionName}",
            FileTypeChoices = new[]
            {
                new FilePickerFileType(i18n["Instance.Control.Shortcut.FileType"])
                {
                    Patterns = new[] { "*.lnk" }
                }
            }
        });

        if (file is not null)
            try
            {
                var shortcutPath = file.TryGetLocalPath();
                if (string.IsNullOrEmpty(shortcutPath)) return;

                if (!shortcutPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                    shortcutPath = Path.ChangeExtension(shortcutPath, ".lnk");

                var targetPath = Process.GetCurrentProcess().MainModule?.FileName ?? string.Empty;
                var arguments = $"-jump \"{VersionInfo.VersionPath}\"";

                // 发布版为 full trim + 单文件，COM interop 在裁剪下已损坏（WshShell 会抛
                // NullReferenceException），因此直接按 MS-SHLLINK 写出 .lnk，不经过 COM
                ShellLinkFile.Create(shortcutPath, targetPath, arguments,
                    Path.GetDirectoryName(targetPath) ?? string.Empty,
                    $"BedrockBoot Quick Launch - {VersionInfo.Info.VersionName}",
                    targetPath, SourceList.MinecraftIconID);

                DialogHost.Show(new DialogInfo
                    {
                        Title = i18n["Instance.Control.Shortcut.Success.Title"],
                        Content = string.Format(i18n["Instance.Control.Shortcut.Success.Content"],
                            Path.GetFileName(shortcutPath), Path.GetDirectoryName(shortcutPath)),
                        CloseButtonText = i18n["MainWindow.Common.Confirm"],
                        PrimaryButtonText = i18n["Instance.Control.Shortcut.Action.OpenFolder"],
                        PrimaryAction = () =>
                        {
                            try
                            {
                                if (OperatingSystem.IsWindows())
                                    Process.Start("explorer.exe", $"/select,\"{shortcutPath}\"");
                                else if (OperatingSystem.IsMacOS())
                                    Process.Start(new ProcessStartInfo("open") { ArgumentList = { "-R", shortcutPath } });
                                else if (Path.GetDirectoryName(shortcutPath) is { } dir)
                                    Process.Start(new ProcessStartInfo("xdg-open") { ArgumentList = { dir } });
                            }
                            catch
                            {
                                /* Ignore */
                            }
                        }
                    });
            }
            catch (Exception ex)
            {
                DialogHost.Show(new DialogInfo
                {
                    Title = i18n["Instance.Control.Shortcut.Failed.Title"],
                    Content = $"{i18n["Instance.Control.Shortcut.Failed.Content"]}\n\n{ex.Message}",
                    CloseButtonText = i18n["MainWindow.Common.Confirm"]
                });
            }
    }

    /// <summary>
    ///     导入/迁移配置
    /// </summary>
    private void ImportConfig_OnClick(object? sender, RoutedEventArgs e)
    {
        var body = new DialogChooseGameContent();
        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Instance.Control.Import.Choose.Title"],
            Content = body,
            CloseButtonText = i18n["MainWindow.Common.Confirm"],
            PrimaryButtonText = i18n["MainWindow.Common.Cancel"],
            CloseAction = () =>
            {
                var confBody = new DialogImportInstanceConfigContent();
                DialogHost.Show(new DialogInfo
                {
                    Title = i18n["Instance.Control.Import.Content.Title"],
                    Content = confBody,
                    CloseButtonText = i18n["Instance.Control.Import.Action.Start"],
                    PrimaryButtonText = i18n["MainWindow.Common.Cancel"],
                    CloseAction = () =>
                    {
                        var conf = confBody.MigrationConfig;
                        conf.NewVersionConfig = VersionInfo;
                        conf.OldVersionConfig = body.VersionConfig;

                        DialogHost.Show(new DialogInfo
                        {
                            Title = i18n["Instance.Control.Import.Progress.Title"],
                            Content = new DialogMigrationGameConfigContent(conf)
                        });
                    }
                });
            }
        });
    }

    /// <summary>
    ///     导出整合包
    /// </summary>
    private void MakePack_OnClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is not { } top) return;
        var instance = VersionInfo;
        try
        {
            var dialog = new DialogMakeIntegrationPackConfigContent(instance);
            DialogHost.Show(new DialogInfo
            {
                Content = dialog,
                Title = i18n["Instance.Control.Pack.Dialog.Title"],
                CloseButtonText = i18n["Instance.Controls.ExportPack.Title"],
                SecondaryButtonText = i18n["MainWindow.Common.Cancel"],
                AccountButton = DialogButtons.CloseButton,
                CloseAction = () => _ = ExportAsync(dialog)
            });
        }
        catch (Exception ex) { ShowError(ex); }

        async System.Threading.Tasks.Task ExportAsync(DialogMakeIntegrationPackConfigContent dialog)
        {
            try
            {
                var request = dialog.CreateRequest(instance);
                var file = await top.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
                {
                    Title = i18n["Instance.Control.Pack.Save.Title"], DefaultExtension = "mcpint",
                    SuggestedFileName = IntegrationArchive.IsName(request.Info.Name) ? request.Info.Name + ".mcpint" : "pack.mcpint",
                    ShowOverwritePrompt = true,
                    FileTypeChoices = [new FilePickerFileType(i18n["Instance.Control.Pack.FileType"]) { Patterns = ["*.mcpint"] }]
                });
                if (file?.TryGetLocalPath() is not { } path) return;
                TaskIntegrationPackItem.Start(true, request.Info.Name, (progress, token) =>
                    new IntegrationPackager(instance).ExportAsync(request, path, progress, token));
            }
            catch (Exception ex) { ShowError(ex); }
        }

        void ShowError(Exception ex) => GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = i18n["Instance.Controls.ExportPack.Title"], Message = ex.Message, NoticeType = NoticeType.Error
        });
    }

    private void UpdateBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        DialogHost.Show(new()
        {
            Title = I18nManager.Instance["Instance.Upgrade.Warn.Title"],
            Content = new StringBuilder()
                .AppendLine(I18nManager.Instance["Instance.Upgrade.Warn.Line1"])
                .AppendLine(I18nManager.Instance["Instance.Upgrade.Warn.Line2"])
                .AppendLine(I18nManager.Instance["Instance.Upgrade.Warn.Line3"]),
            CloseButtonText = i18n["MainWindow.Common.Confirm"],
            PrimaryButtonText = i18n["MainWindow.Common.Cancel"],
            CloseAction = () =>
            {
                GlobalModel.MainWindow.OpenDraw(new DrawUpdateInstanceContent(VersionInfo),
                    string.Format(I18nManager.Instance["Instance.Upgrade.WizardTitle"], VersionInfo.Info.VersionName, VersionInfo.Info.Version));
            }
        });
    }

    private void PublicSyncBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new DialogChooseInstanceUserContent(VersionInfo);
        DialogHost.Show(new()
        {
            Title = I18nManager.Instance["Instance.Upgrade.ChooseUser"],
            Content = dialog,
            CloseButtonText = i18n["MainWindow.Common.Confirm"],
            PrimaryButtonText = i18n["MainWindow.Common.Cancel"],
            AccountButton = DialogButtons.CloseButton,
            CloseAction = () =>
            {
                if (dialog.ChooseUser is not { } user) return;
                Core.Global.GlobalModel.Config.Data.PublicOptionsConfig = new()
                {
                    PubOptionsInstancePath = VersionInfo.VersionPath,
                    PubUser = user
                };
                Core.Global.GlobalModel.Config.Save();
            }
        });
    }
}
