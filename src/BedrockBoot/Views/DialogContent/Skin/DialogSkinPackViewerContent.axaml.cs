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
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using BedrockBoot.Models.Pack.Game.ResourcePack.SkinPack;
using LiteSkinViewer2D;
using BedrockBoot.Models.Helper;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.View;
using SkiaSharp;
using PointerType = LiteSkinViewer3D.Shared.Enums.PointerType;

namespace BedrockBoot.Views.DialogContent.Skin;

public partial class DialogSkinPackViewerContent : UserControl
{
    private readonly string _packFolder;
    private List<string> _files;

    public DialogSkinPackViewerContent()
    {
        InitializeComponent();
        
        SkinViewer.PointerMoved += SkinViewer_PointerMoved;
        SkinViewer.PointerPressed += SkinViewer_PointerPressed;
        SkinViewer.PointerReleased += SkinViewer_PointerReleased;
        SkinViewer.PointerWheelChanged += SkinViewer_PointerWheelChanged;
    }
    public DialogSkinPackViewerContent(string packFolder):this()
    {
        _packFolder = packFolder;
        UpdateUI();
    }

    private async Task UpdateUI()
    {
        try
        {
            var ans = new SkinPackAnalysis(_packFolder);
            var files = ans.GetAllSkin().ToList();

            var semaphore = new SemaphoreSlim(5, 5);

            var tasks = files.Select(async filePath =>
            {
                await semaphore.WaitAsync();
                try
                {
                    var image = await Task.Run(() =>
                    {
                        using var bitmap = SKBitmap.Decode(filePath);
                        // 无效 PNG 时 Decode 返回 null，跳过该图片
                        if (bitmap == null) return null;
                        // Keep the native pixel grid instead of scaling up 8x and decoding again at 256px.
                        using var captured = HeadCapturer.Default.Capture(bitmap, scale: 1);
                        using var pixels = captured.Copy(SKColorType.Bgra8888);
                        return ImageLoader.FromPremultipliedBgra(pixels);
                    });

                    if (image == null) return (filePath, item: (ItemViewItem?)null);

                    var head = new Border
                    {
                        Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill },
                        CornerRadius = new CornerRadius(6),
                        Width = 48,
                        Height = 48
                    };
                    IconHelper.SetSampling(head, ImageSampling.NearestNeighbor);
                    return (filePath, item: (ItemViewItem?)new ItemViewItem
                    {
                        Content = head,
                        Width = 48,
                        Height = 48
                    });
                }
                finally
                {
                    semaphore.Release();
                }
            });

            var results = await Task.WhenAll(tasks);

            // 过滤解码失败的图片，并保持 _files 与列表项索引一致
            var valid = results.Where(r => r.item != null).ToList();
            _files = valid.Select(r => r.filePath).ToList();

            foreach (var (_, item) in valid)
            {
                SkinItem.Items.Add(item);
            }

            if (_files.Count > 0)
                SkinItem.SelectedIndex = 0;
        }
        catch (System.Exception ex)
        {
            System.Console.WriteLine($@"加载皮肤包预览失败: {ex}");
        }
    }

    private void SkinViewer_PointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        SkinViewer.UpdatePointerWheelChanged(e.Delta.Y > 0);
    }

    private void SkinItem_OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_files == null || SkinItem.SelectedIndex < 0 || SkinItem.SelectedIndex >= _files.Count) return;

        var file = _files[SkinItem.SelectedIndex];
        SkinViewer.Skin = file;
    }

    private double Sensitivity = 5.0;

    private void SkinViewer_PointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        var pos = e.GetPosition(this);

        // 释放事件时 Properties.IsLeftButtonPressed 恒为 false，需用 InitialPressMouseButton 判断
        var type = PointerType.None;
        if (e.InitialPressMouseButton == MouseButton.Left)
            type = PointerType.PointerLeft;
        else if (e.InitialPressMouseButton == MouseButton.Right) return;

        SkinViewer.UpdatePointerReleased(type, new Vector2((float)((float)pos.X * Sensitivity), (float)((float)pos.Y* Sensitivity)));
    }

    private void SkinViewer_PointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var po = e.GetCurrentPoint(this);
        var pos = e.GetPosition(this);

        var type = PointerType.None;
        if (po.Properties.IsLeftButtonPressed)
            type = PointerType.PointerLeft;
        else if (po.Properties.IsRightButtonPressed) return;

        SkinViewer.UpdatePointerPressed(type, new Vector2((float)((float)pos.X* Sensitivity), (float)((float)pos.Y* Sensitivity)));
    }

    private void SkinViewer_PointerMoved(object? sender, PointerEventArgs e)
    {
        var po = e.GetCurrentPoint(this);
        var pos = e.GetPosition(this);

        var type = PointerType.None;
        if (po.Properties.IsLeftButtonPressed)
            type = PointerType.PointerLeft;
        else if (po.Properties.IsRightButtonPressed) return;

        SkinViewer.UpdatePointerMoved(type, new Vector2((float)((float)pos.X * Sensitivity), (float)((float)pos.Y * Sensitivity)));
    }
}