using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Data;

namespace ctripHotelMonitor.Controls;

public partial class SelectorBarSegmented : SelectorBar
{
    private bool _syncingIndex;

    public int SelectedIndex
    {
        get => (int)GetValue(SelectedIndexProperty);
        set => SetValue(SelectedIndexProperty, value);
    }

    public static readonly DependencyProperty SelectedIndexProperty =
        DependencyProperty.Register(nameof(SelectedIndex), typeof(int), typeof(SelectorBarSegmented), new PropertyMetadata(-1, OnSelectedIndexChanged));

    public SelectorBarSegmented()
    {
        DefaultStyleKey = typeof(SelectorBarSegmented);

        if (Application.Current.Resources.TryGetValue("SelectorBarItemHorizontalStyle", out var styleObj) && styleObj is Style style)
        {
            Resources.Remove(typeof(SelectorBarItem));
            Resources.Add(typeof(SelectorBarItem), style);
        }

        IsEnabledChanged += (_, _) => SyncItemsState();
        Loaded += (_, _) => SyncItemsState();
        SelectionChanged += OnSelectionChanged;
    }

    protected override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        UpdateSelectedIndex(SelectedIndex);
    }

    public void SyncItemsState()
    {
        var items = Items;
        if (items == null) return;
        bool enabled = IsEnabled;
        int selectedIdx = SelectedIndex;
        if (selectedIdx < 0 && SelectedItem != null)
            selectedIdx = items.IndexOf(SelectedItem);

        var i = 0;
        foreach (var item in items)
        {
            item.IsSelected = i == selectedIdx;
            item.IsEnabled = enabled;
            VisualStateManager.GoToState(item, enabled ? "Enabled" : "Disabled", false);
            i++;
        }
    }

    private static void OnSelectedIndexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var ctl = (SelectorBarSegmented)d;
        if (!ctl._syncingIndex)
            ctl.UpdateSelectedIndex((int)e.NewValue);
    }

    private void UpdateSelectedIndex(int value)
    {
        var items = Items;
        if (items == null) return;

        SelectorBarItem? target = null;
        var i = 0;
        foreach (var item in items)
        {
            if (value < 0 ? item.IsSelected : i == value)
            {
                target = item;
                break;
            }
            i++;
        }

        if (target == null || ReferenceEquals(target, SelectedItem))
            return;

        SelectedItem = target;
        SyncItemsState();
    }

    private void OnSelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        if (SelectedItem == null)
        {
            SetIndexFromSelection(-1);
            return;
        }

        var index = Items.IndexOf(SelectedItem);
        if (index >= 0)
            SetIndexFromSelection(index);
    }

    private void SetIndexFromSelection(int index)
    {
        if (index == SelectedIndex) return;
        _syncingIndex = true;
        try { SelectedIndex = index; }
        finally { _syncingIndex = false; }
    }
}

public partial class SelectorBarSegmentedMarginConverter : DependencyObject, IValueConverter
{
    public static readonly DependencyProperty LeftItemMarginProperty =
        DependencyProperty.Register(nameof(LeftItemMargin), typeof(Thickness), typeof(SelectorBarSegmentedMarginConverter), new PropertyMetadata(default(Thickness)));

    public Thickness LeftItemMargin
    {
        get => (Thickness)GetValue(LeftItemMarginProperty);
        set => SetValue(LeftItemMarginProperty, value);
    }

    public static readonly DependencyProperty MiddleItemMarginProperty =
        DependencyProperty.Register(nameof(MiddleItemMargin), typeof(Thickness), typeof(SelectorBarSegmentedMarginConverter), new PropertyMetadata(default(Thickness)));

    public Thickness MiddleItemMargin
    {
        get => (Thickness)GetValue(MiddleItemMarginProperty);
        set => SetValue(MiddleItemMarginProperty, value);
    }

    public static readonly DependencyProperty RightItemMarginProperty =
        DependencyProperty.Register(nameof(RightItemMargin), typeof(Thickness), typeof(SelectorBarSegmentedMarginConverter), new PropertyMetadata(default(Thickness)));

    public Thickness RightItemMargin
    {
        get => (Thickness)GetValue(RightItemMarginProperty);
        set => SetValue(RightItemMarginProperty, value);
    }

    public object Convert(object value, Type targetType, object parameter, string language)
    {
        if (value is SelectorBarItem segmentedItem && segmentedItem.Parent is ItemsRepeater parent && parent.ItemsSource is IEnumerable<object> itemsSource)
        {
            var index = parent.GetElementIndex(segmentedItem);
            if (index == 0) return LeftItemMargin;
            if (index == itemsSource.Count() - 1) return RightItemMargin;
            return MiddleItemMargin;
        }
        return new Thickness(3);
    }

    public object ConvertBack(object value, Type targetType, object parameter, string language) => value;
}
