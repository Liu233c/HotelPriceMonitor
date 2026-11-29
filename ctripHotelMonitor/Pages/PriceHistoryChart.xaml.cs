using ctripHotelMonitor.Core;
using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Windows.Foundation;
using Windows.UI;

namespace ctripHotelMonitor.Pages;

/// <summary>
/// WinUI 3 原生矢量价格历史折线图（零第三方依赖）。
/// 图表最多保留 100 个点；默认视野为最新的 8 个点（按采样序号等距排布，避免跨夜空档挤压或相邻刷新重叠），
/// 可用鼠标滚轮或左键拖动查看历史；刷新时自动平滑移动到最新的 8 个点。
/// </summary>
public sealed partial class PriceHistoryChart : UserControl
{
    /// <summary>图表最多显示的点数。</summary>
    private const int MaxPoints = 100;

    /// <summary>自动跟随最新数据时显示的窗口大小。</summary>
    private const int DefaultVisible = 8;

    /// <summary>补间动画时长。</summary>
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(650);

    private static readonly Size InfiniteSize = new(double.PositiveInfinity, double.PositiveInfinity);

    private IReadOnlyList<PriceSample> _samples = Array.Empty<PriceSample>();
    private List<PriceSample> _points = new();
    private double _targetPrice;

    /// <summary>当前视野左端在窗口数据中的索引。</summary>
    private int _windowStart;

    /// <summary>视野宽度（点数）。</summary>
    private int _visibleCount = DefaultVisible;

    // 动画状态（基于 CompositionTarget.Rendering + cubic-bezier(0.05, 0.7, 0.1, 1)）
    private bool _renderHooked;
    private double _curMinX, _curMaxX;
    private double _fromMinX, _fromMaxX;
    private double _toMinX, _toMaxX;
    private long _xAnimStartTicks;
    private bool _xAnimActive;

    private double _curMinY, _curMaxY;
    private double _fromMinY, _fromMaxY;
    private double _toMinY, _toMaxY;
    private long _yAnimStartTicks;
    private bool _yAnimActive;

    private float _revealProgress = 1f;
    private long _revealStartTicks;
    private bool _revealActive;

    private readonly List<long> _labelFadeStartTicks = new();
    private bool _labelFadeActive;

    // 鼠标拖动与悬停状态
    private bool _isDragging;
    private uint _dragPointerId;
    private double _dragStartPixelX;
    private double _dragStartMinX;
    private double _lastPlotLeft;
    private double _lastPlotWidth = 1;
    private double _lastPlotTop;
    private double _lastPlotBottom;
    private bool _isPointerInside;
    private Point _lastPointerPos;
    private int _hoveredIndex = -1;
    private int _hoverAnimVersion;

    // 主题画刷缓存（避免每帧重新分配 SolidColorBrush）
    private SolidColorBrush _curveBrush = new(Color.FromArgb(255, 0, 95, 184));
    private SolidColorBrush _labelBrush = new(Color.FromArgb(255, 24, 24, 24));
    private SolidColorBrush _axisBrush = new(Color.FromArgb(255, 90, 90, 90));
    private SolidColorBrush _gridBrush = new(Color.FromArgb(30, 0, 0, 0));
    private SolidColorBrush _targetBrush = new(Color.FromArgb(204, 0, 95, 184));
    private SolidColorBrush _guideBrush = new(Color.FromArgb(70, 0, 0, 0));

    // 轻量级元素池，动画与拖动期间零额外分配
    private readonly List<Line> _yGridPool = new();
    private readonly List<TextBlock> _yLabelPool = new();
    private readonly List<Line> _xGridPool = new();
    private readonly List<TextBlock> _xLabelPool = new();
    private readonly List<Ellipse> _dotPool = new();
    private readonly List<TextBlock> _priceLabelPool = new();

    public PriceHistoryChart()
    {
        InitializeComponent();

        ApplyThemeColors();

        ElementCompositionPreview.SetIsTranslationEnabled(TooltipCard, true);
        ElementCompositionPreview.SetIsTranslationEnabled(HoverGuideLine, true);

        ChartHost.SizeChanged += (_, _) => RenderChart();
        ChartHost.PointerWheelChanged += ChartHost_PointerWheelChanged;
        ChartHost.PointerPressed += ChartHost_PointerPressed;
        ChartHost.PointerMoved += ChartHost_PointerMoved;
        ChartHost.PointerReleased += ChartHost_PointerReleased;
        ChartHost.PointerCaptureLost += ChartHost_PointerCaptureLost;
        ChartHost.PointerExited += ChartHost_PointerExited;

        ActualThemeChanged += (_, _) => ApplyThemeColors();
        Loaded += (_, _) =>
        {
            ApplyThemeColors();
            Redraw(animateReveal: false);
        };
        Unloaded += (_, _) => StopRenderLoop();
    }

    /// <summary>输入数据（按时间升序）及预期目标价，刷新后自动跟随最新 8 个点。</summary>
    public void SetData(IReadOnlyList<PriceSample>? samples, double targetPrice = 0)
    {
        _samples = samples ?? Array.Empty<PriceSample>();
        _targetPrice = targetPrice > 0 ? targetPrice : 0;

        // 新数据到来：视野回到最新 8 个点。
        _visibleCount = DefaultVisible;
        _windowStart = int.MaxValue;

        Redraw(animateReveal: IsLoaded);
    }

    /// <summary>仅更新预期价格参考线与顶部汇总条，不重置当前滚轮视野。</summary>
    public void SetTargetPrice(double targetPrice)
    {
        double normalized = targetPrice > 0 ? targetPrice : 0;
        if (Math.Abs(normalized - _targetPrice) < 0.0001) return;

        _targetPrice = normalized;
        UpdateYRangeTarget(animate: IsLoaded && AppSettings.ChartAnimation);
        UpdateSummaryBar();
        RenderChart();
    }

    /// <summary>语言切换时刷新空数据提示、汇总条与目标参考线标签。</summary>
    public void ApplyLanguage()
    {
        if (EmptyText.Visibility == Visibility.Visible)
            EmptyText.Text = AppLanguage.Get("Price.ChartEmpty");

        UpdateSummaryBar();
        RenderChart();
    }

    /// <summary>
    /// Material Design 3 的 “emphasized decelerate” 曲线：cubic-bezier(0.05, 0.7, 0.1, 1)。
    /// 起步快、中段迅速减速、结尾几乎贴着 1 收平：比 CubicOut 少了收尾那一下“顿感”，
    /// 也不像 Back / Elastic 会过冲，适合需要精确读数的价格曲线。
    /// </summary>
    private static float AnimationEasing(float time) => CubicBezier(time, 0.05f, 0.7f, 0.1f, 1f);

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

    /// <summary>
    /// 根据当前主题切换图表配色：价格曲线取 WinUI 自带强调色，
    /// 坐标轴、网格、目标线、数据标签与悬浮框同步适配浅/深色主题。
    /// </summary>
    private void ApplyThemeColors()
    {
        bool light = ActualTheme == ElementTheme.Light;
        Color curveColor = GetCurveColor(light);
        Color labelColor = light ? Color.FromArgb(255, 24, 24, 24) : Microsoft.UI.Colors.White;
        Color axisColor = light ? Color.FromArgb(255, 90, 90, 90) : Color.FromArgb(255, 160, 160, 160);
        Color gridColor = light ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(60, 128, 128, 128);
        Color guideColor = light ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(85, 255, 255, 255);
        Color targetColor = GetThemeColor(
            "AccentFillColorTertiaryBrush",
            "AccentFillColorSecondaryBrush",
            light ? Color.FromArgb(204, 0, 95, 184) : Color.FromArgb(204, 96, 205, 255));

        _curveBrush = new SolidColorBrush(curveColor);
        _labelBrush = new SolidColorBrush(labelColor);
        _axisBrush = new SolidColorBrush(axisColor);
        _gridBrush = new SolidColorBrush(gridColor);
        _targetBrush = new SolidColorBrush(targetColor);
        _guideBrush = new SolidColorBrush(guideColor);

        PricePolyline.Stroke = _curveBrush;
        TargetLine.Stroke = _targetBrush;
        TargetLabel.Foreground = _targetBrush;
        TooltipColorDot.Fill = _curveBrush;
        HoverGuideLine.Stroke = _guideBrush;

        foreach (Line line in _yGridPool) line.Stroke = _gridBrush;
        foreach (Line line in _xGridPool) line.Stroke = _gridBrush;
        foreach (TextBlock tb in _yLabelPool) tb.Foreground = _axisBrush;
        foreach (TextBlock tb in _xLabelPool) tb.Foreground = _axisBrush;
        foreach (Ellipse dot in _dotPool) dot.Fill = _curveBrush;
        foreach (TextBlock tb in _priceLabelPool) tb.Foreground = _labelBrush;

        UpdateSummaryBar();

        if (IsLoaded && _points.Count > 0)
            RenderChart();
    }

    private Color GetCurveColor(bool light) =>
        GetThemeColor(
            "AccentFillColorDefaultBrush",
            light ? "SystemAccentColorDark1" : "SystemAccentColorLight2",
            light ? Color.FromArgb(255, 0, 95, 184) : Color.FromArgb(255, 96, 205, 255));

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

    private static bool IsSameSeriesRefresh(List<PriceSample> previous, List<PriceSample> next)
    {
        if (previous.Count == 0 || next.Count < previous.Count)
            return false;

        return previous[0].Timestamp == next[0].Timestamp &&
               previous[^1].Timestamp == next[previous.Count - 1].Timestamp;
    }

    private void Redraw(bool animateReveal = false)
    {
        List<PriceSample> previousPoints = _points;
        List<PriceSample> points = BuildPoints();
        bool sameSeriesRefresh = IsSameSeriesRefresh(previousPoints, points);
        _points = points;

        if (points.Count == 0)
        {
            StopRenderLoop();
            HideHoverAndTooltip();
            SummaryBar.Visibility = Visibility.Collapsed;
            ChartHost.Visibility = Visibility.Collapsed;
            EmptyText.Visibility = Visibility.Visible;
            EmptyText.Text = AppLanguage.Get("Price.ChartEmpty");
            _labelFadeStartTicks.Clear();
            if (animateReveal)
                UiHelpers.PlaySubtleFadeUp(EmptyText, 6f, 200);
            return;
        }

        bool wasEmpty = ChartHost.Visibility != Visibility.Visible;
        ChartHost.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;

        bool playAnim = animateReveal && AppSettings.ChartAnimation;
        long now = Stopwatch.GetTimestamp();

        // 维护每个点上方价格标签的淡入时刻：同房型刷新时仅新增点淡入，已有标签保持不闪烁。
        if (sameSeriesRefresh && _labelFadeStartTicks.Count == previousPoints.Count)
        {
            for (int i = previousPoints.Count; i < points.Count; i++)
            {
                _labelFadeStartTicks.Add(playAnim ? now : 0);
                if (playAnim) _labelFadeActive = true;
            }
        }
        else
        {
            HideHoverAndTooltip();
            _labelFadeStartTicks.Clear();
            for (int i = 0; i < points.Count; i++)
                _labelFadeStartTicks.Add(playAnim ? now : 0);
            _labelFadeActive = playAnim;
        }

        // 数据不足 8 个点时，视野收窄到实际点数；刷新始终移动到最新的 8 个点。
        _visibleCount = Math.Clamp(Math.Min(DefaultVisible, points.Count), 1, MaxPoints);
        _windowStart = int.MaxValue;

        int start = GetWindowStart(points.Count);
        int end = Math.Min(points.Count - 1, start + _visibleCount - 1);
        double targetMinX = start - 0.5;
        double targetMaxX = end + 0.5;

        if (sameSeriesRefresh && playAnim && !wasEmpty)
        {
            SetXRangeTarget(targetMinX, targetMaxX, animate: true);
        }
        else
        {
            SetXRangeTarget(targetMinX, targetMaxX, animate: false);
        }

        UpdateYRangeTarget(animate: sameSeriesRefresh && playAnim && !wasEmpty);

        // 切换房型或从空态出现时，折线自下平滑展开；同房型增量刷新保留平滑横向平移。
        if (playAnim && (!sameSeriesRefresh || wasEmpty))
        {
            _revealActive = true;
            _revealStartTicks = now;
            _revealProgress = 0f;
        }
        else
        {
            _revealActive = false;
            _revealProgress = 1f;
        }

        UpdateSummaryBar();

        if (_xAnimActive || _yAnimActive || _revealActive || _labelFadeActive)
            EnsureRenderLoop();
        else
            StopRenderLoop();

        RenderChart();

        if (animateReveal && (!sameSeriesRefresh || wasEmpty))
        {
            UiHelpers.PlaySubtleFadeUp(SummaryBar, 6f, 220);
            UiHelpers.PlaySubtleFadeUp(ChartHost, 8f, 260);
        }
    }

    private void SetXRangeTarget(double minX, double maxX, bool animate)
    {
        if (!animate || !AppSettings.ChartAnimation)
        {
            _xAnimActive = false;
            _curMinX = _fromMinX = _toMinX = minX;
            _curMaxX = _fromMaxX = _toMaxX = maxX;
            return;
        }

        _fromMinX = _curMinX;
        _fromMaxX = _curMaxX;
        _toMinX = minX;
        _toMaxX = maxX;
        _xAnimStartTicks = Stopwatch.GetTimestamp();
        _xAnimActive = Math.Abs(_toMinX - _fromMinX) > 1e-4 || Math.Abs(_toMaxX - _fromMaxX) > 1e-4;
        if (_xAnimActive)
            EnsureRenderLoop();
    }

    private void UpdateYRangeTarget(bool animate)
    {
        if (_points.Count == 0) return;

        double minPrice = _points.Min(p => p.Price);
        double maxPrice = _points.Max(p => p.Price);
        double targetMinY;
        double targetMaxY;

        // 仅当目标价处于样本价合理区间内时，将其纳入 Y 轴范围，避免极端输入把折线压成直线。
        if (_targetPrice > 0 && _targetPrice >= minPrice * 0.5 && _targetPrice <= maxPrice * 1.5)
        {
            double low = Math.Min(minPrice, _targetPrice);
            double high = Math.Max(maxPrice, _targetPrice);
            double pad = Math.Max(10, (high - low) * 0.25);
            targetMinY = Math.Max(0, Math.Floor(low - pad));
            targetMaxY = Math.Ceiling(high + pad);
        }
        else
        {
            double span = maxPrice - minPrice;
            double pad = span > 0 ? Math.Max(10, span * 0.2) : Math.Max(10, minPrice * 0.15);
            targetMinY = Math.Max(0, Math.Floor(minPrice - pad));
            targetMaxY = Math.Ceiling(maxPrice + pad);
        }

        if (targetMaxY - targetMinY < 4)
            targetMaxY = targetMinY + 4;

        if (!animate || !AppSettings.ChartAnimation)
        {
            _yAnimActive = false;
            _curMinY = _fromMinY = _toMinY = targetMinY;
            _curMaxY = _fromMaxY = _toMaxY = targetMaxY;
            return;
        }

        _fromMinY = _curMinY;
        _fromMaxY = _curMaxY;
        _toMinY = targetMinY;
        _toMaxY = targetMaxY;
        _yAnimStartTicks = Stopwatch.GetTimestamp();
        _yAnimActive = Math.Abs(_toMinY - _fromMinY) > 1e-4 || Math.Abs(_toMaxY - _fromMaxY) > 1e-4;
        if (_yAnimActive)
            EnsureRenderLoop();
    }

    private void EnsureRenderLoop()
    {
        if (_renderHooked) return;
        CompositionTarget.Rendering += OnCompositionRendering;
        _renderHooked = true;
    }

    private void StopRenderLoop()
    {
        if (!_renderHooked) return;
        CompositionTarget.Rendering -= OnCompositionRendering;
        _renderHooked = false;
    }

    private void OnCompositionRendering(object? sender, object e)
    {
        if (_points.Count == 0 || ChartHost.Visibility != Visibility.Visible)
        {
            StopRenderLoop();
            return;
        }

        long now = Stopwatch.GetTimestamp();
        double durationSeconds = AnimationDuration.TotalSeconds;

        if (_xAnimActive)
        {
            float rawT = (float)Math.Clamp((now - _xAnimStartTicks) / (double)Stopwatch.Frequency / durationSeconds, 0.0, 1.0);
            float eased = AnimationEasing(rawT);
            _curMinX = _fromMinX + (_toMinX - _fromMinX) * eased;
            _curMaxX = _fromMaxX + (_toMaxX - _fromMaxX) * eased;
            if (rawT >= 1f)
            {
                _curMinX = _toMinX;
                _curMaxX = _toMaxX;
                _xAnimActive = false;
            }
        }

        if (_yAnimActive)
        {
            float rawT = (float)Math.Clamp((now - _yAnimStartTicks) / (double)Stopwatch.Frequency / durationSeconds, 0.0, 1.0);
            float eased = AnimationEasing(rawT);
            _curMinY = _fromMinY + (_toMinY - _fromMinY) * eased;
            _curMaxY = _fromMaxY + (_toMaxY - _fromMaxY) * eased;
            if (rawT >= 1f)
            {
                _curMinY = _toMinY;
                _curMaxY = _toMaxY;
                _yAnimActive = false;
            }
        }

        if (_revealActive)
        {
            float rawT = (float)Math.Clamp((now - _revealStartTicks) / (double)Stopwatch.Frequency / durationSeconds, 0.0, 1.0);
            _revealProgress = AnimationEasing(rawT);
            if (rawT >= 1f)
            {
                _revealProgress = 1f;
                _revealActive = false;
            }
        }

        if (_labelFadeActive)
        {
            bool anyRemaining = false;
            for (int i = 0; i < _labelFadeStartTicks.Count; i++)
            {
                long startTicks = _labelFadeStartTicks[i];
                if (startTicks <= 0) continue;
                double elapsed = (now - startTicks) / (double)Stopwatch.Frequency;
                if (elapsed < durationSeconds)
                    anyRemaining = true;
                else
                    _labelFadeStartTicks[i] = 0;
            }
            _labelFadeActive = anyRemaining;
        }

        RenderChart();

        if (!_xAnimActive && !_yAnimActive && !_revealActive && !_labelFadeActive)
            StopRenderLoop();
    }

    private void RenderChart()
    {
        if (_points.Count == 0 || ChartHost.Visibility != Visibility.Visible)
            return;

        double totalWidth = ChartHost.ActualWidth;
        double totalHeight = ChartHost.ActualHeight;
        if (totalWidth < 40 || totalHeight < 40)
            return;

        // 确定当前视野内的时间标签格式：同天 HH:mm:ss，跨天两行 MM-dd / HH:mm
        int visFirst = Math.Clamp((int)Math.Ceiling(_curMinX - 0.01), 0, _points.Count - 1);
        int visLast = Math.Clamp((int)Math.Floor(_curMaxX + 0.01), 0, _points.Count - 1);
        if (visLast < visFirst) visLast = visFirst;

        bool sameDay = _points[visFirst].Timestamp.LocalDateTime.Date == _points[visLast].Timestamp.LocalDateTime.Date;
        string xFormat = sameDay ? "HH:mm:ss" : "MM-dd\nHH:mm";

        // 计算 Y 轴刻度并自动测量左边距与底边距
        List<double> yTicks = ComputeNiceYTicks(_curMinY, _curMaxY);
        double maxYLabelWidth = 24;
        foreach (double tick in yTicks)
        {
            Size sz = MeasureAxisText(tick.ToString("0", CultureInfo.InvariantCulture), 11);
            if (sz.Width > maxYLabelWidth)
                maxYLabelWidth = sz.Width;
        }

        string sampleXText = sameDay ? "00:00:00" : "00-00\n00:00";
        Size sampleXSize = MeasureAxisText(sampleXText, 11);

        double leftMargin = Math.Ceiling(maxYLabelWidth) + 14;
        double topMargin = 30;
        double rightMargin = 16;
        double bottomMargin = Math.Ceiling(sampleXSize.Height) + 14;

        double plotLeft = leftMargin;
        double plotTop = topMargin;
        double plotRight = Math.Max(plotLeft + 20, totalWidth - rightMargin);
        double plotBottom = Math.Max(plotTop + 20, totalHeight - bottomMargin);
        double plotWidth = plotRight - plotLeft;
        double plotHeight = plotBottom - plotTop;

        _lastPlotLeft = plotLeft;
        _lastPlotWidth = plotWidth;
        _lastPlotTop = plotTop;
        _lastPlotBottom = plotBottom;

        double xSpan = Math.Max(1e-6, _curMaxX - _curMinX);
        double ySpan = Math.Max(1e-6, _curMaxY - _curMinY);

        double MapX(double index) => plotLeft + (index - _curMinX) / xSpan * plotWidth;
        double MapY(double price) => plotBottom - (price - _curMinY) / ySpan * plotHeight;

        // 裁剪绘图区：横向严守 [plotLeft, plotRight]，纵向允许上方点标签自然伸展至 0
        PlotLayer.Clip = new RectangleGeometry
        {
            Rect = new Rect(plotLeft, 0, plotWidth, plotBottom + 6)
        };

        // 1. 绘制 Y 轴网格线与价格刻度
        int yCount = yTicks.Count;
        EnsurePoolSize(_yGridPool, GridLayer, yCount, () => new Line { Stroke = _gridBrush, StrokeThickness = 1 });
        EnsurePoolSize(_yLabelPool, GridLayer, yCount, () => new TextBlock
        {
            FontSize = 11,
            Foreground = _axisBrush
        });

        for (int i = 0; i < yCount; i++)
        {
            double tick = yTicks[i];
            double y = MapY(tick);
            Line line = _yGridPool[i];
            line.X1 = plotLeft;
            line.X2 = plotRight;
            line.Y1 = y;
            line.Y2 = y;
            line.Visibility = Visibility.Visible;

            TextBlock lbl = _yLabelPool[i];
            lbl.Text = tick.ToString("0", CultureInfo.InvariantCulture);
            lbl.Measure(InfiniteSize);
            Canvas.SetLeft(lbl, Math.Max(2, plotLeft - 8 - lbl.DesiredSize.Width));
            Canvas.SetTop(lbl, y - lbl.DesiredSize.Height / 2.0);
            lbl.Visibility = Visibility.Visible;
        }
        CollapseExcess(_yGridPool, yCount);
        CollapseExcess(_yLabelPool, yCount);

        // 2. 绘制 X 轴垂直网格线与时间刻度
        int tickStart = Math.Max(0, (int)Math.Floor(_curMinX));
        int tickEnd = Math.Min(_points.Count - 1, (int)Math.Ceiling(_curMaxX));
        int xGridNeeded = Math.Max(0, tickEnd - tickStart + 1);
        EnsurePoolSize(_xGridPool, GridLayer, xGridNeeded, () => new Line { Stroke = _gridBrush, StrokeThickness = 1 });
        EnsurePoolSize(_xLabelPool, GridLayer, xGridNeeded, () => new TextBlock
        {
            FontSize = 11,
            Foreground = _axisBrush,
            TextAlignment = TextAlignment.Center
        });

        int xPoolIdx = 0;
        for (int i = tickStart; i <= tickEnd; i++)
        {
            double x = MapX(i);

            Line vLine = _xGridPool[xPoolIdx];
            if (x >= plotLeft - 0.5 && x <= plotRight + 0.5)
            {
                vLine.X1 = x;
                vLine.X2 = x;
                vLine.Y1 = plotTop;
                vLine.Y2 = plotBottom;
                vLine.Visibility = Visibility.Visible;
            }
            else
            {
                vLine.Visibility = Visibility.Collapsed;
            }

            double edgeOpacity = 1.0;
            if (x < plotLeft)
                edgeOpacity = Math.Clamp(1.0 - (plotLeft - x) / 24.0, 0.0, 1.0);
            else if (x > plotRight)
                edgeOpacity = Math.Clamp(1.0 - (x - plotRight) / 24.0, 0.0, 1.0);

            TextBlock xLbl = _xLabelPool[xPoolIdx];
            if (edgeOpacity > 0.02)
            {
                xLbl.Text = _points[i].Timestamp.LocalDateTime.ToString(xFormat, CultureInfo.InvariantCulture);
                xLbl.Measure(InfiniteSize);
                Canvas.SetLeft(xLbl, x - xLbl.DesiredSize.Width / 2.0);
                Canvas.SetTop(xLbl, plotBottom + 8);
                xLbl.Opacity = edgeOpacity;
                xLbl.Visibility = Visibility.Visible;
            }
            else
            {
                xLbl.Visibility = Visibility.Collapsed;
            }

            xPoolIdx++;
        }
        CollapseExcess(_xGridPool, xPoolIdx);
        CollapseExcess(_xLabelPool, xPoolIdx);

        // 3. 绘制目标价水平虚线与「目标 ¥xxx」标签
        if (_targetPrice > 0)
        {
            double targetY = MapY(_targetPrice);
            if (targetY >= 4 && targetY <= plotBottom)
            {
                TargetLine.X1 = plotLeft;
                TargetLine.X2 = plotRight;
                TargetLine.Y1 = targetY;
                TargetLine.Y2 = targetY;
                TargetLine.Visibility = Visibility.Visible;

                TargetLabel.Text = AppLanguage.Format(
                    "Price.ChartTarget",
                    _targetPrice.ToString("0.##", CultureInfo.InvariantCulture));
                TargetLabel.Measure(InfiniteSize);
                double lblX = plotLeft + 6;
                double lblY = targetY - TargetLabel.DesiredSize.Height - 3;
                if (lblY < 2)
                    lblY = targetY + 3;
                Canvas.SetLeft(TargetLabel, lblX);
                Canvas.SetTop(TargetLabel, lblY);
                TargetLabel.Visibility = Visibility.Visible;
            }
            else
            {
                TargetLine.Visibility = Visibility.Collapsed;
                TargetLabel.Visibility = Visibility.Collapsed;
            }
        }
        else
        {
            TargetLine.Visibility = Visibility.Collapsed;
            TargetLabel.Visibility = Visibility.Collapsed;
        }

        // 4. 绘制折线、实心数据点与点上方价格标签
        int lineStart = Math.Max(0, tickStart - 1);
        int lineEnd = Math.Min(_points.Count - 1, tickEnd + 1);
        var linePoints = new PointCollection();
        int pointPoolIdx = 0;
        int neededPoints = Math.Max(0, lineEnd - lineStart + 1);

        EnsurePoolSize(_dotPool, PlotLayer, neededPoints, () =>
        {
            var dot = new Ellipse
            {
                Width = 9,
                Height = 9,
                Fill = _curveBrush
            };
            ElementCompositionPreview.GetElementVisual(dot).CenterPoint = new Vector3(4.5f, 4.5f, 0f);
            return dot;
        });
        EnsurePoolSize(_priceLabelPool, PlotLayer, neededPoints, () => new TextBlock
        {
            FontSize = 12,
            Foreground = _labelBrush,
            TextAlignment = TextAlignment.Center
        });

        long now = Stopwatch.GetTimestamp();
        double durationSec = AnimationDuration.TotalSeconds;

        for (int i = lineStart; i <= lineEnd; i++)
        {
            double x = MapX(i);
            double finalPrice = _points[i].Price;
            double animPrice = _revealActive
                ? _curMinY + (finalPrice - _curMinY) * _revealProgress
                : finalPrice;
            double y = MapY(animPrice);
            double finalY = MapY(finalPrice);

            linePoints.Add(new Point(x, y));

            Ellipse dot = _dotPool[pointPoolIdx];
            if (dot.Tag is not int prevIdx || prevIdx != i)
            {
                dot.Tag = i;
                Visual dotVisual = ElementCompositionPreview.GetElementVisual(dot);
                dotVisual.StopAnimation("Scale");
                dotVisual.Scale = i == _hoveredIndex ? HoveredDotScale : Vector3.One;
            }
            Canvas.SetLeft(dot, x - 4.5);
            Canvas.SetTop(dot, y - 4.5);
            dot.Visibility = Visibility.Visible;

            TextBlock pLbl = _priceLabelPool[pointPoolIdx];
            pLbl.Text = finalPrice.ToString("0", CultureInfo.InvariantCulture);
            pLbl.Measure(InfiniteSize);
            Canvas.SetLeft(pLbl, x - pLbl.DesiredSize.Width / 2.0);
            Canvas.SetTop(pLbl, Math.Max(2, finalY - pLbl.DesiredSize.Height - 8));

            double labelOpacity = 1.0;
            if (i < _labelFadeStartTicks.Count && _labelFadeStartTicks[i] > 0 && AppSettings.ChartAnimation)
            {
                float rawT = (float)Math.Clamp((now - _labelFadeStartTicks[i]) / (double)Stopwatch.Frequency / durationSec, 0.0, 1.0);
                labelOpacity = AnimationEasing(rawT);
            }
            pLbl.Opacity = labelOpacity;
            pLbl.Visibility = Visibility.Visible;

            pointPoolIdx++;
        }

        PricePolyline.Points = linePoints;
        PricePolyline.Visibility = linePoints.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;
        for (int i = pointPoolIdx; i < _dotPool.Count; i++)
        {
            _dotPool[i].Tag = null;
            Visual dotVisual = ElementCompositionPreview.GetElementVisual(_dotPool[i]);
            dotVisual.StopAnimation("Scale");
            dotVisual.Scale = Vector3.One;
        }
        CollapseExcess(_dotPool, pointPoolIdx);
        CollapseExcess(_priceLabelPool, pointPoolIdx);

        // 若指针正在图内悬停，同步更新悬浮提示位置
        if (_isPointerInside && !_isDragging)
            UpdateHoverAt(_lastPointerPos, fromRender: true);
    }

    private static List<double> ComputeNiceYTicks(double minY, double maxY)
    {
        double span = Math.Max(1.0, maxY - minY);
        double rawStep = span / 4.5;
        double mag = Math.Pow(10, Math.Floor(Math.Log10(rawStep)));
        double norm = rawStep / mag;
        double niceNorm = norm <= 1.2 ? 1 : norm <= 2.5 ? 2 : norm <= 5.5 ? 5 : 10;
        double step = Math.Max(1.0, niceNorm * mag);

        double start = Math.Ceiling(minY / step) * step;
        var ticks = new List<double>();
        for (double v = start; v <= maxY + step * 0.001; v += step)
            ticks.Add(v);

        if (ticks.Count == 0)
            ticks.Add(Math.Round((minY + maxY) * 0.5));

        return ticks;
    }

    private readonly TextBlock _measureProbe = new();

    private Size MeasureAxisText(string text, double fontSize)
    {
        _measureProbe.FontSize = fontSize;
        _measureProbe.Text = text;
        _measureProbe.Measure(InfiniteSize);
        return _measureProbe.DesiredSize;
    }

    private static void EnsurePoolSize<T>(List<T> pool, Panel host, int count, Func<T> factory) where T : UIElement
    {
        while (pool.Count < count)
        {
            T item = factory();
            item.Visibility = Visibility.Collapsed;
            pool.Add(item);
            host.Children.Add(item);
        }
    }

    private static void CollapseExcess<T>(List<T> pool, int usedCount) where T : UIElement
    {
        for (int i = usedCount; i < pool.Count; i++)
            pool[i].Visibility = Visibility.Collapsed;
    }

    /// <summary>鼠标滚轮：向左滚看更早的数据，向右滚回到更新的数据。</summary>
    private void ChartHost_PointerWheelChanged(object sender, PointerRoutedEventArgs e)
    {
        List<PriceSample> points = _points;
        if (points.Count <= _visibleCount) return;

        int delta = e.GetCurrentPoint(ChartHost).Properties.MouseWheelDelta;
        if (delta == 0) return;

        int step = Math.Max(1, _visibleCount / 4);
        int direction = delta > 0 ? -1 : 1;

        int maxStart = Math.Max(0, points.Count - _visibleCount);
        int currentStart = Math.Clamp((int)Math.Round(_toMinX + 0.5), 0, maxStart);
        int start = Math.Clamp(currentStart + direction * step, 0, maxStart);
        if (start == currentStart && _windowStart == start) return;

        _windowStart = start;
        int end = Math.Min(points.Count - 1, start + _visibleCount - 1);
        SetXRangeTarget(start - 0.5, end + 0.5, animate: AppSettings.ChartAnimation);
        RenderChart();
        e.Handled = true;
    }

    private void ChartHost_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (_points.Count <= _visibleCount) return;

        PointerPoint pt = e.GetCurrentPoint(ChartHost);
        if (!pt.Properties.IsLeftButtonPressed) return;

        _isDragging = true;
        _dragPointerId = e.Pointer.PointerId;
        _dragStartPixelX = pt.Position.X;
        _dragStartMinX = _curMinX;
        _xAnimActive = false;

        HideHoverAndTooltip();
        ChartHost.CapturePointer(e.Pointer);
        e.Handled = true;
    }

    private void ChartHost_PointerMoved(object sender, PointerRoutedEventArgs e)
    {
        PointerPoint pt = e.GetCurrentPoint(ChartHost);
        _lastPointerPos = pt.Position;
        _isPointerInside = true;

        if (_isDragging)
        {
            if (_points.Count <= _visibleCount) return;

            double deltaPixels = pt.Position.X - _dragStartPixelX;
            double span = Math.Max(1.0, _curMaxX - _curMinX);
            double deltaIndices = -deltaPixels / Math.Max(1.0, _lastPlotWidth) * span;

            double minAllowed = -0.5;
            double maxAllowed = Math.Max(-0.5, _points.Count - _visibleCount - 0.5);
            double newMinX = Math.Clamp(_dragStartMinX + deltaIndices, minAllowed, maxAllowed);

            _curMinX = _fromMinX = _toMinX = newMinX;
            _curMaxX = _fromMaxX = _toMaxX = newMinX + span;
            _windowStart = Math.Clamp((int)Math.Round(newMinX + 0.5), 0, Math.Max(0, _points.Count - _visibleCount));

            RenderChart();
            e.Handled = true;
            return;
        }

        UpdateHoverAt(pt.Position);
    }

    private void ChartHost_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (!_isDragging || e.Pointer.PointerId != _dragPointerId) return;

        _isDragging = false;
        ChartHost.ReleasePointerCapture(e.Pointer);
        UpdateHoverAt(e.GetCurrentPoint(ChartHost).Position);
        e.Handled = true;
    }

    private void ChartHost_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        _isDragging = false;
    }

    private void ChartHost_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _isPointerInside = false;
        if (!_isDragging)
            HideHoverAndTooltip();
    }

    private static readonly Vector3 HoveredDotScale = new(1.45f, 1.45f, 1f);

    private void SetDotHovered(int sampleIndex, bool hovered, bool animate)
    {
        if (sampleIndex < 0) return;

        foreach (Ellipse dot in _dotPool)
        {
            if (dot.Visibility != Visibility.Visible || dot.Tag is not int idx || idx != sampleIndex)
                continue;

            Visual visual = ElementCompositionPreview.GetElementVisual(dot);
            visual.CenterPoint = new Vector3(4.5f, 4.5f, 0f);
            Vector3 targetScale = hovered ? HoveredDotScale : Vector3.One;

            if (!animate || !IsLoaded)
            {
                visual.StopAnimation("Scale");
                visual.Scale = targetScale;
                return;
            }

            Compositor compositor = visual.Compositor;
            CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(
                new Vector2(0.05f, 0.7f),
                new Vector2(0.1f, 1.0f));
            StartVector3Glide(compositor, visual, "Scale", targetScale, hovered ? 180 : 150, ease);
            return;
        }
    }

    private void UpdateHoverAt(Point pos, bool fromRender = false)
    {
        if (_points.Count == 0 || ChartHost.Visibility != Visibility.Visible || _lastPlotWidth <= 1)
        {
            HideHoverAndTooltip();
            return;
        }

        double plotLeft = _lastPlotLeft;
        double plotRight = plotLeft + _lastPlotWidth;
        if (pos.X < plotLeft - 12 || pos.X > plotRight + 12 || pos.Y < 0 || pos.Y > _lastPlotBottom + 12)
        {
            HideHoverAndTooltip();
            return;
        }

        double xSpan = Math.Max(1e-6, _curMaxX - _curMinX);
        double ySpan = Math.Max(1e-6, _curMaxY - _curMinY);
        double plotHeight = Math.Max(1, _lastPlotBottom - _lastPlotTop);

        int visStart = Math.Max(0, (int)Math.Ceiling(_curMinX - 0.1));
        int visEnd = Math.Min(_points.Count - 1, (int)Math.Floor(_curMaxX + 0.1));
        if (visEnd < visStart)
        {
            HideHoverAndTooltip();
            return;
        }

        int bestIdx = -1;
        double bestDist = double.MaxValue;
        double bestX = 0;

        for (int i = visStart; i <= visEnd; i++)
        {
            double px = plotLeft + (i - _curMinX) / xSpan * _lastPlotWidth;
            double dist = Math.Abs(px - pos.X);
            if (dist < bestDist)
            {
                bestDist = dist;
                bestIdx = i;
                bestX = px;
            }
        }

        if (bestIdx < 0)
        {
            HideHoverAndTooltip();
            return;
        }

        int previousHovered = _hoveredIndex;
        bool isNewHover = previousHovered == -1;
        bool pointChanged = bestIdx != previousHovered;

        // 指针仍在同一数据点附近微移时保持卡片静止，避免反复触发入场动画
        if (!isNewHover && !pointChanged && !fromRender)
            return;

        _hoveredIndex = bestIdx;
        if (isNewHover || pointChanged)
            _hoverAnimVersion++;

        bool animate = AppSettings.ChartAnimation && IsLoaded;
        if (pointChanged)
        {
            SetDotHovered(previousHovered, hovered: false, animate);
            SetDotHovered(bestIdx, hovered: true, animate);
        }

        PriceSample sample = _points[bestIdx];
        double animPrice = _revealActive
            ? _curMinY + (sample.Price - _curMinY) * _revealProgress
            : sample.Price;
        double py = _lastPlotBottom - (animPrice - _curMinY) / ySpan * plotHeight;

        HoverGuideLine.X1 = 0;
        HoverGuideLine.X2 = 0;
        HoverGuideLine.Y1 = Math.Clamp(py + 8.0, _lastPlotTop, _lastPlotBottom);
        HoverGuideLine.Y2 = _lastPlotBottom;
        HoverGuideLine.Visibility = Visibility.Visible;

        if (isNewHover || pointChanged)
        {
            TooltipTimeText.Text = sample.Timestamp.LocalDateTime.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            TooltipPriceText.Text = "¥" + sample.Price.ToString("0.##", CultureInfo.InvariantCulture);
        }

        TooltipCard.Visibility = Visibility.Visible;
        TooltipCard.Measure(InfiniteSize);

        double cardW = TooltipCard.DesiredSize.Width;
        double cardH = TooltipCard.DesiredSize.Height;
        double hostW = ChartHost.ActualWidth;
        double hostH = ChartHost.ActualHeight;

        double cardX = bestX + 14;
        if (cardX + cardW > hostW - 6)
            cardX = bestX - cardW - 14;
        cardX = Math.Clamp(cardX, 6, Math.Max(6, hostW - cardW - 6));

        double cardY = py - cardH - 12;
        if (cardY < 6)
            cardY = py + 14;
        cardY = Math.Clamp(cardY, 6, Math.Max(6, hostH - cardH - 6));

        Vector3 cardTarget = new((float)cardX, (float)cardY, 24f);
        Vector3 guideTarget = new((float)bestX, 0f, 0f);

        Visual cardVisual = ElementCompositionPreview.GetElementVisual(TooltipCard);
        Visual guideVisual = ElementCompositionPreview.GetElementVisual(HoverGuideLine);
        cardVisual.CenterPoint = new Vector3((float)(cardW * 0.5), (float)(cardH * 0.5), 0f);

        if (!animate)
        {
            StopHoverAnimations(cardVisual, guideVisual);
            cardVisual.Opacity = 1f;
            cardVisual.Scale = Vector3.One;
            cardVisual.Properties.InsertVector3("Translation", cardTarget);
            guideVisual.Opacity = 1f;
            guideVisual.Properties.InsertVector3("Translation", guideTarget);
            return;
        }

        Compositor compositor = cardVisual.Compositor;
        CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.05f, 0.7f),
            new Vector2(0.1f, 1.0f));

        if (isNewHover)
        {
            StopHoverAnimations(cardVisual, guideVisual);

            // 从隐藏态淡入 + 轻微上浮缩放出现
            StartScalarTween(compositor, cardVisual, "Opacity", 0f, 1f, 160, ease);
            StartVector3Tween(compositor, cardVisual, "Scale", new Vector3(0.94f, 0.94f, 1f), Vector3.One, 200, ease);
            StartVector3Tween(compositor, cardVisual, "Translation", cardTarget + new Vector3(0f, 6f, 0f), cardTarget, 200, ease);

            StartScalarTween(compositor, guideVisual, "Opacity", 0f, 1f, 150, ease);
            guideVisual.Properties.InsertVector3("Translation", guideTarget);
        }
        else if (pointChanged)
        {
            // 在不同采样点之间移动：丝滑过渡到目标坐标
            cardVisual.Opacity = 1f;
            cardVisual.Scale = Vector3.One;
            guideVisual.Opacity = 1f;

            StartVector3Glide(compositor, cardVisual, "Translation", cardTarget, 180, ease);
            StartVector3Glide(compositor, guideVisual, "Translation", guideTarget, 160, ease);
        }
        else if (fromRender)
        {
            // 图表滚动/展开动画期间紧跟数据点同步移动
            cardVisual.Properties.InsertVector3("Translation", cardTarget);
            guideVisual.Properties.InsertVector3("Translation", guideTarget);
        }
    }

    private void HideHoverAndTooltip()
    {
        if (_hoveredIndex == -1 && TooltipCard.Visibility == Visibility.Collapsed)
            return;

        int previousHovered = _hoveredIndex;
        _hoveredIndex = -1;
        int version = ++_hoverAnimVersion;

        bool animate = AppSettings.ChartAnimation && IsLoaded;
        SetDotHovered(previousHovered, hovered: false, animate);

        Visual cardVisual = ElementCompositionPreview.GetElementVisual(TooltipCard);
        Visual guideVisual = ElementCompositionPreview.GetElementVisual(HoverGuideLine);

        if (!animate)
        {
            StopHoverAnimations(cardVisual, guideVisual);
            HoverGuideLine.Visibility = Visibility.Collapsed;
            TooltipCard.Visibility = Visibility.Collapsed;
            return;
        }

        Compositor compositor = cardVisual.Compositor;
        CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.05f, 0.7f),
            new Vector2(0.1f, 1.0f));

        CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
        batch.Completed += (_, _) =>
        {
            batch.Dispose();
            if (version == _hoverAnimVersion && _hoveredIndex == -1)
            {
                HoverGuideLine.Visibility = Visibility.Collapsed;
                TooltipCard.Visibility = Visibility.Collapsed;
            }
        };

        StartScalarGlide(compositor, cardVisual, "Opacity", 0f, 130, ease);
        StartVector3Glide(compositor, cardVisual, "Scale", new Vector3(0.95f, 0.95f, 1f), 130, ease);
        StartScalarGlide(compositor, guideVisual, "Opacity", 0f, 120, ease);
        batch.End();
    }

    private static void StopHoverAnimations(params Visual[] visuals)
    {
        foreach (Visual visual in visuals)
        {
            visual.StopAnimation("Opacity");
            visual.StopAnimation("Scale");
            visual.StopAnimation("Translation");
        }
    }

    private static void StartScalarTween(Compositor compositor, Visual visual, string target, float from, float to, int durationMs, CompositionEasingFunction ease)
    {
        ScalarKeyFrameAnimation anim = compositor.CreateScalarKeyFrameAnimation();
        anim.Target = target;
        anim.InsertKeyFrame(0f, from);
        anim.InsertKeyFrame(1f, to, ease);
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation(target, anim);
    }

    private static void StartScalarGlide(Compositor compositor, Visual visual, string target, float to, int durationMs, CompositionEasingFunction ease)
    {
        ScalarKeyFrameAnimation anim = compositor.CreateScalarKeyFrameAnimation();
        anim.Target = target;
        anim.InsertKeyFrame(1f, to, ease);
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation(target, anim);
    }

    private static void StartVector3Tween(Compositor compositor, Visual visual, string target, Vector3 from, Vector3 to, int durationMs, CompositionEasingFunction ease)
    {
        Vector3KeyFrameAnimation anim = compositor.CreateVector3KeyFrameAnimation();
        anim.Target = target;
        anim.InsertKeyFrame(0f, from);
        anim.InsertKeyFrame(1f, to, ease);
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation(target, anim);
    }

    private static void StartVector3Glide(Compositor compositor, Visual visual, string target, Vector3 to, int durationMs, CompositionEasingFunction ease)
    {
        Vector3KeyFrameAnimation anim = compositor.CreateVector3KeyFrameAnimation();
        anim.Target = target;
        anim.InsertKeyFrame(1f, to, ease);
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);
        visual.StartAnimation(target, anim);
    }

    /// <summary>更新图表顶部轻量汇总条（当前价 / 最低 / 最高 / 目标差价）。</summary>
    private void UpdateSummaryBar()
    {
        if (_points.Count == 0)
        {
            SummaryBar.Visibility = Visibility.Collapsed;
            return;
        }

        double current = _points[^1].Price;
        double min = _points.Min(p => p.Price);
        double max = _points.Max(p => p.Price);

        CurrentPriceText.Text = AppLanguage.Format("Price.ChartCurrent", current.ToString("0.##", CultureInfo.InvariantCulture));
        MinPriceText.Text = AppLanguage.Format("Price.ChartMin", min.ToString("0.##", CultureInfo.InvariantCulture));
        MaxPriceText.Text = AppLanguage.Format("Price.ChartMax", max.ToString("0.##", CultureInfo.InvariantCulture));

        if (_targetPrice > 0)
        {
            double diff = current - _targetPrice;
            bool reached = diff <= 0;
            if (diff < -0.005)
                TargetStatusText.Text = AppLanguage.Format("Price.ChartTargetReached", Math.Abs(diff).ToString("0.##", CultureInfo.InvariantCulture));
            else if (reached)
                TargetStatusText.Text = AppLanguage.Get("Price.ChartTargetMet");
            else
                TargetStatusText.Text = AppLanguage.Format("Price.ChartTargetGap", diff.ToString("0.##", CultureInfo.InvariantCulture));

            TargetStatusBadge.Background = GetThemeBrush(reached ? "SystemFillColorSuccessBackgroundBrush" : "ControlFillColorDefaultBrush");
            TargetStatusText.Foreground = GetThemeBrush(reached ? "SystemFillColorSuccessBrush" : "TextFillColorSecondaryBrush");
            TargetStatusBadge.Visibility = Visibility.Visible;
        }
        else
        {
            TargetStatusBadge.Visibility = Visibility.Collapsed;
        }

        SummaryBar.Visibility = Visibility.Visible;
    }

    private Brush GetThemeBrush(string key)
    {
        if (TryFindThemeResource(key, out object? value) && value is Brush brush)
            return brush;
        return new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    private Color GetThemeColor(string primaryKey, string fallbackKey, Color fallback)
    {
        if (TryExtractColor(primaryKey, out Color primary)) return primary;
        if (TryExtractColor(fallbackKey, out Color secondary)) return secondary;
        return fallback;
    }

    private bool TryExtractColor(string key, out Color color)
    {
        if (TryFindThemeResource(key, out object? value))
        {
            if (value is Color c)
            {
                color = c;
                return true;
            }
            if (value is SolidColorBrush sb)
            {
                byte alpha = (byte)Math.Clamp(Math.Round(sb.Color.A * sb.Opacity), 0, 255);
                color = Color.FromArgb(alpha, sb.Color.R, sb.Color.G, sb.Color.B);
                return true;
            }
        }
        color = default;
        return false;
    }

    private bool TryFindThemeResource(string key, out object? value) =>
        UiHelpers.TryFindThemeResource(ActualTheme, key, out value);
}
