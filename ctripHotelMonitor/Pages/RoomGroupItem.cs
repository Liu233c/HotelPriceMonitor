using ctripHotelMonitor.Core;
using ctripHotelMonitor.Ctrip;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Pages;

/// <summary>房型卡片的数据源：一个房型名 + 若干价格方案，供房型卡片 DataTemplate 绑定。</summary>
public sealed class RoomGroupItem
{
    private readonly List<string> _imageUrls;
    private readonly TaskCompletionSource _firstImageReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _loadedImageCount;

    public RoomGroupItem(string name, IReadOnlyList<RoomOfferItem> offers)
    {
        Name = name;
        Offers = offers;
        OfferHeader = AppLanguage.Format("Price.OfferOptions", offers.Count);
        Summary = FirstNonEmpty(offers, offer => offer.Details);
        Price = FirstNonEmpty(offers, offer => offer.Price);
        Images = new ObservableCollection<ImageSource>();

        _imageUrls = GetImageUrls(offers);
        if (_imageUrls.Count == 0)
        {
            _firstImageReady.TrySetResult();
            return;
        }

        // 首图立即创建并监听解码完成事件；其余轮播图由外层统一在所有房型首图完成后再按轮次加载。
        (BitmapImage? firstImage, bool alreadyLoaded) = CreateImage(_imageUrls[0]);
        if (firstImage is not null)
        {
            _loadedImageCount = 1;
            Images.Add(firstImage);

            if (alreadyLoaded || firstImage.PixelWidth > 0)
            {
                _firstImageReady.TrySetResult();
            }
            else
            {
                void OnOpened(object s, Microsoft.UI.Xaml.RoutedEventArgs e)
                {
                    firstImage.ImageOpened -= OnOpened;
                    firstImage.ImageFailed -= OnFailed;
                    _firstImageReady.TrySetResult();
                }

                void OnFailed(object s, Microsoft.UI.Xaml.ExceptionRoutedEventArgs e)
                {
                    firstImage.ImageOpened -= OnOpened;
                    firstImage.ImageFailed -= OnFailed;
                    _firstImageReady.TrySetResult();
                }

                firstImage.ImageOpened += OnOpened;
                firstImage.ImageFailed += OnFailed;
            }
        }
        else
        {
            _firstImageReady.TrySetResult();
        }
    }

    public string Name { get; }

    public string Summary { get; }

    public string Price { get; }

    public string OfferHeader { get; }

    public ObservableCollection<ImageSource> Images { get; }

    public IReadOnlyList<RoomOfferItem> Offers { get; }

    public bool HasRemainingImages => _loadedImageCount < _imageUrls.Count;

    /// <summary>等待本房型的首图加载/失败完成（支持超时与取消，避免单张慢图阻塞全局队列）。</summary>
    public Task WaitForFirstImageAsync(CancellationToken ct)
    {
        if (_firstImageReady.Task.IsCompleted) return Task.CompletedTask;
        return _firstImageReady.Task.WaitAsync(ct);
    }

    /// <summary>在 UI 线程追加下一张未加载的轮播图，返回是否实际追加了新图。</summary>
    public bool TryLoadNextImage()
    {
        while (_loadedImageCount < _imageUrls.Count && Images.Count < 6)
        {
            string url = _imageUrls[_loadedImageCount++];
            (BitmapImage? image, _) = CreateImage(url);
            if (image is not null && !Images.Contains(image))
            {
                Images.Add(image);
                return true;
            }
        }

        return false;
    }

    /// <summary>用户悬停或翻看某张房型图集时，立即补齐该房型的剩余图片，无需等待全局队列。</summary>
    public void EnsureRemainingImagesLoaded()
    {
        while (TryLoadNextImage())
        {
        }
    }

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

    private static string FirstNonEmpty(IReadOnlyList<RoomOfferItem> offers, Func<RoomOfferItem, string> selector) =>
        offers.Select(selector).FirstOrDefault(value => !string.IsNullOrWhiteSpace(value)) ?? "";

    /// <summary>有界 LRU 图片缓存：避免查询多家酒店后解码图片无限增长。</summary>
    private const int MaxCachedImages = 120;
    private static readonly Dictionary<string, (BitmapImage Image, LinkedListNode<string> Node)> ImageCache = new(StringComparer.Ordinal);
    private static readonly LinkedList<string> ImageLru = new();

    private static (BitmapImage? Image, bool FromCache) CreateImage(string url)
    {
        if (!UiHelpers.IsHttpUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
            return (null, false);

        lock (ImageCache)
        {
            if (ImageCache.TryGetValue(url, out var cached))
            {
                ImageLru.Remove(cached.Node);
                ImageLru.AddLast(cached.Node);
                return (cached.Image, true);
            }

            if (ImageCache.Count >= MaxCachedImages && ImageLru.First is LinkedListNode<string> oldest)
            {
                ImageLru.RemoveFirst();
                ImageCache.Remove(oldest.Value);
            }

            var image = new BitmapImage(uri) { DecodePixelWidth = 640 };
            LinkedListNode<string> node = ImageLru.AddLast(url);
            ImageCache[url] = (image, node);
            return (image, false);
        }
    }
}

/// <summary>单个价格方案：展示信息 + “添加”按钮状态（添加后按钮变灰）。</summary>
public sealed class RoomOfferItem : INotifyPropertyChanged
{
    private bool _isWatched;

    public RoomOfferItem(HotelRoom room, string hotelId, string checkIn, string checkOut)
    {
        Room = room;
        Details = room.Details;
        Price = string.IsNullOrWhiteSpace(room.Price) ? AppLanguage.Get("Price.PriceUnavailable") : room.Price;
        PriceText = $"{AppLanguage.Get("Price.RoomPrice")}  {Price}";
        Key = WatchedRoomStore.RoomKey(hotelId, checkIn, checkOut, room);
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

    public static string BuildKey(string hotelId, string checkIn, string checkOut, HotelRoom room) =>
        WatchedRoomStore.RoomKey(hotelId, checkIn, checkOut, room);
}
