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
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;

namespace BedrockBoot.Models.Game;

public sealed record GameProcessSnapshot(
    int ProcessId,
    string ProcessName,
    bool IsRunning,
    TimeSpan Uptime,
    double CpuPercent,
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    long PeakWorkingSetBytes,
    long SystemTotalMemoryBytes,
    long SystemAvailableMemoryBytes,
    double SystemMemoryPercent,
    int ThreadCount,
    int HandleCount,
    IReadOnlyList<double> CpuHistory,
    IReadOnlyList<double> MemoryMbHistory);

/// <summary>
///     游戏进程性能与内存实时采样器（供游戏叠层使用）。
/// </summary>
public sealed class GameProcessMonitor : IDisposable
{
    private const int MaxHistorySamples = 30;

    private readonly Process _process;
    private readonly int _processId;
    private readonly string _processName;
    private readonly DateTime _startedAt;
    private readonly Queue<double> _cpuHistory = new(MaxHistorySamples);
    private readonly Queue<double> _memoryMbHistory = new(MaxHistorySamples);

    private TimeSpan _lastCpuTime;
    private DateTime _lastWallUtc;
    private bool _hasBaseline;
    private bool _disposed;

    public GameProcessMonitor(Process targetProcess)
    {
        _process = targetProcess ?? throw new ArgumentNullException(nameof(targetProcess));
        _processId = SafeGetId(targetProcess);
        _processName = SafeGetName(targetProcess);
        _startedAt = SafeGetStartTime(targetProcess);

        try
        {
            if (!_process.HasExited)
            {
                _lastCpuTime = _process.TotalProcessorTime;
                _lastWallUtc = DateTime.UtcNow;
                _hasBaseline = true;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            _hasBaseline = false;
        }
    }

    public GameProcessSnapshot Sample()
    {
        if (_disposed)
            return CreateExitedSnapshot();

        var (sysTotal, sysAvail, sysPct) = QuerySystemMemory();

        try
        {
            _process.Refresh();
            if (_process.HasExited)
                return CreateExitedSnapshot(sysTotal, sysAvail, sysPct);

            var nowUtc = DateTime.UtcNow;
            var currentCpu = _process.TotalProcessorTime;
            var cpuPercent = 0d;

            if (_hasBaseline)
            {
                var wallDeltaMs = (nowUtc - _lastWallUtc).TotalMilliseconds;
                var cpuDeltaMs = (currentCpu - _lastCpuTime).TotalMilliseconds;
                if (wallDeltaMs > 0)
                    cpuPercent = Math.Clamp(
                        cpuDeltaMs / (wallDeltaMs * Environment.ProcessorCount) * 100.0,
                        0.0,
                        100.0);
            }

            _lastCpuTime = currentCpu;
            _lastWallUtc = nowUtc;
            _hasBaseline = true;

            var workingSet = _process.WorkingSet64;
            var privateBytes = _process.PrivateMemorySize64;
            var peakWorkingSet = _process.PeakWorkingSet64;
            var threadCount = _process.Threads.Count;
            var handleCount = _process.HandleCount;
            var uptime = DateTime.Now - _startedAt;
            if (uptime < TimeSpan.Zero)
                uptime = TimeSpan.Zero;

            EnqueueHistory(_cpuHistory, cpuPercent);
            EnqueueHistory(_memoryMbHistory, workingSet / (1024.0 * 1024.0));

            return new GameProcessSnapshot(
                _processId,
                _processName,
                true,
                uptime,
                cpuPercent,
                workingSet,
                privateBytes,
                peakWorkingSet,
                sysTotal,
                sysAvail,
                sysPct,
                threadCount,
                handleCount,
                _cpuHistory.ToArray(),
                _memoryMbHistory.ToArray());
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return CreateExitedSnapshot(sysTotal, sysAvail, sysPct);
        }
    }

    public static bool TryTrimWorkingSet(Process? process)
    {
        if (process is null || !OperatingSystem.IsWindows())
            return false;

        try
        {
            if (process.HasExited)
                return false;

            return SetProcessWorkingSetSize(process.Handle, -1, -1);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes <= 0)
            return "0 MB";

        const double mb = 1024.0 * 1024.0;
        const double gb = 1024.0 * 1024.0 * 1024.0;

        if (bytes >= gb)
            return $"{(bytes / gb).ToString("0.00", CultureInfo.InvariantCulture)} GB";

        return $"{(bytes / mb).ToString("N0", CultureInfo.InvariantCulture)} MB";
    }

    public void Dispose()
    {
        _disposed = true;
    }

    private GameProcessSnapshot CreateExitedSnapshot(long sysTotal = 0, long sysAvail = 0, double sysPct = 0)
    {
        return new GameProcessSnapshot(
            _processId,
            _processName,
            false,
            TimeSpan.Zero,
            0,
            0,
            0,
            0,
            sysTotal,
            sysAvail,
            sysPct,
            0,
            0,
            _cpuHistory.ToArray(),
            _memoryMbHistory.ToArray());
    }

    private static void EnqueueHistory(Queue<double> queue, double value)
    {
        if (queue.Count >= MaxHistorySamples)
            queue.Dequeue();

        queue.Enqueue(value);
    }

    private static int SafeGetId(Process process)
    {
        try
        {
            return process.Id;
        }
        catch
        {
            return 0;
        }
    }

    private static string SafeGetName(Process process)
    {
        try
        {
            return process.ProcessName;
        }
        catch
        {
            return "Minecraft.Windows";
        }
    }

    private static DateTime SafeGetStartTime(Process process)
    {
        try
        {
            return process.StartTime;
        }
        catch
        {
            return DateTime.Now;
        }
    }

    private static (long TotalBytes, long AvailableBytes, double UsedPercent) QuerySystemMemory()
    {
        if (!OperatingSystem.IsWindows())
            return (0, 0, 0);

        var status = new MEMORYSTATUSEX
        {
            dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>()
        };

        if (!GlobalMemoryStatusEx(ref status))
            return (0, 0, 0);

        var total = (long)status.ullTotalPhys;
        var avail = (long)status.ullAvailPhys;
        var usedPct = total > 0 ? Math.Clamp((double)(total - avail) / total * 100.0, 0.0, 100.0) : 0.0;
        return (total, avail, usedPct);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(
        IntPtr hProcess,
        nint dwMinimumWorkingSetSize,
        nint dwMaximumWorkingSetSize);
}
