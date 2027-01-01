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

using System;
using Avalonia.Controls;
using Avalonia.Threading;

namespace BedrockBoot.Models.Announcements;

internal static class AnnouncementExpiry
{
    // A dialog can spend time waiting behind another DialogHost entry.
    // Start the countdown when it actually appears and cancel it when it leaves.
    public static void Watch(Control view, DateTimeOffset? expiresAt, Action expire)
    {
        if (expiresAt is not { } end) return;

        IDisposable? timer = null;
        view.Loaded += (_, _) => timer = Schedule(end, expire);
        view.Unloaded += (_, _) => timer?.Dispose();
    }

    public static IDisposable Schedule(DateTimeOffset end, Action expire) => new Countdown(end, expire);

    private sealed class Countdown : IDisposable
    {
        private IDisposable? _timer;

        public Countdown(DateTimeOffset end, Action expire)
        {
            void Check()
            {
                var delay = (end - DateTimeOffset.UtcNow).TotalMilliseconds;
                if (delay <= 0) expire();
                else _timer = DispatcherTimer.RunOnce(Check, TimeSpan.FromMilliseconds(Math.Clamp(delay, 1, 60000)));
            }
            Check();
        }

        public void Dispose() => _timer?.Dispose();
    }
}
