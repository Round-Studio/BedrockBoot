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
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using BedrockBoot.Views.TaskItem;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using BedrockBoot.Standard.Entity.Progress;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Dialog;

namespace BedrockBoot.Views.DialogContent;

public class DownloadFileTask
{
    public string Name { get; set; }
    public string Url { get; set; }
    public string SavePath { get; set; }
    public Action<string> OnComplete { get; set; }
}

public partial class DialogDownloadManagerContent : UserControl
{
    private StackPanel _mainPanel;
    private ProgressBar _mainProgressBar;
    private TextBlock _mainProgressText;
    private TextBlock _statusText;
    private Dictionary<string, DownloadBar> _progressBars = new();
    private Dictionary<string, TextBlock> _progressTexts = new();
    private int _totalTasks;
    private int _completedTasks;
    private bool _isCompleted;
    private Action<List<string>> _onAllComplete;
    private List<string> _downloadedFiles = new();
    private List<string> _failedFiles = new();

    public DialogDownloadManagerContent()
    {
        InitializeComponent();
        BuildUI();
    }

    private void BuildUI()
    {
        _mainPanel = new StackPanel();

        var headerPanel = new Grid()
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*"),
            ColumnSpacing = 0,
            Margin = new Thickness(0, 0, 0, 12)
        };

        var progressRing = new ProgressRing
        {
            Height = 36,
            Width = 36,
            Background = Avalonia.Media.Brushes.Transparent
        };

        var textStack = new StackPanel
        {
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        Grid.SetColumn(progressRing, 0);
        Grid.SetColumn(textStack, 1);

        _mainProgressText = new TextBlock
        {
            FontSize = 16,
            Text = I18nManager.Instance["Download.Mgr.Status.Preparing"]
        };

        _mainProgressBar = new ProgressBar
        {
            IsIndeterminate = true,
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Stretch
        };

        _statusText = new TextBlock
        {
            FontSize = 12,
            Foreground = Avalonia.Media.Brushes.Gray,
            Margin = new Thickness(0, 4, 0, 0),
            Text = I18nManager.Instance["Download.Mgr.Status.Initializing"]
        };

        textStack.Children.Add(_mainProgressText);
        textStack.Children.Add(_mainProgressBar);
        textStack.Children.Add(_statusText);
        headerPanel.Children.Add(progressRing);
        headerPanel.Children.Add(textStack);
        _mainPanel.Children.Add(headerPanel);

        Content = _mainPanel;
    }

    private void AddTaskUI(string taskName)
    {
        var rowPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 4)
        };

        var nameText = new TextBlock
        {
            Text = taskName,
            Width = 180,
            VerticalAlignment = VerticalAlignment.Center
        };

        var progressBar = new DownloadBar
        {
            MinWidth = 160,
            Margin = new Thickness(8, 0),
            IsIndeterminate = true
        };

        var progressText = new TextBlock
        {
            Text = I18nManager.Instance["Download.Mgr.Status.Waiting"],
            Width = 80,
            Margin = new Thickness(8, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextAlignment = TextAlignment.Right
        };

        rowPanel.Children.Add(nameText);
        rowPanel.Children.Add(progressBar);
        rowPanel.Children.Add(progressText);

        Dispatcher.UIThread.Invoke(() => { _mainPanel.Children.Add(rowPanel); });

        _progressBars[taskName] = progressBar;
        _progressTexts[taskName] = progressText;
    }

    public void UpdateProgress(string taskName, double percentage, string status = null, DownloadProgress? transfer = null)
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            if (_progressBars.TryGetValue(taskName, out var bar))
            {
                bar.IsIndeterminate = false;
                if (transfer != null) bar.Update(transfer);
                else bar.Value = percentage;
            }

            if (_progressTexts.TryGetValue(taskName, out var text))
            {
                if (status != null)
                {
                    text.Text = status;
                }
                else
                {
                    text.Text = $"{percentage:F1}%";
                }
            }
        });
    }

    public void SetTaskComplete(string taskName, string filePath)
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            if (_progressBars.TryGetValue(taskName, out var bar))
            {
                bar.IsIndeterminate = false;
                bar.Value = 100;
            }

            if (_progressTexts.TryGetValue(taskName, out var text))
            {
                text.Text = I18nManager.Instance["Download.Mgr.Status.Finished"];
            }

            _downloadedFiles.Add(filePath);
            _completedTasks++;
            UpdateMainProgress();
        });
    }

    public void SetTaskFailed(string taskName, string? error = null)
    {
        error ??= I18nManager.Instance["Download.Mgr.Status.Failed"];
        Dispatcher.UIThread.Invoke(() =>
        {
            if (_progressTexts.TryGetValue(taskName, out var text))
            {
                text.Text = error;
                text.Foreground = Avalonia.Media.Brushes.Red;
            }

            if (_progressBars.TryGetValue(taskName, out var bar))
            {
                bar.IsIndeterminate = false;
                bar.Value = 0;
            }

            _failedFiles.Add(taskName);
            _completedTasks++;
            UpdateMainProgress();
        });
    }

    private void UpdateMainProgress()
    {
        Dispatcher.UIThread.Invoke(() =>
        {
            if (_totalTasks > 0)
            {
                var totalProgress = (_completedTasks * 100.0) / _totalTasks;
                _mainProgressBar.IsIndeterminate = false;
                _mainProgressBar.Value = totalProgress;
                _mainProgressText.Text = string.Format(I18nManager.Instance["Download.Mgr.TotalProgress"], totalProgress);
            }

            if (_completedTasks >= _totalTasks && _totalTasks > 0)
            {
                _isCompleted = true;
                _statusText.Text = _failedFiles.Count > 0 ? string.Format(I18nManager.Instance["Download.Mgr.CompletedWithFailures"], _failedFiles.Count) : I18nManager.Instance["Download.Mgr.AllCompleted"];
                _mainProgressText.Text = _failedFiles.Count > 0 ? I18nManager.Instance["Download.Mgr.DoneWithFailures"] : I18nManager.Instance["Download.Mgr.Done"];
                _onAllComplete?.Invoke(_downloadedFiles);
            }
        });
    }

    public void SetStatus(string status)
    {
        Dispatcher.UIThread.Invoke(() => { _statusText.Text = status; });
    }

    public async Task StartDownloadAsync(
        List<DownloadFileTask> filesToDownload,
        Func<string, string, IProgress<DownloadProgress>, Task<bool>> downloadFunc,
        Action<List<string>> onAllComplete = null)
    {
        _onAllComplete = onAllComplete;
        _totalTasks = filesToDownload.Count;
        _completedTasks = 0;
        _downloadedFiles.Clear();
        _failedFiles.Clear();

        foreach (var file in filesToDownload)
        {
            AddTaskUI(file.Name);
        }

        Dispatcher.UIThread.Invoke(() =>
        {
            _mainProgressBar.IsIndeterminate = false;
            _mainProgressBar.Value = 0;
            _mainProgressText.Text = string.Format(I18nManager.Instance["Download.Mgr.TaskCount"], _totalTasks);
            _statusText.Text = I18nManager.Instance["Download.Mgr.StartDownloading"];
        });

        await Task.Run(async () =>
        {
            var tasks = new List<Task>();

            foreach (var file in filesToDownload)
            {
                var task = Task.Run(async () =>
                {
                    try
                    {
                        var dir = Path.GetDirectoryName(file.SavePath);
                        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                        {
                            Directory.CreateDirectory(dir);
                        }

                        SetStatus(string.Format(I18nManager.Instance["Download.Mgr.DownloadingFile"], file.Name));

                        var progress = new Progress<DownloadProgress>(p =>
                        {
                            UpdateProgress(file.Name, p.ProgressPercentage, transfer: p);
                        });

                        var success = await downloadFunc(file.Url, file.SavePath, progress);

                        if (success)
                        {
                            SetTaskComplete(file.Name, file.SavePath);
                            file.OnComplete?.Invoke(file.SavePath);
                        }
                        else
                        {
                            SetTaskFailed(file.Name, I18nManager.Instance["Download.Mgr.DownloadFailed"]);
                        }
                    }
                    catch (Exception ex)
                    {
                        SetTaskFailed(file.Name, ex.Message);
                    }
                });

                tasks.Add(task);
            }

            await Task.WhenAll(tasks);
        });
    }
}