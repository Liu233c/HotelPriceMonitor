using HotelPriceMonitor.Core;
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

namespace HotelPriceMonitor.Pages;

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

    /// <summary>补间动画时长（缩放、平移与首次展开）。</summary>
    private static readonly TimeSpan AnimationDuration = TimeSpan.FromMilliseconds(650);

    /// <summary>房型切换连续形变与顶部汇总数字滚动时长。</summary>
    private static readonly TimeSpan MorphDuration = TimeSpan.FromMilliseconds(550);

    /// <summary>数据点圆点尺寸与上方价格标签参数。</summary>
    private const double DotSize = 12.0;
    private const double DotRadius = DotSize / 2.0;
    private const double PriceLabelFontSize = 14.0;
    private const double PriceLabelVerticalOffset = DotRadius + 5.0;
    private const double PlotTopMargin = 36.0;

    private static readonly Size InfiniteSize = new(double.PositiveInfinity, double.PositiveInfinity);

    private readonly struct VisualPointSnapshot
    {
        public double U { get; init; }
        public double V { get; init; }
        public double Price { get; init; }
        public double TimestampTicks { get; init; }
        public double Opacity { get; init; }
    }

    private readonly struct MorphPointSlot
    {
        public double FromU { get; init; }
        public double ToU { get; init; }
        public double FromV { get; init; }
        public double ToV { get; init; }
        public double FromPrice { get; init; }
        public double ToPrice { get; init; }
        public double FromTimestampTicks { get; init; }
        public double ToTimestampTicks { get; init; }
        public double FromOpacity { get; init; }
        public double ToOpacity { get; init; }
    }

    private readonly struct VisualYTickSnapshot
    {
        public double V { get; init; }
        public double Value { get; init; }
        public double Opacity { get; init; }
    }

    private readonly struct MorphYTickSlot
    {
        public double FromV { get; init; }
        public double ToV { get; init; }
        public double FromValue { get; init; }
        public double ToValue { get; init; }
        public double FromOpacity { get; init; }
        public double ToOpacity { get; init; }
    }

    private sealed class VisualChartSnapshot
    {
        public required List<VisualPointSnapshot> Points { get; init; }
        public required List<VisualYTickSnapshot> YTicks { get; init; }
        public double LeftMargin { get; init; }
        public double BottomMargin { get; init; }
        public bool SameDay { get; init; }
        public double TargetV { get; init; }
        public double TargetPrice { get; init; }
        public double TargetOpacity { get; init; }
    }

    private enum TargetStatusKind
    {
        None,
        Gap,
        Reached,
        Met
    }

    private IReadOnlyList<PriceSample> _samples = Array.Empty<PriceSample>();
    private List<PriceSample> _points = new();
    private double _targetPrice;
    private string? _seriesKey;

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

    private double _curTargetPrice, _fromTargetPrice, _toTargetPrice;
    private double _curTargetOpacity, _fromTargetOpacity, _toTargetOpacity;
    private long _targetAnimStartTicks;
    private bool _targetAnimActive;

    // 切换不同房型时的连续形变与坐标过渡状态
    private bool _morphActive;
    private long _morphStartTicks;
    private readonly List<MorphPointSlot> _morphPointSlots = new();
    private readonly List<MorphYTickSlot> _morphYTickSlots = new();
    private double _morphFromLeftMargin, _morphToLeftMargin;
    private double _morphFromBottomMargin, _morphToBottomMargin;
    private bool _morphFromSameDay, _morphToSameDay;
    private double _morphFromTargetV, _morphToTargetV;
    private double _morphFromTargetPrice, _morphToTargetPrice;
    private double _morphFromTargetOpacity, _morphToTargetOpacity;
    private bool _morphUseIntegerPrices;

    // 顶部汇总条纯数值滚动状态（静态标签文字不刷新）
    private bool _summaryInitialized;
    private bool _summaryAnimActive;
    private long _summaryAnimStartTicks;
    private double _curSummaryCurrent, _fromSummaryCurrent, _toSummaryCurrent;
    private double _curSummaryMin, _fromSummaryMin, _toSummaryMin;
    private double _curSummaryMax, _fromSummaryMax, _toSummaryMax;
    private TargetStatusKind _targetStatusKind = TargetStatusKind.None;
    private bool _targetStatusReached;
    private double _curSummaryTargetDiff, _fromSummaryTargetDiff, _toSummaryTargetDiff;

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
    private double _lastLeftMargin = 42;
    private double _lastBottomMargin = 30;
    private bool _lastSameDay = true;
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

        ApplySummaryStaticLabels();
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
    public void SetData(IReadOnlyList<PriceSample>? samples, double targetPrice = 0, string? seriesKey = null)
    {
        string? previousSeriesKey = _seriesKey;
        _seriesKey = seriesKey;
        _samples = samples ?? Array.Empty<PriceSample>();
        _targetPrice = targetPrice > 0 ? targetPrice : 0;

        // 新数据到来：视野回到最新 8 个点。
        _visibleCount = DefaultVisible;
        _windowStart = int.MaxValue;

        bool seriesKeyChanged = previousSeriesKey is not null &&
                                seriesKey is not null &&
                                !string.Equals(previousSeriesKey, seriesKey, StringComparison.Ordinal);

        Redraw(animateReveal: IsLoaded, forceSeriesSwitch: seriesKeyChanged);
    }

    /// <summary>仅更新预期价格参考线与顶部汇总条，不重置当前滚轮视野。</summary>
    public void SetTargetPrice(double targetPrice)
    {
        double normalized = targetPrice > 0 ? targetPrice : 0;
        if (Math.Abs(normalized - _targetPrice) < 0.0001) return;

        CompleteMorphImmediately();

        _targetPrice = normalized;
        bool animate = IsLoaded && AppSettings.ChartAnimation;
        UpdateYRangeTarget(animate: animate);
        SetTargetLineTarget(normalized, animate: animate);
        UpdateSummaryBar(animate: animate);
        RenderChart();
    }

    /// <summary>语言切换时刷新空数据提示、汇总条静态标签与目标参考线标签。</summary>
    public void ApplyLanguage()
    {
        if (EmptyText.Visibility == Visibility.Visible)
            EmptyText.Text = AppLanguage.Get("Price.ChartEmpty");

        ApplySummaryStaticLabels();
        UpdateSummaryBar(animate: false, forceRefreshLabels: true);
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

        ApplySummaryThemeBrushes();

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

    private void Redraw(bool animateReveal = false, bool forceSeriesSwitch = false)
    {
        List<PriceSample> previousPoints = _points;
        bool wasEmpty = ChartHost.Visibility != Visibility.Visible;
        bool playAnim = animateReveal && AppSettings.ChartAnimation;

        // 判断切换前画面是否已有可衔接的连续图表状态
        VisualChartSnapshot? previousSnapshot = null;
        List<PriceSample> nextPoints = BuildPoints();
        bool sameSeriesRefresh = !forceSeriesSwitch && IsSameSeriesRefresh(previousPoints, nextPoints);

        if (nextPoints.Count > 0 && !wasEmpty && previousPoints.Count > 0 && !sameSeriesRefresh && playAnim)
            previousSnapshot = CaptureVisualSnapshot();

        _points = nextPoints;

        if (nextPoints.Count == 0)
        {
            StopRenderLoop();
            _morphActive = false;
            _xAnimActive = false;
            _yAnimActive = false;
            _targetAnimActive = false;
            _summaryAnimActive = false;
            _summaryInitialized = false;
            _targetStatusKind = TargetStatusKind.None;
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

        ChartHost.Visibility = Visibility.Visible;
        EmptyText.Visibility = Visibility.Collapsed;
        long now = Stopwatch.GetTimestamp();

        // 若当前仍在上一轮连续形变途中，且同系列收到新采样点，先收敛到目标视图再做平移/缩放。
        if (sameSeriesRefresh && _morphActive)
            CompleteMorphImmediately();

        // 数据不足 8 个点时，视野收窄到实际点数；刷新始终移动到最新的 8 个点。
        _visibleCount = Math.Clamp(Math.Min(DefaultVisible, nextPoints.Count), 1, MaxPoints);
        _windowStart = int.MaxValue;

        int start = GetWindowStart(nextPoints.Count);
        int end = Math.Min(nextPoints.Count - 1, start + _visibleCount - 1);
        double targetMinX = start - 0.5;
        double targetMaxX = end + 0.5;

        if (previousSnapshot is not null)
        {
            // 房型切换：关闭悬停卡片，所有数值标签保持直接可用，由形变插槽统一驱动位置与透明度
            HideHoverAndTooltip();
            _labelFadeStartTicks.Clear();
            for (int i = 0; i < nextPoints.Count; i++)
                _labelFadeStartTicks.Add(0);
            _labelFadeActive = false;

            _revealActive = false;
            _revealProgress = 1f;
            SetXRangeTarget(targetMinX, targetMaxX, animate: false);
            UpdateYRangeTarget(animate: false);
            SetTargetLineTarget(_targetPrice, animate: false);

            StartMorphFromSnapshot(previousSnapshot, now);
            UpdateSummaryBar(animate: true);
        }
        else
        {
            _morphActive = false;
            _morphPointSlots.Clear();
            _morphYTickSlots.Clear();

            // 维护每个点上方价格标签的淡入时刻：同房型刷新时仅新增点淡入，已有标签保持不闪烁。
            if (sameSeriesRefresh && _labelFadeStartTicks.Count == previousPoints.Count)
            {
                for (int i = previousPoints.Count; i < nextPoints.Count; i++)
                {
                    _labelFadeStartTicks.Add(playAnim ? now : 0);
                    if (playAnim) _labelFadeActive = true;
                }
            }
            else
            {
                HideHoverAndTooltip();
                _labelFadeStartTicks.Clear();
                for (int i = 0; i < nextPoints.Count; i++)
                    _labelFadeStartTicks.Add(playAnim ? now : 0);
                _labelFadeActive = playAnim;
            }

            if (sameSeriesRefresh && playAnim && !wasEmpty)
                SetXRangeTarget(targetMinX, targetMaxX, animate: true);
            else
                SetXRangeTarget(targetMinX, targetMaxX, animate: false);

            UpdateYRangeTarget(animate: sameSeriesRefresh && playAnim && !wasEmpty);
            SetTargetLineTarget(_targetPrice, animate: sameSeriesRefresh && playAnim && !wasEmpty);

            // 从空态出现或禁用连续形变时的初始展开动画
            if (playAnim && (wasEmpty || previousPoints.Count == 0))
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

            UpdateSummaryBar(animate: sameSeriesRefresh && playAnim && !wasEmpty);
        }

        if (HasActiveAnimations())
            EnsureRenderLoop();
        else
            StopRenderLoop();

        RenderChart();

        // 仅从空态首次出现时整体淡入；切换房型时汇总条与坐标区容器保持静止，避免静态文字重绘/闪烁。
        if (animateReveal && wasEmpty)
        {
            UiHelpers.PlaySubtleFadeUp(SummaryBar, 6f, 220);
            UiHelpers.PlaySubtleFadeUp(ChartHost, 8f, 260);
        }
    }

    private bool HasActiveAnimations() =>
        _morphActive || _xAnimActive || _yAnimActive || _targetAnimActive ||
        _revealActive || _labelFadeActive || _summaryAnimActive;

    private void CompleteMorphImmediately()
    {
        if (!_morphActive) return;
        _morphActive = false;
        _morphPointSlots.Clear();
        _morphYTickSlots.Clear();
    }

    private void SetTargetLineTarget(double targetPrice, bool animate)
    {
        double normalized = targetPrice > 0 ? targetPrice : 0;
        double targetOpacity = normalized > 0 ? 1.0 : 0.0;

        if (!animate || !AppSettings.ChartAnimation)
        {
            _targetAnimActive = false;
            _curTargetPrice = _fromTargetPrice = _toTargetPrice = normalized;
            _curTargetOpacity = _fromTargetOpacity = _toTargetOpacity = targetOpacity;
            return;
        }

        _fromTargetPrice = _curTargetPrice > 0 ? _curTargetPrice : normalized;
        _toTargetPrice = normalized > 0 ? normalized : _fromTargetPrice;
        _fromTargetOpacity = _curTargetOpacity;
        _toTargetOpacity = targetOpacity;
        _targetAnimStartTicks = Stopwatch.GetTimestamp();
        _targetAnimActive = Math.Abs(_toTargetPrice - _fromTargetPrice) > 1e-4 ||
                            Math.Abs(_toTargetOpacity - _fromTargetOpacity) > 1e-4;
        if (_targetAnimActive)
            EnsureRenderLoop();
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
        double morphDurationSeconds = MorphDuration.TotalSeconds;

        if (_morphActive)
        {
            double rawT = Math.Clamp((now - _morphStartTicks) / (double)Stopwatch.Frequency / morphDurationSeconds, 0.0, 1.0);
            if (rawT >= 1.0)
                CompleteMorphImmediately();
        }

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

        if (_targetAnimActive)
        {
            float rawT = (float)Math.Clamp((now - _targetAnimStartTicks) / (double)Stopwatch.Frequency / durationSeconds, 0.0, 1.0);
            float eased = AnimationEasing(rawT);
            _curTargetPrice = _fromTargetPrice + (_toTargetPrice - _fromTargetPrice) * eased;
            _curTargetOpacity = _fromTargetOpacity + (_toTargetOpacity - _fromTargetOpacity) * eased;
            if (rawT >= 1f)
            {
                _curTargetPrice = _toTargetPrice;
                _curTargetOpacity = _toTargetOpacity;
                _targetAnimActive = false;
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

        if (_summaryAnimActive)
        {
            float rawT = (float)Math.Clamp((now - _summaryAnimStartTicks) / (double)Stopwatch.Frequency / morphDurationSeconds, 0.0, 1.0);
            float eased = AnimationEasing(rawT);
            bool finished = rawT >= 1f;

            _curSummaryCurrent = finished ? _toSummaryCurrent : Lerp(_fromSummaryCurrent, _toSummaryCurrent, eased);
            _curSummaryMin = finished ? _toSummaryMin : Lerp(_fromSummaryMin, _toSummaryMin, eased);
            _curSummaryMax = finished ? _toSummaryMax : Lerp(_fromSummaryMax, _toSummaryMax, eased);
            _curSummaryTargetDiff = finished ? _toSummaryTargetDiff : Lerp(_fromSummaryTargetDiff, _toSummaryTargetDiff, eased);

            if (finished)
                _summaryAnimActive = false;

            ApplySummaryNumericTexts(isFinal: finished);
        }

        RenderChart();

        if (!HasActiveAnimations())
            StopRenderLoop();
    }

    private static double Lerp(double from, double to, double t) => from + (to - from) * t;

    private static VisualPointSnapshot LerpPoint(VisualPointSnapshot a, VisualPointSnapshot b, double t) => new()
    {
        U = Lerp(a.U, b.U, t),
        V = Lerp(a.V, b.V, t),
        Price = Lerp(a.Price, b.Price, t),
        TimestampTicks = Lerp(a.TimestampTicks, b.TimestampTicks, t),
        Opacity = Lerp(a.Opacity, b.Opacity, t)
    };

    private static VisualYTickSnapshot LerpYTick(VisualYTickSnapshot a, VisualYTickSnapshot b, double t) => new()
    {
        V = Lerp(a.V, b.V, t),
        Value = Lerp(a.Value, b.Value, t),
        Opacity = Lerp(a.Opacity, b.Opacity, t)
    };

    private (double LeftMargin, double BottomMargin) MeasureAxisMargins(IReadOnlyList<double> yTicks, bool sameDay)
    {
        double maxYLabelWidth = 24;
        foreach (double tick in yTicks)
        {
            Size sz = MeasureAxisText(tick.ToString("0", CultureInfo.InvariantCulture), 11);
            if (sz.Width > maxYLabelWidth)
                maxYLabelWidth = sz.Width;
        }

        string sampleXText = sameDay ? "00:00:00" : "00-00\n00:00";
        Size sampleXSize = MeasureAxisText(sampleXText, 11);
        return (Math.Ceiling(maxYLabelWidth) + 14, Math.Ceiling(sampleXSize.Height) + 14);
    }

    private VisualChartSnapshot? CaptureVisualSnapshot()
    {
        if (_morphActive && _morphPointSlots.Count > 0)
        {
            double rawT = Math.Clamp((Stopwatch.GetTimestamp() - _morphStartTicks) / (double)Stopwatch.Frequency / MorphDuration.TotalSeconds, 0.0, 1.0);
            float eased = AnimationEasing((float)rawT);

            var points = new List<VisualPointSnapshot>(_morphPointSlots.Count);
            foreach (MorphPointSlot slot in _morphPointSlots)
            {
                double opacity = Lerp(slot.FromOpacity, slot.ToOpacity, eased);
                if (opacity < 0.04) continue;
                points.Add(new VisualPointSnapshot
                {
                    U = Lerp(slot.FromU, slot.ToU, eased),
                    V = Lerp(slot.FromV, slot.ToV, eased),
                    Price = Lerp(slot.FromPrice, slot.ToPrice, eased),
                    TimestampTicks = Lerp(slot.FromTimestampTicks, slot.ToTimestampTicks, eased),
                    Opacity = opacity
                });
            }
            if (points.Count == 0 && _morphPointSlots.Count > 0)
            {
                MorphPointSlot fallback = _morphPointSlots[0];
                points.Add(new VisualPointSnapshot
                {
                    U = Lerp(fallback.FromU, fallback.ToU, eased),
                    V = Lerp(fallback.FromV, fallback.ToV, eased),
                    Price = Lerp(fallback.FromPrice, fallback.ToPrice, eased),
                    TimestampTicks = Lerp(fallback.FromTimestampTicks, fallback.ToTimestampTicks, eased),
                    Opacity = 1.0
                });
            }

            var yTicks = new List<VisualYTickSnapshot>(_morphYTickSlots.Count);
            foreach (MorphYTickSlot slot in _morphYTickSlots)
            {
                double opacity = Lerp(slot.FromOpacity, slot.ToOpacity, eased);
                if (opacity < 0.04) continue;
                yTicks.Add(new VisualYTickSnapshot
                {
                    V = Lerp(slot.FromV, slot.ToV, eased),
                    Value = Lerp(slot.FromValue, slot.ToValue, eased),
                    Opacity = opacity
                });
            }

            return new VisualChartSnapshot
            {
                Points = points,
                YTicks = yTicks,
                LeftMargin = Lerp(_morphFromLeftMargin, _morphToLeftMargin, eased),
                BottomMargin = Lerp(_morphFromBottomMargin, _morphToBottomMargin, eased),
                SameDay = rawT < 0.5 ? _morphFromSameDay : _morphToSameDay,
                TargetV = Lerp(_morphFromTargetV, _morphToTargetV, eased),
                TargetPrice = Lerp(_morphFromTargetPrice, _morphToTargetPrice, eased),
                TargetOpacity = Lerp(_morphFromTargetOpacity, _morphToTargetOpacity, eased)
            };
        }

        if (_points.Count == 0)
            return null;

        double xSpan = Math.Max(1e-6, _curMaxX - _curMinX);
        double ySpan = Math.Max(1e-6, _curMaxY - _curMinY);

        int tickStart = Math.Max(0, (int)Math.Floor(_curMinX));
        int tickEnd = Math.Min(_points.Count - 1, (int)Math.Ceiling(_curMaxX));
        int lineStart = Math.Max(0, tickStart - 1);
        int lineEnd = Math.Min(_points.Count - 1, tickEnd + 1);

        var steadyPoints = new List<VisualPointSnapshot>(Math.Max(1, lineEnd - lineStart + 1));
        for (int i = lineStart; i <= lineEnd; i++)
        {
            double finalPrice = _points[i].Price;
            double animPrice = _revealActive
                ? _curMinY + (finalPrice - _curMinY) * _revealProgress
                : finalPrice;
            steadyPoints.Add(new VisualPointSnapshot
            {
                U = (i - _curMinX) / xSpan,
                V = (animPrice - _curMinY) / ySpan,
                Price = finalPrice,
                TimestampTicks = _points[i].Timestamp.LocalDateTime.Ticks,
                Opacity = 1.0
            });
        }

        List<double> rawYTicks = ComputeNiceYTicks(_curMinY, _curMaxY);
        var steadyYTicks = new List<VisualYTickSnapshot>(rawYTicks.Count);
        foreach (double tick in rawYTicks)
        {
            steadyYTicks.Add(new VisualYTickSnapshot
            {
                V = (tick - _curMinY) / ySpan,
                Value = tick,
                Opacity = 1.0
            });
        }

        int visFirst = Math.Clamp((int)Math.Ceiling(_curMinX - 0.01), 0, _points.Count - 1);
        int visLast = Math.Clamp((int)Math.Floor(_curMaxX + 0.01), 0, _points.Count - 1);
        if (visLast < visFirst) visLast = visFirst;
        bool sameDay = _points[visFirst].Timestamp.LocalDateTime.Date == _points[visLast].Timestamp.LocalDateTime.Date;
        (double leftMargin, double bottomMargin) = MeasureAxisMargins(rawYTicks, sameDay);

        double curTargetPrice = _targetAnimActive ? _curTargetPrice : _targetPrice;
        double curTargetOpacity = _targetAnimActive ? _curTargetOpacity : (_targetPrice > 0 ? 1.0 : 0.0);
        double targetV = curTargetPrice > 0 ? (curTargetPrice - _curMinY) / ySpan : 0.5;

        return new VisualChartSnapshot
        {
            Points = steadyPoints,
            YTicks = steadyYTicks,
            LeftMargin = _lastLeftMargin > 0 ? _lastLeftMargin : leftMargin,
            BottomMargin = _lastBottomMargin > 0 ? _lastBottomMargin : bottomMargin,
            SameDay = sameDay,
            TargetV = targetV,
            TargetPrice = curTargetPrice,
            TargetOpacity = curTargetOpacity
        };
    }

    private VisualChartSnapshot BuildTargetVisualSnapshot()
    {
        double xSpan = Math.Max(1e-6, _toMaxX - _toMinX);
        double ySpan = Math.Max(1e-6, _toMaxY - _toMinY);

        int tickStart = Math.Max(0, (int)Math.Floor(_toMinX));
        int tickEnd = Math.Min(_points.Count - 1, (int)Math.Ceiling(_toMaxX));
        int lineStart = Math.Max(0, tickStart - 1);
        int lineEnd = Math.Min(_points.Count - 1, tickEnd + 1);

        var targetPoints = new List<VisualPointSnapshot>(Math.Max(1, lineEnd - lineStart + 1));
        for (int i = lineStart; i <= lineEnd; i++)
        {
            double price = _points[i].Price;
            targetPoints.Add(new VisualPointSnapshot
            {
                U = (i - _toMinX) / xSpan,
                V = (price - _toMinY) / ySpan,
                Price = price,
                TimestampTicks = _points[i].Timestamp.LocalDateTime.Ticks,
                Opacity = 1.0
            });
        }

        List<double> rawYTicks = ComputeNiceYTicks(_toMinY, _toMaxY);
        var targetYTicks = new List<VisualYTickSnapshot>(rawYTicks.Count);
        foreach (double tick in rawYTicks)
        {
            targetYTicks.Add(new VisualYTickSnapshot
            {
                V = (tick - _toMinY) / ySpan,
                Value = tick,
                Opacity = 1.0
            });
        }

        int visFirst = Math.Clamp((int)Math.Ceiling(_toMinX - 0.01), 0, _points.Count - 1);
        int visLast = Math.Clamp((int)Math.Floor(_toMaxX + 0.01), 0, _points.Count - 1);
        if (visLast < visFirst) visLast = visFirst;
        bool sameDay = _points[visFirst].Timestamp.LocalDateTime.Date == _points[visLast].Timestamp.LocalDateTime.Date;
        (double leftMargin, double bottomMargin) = MeasureAxisMargins(rawYTicks, sameDay);

        double targetV = _targetPrice > 0 ? (_targetPrice - _toMinY) / ySpan : 0.5;
        return new VisualChartSnapshot
        {
            Points = targetPoints,
            YTicks = targetYTicks,
            LeftMargin = leftMargin,
            BottomMargin = bottomMargin,
            SameDay = sameDay,
            TargetV = targetV,
            TargetPrice = _targetPrice,
            TargetOpacity = _targetPrice > 0 ? 1.0 : 0.0
        };
    }

    private void StartMorphFromSnapshot(VisualChartSnapshot from, long startTicks)
    {
        VisualChartSnapshot to = BuildTargetVisualSnapshot();

        _morphPointSlots.Clear();
        BuildMorphPointSlots(from.Points, to.Points, _morphPointSlots);

        _morphYTickSlots.Clear();
        BuildMorphYTickSlots(from.YTicks, to.YTicks, _morphYTickSlots);

        _morphFromLeftMargin = from.LeftMargin;
        _morphToLeftMargin = to.LeftMargin;
        _morphFromBottomMargin = from.BottomMargin;
        _morphToBottomMargin = to.BottomMargin;
        _morphFromSameDay = from.SameDay;
        _morphToSameDay = to.SameDay;

        _morphFromTargetPrice = from.TargetPrice > 0 ? from.TargetPrice : to.TargetPrice;
        _morphToTargetPrice = to.TargetPrice > 0 ? to.TargetPrice : from.TargetPrice;
        _morphFromTargetV = from.TargetOpacity > 0.01 ? from.TargetV : to.TargetV;
        _morphToTargetV = to.TargetOpacity > 0.01 ? to.TargetV : from.TargetV;
        _morphFromTargetOpacity = from.TargetOpacity;
        _morphToTargetOpacity = to.TargetOpacity;
        _morphUseIntegerPrices = IsAllIntegerPrices(from.Points) && IsAllIntegerPrices(to.Points);

        _morphStartTicks = startTicks;
        _morphActive = true;
    }

    private static bool IsAllIntegerPrices(IReadOnlyList<VisualPointSnapshot> points)
    {
        foreach (VisualPointSnapshot pt in points)
        {
            if (Math.Abs(pt.Price - Math.Round(pt.Price)) > 1e-4)
                return false;
        }
        return true;
    }

    private static int[] ComputeAnchorIndices(int minorCount, int majorCount)
    {
        var anchors = new int[minorCount];
        if (minorCount == 1)
        {
            anchors[0] = (majorCount - 1) / 2;
            return anchors;
        }

        for (int j = 0; j < minorCount; j++)
            anchors[j] = (int)Math.Round(j * (majorCount - 1) / (double)(minorCount - 1));
        return anchors;
    }

    private static void BuildMorphPointSlots(
        IReadOnlyList<VisualPointSnapshot> from,
        IReadOnlyList<VisualPointSnapshot> to,
        List<MorphPointSlot> output)
    {
        int m = from.Count;
        int n = to.Count;
        if (m == 0 || n == 0) return;

        if (m == n)
        {
            for (int i = 0; i < m; i++)
                output.Add(MakePointSlot(from[i], to[i]));
            return;
        }

        if (n > m)
        {
            int[] anchors = ComputeAnchorIndices(m, n);
            var interpolatedFrom = new VisualPointSnapshot[n];
            if (m == 1)
            {
                for (int k = 0; k < n; k++)
                {
                    interpolatedFrom[k] = new VisualPointSnapshot
                    {
                        U = from[0].U,
                        V = from[0].V,
                        Price = from[0].Price,
                        TimestampTicks = from[0].TimestampTicks,
                        Opacity = k == anchors[0] ? from[0].Opacity : 0.0
                    };
                }
            }
            else
            {
                for (int j = 0; j < m - 1; j++)
                {
                    int k0 = anchors[j];
                    int k1 = anchors[j + 1];
                    if (j == 0)
                        interpolatedFrom[k0] = from[0];
                    for (int k = k0 + 1; k < k1; k++)
                    {
                        double frac = (k - k0) / (double)(k1 - k0);
                        VisualPointSnapshot sample = LerpPoint(from[j], from[j + 1], frac);
                        interpolatedFrom[k] = new VisualPointSnapshot
                        {
                            U = sample.U,
                            V = sample.V,
                            Price = sample.Price,
                            TimestampTicks = sample.TimestampTicks,
                            Opacity = 0.0
                        };
                    }
                    interpolatedFrom[k1] = from[j + 1];
                }
            }

            for (int k = 0; k < n; k++)
                output.Add(MakePointSlot(interpolatedFrom[k], to[k]));
            return;
        }

        // m > n：先保留全部旧点，非锚点在目标曲线插值位收拢淡出
        int[] toAnchors = ComputeAnchorIndices(n, m);
        var interpolatedTo = new VisualPointSnapshot[m];
        if (n == 1)
        {
            for (int k = 0; k < m; k++)
            {
                interpolatedTo[k] = new VisualPointSnapshot
                {
                    U = to[0].U,
                    V = to[0].V,
                    Price = to[0].Price,
                    TimestampTicks = to[0].TimestampTicks,
                    Opacity = k == toAnchors[0] ? to[0].Opacity : 0.0
                };
            }
        }
        else
        {
            for (int j = 0; j < n - 1; j++)
            {
                int k0 = toAnchors[j];
                int k1 = toAnchors[j + 1];
                if (j == 0)
                    interpolatedTo[k0] = to[0];
                for (int k = k0 + 1; k < k1; k++)
                {
                    double frac = (k - k0) / (double)(k1 - k0);
                    VisualPointSnapshot sample = LerpPoint(to[j], to[j + 1], frac);
                    interpolatedTo[k] = new VisualPointSnapshot
                    {
                        U = sample.U,
                        V = sample.V,
                        Price = sample.Price,
                        TimestampTicks = sample.TimestampTicks,
                        Opacity = 0.0
                    };
                }
                interpolatedTo[k1] = to[j + 1];
            }
        }

        for (int k = 0; k < m; k++)
            output.Add(MakePointSlot(from[k], interpolatedTo[k]));
    }

    private static MorphPointSlot MakePointSlot(VisualPointSnapshot from, VisualPointSnapshot to) => new()
    {
        FromU = from.U,
        ToU = to.U,
        FromV = from.V,
        ToV = to.V,
        FromPrice = from.Price,
        ToPrice = to.Price,
        FromTimestampTicks = from.TimestampTicks,
        ToTimestampTicks = to.TimestampTicks,
        FromOpacity = from.Opacity,
        ToOpacity = to.Opacity
    };

    private static void BuildMorphYTickSlots(
        IReadOnlyList<VisualYTickSnapshot> from,
        IReadOnlyList<VisualYTickSnapshot> to,
        List<MorphYTickSlot> output)
    {
        int m = from.Count;
        int n = to.Count;
        if (m == 0 || n == 0) return;

        if (m == n)
        {
            for (int i = 0; i < m; i++)
                output.Add(MakeYTickSlot(from[i], to[i]));
            return;
        }

        if (n > m)
        {
            int[] anchors = ComputeAnchorIndices(m, n);
            var interpolatedFrom = new VisualYTickSnapshot[n];
            if (m == 1)
            {
                for (int k = 0; k < n; k++)
                {
                    interpolatedFrom[k] = new VisualYTickSnapshot
                    {
                        V = from[0].V,
                        Value = to[k].Value,
                        Opacity = k == anchors[0] ? from[0].Opacity : 0.0
                    };
                }
            }
            else
            {
                for (int j = 0; j < m - 1; j++)
                {
                    int k0 = anchors[j];
                    int k1 = anchors[j + 1];
                    if (j == 0)
                        interpolatedFrom[k0] = from[0];
                    for (int k = k0 + 1; k < k1; k++)
                    {
                        double frac = (k - k0) / (double)(k1 - k0);
                        VisualYTickSnapshot sample = LerpYTick(from[j], from[j + 1], frac);
                        interpolatedFrom[k] = new VisualYTickSnapshot
                        {
                            V = sample.V,
                            Value = to[k].Value,
                            Opacity = 0.0
                        };
                    }
                    interpolatedFrom[k1] = from[j + 1];
                }
            }

            for (int k = 0; k < n; k++)
                output.Add(MakeYTickSlot(interpolatedFrom[k], to[k]));
            return;
        }

        int[] toAnchors = ComputeAnchorIndices(n, m);
        var interpolatedTo = new VisualYTickSnapshot[m];
        if (n == 1)
        {
            for (int k = 0; k < m; k++)
            {
                interpolatedTo[k] = new VisualYTickSnapshot
                {
                    V = to[0].V,
                    Value = to[0].Value,
                    Opacity = k == toAnchors[0] ? to[0].Opacity : 0.0
                };
            }
        }
        else
        {
            for (int j = 0; j < n - 1; j++)
            {
                int k0 = toAnchors[j];
                int k1 = toAnchors[j + 1];
                if (j == 0)
                    interpolatedTo[k0] = to[0];
                for (int k = k0 + 1; k < k1; k++)
                {
                    double frac = (k - k0) / (double)(k1 - k0);
                    VisualYTickSnapshot sample = LerpYTick(to[j], to[j + 1], frac);
                    interpolatedTo[k] = new VisualYTickSnapshot
                    {
                        V = sample.V,
                        Value = sample.Value,
                        Opacity = 0.0
                    };
                }
                interpolatedTo[k1] = to[j + 1];
            }
        }

        for (int k = 0; k < m; k++)
            output.Add(MakeYTickSlot(from[k], interpolatedTo[k]));
    }

    private static MorphYTickSlot MakeYTickSlot(VisualYTickSnapshot from, VisualYTickSnapshot to) => new()
    {
        FromV = from.V,
        ToV = to.V,
        FromValue = from.Value,
        ToValue = to.Value,
        FromOpacity = from.Opacity,
        ToOpacity = to.Opacity
    };

    private void RenderChart()
    {
        if (_points.Count == 0 || ChartHost.Visibility != Visibility.Visible)
            return;

        double totalWidth = ChartHost.ActualWidth;
        double totalHeight = ChartHost.ActualHeight;
        if (totalWidth < 40 || totalHeight < 40)
            return;

        if (_morphActive && _morphPointSlots.Count > 0)
        {
            RenderMorphChart(totalWidth, totalHeight);
            return;
        }

        // 确定当前视野内的时间标签格式：同天 HH:mm:ss，跨天两行 MM-dd / HH:mm
        int visFirst = Math.Clamp((int)Math.Ceiling(_curMinX - 0.01), 0, _points.Count - 1);
        int visLast = Math.Clamp((int)Math.Floor(_curMaxX + 0.01), 0, _points.Count - 1);
        if (visLast < visFirst) visLast = visFirst;

        bool sameDay = _points[visFirst].Timestamp.LocalDateTime.Date == _points[visLast].Timestamp.LocalDateTime.Date;
        string xFormat = sameDay ? "HH:mm:ss" : "MM-dd\nHH:mm";

        // 计算 Y 轴刻度并自动测量左边距与底边距
        List<double> yTicks = ComputeNiceYTicks(_curMinY, _curMaxY);
        (double leftMargin, double bottomMargin) = MeasureAxisMargins(yTicks, sameDay);
        double topMargin = PlotTopMargin;
        double rightMargin = 16;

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
        _lastLeftMargin = leftMargin;
        _lastBottomMargin = bottomMargin;
        _lastSameDay = sameDay;

        double xSpan = Math.Max(1e-6, _curMaxX - _curMinX);
        double ySpan = Math.Max(1e-6, _curMaxY - _curMinY);

        double MapX(double index) => plotLeft + (index - _curMinX) / xSpan * plotWidth;
        double MapY(double price) => plotBottom - (price - _curMinY) / ySpan * plotHeight;

        // 裁剪绘图区：横向严守 [plotLeft, plotRight]，纵向允许上方点标签自然伸展至 0
        PlotLayer.Clip = new RectangleGeometry
        {
            Rect = new Rect(plotLeft, 0, plotWidth, plotBottom + DotRadius + 2)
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
            line.Opacity = 1.0;
            line.Visibility = Visibility.Visible;

            TextBlock lbl = _yLabelPool[i];
            lbl.Text = tick.ToString("0", CultureInfo.InvariantCulture);
            lbl.Opacity = 1.0;
            lbl.Visibility = Visibility.Visible;
            lbl.Measure(InfiniteSize);
            Canvas.SetLeft(lbl, Math.Max(2, plotLeft - 8 - lbl.DesiredSize.Width));
            Canvas.SetTop(lbl, y - lbl.DesiredSize.Height / 2.0);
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
                vLine.Opacity = 1.0;
                vLine.Visibility = Visibility.Visible;
            }
            else
            {
                vLine.Visibility = Visibility.Collapsed;
            }

            double edgeOpacity = ComputeEdgeOpacity(x, plotLeft, plotRight);
            TextBlock xLbl = _xLabelPool[xPoolIdx];
            if (edgeOpacity > 0.02)
            {
                xLbl.Text = _points[i].Timestamp.LocalDateTime.ToString(xFormat, CultureInfo.InvariantCulture);
                xLbl.Opacity = edgeOpacity;
                xLbl.Visibility = Visibility.Visible;
                xLbl.Measure(InfiniteSize);
                Canvas.SetLeft(xLbl, x - xLbl.DesiredSize.Width / 2.0);
                Canvas.SetTop(xLbl, plotBottom + 8);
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
        double renderTargetPrice = _targetAnimActive ? _curTargetPrice : _targetPrice;
        double renderTargetOpacity = _targetAnimActive ? _curTargetOpacity : (_targetPrice > 0 ? 1.0 : 0.0);
        UpdateTargetOverlay(renderTargetPrice, renderTargetPrice > 0 ? MapY(renderTargetPrice) : -1, renderTargetOpacity, plotLeft, plotRight, plotBottom);

        // 4. 绘制折线、实心数据点与点上方价格标签
        int lineStart = Math.Max(0, tickStart - 1);
        int lineEnd = Math.Min(_points.Count - 1, tickEnd + 1);
        var linePoints = new PointCollection();
        int pointPoolIdx = 0;
        int neededPoints = Math.Max(0, lineEnd - lineStart + 1);

        EnsurePointPools(neededPoints);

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
            Canvas.SetLeft(dot, x - DotRadius);
            Canvas.SetTop(dot, y - DotRadius);
            dot.Opacity = 1.0;
            dot.Visibility = Visibility.Visible;

            TextBlock pLbl = _priceLabelPool[pointPoolIdx];
            double labelOpacity = 1.0;
            if (i < _labelFadeStartTicks.Count && _labelFadeStartTicks[i] > 0 && AppSettings.ChartAnimation)
            {
                float rawT = (float)Math.Clamp((now - _labelFadeStartTicks[i]) / (double)Stopwatch.Frequency / durationSec, 0.0, 1.0);
                labelOpacity = AnimationEasing(rawT);
            }
            pLbl.Text = finalPrice.ToString("0", CultureInfo.InvariantCulture);
            pLbl.Opacity = labelOpacity;
            pLbl.Visibility = Visibility.Visible;
            pLbl.Measure(InfiniteSize);
            Canvas.SetLeft(pLbl, x - pLbl.DesiredSize.Width / 2.0);
            Canvas.SetTop(pLbl, Math.Max(2, finalY - pLbl.DesiredSize.Height - PriceLabelVerticalOffset));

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

    private void RenderMorphChart(double totalWidth, double totalHeight)
    {
        double rawT = Math.Clamp((Stopwatch.GetTimestamp() - _morphStartTicks) / (double)Stopwatch.Frequency / MorphDuration.TotalSeconds, 0.0, 1.0);
        float eased = AnimationEasing((float)rawT);

        double leftMargin = Lerp(_morphFromLeftMargin, _morphToLeftMargin, eased);
        double bottomMargin = Lerp(_morphFromBottomMargin, _morphToBottomMargin, eased);
        double topMargin = PlotTopMargin;
        double rightMargin = 16;

        double plotLeft = leftMargin;
        double plotTop = topMargin;
        double plotRight = Math.Max(plotLeft + 20, totalWidth - rightMargin);
        double plotBottom = Math.Max(plotTop + 20, totalHeight - bottomMargin);
        double plotWidth = plotRight - plotLeft;
        double plotHeight = plotBottom - plotTop;

        bool sameDay = rawT < 0.5 ? _morphFromSameDay : _morphToSameDay;
        string xFormat = sameDay ? "HH:mm:ss" : "MM-dd\nHH:mm";

        _lastPlotLeft = plotLeft;
        _lastPlotWidth = plotWidth;
        _lastPlotTop = plotTop;
        _lastPlotBottom = plotBottom;
        _lastLeftMargin = leftMargin;
        _lastBottomMargin = bottomMargin;
        _lastSameDay = sameDay;

        PlotLayer.Clip = new RectangleGeometry
        {
            Rect = new Rect(plotLeft, 0, plotWidth, plotBottom + DotRadius + 2)
        };

        // 1. 连续形变 Y 轴网格与刻度数字
        int yCount = _morphYTickSlots.Count;
        EnsurePoolSize(_yGridPool, GridLayer, yCount, () => new Line { Stroke = _gridBrush, StrokeThickness = 1 });
        EnsurePoolSize(_yLabelPool, GridLayer, yCount, () => new TextBlock
        {
            FontSize = 11,
            Foreground = _axisBrush
        });

        for (int i = 0; i < yCount; i++)
        {
            MorphYTickSlot slot = _morphYTickSlots[i];
            double v = Lerp(slot.FromV, slot.ToV, eased);
            double value = Lerp(slot.FromValue, slot.ToValue, eased);
            double opacity = Math.Clamp(Lerp(slot.FromOpacity, slot.ToOpacity, eased), 0.0, 1.0);
            double y = plotBottom - v * plotHeight;

            Line line = _yGridPool[i];
            TextBlock lbl = _yLabelPool[i];
            if (opacity > 0.02 && y >= plotTop - 16 && y <= plotBottom + 16)
            {
                line.X1 = plotLeft;
                line.X2 = plotRight;
                line.Y1 = y;
                line.Y2 = y;
                line.Opacity = opacity;
                line.Visibility = Visibility.Visible;

                lbl.Text = Math.Round(value).ToString("0", CultureInfo.InvariantCulture);
                lbl.Opacity = opacity;
                lbl.Visibility = Visibility.Visible;
                lbl.Measure(InfiniteSize);
                Canvas.SetLeft(lbl, Math.Max(2, plotLeft - 8 - lbl.DesiredSize.Width));
                Canvas.SetTop(lbl, y - lbl.DesiredSize.Height / 2.0);
            }
            else
            {
                line.Visibility = Visibility.Collapsed;
                lbl.Visibility = Visibility.Collapsed;
            }
        }
        CollapseExcess(_yGridPool, yCount);
        CollapseExcess(_yLabelPool, yCount);

        // 2. 连续形变目标价虚线
        double targetOpacity = Math.Clamp(Lerp(_morphFromTargetOpacity, _morphToTargetOpacity, eased), 0.0, 1.0);
        double targetV = Lerp(_morphFromTargetV, _morphToTargetV, eased);
        double targetPrice = Lerp(_morphFromTargetPrice, _morphToTargetPrice, eased);
        double targetY = plotBottom - targetV * plotHeight;
        UpdateTargetOverlay(targetPrice, targetY, targetOpacity, plotLeft, plotRight, plotBottom);

        // 3. 连续形变折线、X 轴时间刻度、数据点圆点与上方价格标签
        int pointCount = _morphPointSlots.Count;
        EnsurePoolSize(_xGridPool, GridLayer, pointCount, () => new Line { Stroke = _gridBrush, StrokeThickness = 1 });
        EnsurePoolSize(_xLabelPool, GridLayer, pointCount, () => new TextBlock
        {
            FontSize = 11,
            Foreground = _axisBrush,
            TextAlignment = TextAlignment.Center
        });
        EnsurePointPools(pointCount);

        var linePoints = new PointCollection();
        for (int i = 0; i < pointCount; i++)
        {
            MorphPointSlot slot = _morphPointSlots[i];
            double u = Lerp(slot.FromU, slot.ToU, eased);
            double v = Lerp(slot.FromV, slot.ToV, eased);
            double price = Lerp(slot.FromPrice, slot.ToPrice, eased);
            long ticks = (long)Math.Clamp(
                Math.Round(Lerp(slot.FromTimestampTicks, slot.ToTimestampTicks, eased)),
                DateTime.MinValue.Ticks,
                DateTime.MaxValue.Ticks);
            double slotOpacity = Math.Clamp(Lerp(slot.FromOpacity, slot.ToOpacity, eased), 0.0, 1.0);

            double x = plotLeft + u * plotWidth;
            double y = plotBottom - v * plotHeight;
            linePoints.Add(new Point(x, y));

            Line vLine = _xGridPool[i];
            if (slotOpacity > 0.02 && x >= plotLeft - 0.5 && x <= plotRight + 0.5)
            {
                vLine.X1 = x;
                vLine.X2 = x;
                vLine.Y1 = plotTop;
                vLine.Y2 = plotBottom;
                vLine.Opacity = slotOpacity;
                vLine.Visibility = Visibility.Visible;
            }
            else
            {
                vLine.Visibility = Visibility.Collapsed;
            }

            double combinedXOpacity = ComputeEdgeOpacity(x, plotLeft, plotRight) * slotOpacity;
            TextBlock xLbl = _xLabelPool[i];
            if (combinedXOpacity > 0.02)
            {
                xLbl.Text = new DateTime(ticks, DateTimeKind.Local).ToString(xFormat, CultureInfo.InvariantCulture);
                xLbl.Opacity = combinedXOpacity;
                xLbl.Visibility = Visibility.Visible;
                xLbl.Measure(InfiniteSize);
                Canvas.SetLeft(xLbl, x - xLbl.DesiredSize.Width / 2.0);
                Canvas.SetTop(xLbl, plotBottom + 8);
            }
            else
            {
                xLbl.Visibility = Visibility.Collapsed;
            }

            Ellipse dot = _dotPool[i];
            dot.Tag = null;
            Visual dotVisual = ElementCompositionPreview.GetElementVisual(dot);
            dotVisual.StopAnimation("Scale");
            dotVisual.Scale = Vector3.One;
            Canvas.SetLeft(dot, x - DotRadius);
            Canvas.SetTop(dot, y - DotRadius);
            dot.Opacity = slotOpacity;
            dot.Visibility = slotOpacity > 0.02 ? Visibility.Visible : Visibility.Collapsed;

            TextBlock pLbl = _priceLabelPool[i];
            if (slotOpacity > 0.02)
            {
                pLbl.Text = _morphUseIntegerPrices
                    ? Math.Round(price).ToString("0", CultureInfo.InvariantCulture)
                    : FormatInterpolatedNumber(price, slot.FromPrice, slot.ToPrice, isFinal: false);
                pLbl.Opacity = slotOpacity;
                pLbl.Visibility = Visibility.Visible;
                pLbl.Measure(InfiniteSize);
                Canvas.SetLeft(pLbl, x - pLbl.DesiredSize.Width / 2.0);
                Canvas.SetTop(pLbl, Math.Max(2, y - pLbl.DesiredSize.Height - PriceLabelVerticalOffset));
            }
            else
            {
                pLbl.Visibility = Visibility.Collapsed;
            }
        }

        PricePolyline.Points = linePoints;
        PricePolyline.Visibility = linePoints.Count >= 2 ? Visibility.Visible : Visibility.Collapsed;

        CollapseExcess(_xGridPool, pointCount);
        CollapseExcess(_xLabelPool, pointCount);
        CollapseExcess(_dotPool, pointCount);
        CollapseExcess(_priceLabelPool, pointCount);
    }

    private void EnsurePointPools(int neededPoints)
    {
        EnsurePoolSize(_dotPool, PlotLayer, neededPoints, () =>
        {
            var dot = new Ellipse
            {
                Width = DotSize,
                Height = DotSize,
                Fill = _curveBrush
            };
            ElementCompositionPreview.GetElementVisual(dot).CenterPoint = new Vector3((float)DotRadius, (float)DotRadius, 0f);
            return dot;
        });
        EnsurePoolSize(_priceLabelPool, PlotLayer, neededPoints, () => new TextBlock
        {
            FontSize = PriceLabelFontSize,
            Foreground = _labelBrush,
            TextAlignment = TextAlignment.Center
        });
    }

    private static double ComputeEdgeOpacity(double x, double plotLeft, double plotRight)
    {
        if (x < plotLeft)
            return Math.Clamp(1.0 - (plotLeft - x) / 24.0, 0.0, 1.0);
        if (x > plotRight)
            return Math.Clamp(1.0 - (x - plotRight) / 24.0, 0.0, 1.0);
        return 1.0;
    }

    private void UpdateTargetOverlay(double targetPrice, double targetY, double opacity, double plotLeft, double plotRight, double plotBottom)
    {
        if (targetPrice > 0 && opacity > 0.02 && targetY >= 4 && targetY <= plotBottom)
        {
            TargetLine.X1 = plotLeft;
            TargetLine.X2 = plotRight;
            TargetLine.Y1 = targetY;
            TargetLine.Y2 = targetY;
            TargetLine.Opacity = opacity;
            TargetLine.Visibility = Visibility.Visible;

            TargetLabel.Text = AppLanguage.Format(
                "Price.ChartTarget",
                Math.Round(targetPrice, 2).ToString("0.##", CultureInfo.InvariantCulture));
            TargetLabel.Opacity = opacity;
            TargetLabel.Visibility = Visibility.Visible;
            TargetLabel.Measure(InfiniteSize);
            double lblX = plotLeft + 6;
            double lblY = targetY - TargetLabel.DesiredSize.Height - 3;
            if (lblY < 2)
                lblY = targetY + 3;
            Canvas.SetLeft(TargetLabel, lblX);
            Canvas.SetTop(TargetLabel, lblY);
        }
        else
        {
            TargetLine.Visibility = Visibility.Collapsed;
            TargetLabel.Visibility = Visibility.Collapsed;
        }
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

        CompleteMorphImmediately();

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

        CompleteMorphImmediately();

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

    private static readonly Vector3 HoveredDotScale = new(1.38f, 1.38f, 1f);

    private void SetDotHovered(int sampleIndex, bool hovered, bool animate)
    {
        if (sampleIndex < 0) return;

        foreach (Ellipse dot in _dotPool)
        {
            if (dot.Visibility != Visibility.Visible || dot.Tag is not int idx || idx != sampleIndex)
                continue;

            Visual visual = ElementCompositionPreview.GetElementVisual(dot);
            visual.CenterPoint = new Vector3((float)DotRadius, (float)DotRadius, 0f);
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
        if (_morphActive || _points.Count == 0 || ChartHost.Visibility != Visibility.Visible || _lastPlotWidth <= 1)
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
        HoverGuideLine.Y1 = Math.Clamp(py + DotRadius + 3.0, _lastPlotTop, _lastPlotBottom);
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

    /// <summary>仅在初始化与切换语言时更新汇总条静态文案，切换房型或刷新数据时保持文字静止不闪烁。</summary>
    private void ApplySummaryStaticLabels()
    {
        (string curPrefix, _) = SplitCurrencyTemplate("Price.ChartCurrent");
        (string minPrefix, _) = SplitCurrencyTemplate("Price.ChartMin");
        (string maxPrefix, _) = SplitCurrencyTemplate("Price.ChartMax");

        CurrentLabelText.Text = curPrefix;
        MinLabelText.Text = minPrefix;
        MaxLabelText.Text = maxPrefix;
    }

    private static (string Prefix, string Suffix) SplitCurrencyTemplate(string resourceKey)
    {
        string template = AppLanguage.Get(resourceKey);
        int currencyTokenIdx = template.IndexOf("¥{0}", StringComparison.Ordinal);
        if (currencyTokenIdx >= 0)
            return (template[..currencyTokenIdx].Trim(), template[(currencyTokenIdx + 4)..].Trim());

        int argIdx = template.IndexOf("{0}", StringComparison.Ordinal);
        if (argIdx >= 0)
            return (template[..argIdx].Trim(), template[(argIdx + 3)..].Trim());

        return (template.Trim(), string.Empty);
    }

    private static string FormatInterpolatedNumber(double value, double from, double to, bool isFinal)
    {
        if (isFinal)
            return value.ToString("0.##", CultureInfo.InvariantCulture);

        bool bothIntegers = Math.Abs(from - Math.Round(from)) < 1e-4 &&
                            Math.Abs(to - Math.Round(to)) < 1e-4;
        return bothIntegers
            ? Math.Round(value).ToString("0", CultureInfo.InvariantCulture)
            : Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture);
    }

    /// <summary>更新图表顶部轻量汇总条（仅刷新数值与状态胶囊，当前/最低/最高等静态文字保持静止）。</summary>
    private void UpdateSummaryBar(bool animate = false, bool forceRefreshLabels = false)
    {
        if (_points.Count == 0)
        {
            _summaryInitialized = false;
            _summaryAnimActive = false;
            _targetStatusKind = TargetStatusKind.None;
            SummaryBar.Visibility = Visibility.Collapsed;
            return;
        }

        double current = _points[^1].Price;
        double min = _points.Min(p => p.Price);
        double max = _points.Max(p => p.Price);

        TargetStatusKind nextKind = TargetStatusKind.None;
        bool reached = false;
        double nextDiffAbs = 0;

        if (_targetPrice > 0)
        {
            double diff = current - _targetPrice;
            reached = diff <= 0;
            if (diff < -0.005)
            {
                nextKind = TargetStatusKind.Reached;
                nextDiffAbs = Math.Abs(diff);
            }
            else if (reached)
            {
                nextKind = TargetStatusKind.Met;
            }
            else
            {
                nextKind = TargetStatusKind.Gap;
                nextDiffAbs = diff;
            }
        }

        ApplyTargetStatusLabelsIfNeeded(nextKind, reached, forceRefreshLabels);

        bool shouldAnimate = animate && _summaryInitialized && AppSettings.ChartAnimation && IsLoaded;
        if (shouldAnimate)
        {
            _fromSummaryCurrent = _curSummaryCurrent;
            _toSummaryCurrent = current;
            _fromSummaryMin = _curSummaryMin;
            _toSummaryMin = min;
            _fromSummaryMax = _curSummaryMax;
            _toSummaryMax = max;
            _fromSummaryTargetDiff = _targetStatusKind == TargetStatusKind.Met ? 0 : _curSummaryTargetDiff;
            _toSummaryTargetDiff = nextDiffAbs;

            bool anyChanged = Math.Abs(_toSummaryCurrent - _fromSummaryCurrent) > 1e-4 ||
                              Math.Abs(_toSummaryMin - _fromSummaryMin) > 1e-4 ||
                              Math.Abs(_toSummaryMax - _fromSummaryMax) > 1e-4 ||
                              (nextKind is TargetStatusKind.Gap or TargetStatusKind.Reached &&
                               Math.Abs(_toSummaryTargetDiff - _fromSummaryTargetDiff) > 1e-4);

            if (anyChanged)
            {
                _summaryAnimStartTicks = Stopwatch.GetTimestamp();
                _summaryAnimActive = true;
                EnsureRenderLoop();
                ApplySummaryNumericTexts(isFinal: false);
            }
            else
            {
                _summaryAnimActive = false;
                _curSummaryCurrent = current;
                _curSummaryMin = min;
                _curSummaryMax = max;
                _curSummaryTargetDiff = nextDiffAbs;
                ApplySummaryNumericTexts(isFinal: true);
            }
        }
        else
        {
            _summaryAnimActive = false;
            _curSummaryCurrent = _fromSummaryCurrent = _toSummaryCurrent = current;
            _curSummaryMin = _fromSummaryMin = _toSummaryMin = min;
            _curSummaryMax = _fromSummaryMax = _toSummaryMax = max;
            _curSummaryTargetDiff = _fromSummaryTargetDiff = _toSummaryTargetDiff = nextDiffAbs;
            ApplySummaryNumericTexts(isFinal: true);
        }

        _summaryInitialized = true;
        SummaryBar.Visibility = Visibility.Visible;
    }

    private void ApplyTargetStatusLabelsIfNeeded(TargetStatusKind nextKind, bool reached, bool forceRefreshLabels)
    {
        if (nextKind == TargetStatusKind.None)
        {
            _targetStatusKind = TargetStatusKind.None;
            _targetStatusReached = false;
            TargetStatusBadge.Visibility = Visibility.Collapsed;
            return;
        }

        bool stateChanged = nextKind != _targetStatusKind ||
                            reached != _targetStatusReached ||
                            forceRefreshLabels ||
                            TargetStatusBadge.Visibility != Visibility.Visible;

        _targetStatusKind = nextKind;
        _targetStatusReached = reached;

        if (!stateChanged)
            return;

        if (nextKind == TargetStatusKind.Met)
        {
            TargetStatusPrefixText.Text = AppLanguage.Get("Price.ChartTargetMet");
            TargetStatusPrefixText.Visibility = Visibility.Visible;
            TargetStatusValueText.Visibility = Visibility.Collapsed;
            TargetStatusSuffixText.Visibility = Visibility.Collapsed;
        }
        else
        {
            string key = nextKind == TargetStatusKind.Reached ? "Price.ChartTargetReached" : "Price.ChartTargetGap";
            (string prefix, string suffix) = SplitCurrencyTemplate(key);

            TargetStatusPrefixText.Text = prefix;
            TargetStatusPrefixText.Visibility = prefix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            TargetStatusValueText.Visibility = Visibility.Visible;
            TargetStatusSuffixText.Text = suffix;
            TargetStatusSuffixText.Visibility = suffix.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        ApplySummaryThemeBrushes();
        TargetStatusBadge.Visibility = Visibility.Visible;
    }

    private void ApplySummaryNumericTexts(bool isFinal)
    {
        CurrentValueText.Text = "¥" + FormatInterpolatedNumber(_curSummaryCurrent, _fromSummaryCurrent, _toSummaryCurrent, isFinal);
        MinValueText.Text = "¥" + FormatInterpolatedNumber(_curSummaryMin, _fromSummaryMin, _toSummaryMin, isFinal);
        MaxValueText.Text = "¥" + FormatInterpolatedNumber(_curSummaryMax, _fromSummaryMax, _toSummaryMax, isFinal);

        if (_targetStatusKind is TargetStatusKind.Gap or TargetStatusKind.Reached)
        {
            TargetStatusValueText.Text = "¥" + FormatInterpolatedNumber(_curSummaryTargetDiff, _fromSummaryTargetDiff, _toSummaryTargetDiff, isFinal);
        }
    }

    private void ApplySummaryThemeBrushes()
    {
        if (_targetStatusKind == TargetStatusKind.None)
            return;

        Brush badgeBackground;
        Brush badgeForeground;
        if (_targetStatusReached)
        {
            (badgeBackground, badgeForeground) = UiHelpers.GetSuccessBadgeBrushes(this);
        }
        else
        {
            badgeBackground = GetThemeBrush("ControlFillColorDefaultBrush");
            badgeForeground = GetThemeBrush("TextFillColorSecondaryBrush");
        }

        TargetStatusBadge.Background = badgeBackground;
        TargetStatusPrefixText.Foreground = badgeForeground;
        TargetStatusValueText.Foreground = badgeForeground;
        TargetStatusSuffixText.Foreground = badgeForeground;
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
        UiHelpers.TryFindThemeResource(UiHelpers.ResolveEffectiveTheme(this), key, out value);
}
