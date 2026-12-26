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
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using BedrockBoot.Models.Diagnostics;
using BedrockBoot.Models.Global;
using BedrockBoot.Models.Helper;
using OnePointUI.Avalonia.Base.Entry;
using OnePointUI.Avalonia.Base.Enum;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls;
using OnePointUI.Avalonia.Styling.Controls.OnePointControls.Items;

namespace BedrockBoot.Views.DrawContent;

public partial class DrawEnvironmentDiagnosticsContent : UserControl
{
    private readonly List<DiagnosticItem> _items = new();
    private CancellationTokenSource? _cts;
    private bool _isRunning;
    private bool _hasStarted;

    private static I18nManager I18n => I18nManager.Instance;

    public DrawEnvironmentDiagnosticsContent()
    {
        InitializeComponent();
        Unloaded += (_, _) => CancelRunningScan();
    }

    private void CancelRunningScan()
    {
        var cts = _cts;
        if (cts == null) return;
        _cts = null;
        try
        {
            cts.Cancel();
            cts.Dispose();
        }
        catch
        {
            // Ignore disposal races on unload.
        }
    }

    private async void RunStopBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_isRunning)
        {
            CancelRunningScan();
            return;
        }

        await StartFullScanAsync();
    }

    private async Task StartFullScanAsync()
    {
        CancelRunningScan();

        _items.Clear();
        _items.AddRange(EnvironmentDiagnostics.CreateCheckCatalog());

        _hasStarted = true;
        _isRunning = true;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        IdleInfoCard.IsVisible = false;
        AllCleanInfoCard.IsVisible = false;
        SummaryPanel.IsVisible = true;
        ResultsScrollViewer.IsVisible = true;
        IssuesOnlyToggle.IsEnabled = true;
        CopyReportBtn.IsEnabled = false;
        ExportReportBtn.IsEnabled = false;
        UpdateRunStopButton();
        RefreshUI();

        try
        {
            await EnvironmentDiagnostics.RunAllAsync(_items, _ =>
            {
                Dispatcher.UIThread.Post(RefreshUI);
            }, token);
        }
        finally
        {
            _isRunning = false;
            CopyReportBtn.IsEnabled = _items.Count > 0;
            ExportReportBtn.IsEnabled = _items.Count > 0;
            UpdateRunStopButton();
            RefreshUI();
        }
    }

    private async Task RetrySingleItemAsync(DiagnosticItem item)
    {
        if (_isRunning) return;

        using var cts = new CancellationTokenSource();
        await EnvironmentDiagnostics.RunSingleAsync(item, _ =>
        {
            Dispatcher.UIThread.Post(RefreshUI);
        }, cts.Token);
    }

    private void UpdateRunStopButton()
    {
        if (_isRunning)
        {
            RunStopIcon.Glyph = "\uE71A";
            RunStopText.Text = I18n["Diagnostics.Action.Stop"];
        }
        else if (_hasStarted)
        {
            RunStopIcon.Glyph = "\uE72C";
            RunStopText.Text = I18n["Diagnostics.Action.Rerun"];
        }
        else
        {
            RunStopIcon.Glyph = "\uE768";
            RunStopText.Text = I18n["Diagnostics.Action.Start"];
        }
    }

    private void IssuesOnlyToggle_OnIsCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (!_hasStarted) return;
        RefreshUI();
    }

    private void RefreshUI()
    {
        var total = _items.Count;
        var done = _items.Count(x => x.Status is not (DiagnosticSeverity.Pending or DiagnosticSeverity.Running));
        var pass = _items.Count(x => x.Status == DiagnosticSeverity.Pass);
        var warn = _items.Count(x => x.Status == DiagnosticSeverity.Warning);
        var err = _items.Count(x => x.Status == DiagnosticSeverity.Error);

        ScanProgressBar.Value = total > 0 ? (double)done / total * 100 : 0;
        PassCountText.Text = string.Format(I18n["Diagnostics.Summary.Pass"], pass);
        WarnCountText.Text = string.Format(I18n["Diagnostics.Summary.Warn"], warn);
        ErrorCountText.Text = string.Format(I18n["Diagnostics.Summary.Error"], err);
        ProgressLabelText.Text = $"{done}/{total}";

        var hasAutoFixable = _items.Any(IsAutoFixableIssue);
        FixAllBtn.IsVisible = _hasStarted && hasAutoFixable;
        FixAllBtn.IsEnabled = !_isRunning && hasAutoFixable;

        var issuesOnly = IssuesOnlyToggle.IsChecked == true;
        var filtered = issuesOnly
            ? _items.Where(x => x.Status is DiagnosticSeverity.Warning or DiagnosticSeverity.Error).ToList()
            : _items;

        ResultsHost.Children.Clear();

        if (issuesOnly && filtered.Count == 0 && !_isRunning)
        {
            ResultsScrollViewer.IsVisible = false;
            AllCleanInfoCard.IsVisible = true;
            return;
        }

        AllCleanInfoCard.IsVisible = false;
        ResultsScrollViewer.IsVisible = true;

        foreach (var group in filtered.GroupBy(x => x.Category))
        {
            var header = new TextBlock
            {
                Text = EnvironmentDiagnostics.GetCategoryDisplayName(group.Key),
                FontSize = 14,
                FontWeight = FontWeight.Bold,
                Margin = new Thickness(0, 4, 0, 2)
            };
            ResultsHost.Children.Add(header);

            var groupPanel = new StackPanel { Spacing = 6 };
            foreach (var item in group)
                groupPanel.Children.Add(CreateItemCard(item));

            ResultsHost.Children.Add(groupPanel);
        }
    }

    private static bool IsAutoFixableIssue(DiagnosticItem item) =>
        item.Status is DiagnosticSeverity.Warning or DiagnosticSeverity.Error &&
        item.ActionKind is DiagnosticActionKind.RepairWindowsService or DiagnosticActionKind.DownloadPreLoad;

    private async void FixAllBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_isRunning) return;

        var fixable = _items.Where(IsAutoFixableIssue).ToList();
        if (fixable.Count == 0)
        {
            ShowNotice(I18n["Diagnostics.Notice.NothingToFix"], NoticeType.Info);
            return;
        }

        FixAllBtn.IsEnabled = false;
        var fixedAny = false;
        var cancelledUac = false;
        try
        {
#if WINDOWS
            var serviceItems = fixable
                .Where(x => x.ActionKind == DiagnosticActionKind.RepairWindowsService && !string.IsNullOrWhiteSpace(x.ActionTarget))
                .ToList();
            if (serviceItems.Count > 0)
            {
                var ok = await EnvironmentDiagnostics.RepairWindowsServicesElevatedAsync(
                    serviceItems.Select(x => x.ActionTarget!));
                if (!ok)
                {
                    cancelledUac = true;
                }
                else
                {
                    fixedAny = true;
                    foreach (var svc in serviceItems)
                        await RetrySingleItemAsync(svc);
                }
            }
#endif

            var preloadItems = fixable
                .Where(x => x.ActionKind == DiagnosticActionKind.DownloadPreLoad)
                .ToList();
            if (preloadItems.Count > 0)
            {
                await PreLoadDependencyHelper.CheckAndUpdateAsync();
                fixedAny = true;
                foreach (var pl in preloadItems)
                    await RetrySingleItemAsync(pl);
            }

            if (cancelledUac && !fixedAny)
                ShowNotice(I18n["Diagnostics.Notice.FixCancelled"], NoticeType.Warning);
            else if (fixedAny)
                ShowNotice(I18n["Diagnostics.Notice.FixDone"], NoticeType.Success);
        }
        catch (Exception ex)
        {
            ShowNotice(ex.Message, NoticeType.Error);
        }
        finally
        {
            RefreshUI();
        }
    }

    private BorderCard CreateItemCard(DiagnosticItem item)
    {
        var (glyph, colorHex) = item.Status switch
        {
            DiagnosticSeverity.Pass => ("\uE73E", "#4CC38A"),
            DiagnosticSeverity.Warning => ("\uE7BA", "#E5A93C"),
            DiagnosticSeverity.Error => ("\uEA39", "#E56B6F"),
            DiagnosticSeverity.Running => ("\uE916", "#64B5F6"),
            DiagnosticSeverity.Skipped => ("\uE711", "#8E8E93"),
            _ => ("\uE823", "#8E8E93")
        };

        var icon = new FontIcon
        {
            Glyph = glyph,
            FontSize = 18,
            Foreground = new SolidColorBrush(Color.Parse(colorHex)),
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 2, 0, 0)
        };

        var titleText = new TextBlock
        {
            Text = item.Title,
            FontSize = 14,
            FontWeight = FontWeight.SemiBold,
            TextWrapping = TextWrapping.Wrap
        };

        var summaryText = item.DurationMs.HasValue
            ? $"{item.Summary} · {item.DurationMs.Value} ms"
            : item.Summary;

        var infoPanel = new StackPanel
        {
            Spacing = 2,
            Children =
            {
                titleText,
                new TextBlock
                {
                    Text = summaryText,
                    FontSize = 12,
                    Foreground = new SolidColorBrush(Color.Parse(colorHex)),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };

        if (!string.IsNullOrWhiteSpace(item.Detail))
        {
            infoPanel.Children.Add(new TextBlock
            {
                Text = item.Detail,
                FontSize = 11,
                Opacity = 0.72,
                TextWrapping = TextWrapping.Wrap
            });
        }

        if (!string.IsNullOrWhiteSpace(item.Suggestion))
        {
            infoPanel.Children.Add(new TextBlock
            {
                Text = item.Suggestion,
                FontSize = 11,
                Opacity = 0.88,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 0)
            });
        }

        var actionsPanel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 6,
            VerticalAlignment = VerticalAlignment.Center
        };

        var showQuickAction = item.ActionKind != DiagnosticActionKind.None &&
                              (item.Status is DiagnosticSeverity.Warning or DiagnosticSeverity.Error ||
                               item.ActionKind == DiagnosticActionKind.OpenFolder);
        if (showQuickAction && !string.IsNullOrWhiteSpace(item.ActionLabel))
        {
            var actionBtn = new Button
            {
                Content = item.ActionLabel,
                Height = 28,
                Padding = new Thickness(10, 0),
                FontSize = 12
            };
            actionBtn.Click += async (_, _) => await ExecuteQuickActionAsync(item);
            actionsPanel.Children.Add(actionBtn);
        }

        if (!_isRunning && item.Status is DiagnosticSeverity.Warning or DiagnosticSeverity.Error)
        {
            var retryBtn = new Button
            {
                Content = I18n["Diagnostics.Action.Retry"],
                Height = 28,
                Padding = new Thickness(10, 0),
                FontSize = 12
            };
            retryBtn.Click += async (_, _) => await RetrySingleItemAsync(item);
            actionsPanel.Children.Add(retryBtn);
        }

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"),
            ColumnSpacing = 12
        };
        Grid.SetColumn(icon, 0);
        Grid.SetColumn(infoPanel, 1);
        Grid.SetColumn(actionsPanel, 2);
        grid.Children.Add(icon);
        grid.Children.Add(infoPanel);
        grid.Children.Add(actionsPanel);

        return new BorderCard
        {
            Padding = new Thickness(14, 10),
            Content = grid
        };
    }

    private async Task ExecuteQuickActionAsync(DiagnosticItem item)
    {
        try
        {
            switch (item.ActionKind)
            {
                case DiagnosticActionKind.OpenServicesMsc:
                    Process.Start(new ProcessStartInfo("services.msc") { UseShellExecute = true });
                    break;
                case DiagnosticActionKind.OpenWindowsDevSettings:
                    Process.Start(new ProcessStartInfo("ms-settings:developers") { UseShellExecute = true });
                    break;
                case DiagnosticActionKind.OpenWindowsTimeSettings:
                    Process.Start(new ProcessStartInfo("ms-settings:dateandtime") { UseShellExecute = true });
                    break;
                case DiagnosticActionKind.OpenVcRedistUrl:
                    Process.Start(new ProcessStartInfo(EnvironmentDiagnostics.VcRedistDownloadUrl) { UseShellExecute = true });
                    break;
                case DiagnosticActionKind.OpenGamingServicesStore:
                    Process.Start(new ProcessStartInfo(EnvironmentDiagnostics.GamingServicesStoreUri) { UseShellExecute = true });
                    break;
                case DiagnosticActionKind.OpenFolder:
                    if (!string.IsNullOrWhiteSpace(item.ActionTarget) && Directory.Exists(item.ActionTarget))
                        Process.Start(new ProcessStartInfo(item.ActionTarget) { UseShellExecute = true });
                    break;
                case DiagnosticActionKind.OpenUwpUninstall:
#if WINDOWS
                    Helper.UwpUninstallDialog.ShowUninstall();
#endif
                    break;
                case DiagnosticActionKind.RepairWindowsService:
#if WINDOWS
                    if (!string.IsNullOrWhiteSpace(item.ActionTarget))
                    {
                        var ok = await EnvironmentDiagnostics.RepairWindowsServicesElevatedAsync([item.ActionTarget]);
                        if (!ok)
                        {
                            ShowNotice(I18n["Diagnostics.Notice.FixCancelled"], NoticeType.Warning);
                            return;
                        }
                        await RetrySingleItemAsync(item);
                        ShowNotice(I18n["Diagnostics.Notice.FixDone"], NoticeType.Success);
                    }
#endif
                    break;
                case DiagnosticActionKind.DownloadPreLoad:
                    await PreLoadDependencyHelper.CheckAndUpdateAsync();
                    await RetrySingleItemAsync(item);
                    ShowNotice(I18n["Diagnostics.Notice.FixDone"], NoticeType.Success);
                    break;
            }
        }
        catch (Exception ex)
        {
            ShowNotice(ex.Message, NoticeType.Error);
        }
    }

    private async void CopyReportBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_items.Count == 0) return;

        var report = EnvironmentDiagnostics.BuildSanitizedMarkdownReport(_items);
        var clipboard = TopLevel.GetTopLevel(this)?.Clipboard;
        if (clipboard == null)
        {
            ShowNotice(I18n["Diagnostics.Notice.CopyFailed"], NoticeType.Error);
            return;
        }

        await clipboard.SetTextAsync(report);
        ShowNotice(I18n["Diagnostics.Notice.Copied"], NoticeType.Success);
    }

    private async void ExportReportBtn_OnClick(object? sender, RoutedEventArgs e)
    {
        if (_items.Count == 0) return;

        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel == null) return;

        var file = await topLevel.StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = I18n["Diagnostics.Action.ExportReport"],
            DefaultExtension = "md",
            SuggestedFileName = $"BedrockBoot-Diagnostics-{DateTime.Now:yyyyMMdd-HHmmss}.md",
            FileTypeChoices = new[]
            {
                new FilePickerFileType("Markdown") { Patterns = new[] { "*.md" } }
            }
        });

        if (file == null) return;

        try
        {
            var report = EnvironmentDiagnostics.BuildSanitizedMarkdownReport(_items);
            await File.WriteAllTextAsync(file.Path.LocalPath, report);
            ShowNotice(string.Format(I18n["Diagnostics.Notice.Exported"], file.Path.LocalPath), NoticeType.Success);
        }
        catch (Exception ex)
        {
            ShowNotice(ex.Message, NoticeType.Error);
        }
    }

    private static void ShowNotice(string message, NoticeType type)
    {
        GlobalModel.MainWindow?.Notice?.AddNotice(new NoticeInfo
        {
            Title = I18n["Tools.Diagnostics.Title"],
            Message = message,
            NoticeType = type
        });
    }
}
