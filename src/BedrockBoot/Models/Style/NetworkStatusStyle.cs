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

using OnePointUI.Avalonia.Styling.Controls.OnePointControls;

namespace BedrockBoot.Models.Style;

internal enum NetworkStatus
{
    Neutral,
    Success,
    Caution,
    Critical
}

internal static class NetworkStatusStyle
{
    internal static NetworkStatus ForSpeed(double bytesPerSecond) => bytesPerSecond switch
    {
        > 5 * 1024 * 1024 => NetworkStatus.Success,
        > 500 * 1024 => NetworkStatus.Neutral,
        >= 1024 => NetworkStatus.Caution,
        _ => NetworkStatus.Critical
    };

    internal static NetworkStatus ForLatency(long milliseconds, bool success) => !success
        ? NetworkStatus.Critical
        : milliseconds switch
        {
            < 200 => NetworkStatus.Success,
            < 500 => NetworkStatus.Neutral,
            < 1000 => NetworkStatus.Caution,
            _ => NetworkStatus.Critical
        };

    internal static void SetNetworkStatus(this LabelBox label, NetworkStatus status)
    {
        label.Classes.Set(nameof(NetworkStatus.Success), status == NetworkStatus.Success);
        label.Classes.Set(nameof(NetworkStatus.Caution), status == NetworkStatus.Caution);
        label.Classes.Set(nameof(NetworkStatus.Critical), status == NetworkStatus.Critical);
    }
}
