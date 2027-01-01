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

using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using BedrockBoot.Models.Helper;

namespace BedrockBoot.Update.Tests;

internal static class Program
{
    private static async Task<int> Main()
    {
        var tests = new List<(string Name, Func<Task> Run)>
        {
            ("Release assets match the exact platform and Mac architecture", RunSync(TestAssetSelection)),
            ("Actions artifacts reject other platforms, Mac architectures and expired entries", RunSync(TestArtifactSelection)),
            ("FindAppBundle accepts canonical bundles with spaces", RunSync(TestValidBundles)),
            ("FindAppBundle rejects non-bundled and malformed paths", RunSync(TestInvalidBundles))
        };
        if (OperatingSystem.IsMacOS())
        {
            tests.Add(("macOS lipo verifies native executable paths with spaces", TestNativeArchitectureAsync));
            tests.Add(("macOS runner replaces a fake bundle with spaces and acknowledges startup", () => TestRunnerAsync(false)));
            tests.Add(("macOS runner restores the old fake bundle when the new launcher fails", () => TestRunnerAsync(true)));
        }
        else
        {
            Console.WriteLine("SKIP 3 macOS native architecture and fake-bundle integration tests (requires macOS).");
        }

        var failed = 0;
        foreach (var (name, run) in tests)
        {
            try
            {
                await run();
                Console.WriteLine($"PASS {name}");
            }
            catch (Exception ex)
            {
                failed++;
                Console.Error.WriteLine($"FAIL {name}\n{ex}");
            }
        }

        Console.WriteLine($"{tests.Count - failed}/{tests.Count} test groups passed.");
        return failed == 0 ? 0 : 1;
    }

    private static Func<Task> RunSync(Action action) => () =>
    {
        action();
        return Task.CompletedTask;
    };

    private static readonly (OSPlatform Platform, Architecture Architecture, string Asset, string Artifact)[] Packages =
    [
        (OSPlatform.Windows, Architecture.X64, "BedrockBoot-x86_64-win.exe", "windows-artifact"),
        (OSPlatform.Linux, Architecture.X64, "BedrockBoot-x86_64-linux.AppImage", "linux-artifact"),
        (OSPlatform.OSX, Architecture.X64, "BedrockBoot-x86_64-macos.dmg", "macos-osx-x64-artifact"),
        (OSPlatform.OSX, Architecture.Arm64, "BedrockBoot-arm64-macos.dmg", "macos-osx-arm64-artifact")
    ];

    private static void TestAssetSelection()
    {
        foreach (var package in Packages)
        {
            Equal(package.Asset, LauncherUpdatePackage.GetAssetName(package.Platform, package.Architecture));
            foreach (var candidate in Packages)
                Equal(candidate.Asset == package.Asset,
                    LauncherUpdatePackage.MatchesAsset(candidate.Asset, package.Platform, package.Architecture));
            foreach (var invalid in new[] { "", "unrelated.zip", package.Asset + ".bak", "prefix-" + package.Asset })
                Check(!LauncherUpdatePackage.MatchesAsset(invalid, package.Platform, package.Architecture),
                    $"Unexpected match for {invalid} on {package.Platform}/{package.Architecture}.");
        }

        // Preserve the existing Windows/Linux x64 fallback; Mac packages are architecture-specific.
        foreach (var package in Packages.Where(package => package.Platform != OSPlatform.OSX))
            foreach (var architecture in new[] { Architecture.X64, Architecture.Arm64 })
                Equal(package.Asset, LauncherUpdatePackage.GetAssetName(package.Platform, architecture));

        foreach (var (platform, architecture) in UnsupportedPlatforms())
            foreach (var package in Packages)
                Check(!LauncherUpdatePackage.MatchesAsset(package.Asset, platform, architecture),
                    $"Unsupported {platform}/{architecture} accepted {package.Asset}.");
    }

    private static void TestArtifactSelection()
    {
        foreach (var package in Packages)
        {
            Equal(package.Artifact, LauncherUpdatePackage.GetArtifactName(package.Platform, package.Architecture));
            foreach (var candidate in Packages)
            {
                Equal(candidate.Artifact == package.Artifact,
                    LauncherUpdatePackage.MatchesArtifact(candidate.Artifact, false, package.Platform, package.Architecture));
                Check(!LauncherUpdatePackage.MatchesArtifact(candidate.Artifact, true, package.Platform, package.Architecture),
                    $"Expired artifact {candidate.Artifact} was accepted.");
            }
            foreach (var invalid in new[] { "", "macos-artifact", "other-artifact", package.Artifact + "-old" })
                Check(!LauncherUpdatePackage.MatchesArtifact(invalid, false, package.Platform, package.Architecture),
                    $"Unexpected artifact match for {invalid}.");
        }

        foreach (var package in Packages.Where(package => package.Platform != OSPlatform.OSX))
            foreach (var architecture in new[] { Architecture.X64, Architecture.Arm64 })
                Equal(package.Artifact, LauncherUpdatePackage.GetArtifactName(package.Platform, architecture));

        foreach (var (platform, architecture) in UnsupportedPlatforms())
            foreach (var package in Packages)
                Check(!LauncherUpdatePackage.MatchesArtifact(package.Artifact, false, platform, architecture),
                    $"Unsupported {platform}/{architecture} accepted {package.Artifact}.");
    }

    private static IEnumerable<(OSPlatform, Architecture)> UnsupportedPlatforms()
    {
        yield return (OSPlatform.OSX, Architecture.X86);
        yield return (OSPlatform.OSX, Architecture.Arm);
        yield return (OSPlatform.FreeBSD, Architecture.X64);
    }

    private static void TestValidBundles()
    {
        using var fixture = new TemporaryFixture();
        var app = Path.Combine(fixture.Root, "Applications with spaces", "Bedrock Boot.app");
        var executable = CreateBundle(app, "exit 0\n");
        Equal(app, MacOSAppUpdater.FindAppBundle(executable));

        var nestedApp = Path.Combine(fixture.Root, "Outer.app", "Nested directory", "Inner.app");
        Equal(nestedApp, MacOSAppUpdater.FindAppBundle(CreateBundle(nestedApp, "exit 0\n")));
    }

    private static void TestInvalidBundles()
    {
        using var fixture = new TemporaryFixture();
        var looseExecutable = Path.Combine(fixture.Root, "publish output", "BedrockBoot");
        Directory.CreateDirectory(Path.GetDirectoryName(looseExecutable)!);
        File.WriteAllText(looseExecutable, "not an app bundle");
        Equal<string?>(null, MacOSAppUpdater.FindAppBundle(looseExecutable));
        Equal<string?>(null, MacOSAppUpdater.FindAppBundle(Path.Combine(fixture.Root, "missing", "BedrockBoot")));

        var missingPlist = Path.Combine(fixture.Root, "Missing plist.app");
        var missingPlistExecutable = CreateBundle(missingPlist, "exit 0\n");
        File.Delete(Path.Combine(missingPlist, "Contents", "Info.plist"));
        Equal<string?>(null, MacOSAppUpdater.FindAppBundle(missingPlistExecutable));

        var missingExecutableApp = Path.Combine(fixture.Root, "Missing executable.app");
        var missingExecutable = CreateBundle(missingExecutableApp, "exit 0\n");
        File.Delete(missingExecutable);
        Equal<string?>(null, MacOSAppUpdater.FindAppBundle(missingExecutable));
        Equal<string?>(null, MacOSAppUpdater.FindAppBundle(missingExecutableApp));

        var wrongNesting = Path.Combine(fixture.Root, "Wrong nesting.app");
        CreateBundle(wrongNesting, "exit 0\n");
        var misplacedExecutable = Path.Combine(wrongNesting, "Contents", "BedrockBoot");
        File.WriteAllText(misplacedExecutable, "not in MacOS directory");
        Equal<string?>(null, MacOSAppUpdater.FindAppBundle(misplacedExecutable));
        Equal<string?>(null, MacOSAppUpdater.FindAppBundle(CreateBundle(
            Path.Combine(fixture.Root, "Not really.app.backup"), "exit 0\n")));

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
        {
            var realApp = Path.Combine(fixture.Root, "Real.app");
            CreateBundle(realApp, "exit 0\n");
            var alias = Path.Combine(fixture.Root, "Alias.app");
            Directory.CreateSymbolicLink(alias, realApp);
            Equal<string?>(null, MacOSAppUpdater.FindAppBundle(Path.Combine(alias, "Contents", "MacOS", "BedrockBoot")));
        }
    }

    private static async Task TestNativeArchitectureAsync()
    {
        using var fixture = new TemporaryFixture();
        var executable = Path.Combine(fixture.Root, "Native executable with spaces");
        File.Copy(Environment.ProcessPath ?? throw new InvalidOperationException("Missing test apphost."), executable);
        await MacOSAppUpdater.VerifyArchitectureAsync(executable, CancellationToken.None);

        var invalid = Path.Combine(fixture.Root, "Not a Mach-O executable");
        File.WriteAllText(invalid, "This is not a native binary.");
        try
        {
            await MacOSAppUpdater.VerifyArchitectureAsync(invalid, CancellationToken.None);
            throw new InvalidOperationException("lipo accepted an invalid executable.");
        }
        catch (IOException)
        {
            // A successful process invocation must still reject a malformed native payload.
        }
    }

    private static async Task TestRunnerAsync(bool failNewLauncher)
    {
        if (!OperatingSystem.IsMacOS())
        {
            Console.WriteLine("SKIP runner integration requires macOS; no real application is launched on any platform.");
            return;
        }

        using var fixture = new TemporaryFixture();
        var token = Guid.NewGuid().ToString("N");
        var applications = Path.Combine(fixture.Root, "Applications with spaces");
        var target = Path.Combine(applications, "Bedrock Boot.app");
        var stage = Path.Combine(applications, $".BedrockBoot.update-{token}.app");
        var backup = Path.Combine(applications, $".BedrockBoot.backup-{token}.app");
        var workspace = Path.Combine(fixture.Root, "Work area with spaces", $"macos-{token}");
        Directory.CreateDirectory(workspace);
        File.WriteAllText(Path.Combine(workspace, "target"), target);
        var recoveryMarker = Path.Combine(fixture.Root, "old launcher restarted.txt");
        CreateBundle(target, $"[ \"$#\" -eq 0 ] || exit 3\nprintf '%s' 'old launcher recovered' > {ShellQuote(recoveryMarker)}\n");
        File.WriteAllText(Path.Combine(target, "old-version.txt"), "old");
        CreateBundle(stage, failNewLauncher
            ? "exit 1\n"
            : "[ \"$1\" = '--mac-update-complete' ] || exit 2\nprintf '%s' \"$3\" > \"$2/startup.ok\"\n/bin/sleep 1\n");
        File.WriteAllText(Path.Combine(stage, "new-version.txt"), "new");

        var runnerScript = Path.Combine(fixture.Root, "runner script.sh");
        using (var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream("BedrockBoot.MacOSUpdateRunner.sh")
               ?? throw new InvalidOperationException("Embedded production updater script is missing."))
        await using (var destination = File.Create(runnerScript))
            await resource.CopyToAsync(destination);

        using var fakeParent = StartProcess("/bin/sleep", "1");
        var parentExit = fakeParent.WaitForExitAsync();
        using var runner = StartProcess("/bin/bash", runnerScript, target, stage, backup,
            fakeParent.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), workspace, token);
        var output = runner.StandardOutput.ReadToEndAsync();
        var error = runner.StandardError.ReadToEndAsync();
        try
        {
            await WaitUntilAsync(() => File.Exists(Path.Combine(workspace, "ready")) &&
                                       File.ReadAllText(Path.Combine(workspace, "ready")) == token,
                runner, TimeSpan.FromSeconds(15));
            Check(File.Exists(Path.Combine(target, "old-version.txt")) && Directory.Exists(stage) && !Directory.Exists(backup),
                "Runner changed the installed bundle before the proceed handshake.");
            File.WriteAllText(Path.Combine(workspace, "proceed"), token);
            await parentExit.WaitAsync(TimeSpan.FromSeconds(5));
            await runner.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(25));

            var result = File.ReadAllText(Path.Combine(workspace, "result")).Trim();
            Equal(failNewLauncher ? "failure" : "success", result);
            if (failNewLauncher)
            {
                Check(File.Exists(Path.Combine(target, "old-version.txt")), "Old bundle was not restored.");
                Check(!File.Exists(Path.Combine(target, "new-version.txt")), "Failed new bundle remains installed.");
                Check(!Directory.Exists(backup), "Backup was not moved back during rollback.");
                await WaitUntilAsync(() => File.Exists(recoveryMarker), null, TimeSpan.FromSeconds(5));
            }
            else
            {
                Equal(0, runner.ExitCode);
                Check(File.Exists(Path.Combine(target, "new-version.txt")), "Updated bundle was not installed.");
                Check(!File.Exists(Path.Combine(target, "old-version.txt")), "Old bundle content remains after replacement.");
                Equal(token, File.ReadAllText(Path.Combine(workspace, "startup.ok")).Trim());
                Check(!File.Exists(recoveryMarker), "Old bundle was incorrectly relaunched after success.");
                Check(!Directory.Exists(stage) && !Directory.Exists(backup), "Successful update retained stage or backup bundle.");
            }
        }
        catch (Exception ex)
        {
            StopOwnedProcess(runner);
            var log = Path.Combine(workspace, "updater.log");
            throw new InvalidOperationException(
                $"Fake-bundle runner failed. stdout: {await output}\nstderr: {await error}\nlog: {(File.Exists(log) ? File.ReadAllText(log) : "<missing>")}", ex);
        }
        finally
        {
            StopOwnedProcess(runner);
            StopOwnedProcess(fakeParent);
        }
    }

    private static string CreateBundle(string app, string script)
    {
        var executable = Path.Combine(app, "Contents", "MacOS", "BedrockBoot");
        Directory.CreateDirectory(Path.GetDirectoryName(executable)!);
        File.WriteAllText(Path.Combine(app, "Contents", "Info.plist"),
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><plist version=\"1.0\"><dict>" +
            "<key>CFBundleIdentifier</key><string>test.bedrockboot.fake</string>" +
            "<key>CFBundleExecutable</key><string>BedrockBoot</string></dict></plist>");
        File.WriteAllText(executable, "#!/bin/sh\n" + script);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(executable, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return executable;
    }

    private static Process StartProcess(string executable, params string[] arguments)
    {
        var start = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        return Process.Start(start) ?? throw new InvalidOperationException($"Could not start fixture process {executable}.");
    }

    private static async Task WaitUntilAsync(Func<bool> condition, Process? runner, TimeSpan timeout)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (runner?.HasExited == true)
                throw new InvalidOperationException($"Fixture runner exited early with code {runner.ExitCode}.");
            if (timer.Elapsed >= timeout)
                throw new TimeoutException("Timed out waiting for the fake-bundle updater handshake.");
            await Task.Delay(50);
        }
    }

    private static void StopOwnedProcess(Process process)
    {
        if (process.HasExited) return;
        process.Kill(entireProcessTree: true);
        process.WaitForExit();
    }

    private static string ShellQuote(string text) => "'" + text.Replace("'", "'\"'\"'") + "'";

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static void Equal<T>(T expected, T actual) =>
        Check(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected <{expected}>, got <{actual}>.");

    private sealed class TemporaryFixture : IDisposable
    {
        public string Root { get; } = Path.Combine(Path.GetTempPath(), "BedrockBoot.Update.Tests-" + Guid.NewGuid().ToString("N"));

        public TemporaryFixture()
        {
            Directory.CreateDirectory(Root);
            if (!OperatingSystem.IsMacOS()) return;
            // macOS /var is an OS alias; use the physical temp path before testing explicit symlinks.
            var start = new ProcessStartInfo("/bin/pwd")
            {
                WorkingDirectory = Root,
                UseShellExecute = false,
                RedirectStandardOutput = true
            };
            start.ArgumentList.Add("-P");
            using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not resolve fixture root.");
            var physicalRoot = process.StandardOutput.ReadToEnd().TrimEnd('\r', '\n');
            process.WaitForExit();
            Check(process.ExitCode == 0 && Path.IsPathFullyQualified(physicalRoot), "Could not resolve physical fixture root.");
            Root = physicalRoot;
        }

        public void Dispose()
        {
            // Root is constructed here, never supplied by an argument or another process.
            if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true);
        }
    }
}
