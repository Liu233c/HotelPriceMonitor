using HotelPriceMonitor.Core;
using HotelPriceMonitor.Ctrip;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HotelPriceMonitor.Pages;

/// <summary>房型卡片的数据源：一个房型名 + 若干价格方案，供房型卡片 DataTemplate 绑定。</summary>
public sealed class RoomGroupItem : INotifyPropertyChanged
{
    private readonly List<string> _imageUrls;
    private readonly TaskCompletionSource _firstImageReady = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _loadedImageCount;
    private int _currentImageIndex = 1;
    private bool _isAvailabilityWatched;

    public RoomGroupItem(string name, IReadOnlyList<RoomOfferItem> offers, string availabilityKey = "")
    {
        Name = name;
        Offers = offers;
        AvailabilityKey = availabilityKey;
        IsSoldOut = offers.Count > 0 && offers.All(offer => offer.IsSoldOut);
        OfferHeader = AppLanguage.Format("Price.OfferOptions", offers.Count);
        Summary = BuildRoomSpecsSummary(offers);
        Price = FirstAvailablePriceOrFirst(offers);
        HasPriceRange = ComputeHasPriceRange(offers);
        PriceFromText = AppLanguage.Get("Price.FromSuffix");
        SoldOutTagText = AppLanguage.Get("Price.SoldOutTag");
        Images = new ObservableCollection<ImageSource>();
        RefreshAvailabilityButtonState();

        _imageUrls = GetImageUrls(offers);
        RefreshImageCounterText();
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

    public string PriceFromText { get; }

    public bool HasPriceRange { get; }

    public string OfferHeader { get; }

    public string AvailabilityKey { get; }

    public bool IsSoldOut { get; }

    public string SoldOutTagText { get; }

    public Microsoft.UI.Xaml.Visibility SummaryVisibility =>
        string.IsNullOrWhiteSpace(Summary)
            ? Microsoft.UI.Xaml.Visibility.Collapsed
            : Microsoft.UI.Xaml.Visibility.Visible;

    public Microsoft.UI.Xaml.Visibility SoldOutVisibility =>
        IsSoldOut ? Microsoft.UI.Xaml.Visibility.Visible : Microsoft.UI.Xaml.Visibility.Collapsed;

    private bool HasValidPrice =>
        !string.IsNullOrWhiteSpace(Price) && Price != AppLanguage.Get("Price.PriceUnavailable");

    public Microsoft.UI.Xaml.Visibility InStockPriceVisibility =>
        !IsSoldOut && HasValidPrice
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

    public Microsoft.UI.Xaml.Visibility SoldOutPriceVisibility =>
        IsSoldOut && HasValidPrice
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

    public Microsoft.UI.Xaml.Visibility PriceFromVisibility =>
        HasValidPrice && HasPriceRange
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

    public Microsoft.UI.Xaml.Visibility EmptyImageVisibility =>
        _imageUrls.Count == 0
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

    public Microsoft.UI.Xaml.Visibility ImageCounterVisibility =>
        _imageUrls.Count > 1
            ? Microsoft.UI.Xaml.Visibility.Visible
            : Microsoft.UI.Xaml.Visibility.Collapsed;

    public string ImageCounterText { get; private set; } = "";

    public void SetCurrentImageIndex(int oneBasedIndex)
    {
        if (_imageUrls.Count <= 1) return;
        int clamped = Math.Clamp(oneBasedIndex, 1, _imageUrls.Count);
        if (_currentImageIndex == clamped) return;

        _currentImageIndex = clamped;
        RefreshImageCounterText();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ImageCounterText)));
    }

    private void RefreshImageCounterText()
    {
        ImageCounterText = _imageUrls.Count > 1
            ? $"{Math.Clamp(_currentImageIndex, 1, _imageUrls.Count)}/{_imageUrls.Count}"
            : "";
    }

    public string AvailabilityButtonText { get; private set; } = "";

    public string AvailabilityButtonGlyph { get; private set; } = "\uE710";

    public bool IsAvailabilityButtonEnabled { get; private set; } = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public void SetAvailabilityWatched(bool watched)
    {
        if (_isAvailabilityWatched == watched) return;

        _isAvailabilityWatched = watched;
        RefreshAvailabilityButtonState();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailabilityButtonText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AvailabilityButtonGlyph)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAvailabilityButtonEnabled)));
    }

    private void RefreshAvailabilityButtonState()
    {
        AvailabilityButtonText = AppLanguage.Get(_isAvailabilityWatched
            ? "Price.AvailabilityAlertAdded"
            : "Price.AvailabilityAlertButton");
        AvailabilityButtonGlyph = _isAvailabilityWatched ? "\uE73E" : "\uE710";
        IsAvailabilityButtonEnabled = !_isAvailabilityWatched;
    }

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

    private static readonly string[] OfferPolicyMarkers =
    [
        "在线付", "到店付", "预付", "现付", "担保", "押金",
        "早餐", "含早", "无早", "不含早",
        "取消", "等待确认", "立即确认", "代理", "特惠", "闪住"
    ];

    /// <summary>
    /// 从方案详情中仅提炼房型本身的物理规格（入住人数、床型、面积、窗景等），
    /// 避免把单条方案的取消/担保/确认时长长句截断堆在卡片主区。
    /// </summary>
    private static string BuildRoomSpecsSummary(IReadOnlyList<RoomOfferItem> offers)
    {
        string raw = FirstNonEmpty(offers, offer => offer.Details);
        if (string.IsNullOrWhiteSpace(raw)) return "";

        var specs = new List<string>(4);
        string[] parts = raw.Split('·', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string part in parts)
        {
            if (part.Contains('：') || part.Contains(':')) continue;
            if (Array.Exists(OfferPolicyMarkers, marker => part.Contains(marker, StringComparison.Ordinal)))
                continue;
            if (specs.Exists(existing => string.Equals(existing, part, StringComparison.Ordinal)))
                continue;

            specs.Add(part);
            if (specs.Count >= 4) break;
        }

        return specs.Count > 0 ? string.Join(" · ", specs) : "";
    }

    private static bool ComputeHasPriceRange(IReadOnlyList<RoomOfferItem> offers)
    {
        double? firstPrice = null;
        IEnumerable<RoomOfferItem> candidates = offers.Any(o => !o.IsSoldOut)
            ? offers.Where(o => !o.IsSoldOut)
            : offers;

        foreach (RoomOfferItem offer in candidates)
        {
            double parsed = WatchedRoomStore.ParsePrice(offer.Price);
            if (parsed <= 0) continue;

            if (firstPrice is null)
                firstPrice = parsed;
            else if (Math.Abs(parsed - firstPrice.Value) >= 0.01)
                return true;
        }

        return false;
    }

    private static string FirstAvailablePriceOrFirst(IReadOnlyList<RoomOfferItem> offers)
    {
        string unavailable = AppLanguage.Get("Price.PriceUnavailable");
        return offers.Where(o => !o.IsSoldOut && !string.IsNullOrWhiteSpace(o.Price) && o.Price != unavailable)
                     .Select(o => o.Price)
                     .FirstOrDefault()
               ?? offers.Where(o => !string.IsNullOrWhiteSpace(o.Price) && o.Price != unavailable)
                        .Select(o => o.Price)
                        .FirstOrDefault()
               ?? "";
    }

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

    public bool IsSoldOut => Room.IsSoldOut;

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
        if (IsSoldOut)
        {
            ButtonText = AppLanguage.Get("Price.SoldOutTag");
            IsEnabled = false;
            return;
        }

        ButtonText = AppLanguage.Get(_isWatched ? "Price.AddedToMonitor" : "Price.AddToMonitor");
        IsEnabled = !_isWatched;
    }

    public static string BuildKey(string hotelId, string checkIn, string checkOut, HotelRoom room) =>
        WatchedRoomStore.RoomKey(hotelId, checkIn, checkOut, room);
}
