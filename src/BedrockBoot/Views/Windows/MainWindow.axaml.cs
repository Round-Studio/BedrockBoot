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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BedrockBoot.Standard.Entity;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Account.Microsoft;
using BedrockBoot.Standard.Entity.Info;
using BedrockBoot.Standard.Entity.Manifest;
using BedrockBoot.Standard.Enum;
using BedrockBoot.Standard.Enum.Type;
using BedrockBoot.Standard.Helper;
using BedrockBoot.Entity;
using BedrockBoot.Localization;
using BedrockBoot.Models;
using BedrockBoot.Models.Account.Microsoft;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using BedrockBoot.Models.Media;
using BedrockBoot.Models.Native;
using BedrockBoot.Models.Pack.Plugin;
using BedrockBoot.Models.Pack.System.DropFile;
using BedrockBoot.Models.Pack.Theme;
using BedrockBoot.Service;
using BedrockBoot.Service.Protocol;
using BedrockBoot.Service.Protocol.Routes;
using BedrockBoot.Standard.Enum.Config;
using BedrockBoot.Standard.Interface.Page;
using BedrockBoot.Standard.Interface.Platform.Game;
using BedrockBoot.Style.Controls;
using BedrockBoot.Views.Control.Widgets;
using BedrockBoot.Views.DialogContent;
using BedrockBoot.Views.DrawContent;
using BedrockBoot.Views.Helper;
using BedrockBoot.Views.TaskItem;
using BedrockBoot.Views.Pages;
using BedrockBoot.Views.Pages.DownloadPage;
using BedrockBoot.Views.Pages.DownloadPage.ResultSubPage;
using BedrockBoot.Views.Pages.FullScreenPage;
using BedrockBoot.Views.Pages.SetupPage;
using BedrockBoot.Views.Windows.SubWindows;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Items;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Notice.Info;
using Round.SDK.Helper;
using Wallpaper.Avalonia.Controls;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using ILauncher = BedrockBoot.Standard.Interface.Platform.Game.ILauncher;

namespace BedrockBoot.Views.Windows;

public partial class MainWindow : Window
{
    #region 字段

    private static List<string> _installedFontNames;
    private readonly ScaledIcon _accountIcon;

    private bool _ctrlPressed = false;
    public int DrawMarginLR = 10;
    private DispatcherTimer _capsuleHideTimer;
    private DispatcherTimer _configRefreshDebounce;
    private DispatcherTimer _configSaveDebounce;

    // 胶囊当前显示的内容模式（音量 / 曲目 / 静音提示）
    private CapsuleContent _capsuleContent = CapsuleContent.Volume;
    private CancellationTokenSource? _capsuleSequenceCts;
    private int _trackCapsuleSeq;

    private static readonly Bitmap MediaCoverPlaceholder =
        new(Avalonia.Platform.AssetLoader.Open(new Uri("avares://BedrockBoot/Assets/Icon/Files/NoneIcon.png")));

    private enum CapsuleContent
    {
        Volume,
        Track,
        Muted
    }

    private WindowState _lastWindowState;
    private bool? _lastUseSystemWindow;
    private bool? _lastIsBlurStyle;
    private string? _lastTitle;

    private CancellationTokenSource? _accountPanelCloseCts;
    private bool _accountPanelAnimating;

    private bool _isMainWindow { get; set; }
    private bool _isMinBtn { get; set; } = true;
    private bool _isMaxBtn { get; set; } = true;

    private TaskCompletionSource<MsUserConfig>? _chooseAccountTcs;

#if WINDOWS
    private IntPtr _windowHandle;
    private double _lastReportedProgress = -1;
    private DateTime _lastUpdateTime = DateTime.MinValue;
    private readonly TimeSpan _minInterval = TimeSpan.FromMilliseconds(100);
    private const double MinProgressDelta = 1;
#endif

    #endregion

    #region 属性

    public static List<string> InstalledFontNames
    {
        get
        {
            if (_installedFontNames == null)
                _installedFontNames = FontManager.Current.SystemFonts
                    .Select(f => f.Name)
                    .ToList();
            return _installedFontNames;
        }
    }

    private I18nManager I18n => I18nManager.Instance;
    public bool IsWindowActive => IsActive;
    private DesktopThumbnailWindow? DesktopThumbnailWindow { get; set; }
    public NoticePanel Notice => NoticePanel;
    public bool IsTaskCardOpen { get; private set; }

    #endregion

    #region 构造函数

    public MainWindow()
    {
        InitializeComponent();
        _accountIcon = new ScaledIcon(AccountHeaderImage, image =>
            AccountHeaderImage.Background = image == null ? null : new ImageBrush(image));
        DialogHost.SetHost(DialogHost);
        ScalingChanged += (_, _) => PrepareAccountAvatars();
        UpdateZoom();
        GlobalModel.MainWindow = this;

        if (!Core.Global.GlobalModel.Config.Data.IsFirstRun)
        {
            MainFrame.NavigateTo(new MainPage());
            Loaded += (_, _) =>
            {
                if (MainFrame.GetCurrentPage() is MainPage)
                    Service.Download.DownloadPrerequisites.RequireGameDirectory();
            };
        }
        else
            Loaded += (_, _) => MainFrame.NavigateTo(new SetupRoot());
        InitializeWindowBounds();

        _taskItems = new TaskPanelItems(GlobalModel.TaskManager, TaskList, () => IsTaskCardOpen,
            UpdateTaskUI, ShowTaskCheck);
        LocalizationContext.Current.Changed += OnTaskLanguageChanged;
        ILauncher.LaunchedBehavior = () => Dispatcher.UIThread.Invoke(RunBehavior);
        ILauncher.OnGameLaunched += _ => System.Threading.Interlocked.Increment(ref _activeGameCount);
        ILauncher.OnGameExited += _ => HandleGameExited();
        Closed += (_, _) => DisposeTrayIcon();

        // SMTC 后台监视：启动时检测外部音乐播放并静音启动器音频，运行期间切歌时弹胶囊通知
        MediaMonitor.Instance.ExternalPlaybackStarted += ShowStartupMediaCapsule;
        MediaMonitor.Instance.TrackChanged += ShowTrackCapsule;
        MediaMonitor.Instance.TrackCoverChanged += UpdateTrackCover;
        MediaMonitor.Instance.Start();

        SetupDynamicHotkey();
        _ = InitializeAsync();
        _ = UpdateAccount();

        DragDrop.SetAllowDrop(this, true);
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DropEvent, OnDrop);

        InitializeTaskbarProgress();

        MediaManager.Instance.Volume = (float)Math.Clamp(Core.Global.GlobalModel.Config.Data.MediaVolume, 0.0, 1.0);
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnKeyUp, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnGlobalPointerPressed, RoutingStrategies.Tunnel);
        Deactivated += OnWindowDeactivated;
        AddHandler(PointerWheelChangedEvent, OnPointerWheelChanged, RoutingStrategies.Tunnel);
        Frame.NavigateTo("");

        _capsuleHideTimer = new DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(1.8)
        };
        _capsuleHideTimer.Tick += CapsuleHideTimer_Tick;

        PropertyChanged += OnSelfPropertyChanged;
        Core.Global.GlobalModel.Config.AfterSave += OnConfigAfterSave;

        Closed += (_, _) =>
        {
            LocalizationContext.Current.Changed -= OnTaskLanguageChanged;
            _taskItems.Dispose();
            _taskCheckTimer?.Dispose();
            Core.Global.GlobalModel.Config.AfterSave -= OnConfigAfterSave;
            PropertyChanged -= OnSelfPropertyChanged;
        };

        RefreshWindowChrome();
        BottomBorder.Margin = new Thickness(DrawMarginLR, 0, DrawMarginLR, 0);
#if OSX
        // 构造期还没有原生窗口句柄；窗口打开后做标题栏对齐并同步页头让位
        Opened += (_, _) => Dispatcher.UIThread.Post(
            () => ApplyMacOSTrafficLights(Core.Global.GlobalModel.Config.Data.IsUseSystemWindow),
            DispatcherPriority.Loaded);

        // AppKit 在窗口布局时会重置标题栏容器高度，布局变化后幂等重应用
        LayoutUpdated += (_, _) =>
        {
            if (_lastUseSystemWindow != false || !IsVisible ||
                WindowState is WindowState.FullScreen or WindowState.Minimized) return;
            var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (handle != IntPtr.Zero)
                BedrockBoot.MacOS.Models.Helper.MacOSTrafficLights.Apply(handle, MacTrafficLightCenterY, MacTrafficLightOriginX);
        };
#endif

        Loaded += (_, _) =>
        {
            Title = GlobalModel.CustomManifest.Title.Replace("{{version}}", GlobalModel.BodyVersion);
            HelpBtn.IsVisible = GlobalModel.CustomManifest.IsShowHelpBtn;
            if (GlobalModel.CustomManifest.IsShowHelpBtn)
            {
                var flyout = new MenuFlyout();
                HelpBtn.Flyout = flyout;
                GlobalModel.CustomManifest.HelpLinks.ForEach(link =>
                {
                    var item = new MenuItem
                    {
                        Header = link.Name,
                        Icon = new FontIcon
                        {
                            Glyph = link.Icon,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    item.Click += (_, _) =>
                    {
                        var psi = new ProcessStartInfo
                        {
                            FileName = link.Link,
                            UseShellExecute = true
                        };
                        Process.Start(psi);
                    };
                    flyout.Items.Add(item);
                });
            }
        };

        PluginLoader.OnPluginLoadException = i =>
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                ErrorBtn.IsVisible = true;
                ErrorBtnText.Text = string.Format(I18n["MainWindow.Status.InternalErrorCount"], i);
            });
        };
    }

    #endregion

    #region 公共方法

    public FontFamily GetFontFamily(string mainFont, string fallbackFont)
    {
        FontFamily combinedFont = new("DINPro, Noto Sans SC");

        if (mainFont == "DINPro")
            mainFont = "resm:OnePointUI.Avalonia.Assets.Fonts.DinPro.ttf?assembly=OnePointUI.Avalonia#DINPro";

        if (fallbackFont == "DINPro")
            fallbackFont = "resm:OnePointUI.Avalonia.Assets.Fonts.DinPro.ttf?assembly=OnePointUI.Avalonia#DINPro";

        if (!string.IsNullOrEmpty(mainFont) && !string.IsNullOrEmpty(fallbackFont))
            combinedFont = new FontFamily($"{mainFont}, {fallbackFont}");
        else if (!string.IsNullOrEmpty(mainFont))
            combinedFont = new FontFamily(mainFont);
        else if (!string.IsNullOrEmpty(fallbackFont)) combinedFont = new FontFamily(fallbackFont);

        GlobalModel.MainWindow.FontFamily = combinedFont;

        return combinedFont;
    }

    public void UpdateLiveOpacity()
    {
        LiveOpacity.Opacity =
            (100 - Core.Global.GlobalModel.Config.Data.StyleConfig.LiveOpacity) * 0.01;
    }

    public void ReSetBackground()
    {
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        BackgroundView.ReleaseBackground();
        BackgroundView.IsVisible = false;
        AccentBackgroundBox.IsVisible = false;
        AnimationBackground.IsVisible = false;
        LiveOpacity.IsVisible = false;

        if (DesktopThumbnailWindow != null)
        {
            DesktopThumbnailWindow.Close();
            DesktopThumbnailWindow = null;
        }
    }

    public void UpdateTheme()
    {
        BlurBorder.SetGlobal(Core.Global.GlobalModel.Config.Data.StyleConfig.IsUseBlurBackdrop,
            Core.Global.GlobalModel.Config.Data.StyleConfig.BlurBackdropRadius);
        GetFontFamily(Core.Global.GlobalModel.Config.Data.StyleConfig.MainFont,
            Core.Global.GlobalModel.Config.Data.StyleConfig.FallbackFont);
        MediaManager.Instance.Enabled = Core.Global.GlobalModel.Config.Data.IsPlayBackgroundMusic;
        var musicName = Core.Global.GlobalModel.Config.Data.StyleConfig.BackgroundMusic;
        var style = Core.Global.GlobalModel.Config.Data.StyleConfig;
        if (style.IsUseThemePack)
        {
            var packHash = style.SelectThemePackHash;
            Task.Run(() =>
            {
                var packConfig = ThemePackManager.GetPackManifestWithHash(packHash);

                if (packConfig == null)
                    return;

                if (Core.Global.GlobalModel.Config.Data.StyleConfig.MediaSource == MediaSourceEnum.PriorityThemePack)
                    if (!string.IsNullOrEmpty(packConfig.BackgroundMusicFileName) &&
                        File.Exists(packConfig.BackgroundMusicFileName))
                        musicName = packConfig.BackgroundMusicFileName;

                if (Core.Global.GlobalModel.Config.Data.StyleConfig.MediaSource == MediaSourceEnum.OnlyThemePack)
                    musicName = packConfig.BackgroundMusicFileName;

                MediaManager.Instance.Play(musicName);

                Dispatcher.UIThread.Invoke(() =>
                {
                    if (!style.IsUseThemePack || style.SelectThemePackHash != packHash)
                        return;

                    // 主题包只提供图片背景与主题色；用户选了非图片背景模式时，
                    // 交给 UpdateBack 按当前 StyleType 处理，否则会永远被图片覆盖
                    App.LoadColor(packConfig.ThemeColor, packConfig.ThemeType);

                    if (style.StyleType is not (StyleType.Image or StyleType.Default))
                    {
                        ReSetBackground();
                        UpdateBack();
                        return;
                    }

                    ReSetBackground();
                    BackgroundView.ApplyImageBackground(new StyleConfig
                    {
                        Background3D = packConfig.BackgroundUse3D,
                        BackgroundImage = packConfig.BackgroundImageFileName,
                        BackgroundImageOpacity = packConfig.BackgroundImageOpacity,
                        BackgroundImageBlur = packConfig.BackgroundImageBlur,
                        BackgroundAnimation = packConfig.BackgroundAnimation,
                        StyleType = StyleType.Image
                    });
                    BackgroundView.IsVisible = true;
                });
            });
        }
        else
        {
            App.AccentTheme.SetThemePack(null);
            ReSetBackground();
            UpdateBack();

            var music = musicName;
            Task.Run(() => MediaManager.Instance.Play(music));
        }
    }

    private readonly TaskPanelItems _taskItems;
    private IDisposable? _taskCheckTimer;

    private void ShowTaskCheck()
    {
        _taskCheckTimer?.Dispose();
        TaskIcon.IsVisible = false;
        TaskCheck.IsVisible = true;
        UiMotion.Check(TaskCheck);
        _taskCheckTimer = DispatcherTimer.RunOnce(() =>
        {
            TaskCheck.IsVisible = false;
            TaskIcon.IsVisible = true;
            _taskCheckTimer = null;
        }, TimeSpan.FromSeconds(1));
    }

    private void OnTaskLanguageChanged(object? sender, LocalizationChangedEventArgs e) =>
        Dispatcher.UIThread.Post(UpdateTaskUI);

    private void UpdateTaskUI()
    {
        var empty = TaskList.Children.Count == 0;
        TaskViewer.IsVisible = !empty;
        var showEmpty = empty && !NoneBox.IsVisible && IsTaskCardOpen;
        NoneBox.IsVisible = empty;
        if (showEmpty) UiMotion.Enter(NoneBox);
        var count = GlobalModel.TaskManager.Tasks.Count;
        TaskInfoText.IsVisible = count > 0;
        if (count > 0) TaskInfoText.Text = string.Format(I18n["MainWindow.Task.CountInfo"], count);
    }

    public void SetReboot()
    {
        RebootBtn.IsVisible = true;
    }

    public void ShowVolumeCard()
    {
        Dispatcher.UIThread.Post(() =>
        {
            CancelCapsuleSequence();
            ShowCapsuleContent(CapsuleContent.Volume);
            SlideInCapsule();

            _capsuleHideTimer.Start();
        });
    }

    /// <summary>
    /// 启动检测：外部音乐正在播放。胶囊先显示"谁在播放"，
    /// 再在同一胶囊内动画过渡到"启动器已静音"提示。
    /// </summary>
    private async void ShowStartupMediaCapsule(MediaSong? song)
    {
        UpdateTrackCapsule(song, true);

        CancelCapsuleSequence();
        _capsuleSequenceCts = new CancellationTokenSource();
        var ct = _capsuleSequenceCts.Token;

        ShowCapsuleContent(CapsuleContent.Track);
        SlideInCapsule();

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2.6), ct);
            ShowCapsuleContent(CapsuleContent.Muted);
            await Task.Delay(TimeSpan.FromSeconds(2.6), ct);
            SlideOutCapsule();
        }
        catch (TaskCanceledException)
        {
            // 被新的胶囊通知或用户调音量打断，交给后续流程接管
        }
    }

    /// <summary>
    /// 切歌通知：胶囊弹出当前曲目的封面、歌名与来源，随后自动收回
    /// </summary>
    private async void ShowTrackCapsule(MediaSong? song)
    {
        if (song == null) return;

        UpdateTrackCapsule(song, false);

        CancelCapsuleSequence();
        _capsuleSequenceCts = new CancellationTokenSource();
        var ct = _capsuleSequenceCts.Token;

        ShowCapsuleContent(CapsuleContent.Track);
        SlideInCapsule();

        try
        {
            await Task.Delay(TimeSpan.FromSeconds(2.8), ct);
            SlideOutCapsule();
        }
        catch (TaskCanceledException)
        {
            // 同上
        }
    }

    private void ShowCapsuleContent(CapsuleContent content)
    {
        _capsuleContent = content;
        MediaVolumePanel.Opacity = content == CapsuleContent.Volume ? 1 : 0;
        MediaTrackPanel.Opacity = content == CapsuleContent.Track ? 1 : 0;
        MediaMutePanel.Opacity = content == CapsuleContent.Muted ? 1 : 0;

        switch (content)
        {
            case CapsuleContent.Track:
                MediaVolumeCard.Width = 240;
                break;
            case CapsuleContent.Muted:
                MediaMuteText.Text = I18n["MainWindow.Media.LauncherMuted"];
                MediaVolumeCard.Width = 150;
                break;
            case CapsuleContent.Volume:
                MediaVolumeCard.Width = MediaVolume.Value == 0 ? 150 : 170;
                break;
        }
    }

    private void SlideInCapsule()
    {
        _capsuleHideTimer.Stop();
        MediaVolumeCard.Margin = new Thickness(0, 19, 0, 0);
    }

    private void SlideOutCapsule()
    {
        MediaVolumeCard.Margin = new Thickness(0, -76, 0, 0);
    }

    private void CancelCapsuleSequence()
    {
        _capsuleSequenceCts?.Cancel();
        _capsuleSequenceCts = null;
    }

    private async void UpdateTrackCapsule(MediaSong? song, bool nowPlaying)
    {
        if (song == null) return;

        MediaTrackTitle.Text = song.Title;

        var app = string.IsNullOrWhiteSpace(song.AppName)
            ? I18n["MainWindow.Media.UnknownApp"]
            : song.AppName!;
        MediaTrackSubtitle.Text = nowPlaying
            ? string.Format(I18n["MainWindow.Media.NowPlaying"], app)
            : string.IsNullOrWhiteSpace(song.Artist)
                ? app
                : $@"{song.Artist} · {app}";

        // 封面在后台线程解码，避免 UI 卡顿；序号防旧任务回写覆盖新曲目的封面
        var seq = ++_trackCapsuleSeq;
        var cover = await DecodeTrackCoverAsync(song.CoverBytes);

        if (seq != _trackCapsuleSeq) return;
        MediaTrackCover.Source = cover ?? MediaCoverPlaceholder;
    }

    /// <summary>
    /// 同曲封面更新（SMTC 的元数据与封面分两次推送）：只换胶囊封面，不重播弹窗时序
    /// </summary>
    private async void UpdateTrackCover(MediaSong? song)
    {
        if (song == null) return;

        var seq = ++_trackCapsuleSeq;
        var cover = await DecodeTrackCoverAsync(song.CoverBytes);

        if (seq != _trackCapsuleSeq) return;
        MediaTrackCover.Source = cover ?? MediaCoverPlaceholder;
    }

    private static Task<Bitmap?> DecodeTrackCoverAsync(byte[]? bytes)
    {
        return Task.Run(() =>
        {
            try
            {
                if (bytes is not { Length: > 0 }) return null;
                using var ms = new MemoryStream(bytes);
                return Bitmap.DecodeToWidth(ms, 48);
            }
            catch
            {
                return null;
            }
        });
    }

#if OSX
    // macOS 红绿灯保持原生位置（可点击），页头行左移让位；
    // 红绿灯纵向对齐到页头行中心（上边距 12 + 行高 48 的一半）
    // 让位宽度 = 红绿灯起点 30 + 两倍间距 40 + 按钮宽 14 + 16pt 间隙，随红绿灯右移同步更新
    private const double MacTrafficLightLeftInset = 100;
    private const double MacTrafficLightCenterY = 36;
    // close 按钮原点 x（系统默认约 20，整体右移一点）
    private const double MacTrafficLightOriginX = 30;

    /// <summary>把系统红绿灯挪进自绘页头行；切回系统标题栏时还原。</summary>
    private void ApplyMacOSTrafficLights(bool useSystemWindow)
    {
        var handle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        if (handle == IntPtr.Zero) return;

        if (useSystemWindow)
        {
            BedrockBoot.MacOS.Models.Helper.MacOSTrafficLights.Restore(handle);
        }
        else
        {
            // 标题栏透明并撑高，原生红绿灯垂直居中到页头行中心；按钮留在原生容器，保持可点击
            BedrockBoot.MacOS.Models.Helper.MacOSTrafficLights.Apply(handle, MacTrafficLightCenterY, MacTrafficLightOriginX);
        }

        // 页头导航行同步右移/复位，与红绿灯同行
        Views.Pages.MainPage.Instance?.UpdateMacOSHeaderInset();
    }
#endif

    public void UpdateWindowBorder()
    {
#if OSX
        var useSysWin = Core.Global.GlobalModel.Config.Data.IsUseSystemWindow;
        MaxBtn.IsVisible = false;
        MinBtn.IsVisible = false;
        CloseBtn.IsVisible = false;
        WindowDecorations = WindowDecorations.Full;
        ExtendClientAreaToDecorationsHint = !useSysWin;
        ExtendClientAreaTitleBarHeightHint = useSysWin ? -1 : 0;
        // 内容直接顶到窗口上缘，标题栏撑高与对齐由原生 accessory 完成
        var topOffset = 0;
        ContentView.Margin = new Thickness(0, topOffset, 0, 0);
        RightControlBar.Margin = new Thickness(0, topOffset, 0, 0);
        DragBar.Height = 76 + topOffset;
        TaskCard.Margin = new Thickness(10, 10 + topOffset, 10, 10);
        ApplyMacOSTrafficLights(useSysWin);
#else
        MaxBtn.IsVisible = !Core.Global.GlobalModel.Config.Data.IsUseSystemWindow;
        MinBtn.IsVisible = !Core.Global.GlobalModel.Config.Data.IsUseSystemWindow;
        CloseBtn.IsVisible = !Core.Global.GlobalModel.Config.Data.IsUseSystemWindow;
#if WINDOWS
        WindowDecorations = WindowDecorations.Full;
#else
        WindowDecorations = Core.Global.GlobalModel.Config.Data.IsUseSystemWindow
            ? WindowDecorations.Full
            : WindowDecorations.BorderOnly;
#endif
        ExtendClientAreaToDecorationsHint = !Core.Global.GlobalModel.Config.Data.IsUseSystemWindow;
        ExtendClientAreaTitleBarHeightHint = -1;
#endif
    }

    public void CloseDraw()
    {
        SetBorderState(false);
    }

    internal void OpenSharedResource(SearchResultItemInfo resource)
    {
        if (MainFrame.GetCurrentPage() is not MainPage mainPage) return;

        mainPage.SelectTagPage("main:download");
        if (mainPage.MainFrame.GetCurrentPage() is DownloadRoot downloads)
        {
            if (BorderGrid.IsVisible) CloseDraw();
            downloads.NavigateTo(new ResultRoot(resource));
        }
    }

    internal void OpenInstanceLoaders(VersionConfig instance, Action<DrawInstanceContent> onOpened)
    {
        var page = new DrawInstanceContent(instance);
        page.SelectLoaders();
        void OnLoaded(object? sender, RoutedEventArgs args)
        {
            page.Loaded -= OnLoaded;
            onOpened(page);
        }

        page.Loaded += OnLoaded;
        var title = $"{instance.Info.VersionName} - {instance.Info.Version}";
        if (BorderGrid.IsVisible)
            SwitchDraw(page, title, "\uE7FC");
        else
            OpenDraw(page, title, "\uE7FC");
    }

    public async void OpenDraw(object? page, string title, string iconGlyph = null)
    {
        BorderTitle.Text = title;
        BorderIcon.IsVisible = false;
        if (!string.IsNullOrEmpty(iconGlyph))
        {
            BorderIcon.IsVisible = true;
            BorderIcon.Glyph = iconGlyph;
        }

        await SetBorderState(true);

        Frame.NavigateTo(page);
    }

    /// <summary>
    ///     抽屉已经打开时直接换掉里面的内容，不重播滑入动画。
    /// </summary>
    /// <remarks>
    ///     用于"同一个抽屉里的下一步"（例如添加组件 → 选版本）。
    ///     先 CloseDraw 再 OpenDraw 是不行的：CloseDraw 延迟 800ms 还会把 Frame 清空，
    ///     正好会把新内容一起清掉。
    /// </remarks>
    public void SwitchDraw(object? page, string title, string iconGlyph = null)
    {
        BorderTitle.Text = title;
        BorderIcon.IsVisible = false;
        if (!string.IsNullOrEmpty(iconGlyph))
        {
            BorderIcon.IsVisible = true;
            BorderIcon.Glyph = iconGlyph;
        }

        BorderGrid.IsVisible = true;
        BorderBackground.Opacity = 0.3;
        Frame.NavigateTo(page);
    }

    public void SetBlurState(bool state)
    {
        if (Core.Global.GlobalModel.Config.Data.StyleConfig.IsUseBlurBackdrop)
        {
            // 已开启全局背景模糊时,任务视图不自行模糊,改用半透明黑色覆盖层压暗内容
            ContentView.Effect = null;
            BackgroundGroupBox.Effect = null;
            BackgroundGroupBox.Margin = new Thickness(0);
            TaskDimView.Opacity = state ? 1 : 0;
        }
        else
        {
            ContentView.Effect = state ? new BlurEffect { Radius = 50 } : null;
            BackgroundGroupBox.Effect = state ? new BlurEffect { Radius = 50 } : null;
            BackgroundGroupBox.Margin = new Thickness(state ? -50 : 0);
            TaskDimView.Opacity = 0;
        }
    }

    private void SetTaskCardOpen(bool open)
    {
        if (open == IsTaskCardOpen) return;
        IsTaskCardOpen = open;
        SetBlurState(open);
        BlackView.IsVisible = open;
        UiMotion.SlideDrawer(TaskCard, open, UiMotion.Enabled);
        if (open) _taskItems.OnOpened();
    }

    public async void OpenTaskCard()
    {
        SetTaskCardOpen(true);
        if (!DropBox.IsVisible) return;

        DropBox.Opacity = 0;
        await Task.Delay(360);
        DropBox.IsVisible = false;
    }

    private void TaskCardBackBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        CloseTaskCard();
    }

    public void CloseTaskCard() => SetTaskCardOpen(false);

    public async Task<MsUserConfig?> ChooseAccount()
    {
        _chooseAccountTcs = new TaskCompletionSource<MsUserConfig>();

        Dispatcher.UIThread.Invoke(() =>
        {
            PART_AccountList.Children.Clear();
            if (MsAccountManager.Accounts.Accounts.Count <= 0)
            {
                Notice.AddNotice(new NoticeInfo
                {
                    Title = I18n["MainWindow.Account.NoAccount.Title"],
                    Message = I18n["MainWindow.Account.NoAccount.Message"]
                });
                _chooseAccountTcs?.TrySetResult(null);
                return;
            }

            MsAccountManager.Accounts.Accounts.ForEach(user =>
            {
                var btn = new AccountButton
                {
                    HeaderImageUrl = user.UserIconUrl,
                    AccountName = user.UserName
                };
                btn.Click += (_, _) =>
                {
                    _chooseAccountTcs?.TrySetResult(user);
                    AccountChoose_Show(false);
                };
                PART_AccountList.Children.Add(btn);
            });
            AccountChoose_Show(true);
        });

        return await _chooseAccountTcs.Task;
    }

    public void UpdateZoom(bool isSetting = false)
    {
        var zoom = UIZoomExtensions.ToScale(Core.Global.GlobalModel.Config.Data.UIZoom);
        MainLayoutTransformControl.LayoutTransform = new ScaleTransform(zoom, zoom);
        PrepareAccountAvatars();
    }

    private void PrepareAccountAvatars()
    {
        if (AccountBtn.IsVisible)
            AccountPanelControl.PrepareAvatars(RenderScaling * ScaledIcon.LayoutScale(MainLayoutTransformControl));
    }

    public async Task UpdateAccount(bool b = false)
    {
        AccountBtn.IsVisible = Core.Global.GlobalModel.Config.Data.IsUseMultipleUsers;
        if (Core.Global.GlobalModel.Config.Data.IsUseMultipleUsers)
        {
            var users = MsAccountManager.Accounts?.Accounts ?? [];
            var selIndex = users.FindLastIndex(user => user.BUID == MsAccountManager.Accounts?.SelectUserBUID);
            if (!b) AccountPanelControl.UpdateAccount();
            var selected = selIndex >= 0 ? users[selIndex] : null;
            var showAccount = !Core.Global.GlobalModel.Config.Data.HideAccountDetailsInSwitcher;
            AccountHeaderImage.IsVisible = showAccount;
            AccountName.IsVisible = showAccount;
            ChooseProfileLabel.IsVisible = !showAccount;
            AccountName.Text = showAccount ? selected?.UserName : null;
            var header = _accountIcon.SetAsync(showAccount ? selected?.UserIconUrl : null);
            PrepareAccountAvatars();
            await header;
        }
    }

    #endregion

    #region 私有方法 - 初始化

    private void InitializeWindowBounds()
    {
        if (Core.Global.GlobalModel.Config.Data.WindowInfo.X >= 1 &&
            Core.Global.GlobalModel.Config.Data.WindowInfo.Y >= 1)
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(Core.Global.GlobalModel.Config.Data.WindowInfo.X,
                Core.Global.GlobalModel.Config.Data.WindowInfo.Y);
            Width = Core.Global.GlobalModel.Config.Data.WindowInfo.Width;
            Height = Core.Global.GlobalModel.Config.Data.WindowInfo.Height;
        }
    }

    private async Task InitializeAsync()
    {
        Task.Run(() =>
        {
            if (!Directory.Exists(PathsList.TempPath))
                Directory.CreateDirectory(PathsList.TempPath);
        });

        Dispatcher.UIThread.Invoke(() => { UpdateTheme(); });

        CoreInitialize.Init();

        Dispatcher.UIThread.Invoke(() => { LoadBox.IsVisible = false; });
    }

    private void SetupDynamicHotkey()
    {
        AddHandler(KeyDownEvent, OnPreviewKeyDown, RoutingStrategies.Tunnel);
    }

    private void UpdateBack()
    {
        var style = Core.Global.GlobalModel.Config.Data.StyleConfig;

#if WINDOWS
        var handle = TryGetPlatformHandle();
        var hwnd = handle.Handle;
#endif

        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };

        switch (style.StyleType)
        {
#if WINDOWS
            case StyleType.Mica:
                var micaType = style.MicaType == MicaType.MicaAlt
                    ? NativeDwmApi.DwmSystemBackdropType.MicaAlt
                    : NativeDwmApi.DwmSystemBackdropType.MicaBase;
                NativeDwmApi.SetBackdrop(hwnd, micaType);
                break;
            case StyleType.Blur:
                NativeDwmApi.SetBackdrop(hwnd, NativeDwmApi.DwmSystemBackdropType.Acrylic);
                break;
#endif
            case StyleType.Image:
                BackgroundView.ApplyImageBackground(style);
                BackgroundView.IsVisible = true;
                break;
            case StyleType.AccentColor:
                AccentBackgroundBox.IsVisible = true;
                break;
            case StyleType.Voronoi:
                AnimationBackground.IsVisible = true;
                AnimationBackground.BackgroundType = BackgroundType.Voronoi;
                break;
            case StyleType.Bubble:
                AnimationBackground.IsVisible = true;
                AnimationBackground.BackgroundType = BackgroundType.Bubble;
                break;
            case StyleType.LiveModel:
#if WINDOWS
                NativeDwmApi.SetBackdrop(hwnd, NativeDwmApi.DwmSystemBackdropType.None);
                if (DesktopThumbnailWindow == null) DesktopThumbnailWindow = new DesktopThumbnailWindow();
                if (style.LiveBlur) NativeDwmApi.SetBackdrop(hwnd, NativeDwmApi.DwmSystemBackdropType.Acrylic);

                DesktopThumbnailWindow?.ShowBelow(this);
                LiveOpacity.IsVisible = true;
                UpdateLiveOpacity();
#endif
                break;
            case StyleType.Default:
                BackgroundView.ApplyImageBackground(style);
                BackgroundView.IsVisible = true;
                break;
        }
    }

#if WINDOWS
    private void InitializeTaskbarProgress()
    {
        Opened += (sender, args) =>
        {
            _windowHandle = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

            GlobalModel.TaskManager.AddOverallProgressCallback(UpdateTaskbarProgress);
        };
        Closed += (_, _) => GlobalModel.TaskManager.RemoveOverallProgressCallback(UpdateTaskbarProgress);
    }

    private bool _lastHasRunningTasks;

    private void UpdateTaskbarProgress(double progress)
    {
        var running = GlobalModel.TaskManager.HasRunningTasks;
        if (running == _lastHasRunningTasks && DateTime.Now - _lastUpdateTime < _minInterval &&
            Math.Abs(progress - _lastReportedProgress) < MinProgressDelta) return;

        _lastHasRunningTasks = running;
        _lastReportedProgress = progress;
        _lastUpdateTime = DateTime.Now;
        Dispatcher.UIThread.Post(() => BedrockBoot.Windows.Models.TaskbarProgress.SetProgress(
            _windowHandle, (int)progress, running));
    }
#else
    private void InitializeTaskbarProgress()
    {
    }
#endif

    #endregion

    #region 私有方法 - 窗口事件

    private void OnSelfPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty || e.Property == TitleProperty)
            RefreshWindowChrome();
    }

    private void OnConfigAfterSave(object? sender, EventArgs e)
    {
        if (_configRefreshDebounce == null)
        {
            _configRefreshDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _configRefreshDebounce.Tick += (_, _) =>
            {
                _configRefreshDebounce!.Stop();
                RefreshWindowChrome();
            };
        }

        _configRefreshDebounce.Stop();
        _configRefreshDebounce.Start();
    }

    private void ScheduleConfigSave()
    {
        if (_configSaveDebounce == null)
        {
            _configSaveDebounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _configSaveDebounce.Tick += (_, _) =>
            {
                _configSaveDebounce!.Stop();
                Core.Global.GlobalModel.Config.Save();
            };
        }

        _configSaveDebounce.Stop();
        _configSaveDebounce.Start();
    }

    private void RefreshWindowChrome()
    {
        var useSystemWindow = Core.Global.GlobalModel.Config.Data.IsUseSystemWindow;
        var isBlurStyle = Core.Global.GlobalModel.Config.Data.StyleConfig.StyleType == StyleType.Blur;
        var currentState = WindowState;

        if (useSystemWindow != _lastUseSystemWindow)
        {
            _lastUseSystemWindow = useSystemWindow;
#if OSX
            MaxBtn.IsVisible = false;
            MinBtn.IsVisible = false;
            CloseBtn.IsVisible = false;
            ExtendClientAreaToDecorationsHint = !useSystemWindow;
            ExtendClientAreaTitleBarHeightHint = useSystemWindow ? -1 : 0;
            // 同上：内容顶到窗口上缘
            var topOffset = 0;
            ContentView.Margin = new Thickness(0, topOffset, 0, 0);
            RightControlBar.Margin = new Thickness(0, topOffset, 0, 0);
            DragBar.Height = 76 + topOffset;
            TaskCard.Margin = new Thickness(10, 10 + topOffset, 10, 10);
            ApplyMacOSTrafficLights(useSystemWindow);
#else
            MaxBtn.IsVisible = !useSystemWindow;
            MinBtn.IsVisible = !useSystemWindow;
            CloseBtn.IsVisible = !useSystemWindow;
            ExtendClientAreaToDecorationsHint = !useSystemWindow;
            ExtendClientAreaTitleBarHeightHint = -1;
#endif
        }

        if (currentState != _lastWindowState)
        {
            _lastWindowState = currentState;
            var newGlyph = currentState == WindowState.Maximized ? "\uE923" : "\uE922";
            if (MaxBtnIcon.Glyph != newGlyph) MaxBtnIcon.Glyph = newGlyph;
        }

        _lastIsBlurStyle = isBlurStyle;
    }

    private void CapsuleHideTimer_Tick(object? sender, EventArgs e)
    {
        SlideOutCapsule();
        _capsuleHideTimer.Stop();
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl) _ctrlPressed = true;
    }

    private void OnKeyUp(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.LeftCtrl || e.Key == Key.RightCtrl) _ctrlPressed = false;
    }

    private void OnWindowDeactivated(object sender, EventArgs e)
    {
        _ctrlPressed = false;

        // 切到别的窗口时顺手收起，避免面板一直悬在界面上
        CloseAccountPanel();
    }

    private void OnPointerWheelChanged(object sender, PointerWheelEventArgs e)
    {
        if (_ctrlPressed)
        {
            ShowVolumeCard();

            var delta = e.Delta.Y;
            var step = 0.05;

            var newVolume = MediaManager.Instance.Volume + (delta > 0 ? step : -step);
            if (newVolume * 100 < 0)
                newVolume = 0;
            else if (newVolume * 100 > 100) newVolume = 1;

            MediaVolume.Value = newVolume * 100;

            if (MediaVolume.Value != 0)
                MediaVolumeCard.Width = 170;
            else
                MediaVolumeCard.Width = 150;

            DisableVolumeText.IsVisible = false;

            switch (MediaVolume.Value)
            {
                case <= 0:
                    MediaVolumeIcon.Glyph = "\uE74F";
                    DisableVolumeText.IsVisible = true;
                    break;
                case < 33:
                    MediaVolumeIcon.Glyph = "\uE993";
                    break;
                case < 66:
                    MediaVolumeIcon.Glyph = "\uE994";
                    break;
                case < 100:
                    MediaVolumeIcon.Glyph = "\uE995";
                    break;
            }

            Console.WriteLine($@"当前音量：{(int)(newVolume * 100)}%");

            Core.Global.GlobalModel.Config.Data.MediaVolume = newVolume;
            ScheduleConfigSave();

            MediaManager.Instance.Volume = (float)Math.Clamp(Core.Global.GlobalModel.Config.Data.MediaVolume, 0.0, 1.0);

            e.Handled = true;
        }
    }

    private async void OnPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.K && e.KeyModifiers == KeyModifiers.Control)
        {
            ToggleSearchOverlay();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.V && e.KeyModifiers == KeyModifiers.Control)
            if (e.Source is not (TextBox or TextBlock))
            {
                CopyService.HandleCopyAction();
                e.Handled = true;
            }
    }

    private void SearchBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        ToggleSearchOverlay();
    }

    /// <summary>打开/关闭全局搜索浮层（Ctrl+K 或右上角搜索按钮）</summary>
    public void ToggleSearchOverlay()
    {
        if (SearchOverlay.IsVisible)
            SearchOverlay.Close();
        else
            SearchOverlay.Open();
    }

    /// <summary>打开全局搜索浮层，可携带预填关键词</summary>
    public void OpenSearchOverlay(string? prefill = null)
    {
        SearchOverlay.Open(prefill);
    }

    private bool _isClosingConfirmed;

    private void Window_OnClosing(object? sender, WindowClosingEventArgs e)
    {
        // 用户在任务确认框里选了任一退出方式后重入的 Close()，直接走收尾不再询问；
        // 「终止所有任务并退出」的任务取消已在守卫里完成，这里只负责退出
        if (!_isClosingConfirmed)
        {
            var allowed = WindowClosingGuard.TryConfirmClose(this, () =>
            {
                _isClosingConfirmed = true;
                Close();
            }, () =>
            {
                _isClosingConfirmed = true;
                Close();
            });

            if (!allowed)
            {
                e.Cancel = true;
                return;
            }
        }

        Core.Global.GlobalModel.Config.Data.WindowInfo = new WindowInfo
        {
            Width = Bounds.Width,
            Height = Bounds.Height,
            X = Position.X,
            Y = Position.Y
        };
        Core.Global.GlobalModel.Config.Save();
        Environment.Exit(0);
    }

    #endregion

    #region 私有方法 - 按钮事件

    private void RebootBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        DialogHost.Show(new DialogInfo
        {
            Title = I18n["MainWindow.Reboot.Title"],
            Content = I18n["MainWindow.Reboot.Content"],
            CloseButtonText = I18n["MainWindow.Reboot.Now"],
            PrimaryButtonText = I18n["MainWindow.Reboot.Later"],
            CloseAction = () =>
            {
                var exePath = Process.GetCurrentProcess().MainModule?.FileName
                              ?? throw new InvalidOperationException("无法获取可执行文件路径");

                var workingDir = Path.GetDirectoryName(exePath) ?? Environment.CurrentDirectory;
                var args = string.Join(" ", Environment.GetCommandLineArgs().Skip(1)
                    .Select(a => a.Contains(' ') ? $"\"{a}\"" : a));

                var startInfo = new ProcessStartInfo
                {
                    FileName = exePath,
                    Arguments = args,
                    WorkingDirectory = workingDir,
                    UseShellExecute = true,
                    CreateNoWindow = false
                };

                if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) startInfo.Verb = "open";

                Process.Start(startInfo);
                Environment.Exit(0);
            }
        });
    }

    private int _activeGameCount;
    private bool _hiddenByLaunchBehavior;
    private bool _minimizedByLaunchBehavior;
    private WindowState _preLaunchWindowState = WindowState.Normal;
    private TrayIcon? _launchTrayIcon;
    private CancellationTokenSource? _launchBehaviorCts;

    private void RunBehavior()
    {
        var behavior = Core.Global.GlobalModel.Config.Data.LaunchBehavior;
        if (behavior == LaunchBehaviorEnum.Normal) return;

        if (behavior == LaunchBehaviorEnum.Exit)
        {
            Environment.Exit(0);
            return;
        }

        _launchBehaviorCts?.Cancel();
        _launchBehaviorCts?.Dispose();
        var cts = new CancellationTokenSource();
        _launchBehaviorCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await WaitForGameWindowAsync(cts.Token);
                if (cts.IsCancellationRequested) return;

                Dispatcher.UIThread.Invoke(() =>
                {
                    if (cts.IsCancellationRequested) return;
                    ApplyLaunchBehavior(behavior);
                });
            }
            catch (OperationCanceledException)
            {
                // Game exited or behavior superseded before window appeared.
            }
        }, cts.Token);
    }

    private async Task WaitForGameWindowAsync(CancellationToken ct)
    {
        if (OperatingSystem.IsWindows())
        {
            var sw = Stopwatch.StartNew();
            var maxWait = TimeSpan.FromSeconds(15);
            while (sw.Elapsed < maxWait && !ct.IsCancellationRequested)
            {
                try
                {
                    var procs = Process.GetProcessesByName("Minecraft.Windows");
                    var hasWindow = procs.Any(p =>
                    {
                        try
                        {
                            return !p.HasExited && p.MainWindowHandle != IntPtr.Zero;
                        }
                        catch
                        {
                            return false;
                        }
                        finally
                        {
                            p.Dispose();
                        }
                    });
                    if (hasWindow)
                    {
                        await Task.Delay(300, ct);
                        return;
                    }
                }
                catch
                {
                    // Ignore transient process inspection failures.
                }

                await Task.Delay(200, ct);
            }
        }
        else if (OperatingSystem.IsMacOS())
        {
            var sw = Stopwatch.StartNew();
            var maxWait = TimeSpan.FromSeconds(45);
            while (sw.Elapsed < maxWait && !ct.IsCancellationRequested)
            {
                if (CountVisibleMinecraftWindows() > 0)
                {
                    await Task.Delay(300, ct);
                    return;
                }

                await Task.Delay(250, ct);
            }
        }
        else
        {
            await Task.Delay(2000, ct);
        }
    }

    private void ApplyLaunchBehavior(LaunchBehaviorEnum behavior)
    {
        switch (behavior)
        {
            case LaunchBehaviorEnum.Minimize:
                WindowState = WindowState.Minimized;
                break;
            case LaunchBehaviorEnum.MinimizeAndRestore:
                _preLaunchWindowState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
                _minimizedByLaunchBehavior = true;
                WindowState = WindowState.Minimized;
                StartFastWindowExitWatcher();
                break;
            case LaunchBehaviorEnum.HideAndRestore:
                HideToTray(trackForRestore: true);
                StartFastWindowExitWatcher();
                break;
            case LaunchBehaviorEnum.Hide:
                HideToTray(trackForRestore: false);
                break;
        }
    }

    private CancellationTokenSource? _windowCloseWatchCts;

    /// <summary>
    ///     Windows 下关闭游戏窗口后，Minecraft.Windows.exe 往往还需 3~5 秒才会彻底结束进程。
    ///     这里轻量轮询游戏主窗口是否已消失，窗口一关就立刻恢复启动器。
    /// </summary>
    private void StartFastWindowExitWatcher()
    {
        if (!OperatingSystem.IsWindows() && !OperatingSystem.IsMacOS()) return;

        _windowCloseWatchCts?.Cancel();
        _windowCloseWatchCts?.Dispose();
        var cts = new CancellationTokenSource();
        _windowCloseWatchCts = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                while (!cts.IsCancellationRequested)
                {
                    await Task.Delay(250, cts.Token);

                    if (!_hiddenByLaunchBehavior && !_minimizedByLaunchBehavior)
                        return;

                    var openGameWindowCount = CountOpenMinecraftWindowsForExit();
                    var shouldRestore = Core.Global.GlobalModel.Config.Data.RestoreWhenAllGamesExited
                        ? openGameWindowCount == 0
                        : openGameWindowCount < Math.Max(1, _activeGameCount);

                    if (shouldRestore)
                    {
                        Dispatcher.UIThread.Post(() =>
                        {
                            if (_hiddenByLaunchBehavior || _minimizedByLaunchBehavior)
                                RestoreFromLaunchBehavior();
                        });
                        return;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                // Stopped normally on restore/exit.
            }
        }, cts.Token);
    }

    private static int CountOpenMinecraftWindowsForExit()
    {
#if OSX
        return BedrockBoot.MacOS.Models.Game.MacOSGameWindowDetector.CountExistingMinecraftWindows();
#else
        return CountVisibleMinecraftWindows();
#endif
    }

    private static int CountVisibleMinecraftWindows()
    {
#if OSX
        return BedrockBoot.MacOS.Models.Game.MacOSGameWindowDetector.CountVisibleMinecraftWindows();
#else
        var count = 0;
        try
        {
            var procs = Process.GetProcessesByName("Minecraft.Windows");
            foreach (var p in procs)
            {
                try
                {
                    if (!p.HasExited && p.MainWindowHandle != IntPtr.Zero)
                        count++;
                }
                catch
                {
                    // Ignore transient access/exit errors.
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
        catch
        {
            // Ignore transient process enumeration errors.
        }
        return count;
#endif
    }

    private void HideToTray(bool trackForRestore)
    {
        _preLaunchWindowState = WindowState == WindowState.Minimized ? WindowState.Normal : WindowState;
        _hiddenByLaunchBehavior = trackForRestore;
        EnsureTrayIcon();
        ShowInTaskbar = false;
        Hide();
    }

    private void HandleGameExited()
    {
        var remaining = System.Threading.Interlocked.Decrement(ref _activeGameCount);
        if (remaining < 0)
        {
            System.Threading.Interlocked.Exchange(ref _activeGameCount, 0);
            remaining = 0;
        }

        if (Core.Global.GlobalModel.Config.Data.RestoreWhenAllGamesExited && remaining > 0)
            return;

        _launchBehaviorCts?.Cancel();
        Dispatcher.UIThread.Post(() =>
        {
            if (_hiddenByLaunchBehavior || _minimizedByLaunchBehavior)
                RestoreFromLaunchBehavior();
        });
    }

    private bool _restoringFromLaunchBehavior;

    private void RestoreFromLaunchBehavior()
    {
        if (_restoringFromLaunchBehavior) return;
        _restoringFromLaunchBehavior = true;
        try
        {
            _windowCloseWatchCts?.Cancel();
            var wasHidden = _hiddenByLaunchBehavior || !ShowInTaskbar || !IsVisible;
            _hiddenByLaunchBehavior = false;
            _minimizedByLaunchBehavior = false;

            if (wasHidden)
            {
                ShowInTaskbar = true;
                Show();
            }

            if (WindowState != _preLaunchWindowState)
                WindowState = _preLaunchWindowState;
            Activate();

            // Defer tray teardown off the current render/signaler tick on macOS.
            Dispatcher.UIThread.Post(DisposeTrayIcon, DispatcherPriority.Background);
        }
        finally
        {
            _restoringFromLaunchBehavior = false;
        }
    }

    private void EnsureTrayIcon()
    {
        if (_launchTrayIcon != null)
        {
            _launchTrayIcon.IsVisible = true;
            return;
        }

        WindowIcon? icon = null;
        try
        {
            using var stream = Avalonia.Platform.AssetLoader.Open(new Uri("avares://BedrockBoot/Assets/Icon/BedrockBoot.Icon.256x.png"));
            icon = new WindowIcon(stream);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"加载托盘图标失败：{ex.Message}");
        }

        var showItem = new NativeMenuItem(I18nManager.Instance["Tray.Action.Show"]);
        showItem.Click += (_, _) => Dispatcher.UIThread.Invoke(RestoreFromLaunchBehavior);

        var exitItem = new NativeMenuItem(I18nManager.Instance["Tray.Action.Exit"]);
        exitItem.Click += (_, _) =>
        {
            DisposeTrayIcon();
            Environment.Exit(0);
        };

        var menu = new NativeMenu();
        menu.Items.Add(showItem);
        menu.Items.Add(new NativeMenuItemSeparator());
        menu.Items.Add(exitItem);

        _launchTrayIcon = new TrayIcon
        {
            ToolTipText = "BedrockBoot",
            Icon = icon,
            Menu = menu,
            IsVisible = true
        };
        _launchTrayIcon.Clicked += (_, _) => Dispatcher.UIThread.Invoke(RestoreFromLaunchBehavior);
    }

    private void DisposeTrayIcon()
    {
        if (_launchTrayIcon == null) return;
        _launchTrayIcon.IsVisible = false;
        _launchTrayIcon.Dispose();
        _launchTrayIcon = null;
    }

    private void TaskBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (IsTaskCardOpen) CloseTaskCard();
        else OpenTaskCard();
    }

    private void InputElement_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        BeginMoveDrag(e);
    }

    private void MinBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState.Minimized;
    }

    private void MaxBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void CloseBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        // 只触发关闭流程：守卫询问、收尾都在 Window_OnClosing 里统一处理，
        // 这里不能直接 Environment.Exit——会绕过 Closing 拦截，任务确认框还没弹进程就没了
        Close();
    }

    private void CloseBorderBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        SetBorderState(false);
    }

    private void BlackView_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        CloseTaskCard();
    }

    private void ErrorBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        var sb = new StringBuilder();
        foreach (var ex in PluginLoader.PluginLoadExceptions)
        {
            sb.AppendLine($"{ex}");
            sb.AppendLine();
        }

        var panel = new StackPanel();

        panel.Children.Add(new TextBlock
        {
            Text = string.Format(I18n["MainWindow.PluginError.Prefix"], PluginLoader.PluginLoadExceptions.Count),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8)
        });

        panel.Children.Add(new TextBox
        {
            Text = sb.ToString().TrimEnd(),
            IsReadOnly = true,
            TextWrapping = TextWrapping.Wrap,
            AcceptsReturn = true,
            MaxHeight = 300,
            Margin = new Thickness(0, 0, 0, 8)
        });

        panel.Children.Add(new TextBlock
        {
            Text = I18n["MainWindow.PluginError.CheckCompat"],
            TextWrapping = TextWrapping.Wrap
        });

        panel.Children.Add(new TextBlock
        {
            Text = I18n["MainWindow.PluginError.ContactDev"],
            TextWrapping = TextWrapping.Wrap
        });

        DialogHost.Show(new DialogInfo
        {
            Title =
                string.Format(I18n["MainWindow.Status.InternalErrorCount"], PluginLoader.PluginLoadExceptions.Count),
            Content = panel,
            CloseButtonText = I18n["Shared.Action.Confirm"]
        });
    }

    private async void AccountBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        _accountPanelCloseCts?.Cancel();

        if (AccountPanel.IsVisible && AccountPanel.Opacity > 0)
        {
            HideAccountPanel();
            return;
        }

        await ShowAccountPanelAsync();
    }

    /// <summary>收起账户面板。面板改成点击外部才关，鼠标移开不再自动收回。</summary>
    public void CloseAccountPanel()
    {
        if (AccountPanel.IsVisible && AccountPanel.Opacity > 0) HideAccountPanel();
    }

    /// <summary>
    ///     点面板和账户按钮之外的地方才收起。用 tunnel 挂，避免被子控件（按钮等）把事件标记为已处理。
    /// </summary>
    private void OnGlobalPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!AccountPanel.IsVisible || AccountPanel.Opacity <= 0) return;
        if (e.Source is not Visual source) return;

        // 点面板内部不关；点账户按钮交给它自己 toggle，否则会先关后开
        if (AccountPanel.IsVisualAncestorOf(source) || AccountBtn.IsVisualAncestorOf(source)) return;

        HideAccountPanel();
    }

    #endregion

    #region 私有方法 - 拖拽

    private async void OnDragOver(object? sender, DragEventArgs e)
    {
        var position = e.GetPosition(this);

        if (position.X < 10 || position.Y < 10 ||
            position.X > Bounds.Width - 10 || position.Y > Bounds.Height - 10)
        {
            e.DragEffects = DragDropEffects.None;
            HideDropBox();
            return;
        }

        if (e.DataTransfer.Contains(DataFormat.File))
        {
            var files = e.DataTransfer.TryGetFiles();
            if (files != null && files.Any())
            {
                var isValid = false;
                SupportedFileType? fileType = null;
                var displayName = "";
                var allowMany = false;
                var fileCount = 0;

                foreach (var file in files)
                {
                    fileCount++;
                    var extension = Path.GetExtension(file.Name).ToLowerInvariant();

                    if (GlobalKeys.DropOverTypesOfSupport.TryGetValue(extension, out var supportInfo))
                    {
                        if (!fileType.HasValue)
                        {
                            fileType = supportInfo.Type;
                            displayName = GlobalKeys.GetFileTypeDisplayName(extension);
                            allowMany = supportInfo.AllowMany;
                            isValid = true;
                        }

                        if (fileType.Value != supportInfo.Type)
                        {
                            isValid = false;
                            break;
                        }
                    }
                    else
                    {
                        isValid = false;
                        break;
                    }
                }

                if (isValid)
                {
                    if (fileCount > 1 && !allowMany)
                    {
                        e.DragEffects = DragDropEffects.None;
                        HideDropBox();
                    }
                    else
                    {
                        e.DragEffects = DragDropEffects.Copy;
                        DropBox.IsVisible = true;
                        DropBox.Opacity = 1;
                        SetBlurState(true);
                    }
                }
                else
                {
                    e.DragEffects = DragDropEffects.None;
                    HideDropBox();
                }
            }
        }
        else
        {
            e.DragEffects = DragDropEffects.None;
            HideDropBox();
        }
    }

    private async void HideDropBox()
    {
        if (!DropBox.IsVisible) return;

        DropBox.Opacity = 0;
        SetBlurState(false);
        await Task.Delay(360);
        DropBox.IsVisible = false;
    }

    private async void OnDrop(object? sender, DragEventArgs e)
    {
        Task.Run(async () =>
        {
            Dispatcher.UIThread.Invoke(() =>
            {
                DropBox.Opacity = 0;
                SetBlurState(false);
            });
            await Task.Delay(360);
            Dispatcher.UIThread.Invoke(() => { DropBox.IsVisible = false; });
        });

        var storageFiles = new List<IStorageFile>();
        foreach (var item in e.DataTransfer.Items)
            if (item.TryGetFile() is IStorageFile file)
                storageFiles.Add(file);

        if (storageFiles.Count <= 0) return;

        var paths = storageFiles.Select(f => f.Path.LocalPath).ToArray();
        Console.WriteLine($@"本次拖拽共 {paths.Length} 个文件。");
        foreach (var filePath in paths)
            if (!string.IsNullOrEmpty(filePath))
                Console.WriteLine($@"检测到拖入文件: {filePath}");

        var handler = new DropFileHandler(paths.ToList());
        handler.Handle();
    }

    #endregion

    #region 私有方法 - 抽屉与卡片

    private async Task SetBorderState(bool state)
    {
        if (state)
        {
            // 与任务视图同规则:开启全局背景模糊时露出 BlurBorder,洗色层 0.9;关闭时洗色层不透明盖住模糊层
            BorderWash.Opacity = Core.Global.GlobalModel.Config.Data.StyleConfig.IsUseBlurBackdrop ? 0.9 : 1;
            BottomBorder.Margin = new Thickness(DrawMarginLR, Height, DrawMarginLR, -Height);
            await Task.Delay(100);
            BorderGrid.IsVisible = true;
            BottomBorder.Margin = new Thickness(DrawMarginLR, 76, DrawMarginLR, 0);
            BorderBackground.Opacity = 0.3;
            await Task.Delay(200);
        }
        else
        {
            BottomBorder.Margin = new Thickness(DrawMarginLR, Height, DrawMarginLR, -Height);
            BorderBackground.Opacity = 0;
            await Task.Delay(800);
            BorderGrid.IsVisible = false;
            Frame.NavigateTo("");
        }
    }

    #endregion

    #region 私有方法 - 账户选择面板

    private async Task AccountChoose_Show(bool show)
    {
        if (show)
        {
            PART_ChooseAccount.IsVisible = true;
            PART_AccountChooseBackground.Opacity = 0.7;
            await Task.Delay(200);
            PART_AccountChooseBorderCard.Margin = new Thickness(0);
        }
        else
        {
            PART_AccountChooseBorderCard.Margin = new Thickness(0, 260, 0, -260);
            await Task.Delay(200);
            PART_AccountChooseBackground.Opacity = 0;
            await Task.Delay(820);
            PART_ChooseAccount.IsVisible = false;
        }
    }

    private void PART_AccountChooseBackground_OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        AccountChoose_Show(false);
        _chooseAccountTcs?.TrySetResult(null!);
    }

    /// <summary>
    ///     按账户按钮的实测位置摆放面板：右边缘与按钮右边缘对齐，纵向落在按钮下方 8px。
    ///     工具栏会随右侧任务面板宽度整体左右移动，写死边距在不同布局下会错位。
    /// </summary>
    private void PositionAccountPanel()
    {
        if (AccountPanel.Parent is not Visual host) return;

        var corner = AccountBtn.TranslatePoint(
            new Avalonia.Point(AccountBtn.Bounds.Width, AccountBtn.Bounds.Height), host);
        if (corner is not { } br)
        {
            // 还没完成布局（正常点击时不会发生）：退回工具栏默认留白，至少不会贴着左上角
            AccountPanel.Margin = new Thickness(0, 62, 30, 0);
            return;
        }

        var hostWidth = (host as Avalonia.Controls.Control)?.Bounds.Width ?? Bounds.Width;
        AccountPanel.Margin = new Thickness(0, br.Y + 8, Math.Max(0, hostWidth - br.X), 0);
    }

    private async Task ShowAccountPanelAsync()
    {
        if (_accountPanelAnimating) return;
        _accountPanelAnimating = true;

        PositionAccountPanel();

        AccountPanel.RenderTransform = TransformOperations.Parse("scale(0)");
        AccountPanel.Opacity = 0;
        AccountPanel.IsVisible = true;

        await Task.Delay(20);
        await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);

        AccountPanel.RenderTransform = TransformOperations.Parse("scale(1)");
        AccountPanel.Opacity = 1;

        _accountPanelAnimating = false;
    }

    private void HideAccountPanel()
    {
        AccountPanel.RenderTransform = TransformOperations.Parse("scale(0)");
        AccountPanel.Opacity = 0;

        _accountPanelCloseCts?.Cancel();
        _accountPanelCloseCts = new CancellationTokenSource();
        var token = _accountPanelCloseCts.Token;

        Task.Delay(220, token).ContinueWith(t =>
        {
            if (t.IsCanceled) return;
            Dispatcher.UIThread.Post(() =>
            {
                if (AccountPanel.Opacity < 0.01)
                    AccountPanel.IsVisible = false;
            });
        }, token);
    }

    #endregion

    #region 全屏页面接口

    public async Task FullScreenNavigateTo(IFullScreen page)
    {
        MainFrame.Opacity = 0;
        FullScreenFrame.NavigateTo(new MainFullScreen(page));
        await Task.Delay(380);
        
        MainFrame.IsVisible = false;
        FullScreenFrame.IsVisible = true;
        FullScreenFrame.Opacity = 1;
    }

    public async Task FullScreenBack()
    {
        FullScreenFrame.Opacity = 0;
        await Task.Delay(380);

        MainFrame.IsVisible = true;
        FullScreenFrame.IsVisible = false;
        MainFrame.Opacity = 1;
    }

    #endregion
}
