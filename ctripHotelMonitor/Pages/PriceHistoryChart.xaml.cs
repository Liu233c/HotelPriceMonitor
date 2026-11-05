using ctripHotelMonitor.Core;
using LiveChartsCore;
using LiveChartsCore.Defaults;
using LiveChartsCore.Kernel.Sketches;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace ctripHotelMonitor.Pages;

/// <summary>
/// 价格历史折线图。
/// 图表最多保留 100 个点；默认视野 8 个点，可用鼠标滚轮随时向左滚动查看历史；
/// 有新数据（刷新）时自动滚动回最新的 8 个点。
/// </summary>
public sealed partial class PriceHistoryChart : UserControl
{
    /// <summary>图表最多显示的点数。</summary>
    private const int MaxPoints = 100;

    /// <summary>自动跟随最新数据时显示的窗口大小。</summary>
    private const int DefaultVisible = 8;

    private static readonly SKColor LineColor = new(76, 141, 255);

    private readonly LineSeries<DateTimePoint> _series = new()
    {
        GeometrySize = 9,
        GeometryStroke = new SolidColorPaint(LineColor, 2.5f),
        GeometryFill = new SolidColorPaint(LineColor),
        Stroke = new SolidColorPaint(LineColor, 2.5f),
        Fill = null,
        LineSmoothness = 0,
        DataLabelsPosition = LiveChartsCore.Measure.DataLabelsPosition.Top,
        DataLabelsFormatter = point => point.Model?.Value?.ToString("0", CultureInfo.InvariantCulture) ?? string.Empty,

        // 坐标轴为了不拥挤只显示时分秒；鼠标悬停查看某个点时仍给出完整日期，便于确认是哪一天的数据。
        XToolTipLabelFormatter = point => point.Model?.DateTime is DateTime time
            ? time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : string.Empty
    };

    /// <summary>
    /// X 轴：数值轴承载 DateTimePoint 的 ticks，Labeler 再转成时间标签，
    /// 这样同一分钟内的多次采样也能拉开距离（DateTimeAxis 的最小单位只到天）。
    /// 标签格式随视野是否跨天切换，避免每个刻度都重复显示日期。
    /// </summary>
    private readonly Axis _xAxis;
    private readonly Axis _yAxis;

    /// <summary>当前 X 轴的时间格式：同一视野内只显示时分秒，跨天才带日期。</summary>
    private string _xLabelFormat = "HH:mm:ss";

    private IReadOnlyList<PriceSample> _samples = Array.Empty<PriceSample>();

    /// <summary>当前视野左端在窗口数据中的索引。</summary>
    private int _windowStart;

    /// <summary>视野宽度（点数）。</summary>
    private int _visibleCount = DefaultVisible;

    /// <summary>补间动画时长。</summary>
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(650);

    /// <summary>
    /// Material Design 3 的 “emphasized decelerate” 曲线：cubic-bezier(0.05, 0.7, 0.1, 1)。
    /// 起步快、中段迅速减速、结尾几乎贴着 1 收平：比 CubicOut 少了收尾那一下“顿感”，
    /// 也不像 Back / Elastic 会过冲，适合需要精确读数的价格曲线。
    /// </summary>
    private static readonly Func<float, float> AnimationEasing = time => CubicBezier(time, 0.05f, 0.7f, 0.1f, 1f);

    public PriceHistoryChart()
    {
        InitializeComponent();

        // 横向时间轴：短标签更适合 8 个点的窄视野，跨天时再在 ApplyWindow 里换成带日期的格式。
        _xAxis = new Axis
        {
            Labeler = FormatTimeLabel,
            LabelsRotation = 0
        };

        _yAxis = new Axis
        {
            Labeler = value => value.ToString("0", CultureInfo.InvariantCulture)
        };

        ChartControl.Series = new ISeries[] { _series };
        ChartControl.XAxes = new ICartesianAxis[] { _xAxis };
        ChartControl.YAxes = new ICartesianAxis[] { _yAxis };

        // 只允许横向缩放/拖动；滚轮由我们自己处理（平移浏览历史）。
        ChartControl.ZoomMode = LiveChartsCore.Measure.ZoomAndPanMode.X;

        // 悬停提示：按 X 轴找最近的点，鼠标落在折线附近就能弹出，提示头里显示完整日期时间。
        ChartControl.FindingStrategy = LiveChartsCore.Measure.FindingStrategy.CompareOnlyXTakeClosest;

        ApplyAnimationSetting();
        ApplyThemeColors();

        ChartControl.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        ChartControl.DrawMargin = new LiveChartsCore.Measure.Margin(28, 30, 14, 34);

        ChartControl.PointerWheelChanged += ChartControl_PointerWheelChanged;
        ActualThemeChanged += (_, _) => ApplyThemeColors();
        Loaded += (_, _) =>
        {
            ApplyThemeColors();
            Redraw();
        };
    }

    /// <summary>输入数据（按时间升序），刷新后自动跟随最新 8 个点。</summary>
    public void SetData(IReadOnlyList<PriceSample>? samples)
    {
        _samples = samples ?? Array.Empty<PriceSample>();

        ApplyAnimationSetting();

        // 新数据到来：视野回到最新 8 个点。
        _visibleCount = DefaultVisible;
        _windowStart = int.MaxValue;

        Redraw();
    }

    /// <summary>
    /// 按“设置 → 外观”里的开关决定是否播放补间动画。
    /// 关闭时刷新是瞬时的，开启时数据点与标签按自定义缓出曲线过渡。
    /// </summary>
    private void ApplyAnimationSetting()
    {
        bool on = AppSettings.ChartAnimation;

        ChartControl.AnimationsSpeed = on ? AnimationDuration : TimeSpan.Zero;
        ChartControl.EasingFunction = on ? AnimationEasing : null;
        _series.AnimationsSpeed = on ? AnimationDuration : TimeSpan.Zero;
        _series.EasingFunction = on ? AnimationEasing : null;
        _xAxis.AnimationsSpeed = on ? AnimationDuration : TimeSpan.Zero;
    }

    /// <summary>
    /// 根据当前主题切换图表文字颜色：浅色模式下价格数字改用深色，避免白色数字看不见；
    /// 坐标轴文字和网格线也一起适配。
    /// </summary>
    private void ApplyThemeColors()
    {
        bool light = ActualTheme == ElementTheme.Light;
        SKColor labelColor = light ? new SKColor(24, 24, 24) : SKColors.White;
        SKColor axisColor = light ? new SKColor(90, 90, 90) : new SKColor(160, 160, 160);
        SKColor gridColor = light ? new SKColor(0, 0, 0, 30) : new SKColor(128, 128, 128, 60);

        _series.DataLabelsPaint = new SolidColorPaint(labelColor, 10);
        _xAxis.LabelsPaint = new SolidColorPaint(axisColor);
        _yAxis.LabelsPaint = new SolidColorPaint(axisColor);
        _xAxis.SeparatorsPaint = new SolidColorPaint(gridColor, 1);
        _yAxis.SeparatorsPaint = new SolidColorPaint(gridColor, 1);

        if (!IsLoaded) return;

        // 直接改 Paint 不会触发重绘：重新赋值一次序列/坐标轴让 LiveCharts 刷新，并保持当前视野。
        ChartControl.Series = new ISeries[] { _series };
        ChartControl.XAxes = new ICartesianAxis[] { _xAxis };
        ChartControl.YAxes = new ICartesianAxis[] { _yAxis };

        List<PriceSample> points = BuildPoints();
        if (points.Count > 0)
            ApplyWindow(points);
    }

    /// <summary>求 cubic-bezier(x1,y1,x2,y2) 在横轴 time 处的取值（牛顿迭代解 x(u)=time）。</summary>
    private static float CubicBezier(float time, float x1, float y1, float x2, float y2)
    {
        if (time <= 0f) return 0f;
        if (time >= 1f) return 1f;

        // 初值用 time 本身，5 次迭代足够收敛到 1e-4。
        float u = time;
        for (int i = 0; i < 5; i++)
        {
            float x = BezierValue(u, x1, x2) - time;
            if (MathF.Abs(x) < 1e-4f) break;

            float slope = BezierSlope(u, x1, x2);
            if (MathF.Abs(slope) < 1e-6f) break;

            u = Math.Clamp(u - x / slope, 0f, 1f);
        }

        return BezierValue(u, y1, y2);
    }

    /// <summary>端点固定为 (0,0) 与 (1,1) 的一维三次贝塞尔。</summary>
    private static float BezierValue(float u, float p1, float p2)
    {
        float inverse = 1f - u;
        return 3f * inverse * inverse * u * p1 + 3f * inverse * u * u * p2 + u * u * u;
    }

    private static float BezierSlope(float u, float p1, float p2)
    {
        float inverse = 1f - u;
        return 3f * inverse * inverse * p1 + 6f * inverse * u * (p2 - p1) + 3f * u * u * (1f - p2);
    }

    /// <summary>保留接口：窗口由“最新 8 个点”自动决定，这里不再需要时间参数。</summary>
    public void SetSchedule(DateTimeOffset? nextRefreshAt, TimeSpan interval)
    {
    }

    /// <summary>语言切换时刷新空数据提示。</summary>
    public void ApplyLanguage()
    {
        if (EmptyText.Visibility == Visibility.Visible)
            EmptyText.Text = AppLanguage.Get("Price.ChartEmpty");
    }

    /// <summary>鼠标滚轮：向左滚看更早的数据，向右滚回到更新的数据。</summary>
    private void ChartControl_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        List<PriceSample> points = BuildPoints();
        if (points.Count <= _visibleCount) return;

        int delta = e.GetCurrentPoint(ChartControl).Properties.MouseWheelDelta;
        if (delta == 0) return;

        // 一格滚轮 ≈ 视野宽度 1/4，至少 1 个点。
        int step = Math.Max(1, _visibleCount / 4);
        int direction = delta > 0 ? -1 : 1;

        int maxStart = Math.Max(0, points.Count - _visibleCount);
        int start = Math.Clamp(GetWindowStart(points.Count) + direction * step, 0, maxStart);
        if (start == _windowStart) return;

        _windowStart = start;
        ApplyWindow(points);
        e.Handled = true;
    }

    private int GetWindowStart(int pointCount)
    {
        int maxStart = Math.Max(0, pointCount - _visibleCount);
        return _windowStart == int.MaxValue ? maxStart : Math.Clamp(_windowStart, 0, maxStart);
    }

    private List<PriceSample> BuildPoints()
    {
        List<PriceSample> valid = _samples
            .Where(sample => sample.Price > 0)
            .OrderBy(sample => sample.Timestamp)
            .ToList();

        // 图表最多 100 个点。
        if (valid.Count > MaxPoints)
            valid = valid.Skip(valid.Count - MaxPoints).ToList();

        return valid;
    }

    private void Redraw()
    {
        List<PriceSample> points = BuildPoints();

        if (points.Count == 0)
        {
            ChartControl.Visibility = Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Visible;
            EmptyText.Text = AppLanguage.Get("Price.ChartEmpty");
            _series.Values = Array.Empty<DateTimePoint>();
            return;
        }

        ChartControl.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;

        // 数据不足 8 个点时，视野收窄到实际点数。
        _visibleCount = Math.Clamp(Math.Min(DefaultVisible, points.Count), 1, MaxPoints);
        _windowStart = int.MaxValue;   // 跟随最新

        _series.Values = points
            .Select(sample => new DateTimePoint(sample.Timestamp.LocalDateTime, sample.Price))
            .ToList();

        ApplyWindow(points);
    }

    /// <summary>把视野（起止 ticks）写到 X 轴，实现“滚动查看历史”。</summary>
    private void ApplyWindow(List<PriceSample> points)
    {
        if (points.Count == 0) return;

        int start = GetWindowStart(points.Count);
        int end = Math.Min(points.Count - 1, start + _visibleCount - 1);

        DateTime startTime = points[start].Timestamp.LocalDateTime;
        DateTime endTime = points[end].Timestamp.LocalDateTime;
        long startTick = startTime.Ticks;
        long endTick = endTime.Ticks;

        // 同一视野基本都在同一天：只显示时分秒，避免每个刻度都重复“11-05”。
        // 只有真的跨天才带日期，且日期只保留月-日，时间只到分钟。
        bool sameDay = startTime.Date == endTime.Date;
        string format = sameDay ? "HH:mm:ss" : "MM-dd HH:mm";
        if (_xLabelFormat != format)
        {
            _xLabelFormat = format;
            _xAxis.LabelsRotation = sameDay ? 0 : 20;
        }

        // 左右各留出半个点距，避免首尾点被裁在边界上。
        long spacing = points.Count > 1
            ? Math.Max(TimeSpan.FromSeconds(10).Ticks, (endTick - startTick) / Math.Max(1, end - start))
            : TimeSpan.FromSeconds(60).Ticks;

        _xAxis.MinLimit = startTick - spacing / 2;
        _xAxis.MaxLimit = endTick + spacing / 2;
    }

    /// <summary>把 DateTimePoint 的 ticks 转成当前视野需要的时间标签。</summary>
    private string FormatTimeLabel(double value)
    {
        if (value < DateTime.MinValue.Ticks || value > DateTime.MaxValue.Ticks) return string.Empty;
        return new DateTime((long)value).ToString(_xLabelFormat, CultureInfo.InvariantCulture);
    }
}

