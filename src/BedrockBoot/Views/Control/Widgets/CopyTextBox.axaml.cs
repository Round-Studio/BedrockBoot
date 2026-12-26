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
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using BedrockBoot.Views.Helper;

namespace BedrockBoot.Views.Control.Widgets;

public partial class CopyTextBox : UserControl
{
    public static readonly StyledProperty<string> TextProperty =
        AvaloniaProperty.Register<CopyTextBox, string>(nameof(Text), defaultBindingMode: BindingMode.TwoWay);

    public static readonly StyledProperty<bool> IsReadOnlyProperty =
        AvaloniaProperty.Register<CopyTextBox, bool>(nameof(IsReadOnly));

    public static readonly StyledProperty<string> WatermarkProperty =
        AvaloniaProperty.Register<CopyTextBox, string>(nameof(Watermark));

    private readonly string _copyGlyph;
    private IDisposable? _feedbackTimer;
    private int _copyVersion;

    public CopyTextBox()
    {
        InitializeComponent();
        _copyGlyph = CopyIcon.Glyph;

        // 初始化时同步属性
        UpdateTextBoxProperties();

        // 监听控件属性变化
        PropertyChanged += OnPropertyChanged;
    }

    public string Text
    {
        get => GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public bool IsReadOnly
    {
        get => GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public string Watermark
    {
        get => GetValue(WatermarkProperty);
        set => SetValue(WatermarkProperty, value);
    }

    private void OnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (MainTextBox == null) return;

        if (e.Property == TextProperty)
        {
            var newValue = e.NewValue as string;
            if (MainTextBox.Text != newValue) MainTextBox.Text = newValue;
        }
        else if (e.Property == IsReadOnlyProperty)
        {
            MainTextBox.IsReadOnly = e.NewValue is true;
        }
        else if (e.Property == WatermarkProperty)
        {
            MainTextBox.Watermark = e.NewValue as string;
        }
    }

    private void UpdateTextBoxProperties()
    {
        if (MainTextBox == null) return;

        MainTextBox.Text = Text;
        MainTextBox.IsReadOnly = IsReadOnly;
        MainTextBox.Watermark = Watermark;
    }

    private void MainTextBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (MainTextBox != null && Text != MainTextBox.Text) Text = MainTextBox.Text;
    }

    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        await CopyAsync(clipboard is null ? null : clipboard.SetTextAsync);
    }

    internal async Task CopyAsync(Func<string, Task>? writeText)
    {
        var version = ++_copyVersion;
        var text = Text;
        if (writeText == null || string.IsNullOrEmpty(text))
        {
            ResetCopyFeedback();
            return;
        }

        try
        {
            await writeText(text);
        }
        catch (Exception ex)
        {
            if (version == _copyVersion) ResetCopyFeedback();
            Console.WriteLine($@"写入剪贴板失败: {ex.Message}");
            return;
        }

        // 剪贴板写入无法取消，忽略后续点击或卸载前发起的旧请求。
        if (version != _copyVersion) return;
        _feedbackTimer?.Dispose();
        CopyIcon.Glyph = "\uE73E";
        UiMotion.Check(CopyIcon);
        _feedbackTimer = DispatcherTimer.RunOnce(ResetCopyFeedback, TimeSpan.FromSeconds(1));
    }

    private void ResetCopyFeedback()
    {
        _feedbackTimer?.Dispose();
        _feedbackTimer = null;
        CopyIcon.Glyph = _copyGlyph;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _copyVersion++;
        ResetCopyFeedback();
        base.OnDetachedFromVisualTree(e);
    }
}