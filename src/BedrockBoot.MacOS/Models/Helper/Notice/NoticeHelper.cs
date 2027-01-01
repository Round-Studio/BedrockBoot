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
using Avalonia.Platform;
using BedrockBoot.MacOS.Models.Runtime;
using BedrockBoot.Standard.Interface.Platform;

namespace BedrockBoot.MacOS.Models.Helper.Notice;

public class NoticeHelper : INoticeService
{
    private static readonly object HelperLock = new();
    private const string HelperVersion = "1";

    public static void SentNotice(string title, string message)
    {
        try
        {
            var helperApp = EnsureNotifyHelperApp();
            if (!string.IsNullOrEmpty(helperApp))
            {
                var psi = new ProcessStartInfo
                {
                    FileName = "/usr/bin/open",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true
                };
                psi.ArgumentList.Add("-g");
                psi.ArgumentList.Add("-n");
                psi.ArgumentList.Add("-a");
                psi.ArgumentList.Add(helperApp);
                psi.ArgumentList.Add("--args");
                psi.ArgumentList.Add(title ?? string.Empty);
                psi.ArgumentList.Add(message ?? string.Empty);
                using var proc = Process.Start(psi);
                return;
            }

            SendViaOsascript(title, message);
        }
        catch (Exception ex)
        {
            Console.WriteLine($@"[macOS Notice] {title}: {message} (fallback: {ex.Message})");
        }
    }

    private static string? EnsureNotifyHelperApp()
    {
        lock (HelperLock)
        {
            var helperApp = Path.Combine(MacrockPaths.RootDir, "BedrockBootNotify.app");
            var marker = Path.Combine(helperApp, "Contents", "Resources", ".bb-notify-version");
            var icnsPath = Path.Combine(helperApp, "Contents", "Resources", "applet.icns");
            if (Directory.Exists(helperApp) && File.Exists(icnsPath) &&
                File.Exists(marker) && File.ReadAllText(marker).Trim() == HelperVersion)
            {
                return helperApp;
            }

            Directory.CreateDirectory(MacrockPaths.RootDir);
            if (Directory.Exists(helperApp))
                Directory.Delete(helperApp, recursive: true);

            RunQuiet("/usr/bin/osacompile", [
                "-o", helperApp,
                "-e", "on run argv",
                "-e", "if (count of argv) >= 2 then display notification (item 2 of argv) with title (item 1 of argv)",
                "-e", "end run"
            ]);

            if (!Directory.Exists(helperApp))
                return null;

            var resourcesDir = Path.Combine(helperApp, "Contents", "Resources");
            Directory.CreateDirectory(resourcesDir);
            TryWriteIconIcns(icnsPath);

            var plist = Path.Combine(helperApp, "Contents", "Info.plist");
            if (File.Exists(plist))
            {
                SetPlist(plist, "CFBundleIdentifier", "string", "com.roundstudio.bedrockboot.notify");
                SetPlist(plist, "CFBundleName", "string", "BedrockBoot");
                SetPlist(plist, "CFBundleDisplayName", "string", "BedrockBoot");
                SetPlist(plist, "LSUIElement", "bool", "true");
            }

            File.WriteAllText(marker, HelperVersion);
            RunQuiet("/usr/bin/codesign", ["--force", "--deep", "--sign", "-", helperApp]);
            return helperApp;
        }
    }

    private static void TryWriteIconIcns(string targetIcnsPath)
    {
        // Prefer prebuilt icns from app bundle if running inside BedrockBoot.app
        var bundleIcns = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "BedrockBoot.icns"));
        if (File.Exists(bundleIcns))
        {
            File.Copy(bundleIcns, targetIcnsPath, overwrite: true);
            return;
        }

        // Fallback: generate .icns from embedded BB 512x PNG via sips + iconutil
        var tempRoot = Path.Combine(MacrockPaths.RootDir, ".tmp_notify_icon");
        var iconset = Path.Combine(tempRoot, "BedrockBoot.iconset");
        try
        {
            if (Directory.Exists(tempRoot))
                Directory.Delete(tempRoot, recursive: true);
            Directory.CreateDirectory(iconset);

            var srcPng = Path.Combine(tempRoot, "icon.png");
            using (var src = AssetLoader.Open(new Uri("avares://BedrockBoot/Assets/Icon/BedrockBoot.Icon.512x.png")))
            using (var dst = File.Create(srcPng))
            {
                src.CopyTo(dst);
            }

            foreach (var size in new[] { 16, 32, 128, 256, 512 })
            {
                RunQuiet("/usr/bin/sips", ["-z", size.ToString(), size.ToString(), srcPng, "--out",
                    Path.Combine(iconset, $"icon_{size}x{size}.png")]);
                var size2 = size * 2;
                if (size2 <= 512)
                {
                    RunQuiet("/usr/bin/sips", ["-z", size2.ToString(), size2.ToString(), srcPng, "--out",
                        Path.Combine(iconset, $"icon_{size}x{size}@2x.png")]);
                }
            }

            RunQuiet("/usr/bin/iconutil", ["-c", "icns", iconset, "-o", targetIcnsPath]);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[macOS Notice] 生成通知图标失败: {ex.Message}");
        }
        finally
        {
            try
            {
                if (Directory.Exists(tempRoot))
                    Directory.Delete(tempRoot, recursive: true);
            }
            catch { /* ignore */ }
        }
    }

    private static void SetPlist(string plistPath, string key, string type, string value)
    {
        if (RunQuiet("/usr/libexec/PlistBuddy", ["-c", $"Set :{key} {value}", plistPath]) != 0)
            RunQuiet("/usr/libexec/PlistBuddy", ["-c", $"Add :{key} {type} {value}", plistPath]);
    }

    private static int RunQuiet(string fileName, string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo
            {
                FileName = fileName,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };
            foreach (var arg in args)
                psi.ArgumentList.Add(arg);

            using var proc = Process.Start(psi);
            if (proc == null) return -1;
            proc.StandardOutput.BaseStream.CopyTo(Stream.Null);
            proc.StandardError.BaseStream.CopyTo(Stream.Null);
            proc.WaitForExit(10000);
            return proc.ExitCode;
        }
        catch
        {
            return -1;
        }
    }

    private static void SendViaOsascript(string title, string message)
    {
        var script = $"display notification \"{EscapeAppleScript(message)}\" with title \"{EscapeAppleScript(title)}\"";
        var psi = new ProcessStartInfo
        {
            FileName = "/usr/bin/osascript",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-e");
        psi.ArgumentList.Add(script);
        using var proc = Process.Start(psi);
    }

    private static string EscapeAppleScript(string text) =>
        (text ?? string.Empty)
            .Replace("\\", "\\\\")
            .Replace("\"", "\\\"")
            .Replace("\r", " ")
            .Replace("\n", " ");

    void INoticeService.SentNotice(string title, string message) => SentNotice(title, message);
}
