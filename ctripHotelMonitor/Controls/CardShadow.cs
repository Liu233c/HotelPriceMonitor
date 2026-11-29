using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System.Numerics;

namespace ctripHotelMonitor.Controls;

/// <summary>
/// 为卡片统一附加 WinUI 原生 <see cref="ThemeShadow"/> 阴影与 Z 轴高度，
/// 在当前页面根布局底层挂载全局非命中接收层，避免浅色模式下卡片边界过淡。
/// </summary>
public static partial class CardShadow
{
    public const float DefaultElevation = 12f;

    public static bool GetIsEnabled(DependencyObject obj) => (bool)obj.GetValue(IsEnabledProperty);

    public static void SetIsEnabled(DependencyObject obj, bool value) => obj.SetValue(IsEnabledProperty, value);

    public static readonly DependencyProperty IsEnabledProperty =
        DependencyProperty.RegisterAttached(
            "IsEnabled",
            typeof(bool),
            typeof(CardShadow),
            new PropertyMetadata(false, OnIsEnabledChanged));

    public static float GetElevation(DependencyObject obj) => (float)(double)obj.GetValue(ElevationProperty);

    public static void SetElevation(DependencyObject obj, double value) => obj.SetValue(ElevationProperty, value);

    public static readonly DependencyProperty ElevationProperty =
        DependencyProperty.RegisterAttached(
            "Elevation",
            typeof(double),
            typeof(CardShadow),
            new PropertyMetadata((double)DefaultElevation, OnIsEnabledChanged));

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;

        element.Loaded -= OnElementLoaded;
        if (GetIsEnabled(element))
        {
            element.Loaded += OnElementLoaded;
            if (element.IsLoaded)
                Apply(element);
        }
        else
        {
            element.Shadow = null;
            element.Translation = new Vector3(element.Translation.X, element.Translation.Y, 0f);
        }
    }

    private static void OnElementLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element && GetIsEnabled(element))
            Apply(element);
    }

    private static void Apply(FrameworkElement element)
    {
        UIElement? receiver = GetOrCreatePageReceiver(element);
        if (receiver is null) return;

        if (element.Shadow is not ThemeShadow shadow)
        {
            shadow = new ThemeShadow();
            element.Shadow = shadow;
        }

        if (!shadow.Receivers.Contains(receiver))
        {
            shadow.Receivers.Clear();
            shadow.Receivers.Add(receiver);
        }

        float z = (float)GetElevation(element);
        if (z <= 0f) z = DefaultElevation;
        element.Translation = new Vector3(element.Translation.X, element.Translation.Y, z);
    }

    private static UIElement? GetOrCreatePageReceiver(DependencyObject element)
    {
        Page? page = null;
        DependencyObject? current = element;
        while (current is not null)
        {
            if (current is Page foundPage)
            {
                page = foundPage;
                break;
            }
            current = VisualTreeHelper.GetParent(current);
        }

        if (page?.Content is not Panel rootPanel)
            return null;

        const string ReceiverName = "__CardShadowReceiver";
        for (int i = 0; i < rootPanel.Children.Count; i++)
        {
            if (rootPanel.Children[i] is FrameworkElement existing && existing.Name == ReceiverName)
                return existing;
        }

        var receiver = new Border
        {
            Name = ReceiverName,
            Background = new SolidColorBrush(Colors.Transparent),
            IsHitTestVisible = false,
            Margin = new Thickness(-36)
        };
        if (rootPanel is Grid)
        {
            Grid.SetRowSpan(receiver, 99);
            Grid.SetColumnSpan(receiver, 99);
        }
        Canvas.SetZIndex(receiver, -1);
        rootPanel.Children.Insert(0, receiver);
        return receiver;
    }
}
