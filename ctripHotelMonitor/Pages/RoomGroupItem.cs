using ctripHotelMonitor.Core;
using ctripHotelMonitor.Ctrip;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Linq;

namespace ctripHotelMonitor.Pages;

/// <summary>房型卡片的数据源：一个房型名 + 若干价格方案，供 ItemsRepeater 的 DataTemplate 绑定。</summary>
public sealed class RoomGroupItem
{
    public RoomGroupItem(string name, IReadOnlyList<RoomOfferItem> offers)
    {
        Name = name;
        Offers = offers;
        OfferHeader = AppLanguage.Format("Price.OfferOptions", offers.Count);
        Summary = FirstNonEmpty(offers, offer => offer.Details);
        Price = FirstNonEmpty(offers, offer => offer.Price);
        Image = CreateImage(FirstNonEmpty(offers, offer => offer.Room.ImageUrl));
    }

    public string Name { get; }

    public string Summary { get; }

    public string Price { get; }

    public string OfferHeader { get; }

    public ImageSource? Image { get; }

    public IReadOnlyList<RoomOfferItem> Offers { get; }

    private static string FirstNonEmpty(IReadOnlyList<RoomOfferItem> offers, Func<RoomOfferItem, string> selector) =>
        offers.Select(selector).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

    /// <summary>按 URL 缓存解码后的图片，重建列表或来回滚动时不再重复解码。</summary>
    private static readonly Dictionary<string, ImageSource> ImageCache = new(StringComparer.Ordinal);

    private static ImageSource? CreateImage(string url)
    {
        if (!UiHelpers.IsHttpUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            return null;

        lock (ImageCache)
        {
            if (ImageCache.TryGetValue(url, out ImageSource? cached))
                return cached;

            var image = new BitmapImage(uri) { DecodePixelWidth = 640 };
            ImageCache[url] = image;
            return image;
        }
    }
}

/// <summary>单个价格方案：展示信息 + “添加”按钮状态（添加后按钮变灰）。</summary>
public sealed class RoomOfferItem : INotifyPropertyChanged
{
    private bool _isWatched;

    public RoomOfferItem(HotelRoom room)
    {
        Room = room;
        Details = room.Details;
        Price = string.IsNullOrWhiteSpace(room.Price) ? AppLanguage.Get("Price.PriceUnavailable") : room.Price;
        PriceText = $"{AppLanguage.Get("Price.RoomPrice")}  {Price}";
        Key = BuildKey(room);
        RefreshState();
    }

    public HotelRoom Room { get; }

    public string Details { get; }

    public string Price { get; }

    public string PriceText { get; }

    public string Key { get; }

    public string ButtonText { get; private set; } = "";

    public bool IsEnabled { get; private set; } = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetWatched(bool watched)
    {
        if (_isWatched == watched) return;

        _isWatched = watched;
        RefreshState();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ButtonText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEnabled)));
    }

    private void RefreshState()
    {
        ButtonText = AppLanguage.Get(_isWatched ? "Price.AddedToMonitor" : "Price.AddToMonitor");
        IsEnabled = !_isWatched;
    }

    public static string BuildKey(HotelRoom room) => $"{room.Name}\n{room.Details}";
}
