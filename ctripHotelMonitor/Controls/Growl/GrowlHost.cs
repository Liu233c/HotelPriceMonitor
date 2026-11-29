using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace ctripHotelMonitor.Controls;

[TemplatePart(Name = "PART_TopRight", Type = typeof(Panel))]
public sealed partial class GrowlHost : Control
{
    private readonly List<GrowlHandle> _handles = new();
    private Panel? _topRightPanel;

    public GrowlHost()
    {
        DefaultStyleKey = typeof(GrowlHost);

        SizeChanged += (_, _) => RefreshWidthLimits();
        RegisterPropertyChangedCallback(PaddingProperty, (_, _) => RefreshWidthLimits());

        Loaded += (_, _) => Growl.Register(this);
        Unloaded += (_, _) => Growl.Unregister(this);
    }

    public string HostKey
    {
        get => (string)GetValue(HostKeyProperty);
        set => SetValue(HostKeyProperty, value);
    }

    public static readonly DependencyProperty HostKeyProperty =
        DependencyProperty.Register(nameof(HostKey), typeof(string), typeof(GrowlHost), new PropertyMetadata(string.Empty, OnHostKeyChanged));

    public double Spacing
    {
        get => (double)GetValue(SpacingProperty);
        set => SetValue(SpacingProperty, value);
    }

    public static readonly DependencyProperty SpacingProperty =
        DependencyProperty.Register(nameof(Spacing), typeof(double), typeof(GrowlHost), new PropertyMetadata(8d));

    public int MaxVisiblePerPosition
    {
        get => (int)GetValue(MaxVisiblePerPositionProperty);
        set => SetValue(MaxVisiblePerPositionProperty, value);
    }

    public static readonly DependencyProperty MaxVisiblePerPositionProperty =
        DependencyProperty.Register(nameof(MaxVisiblePerPosition), typeof(int), typeof(GrowlHost), new PropertyMetadata(0, (d, _) => ((GrowlHost)d).Pump()));

    public GrowlPosition DefaultPosition
    {
        get => (GrowlPosition)GetValue(DefaultPositionProperty);
        set => SetValue(DefaultPositionProperty, value);
    }

    public static readonly DependencyProperty DefaultPositionProperty =
        DependencyProperty.Register(nameof(DefaultPosition), typeof(GrowlPosition), typeof(GrowlHost), new PropertyMetadata(GrowlPosition.TopRight));

    public GrowlShowAnimation DefaultShowAnimation
    {
        get => (GrowlShowAnimation)GetValue(DefaultShowAnimationProperty);
        set => SetValue(DefaultShowAnimationProperty, value);
    }

    public static readonly DependencyProperty DefaultShowAnimationProperty =
        DependencyProperty.Register(nameof(DefaultShowAnimation), typeof(GrowlShowAnimation), typeof(GrowlHost), new PropertyMetadata(GrowlShowAnimation.Slide));

    public GrowlCloseAnimation DefaultCloseAnimation
    {
        get => (GrowlCloseAnimation)GetValue(DefaultCloseAnimationProperty);
        set => SetValue(DefaultCloseAnimationProperty, value);
    }

    public static readonly DependencyProperty DefaultCloseAnimationProperty =
        DependencyProperty.Register(nameof(DefaultCloseAnimation), typeof(GrowlCloseAnimation), typeof(GrowlHost), new PropertyMetadata(GrowlCloseAnimation.Fade));

    public TimeSpan AnimationDuration
    {
        get => (TimeSpan)GetValue(AnimationDurationProperty);
        set => SetValue(AnimationDurationProperty, value);
    }

    public static readonly DependencyProperty AnimationDurationProperty =
        DependencyProperty.Register(nameof(AnimationDuration), typeof(TimeSpan), typeof(GrowlHost), new PropertyMetadata(TimeSpan.FromMilliseconds(300)));

    public GrowlHandle Show(GrowlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        if (!DispatcherQueue.HasThreadAccess)
            throw new InvalidOperationException("GrowlHost.Show must be called on the UI thread.");

        if (!string.IsNullOrEmpty(options.Key) && _handles.Find(h => !h.IsClosed && !h.Card.IsClosing && h.Key == options.Key) is { } existing)
        {
            existing.ApplyOptions(options);
            return existing;
        }

        var position = options.Position ?? DefaultPosition;
        var card = new GrowlCard
        {
            Title = options.Title,
            SubTitle = options.SubTitle,
            Severity = options.Severity,
            AutoClose = options.AutoClose,
            AutoCloseDuration = options.AutoCloseDuration,
            PauseAutoCloseOnPointerOver = options.PauseAutoCloseOnPointerOver,
            ShowCloseButton = options.ShowCloseButton,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var handle = new GrowlHandle(this, card, position)
        {
            Key = options.Key ?? string.Empty,
            ShowAnimation = options.ShowAnimation ?? DefaultShowAnimation,
            CloseAnimation = options.CloseAnimation ?? DefaultCloseAnimation
        };

        card.CloseAnimator = done => GrowlAnimator.Close(card, handle.CloseAnimation, AnimationDuration, done);
        card.Closed += (_, _) => OnCardClosed(handle);

        _handles.Add(handle);
        Pump();
        return handle;
    }

    public void ClearAll()
    {
        foreach (var handle in _handles.OrderBy(h => h.IsShown).ToList())
            handle.Close();
    }

    internal void Dismiss(GrowlHandle handle)
    {
        if (handle.IsClosed) return;
        if (!handle.IsShown) handle.Card.CloseAnimator = null;
        handle.Card.Close();
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();

        foreach (var handle in _handles.Where(h => h.IsShown))
        {
            if (handle.Card.Parent is Panel oldPanel)
                oldPanel.Children.Remove(handle.Card);
            handle.IsShown = false;
        }

        _topRightPanel = GetTemplateChild("PART_TopRight") as Panel;
        Pump();
    }

    private void Pump()
    {
        if (_topRightPanel is null) return;

        foreach (var handle in _handles.Where(h => !h.IsShown && !h.IsClosed).ToList())
        {
            if (MaxVisiblePerPosition > 0 && _topRightPanel.Children.Count >= MaxVisiblePerPosition)
                break;

            _topRightPanel.Children.Add(handle.Card);
            handle.IsShown = true;
            PlayShow(handle);
        }

        RefreshWidthLimits();
    }

    private void PlayShow(GrowlHandle handle)
    {
        var card = handle.Card;
        void OnLoaded(object sender, RoutedEventArgs e)
        {
            card.Loaded -= OnLoaded;
            GrowlAnimator.Show(card, handle.ShowAnimation, AnimationDuration);
        }
        card.Loaded += OnLoaded;
    }

    private void OnCardClosed(GrowlHandle handle)
    {
        if (handle.IsClosed) return;

        if (handle.IsShown && _topRightPanel is not null)
            RemoveWithShift(_topRightPanel, handle.Card);

        _handles.Remove(handle);
        handle.MarkClosed();
        Pump();
    }

    private void RefreshWidthLimits()
    {
        if (_topRightPanel is null) return;
        double available = ActualWidth - Padding.Left - Padding.Right;
        double max = available > 0 ? available : double.PositiveInfinity;

        foreach (var child in _topRightPanel.Children)
        {
            if (child is GrowlCard card && card.MaxWidth != max)
                card.MaxWidth = max;
        }
    }

    private void RemoveWithShift(Panel panel, GrowlCard card)
    {
        var before = panel.Children
            .OfType<GrowlCard>()
            .Where(c => c != card)
            .ToDictionary(c => c, c => OffsetIn(this, c));

        panel.Children.Remove(card);
        UpdateLayout();

        foreach (var (other, old) in before)
        {
            var delta = old - OffsetIn(this, other);
            if (delta.LengthSquared() > 0.25f)
                GrowlAnimator.Shift(other, delta, AnimationDuration);
        }
    }

    private static Vector2 OffsetIn(UIElement root, UIElement element)
    {
        var point = element.TransformToVisual(root).TransformPoint(new Point(0, 0));
        return new Vector2((float)point.X, (float)point.Y);
    }

    private static void OnHostKeyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        => Growl.UpdateKey((GrowlHost)d, e.NewValue as string ?? string.Empty);
}
