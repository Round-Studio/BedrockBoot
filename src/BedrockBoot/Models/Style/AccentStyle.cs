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

using Avalonia;
using Avalonia.Controls;

namespace BedrockBoot.Models.Style;

public sealed class AccentStyle : AvaloniaObject
{
    public static readonly AttachedProperty<bool> IsAdaptiveProperty =
        AvaloniaProperty.RegisterAttached<AccentStyle, Control, bool>("IsAdaptive", inherits: true);

    public static bool GetIsAdaptive(Control control) => control.GetValue(IsAdaptiveProperty);

    public static void SetIsAdaptive(Control control, bool value) => control.SetValue(IsAdaptiveProperty, value);
}
