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
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using BedrockBoot.Models.Pack.DllMods.LeviLamina.Installer;
using BedrockBoot.Models.Pack.DllMods.ModsManagers;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.DialogContent.Loader.LeviLamina;

public partial class DialogInstallLeviLaminaModContent : UserControl
{
    private readonly string _installString;
    private readonly string _savePath;
    private readonly string _manifestUrl;
    private LipClient _client;

    public DialogInstallLeviLaminaModContent()
    {
        InitializeComponent();
    }

    public DialogInstallLeviLaminaModContent(string installString, string savePath, string manifestUrl)
        : this()
    {
        _installString = installString;
        _savePath = savePath;
        _manifestUrl = manifestUrl;

        Install();
    }

    public async void Install()
    {
        try
        {
            _client = new LipClient(_savePath) { ManifestUrl = _manifestUrl };

            _client.ProgressWithTransfer += (progress, transfer) =>
            {
                Dispatcher.UIThread.Invoke(() =>
                {
                    InstallProgressBar.IsIndeterminate = false;
                    InstallProgressText.Text = $"{progress} %";
                    if (transfer != null) InstallProgressBar.Update(transfer);
                    else InstallProgressBar.Value = progress;

                    // 当进度达到100%时关闭对话框
                    if (progress >= 100)
                    {
                        DialogHost.Close();
                    }
                });
            };

            await _client.InstallAsync(_installString);

            // 安装落地后收尾：写来源标记 .bb/source.json（安装即绑定，检查更新免匹配）+ 拉取图标；失败不影响安装结果
            await FinalizeSourceBindingAsync();
        }
        catch (Exception ex)
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                InstallProgressText.Text = string.Format(I18nManager.Instance["UI.Dialog.LeviLamina.InstallFailed"], ex.Message);
                InstallProgressBar.IsIndeterminate = false;
            });

            // 延迟关闭对话框，让用户看到错误信息
            await Task.Delay(3000);
            Dispatcher.UIThread.Invoke(DialogHost.Close);
        }
    }

    /// <summary>按安装串反查模组落点并收尾：source.json 绑定 + 图标。安装串形如 tooth#label@version。</summary>
    private async Task FinalizeSourceBindingAsync()
    {
        // tooth 部分即远端 id；变体标签(#xxx)与版本(@x.y.z)都不参与目录名
        var tooth = _installString.Split('@')[0].Split('#')[0];
        if (string.IsNullOrEmpty(tooth)) return;

        await LeviModInstallFinalizer.FinalizeAsync(_savePath, tooth, null);
        _ = BedrockBoot.Models.Helper.StorageRefresh.InstanceAsync(_savePath);
    }

    public void Dispose()
    {
        _client?.Dispose();
        _client = null;
    }
}
