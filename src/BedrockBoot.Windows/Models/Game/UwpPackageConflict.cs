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

public static class UwpPackageConflict
{
    private const int PackageAlreadyExists = unchecked((int)0x80073CFB);

    public static bool IsMatch(Exception? error)
    {
        for (var current = error; current != null; current = current.InnerException)
        {
            if (current.HResult == PackageAlreadyExists)
                return true;
        }

        return false;
    }
}
