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

namespace BedrockBoot.Windows.Models.Game;

public sealed class UwpLaunchException(Exception innerException)
    : Exception(FormatDetails(innerException), innerException)
{
    private const int PackageAlreadyExists = unchecked((int)0x80073CFB);

    public bool IsPackageAlreadyInstalled { get; } = HasPackageAlreadyExistsError(innerException);

    private static string FormatDetails(Exception exception)
    {
        var details = new List<string>();
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            var detail = $"0x{current.HResult:X8}: {current.Message}";
            if (!details.Contains(detail))
                details.Add(detail);
        }

        return string.Join(Environment.NewLine, details);
    }

    private static bool HasPackageAlreadyExistsError(Exception exception)
    {
        for (Exception? current = exception; current != null; current = current.InnerException)
        {
            if (current.HResult == PackageAlreadyExists)
                return true;
        }

        return false;
    }
}
