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
