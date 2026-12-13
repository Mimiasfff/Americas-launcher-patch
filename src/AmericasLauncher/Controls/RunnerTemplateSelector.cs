// SPDX-License-Identifier: GPL-2.0-only
using System.Windows;
using System.Windows.Controls;
using AmericasLauncher.Models;

namespace AmericasLauncher.Controls;

public sealed class RunnerTemplateSelector : DataTemplateSelector
{
    public DataTemplate? RunnerTemplate { get; set; }
    public DataTemplate? AddTemplate { get; set; }

    public override DataTemplate? SelectTemplate(object? item, DependencyObject container) =>
        item is RunnerProfile { IsAddItem: true } ? AddTemplate : RunnerTemplate;
}
