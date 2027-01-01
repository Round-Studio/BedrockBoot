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
using System.IO.Compression;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Pack.Game.Archive;
using BedrockBoot.Models.Pack.Game.ResourcePack;
using BedrockBoot.Models.Pack.Game.ResourcePack.Mcpedl;
using BedrockBoot.Service.Download;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Entity.Progress;
using BedrockBoot.Standard.Entity.Task;
using Round.SDK.Helper;

namespace BedrockBoot.Views.TaskItem;

public partial class TaskDownloadMcpedlResourceItem : UserControl, ITaskItem
{
    private readonly McpedlDownload? _download;
    private CancellationTokenSource? _cts;
    private bool _importing;
    private Action? _finished;
    public double Progress { get; private set; }
    public string StatusText { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public bool IsCompleted { get; private set; }
    public bool IsIndeterminate { get; private set; } = true;
    public event Action<ITaskItem>? ProgressUpdated;

    public TaskDownloadMcpedlResourceItem() => InitializeComponent();

    private TaskDownloadMcpedlResourceItem(McpedlDownload download) : this()
    {
        _download = download;
        Title = string.Format(I18nManager.Instance["Task.Mcpedl.Title"], Short(download.DisplayName, 80));
        CardTitle.Text = Title;
        ToolTip.SetTip(CardTitle, Short(download.DisplayName, 160));
    }

    private static string Short(string? text, int limit) => text is { Length: > 0 }
        ? text.Length > limit ? text[..limit] + "…" : text : string.Empty;

    private void Report(double progress, string status, bool indeterminate = false)
    {
        Progress = progress;
        StatusText = Short(status, 120);
        IsIndeterminate = indeterminate;
        MainText.Text = StatusText;
        if (IsCompleted)
        {
            DownloadProgressBar.IsIndeterminate = false;
            DownloadProgressBar.Value = 100;
            MainSpeedText.Text = string.Empty;
        }
        ToolTip.SetTip(MainText, StatusText);
        ProgressUpdated?.Invoke(this);
    }

    public static void Download(McpedlDownload download, string? savePath = null, VersionConfig? version = null)
    {
        var body = new TaskDownloadMcpedlResourceItem(download);
        var id = GlobalModel.TaskManager.AddTask(body);
        body._finished = () => GlobalModel.TaskManager.RemoveTask(id, body.IsCompleted);
        _ = body.RunAsync(savePath, version);
    }

    private async Task RunAsync(string? savePath, VersionConfig? version)
    {
        string? ownedDirectory = null;
        using var cancellation = new CancellationTokenSource();
        _cts = cancellation;
        var token = cancellation.Token;
        try
        {
            var download = _download!;
            var destination = string.IsNullOrEmpty(savePath) ? null : new FileInfo(savePath);
            var destinationExisted = destination?.Exists == true;
            var destinationLength = destinationExisted ? destination!.Length : 0;
            var destinationWritten = destinationExisted ? destination!.LastWriteTimeUtc : default;
            if (download.IsExternal || !Uri.TryCreate(download.Url, UriKind.Absolute, out var uri) ||
                !McpedlUrlHelper.IsDirectDownload(uri))
                throw new InvalidOperationException(I18nManager.Instance["Download.Mcpedl.Unavailable"]);
            if (version != null && !McpedlDownloadResult.CanInstall(download))
                throw new InvalidDataException(I18nManager.Instance["Task.Mcpedl.InvalidArchive"]);
            // Download only to this task's private directory, never partly overwrite the user's destination.
            ownedDirectory = Path.Combine(PathsList.TempPath, "mcpedl_" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(ownedDirectory);
            var localFile = Path.Combine(ownedDirectory, McpedlUrlHelper.SafeFileName(download.Name));
            // MCPEDL's CDN advertises byte ranges, but its redirect chain can return 404 for ranged GETs.
            using var downloader = new MultiThreadDownloader(requestUriValidator: McpedlUrlHelper.IsDirectDownload)
            {
                EnableRangeDownloading = false
            };
            var speed = new DownloadSpeedCalculator();
            var progress = new Progress<DownloadProgress>(p =>
            {
                if (_cts == null || token.IsCancellationRequested || _importing) return;
                Report(p.ProgressPercentage, $"{p.ProgressPercentage:0}%");
                DownloadProgressBar.Update(p, showSpeed: false);
                MainSpeedText.Text = string.Format(I18nManager.Instance["Common.Unit.Speed"],
                    SizeHelper.FormatBytes(speed.UpdateSpeed(p.DownloadedBytes, p.TotalBytes)));
            });
            var downloaded = await downloader.DownloadAsync(uri.AbsoluteUri, localFile, progress, token);
            token.ThrowIfCancellationRequested();
            if (!downloaded) throw new IOException(I18nManager.Instance["Download.Mcpedl.Unavailable"]);
            // Direct URLs may return HTML/interstitials even when their names look like ZIP packages.
            await Task.Run(() => ValidateArchive(localFile, token), token);
            token.ThrowIfCancellationRequested();
            if (version == null)
            {
                if (string.IsNullOrEmpty(savePath)) throw new InvalidOperationException();
                _importing = true; // Final save, like import, is a non-cancellable commit.
                CancelBtn.IsEnabled = false;
                // An exclusive handle closes the check/write race; CreateNew rejects newly appeared files.
                await using (var output = new FileStream(savePath,
                                 destinationExisted ? FileMode.Open : FileMode.CreateNew,
                                 FileAccess.Write, FileShare.None, 81920, useAsync: true))
                {
                    if (destinationExisted && (output.Length != destinationLength ||
                        File.GetLastWriteTimeUtc(savePath) != destinationWritten))
                        throw new IOException(I18nManager.Instance["Download.Mcpedl.SaveChanged"]);
                    await using var input = File.OpenRead(localFile);
                    await input.CopyToAsync(output);
                    output.SetLength(input.Length);
                    await output.FlushAsync();
                }
                IsCompleted = true;
                Report(100, I18nManager.Instance["Resource.Notice.Downloaded"]);
                ResourceNotice.Downloaded(download.DisplayName);
            }
            else
            {
                // Existing importers do not support cancellation. Do not claim to cancel a running import.
                _importing = true;
                CancelBtn.IsEnabled = false;
                DownloadProgressBar.IsIndeterminate = true;
                MainSpeedText.Text = string.Empty;
                Report(Progress, I18nManager.Instance["Task.Mcpedl.Importing"], true);
                var imported = await Task.Run(() =>
                {
                    var worldFile = localFile;
                    if (localFile.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
                    {
                        using var archive = ZipFile.OpenRead(localFile);
                        if (archive.Entries.Any(entry => entry.Name.Equals("level.dat", StringComparison.OrdinalIgnoreCase)))
                        {
                            worldFile = Path.Combine(ownedDirectory, "world.mcworld");
                            File.Copy(localFile, worldFile);
                        }
                    }
                    if (worldFile.EndsWith(".mcworld", StringComparison.OrdinalIgnoreCase))
                        return new ArchiveCheck(version).TryImportWorldPack(worldFile, extractionRoot: ownedDirectory);
                    var manager = new ResourcePackManager(version);
                    manager.GetAllPack();
                    return manager.TryAddRangePacks([localFile], extractionRoot: ownedDirectory);
                });
                if (!imported) throw new InvalidDataException(I18nManager.Instance["Task.Mcpedl.InvalidArchive"]);
                IsCompleted = true;
                Report(100, I18nManager.Instance["Resource.Notice.Installed"]);
                ResourceNotice.Installed(download.DisplayName);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) { ResourceNotice.Failed(Short(_download?.DisplayName, 120), ex); }
        finally
        {
            _cts = null;
            // Never delete picker-selected files, shared temp roots, or other tasks' extraction directories.
            if (ownedDirectory != null)
            {
                try { if (Directory.Exists(ownedDirectory)) Directory.Delete(ownedDirectory, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            _finished?.Invoke();
        }
    }

    private static void ValidateArchive(string file, CancellationToken token)
    {
        using var stream = File.OpenRead(file);
        long expandedBytes = 0;
        int entryCount = 0;
        ValidateZip(stream, token, 0, ref expandedBytes, ref entryCount);
    }

    private static void ValidateZip(Stream stream, CancellationToken token, int depth,
        ref long expandedBytes, ref int entryCount)
    {
        token.ThrowIfCancellationRequested();
        if (depth > 8) throw InvalidArchive();
        Span<byte> signature = stackalloc byte[4];
        if (stream.Read(signature) != 4 || signature[0] != 'P' || signature[1] != 'K' ||
            !((signature[2] == 3 && signature[3] == 4) || (signature[2] == 5 && signature[3] == 6)))
            throw InvalidArchive();
        stream.Position = 0;
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true);
        foreach (var entry in archive.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (++entryCount > 100000 || entry.Length > 2L * 1024 * 1024 * 1024) throw InvalidArchive();
            expandedBytes = checked(expandedBytes + entry.Length);
            if (expandedBytes > 8L * 1024 * 1024 * 1024) throw InvalidArchive();
            var name = entry.FullName.Replace('\\', '/');
            var segments = name.TrimEnd('/').Split('/');
            // Conservative cross-platform extraction guard (Windows drive/ADS/device names included).
            if (string.IsNullOrEmpty(name) || name.StartsWith('/') || segments.Any(segment =>
                    string.IsNullOrEmpty(segment) || segment is "." or ".." ||
                    segment.EndsWith(' ') || segment.EndsWith('.') ||
                    segment.Any(c => c < 32 || "<>:\"|?*".Contains(c)) || IsDeviceName(segment)))
                throw InvalidArchive();
            var unixType = (entry.ExternalAttributes >> 16) & 0xF000;
            if (unixType != 0 && unixType != 0x8000 && unixType != 0x4000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0) throw InvalidArchive();
            if (name.EndsWith(".mcpack", StringComparison.OrdinalIgnoreCase) ||
                name.EndsWith(".mcaddon", StringComparison.OrdinalIgnoreCase))
            {
                // Match every archive type recursively extracted by ResourcePackAnalysis.
                if (entry.Length > 256L * 1024 * 1024) throw InvalidArchive();
                using var nested = new MemoryStream();
                using (var source = entry.Open())
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (nested.Length + read > 256L * 1024 * 1024) throw InvalidArchive();
                        nested.Write(buffer, 0, read);
                    }
                }
                nested.Position = 0;
                ValidateZip(nested, token, depth + 1, ref expandedBytes, ref entryCount);
            }
        }
    }

    private static bool IsDeviceName(string name)
    {
        var stem = name.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" ||
               stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) &&
               stem[3] is >= '0' and <= '9';
    }

    private static InvalidDataException InvalidArchive() =>
        new(I18nManager.Instance["Task.Mcpedl.InvalidArchive"]);

    private void CancelButton_OnClick(object? sender, RoutedEventArgs e) => TryCancel();

    public bool TryCancel()
    {
        if (_importing || _cts == null || _cts.IsCancellationRequested) return false;
        _cts.Cancel();
        CancelBtn.IsEnabled = false;
        return true;
    }
}
