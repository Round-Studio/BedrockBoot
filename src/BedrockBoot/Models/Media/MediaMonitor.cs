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
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity;
#if WINDOWS
using BedrockBoot.Windows.Models.Helper;
#endif

namespace BedrockBoot.Models.Media;

/// <summary>
/// SMTC 后台监视服务：启动器启动后持续检测系统媒体播放。
/// 外部音乐播放期间静音启动器自身音频（MediaManager），停止后自动恢复；
/// 启动时已有外部音乐在播放、或运行期间切歌时，发出回调供 UI 弹出胶囊提示。
/// 所有回调均已在 UI 线程上派发。
/// </summary>
public class MediaMonitor
{
    public static MediaMonitor Instance { get; } = new();

    /// <summary>启动检测：启动器启动时已有外部音乐正在播放</summary>
    public event Action<MediaSong?>? ExternalPlaybackStarted;

    /// <summary>外部音乐切歌（标题或歌手变化）</summary>
    public event Action<MediaSong?>? TrackChanged;

    /// <summary>同一首歌的封面更新（SMTC 元数据与封面分两次推送，标题歌手不变只有封面变）</summary>
    public event Action<MediaSong?>? TrackCoverChanged;

    /// <summary>外部音乐停止播放</summary>
    public event Action? ExternalPlaybackStopped;

#if WINDOWS
    private int _startRequested;
#endif
    private bool _externalPlaying;

    // 自动静音状态：静音前记录 MediaManager.Enabled 原值，外部播放结束后还原
    private bool _autoMuted;
    private bool _preMuteEnabled;

    // 去重：仅标题或歌手变化时才触发切歌通知
    private string? _lastTitle;
    private string? _lastArtist;

    // 封面内容指纹：标题歌手不变但封面变化时也要通知，否则胶囊永远停在上一张封面
    private string? _lastCoverHash;

    private int _polling;

    private MediaMonitor() { }

    /// <summary>
    /// 启动后台监视（幂等，建议在程序启动时调用一次）
    /// </summary>
    public void Start()
    {
#if WINDOWS
        if (Interlocked.Exchange(ref _startRequested, 1) != 0) return;

        // 系统媒体服务可能不可用或响应缓慢，不能阻塞主窗口构造。
        _ = Task.Run(async () =>
        {
            SMTCHelper.Initialize();
            if (!SMTCHelper.IsStarted)
            {
                Volatile.Write(ref _startRequested, 0);
                return;
            }

            SMTCHelper.PlaybackStateChanged += OnPlaybackStateChanged;
            SMTCHelper.MediaTrackChanged += OnMediaTrackChanged;

            // 等焦点会话出现；若事件已处理播放状态，不要重复静音。
            for (var i = 0; i < 16; i++)
            {
                await Task.Delay(500);
                if (_externalPlaying) return;
                if (!SMTCHelper.IsPlaying()) continue;
                SetExternalPlaying(true);
                return;
            }
        });
#endif
    }

#if WINDOWS
    private void OnPlaybackStateChanged()
    {
        var playing = SMTCHelper.IsPlaying();
        if (playing != _externalPlaying)
        {
            SetExternalPlaying(playing);
        }
        else if (playing)
        {
            // 状态没变但可能换了曲目（如焦点会话切换）
            _ = RefreshTrackAsync();
        }
    }

    private void OnMediaTrackChanged()
    {
        if (_externalPlaying)
            _ = RefreshTrackAsync();
    }

    private async Task RefreshTrackAsync()
    {
        // 避免连续事件并发请求媒体属性
        if (Interlocked.Exchange(ref _polling, 1) == 1) return;
        try
        {
            var song = await SMTCHelper.GetCurrentSongAsync();
            if (song == null) return;

            var coverHash = HashCover(song.CoverBytes);

            if (song.Title != _lastTitle || song.Artist != _lastArtist)
            {
                _lastTitle = song.Title;
                _lastArtist = song.Artist;
                _lastCoverHash = coverHash;

                var handler = TrackChanged;
                Dispatcher.UIThread.Post(() => handler?.Invoke(song));

                // 部分播放器切歌时先推标题、封面静默延后更新：延迟再核对一次
                _ = RecheckCoverAfterDelayAsync();
            }
            else if (!string.Equals(coverHash, _lastCoverHash, StringComparison.Ordinal))
            {
                // 同一首歌：标题歌手没变但封面变了。
                // 旧逻辑在这里直接 return，把播放器的第二次推送（封面更新）去重吞掉，
                // 导致切歌胶囊永远显示上一首的封面
                _lastCoverHash = coverHash;

                var handler = TrackCoverChanged;
                Dispatcher.UIThread.Post(() => handler?.Invoke(song));
            }
        }
        finally
        {
            Interlocked.Exchange(ref _polling, 0);
        }
    }

    private async Task RecheckCoverAfterDelayAsync()
    {
        try
        {
            await Task.Delay(1200);
        }
        catch
        {
            return;
        }

        if (!_externalPlaying) return;
        await RefreshTrackAsync();
    }
#endif

    private void SetExternalPlaying(bool playing)
    {
        _externalPlaying = playing;

        if (playing)
        {
            // 新一轮播放：清空去重缓存，保证启动通知一定会发出
            _lastTitle = null;
            _lastArtist = null;
            _lastCoverHash = null;

            // 真静音启动器自身音频；停止播放后按记录的原值恢复
            _autoMuted = true;
            _preMuteEnabled = MediaManager.Instance.Enabled;
            MediaManager.Instance.Enabled = false;

            _ = NotifyStartedAsync();
        }
        else
        {
            _lastTitle = null;
            _lastArtist = null;
            _lastCoverHash = null;

            if (_autoMuted)
            {
                _autoMuted = false;
                MediaManager.Instance.Enabled = _preMuteEnabled;
            }

            var handler = ExternalPlaybackStopped;
            Dispatcher.UIThread.Post(() => handler?.Invoke());
        }
    }

    private async Task NotifyStartedAsync()
    {
        var song = await GetCurrentSongAsync();

        // 记录当前曲目与封面指纹，防止启动通知后紧跟着重复通知
        _lastTitle = song?.Title;
        _lastArtist = song?.Artist;
        _lastCoverHash = HashCover(song?.CoverBytes);

        var handler = ExternalPlaybackStarted;
        Dispatcher.UIThread.Post(() => handler?.Invoke(song));
    }

    private static Task<MediaSong?> GetCurrentSongAsync()
    {
#if WINDOWS
        return SMTCHelper.GetCurrentSongAsync();
#else
        return Task.FromResult<MediaSong?>(null);
#endif
    }

    // 封面内容指纹（MD5）：仅依赖 BCL，Windows 段与平台无关段共用
    private static string? HashCover(byte[]? bytes)
    {
        if (bytes is not { Length: > 0 }) return null;
        return Convert.ToHexString(MD5.HashData(bytes));
    }
}
