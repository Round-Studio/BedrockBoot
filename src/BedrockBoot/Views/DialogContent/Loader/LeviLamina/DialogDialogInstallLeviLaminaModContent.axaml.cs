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

            _client.ProgressChanged += (sender, progress) =>
            {
                Dispatcher.UIThread.Invoke(() =>
                {
                    InstallProgressBar.IsIndeterminate = false;
                    InstallProgressText.Text = $"{progress} %";
                    InstallProgressBar.Value = progress;

                    // 当进度达到100%时关闭对话框
                    if (progress >= 100)
                    {
                        DialogHost.Close();
                    }
                });
            };

            await _client.InstallAsync(_installString);

            // 安装落地后拉取来源图标到模组目录 .bb/icon.png（模组列表显示用）；失败不影响安装结果
            await FetchSourceIconAsync();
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

    /// <summary>按安装串反查模组落点：LipClient 的放置规则把 mods 重定向到 ll.mods，图标写到对应模组文件夹的 .bb 里。</summary>
    private async Task FetchSourceIconAsync()
    {
        try
        {
            // 安装串的 tooth 部分即远端 id；变体标签(#xxx)与版本(@x.y.z)都不参与目录名
            var tooth = _installString.Split('@')[0].Split('#')[0];
            if (string.IsNullOrEmpty(tooth)) return;

            var llModsFolder = Path.Combine(_savePath, "config", "BedrockBoot2", "levilamina", "ll.mods");
            if (!Directory.Exists(llModsFolder)) return;

            // 匹配含 manifest.json 且 entry 命中该包的目录；直接按 name 匹配清单最可靠
            var entry = await LeviModsSource.GetModDetailAsync(tooth);
            if (entry == null) return;

            foreach (var folder in Directory.GetDirectories(llModsFolder))
            {
                var manifestFile = Path.Combine(folder, "manifest.json");
                if (!File.Exists(manifestFile)) continue;

                try
                {
                    var manifest = System.Text.Json.JsonSerializer.Deserialize<BedrockBoot.Models.Pack.DllMods.ModsManagers.LocalManifest>(
                        await File.ReadAllTextAsync(manifestFile));
                    if (manifest?.Name == entry.Name)
                    {
                        await LeviModIconFetcher.FetchAsync(entry, folder);
                        return;
                    }
                }
                catch
                {
                    // 单个目录的清单读不出来不影响其它目录
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"安装后拉取图标失败: {ex.Message}");
        }
    }

    public void Dispose()
    {
        _client?.Dispose();
        _client = null;
    }
}
