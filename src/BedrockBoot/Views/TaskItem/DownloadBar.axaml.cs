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

using Avalonia.Controls;
using BedrockBoot.Core.Models.Helper;
using BedrockBoot.Standard.Entity.Progress;
using Round.SDK.Helper;

namespace BedrockBoot.Views.TaskItem;

public partial class DownloadBar : UserControl
{
    private readonly DownloadSpeedCalculator _speed = new();

    public DownloadBar() => InitializeComponent();

    public bool IsIndeterminate
    {
        get => StandardBar.IsIndeterminate;
        set
        {
            StandardBar.IsIndeterminate = value;
            if (value) ClearTransfer();
        }
    }

    public double Value
    {
        get => StandardBar.Value;
        set
        {
            ClearTransfer();
            StandardBar.Value = value;
        }
    }

    private void ClearTransfer()
    {
        Segments.Update(0, null);
        StandardBar.IsVisible = true;
        Speed.IsVisible = false;
        _speed.Reset();
    }

    internal void Update(double percentage, long total, DownloadSegment[]? segments)
    {
        StandardBar.IsIndeterminate = total < 0;
        StandardBar.Value = percentage;
        Segments.Update(total, segments);
        StandardBar.IsVisible = !Segments.IsVisible;
    }

    internal void Update(DownloadProgress progress, bool showSpeed = true)
    {
        Update(progress.ProgressPercentage, progress.TotalBytes, progress.Segments);
        Speed.IsVisible = showSpeed && progress.DownloadedBytes > 0 &&
                          (progress.TotalBytes <= 0 || progress.DownloadedBytes < progress.TotalBytes);
        if (!Speed.IsVisible)
        {
            _speed.Reset();
            return;
        }

        var rate = _speed.UpdateSpeed(progress.DownloadedBytes, progress.TotalBytes);
        Speed.Text = string.Format(I18nManager.Instance["Common.Unit.Speed"], SizeHelper.FormatBytes(rate));
    }
}
