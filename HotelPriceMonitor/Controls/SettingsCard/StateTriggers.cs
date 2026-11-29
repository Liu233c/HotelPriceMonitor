using Microsoft.UI.Xaml;

namespace HotelPriceMonitor.Controls;

public partial class ControlSizeTrigger : StateTriggerBase
{
    public double MaxWidth
    {
        get => (double)GetValue(MaxWidthProperty);
        set => SetValue(MaxWidthProperty, value);
    }

    public static readonly DependencyProperty MaxWidthProperty = DependencyProperty.Register(
        nameof(MaxWidth), typeof(double), typeof(ControlSizeTrigger),
        new PropertyMetadata(double.PositiveInfinity, (d, _) => ((ControlSizeTrigger)d).UpdateTrigger()));

    public double MinWidth
    {
        get => (double)GetValue(MinWidthProperty);
        set => SetValue(MinWidthProperty, value);
    }

    public static readonly DependencyProperty MinWidthProperty = DependencyProperty.Register(
        nameof(MinWidth), typeof(double), typeof(ControlSizeTrigger),
        new PropertyMetadata(0.0, (d, _) => ((ControlSizeTrigger)d).UpdateTrigger()));

    public FrameworkElement? TargetElement
    {
        get => (FrameworkElement?)GetValue(TargetElementProperty);
        set => SetValue(TargetElementProperty, value);
    }

    public static readonly DependencyProperty TargetElementProperty = DependencyProperty.Register(
        nameof(TargetElement), typeof(FrameworkElement), typeof(ControlSizeTrigger),
        new PropertyMetadata(null, OnTargetElementPropertyChanged));

    private static void OnTargetElementPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var trigger = (ControlSizeTrigger)d;
        if (e.OldValue is FrameworkElement oldElement)
            oldElement.SizeChanged -= trigger.OnTargetElementSizeChanged;
        if (e.NewValue is FrameworkElement newElement)
            newElement.SizeChanged += trigger.OnTargetElementSizeChanged;
        trigger.UpdateTrigger();
    }

    private void OnTargetElementSizeChanged(object sender, SizeChangedEventArgs e) => UpdateTrigger();

    private void UpdateTrigger()
    {
        if (TargetElement == null)
        {
            SetActive(false);
            return;
        }

        SetActive(MinWidth <= TargetElement.ActualWidth && TargetElement.ActualWidth < MaxWidth);
    }
}

public partial class IsNullOrEmptyStateTrigger : StateTriggerBase
{
    public object? Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public static readonly DependencyProperty ValueProperty =
        DependencyProperty.Register(nameof(Value), typeof(object), typeof(IsNullOrEmptyStateTrigger),
            new PropertyMetadata(null, (d, _) => ((IsNullOrEmptyStateTrigger)d).UpdateTrigger()));

    public IsNullOrEmptyStateTrigger() => UpdateTrigger();

    private void UpdateTrigger()
        => SetActive(Value == null || (Value is string s && s.Length == 0));
}
