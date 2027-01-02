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

namespace BedrockBoot.MacOS.Models.Runtime;

// These are the only runtime paths linked into this test assembly. No production path provider,
// account store, installer or keychain implementation is loaded or invoked by the fixtures.
internal static class MacrockPaths
{
    internal const string XodusKeychainService = "test.bedrockboot.account.default";
    private static string? _testRoot;

    internal static void SetTestRoot(string root)
    {
        var fullPath = Path.GetFullPath(root);
        if (!Directory.Exists(fullPath) ||
            !string.Equals(Path.GetDirectoryName(fullPath), "/tmp", StringComparison.Ordinal) ||
            !Path.GetFileName(fullPath).StartsWith("bb-account-", StringComparison.Ordinal))
            throw new InvalidOperationException("The manager must be confined to a newly-created account-test fixture under /tmp.");
        _testRoot = fullPath;
    }

    internal static string RootDir => _testRoot ?? throw new InvalidOperationException("A test fixture must configure paths first.");
    internal static string XodusDir => Path.Combine(RootDir, "xodus");
    internal static string LogsDir => Path.Combine(RootDir, "logs");
    internal static string ManagedXodusSocket => Path.Combine(RootDir, "service.sock");
    internal static string XodusServiceBinary => Path.Combine(XodusDir, "fake-xodus-service");
    internal static string XodusCliBinary => Path.Combine(XodusDir, "unavailable-cli");
}

internal static class MacOSWineInstaller
{
    internal static string Sys32Dir => Path.Combine(MacrockPaths.RootDir, "unused-system32");
    internal static string XGameRuntimeFlavorPath => Path.Combine(MacrockPaths.RootDir, "unused-runtime-flavor");
    internal static bool IsMacrockXGameRuntimeInstalled => false;

    internal static Task DownloadAndInstallXodusAsync(Action<string>? onStatus, CancellationToken token) =>
        throw new InvalidOperationException("Installation and downloads are forbidden in account regression tests.");
}
