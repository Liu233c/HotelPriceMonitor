using ctripHotelMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;

namespace ctripHotelMonitor.Pages;

/// <summary>
/// 降价历史：只展示价格相对上一条采样下降的记录，和完整的历史记录区分开。
/// 记录独立保存在 price-drops.json，清空价格采样不会影响这里。
/// </summary>
public sealed partial class HistoryPage : Page, ILocalizedPage
{
    public ObservableCollection<HistoryRecord> Records { get; } = new();

    private static HistoryPage? _current;
    private bool _clearDialogOpen;

    public HistoryPage()
    {
        InitializeComponent();
        ApplyLanguage();

        _current = this;
        LoadRecords();
    }

    private void LoadRecords()
    {
        Records.Clear();

        foreach (PriceDropRecord drop in PriceDropStore.Drops
                     .OrderByDescending(item => item.Timestamp)
                     .Take(500))
        {
            Records.Add(new HistoryRecord
            {
                HotelName = drop.HotelName.Length > 0 ? drop.HotelName : drop.HotelId,
                RoomType = drop.RoomName,
                OldPrice = $"¥{drop.OldPrice:0.##}",
                NewPrice = $"¥{drop.NewPrice:0.##}",
                Drop = $"-¥{drop.OldPrice - drop.NewPrice:0.##}",
                RecordedAt = drop.Timestamp.ToLocalTime().ToString("MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            });
        }

        EmptyText.Visibility = Records.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.IsEnabled = Records.Count > 0;
    }

    /// <summary>清空历史后刷新列表（由设置页调用）。</summary>
    public static void RefreshFromStore() => _current?.LoadRecords();

    public void ApplyLanguage()
    {
        PageTitle.Text = AppLanguage.Get("HistoryTitle.Text");
        ClearButton.Content = AppLanguage.Get("History.ClearButton");
        HotelHeader.Text = AppLanguage.Get("HistoryHotel.Header");
        RoomHeader.Text = AppLanguage.Get("HistoryRoom.Header");
        OldPriceHeader.Text = AppLanguage.Get("HistoryOldPrice.Header");
        NewPriceHeader.Text = AppLanguage.Get("HistoryNewPrice.Header");
        DropHeader.Text = AppLanguage.Get("HistoryDrop.Header");
        RecordedAtHeader.Text = AppLanguage.Get("HistoryRecordedAt.Header");
        EmptyText.Text = AppLanguage.Get("History.EmptyDrops");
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

            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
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
    public string RoomType { get; set; } = string.Empty;
    public string OldPrice { get; set; } = string.Empty;
    public string NewPrice { get; set; } = string.Empty;
    public string Drop { get; set; } = string.Empty;
    public string RecordedAt { get; set; } = string.Empty;
}
