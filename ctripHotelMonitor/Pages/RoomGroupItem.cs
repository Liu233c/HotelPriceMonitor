using ctripHotelMonitor.Core;
using ctripHotelMonitor.Ctrip;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Pages;

/// <summary>房型卡片的数据源：一个房型名 + 若干价格方案，供 ItemsRepeater 的 DataTemplate 绑定。</summary>
public sealed class RoomGroupItem
{
    private readonly DispatcherQueue? _dispatcher = DispatcherQueue.GetForCurrentThread();

    public RoomGroupItem(string name, IReadOnlyList<RoomOfferItem> offers)
    {
        Name = name;
        Offers = offers;
        OfferHeader = AppLanguage.Format("Price.OfferOptions", offers.Count);
        Summary = FirstNonEmpty(offers, offer => offer.Details);
        Price = FirstNonEmpty(offers, offer => offer.Price);
        Images = new ObservableCollection<ImageSource>();

        List<string> imageUrls = GetImageUrls(offers);
        if (imageUrls.Count == 0) return;

        // 首图立即创建，保证卡片打开时先有图；后续图片由 LoadRemainingImagesAsync 延迟补充。
        ImageSource? firstImage = CreateImage(imageUrls[0]);
        if (firstImage is not null) Images.Add(firstImage);

        if (imageUrls.Count > 1)
            _ = LoadRemainingImagesAsync(imageUrls);
    }

    public string Name { get; }

    public string Summary { get; }

    public string Price { get; }

    public string OfferHeader { get; }

    public ObservableCollection<ImageSource> Images { get; }

    public IReadOnlyList<RoomOfferItem> Offers { get; }

    /// <summary>同一房型所有方案的图片去重后最多取 6 张，供 FlipView 轮播。</summary>
    private static List<string> GetImageUrls(IReadOnlyList<RoomOfferItem> offers)
    {
        var urls = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (RoomOfferItem offer in offers)
        {
            foreach (string url in offer.Room.ImageUrls)
            {
                if (string.IsNullOrWhiteSpace(url) || !seen.Add(url)) continue;

                urls.Add(url);
                if (urls.Count >= 6) return urls;
            }
        }

        if (urls.Count == 0)
        {
            string fallback = FirstNonEmpty(offers, offer => offer.Room.ImageUrl);
            if (!string.IsNullOrWhiteSpace(fallback)) urls.Add(fallback);
        }

        return urls;
    }

    /// <summary>首图显示后，再逐张创建/加入剩余图片，避免所有大图同时解码和下载。</summary>
    private async Task LoadRemainingImagesAsync(IReadOnlyList<string> urls)
    {
        DispatcherQueue? dispatcher = _dispatcher;
        if (dispatcher is null) return;

        await Task.Delay(250);

        foreach (string url in urls.Skip(1))
        {
            if (Images.Count >= 6) return;

            dispatcher.TryEnqueue(() =>
            {
                if (Images.Count >= 6) return;

                ImageSource? image = CreateImage(url);
                if (image is not null && !Images.Contains(image))
                    Images.Add(image);
            });

            await Task.Delay(120);
        }
    }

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
