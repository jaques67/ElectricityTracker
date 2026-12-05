using System;
using System.Collections.Generic;
using Avalonia.Controls;
using Avalonia.Layout;
using ElectricityTracker.Controls;
using ElectricityTracker.Models;
using ElectricityTracker.Services;

namespace ElectricityTracker;

/// <summary>Shows usage charts for the last week, month, six months and year, one per tab.</summary>
public partial class ChartsWindow : Window
{
    private readonly ReadingRepository? _repository;
    private readonly SettingsService? _settings;
    private readonly List<(UsageRange Range, TextBlock Summary, UsageBarChart Chart)> _tabs = new();

    // Parameterless constructor for the XAML loader and designer.
    public ChartsWindow()
    {
        InitializeComponent();

        foreach (var range in Enum.GetValues<UsageRange>())
        {
            var summary = new TextBlock { TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new(0, 8) };
            var chart = new UsageBarChart();
            var content = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(summary, Dock.Top);
            content.Children.Add(summary);
            content.Children.Add(chart);

            RangeTabs.Items.Add(new TabItem
            {
                Header = range switch
                {
                    UsageRange.Week => "1 week",
                    UsageRange.Month => "1 month",
                    UsageRange.SixMonths => "6 months",
                    _ => "1 year",
                },
                Content = content,
                VerticalContentAlignment = VerticalAlignment.Stretch,
            });
            _tabs.Add((range, summary, chart));
        }

        RangeTabs.SelectedIndex = 0;
    }

    public ChartsWindow(ReadingRepository repository, SettingsService settings) : this()
    {
        _repository = repository;
        _settings = settings;
        Refresh();
    }

    /// <summary>Recalculates every chart from the current readings and tariff.</summary>
    public void Refresh()
    {
        if (_repository is null || _settings is null)
        {
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Now);
        foreach (var (range, summary, chart) in _tabs)
        {
            var usage = UsageChartService.Build(_repository.Readings, range, today, _settings.Tariff);
            summary.Text = usage.SummaryText;
            chart.Buckets = usage.Buckets;
        }
    }
}
