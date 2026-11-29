using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace HotelPriceMonitor.Controls;

public partial class ElementGroup : ItemsControl
{
    private const double ElementCornerRadius = 4;
    private readonly Dictionary<Control, long> _visibilityCallbacks = new();

    [DynamicDependency(DynamicallyAccessedMemberTypes.All, typeof(ItemsPanelTemplate))]
    public ElementGroup()
    {
        DefaultStyleKey = typeof(ElementGroup);

        Loaded += (_, _) =>
        {
            UpdateVisibilityEventHandlers();
            UpdateElements();
        };
        Unloaded += (_, _) => ClearVisibilityEventHandlers();

        if (Application.Current.Resources.TryGetValue("ElementGroupHorizontalItemsPanel", out var panelObj) && panelObj is ItemsPanelTemplate template)
            ItemsPanel = template;
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        UpdateElements();
    }

    protected override void OnItemsChanged(object e)
    {
        base.OnItemsChanged(e);
        UpdateVisibilityEventHandlers();
        UpdateElements();
    }

    private void ClearVisibilityEventHandlers()
    {
        foreach (var entry in _visibilityCallbacks)
            entry.Key.UnregisterPropertyChangedCallback(VisibilityProperty, entry.Value);
        _visibilityCallbacks.Clear();
    }

    private void UpdateVisibilityEventHandlers()
    {
        if (ItemsPanelRoot is not Panel panel) return;
        ClearVisibilityEventHandlers();
        foreach (var child in panel.Children)
        {
            if (child is Control element)
                _visibilityCallbacks[element] = element.RegisterPropertyChangedCallback(VisibilityProperty, (_, _) => UpdateElements());
        }
    }

    private void UpdateElements()
    {
        if (ItemsPanelRoot is not Panel panel) return;

        int totalItems = 0;
        foreach (var child in panel.Children)
        {
            if (child is Control { Visibility: Visibility.Visible })
                totalItems++;
        }

        int index = 0;
        foreach (var child in panel.Children)
        {
            if (child is Control { Visibility: Visibility.Visible } element)
                ApplyElementShape(element, index++, totalItems);
        }
    }

    private static void ApplyElementShape(Control element, int index, int totalItems)
    {
        if (totalItems == 1)
        {
            element.CornerRadius = new CornerRadius(ElementCornerRadius);
            element.BorderThickness = new Thickness(1);
            return;
        }

        double first = index == 0 ? ElementCornerRadius : 0;
        double last = index == totalItems - 1 ? ElementCornerRadius : 0;
        element.CornerRadius = new CornerRadius(first, last, last, first);
        element.BorderThickness = new Thickness(1, 1, last > 0 ? 1 : 0, 1);
    }
}
