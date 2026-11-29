using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;

namespace HotelPriceMonitor.Controls;

public partial class SettingsCard : ButtonBase
{
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header), typeof(object), typeof(SettingsCard),
        new PropertyMetadata(null, (d, _) => ((SettingsCard)d).OnHeaderChanged()));

    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(object), typeof(SettingsCard),
        new PropertyMetadata(null, (d, _) => ((SettingsCard)d).OnDescriptionChanged()));

    public static readonly DependencyProperty HeaderIconProperty = DependencyProperty.Register(
        nameof(HeaderIcon), typeof(IconElement), typeof(SettingsCard),
        new PropertyMetadata(null, (d, _) => ((SettingsCard)d).OnHeaderIconChanged()));

    public static readonly DependencyProperty ActionIconProperty = DependencyProperty.Register(
        nameof(ActionIcon), typeof(IconElement), typeof(SettingsCard),
        new PropertyMetadata(null));

    public static readonly DependencyProperty IsClickEnabledProperty = DependencyProperty.Register(
        nameof(IsClickEnabled), typeof(bool), typeof(SettingsCard),
        new PropertyMetadata(false, (d, _) => ((SettingsCard)d).OnIsClickEnabledChanged()));

    public static readonly DependencyProperty IsActionIconVisibleProperty = DependencyProperty.Register(
        nameof(IsActionIconVisible), typeof(bool), typeof(SettingsCard),
        new PropertyMetadata(true, (d, _) => ((SettingsCard)d).OnActionIconChanged()));

    public static readonly DependencyProperty IsShadowEnabledProperty = DependencyProperty.Register(
        nameof(IsShadowEnabled), typeof(bool), typeof(SettingsCard),
        new PropertyMetadata(true, (d, _) => ((SettingsCard)d).OnIsShadowEnabledChanged()));

    public object? Header
    {
        get => GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

#pragma warning disable CS0109
    public new object? Description
#pragma warning restore CS0109
    {
        get => GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public IconElement? HeaderIcon
    {
        get => (IconElement?)GetValue(HeaderIconProperty);
        set => SetValue(HeaderIconProperty, value);
    }

    public IconElement? ActionIcon
    {
        get => (IconElement?)GetValue(ActionIconProperty);
        set => SetValue(ActionIconProperty, value);
    }

    public bool IsClickEnabled
    {
        get => (bool)GetValue(IsClickEnabledProperty);
        set => SetValue(IsClickEnabledProperty, value);
    }

    public bool IsActionIconVisible
    {
        get => (bool)GetValue(IsActionIconVisibleProperty);
        set => SetValue(IsActionIconVisibleProperty, value);
    }

    public bool IsShadowEnabled
    {
        get => (bool)GetValue(IsShadowEnabledProperty);
        set => SetValue(IsShadowEnabledProperty, value);
    }
}
