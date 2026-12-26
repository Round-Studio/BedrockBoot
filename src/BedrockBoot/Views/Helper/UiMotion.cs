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
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.VisualTree;
using UiControl = Avalonia.Controls.Control;

namespace BedrockBoot.Views.Helper;

internal static class UiMotion
{
    private static readonly ConditionalWeakTable<UiControl, CancellationTokenSource> Active = new();
#if WINDOWS
    private static global::Windows.UI.ViewManagement.UISettings? _settings;
#endif
    internal static bool Enabled
    {
        get
        {
#if WINDOWS
            try { return (_settings ??= new()).AnimationsEnabled; }
            catch (Exception) { return true; } // No WinRT settings in some desktop hosts.
#else
            return true;
#endif
        }
    }

    // Keep the same transition when the user reverses the drawer mid-flight.
    public static void SlideDrawer(UiControl target, bool open, bool animate)
    {
        if (animate)
        {
            target.Transitions ??= new Transitions
            {
                new TransformOperationsTransition
                {
                    Property = Visual.RenderTransformProperty,
                    Easing = new CubicEaseOut(),
                    Duration = TimeSpan.FromMilliseconds(260)
                },
                new DoubleTransition
                {
                    Property = Visual.OpacityProperty,
                    Easing = new QuadraticEaseOut(),
                    Duration = TimeSpan.FromMilliseconds(180)
                }
            };
        }
        else target.Transitions = null;
        target.IsEnabled = open;
        target.IsHitTestVisible = open;
        target.Opacity = open ? 1 : 0;
        target.RenderTransform = TransformOperations.Parse(open ? "translateX(0px)" : "translateX(28px)");
    }

    public static void Enter(UiControl target) => _ = Play(target, new Animation
    {
        Duration = TimeSpan.FromMilliseconds(165), Easing = new CubicEaseOut(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 0d), new Setter(TranslateTransform.YProperty, 7d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 1d), new Setter(TranslateTransform.YProperty, 0d) } }
        }
    });

    public static void Check(UiControl target) => _ = CheckAsync(target);

    public static Task CheckAsync(UiControl target) => Play(target, new Animation
    {
        Duration = TimeSpan.FromMilliseconds(210), Easing = new QuadraticEaseOut(),
        Children = { Scale(0, .48, 0), Scale(.72, 1.09, 1), Scale(1, 1, 1) }
    });

    private static KeyFrame Scale(double cue, double scale, double opacity) => new()
    {
        Cue = new Cue(cue),
        Setters =
        {
            new Setter(Visual.OpacityProperty, opacity),
            new Setter(ScaleTransform.ScaleXProperty, scale),
            new Setter(ScaleTransform.ScaleYProperty, scale)
        }
    };

    public static Task ExitAsync(UiControl target) => Play(target, new Animation
    {
        Duration = TimeSpan.FromMilliseconds(125), Easing = new QuadraticEaseIn(),
        Children =
        {
            new KeyFrame { Cue = new Cue(0), Setters = { new Setter(Visual.OpacityProperty, 1d) } },
            new KeyFrame { Cue = new Cue(1), Setters = { new Setter(Visual.OpacityProperty, 0d) } }
        }
    });

    private static async Task Play(UiControl target, Animation animation)
    {
        if (Active.TryGetValue(target, out var previous)) previous.Cancel();
        if (!target.IsAttachedToVisualTree() || !Enabled) return;

        using var cancellation = new CancellationTokenSource();
        Active.AddOrUpdate(target, cancellation);
        void Detach(object? sender, VisualTreeAttachmentEventArgs args) => cancellation.Cancel();
        target.DetachedFromVisualTree += Detach;
        try
        {
            await animation.RunAsync(target, cancellation.Token);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        finally
        {
            target.DetachedFromVisualTree -= Detach;
            if (Active.TryGetValue(target, out var current) && current == cancellation) Active.Remove(target);
        }
    }
}
