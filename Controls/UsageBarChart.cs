using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using ElectricityTracker.Models;

namespace ElectricityTracker.Controls;

/// <summary>
/// A simple bar chart of kWh per day, drawn directly so the app needs no charting package. Hovering over a bar
/// highlights it and shows its description. A dashed line marks the average of the bars that have data.
/// </summary>
public class UsageBarChart : Control
{
    public static readonly StyledProperty<IReadOnlyList<UsageBucket>?> BucketsProperty =
        AvaloniaProperty.Register<UsageBarChart, IReadOnlyList<UsageBucket>?>(nameof(Buckets));

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        AvaloniaProperty.Register<UsageBarChart, IBrush?>(nameof(Foreground), Brushes.Black);

    public static readonly StyledProperty<IBrush?> BarBrushProperty =
        AvaloniaProperty.Register<UsageBarChart, IBrush?>(nameof(BarBrush), Brushes.SteelBlue);

    public static readonly StyledProperty<IBrush?> HighlightBrushProperty =
        AvaloniaProperty.Register<UsageBarChart, IBrush?>(nameof(HighlightBrush), Brushes.Orange);

    public static readonly StyledProperty<IBrush?> NegativeBrushProperty =
        AvaloniaProperty.Register<UsageBarChart, IBrush?>(nameof(NegativeBrush), Brushes.IndianRed);

    public static readonly StyledProperty<IBrush?> GridBrushProperty =
        AvaloniaProperty.Register<UsageBarChart, IBrush?>(nameof(GridBrush), Brushes.LightGray);

    public static readonly StyledProperty<IBrush?> TooltipBackgroundProperty =
        AvaloniaProperty.Register<UsageBarChart, IBrush?>(nameof(TooltipBackground), Brushes.White);

    private const double FontSize = 12;
    private const double LeftMargin = 52;
    private const double RightMargin = 12;
    private const double TopMargin = 40;
    private const double BottomMargin = 28;

    private int? _hoveredIndex;

    static UsageBarChart()
    {
        AffectsRender<UsageBarChart>(BucketsProperty, ForegroundProperty, BarBrushProperty, HighlightBrushProperty,
            NegativeBrushProperty, GridBrushProperty, TooltipBackgroundProperty);
    }

    public IReadOnlyList<UsageBucket>? Buckets
    {
        get => GetValue(BucketsProperty);
        set => SetValue(BucketsProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public IBrush? BarBrush
    {
        get => GetValue(BarBrushProperty);
        set => SetValue(BarBrushProperty, value);
    }

    public IBrush? HighlightBrush
    {
        get => GetValue(HighlightBrushProperty);
        set => SetValue(HighlightBrushProperty, value);
    }

    public IBrush? NegativeBrush
    {
        get => GetValue(NegativeBrushProperty);
        set => SetValue(NegativeBrushProperty, value);
    }

    public IBrush? GridBrush
    {
        get => GetValue(GridBrushProperty);
        set => SetValue(GridBrushProperty, value);
    }

    public IBrush? TooltipBackground
    {
        get => GetValue(TooltipBackgroundProperty);
        set => SetValue(TooltipBackgroundProperty, value);
    }

    private Rect PlotArea => new(LeftMargin, TopMargin,
        Math.Max(0, Bounds.Width - LeftMargin - RightMargin), Math.Max(0, Bounds.Height - TopMargin - BottomMargin));

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == BucketsProperty)
        {
            _hoveredIndex = null;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        SetHovered(IndexAt(e.GetPosition(this)));
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        SetHovered(null);
    }

    public override void Render(DrawingContext context)
    {
        // A transparent background so the whole control receives pointer events.
        context.DrawRectangle(Brushes.Transparent, null, new Rect(Bounds.Size));

        var buckets = Buckets;
        var plot = PlotArea;
        if (buckets is null || buckets.Count == 0 || plot.Width < 10 || plot.Height < 10)
        {
            return;
        }

        var values = buckets.Where(b => b.UsagePerDay.HasValue).Select(b => b.UsagePerDay!.Value).ToList();
        if (values.Count == 0)
        {
            var empty = Text("No complete days of readings in this range.");
            context.DrawText(empty, new Point(plot.Center.X - empty.Width / 2, plot.Center.Y - empty.Height / 2));
            DrawXLabels(context, buckets, plot);
            return;
        }

        var (min, max, step) = NiceScale(Math.Min(0, values.Min()), Math.Max(0, values.Max()));
        double Y(double value) => plot.Bottom - (value - min) / (max - min) * plot.Height;

        DrawGrid(context, plot, min, max, step, Y);

        var slot = plot.Width / buckets.Count;
        var barWidth = Math.Max(1, slot * 0.7);
        var zeroY = Y(0);
        for (var i = 0; i < buckets.Count; i++)
        {
            if (buckets[i].UsagePerDay is not { } value)
            {
                continue;
            }

            var x = plot.Left + i * slot + (slot - barWidth) / 2;
            var top = Math.Min(Y(value), zeroY);
            var height = Math.Max(1, Math.Abs(Y(value) - zeroY));
            var brush = i == _hoveredIndex ? HighlightBrush : value < 0 ? NegativeBrush : BarBrush;
            context.DrawRectangle(brush, null, new Rect(x, top, barWidth, height), 2, 2);
        }

        var average = values.Average();
        var averageY = Y(average);
        var averagePen = new Pen(Foreground, 1, new DashStyle([4, 4], 0));
        context.DrawLine(averagePen, new Point(plot.Left, averageY), new Point(plot.Right, averageY));
        var averageText = Text($"avg {average.ToString("0.0", CultureInfo.InvariantCulture)}");
        context.DrawText(averageText, new Point(plot.Right - averageText.Width, averageY - averageText.Height - 1));

        DrawXLabels(context, buckets, plot);
        DrawHoverText(context, buckets);
    }

    private void DrawGrid(DrawingContext context, Rect plot, double min, double max, double step, Func<double, double> y)
    {
        var gridPen = new Pen(GridBrush, 1);
        for (var value = min; value <= max + step / 2; value += step)
        {
            var lineY = Math.Round(y(value)) + 0.5;
            context.DrawLine(gridPen, new Point(plot.Left, lineY), new Point(plot.Right, lineY));
            var label = Text(value.ToString(step < 1 ? "0.0" : "0", CultureInfo.InvariantCulture));
            context.DrawText(label, new Point(plot.Left - label.Width - 6, lineY - label.Height / 2));
        }

        var unit = Text("kWh/day");
        context.DrawText(unit, new Point(0, plot.Top - unit.Height - 10));
    }

    private void DrawXLabels(DrawingContext context, IReadOnlyList<UsageBucket> buckets, Rect plot)
    {
        var slot = plot.Width / buckets.Count;
        var labels = buckets.Select(b => Text(b.Label)).ToList();
        var widest = labels.Max(l => l.Width) + 8;
        var every = Math.Max(1, (int)Math.Ceiling(widest / slot));
        for (var i = 0; i < labels.Count; i += every)
        {
            var label = labels[i];
            var centre = plot.Left + (i + 0.5) * slot;
            var x = Math.Clamp(centre - label.Width / 2, 0, Math.Max(0, Bounds.Width - label.Width));
            context.DrawText(label, new Point(x, plot.Bottom + 6));
        }
    }

    private void DrawHoverText(DrawingContext context, IReadOnlyList<UsageBucket> buckets)
    {
        if (_hoveredIndex is not { } index || index >= buckets.Count)
        {
            return;
        }

        var text = Text(buckets[index].Description);
        var plot = PlotArea;
        var centre = plot.Left + (index + 0.5) * (plot.Width / buckets.Count);
        var x = Math.Clamp(centre - text.Width / 2, 0, Math.Max(0, Bounds.Width - text.Width - 12));
        var box = new Rect(x, 4, text.Width + 12, text.Height + 8);
        context.DrawRectangle(TooltipBackground, new Pen(GridBrush, 1), box, 4, 4);
        context.DrawText(text, new Point(box.X + 6, box.Y + 4));
    }

    private int? IndexAt(Point point)
    {
        var buckets = Buckets;
        var plot = PlotArea;
        if (buckets is null || buckets.Count == 0 || plot.Width <= 0 || point.X < plot.Left || point.X >= plot.Right)
        {
            return null;
        }

        var index = (int)((point.X - plot.Left) / (plot.Width / buckets.Count));
        return index >= 0 && index < buckets.Count ? index : null;
    }

    private void SetHovered(int? index)
    {
        if (index != _hoveredIndex)
        {
            _hoveredIndex = index;
            InvalidateVisual();
        }
    }

    private FormattedText Text(string text) =>
        new(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Typeface.Default, FontSize, Foreground);

    /// <summary>Rounds the axis out to a 1, 2 or 5 step with about five grid lines.</summary>
    private static (double Min, double Max, double Step) NiceScale(double min, double max)
    {
        if (max - min < 1e-9)
        {
            max = min + 1;
        }

        var rough = (max - min) / 5;
        var magnitude = Math.Pow(10, Math.Floor(Math.Log10(rough)));
        var step = (rough / magnitude) switch
        {
            <= 1 => 1,
            <= 2 => 2,
            <= 5 => 5,
            _ => 10,
        } * magnitude;

        return (Math.Floor(min / step) * step, Math.Ceiling(max / step) * step, step);
    }
}
