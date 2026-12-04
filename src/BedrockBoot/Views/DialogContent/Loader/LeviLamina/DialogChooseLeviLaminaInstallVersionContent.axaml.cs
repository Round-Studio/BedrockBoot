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

using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace BedrockBoot.Views.DialogContent.Loader.LeviLamina;

public partial class DialogChooseLeviLaminaInstallVersionContent : UserControl
{
    private readonly List<string> _versions;
    public string ChooseVersion => _versions[ComboBox.SelectedIndex];

    public DialogChooseLeviLaminaInstallVersionContent()
    {
        InitializeComponent();
    }

    public DialogChooseLeviLaminaInstallVersionContent(List<string> versions) : this()
    {
        _versions = versions;
        ComboBox.ItemsSource = _versions;
        ComboBox.SelectedIndex = _versions.Count > 0 ? 0 : -1;
    }
}