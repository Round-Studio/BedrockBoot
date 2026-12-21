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

using System.Diagnostics;
using System.Windows.Forms;
using BedrockBoot.Core.Models.Download;
using BedrockBoot.Models.Global;
using BedrockBoot.Standard.Entity.Progress;

namespace BedrockBoot.Windows.Win32.Windows;

public partial class DownloadVCWindow : Form
{
    public DownloadVCWindow()
    {
        InitializeComponent();

        var speed = new BedrockBoot.Core.Models.Helper.DownloadSpeedCalculator();
        var title = Text;
        var progress = new Progress<DownloadProgress>(p =>
        {
            DownloadProgress.ShowTransfer(p);
            var rate = speed.UpdateSpeed(p.DownloadedBytes, p.TotalBytes);
            Text = p.ProgressPercentage >= 100 ? title : $"{title} · {Round.SDK.Helper.SizeHelper.FormatBytes(rate)}/s";
        });

        Task.Run(async () =>
        {
            var tmpFile = Path.Combine(PathsList.TempPath,
                $"vc_redist_{Guid.NewGuid().ToString().Replace("-", "")}.x64.exe");

            using var downloader = new MultiThreadDownloader();
            await downloader.DownloadAsync(SourceList.VC20152022Url, tmpFile, progress);

            ProcessStartInfo psi = new ProcessStartInfo
            {
                FileName = tmpFile,
                Arguments = "/install /quiet /norestart",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            Process process = Process.Start(psi);
            process.WaitForExit();
            
            // 重启本体 - 直接获取当前执行程序路径
            RestartMainApplication();

            this.Invoke(Close);
        });
    }
    
    private void RestartMainApplication()
    {
        string mainExePath = Application.ExecutablePath;
            
        // 启动本体
        ProcessStartInfo psi = new ProcessStartInfo
        {
            FileName = mainExePath,
            UseShellExecute = true
        };
        Process.Start(psi);
    }

    private void linkLabel1_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://docs.roundstudio.top/docs/product/bb/commonQuestion",
            UseShellExecute = true
        });
    }

    private void linkLabel2_LinkClicked(object sender, LinkLabelLinkClickedEventArgs e)
    {
        Process.Start(new ProcessStartInfo
        {
            FileName = "https://docs.roundstudio.top/docs/product/bb",
            UseShellExecute = true
        });
    }
}

internal sealed class TransferProgressBar : System.Windows.Forms.ProgressBar
{
    private DownloadProgress? _progress;

    public TransferProgressBar()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
    }

    public void ShowTransfer(DownloadProgress progress)
    {
        _progress = progress;
        Value = (int)progress.ProgressPercentage;
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(System.Drawing.SystemColors.ControlLight);
        if (_progress is not { TotalBytes: > 0 } p) return;
        var fill = System.Drawing.SystemBrushes.Highlight;
        int X(long offset) => (int)Math.Round((double)offset / p.TotalBytes * Width);
        if (p.Segments == null)
            e.Graphics.FillRectangle(fill, 0, 0, X(p.DownloadedBytes), Height);
        else
            foreach (var segment in p.Segments)
            {
                var x = X(segment.Start);
                e.Graphics.FillRectangle(fill, x, 0, X(segment.Start + segment.Length) - x, Height);
            }
    }
}
