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
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Styling;
using Avalonia.VisualTree;

namespace BedrockBoot.Views.Pages.SetupPage;

public partial class SetupWelcome : UserControl
{
    // Matches the end of the intro animations in SetupWelcome.axaml.
    private static readonly TimeSpan IntroDuration = TimeSpan.FromSeconds(4.8);
    private CancellationTokenSource? _introCancellation;

    public SetupWelcome()
    {
        InitializeComponent();
        Loaded += PlayIntro;
        Unloaded += (_, _) => _introCancellation?.Cancel();
    }

    private async void PlayIntro(object? sender, RoutedEventArgs e)
    {
        using var cancellation = new CancellationTokenSource();
        _introCancellation = cancellation;

        // The hidden picker reserves space so the branding can move into its
        // final position without a layout jump when the picker appears.
        var offset = LanguagePicker.Bounds.Height / 2;
        var introMargin = new Thickness(0, offset, 0, -offset);
        var raisedMargin = new Thickness(0, -32, 0, 32);
        Branding.Margin = introMargin;

        try
        {
            await Task.Delay(IntroDuration, cancellation.Token);

            var rise = new Animation
            {
                Duration = TimeSpan.FromMilliseconds(450),
                Easing = new QuinticEaseOut(),
                Children =
                {
                    new KeyFrame
                    {
                        Cue = new Cue(0),
                        Setters = { new Setter(MarginProperty, introMargin) }
                    },
                    new KeyFrame
                    {
                        Cue = new Cue(1),
                        Setters = { new Setter(MarginProperty, raisedMargin) }
                    }
                }
            };
            var riseCompletion = rise.RunAsync(Branding, cancellation.Token);
            // Set the base value while the animation controls the margin so it
            // cannot fall back to the centered position on completion.
            Branding.Margin = raisedMargin;
            await riseCompletion;
            cancellation.Token.ThrowIfCancellationRequested();

            LanguagePicker.IsEnabled = true;
            LanguagePicker.Opacity = 1;
            this.FindAncestorOfType<SetupRoot>()?.ShowNextBtn();
            Loaded -= PlayIntro;
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
        }
        finally
        {
            if (_introCancellation == cancellation)
                _introCancellation = null;
        }
    }
}
