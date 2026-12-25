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
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Pack.Game.Isolation;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Views.DialogContent;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.DrawContent;

public partial class DrawImportOtherLauncherContent : UserControl
{
    private readonly Action<GameFolderInfo>? _onFolderBound;

    public DrawImportOtherLauncherContent() : this(null)
    {
    }

    public DrawImportOtherLauncherContent(Action<GameFolderInfo>? onFolderBound)
    {
        InitializeComponent();
        _onFolderBound = onFolderBound;
        InitializeLauncherList();
    }

    private static I18nManager i18n => I18nManager.Instance;

    /// <summary>
    ///     初始化并渲染可导入的启动器列表
    /// </summary>
    private void InitializeLauncherList()
    {
        LaunchersBox.Children.Clear();
        var anyVisible = false;

        // PathsList.OtherLauncher 定义了支持扫描的启动器列表
        foreach (var launcher in GlobalModel.OtherLauncher)
            // 如果配置文件存在，或者该启动器标记为强制显示（!IsExists）
            if (File.Exists(launcher.ConfigFile) || !launcher.IsExists)
            {
                anyVisible = true;

                var item = new SettingCard
                {
                    IsClickable = true,
                    // 假设框架属性名为 IsFontIcon，设为 false 以显示图片
                    IsFontIcon = false,
                    ImageIcon = LoadResourceBitmap(launcher.IconUrl),
                    Header = launcher.Name,
                    Description = string.Format(i18n["Import.Launcher.Description.Format"], launcher.Name)
                };

                // 绑定点击事件执行具体的导入逻辑
                item.Click += async (sender, args) =>
                {
                    if (launcher.OnImport == null) return;

                    item.IsEnabled = false;
                    try
                    {
                        var folder = await launcher.OnImport(launcher.ConfigFile);
                        if (folder == null || !GameFolderHelper.TryRegister(folder)) return;

                        GlobalModel.MainWindow.CloseDraw();
                        if (_onFolderBound != null)
                            _onFolderBound(folder);
                        else
                            await GameFolderHelper.ShowBoundAsync(folder);
                    }
                    finally
                    {
                        item.IsEnabled = true;
                    }
                };

                LaunchersBox.Children.Add(item);
            }

        foreach (var source in StoreMcbeMigration.DetectSources())
        {
            anyVisible = true;

            var title = source.IsPreview
                ? i18n["Import.Store.Title.Preview"]
                : i18n["Import.Store.Title.Release"];

            var item = new SettingCard
            {
                IsClickable = true,
                IsFontIcon = false,
                ImageIcon = LoadResourceBitmap("avares://BedrockBoot/Assets/Icon/Logo/Grass.png"),
                Header = title,
                Description = string.Format(i18n["Import.Store.Description.Format"], source.WorldCount, source.SourcePath)
            };

            item.Click += (_, _) => HandleStoreMcbeMigrationClick(source);
            LaunchersBox.Children.Add(item);
        }

        // 如果没有检测到任何启动器，显示“无内容”提示
        NoneBox.IsVisible = !anyVisible;
    }

    private static void ShowStoreNotice(string message, NoticeType type)
    {
        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = i18n["Import.Store.Notice.Title"],
            Message = message,
            NoticeType = type
        });
    }

    private static void HandleStoreMcbeMigrationClick(StoreMcbeSourceInfo source)
    {
        if (StoreMcbeMigration.IsMinecraftRunning())
        {
            ShowStoreNotice(i18n["Import.Store.Error.GameRunning"], NoticeType.Warning);
            return;
        }

        var chooseBody = new DialogChooseGameContent();
        var stepTransform = new Avalonia.Media.TranslateTransform(0, 0);
        var stepHost = new ContentControl
        {
            Content = chooseBody,
            RenderTransform = stepTransform,
            Opacity = 1
        };
        var stepClip = new Border
        {
            ClipToBounds = true,
            Child = stepHost
        };
        DialogImportStoreMcbeContent? optionsBody = null;
        BedrockBoot.Standard.Entity.Game.VersionConfig? selectedTarget = null;
        var isTransitioning = false;

        async System.Threading.Tasks.Task SwitchStepAsync(Avalonia.Controls.Control nextContent, int direction)
        {
            if (isTransitioning) return;
            isTransitioning = true;
            try
            {
                var topLevel = TopLevel.GetTopLevel(stepHost);
                if (topLevel == null)
                {
                    stepHost.Content = nextContent;
                    stepHost.Opacity = 1;
                    stepTransform.X = 0;
                    return;
                }

                const double outMs = 110;
                const double inMs = 170;
                var easing = new Avalonia.Animation.Easings.CubicEaseOut();

                System.Threading.Tasks.Task AnimatePhase(double durationMs, Action<double> apply)
                {
                    var tcs = new System.Threading.Tasks.TaskCompletionSource();
                    var sw = Stopwatch.StartNew();

                    void OnFrame(TimeSpan _)
                    {
                        var progress = Math.Clamp(sw.Elapsed.TotalMilliseconds / durationMs, 0, 1);
                        apply(progress);

                        if (progress >= 1 || TopLevel.GetTopLevel(stepHost) == null)
                        {
                            tcs.TrySetResult();
                            return;
                        }

                        topLevel.RequestAnimationFrame(OnFrame);
                    }

                    topLevel.RequestAnimationFrame(OnFrame);
                    return tcs.Task;
                }

                await AnimatePhase(outMs, t =>
                {
                    stepHost.Opacity = 1 - t;
                    stepTransform.X = -direction * 20 * t;
                });

                stepHost.Opacity = 0;
                stepHost.Content = nextContent;
                stepTransform.X = direction * 20;

                await AnimatePhase(inMs, t =>
                {
                    var eased = easing.Ease(t);
                    stepHost.Opacity = eased;
                    stepTransform.X = direction * 20 * (1 - eased);
                });

                stepHost.Opacity = 1;
                stepTransform.X = 0;
            }
            finally
            {
                isTransitioning = false;
            }
        }

        var cancelBtn = new Button
        {
            Content = i18n["MainWindow.Common.Cancel"],
            Height = 32,
            MinWidth = 80
        };
        var prevBtn = new Button
        {
            Content = i18n["Setup.Root.Action.Previous"],
            Height = 32,
            MinWidth = 80,
            IsVisible = false
        };
        var nextBtn = new Button
        {
            Content = i18n["Setup.Root.Action.Next"],
            Height = 32,
            MinWidth = 80
        };
        nextBtn.Classes.Add("AccentBorder");

        var rootPanel = new StackPanel { Spacing = 14 };
        rootPanel.Children.Add(stepClip);
        rootPanel.Children.Add(new StackPanel
        {
            Orientation = Avalonia.Layout.Orientation.Horizontal,
            HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
            Spacing = 8,
            Children = { cancelBtn, prevBtn, nextBtn }
        });

        cancelBtn.Click += async (_, _) => await DialogHost.Close();

        prevBtn.Click += async (_, _) =>
        {
            if (isTransitioning) return;
            prevBtn.IsVisible = false;
            nextBtn.Content = i18n["Setup.Root.Action.Next"];
            await SwitchStepAsync(chooseBody, -1);
        };

        nextBtn.Click += async (_, _) =>
        {
            if (isTransitioning) return;
            if (stepHost.Content == chooseBody)
            {
                var target = chooseBody.VersionConfig;
                if (target == null)
                {
                    ShowStoreNotice(i18n["Import.Store.Error.NoTarget"], NoticeType.Warning);
                    return;
                }

                if (StoreMcbeMigration.IsSameDirectory(source.SourcePath, IsolationCore.GetRealPath(target)))
                {
                    ShowStoreNotice(i18n["Import.Store.Error.SameDirectory"], NoticeType.Warning);
                    return;
                }

                selectedTarget = target;
                var targetUsers = StoreMcbeMigration.GetTargetUsers(target);
                optionsBody = new DialogImportStoreMcbeContent(source, targetUsers);
                prevBtn.IsVisible = true;
                nextBtn.Content = i18n["Instance.Control.Import.Action.Start"];
                await SwitchStepAsync(optionsBody, 1);
                return;
            }

            if (optionsBody == null || selectedTarget == null) return;

            if (!optionsBody.HasAnySelected)
            {
                ShowStoreNotice(i18n["Import.Store.Error.NoOption"], NoticeType.Warning);
                return;
            }

            var conf = optionsBody.BuildConfig(source.SourcePath, selectedTarget);
            await DialogHost.Close();
            GlobalModel.MainWindow?.CloseDraw();

            DialogHost.Show(new DialogInfo
            {
                Title = i18n["Instance.Control.Import.Progress.Title"],
                Content = new DialogMigrationGameConfigContent(conf, (result, ex) =>
                {
                    if (ex != null || result == null)
                    {
                        ShowStoreNotice(
                            string.Format(i18n["Import.Store.Failed.Format"], ex?.Message ?? "Unknown error"),
                            NoticeType.Error);
                        return;
                    }

                    ShowStoreNotice(
                        string.Format(i18n["Import.Store.Success.Format"], result.CopiedFiles, selectedTarget.Info.VersionName),
                        NoticeType.Success);
                })
            });
        };

        DialogHost.Show(new DialogInfo
        {
            Title = i18n["Import.Store.Options.Title"],
            Content = rootPanel
        });
    }

    /// <summary>
    ///     安全加载资源图片
    /// </summary>
    private Bitmap? LoadResourceBitmap(string url)
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri(url));
            return new Bitmap(stream);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"Failed to load icon {url}: {ex.Message}");
            return null;
        }
    }
}