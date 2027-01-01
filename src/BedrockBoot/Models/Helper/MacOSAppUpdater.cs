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
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace BedrockBoot.Models.Helper;

internal sealed class MacOSUpdateException : IOException
{
    public string ResourceKey { get; }

    public MacOSUpdateException(string resourceKey, string message) : base(message)
    {
        ResourceKey = resourceKey;
    }
}

internal static class MacOSAppUpdater
{
    private const string BundleIdentifier = "top.roundstudio.bedrockboot";
    private const string RunnerResource = "BedrockBoot.MacOSUpdateRunner.sh";

    public static string? FindAppBundle(string executablePath)
    {
        if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath)) return null;
        var executable = new FileInfo(Path.GetFullPath(executablePath));
        var macos = executable.Directory;
        var contents = macos?.Parent;
        var bundle = contents?.Parent;
        if (macos?.Name != "MacOS" || contents?.Name != "Contents" || bundle == null ||
            !bundle.Name.EndsWith(".app", StringComparison.Ordinal) ||
            !File.Exists(Path.Combine(contents.FullName, "Info.plist"))) return null;
        // System aliases such as /var -> /private/var are valid outside the bundle.
        for (FileSystemInfo? entry = executable; entry != null && entry.FullName != bundle.Parent?.FullName;
             entry = entry is FileInfo file ? file.Directory : ((DirectoryInfo)entry).Parent)
            if ((entry.Attributes & FileAttributes.ReparsePoint) != 0) return null;
        return bundle.FullName;
    }

    public static async Task<PreparedUpdate> PrepareAsync(string executablePath, string dmgPath,
        string updateRoot, CancellationToken cancellationToken)
    {
        if (!OperatingSystem.IsMacOS()) throw new PlatformNotSupportedException();
        var target = FindAppBundle(executablePath);
        if (target == null || target.StartsWith("/Volumes/", StringComparison.Ordinal) ||
            target.Contains("/AppTranslocation/", StringComparison.Ordinal))
            throw new MacOSUpdateException("Task.Update.Mac.InstallFirst", "Install BedrockBoot.app in a writable folder before updating.");
        if (!File.Exists(dmgPath) || !dmgPath.EndsWith(".dmg", StringComparison.OrdinalIgnoreCase))
            throw new IOException("The macOS update payload is not a DMG.");
        await ValidateBundleAsync(target, cancellationToken);

        var id = Guid.NewGuid().ToString("N");
        var workspace = Path.Combine(Path.GetFullPath(updateRoot), "macos-" + id);
        Directory.CreateDirectory(workspace);
        var parent = Path.GetDirectoryName(target)!;
        var stage = Path.Combine(parent, $".BedrockBoot.update-{id}.app");
        var backup = Path.Combine(parent, $".BedrockBoot.backup-{id}.app");
        try
        {
            // Creating the actual destination staging directory also checks write permission.
            Directory.CreateDirectory(stage);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new MacOSUpdateException("Task.Update.Mac.NotWritable", ex.Message);
        }

        var prepared = new PreparedUpdate(target, stage, backup, workspace, id);
        var mount = Path.Combine(workspace, "mount");
        Directory.CreateDirectory(mount);
        var attached = false;
        try
        {
            // Only attempt to unmount this attempt's private mount point, including on attach failure.
            attached = true;
            await RunAsync("/usr/bin/hdiutil", cancellationToken, "attach", "-readonly", "-nobrowse",
                "-noautoopen", "-mountpoint", mount, dmgPath);
            var candidates = Directory.GetDirectories(mount, "*.app", SearchOption.TopDirectoryOnly);
            if (candidates.Length != 1) throw new IOException("The DMG must contain exactly one application bundle.");
            await ValidateBundleAsync(candidates[0], cancellationToken);
            await RunAsync("/usr/bin/ditto", cancellationToken, candidates[0], stage);
            await ValidateBundleAsync(stage, cancellationToken);
            await File.WriteAllTextAsync(Path.Combine(workspace, "target"), target, cancellationToken);
            using var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream(RunnerResource)
                ?? throw new IOException("The macOS updater resource is missing.");
            await using (var output = File.Create(Path.Combine(workspace, "runner.sh")))
                await resource.CopyToAsync(output, cancellationToken);
            return prepared;
        }
        catch
        {
            prepared.Dispose();
            throw;
        }
        finally
        {
            if (attached)
            {
                try
                {
                    await RunAsync("/usr/bin/hdiutil", CancellationToken.None, "detach", mount);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[MacOSAppUpdater] Unmount retry: {ex.Message}");
                    try { await RunAsync("/usr/bin/hdiutil", CancellationToken.None, "detach", "-force", mount); }
                    catch (Exception retry) { Console.WriteLine($"[MacOSAppUpdater] Unmount failed: {retry.Message}"); }
                }
            }
        }
    }

    private static async Task ValidateBundleAsync(string bundle, CancellationToken token)
    {
        if ((File.GetAttributes(bundle) & FileAttributes.ReparsePoint) != 0)
            throw new IOException("An update bundle cannot be a symbolic link.");
        var plist = await RunAsync("/usr/bin/plutil", token, "-convert", "xml1", "-o", "-",
            Path.Combine(bundle, "Contents", "Info.plist"));
        var entries = XDocument.Parse(plist).Root?.Element("dict")?.Elements().ToArray()
            ?? throw new IOException("The application bundle has no property dictionary.");
        string? Value(string name)
        {
            for (var i = 0; i + 1 < entries.Length; i++)
                if (entries[i].Name == "key" && entries[i].Value == name) return entries[i + 1].Value;
            return null;
        }
        if (Value("CFBundleIdentifier") != BundleIdentifier || Value("CFBundleExecutable") != "BedrockBoot")
            throw new IOException("The application bundle identity does not match BedrockBoot.");
        var executable = Path.Combine(bundle, "Contents", "MacOS", "BedrockBoot");
        if (FindAppBundle(executable) != Path.GetFullPath(bundle))
            throw new IOException("The application bundle executable is missing or linked outside its bundle.");
        await VerifyArchitectureAsync(executable, token);
        await RunAsync("/usr/bin/codesign", token, "--verify", "--deep", "--strict", bundle);
    }

    internal static async Task VerifyArchitectureAsync(string executable, CancellationToken token)
    {
        var architecture = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.Arm64 => "arm64",
            Architecture.X64 => "x86_64",
            _ => throw new PlatformNotSupportedException("Unsupported macOS process architecture.")
        };
        // -verify_arch consumes all following arguments as architecture names.
        await RunAsync("/usr/bin/lipo", token, executable, "-verify_arch", architecture);
    }

    private static async Task<string> RunAsync(string fileName, CancellationToken token, params string[] args)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(2));
        var info = new ProcessStartInfo(fileName)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = "/"
        };
        foreach (var arg in args) info.ArgumentList.Add(arg);
        using var process = Process.Start(info) ?? throw new IOException($"Could not start {fileName}.");
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch
        {
            try { process.Kill(true); } catch (InvalidOperationException) { }
            throw;
        }
        var output = await stdout;
        var error = await stderr;
        if (process.ExitCode != 0) throw new IOException($"{Path.GetFileName(fileName)} ({process.ExitCode}): {error}");
        return output;
    }

    // Called only once the replacement's main window has opened, never from helper argument parsing.
    public static void AcknowledgeStartup(string[] args, string executablePath)
    {
        if (!OperatingSystem.IsMacOS() || args.Length != 3 || args[0] != "--mac-update-complete") return;
        try
        {
            var workspace = Path.GetFullPath(args[1]);
            var id = args[2];
            if (!Guid.TryParseExact(id, "N", out _) || Path.GetFileName(workspace) != "macos-" + id ||
                (File.GetAttributes(workspace) & FileAttributes.ReparsePoint) != 0) return;
            var target = File.ReadAllText(Path.Combine(workspace, "target"));
            if (FindAppBundle(executablePath) != target) return;
            File.WriteAllText(Path.Combine(workspace, "startup.ok"), id);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[MacOSAppUpdater] Could not acknowledge startup: {ex}");
        }
    }

    internal sealed class PreparedUpdate : IDisposable
    {
        private readonly string _target;
        private readonly string _stage;
        private readonly string _backup;
        private readonly string _workspace;
        private readonly string _id;
        private bool _handedOff;

        public PreparedUpdate(string target, string stage, string backup, string workspace, string id)
        {
            _target = target;
            _stage = stage;
            _backup = backup;
            _workspace = workspace;
            _id = id;
        }

        public async Task StartAsync(CancellationToken token, Action? commitHandoff = null)
        {
            var info = new ProcessStartInfo("/bin/bash") { UseShellExecute = false, WorkingDirectory = "/" };
            foreach (var argument in new[] { Path.Combine(_workspace, "runner.sh"), _target, _stage, _backup,
                         Environment.ProcessId.ToString(), _workspace, _id }) info.ArgumentList.Add(argument);
            using var helper = Process.Start(info) ?? throw new IOException("Could not start the macOS update helper.");
            try
            {
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                deadline.CancelAfter(TimeSpan.FromSeconds(15));
                var ready = Path.Combine(_workspace, "ready");
                while (!File.Exists(ready) || await File.ReadAllTextAsync(ready, deadline.Token) != _id)
                {
                    if (helper.HasExited) throw new IOException("The macOS update helper exited before handoff.");
                    await Task.Delay(100, deadline.Token);
                }
                deadline.Token.ThrowIfCancellationRequested();
                commitHandoff?.Invoke();
                // Once committed, cancellation may not strand an installer that already has permission to run.
                await File.WriteAllTextAsync(Path.Combine(_workspace, "proceed"), _id, CancellationToken.None);
                _handedOff = true;
            }
            catch
            {
                try { if (!helper.HasExited) helper.Kill(true); } catch (InvalidOperationException) { }
                throw;
            }
        }

        public void Dispose()
        {
            if (_handedOff) return;
            // Never recursively delete a caller-supplied target or shared update directory.
            if (Path.GetFileName(_stage) != $".BedrockBoot.update-{_id}.app") return;
            try
            {
                if (Directory.Exists(_stage) && (File.GetAttributes(_stage) & FileAttributes.ReparsePoint) == 0)
                    Directory.Delete(_stage, true);
            }
            catch (Exception ex) { Console.WriteLine($"[MacOSAppUpdater] Staging cleanup failed: {ex}"); }
        }
    }
}
