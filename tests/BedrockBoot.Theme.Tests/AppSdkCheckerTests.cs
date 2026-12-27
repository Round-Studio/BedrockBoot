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

#if WINDOWS
using Windows.ApplicationModel;
using BedrockBoot.Windows.Models.Helper.Gdk;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class AppSdkCheckerTests
{
    [Theory]
    [InlineData(7999, 9999, 9999, 0, false)]
    [InlineData(8000, 769, 9999, 0, false)]
    [InlineData(8000, 770, 946, 65535, false)]
    [InlineData(8000, 770, 947, 0, true)]
    [InlineData(8000, 770, 947, 1, true)]
    [InlineData(8000, 1000, 0, 0, true)]
    public void ChecksMinimumPackageVersion(ushort major, ushort minor, ushort build, ushort revision, bool expected)
    {
        var version = new PackageVersion { Major = major, Minor = minor, Build = build, Revision = revision };
        Assert.Equal(expected, AppSdkChecker.MeetsMinimumVersion(version));
    }
}
#endif
