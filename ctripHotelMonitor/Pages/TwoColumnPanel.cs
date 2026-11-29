using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using Windows.Foundation;

namespace ctripHotelMonitor.Pages;

/// <summary>
/// 支持 1 列 / 2 列无缝切换的独立等宽瀑布流面板（纯布局，不做自绘）。
/// 所有卡片始终保留在同一个面板实例中，单双列切换时不会销毁重建卡片，
/// 配合 Composition Implicit Offset 动画可让卡片连贯滑向新列与新行。
/// </summary>
public sealed partial class TwoColumnPanel : Panel
{
    private int _columns = 2;

    public int Columns
    {
        get => _columns;
        set
        {
            int normalized = value >= 2 ? 2 : 1;
            if (_columns == normalized) return;
            _columns = normalized;
            InvalidateMeasure();
        }
    }

    public double ColumnSpacing { get; set; } = 16;

    public double RowSpacing { get; set; } = 16;

    protected override Size MeasureOverride(Size availableSize)
    {
        int count = Children.Count;
        if (count == 0) return new Size(0, 0);

        bool finiteWidth = !double.IsInfinity(availableSize.Width) && !double.IsNaN(availableSize.Width);
        int cols = _columns >= 2 ? 2 : 1;
        double width = finiteWidth ? Math.Max(0, availableSize.Width) : 0;
        double colWidth = cols == 2
            ? Math.Max(0, (width - ColumnSpacing) / 2.0)
            : width;
        double measureWidth = finiteWidth ? colWidth : double.PositiveInfinity;

        double leftY = 0;
        double rightY = 0;
        double maxChildWidth = 0;

        for (int i = 0; i < count; i++)
        {
            UIElement child = Children[i];
            child.Measure(new Size(measureWidth, double.PositiveInfinity));
            double h = child.DesiredSize.Height;
            maxChildWidth = Math.Max(maxChildWidth, child.DesiredSize.Width);

            if (cols == 2 && i % 2 == 1)
            {
                if (rightY > 0) rightY += RowSpacing;
                rightY += h;
            }
            else
            {
                if (leftY > 0) leftY += RowSpacing;
                leftY += h;
            }
        }

        double desiredWidth = finiteWidth
            ? width
            : (cols == 2 ? maxChildWidth * 2 + ColumnSpacing : maxChildWidth);
        return new Size(desiredWidth, Math.Max(leftY, rightY));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        int count = Children.Count;
        if (count == 0) return finalSize;

        int cols = _columns >= 2 ? 2 : 1;
        double colWidth = cols == 2
            ? Math.Max(0, (finalSize.Width - ColumnSpacing) / 2.0)
            : Math.Max(0, finalSize.Width);

        double leftY = 0;
        double rightY = 0;

        for (int i = 0; i < count; i++)
        {
            UIElement child = Children[i];
            double h = child.DesiredSize.Height;

            if (cols == 2 && i % 2 == 1)
            {
                if (rightY > 0) rightY += RowSpacing;
                child.Arrange(new Rect(colWidth + ColumnSpacing, rightY, colWidth, h));
                rightY += h;
            }
            else
            {
                if (leftY > 0) leftY += RowSpacing;
                child.Arrange(new Rect(0, leftY, colWidth, h));
                leftY += h;
            }
        }

        return new Size(finalSize.Width, Math.Max(leftY, rightY));
    }
}

/// <summary>
/// 轻量自动换行流式布局面板，用于在价格方案行内排列权益/政策小胶囊标签（纯布局，不做自绘）。
/// </summary>
public sealed partial class FlowWrapPanel : Panel
{
    public double HorizontalSpacing { get; set; } = 6;

    public double VerticalSpacing { get; set; } = 6;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return new Size(0, 0);

        double maxWidth = double.IsInfinity(availableSize.Width) || double.IsNaN(availableSize.Width)
            ? double.PositiveInfinity
            : Math.Max(0, availableSize.Width);

        double lineWidth = 0;
        double lineHeight = 0;
        double totalWidth = 0;
        double totalHeight = 0;

        foreach (UIElement child in Children)
        {
            child.Measure(new Size(maxWidth, double.PositiveInfinity));
            Size desired = child.DesiredSize;

            double nextWidth = lineWidth > 0 ? lineWidth + HorizontalSpacing + desired.Width : desired.Width;
            if (lineWidth > 0 && nextWidth > maxWidth)
            {
                totalWidth = Math.Max(totalWidth, lineWidth);
                totalHeight += lineHeight + VerticalSpacing;
                lineWidth = desired.Width;
                lineHeight = desired.Height;
            }
            else
            {
                lineWidth = nextWidth;
                lineHeight = Math.Max(lineHeight, desired.Height);
            }
        }

        totalWidth = Math.Max(totalWidth, lineWidth);
        totalHeight += lineHeight;
        return new Size(totalWidth, totalHeight);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (Children.Count == 0) return finalSize;

        double maxWidth = Math.Max(0, finalSize.Width);
        double x = 0;
        double y = 0;
        double lineHeight = 0;

        foreach (UIElement child in Children)
        {
            Size desired = child.DesiredSize;
            double nextX = x > 0 ? x + HorizontalSpacing + desired.Width : desired.Width;

            if (x > 0 && nextX > maxWidth)
            {
                x = 0;
                y += lineHeight + VerticalSpacing;
                lineHeight = 0;
            }

            double drawX = x > 0 ? x + HorizontalSpacing : 0;
            double drawWidth = Math.Min(desired.Width, Math.Max(0, maxWidth - drawX));
            child.Arrange(new Rect(drawX, y, drawWidth, desired.Height));

            x = drawX + drawWidth;
            lineHeight = Math.Max(lineHeight, desired.Height);
        }

        return new Size(finalSize.Width, y + lineHeight);
    }
}
