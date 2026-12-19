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
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;
using SharpImage = SixLabors.ImageSharp.Image;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Xml;
using BedrockBoot.Core.Models;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using BedrockBoot.Models.Global;
using BedrockBoot.Core.Models.Helper;
using SkiaSharp;
using Svg;
using Svg.Model;
using Svg.Skia;

namespace BedrockBoot.Models.Helper;

public enum ImageSampling { Lanczos3, NearestNeighbor }

public class ImageLoader : IDisposable
{
    private static readonly Lazy<ImageLoader> SharedLoader = new(() => new ImageLoader());
    public static ImageLoader Shared => SharedLoader.Value;

    private static readonly object DiskCacheGate = new();
    private static int _diskCacheGeneration;
    private int _memoryCacheGeneration;

    private readonly HttpClient _httpClient;

    // LRU 内存缓存（按访问顺序，最近访问的排到队首）
    private readonly LinkedList<CacheEntry> _lruList = new();
    private readonly Dictionary<string, LinkedListNode<CacheEntry>> _lruIndex = new(StringComparer.Ordinal);
    private readonly object _lruLock = new();

    // 每个 URL 一个信号量，保证同一张图不会并发下载，但不同图可并行
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _urlLocks = new(StringComparer.Ordinal);

    // 慢网络请求不占用本地缩略图的解码名额。
    private static readonly SemaphoreSlim DownloadGate = new(4, 4);
    private static readonly SemaphoreSlim DecodeGate = new(4, 4);

    // 缓存总像素上限（2000 万像素 ≈ 80MB RGBA），超出后按 LRU 淘汰引用
    private const long MaxCachePixels = 20_000_000L;
    private long _currentPixels;

    private bool _disposed;

    public ImageLoader()
    {
        _httpClient = new HttpClient(LauncherHttp.CreateHandler())
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
    }

    public void Dispose()
    {
        if (SharedLoader.IsValueCreated && ReferenceEquals(this, Shared)) return;
        if (_disposed) return;
        _disposed = true;
        _httpClient.Dispose();
        ClearMemoryCache();
        // 不释放 _urlLocks 里的信号量：可能还有正在进行的加载持有它们，
        // 释放后再 Release/WaitAsync 会抛 ObjectDisposedException
        _urlLocks.Clear();
        GC.SuppressFinalize(this);
    }

    private const string Placeholder = "avares://BedrockBoot/Assets/Icon/Files/NoneIcon.png";

    public async Task<Bitmap?> LoadIconAsync(string iconUri, int? decodeWidth = null,
        ImageSampling sampling = ImageSampling.Lanczos3)
    {
        if (_disposed) return null;
        if (string.IsNullOrEmpty(iconUri)) iconUri = Placeholder;
        if (iconUri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            iconUri.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return await LoadImageBrushAsync(iconUri, true, decodeWidth, sampling).ConfigureAwait(false);

        var asset = iconUri.StartsWith("avares://", StringComparison.OrdinalIgnoreCase);
        var path = asset ? iconUri : Uri.UnescapeDataString(iconUri);
        if (!asset && !File.Exists(path))
            return await LoadIconAsync(Placeholder, decodeWidth, sampling).ConfigureAwait(false);

        // Unsized callers may own and dispose the returned bitmap.
        if (asset && decodeWidth is not > 0)
        {
            using var stream = AssetLoader.Open(new Uri(path));
            return new Bitmap(stream);
        }

        await DecodeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(() =>
            {
                var generation = Volatile.Read(ref _diskCacheGeneration);
                var key = CacheKey(asset ? path : $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}", decodeWidth, sampling);
                if (decodeWidth is > 0 && TryGetFromCache(key, out var cached)) return cached;
                using var stream = asset ? AssetLoader.Open(new Uri(path)) : File.OpenRead(path);
                var bitmap = DecodeImage(stream, decodeWidth, sampling);
                if (decodeWidth is > 0 && bitmap != null) AddToCache(key, bitmap, generation);
                return bitmap;
            }).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to load icon: {ex.Message}");
            return null;
        }
        finally { DecodeGate.Release(); }
    }

    private static string CacheKey(string source, int? width, ImageSampling sampling) =>
        $"{width ?? 0}|{sampling}|{source}";

    public async Task<byte[]> BitmapTaskToByteArrayAsync(Task<Bitmap?> bitmapTask)
    {
        // 等待 Task 完成并获取 Bitmap
        Bitmap? bitmap = await bitmapTask;

        if (bitmap == null)
            return Array.Empty<byte>();

        // 使用 MemoryStream 保存编码后的数据
        using var memoryStream = new MemoryStream();

        // 编码为 PNG 格式
        bitmap.Save(memoryStream);

        return memoryStream.ToArray();
    }

    /// <summary>
    ///     从 URL 加载图片（内存 -> 磁盘 -> 网络）。同一 URL 并发只会下载一次。
    /// </summary>
    /// <param name="imageUrl">图片地址</param>
    /// <param name="useCache">是否使用缓存</param>
    /// <param name="decodeWidth">按指定宽度解码（用于列表小图标，避免按原图全尺寸解码占用大量内存）</param>
    /// <param name="sampling">Thumbnail resampling filter.</param>
    public async Task<Bitmap?> LoadImageBrushAsync(string imageUrl, bool useCache = true, int? decodeWidth = null,
        ImageSampling sampling = ImageSampling.Lanczos3)
    {
        if (imageUrl.StartsWith("avares://")) return await LoadIconAsync(imageUrl, decodeWidth, sampling);

        // 部分在线资源返回的地址会带上多余的逗号/空白，先清理掉
        imageUrl = imageUrl.Trim().TrimEnd(',');

        if (string.IsNullOrWhiteSpace(imageUrl)) return null;
        if (_disposed) return null;

        var cacheKey = CacheKey(imageUrl, decodeWidth, sampling);

        if (useCache && TryGetFromCache(cacheKey, out var cached)) return cached;

        var urlLock = _urlLocks.GetOrAdd(imageUrl, _ => new SemaphoreSlim(1, 1));
        await urlLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (useCache && TryGetFromCache(cacheKey, out cached)) return cached;

            var localPath = GetLocalFilePath(imageUrl);
            var generation = Volatile.Read(ref _diskCacheGeneration);
            if (useCache && CacheFiles.Describe(PathsList.ImageCachePath, localPath) != null)
                try
                {
                    var cachedBitmap = await DecodeAsync(() =>
                    {
                        using var stream = File.OpenRead(localPath);
                        return DecodeImage(stream, decodeWidth, sampling);
                    }).ConfigureAwait(false);
                    if (cachedBitmap != null)
                    {
                        AddToCache(cacheKey, cachedBitmap, generation);
                        return cachedBitmap;
                    }
                }
                catch (Exception ex)
                {
                    Console.WriteLine($@"读取磁盘缓存失败: {ex.Message}");
                }

            var isGithubRaw = Uri.TryCreate(imageUrl, UriKind.Absolute, out var uri) &&
                              uri.Scheme == "https" && uri.Host == "raw.githubusercontent.com";
            IReadOnlyList<string> candidates = isGithubRaw ? GithubMirrorUrls.Expand(imageUrl) : [imageUrl];
            using var budget = new CancellationTokenSource();
            var firstRequest = true;
            foreach (var candidate in candidates)
            {
                if (budget.IsCancellationRequested || _disposed) break;
                try
                {
                    byte[] data;
                    await DownloadGate.WaitAsync(budget.Token).ConfigureAwait(false);
                    try
                    {
                        if (firstRequest)
                        {
                            budget.CancelAfter(_httpClient.Timeout);
                            firstRequest = false;
                        }
                        using var request = CancellationTokenSource.CreateLinkedTokenSource(budget.Token);
                        if (isGithubRaw) request.CancelAfter(TimeSpan.FromSeconds(5));
                        data = await _httpClient.GetByteArrayAsync(candidate, request.Token).ConfigureAwait(false);
                    }
                    finally { DownloadGate.Release(); }
                    var bitmap = await DecodeAsync(() => DecodeImage(data, decodeWidth, sampling)).ConfigureAwait(false);
                    if (bitmap == null) continue;
                    if (useCache)
                    {
                        AddToCache(cacheKey, bitmap, generation);
                        lock (DiskCacheGate)
                        {
                            if (generation == _diskCacheGeneration)
                            {
                                try { CacheFiles.WriteAtomically(localPath, data); }
                                catch (Exception ex) when (CacheFiles.IsFileError(ex))
                                {
                                    Console.WriteLine($@"写入图片缓存失败: {ex.Message}");
                                }
                            }
                        }
                    }
                    return bitmap;
                }
                catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
                {
                    Console.WriteLine($@"图片请求失败: {candidate}, {ex.Message}");
                }
            }

            return _disposed ? null : await LoadIconAsync("avares://BedrockBoot/Assets/Icon/Files/NoneIcon.png");
        }
        catch (Exception ex) when (ex is OperationCanceledException || _disposed)
        {
            // 控件卸载 / 加载器释放导致的取消属于正常情况，静默返回，不打印也不回退占位图
            return null;
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"加载图片失败: {imageUrl}, 错误: {ex.Message}");
            return await LoadIconAsync("avares://BedrockBoot/Assets/Icon/Files/NoneIcon.png");
        }
        finally
        {
            urlLock.Release();
        }
    }

    private static async Task<Bitmap?> DecodeAsync(Func<Bitmap?> decode)
    {
        await DecodeGate.WaitAsync().ConfigureAwait(false);
        try
        {
            return await Task.Run(decode).ConfigureAwait(false);
        }
        finally { DecodeGate.Release(); }
    }

    private static Bitmap? DecodeImage(byte[] data, int? width, ImageSampling sampling)
    {
        using var stream = new MemoryStream(data);
        return DecodeImage(stream, width, sampling);
    }

    private static Bitmap? DecodeImage(Stream stream, int? decodeWidth, ImageSampling sampling)
    {
        if (decodeWidth is > 0)
        {
            try
            {
                using var thumbnail = CreateThumbnail(stream, decodeWidth.Value, sampling);
                if (thumbnail != null)
                {
                    var pixels = new byte[checked(thumbnail.Width * thumbnail.Height * 4)];
                    thumbnail.CopyPixelDataTo(pixels);
                    var handle = GCHandle.Alloc(pixels, GCHandleType.Pinned);
                    try
                    {
                        return new Bitmap(PixelFormat.Bgra8888, AlphaFormat.Unpremul, handle.AddrOfPinnedObject(),
                            new Avalonia.PixelSize(thumbnail.Width, thumbnail.Height),
                            new Avalonia.Vector(96, 96), thumbnail.Width * 4);
                    }
                    finally { handle.Free(); }
                }
            }
            catch (Exception ex) when (ex is SixLabors.ImageSharp.ImageFormatException or NotSupportedException)
            {
                // Fall back to the platform decoder for other formats.
            }
            stream.Position = 0;
        }
        try
        {
            return decodeWidth is > 0
                ? Bitmap.DecodeToWidth(stream, decodeWidth.Value, sampling == ImageSampling.NearestNeighbor
                    ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality)
                : new Bitmap(stream);
        }
        catch
        {
            stream.Position = 0;
            return DecodeSvg(stream, decodeWidth);
        }
    }

    internal static SixLabors.ImageSharp.Image<Bgra32>? CreateThumbnail(Stream stream, int width, ImageSampling sampling)
    {
        var options = new SixLabors.ImageSharp.Formats.DecoderOptions { MaxFrames = 1, SkipMetadata = true };
        var info = SharpImage.Identify(options, stream);
        stream.Position = 0;
        // Avoid decoding oversized remote sources at full resolution.
        if ((long)info.Width * info.Height > MaxCachePixels) return null;
        var image = SharpImage.Load<Bgra32>(options, stream);
        try
        {
            if (width < image.Width)
            {
                image.Mutate(context => context.Resize(new ResizeOptions
                {
                    Size = new SixLabors.ImageSharp.Size(width, 0),
                    Sampler = sampling == ImageSampling.NearestNeighbor
                        ? KnownResamplers.NearestNeighbor : KnownResamplers.Lanczos3,
                    Compand = sampling == ImageSampling.Lanczos3
                }));
            }
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
    }

    internal static Bitmap FromPremultipliedBgra(SKBitmap pixels) =>
        new(PixelFormat.Bgra8888, AlphaFormat.Premul, pixels.GetPixels(),
            new Avalonia.PixelSize(pixels.Width, pixels.Height), new Avalonia.Vector(96, 96), pixels.RowBytes);

    private static Bitmap? DecodeSvg(Stream stream, int? decodeWidth)
    {
        try
        {
            using var xml = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
            if (xml.MoveToContent() != XmlNodeType.Element || xml.LocalName != "svg") return null;
            stream.Position = 0;
            using var svg = new SKSvg();
            var options = new SvgDocumentLoadOptions
            {
                ProcessingMode = SvgProcessingMode.SecureStatic,
                ExternalResources = SvgExternalResourcePolicy.Disabled
            };
            var picture = svg.Load(stream, new SvgParameters { LoadOptions = options });
            if (picture == null) return null;
            var bounds = picture.CullRect;
            if (bounds.Width <= 0 || bounds.Height <= 0 ||
                !float.IsFinite(bounds.Width) || !float.IsFinite(bounds.Height)) return null;

            // 保持纵横比，同时限制远程矢量图的栅格化尺寸。
            var scale = Math.Min(1f, Math.Min(Math.Clamp(decodeWidth ?? 2048, 1, 2048) / bounds.Width,
                2048f / bounds.Height));
            using var pixels = new SKBitmap(Math.Max(1, (int)Math.Ceiling(bounds.Width * scale)),
                Math.Max(1, (int)Math.Ceiling(bounds.Height * scale)), SKColorType.Bgra8888, SKAlphaType.Premul);
            using var canvas = new SKCanvas(pixels);
            canvas.Clear(SKColors.Transparent);
            canvas.Scale(scale);
            canvas.Translate(-bounds.Left, -bounds.Top);
            canvas.DrawPicture(picture);
            return FromPremultipliedBgra(pixels);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    ///     从流创建图片
    /// </summary>
    public async Task<Bitmap?> LoadImageBrushFromStreamAsync(Stream stream)
    {
        try
        {
            return await Dispatcher.UIThread.InvokeAsync(() => new Bitmap(stream));
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"从流加载图片失败: {ex.Message}");
            return null;
        }
    }

    /// <summary>
    ///     根据 URL 生成唯一的本地文件名（SHA1）
    /// </summary>
    private string GetLocalFilePath(string url)
    {
        var hashBytes = SHA1.HashData(Encoding.UTF8.GetBytes(url));
        return Path.Combine(PathsList.ImageCachePath, Convert.ToHexStringLower(hashBytes));
    }

    private bool TryGetFromCache(string key, out Bitmap? bitmap)
    {
        lock (_lruLock)
        {
            SyncCacheGeneration();
            if (_lruIndex.TryGetValue(key, out var node))
            {
                _lruList.Remove(node);
                _lruList.AddFirst(node);
                bitmap = node.Value.Bitmap;
                return bitmap != null;
            }
        }

        bitmap = null;
        return false;
    }

    private void AddToCache(string key, Bitmap bitmap, int generation)
    {
        var pixels = (long)bitmap.PixelSize.Width * bitmap.PixelSize.Height;
        if (pixels <= 0) return;

        lock (_lruLock)
        {
            SyncCacheGeneration();
            if (generation != _memoryCacheGeneration) return;
            if (_lruIndex.TryGetValue(key, out var existing))
            {
                _currentPixels -= existing.Value.PixelCount;
                _lruList.Remove(existing);
                _lruIndex.Remove(key);
            }

            var entry = new CacheEntry(key, bitmap, pixels);
            var node = new LinkedListNode<CacheEntry>(entry);
            _lruList.AddFirst(node);
            _lruIndex[key] = node;
            _currentPixels += pixels;

            // 超限则从最久未使用的一端淘汰
            while (_currentPixels > MaxCachePixels && _lruList.Count > 1)
            {
                var last = _lruList.Last;
                if (last == null) break;
                _currentPixels -= last.Value.PixelCount;
                _lruIndex.Remove(last.Value.Key);
                _lruList.RemoveLast();
            }
        }
    }

    private void SyncCacheGeneration()
    {
        var generation = Volatile.Read(ref _diskCacheGeneration);
        if (generation == _memoryCacheGeneration) return;
        ClearMemoryCacheCore();
        _memoryCacheGeneration = generation;
    }

    public void ClearMemoryCache()
    {
        lock (_lruLock) ClearMemoryCacheCore();
    }

    private void ClearMemoryCacheCore()
    {
        _lruList.Clear();
        _lruIndex.Clear();
        _currentPixels = 0;
    }

    internal static IReadOnlyList<CacheFiles.Entry> PreviewDiskCache() =>
        CacheFiles.Enumerate(PathsList.ImageCachePath,
            name => name.Length == 40 && name.All(Uri.IsHexDigit));

    internal static void ClearPreviewedFiles(IReadOnlyList<CacheFiles.Entry> files, Action<CacheFiles.Entry> remove)
    {
        lock (DiskCacheGate)
        {
            Interlocked.Increment(ref _diskCacheGeneration);
            foreach (var file in files) remove(file);
        }
    }

    private sealed class CacheEntry
    {
        public CacheEntry(string key, Bitmap bitmap, long pixelCount)
        {
            Key = key;
            Bitmap = bitmap;
            PixelCount = pixelCount;
        }

        public string Key { get; }
        public Bitmap Bitmap { get; }
        public long PixelCount { get; }
    }
}
