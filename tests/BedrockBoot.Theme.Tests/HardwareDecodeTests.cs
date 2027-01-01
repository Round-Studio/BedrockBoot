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

using System.Runtime.InteropServices;
using System.Text.Json;
using BedrockBoot.Standard.Entity;
using Xunit;

namespace BedrockBoot.Theme.Tests;

public class HardwareDecodeTests
{
    [Fact]
    public void NewAndExistingSettingsRespectTheNativeInstaller()
    {
        var supported = !OperatingSystem.IsMacOS() || RuntimeInformation.ProcessArchitecture != Architecture.Arm64;
        Assert.Equal(supported, new ConfigEntry().IsUseHardwareDecode);

        var settings = JsonSerializer.Deserialize<ConfigEntry>("""{"isUseHardwareDecode":true}""")!;
        Assert.Equal(supported, settings.IsUseHardwareDecode);
        settings.IsUseHardwareDecode = false;
        Assert.False(settings.IsUseHardwareDecode);
        settings.IsUseHardwareDecode = true;
        Assert.Equal(supported, settings.IsUseHardwareDecode);
    }
}
