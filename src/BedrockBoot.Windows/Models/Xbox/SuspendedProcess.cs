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

using System.ComponentModel;
using System.Runtime.InteropServices;

namespace BedrockBoot.Windows.Models.Xbox;

/// <summary>
///     以挂起状态创建的进程：主线程停在入口之前，直到 <see cref="Resume"/>。
///     XUser 会话要求管道实例先于游戏主线程存在（桥在 DllMain 里探测管道），所以必须先挂起、
///     建好管道、再放行。
///     <para>源自 Xuser（xgameruntime）仓库的 XUserLauncher.Core。</para>
/// </summary>
internal sealed unsafe class SuspendedProcess : IDisposable
{
    private const uint CreateSuspended = 0x00000004;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        internal uint Cb;
        internal char* Reserved;
        internal char* Desktop;
        internal char* Title;
        internal uint X;
        internal uint Y;
        internal uint XSize;
        internal uint YSize;
        internal uint XCountChars;
        internal uint YCountChars;
        internal uint FillAttribute;
        internal uint Flags;
        internal ushort ShowWindow;
        internal ushort Reserved2;
        internal byte* Reserved2Pointer;
        internal nint StandardInput;
        internal nint StandardOutput;
        internal nint StandardError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        internal nint Process;
        internal nint Thread;
        internal uint ProcessId;
        internal uint ThreadId;
    }

    private nint _process;
    private nint _thread;
    private bool _resumed;

    public uint ProcessId { get; }

    private SuspendedProcess(ProcessInformation information)
    {
        _process = information.Process;
        _thread = information.Thread;
        ProcessId = information.ProcessId;
    }

    public static SuspendedProcess Start(string executable, string? arguments = null, string? workingDirectory = null)
    {
        string fullExecutable = Path.GetFullPath(executable);
        if (!File.Exists(fullExecutable))
        {
            throw new FileNotFoundException($"目标程序不存在：{fullExecutable}", fullExecutable);
        }
        string fullWorkingDirectory = Path.GetFullPath(workingDirectory ?? Path.GetDirectoryName(fullExecutable)!);
        string commandLine = Quote(fullExecutable) + (string.IsNullOrWhiteSpace(arguments) ? string.Empty : " " + arguments);
        char[] mutableCommandLine = (commandLine + '\0').ToCharArray();
        StartupInfo startupInfo = default;
        startupInfo.Cb = (uint)sizeof(StartupInfo);
        ProcessInformation processInformation;

        fixed (char* commandLinePointer = mutableCommandLine)
        {
            if (CreateProcessW(
                fullExecutable,
                commandLinePointer,
                0,
                0,
                0,
                CreateSuspended,
                0,
                fullWorkingDirectory,
                &startupInfo,
                &processInformation) == 0)
            {
                throw new Win32Exception(Marshal.GetLastPInvokeError(), "CreateProcessW 失败。");
            }
        }
        return new SuspendedProcess(processInformation);
    }

    public void Resume()
    {
        if (_resumed) return;
        uint previous = ResumeThread(_thread);
        if (previous == uint.MaxValue) throw new Win32Exception(Marshal.GetLastPInvokeError(), "ResumeThread 失败。");
        _resumed = true;
    }

    public void Terminate(uint exitCode = 1)
    {
        if (_process != 0) TerminateProcess(_process, exitCode);
    }

    private static string Quote(string value) => '"' + value.Replace("\"", "\\\"") + '"';

    public void Dispose()
    {
        nint thread = Interlocked.Exchange(ref _thread, 0);
        if (thread != 0) CloseHandle(thread);
        nint process = Interlocked.Exchange(ref _process, 0);
        if (process != 0) CloseHandle(process);
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int CreateProcessW(string applicationName, char* commandLine, nint processAttributes, nint threadAttributes, int inheritHandles, uint creationFlags, nint environment, string currentDirectory, StartupInfo* startupInfo, ProcessInformation* processInformation);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern uint ResumeThread(nint thread);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern int TerminateProcess(nint process, uint exitCode);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern int CloseHandle(nint handle);
}
