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
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace BedrockBoot.Views.Pages.SetupPage;

public class NewSetupStepItem
{
    public string TitleKey { get; set; } = "Setup.Root.Title";
    public Type? Content { get; set; }
    public bool IsAutoShowNextBtn { get; set; } = true;
    public bool IsAutoShowLastBtn { get; set; } = true;

    /// <summary>进入该步骤时"下一步"是否可用（不可用用禁用表现，而不是隐藏）。</summary>
    public bool IsNextEnabled { get; set; } = true;

    public string SmallTitleKey { get; set; } = "Setup.Root.WelcomeTitle";
    public string SmallMessageKey { get; set; } = "Setup.Root.WelcomeMessage";
    public string NextBtnKey { get; set; } = "Setup.Root.Action.Next";
    public string LastBtnKey { get; set; } = "Setup.Root.Action.Previous";
    public bool IsNodeRoot { get; set; } = false;
    public List<NewSetupStepItem>? Nodes;
    public NewSetupStepItem? Parent;
}

public partial class SetupRoot : UserControl
{
    public static SetupRoot? Instance { get; private set; }

    private Stack<NewSetupStepItem> _stepStack = new();
    private NewSetupStepItem? _currentStep;
    private readonly NewSetupStepItem _rootStep;
    private bool _stepAllowsNext;
    private readonly Action? _returnFromDirectorySetup;

    public static NewSetupStepItem StepRoot { get; } = new()
    {
        TitleKey = "Setup.Root.Title",
        // 向导第一页：语言选择（第一项"跟随系统"即默认值，选中立即切换）
        Content = typeof(SetupLanguage),
        IsAutoShowLastBtn = false,
        IsAutoShowNextBtn = true,
        SmallTitleKey = "Setup.Step.Language.Title",
        SmallMessageKey = "Setup.Step.Language.Message",
        IsNodeRoot = true,
        Nodes = new()
        {
            new()
            {
                // 用户协议独立成一页：下一步按钮保持可见，勾选同意后才可点击
                Content = typeof(SetupAgreement),
                IsAutoShowNextBtn = true,
                IsNextEnabled = false,
                IsAutoShowLastBtn = true,
                SmallTitleKey = "Setup.Step.Agreement.Title",
                SmallMessageKey = "Setup.Step.Agreement.Message"
            },
            new()
            {
                Content = typeof(SetupWelcome),
                IsAutoShowNextBtn = false,
                IsAutoShowLastBtn = true,
                SmallTitleKey = "Setup.Root.WelcomeTitle",
                SmallMessageKey = "Setup.Root.WelcomeMessage"
            },
            new()
            {
                Content = typeof(SetupStyle),
                IsAutoShowNextBtn = true,
                IsAutoShowLastBtn = true,
                SmallTitleKey = "Setup.Step.Style.Title",
                SmallMessageKey = "Setup.Step.Style.Message"
            },
            new()
            {
                Content = typeof(SetupLayout),
                IsAutoShowNextBtn = true,
                IsAutoShowLastBtn = true,
                SmallTitleKey = "Setup.Step.Layout.Title",
                SmallMessageKey = "Setup.Step.Layout.Message"
            },
            new()
            {
                Content = typeof(SetupImport),
                IsAutoShowNextBtn = true,
                IsAutoShowLastBtn = true,
                SmallTitleKey = "Setup.Step.Import.Title",
                SmallMessageKey = "Setup.Step.Import.Message"
            },
            new()
            {
                Content = typeof(SetupCompleted),
                IsAutoShowNextBtn = false,
                IsAutoShowLastBtn = true,
                SmallTitleKey = "Setup.Step.Completed.Title",
                SmallMessageKey = "Setup.Step.Completed.Message"
            }
        }
    };

    public SetupRoot() : this(null)
    {
    }

    internal SetupRoot(Action? returnFromDirectorySetup)
    {
        Instance = this;
        InitializeComponent();
        _returnFromDirectorySetup = returnFromDirectorySetup;
        _rootStep = returnFromDirectorySetup == null ? StepRoot : new NewSetupStepItem
        {
            Content = typeof(SetupImport),
            LastBtnKey = "Shared.Action.Cancel",
            SmallTitleKey = "Setup.Step.Import.Title",
            SmallMessageKey = "Setup.Step.Import.Message"
        };
        SetParentReferences(_rootStep, null);

        // 向导框架的文案（大标题、步骤副标题、按钮）不是 DynamicResource，
        // 在语言页切换语言后要在这里统一重刷
        I18nManager.Instance.PropertyChanged += OnI18nPropertyChanged;
        DetachedFromVisualTree += (_, _) => I18nManager.Instance.PropertyChanged -= OnI18nPropertyChanged;

        // 文案控件是逐字动画（AnimationTextBlock）：在挂上可视树之前改文本，
        // 旧字退场与新字入场动画都跑不起来，画面会停在 XAML 里写死的默认文案。
        // 因此首页的对齐推迟到第一次挂载之后。
        AttachedToVisualTree += OnFirstAttached;
    }

    private void OnFirstAttached(object? sender, VisualTreeAttachmentEventArgs e)
    {
        AttachedToVisualTree -= OnFirstAttached;
        StepTo(_rootStep);
    }

    private void OnI18nPropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is null or "Item[]" && _currentStep != null)
            UpdateStepTexts(_currentStep);
    }

    private void SetParentReferences(NewSetupStepItem node, NewSetupStepItem? parent)
    {
        node.Parent = parent;
        if (node.Nodes != null)
        {
            foreach (var child in node.Nodes)
            {
                SetParentReferences(child, node);
            }
        }
    }

    public void StepTo(NewSetupStepItem item)
    {
        _currentStep = item;
        _stepAllowsNext = item.IsNextEnabled;

        NextBtn.IsVisible = item.IsAutoShowNextBtn;
        RefreshNextButton();
        LastBtn.IsVisible = item.IsAutoShowLastBtn;
        UpdateStepTexts(item);

        if (item.Content != null)
        {
            var control = Activator.CreateInstance(item.Content);
            SetupNavigationFrame.NavigateTo(control!);
        }

        UpdateNavigationStack(item);
    }

    /// <summary>把步骤元数据（标题、副标题、按钮文字）解析成界面文本；切语言时会重调。</summary>
    private void UpdateStepTexts(NewSetupStepItem item)
    {
        NextBtn.Content = I18nManager.Instance[item.NextBtnKey];
        LastBtn.Content = I18nManager.Instance[item.LastBtnKey];
        BigTitle.Text = I18nManager.Instance[item.TitleKey];
        SmallTitle.Text = I18nManager.Instance[item.SmallTitleKey];
        SmallMessage.Text = $"/ {I18nManager.Instance[item.SmallMessageKey]}";
    }

    private void UpdateNavigationStack(NewSetupStepItem current)
    {
        if (current.Parent == null)
        {
            _stepStack.Clear();
            return;
        }

        if (_stepStack.Contains(current))
        {
            while (_stepStack.Peek() != current)
            {
                _stepStack.Pop();
            }
        }
        else
        {
            if (_stepStack.Count == 0 || _stepStack.Peek() != current)
            {
                _stepStack.Push(current);
            }
        }
    }

    private bool CanGoToNextStep => _currentStep != null && _stepAllowsNext &&
                                    (_currentStep.Content != typeof(SetupImport) || SetupImport.HasGameFolders);

    internal void RefreshNextButton() => NextBtn.IsEnabled = CanGoToNextStep;

    public void GoToNextStep()
    {
        if (_currentStep == null || !CanGoToNextStep) return;

        if (_returnFromDirectorySetup != null)
        {
            _returnFromDirectorySetup();
            return;
        }

        if (_currentStep.Nodes != null && _currentStep.Nodes.Any())
        {
            StepTo(_currentStep.Nodes[0]);
            return;
        }

        var nextSibling = GetNextSibling(_currentStep);
        if (nextSibling != null)
        {
            StepTo(nextSibling);
            return;
        }

        var next = FindNextInTree(_currentStep);
        if (next != null)
        {
            StepTo(next);
            return;
        }

        CompleteSetup();
    }

    private NewSetupStepItem? GetNextSibling(NewSetupStepItem item)
    {
        if (item.Parent == null || item.Parent.Nodes == null) return null;

        var siblings = item.Parent.Nodes;
        var index = siblings.IndexOf(item);

        if (index >= 0 && index < siblings.Count - 1)
        {
            return siblings[index + 1];
        }

        return null;
    }

    private NewSetupStepItem? FindNextInTree(NewSetupStepItem current)
    {
        var parent = current.Parent;
        while (parent != null)
        {
            var nextSibling = GetNextSibling(parent);
            if (nextSibling != null)
            {
                return nextSibling;
            }

            parent = parent.Parent;
        }

        return null;
    }

    public void GoToPreviousStep()
    {
        if (_returnFromDirectorySetup != null)
        {
            _returnFromDirectorySetup();
            return;
        }

        if (_currentStep == null) return;

        var prevSibling = GetPreviousSibling(_currentStep);
        if (prevSibling != null)
        {
            var lastChild = GetLastDescendant(prevSibling);
            StepTo(lastChild ?? prevSibling);
            return;
        }

        if (_currentStep.Parent != null && !_currentStep.Parent.IsNodeRoot)
        {
            StepTo(_currentStep.Parent);
            return;
        }

        if (_currentStep.Parent != null && _currentStep.Parent.IsNodeRoot)
        {
            StepTo(_currentStep.Parent);
            return;
        }
    }

    private NewSetupStepItem? GetPreviousSibling(NewSetupStepItem item)
    {
        if (item.Parent == null || item.Parent.Nodes == null) return null;

        var siblings = item.Parent.Nodes;
        var index = siblings.IndexOf(item);

        if (index > 0)
        {
            return siblings[index - 1];
        }

        return null;
    }

    private NewSetupStepItem? GetLastDescendant(NewSetupStepItem item)
    {
        var current = item;
        while (current.Nodes != null && current.Nodes.Any())
        {
            current = current.Nodes.Last();
        }

        return current;
    }

    public string GetBreadcrumb()
    {
        var crumbs = new List<string>();
        var current = _currentStep;

        while (current != null)
        {
            crumbs.Insert(0, I18nManager.Instance[current.TitleKey]);
            current = current.Parent;
        }

        return string.Join(" > ", crumbs);
    }

    public string GetProgress()
    {
        var allSteps = GetAllNodes(_rootStep);
        var currentIndex = allSteps.IndexOf(_currentStep);
        return $"{currentIndex + 1} / {allSteps.Count}";
    }

    private List<NewSetupStepItem> GetAllNodes(NewSetupStepItem root)
    {
        var result = new List<NewSetupStepItem> { root };
        if (root.Nodes != null)
        {
            foreach (var node in root.Nodes)
            {
                result.AddRange(GetAllNodes(node));
            }
        }

        return result;
    }

    private void CompleteSetup()
    {
        Console.WriteLine(@"向导完成！");
    }

    private void OnNextBtnClick(object? sender, RoutedEventArgs e) => GoToNextStep();
    private void OnLastBtnClick(object? sender, RoutedEventArgs e) => GoToPreviousStep();

    public void ShowNextBtn(bool isShow = true) => Avalonia.Threading.Dispatcher.UIThread.Invoke(() =>
        NextBtn.IsVisible = isShow);

    /// <summary>启用 / 禁用"下一步"按钮（按钮始终可见，仅表现变化）。</summary>
    public void SetNextEnabled(bool isEnabled = true) => Avalonia.Threading.Dispatcher.UIThread.Invoke(() =>
    {
        _stepAllowsNext = isEnabled;
        RefreshNextButton();
    });

    public void ShowLastBtn(bool isShow = true) => Avalonia.Threading.Dispatcher.UIThread.Invoke(() =>
        LastBtn.IsVisible = isShow);
}