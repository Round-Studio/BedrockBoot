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

using System.Text.Json.Nodes;
using BedrockBoot.MacOS.Models.Game;
using BedrockBoot.Standard.Entity.Game;
using BedrockBoot.Standard.Enum.Type;
using SkiaSharp;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public sealed class WineGameDockIconTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateDirectory(
        Path.Combine(AppContext.BaseDirectory, $"bb-game-icon-{Guid.NewGuid():N}"));

    private string Exe => Path.Combine(_root.FullName, "Minecraft.Windows.exe");
    private string Backup => WineGameDockIcon.BackupPath(Exe);

    public void Dispose() => _root.Delete(recursive: true);

    [Fact]
    public void AppliesOnlyIconPayloadsAndRepeatedLaunchDoesNotAddPadding()
    {
        var original = WineIconTestPe.Create();
        File.WriteAllBytes(Exe, original);
        IReadOnlyList<WineIconResources.Slot> slots;
        using (var file = File.OpenRead(Exe)) slots = WineIconResources.Read(file);

        var image = Image(SKColors.LimeGreen);
        Assert.True(WineGameDockIcon.Apply(Exe, image, pixelArt: true));
        var styled = File.ReadAllBytes(Exe);
        Assert.NotEqual(original, styled);
        Assert.Equal(original.Length, styled.Length);
        for (var i = 0; i < original.Length; i++)
            if (!slots.Any(slot => i >= slot.Offset && i < slot.Offset + slot.Data.Length))
                Assert.Equal(original[i], styled[i]);

        var backup = File.ReadAllBytes(Backup);
        Assert.False(WineGameDockIcon.Apply(Exe, image, pixelArt: true));
        Assert.Equal(styled, File.ReadAllBytes(Exe));
        Assert.Equal(backup, File.ReadAllBytes(Backup));
    }

    [Fact]
    public void IconChangesKeepTheOriginalAndCanBeRestoredExactly()
    {
        var original = WineIconTestPe.Create();
        File.WriteAllBytes(Exe, original);
        Assert.True(WineGameDockIcon.Apply(Exe, Image(SKColors.Blue), false));
        var first = File.ReadAllBytes(Exe);
        var savedOriginal = ReadOriginal();
        Assert.True(WineGameDockIcon.Apply(Exe, Image(SKColors.Red), false));
        Assert.NotEqual(first, File.ReadAllBytes(Exe));
        Assert.Equal(savedOriginal, ReadOriginal());
        Assert.True(WineGameDockIcon.Restore(Exe));
        Assert.Equal(original, File.ReadAllBytes(Exe));
        Assert.False(WineGameDockIcon.Restore(Exe));
        Assert.True(WineGameDockIcon.Apply(Exe, Image(SKColors.Red), false));
    }

    [Fact]
    public void InvalidImageDoesNotWriteTheExeOrBackup()
    {
        var original = WineIconTestPe.Create();
        File.WriteAllBytes(Exe, original);
        Assert.Throws<InvalidDataException>(() => WineGameDockIcon.Apply(Exe, [1, 2, 3], false));
        Assert.Equal(original, File.ReadAllBytes(Exe));
        Assert.False(File.Exists(Backup));
    }

    [Fact]
    public void ReplacedExecutableIsNotRestoredUsingAnOlderBackup()
    {
        File.WriteAllBytes(Exe, WineIconTestPe.Create());
        WineGameDockIcon.Apply(Exe, Image(SKColors.Blue), false);
        var changed = File.ReadAllBytes(Exe);
        changed[^1] ^= 1;
        File.WriteAllBytes(Exe, changed);
        Assert.Throws<InvalidDataException>(() => WineGameDockIcon.Restore(Exe));
        Assert.Throws<InvalidDataException>(() => WineGameDockIcon.Apply(Exe, Image(SKColors.Red), false));
        Assert.Equal(changed, File.ReadAllBytes(Exe));
    }

    [Fact]
    public void CorruptedOriginalBackupIsNotUsedForRestore()
    {
        File.WriteAllBytes(Exe, WineIconTestPe.Create());
        WineGameDockIcon.Apply(Exe, Image(SKColors.Blue), false);
        var patched = File.ReadAllBytes(Exe);
        var backup = JsonNode.Parse(File.ReadAllText(Backup))!;
        var data = Convert.FromBase64String(backup["Slots"]![0]!["Original"]!.GetValue<string>());
        data[40] ^= 1;
        backup["Slots"]![0]!["Original"] = Convert.ToBase64String(data);
        File.WriteAllText(Backup, backup.ToJsonString());
        Assert.Throws<InvalidDataException>(() => WineGameDockIcon.Restore(Exe));
        Assert.Equal(patched, File.ReadAllBytes(Exe));
    }

    [Fact]
    public void InterruptedIconWriteCanBeRecoveredFromTheRecordedTransition()
    {
        var original = WineIconTestPe.Create();
        File.WriteAllBytes(Exe, original);
        WineGameDockIcon.Apply(Exe, Image(SKColors.Blue), false);
        var partial = File.ReadAllBytes(Exe);
        using (var stream = File.OpenRead(Exe))
        {
            var slot = WineIconResources.Read(stream)[0];
            var half = slot.Data.Length / 2;
            original.AsSpan((int)slot.Offset, half).CopyTo(partial.AsSpan((int)slot.Offset, half));
        }
        File.WriteAllBytes(Exe, partial);
        Assert.True(WineGameDockIcon.Restore(Exe));
        Assert.Equal(original, File.ReadAllBytes(Exe));
    }

    [Fact]
    public void LinkedExecutableIsNotFollowed()
    {
        var original = WineIconTestPe.Create();
        var target = Path.Combine(_root.FullName, "original.exe");
        File.WriteAllBytes(target, original);
        File.CreateSymbolicLink(Exe, target);
        Assert.Throws<IOException>(() => WineGameDockIcon.Apply(Exe, Image(SKColors.Blue), false));
        Assert.Equal(original, File.ReadAllBytes(target));
        Assert.False(File.Exists(Backup));
    }

    [Fact]
    public void ReadOnlyOrLockedExeIsNotModified()
    {
        var original = WineIconTestPe.Create();
        File.WriteAllBytes(Exe, original);
        File.SetAttributes(Exe, File.GetAttributes(Exe) | FileAttributes.ReadOnly);
        try
        {
            Assert.Throws<IOException>(() => WineGameDockIcon.Apply(Exe, Image(SKColors.Blue), false));
        }
        finally
        {
            File.SetAttributes(Exe, File.GetAttributes(Exe) & ~FileAttributes.ReadOnly);
        }
        using (var held = new FileStream(Exe, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Throws<IOException>(() => WineGameDockIcon.Apply(Exe, Image(SKColors.Blue), false));
        Assert.Equal(original, File.ReadAllBytes(Exe));
        Assert.False(File.Exists(Backup));
    }

    [Fact]
    public void BestEffortWrapperReportsFailureInsteadOfBlockingTheLaunch()
    {
        File.WriteAllText(Exe, "not an executable");
        var source = Path.Combine(_root.FullName, "icon.png");
        File.WriteAllBytes(source, Image(SKColors.Green));
        var instance = new VersionConfig
        {
            VersionPath = _root.FullName,
            Info = new VersionConfig.VersionInfo
            {
                GameIconType = GameIconType.Customization,
                GameIconPath = source
            }
        };
        var messages = new List<string>();
        WineGameDockIcon.TryApply(Exe, instance, messages.Add);
        Assert.Single(messages);
        Assert.Contains("Dock", messages[0]);
        Assert.Equal("not an executable", File.ReadAllText(Exe));
    }

    private byte[] ReadOriginal() => Convert.FromBase64String(
        JsonNode.Parse(File.ReadAllText(Backup))!["Slots"]![0]!["Original"]!.GetValue<string>());

    private static byte[] Image(SKColor color)
    {
        using var bitmap = new SKBitmap(16, 16);
        bitmap.Erase(color);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
