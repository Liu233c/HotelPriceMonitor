using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace HotelPriceMonitor.Controls;

[TemplatePart(Name = ActionIconPresenterHolder, Type = typeof(Viewbox))]
[TemplatePart(Name = HeaderPresenter, Type = typeof(ContentPresenter))]
[TemplatePart(Name = DescriptionPresenter, Type = typeof(ContentPresenter))]
[TemplatePart(Name = HeaderIconPresenterHolder, Type = typeof(Viewbox))]

[TemplateVisualState(Name = NormalState, GroupName = CommonStates)]
[TemplateVisualState(Name = PointerOverState, GroupName = CommonStates)]
[TemplateVisualState(Name = PressedState, GroupName = CommonStates)]
[TemplateVisualState(Name = DisabledState, GroupName = CommonStates)]

[TemplateVisualState(Name = RightState, GroupName = ContentAlignmentStates)]
[TemplateVisualState(Name = RightWrappedState, GroupName = ContentAlignmentStates)]
[TemplateVisualState(Name = RightWrappedNoIconState, GroupName = ContentAlignmentStates)]

[TemplateVisualState(Name = NoContentSpacingState, GroupName = ContentSpacingStates)]
[TemplateVisualState(Name = ContentSpacingState, GroupName = ContentSpacingStates)]
public partial class SettingsCard : ButtonBase
{
    internal const string CommonStates = "CommonStates";
    internal const string NormalState = "Normal";
    internal const string PointerOverState = "PointerOver";
    internal const string PressedState = "Pressed";
    internal const string DisabledState = "Disabled";

    internal const string ContentAlignmentStates = "ContentAlignmentStates";
    internal const string RightState = "Right";
    internal const string RightWrappedState = "RightWrapped";
    internal const string RightWrappedNoIconState = "RightWrappedNoIcon";

    internal const string ContentSpacingStates = "ContentSpacingStates";
    internal const string NoContentSpacingState = "NoContentSpacing";
    internal const string ContentSpacingState = "ContentSpacing";

    internal const string ActionIconPresenterHolder = "PART_ActionIconPresenterHolder";
    internal const string HeaderPresenter = "PART_HeaderPresenter";
    internal const string DescriptionPresenter = "PART_DescriptionPresenter";
    internal const string HeaderIconPresenterHolder = "PART_HeaderIconPresenterHolder";
    internal const string RootGridName = "PART_RootGrid";

    public SettingsCard()
    {
        DefaultStyleKey = typeof(SettingsCard);
        ActionIcon = new FontIcon { Glyph = "\ue974", MirroredWhenRightToLeft = true };
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        IsEnabledChanged -= OnIsEnabledChanged;
        OnActionIconChanged();
        OnHeaderChanged();
        OnHeaderIconChanged();
        OnDescriptionChanged();
        OnIsClickEnabledChanged();
        OnIsShadowEnabledChanged();
        CheckInitialVisualState();
        SetAccessibleContentName();
        RegisterPropertyChangedCallback(ContentProperty, OnContentChanged);
        IsEnabledChanged += OnIsEnabledChanged;
    }

    private void CheckInitialVisualState()
    {
        VisualStateManager.GoToState(this, IsEnabled ? NormalState : DisabledState, true);

        if (GetTemplateChild(ContentAlignmentStates) is VisualStateGroup contentAlignmentStatesGroup)
        {
            contentAlignmentStatesGroup.CurrentStateChanged -= ContentAlignmentStates_Changed;
            CheckVerticalSpacingState(contentAlignmentStatesGroup.CurrentState);
            contentAlignmentStatesGroup.CurrentStateChanged += ContentAlignmentStates_Changed;
        }
    }

    private void SetAccessibleContentName()
    {
        if (Header is string headerString && headerString != string.Empty)
        {
            if (Content is UIElement element &&
                string.IsNullOrEmpty(AutomationProperties.GetName(element)) &&
                element.GetType().BaseType != typeof(ButtonBase) &&
                element.GetType() != typeof(TextBlock))
            {
                AutomationProperties.SetName(element, headerString);
            }
        }
    }

    private void EnableButtonInteraction()
    {
        DisableButtonInteraction();

        IsTabStop = true;
        PointerEntered += Control_PointerEntered;
        PointerExited += Control_PointerExited;
        PointerCaptureLost += Control_PointerCaptureLost;
        PointerCanceled += Control_PointerCanceled;
        PreviewKeyDown += Control_PreviewKeyDown;
        PreviewKeyUp += Control_PreviewKeyUp;
    }

    private void DisableButtonInteraction()
    {
        IsTabStop = false;
        PointerEntered -= Control_PointerEntered;
        PointerExited -= Control_PointerExited;
        PointerCaptureLost -= Control_PointerCaptureLost;
        PointerCanceled -= Control_PointerCanceled;
        PreviewKeyDown -= Control_PreviewKeyDown;
        PreviewKeyUp -= Control_PreviewKeyUp;
    }

    private void Control_PreviewKeyUp(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter or VirtualKey.Space or VirtualKey.GamepadA)
            VisualStateManager.GoToState(this, NormalState, true);
    }

    private void Control_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key is VirtualKey.Enter or VirtualKey.Space or VirtualKey.GamepadA)
        {
            if (XamlRoot != null && FocusManager.GetFocusedElement(XamlRoot) is SettingsCard)
                VisualStateManager.GoToState(this, PressedState, true);
        }
    }

    private void Control_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        base.OnPointerEntered(e);
        VisualStateManager.GoToState(this, PointerOverState, true);
    }

    private void Control_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        base.OnPointerExited(e);
        VisualStateManager.GoToState(this, NormalState, true);
    }

    private void Control_PointerCaptureLost(object sender, PointerRoutedEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        VisualStateManager.GoToState(this, NormalState, true);
    }

    private void Control_PointerCanceled(object sender, PointerRoutedEventArgs e)
    {
        base.OnPointerCanceled(e);
        VisualStateManager.GoToState(this, NormalState, true);
    }

    protected override void OnPointerPressed(PointerRoutedEventArgs e)
    {
        if (IsClickEnabled)
        {
            base.OnPointerPressed(e);
            VisualStateManager.GoToState(this, PressedState, true);
        }
    }

    protected override void OnPointerReleased(PointerRoutedEventArgs e)
    {
        if (IsClickEnabled)
        {
            base.OnPointerReleased(e);
            VisualStateManager.GoToState(this, NormalState, true);
        }
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new SettingsCardAutomationPeer(this);

    private void OnIsClickEnabledChanged()
    {
        OnActionIconChanged();
        if (IsClickEnabled)
            EnableButtonInteraction();
        else
            DisableButtonInteraction();
    }

    private void OnIsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
        => VisualStateManager.GoToState(this, IsEnabled ? NormalState : DisabledState, true);

    private void OnIsShadowEnabledChanged()
    {
        if (GetTemplateChild(RootGridName) is FrameworkElement rootGrid)
            CardShadow.SetIsEnabled(rootGrid, IsShadowEnabled);
    }

    private void OnActionIconChanged()
    {
        if (GetTemplateChild(ActionIconPresenterHolder) is FrameworkElement actionIconPresenter)
            actionIconPresenter.Visibility = IsClickEnabled && IsActionIconVisible ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnHeaderIconChanged()
    {
        if (GetTemplateChild(HeaderIconPresenterHolder) is FrameworkElement headerIconPresenter)
            headerIconPresenter.Visibility = HeaderIcon != null ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnDescriptionChanged()
    {
        if (GetTemplateChild(DescriptionPresenter) is FrameworkElement descriptionPresenter)
            descriptionPresenter.Visibility = IsNullOrEmptyString(Description) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnHeaderChanged()
    {
        if (GetTemplateChild(HeaderPresenter) is FrameworkElement headerPresenter)
            headerPresenter.Visibility = IsNullOrEmptyString(Header) ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ContentAlignmentStates_Changed(object sender, VisualStateChangedEventArgs e)
        => CheckVerticalSpacingState(e.NewState);

    private void CheckVerticalSpacingState(VisualState? s)
    {
        if (s != null &&
            (s.Name == RightWrappedState || s.Name == RightWrappedNoIconState) &&
            Content != null &&
            (!IsNullOrEmptyString(Header) || !IsNullOrEmptyString(Description)))
        {
            VisualStateManager.GoToState(this, ContentSpacingState, true);
        }
        else
        {
            VisualStateManager.GoToState(this, NoContentSpacingState, true);
        }
    }

    private void OnContentChanged(DependencyObject sender, DependencyProperty dp)
    {
        SetAccessibleContentName();
        if (GetTemplateChild(ContentAlignmentStates) is VisualStateGroup group)
            CheckVerticalSpacingState(group.CurrentState);
    }

    private static bool IsNullOrEmptyString(object? obj)
        => obj == null || (obj is string objString && objString.Length == 0);
}
