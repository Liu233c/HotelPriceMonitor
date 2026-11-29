using System;
using System.Collections.Generic;
using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;
using Windows.UI;
using Path = Microsoft.UI.Xaml.Shapes.Path;

namespace ctripHotelMonitor.Controls;

[TemplatePart(Name = PartSurface, Type = typeof(Grid))]
[TemplatePart(Name = PartIconMark, Type = typeof(Path))]
[TemplatePart(Name = PartTitleBlock, Type = typeof(TextBlock))]
[TemplatePart(Name = PartSubTitleBlock, Type = typeof(TextBlock))]
[TemplatePart(Name = PartCloseButton, Type = typeof(Button))]
[TemplatePart(Name = PartIndicatorLeft, Type = typeof(Border))]
public sealed partial class GrowlCard : Control
{
    private const string PartSurface = "PART_Surface";
    private const string PartIconMark = "PART_IconMark";
    private const string PartTitleBlock = "PART_TitleBlock";
    private const string PartSubTitleBlock = "PART_SubTitleBlock";
    private const string PartCloseButton = "PART_CloseButton";
    private const string PartIndicatorLeft = "PART_IndicatorLeft";

    private static readonly Dictionary<GrowlCardSeverity, string> MarkPaths = new()
    {
        [GrowlCardSeverity.Attention] = "M12 6.5C9.8 6.5 8.5 8.2 8.5 10.2V12.5L7.5 14.5H16.5L15.5 12.5V10.2C15.5 8.2 14.2 6.5 12 6.5ZM10.5 16.5C10.8 17.3 11.3 17.6 12 17.6C12.7 17.6 13.2 17.3 13.5 16.5",
        [GrowlCardSeverity.Success] = "M7.8 12.4L10.6 15.2L16.3 9.2",
        [GrowlCardSeverity.Warning] = "M12 7V13.2M12 16.6H12.01",
        [GrowlCardSeverity.Error] = "M8.6 8.6L15.4 15.4M15.4 8.6L8.6 15.4",
        [GrowlCardSeverity.Info] = "M12 11V16.8M12 7.4H12.01"
    };

    private readonly Stopwatch _stopwatch = new();
    private readonly SolidColorBrush _indicatorBrush = new();
    private DispatcherQueueTimer? _timer;
    private bool _isPointerOver;
    private bool _syncingOpen;
    private bool _isClosing;
    private bool _announced;

    private Grid? _surface;
    private Path? _iconMark;
    private TextBlock? _titleBlock;
    private TextBlock? _subTitleBlock;
    private Button? _closeButton;
    private Border? _indicatorLeft;

    public GrowlCard()
    {
        DefaultStyleKey = typeof(GrowlCard);

        Loaded += (_, _) =>
        {
            StartAutoClose();
            Announce();
        };
        Unloaded += (_, _) => StopAutoClose();

        ActualThemeChanged += (_, _) => _indicatorBrush.Color = ResolveIndicatorColor(Severity);

        PointerEntered += (_, _) =>
        {
            _isPointerOver = true;
            if (PauseAutoCloseOnPointerOver) _stopwatch.Stop();
        };

        PointerExited += (_, _) =>
        {
            _isPointerOver = false;
            if (_timer?.IsRunning == true) _stopwatch.Start();
        };

        RegisterPropertyChangedCallback(VisibilityProperty, (_, _) =>
        {
            if (!_syncingOpen) IsOpen = Visibility == Visibility.Visible;
        });
    }

    public string Title
    {
        get => (string)GetValue(TitleProperty);
        set => SetValue(TitleProperty, value);
    }

    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.Register(nameof(Title), typeof(string), typeof(GrowlCard), new PropertyMetadata(string.Empty, OnVisualChanged));

    public string SubTitle
    {
        get => (string)GetValue(SubTitleProperty);
        set => SetValue(SubTitleProperty, value);
    }

    public static readonly DependencyProperty SubTitleProperty =
        DependencyProperty.Register(nameof(SubTitle), typeof(string), typeof(GrowlCard), new PropertyMetadata(string.Empty, OnVisualChanged));

    public GrowlCardSeverity Severity
    {
        get => (GrowlCardSeverity)GetValue(SeverityProperty);
        set => SetValue(SeverityProperty, value);
    }

    public static readonly DependencyProperty SeverityProperty =
        DependencyProperty.Register(nameof(Severity), typeof(GrowlCardSeverity), typeof(GrowlCard), new PropertyMetadata(GrowlCardSeverity.Attention, OnVisualChanged));

    public bool IsOpen
    {
        get => (bool)GetValue(IsOpenProperty);
        set => SetValue(IsOpenProperty, value);
    }

    public static readonly DependencyProperty IsOpenProperty =
        DependencyProperty.Register(nameof(IsOpen), typeof(bool), typeof(GrowlCard), new PropertyMetadata(true, OnIsOpenChanged));

    public GrowlCardAutoClose AutoClose
    {
        get => (GrowlCardAutoClose)GetValue(AutoCloseProperty);
        set => SetValue(AutoCloseProperty, value);
    }

    public static readonly DependencyProperty AutoCloseProperty =
        DependencyProperty.Register(nameof(AutoClose), typeof(GrowlCardAutoClose), typeof(GrowlCard), new PropertyMetadata(GrowlCardAutoClose.None, OnAutoCloseChanged));

    public TimeSpan AutoCloseDuration
    {
        get => (TimeSpan)GetValue(AutoCloseDurationProperty);
        set => SetValue(AutoCloseDurationProperty, value);
    }

    public static readonly DependencyProperty AutoCloseDurationProperty =
        DependencyProperty.Register(nameof(AutoCloseDuration), typeof(TimeSpan), typeof(GrowlCard), new PropertyMetadata(TimeSpan.FromSeconds(5), OnAutoCloseChanged));

    public bool PauseAutoCloseOnPointerOver
    {
        get => (bool)GetValue(PauseAutoCloseOnPointerOverProperty);
        set => SetValue(PauseAutoCloseOnPointerOverProperty, value);
    }

    public static readonly DependencyProperty PauseAutoCloseOnPointerOverProperty =
        DependencyProperty.Register(nameof(PauseAutoCloseOnPointerOver), typeof(bool), typeof(GrowlCard), new PropertyMetadata(true));

    public bool ShowCloseButton
    {
        get => (bool)GetValue(ShowCloseButtonProperty);
        set => SetValue(ShowCloseButtonProperty, value);
    }

    public static readonly DependencyProperty ShowCloseButtonProperty =
        DependencyProperty.Register(nameof(ShowCloseButton), typeof(bool), typeof(GrowlCard), new PropertyMetadata(true, OnVisualChanged));

    public double IndicatorThickness
    {
        get => (double)GetValue(IndicatorThicknessProperty);
        set => SetValue(IndicatorThicknessProperty, value);
    }

    public static readonly DependencyProperty IndicatorThicknessProperty =
        DependencyProperty.Register(nameof(IndicatorThickness), typeof(double), typeof(GrowlCard), new PropertyMetadata(3d));

    public event TypedEventHandler<GrowlCard, object?>? Closed;

    internal Action<Action>? CloseAnimator { get; set; }
    internal bool IsClosing => _isClosing;

    private bool IsAutoCloseEnabled => (AutoClose & Severity switch
    {
        GrowlCardSeverity.Attention => GrowlCardAutoClose.Attention,
        GrowlCardSeverity.Success => GrowlCardAutoClose.Success,
        GrowlCardSeverity.Warning => GrowlCardAutoClose.Warning,
        GrowlCardSeverity.Error => GrowlCardAutoClose.Error,
        GrowlCardSeverity.Info => GrowlCardAutoClose.Info,
        _ => GrowlCardAutoClose.None
    }) != GrowlCardAutoClose.None;

    public void Close()
    {
        if (CloseAnimator is null || !IsOpen || !IsLoaded)
        {
            IsOpen = false;
            return;
        }

        if (_isClosing) return;
        _isClosing = true;
        StopAutoClose();

        CloseAnimator(() =>
        {
            _isClosing = false;
            IsOpen = false;
        });
    }

    internal void RestartAutoClose() => StartAutoClose();

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        if (_closeButton is not null)
            _closeButton.Click -= OnCloseButtonClick;

        _surface = GetTemplateChild(PartSurface) as Grid;
        _iconMark = GetTemplateChild(PartIconMark) as Path;
        _titleBlock = GetTemplateChild(PartTitleBlock) as TextBlock;
        _subTitleBlock = GetTemplateChild(PartSubTitleBlock) as TextBlock;
        _closeButton = GetTemplateChild(PartCloseButton) as Button;
        _indicatorLeft = GetTemplateChild(PartIndicatorLeft) as Border;

        if (_closeButton is not null)
        {
            _closeButton.Click += OnCloseButtonClick;
            AutomationProperties.SetName(_closeButton, "Close");
        }

        if (_indicatorLeft is not null)
            _indicatorLeft.Background = _indicatorBrush;

        Commit();
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new GrowlCardAutomationPeer(this);

    internal string GetAutomationText()
    {
        bool hasTitle = !string.IsNullOrEmpty(Title);
        bool hasSubTitle = !string.IsNullOrEmpty(SubTitle);
        return hasTitle && hasSubTitle ? $"{Title}. {SubTitle}" : hasTitle ? Title : SubTitle;
    }

    private void Commit()
    {
        if (_titleBlock is not null) _titleBlock.Text = Title;
        if (_subTitleBlock is not null) _subTitleBlock.Text = SubTitle;

        _indicatorBrush.Color = ResolveIndicatorColor(Severity);

        VisualStateManager.GoToState(this, !string.IsNullOrEmpty(Title) ? "TitleVisible" : "TitleCollapsed", false);
        VisualStateManager.GoToState(this, !string.IsNullOrEmpty(SubTitle) ? "SubTitleVisible" : "SubTitleCollapsed", false);
        VisualStateManager.GoToState(this, ShowCloseButton ? "CloseButtonVisible" : "CloseButtonCollapsed", false);
        VisualStateManager.GoToState(this, $"IconColor{Severity}", false);
        VisualStateManager.GoToState(this, $"IconForeground{Severity}", false);

        if (_iconMark is not null)
            _iconMark.Data = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), MarkPaths[Severity]);
    }

    private Color ResolveIndicatorColor(GrowlCardSeverity severity)
    {
        return _surface?.Resources[$"{severity}IndicatorBrush"] is SolidColorBrush brush
            ? brush.Color
            : _indicatorBrush.Color;
    }

    private void ApplyIsOpen(bool isOpen)
    {
        if (_syncingOpen) return;
        _syncingOpen = true;
        try
        {
            if (isOpen)
            {
                Visibility = Visibility.Visible;
                StartAutoClose();
            }
            else
            {
                StopAutoClose();
                Visibility = Visibility.Collapsed;
                Closed?.Invoke(this, null);
            }
        }
        finally
        {
            _syncingOpen = false;
        }
    }

    private void StartAutoClose()
    {
        StopAutoClose();
        if (!IsAutoCloseEnabled || !IsLoaded || Visibility != Visibility.Visible)
            return;

        _stopwatch.Restart();
        if (_isPointerOver && PauseAutoCloseOnPointerOver)
            _stopwatch.Stop();

        _timer ??= DispatcherQueue.CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(50);
        _timer.Tick -= OnTimerTick;
        _timer.Tick += OnTimerTick;
        _timer.Start();
    }

    private void StopAutoClose()
    {
        _timer?.Stop();
        _stopwatch.Reset();
    }

    private void OnTimerTick(DispatcherQueueTimer sender, object args)
    {
        if (!_stopwatch.IsRunning) return;
        if (_stopwatch.Elapsed >= AutoCloseDuration)
            Close();
    }

    private void Announce()
    {
        if (_announced) return;
        _announced = true;
        if (FrameworkElementAutomationPeer.FromElement(this) is { } peer)
            peer.RaiseNotificationEvent(AutomationNotificationKind.ActionCompleted, AutomationNotificationProcessing.ImportantMostRecent, GetAutomationText(), nameof(GrowlCard));
    }

    private void OnCloseButtonClick(object sender, RoutedEventArgs e) => Close();
    private static void OnIsOpenChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((GrowlCard)d).ApplyIsOpen((bool)e.NewValue);
    private static void OnVisualChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((GrowlCard)d).Commit();
    private static void OnAutoCloseChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => ((GrowlCard)d).StartAutoClose();
}

internal sealed partial class GrowlCardAutomationPeer(GrowlCard owner) : FrameworkElementAutomationPeer(owner)
{
    private GrowlCard Card => (GrowlCard)Owner;
    protected override string GetClassNameCore() => nameof(GrowlCard);
    protected override string GetNameCore() => string.IsNullOrEmpty(Card.GetAutomationText()) ? base.GetNameCore() : Card.GetAutomationText();
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Group;
}
