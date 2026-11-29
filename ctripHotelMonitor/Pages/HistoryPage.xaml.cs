using ctripHotelMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace ctripHotelMonitor.Pages;

/// <summary>
/// 降价历史：只要相对上一次记录的价格下降就记录，不要求低于预期价。
/// “状态”表示这一次降价是否实际触发了推送。
/// </summary>
public sealed partial class HistoryPage : Page, ILocalizedPage
{
    public ObservableCollection<HistoryRecord> Records { get; } = new();

    private static HistoryPage? _current;
    private bool _clearDialogOpen;
    private bool _initialized;
    private bool _animateInitialRows = true;

    public HistoryPage()
    {
        InitializeComponent();
        ApplyLanguage();

        _current = this;
        _initialized = true;
        LoadRecords();
        ActualThemeChanged += (_, _) => LoadRecords();
    }

    private void LoadRecords()
    {
        Records.Clear();

        foreach (PriceDropRecord drop in PriceDropStore.Drops
                     .OrderByDescending(item => item.Timestamp)
                     .Take(500))
        {
            double dropAmount = Math.Max(0, drop.OldPrice - drop.NewPrice);
            double dropPercent = drop.OldPrice > 0 ? dropAmount / drop.OldPrice * 100 : 0;
            string hotel = drop.HotelName.Length > 0 ? drop.HotelName : drop.HotelId;
            string recordedAt = drop.Timestamp.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
            string stay = FormatStay(drop.CheckIn, drop.CheckOut);

            Records.Add(new HistoryRecord
            {
                HotelName = hotel,
                Subtitle = stay.Length > 0
                    ? $"{drop.RoomName} · {stay} · {recordedAt}"
                    : $"{drop.RoomName} · {recordedAt}",
                OldPrice = $"¥{drop.OldPrice:0.##}",
                NewPrice = $"¥{drop.NewPrice:0.##}",
                Drop = $"-¥{dropAmount:0.##}",
                DropPercent = $"{dropPercent:0.#}%",
                Status = AppLanguage.Get(drop.Pushed ? "History.StatusPushed" : "History.StatusNotPushed"),
                StatusBackground = ThemeBrush(drop.Pushed ? "AccentFillColorSecondaryBrush" : "ControlFillColorDefaultBrush"),
                StatusForeground = ThemeBrush(drop.Pushed ? "TextOnAccentFillColorPrimaryBrush" : "TextFillColorPrimaryBrush")
            });
        }

        bool hasRecords = Records.Count > 0;
        ClearButton.IsEnabled = hasRecords;
        TableHeader.Visibility = hasRecords ? Visibility.Visible : Visibility.Collapsed;
        EmptyStatePanel.Visibility = hasRecords ? Visibility.Collapsed : Visibility.Visible;
        HistoryList.Visibility = hasRecords ? Visibility.Visible : Visibility.Collapsed;
        if (!hasRecords && IsLoaded)
            UiHelpers.PlaySubtleFadeUp(EmptyStatePanel, 12f, 240);
    }

    private void HistoryRootGrid_Loaded(object sender, RoutedEventArgs e)
    {
        // 与设置页/推送页/账号管理页一致：跳过顶部标题栏，让内容卡片纯纵向延迟上浮入场。
        UiHelpers.PlayStaggeredVerticalEntrance(HistoryRootGrid, skipCount: 1);

        // 首屏可见行错峰动画触发完毕后关闭标志，避免后续上下滚动复用行时重播入场动画。
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => _animateInitialRows = false);
    }

    private void HistoryList_ContainerContentChanging(ListViewBase sender, ContainerContentChangingEventArgs args)
    {
        if (!_animateInitialRows || args.InRecycleQueue || args.Phase != 0) return;
        if (args.ItemIndex < 0 || args.ItemIndex >= 12) return;

        UiHelpers.PlayStaggeredItemEntrance(args.ItemContainer, args.ItemIndex);
    }

    /// <summary>把降价的入住/退房日期格式化成副标题里的文本。</summary>
    private static string FormatStay(string checkIn, string checkOut)
    {
        if (checkIn.Length == 0 || checkOut.Length == 0) return "";

        return AppLanguage.Format("Price.StayRange", ShortDate(checkIn), ShortDate(checkOut));
    }

    private static string ShortDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
            ? date.ToString("MM-dd", CultureInfo.CurrentCulture)
            : value;

    private Brush ThemeBrush(string key) =>
        UiHelpers.GetThemeBrush(this, key) ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);

    /// <summary>清空历史后刷新列表（由设置页调用）。</summary>
    public static void RefreshFromStore() => _current?.LoadRecords();

    public void ApplyLanguage()
    {
        PageTitle.Text = AppLanguage.Get("HistoryTitle.Text");
        ClearButton.Content = AppLanguage.Get("History.ClearButton");
        ItemHeader.Text = AppLanguage.Get("HistoryItem.Header");
        OldPriceHeader.Text = AppLanguage.Get("HistoryOldPrice.Header");
        NewPriceHeader.Text = AppLanguage.Get("HistoryNewPrice.Header");
        DropHeader.Text = AppLanguage.Get("HistoryDrop.Header");
        StatusHeader.Text = AppLanguage.Get("HistoryStatus.Header");
        EmptyText.Text = AppLanguage.Get("History.EmptyDrops");

        if (_initialized)
            LoadRecords();
    }

    private async void ClearButton_Click(object sender, RoutedEventArgs e)
    {
        if (_clearDialogOpen || Records.Count == 0) return;

        _clearDialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                Title = AppLanguage.Get("History.ClearTitle"),
                Content = AppLanguage.Get("History.ClearConfirm"),
                PrimaryButtonText = AppLanguage.Get("History.ClearButton"),
                CloseButtonText = AppLanguage.Get("Common.Cancel"),
                DefaultButton = ContentDialogButton.Close
            };

            if (await UiHelpers.ShowAnimatedDialogAsync(dialog) == ContentDialogResult.Primary)
            {
                PriceDropStore.Clear();
                LoadRecords();
            }
        }
        catch (Exception)
        {
            // 对话框被重复打开等异常时忽略。
        }
        finally
        {
            _clearDialogOpen = false;
        }
    }
}

[Microsoft.UI.Xaml.Data.Bindable]
public sealed partial class HistoryRecord
{
    public string HotelName { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    public string OldPrice { get; set; } = string.Empty;
    public string NewPrice { get; set; } = string.Empty;
    public string Drop { get; set; } = string.Empty;
    public string DropPercent { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public Brush StatusBackground { get; set; } = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    public Brush StatusForeground { get; set; } = new SolidColorBrush(Microsoft.UI.Colors.White);
}
