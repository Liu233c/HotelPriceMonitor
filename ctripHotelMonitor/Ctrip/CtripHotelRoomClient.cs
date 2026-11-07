using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Ctrip;

/// <summary>携程酒店房型查询客户端。所有实例共享同一个 HttpClient 与 Cookie 容器。</summary>
internal static class CtripHotelRoomClient
{
    private const string ApiUrl = "https://m.ctrip.com/restapi/soa2/33278/getHotelRoomListInland";
    private const string ReferrerTemplate = "https://m.ctrip.com/webapp/hotels/xtaro/detail?hotelid={0}";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);
    private static readonly SemaphoreSlim SessionGate = new(1, 1);
    private static bool _sessionInitialized;

    /// <summary>两次房型查询之间至少间隔这么久：请求过密会被携程限流返回空列表。</summary>
    private static readonly System.Threading.SemaphoreSlim RequestGate = new(1, 1);
    private static readonly TimeSpan MinRequestGap = TimeSpan.FromSeconds(2.5);
    private static DateTimeOffset _lastRequestAt = DateTimeOffset.MinValue;

    /// <summary>酒店 ID → 酒店名称（从详情页标题解析，查不到也缓存空串避免反复请求）。</summary>
    private static readonly Dictionary<string, string> HotelNameCache = new(StringComparer.Ordinal);

    /// <summary>
    /// 取酒店名称：房型接口不返回酒店名，改从酒店详情页的 &lt;title&gt; 里解析。
    /// 旧版本的记录没有保存酒店名，通知里需要显示具体酒店时用它补齐。
    /// </summary>
    public static async Task<string> GetHotelNameAsync(string hotelId, CancellationToken cancellationToken = default)
    {
        lock (HotelNameCache)
        {
            if (HotelNameCache.TryGetValue(hotelId, out string? cached)) return cached;
        }

        string name = "";
        try
        {
            using HttpClient httpClient = CtripHttp.CreateClient(Timeout);
            string url = string.Format(CultureInfo.InvariantCulture, ReferrerTemplate, Uri.EscapeDataString(hotelId));
            using HttpResponseMessage response = await httpClient.GetAsync(url, cancellationToken).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
            {
                string html = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                name = ExtractHotelName(html);
            }
        }
        catch (Exception)
        {
            // 取不到名称不影响价格监控，通知里会退回显示酒店 ID。
        }

        lock (HotelNameCache)
        {
            HotelNameCache[hotelId] = name;
        }

        return name;
    }

    /// <summary>详情页标题形如“携程酒店-海友酒店(上海大学宝山校区沪太路店)预订-…”。</summary>
    private static string ExtractHotelName(string html)
    {
        Match title = Regex.Match(html, "<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!title.Success) return "";

        string text = WebUtility.HtmlDecode(title.Groups[1].Value).Trim();
        const string prefix = "携程酒店-";
        int start = text.IndexOf(prefix, StringComparison.Ordinal);
        if (start < 0) return "";

        text = text[(start + prefix.Length)..];
        int end = text.IndexOf("预订", StringComparison.Ordinal);
        if (end > 0) text = text[..end];

        return text.Trim();
    }

    public static async Task<IReadOnlyList<HotelRoom>> GetRoomsAsync(
        string hotelId, DateTime checkIn, DateTime checkOut, CancellationToken cancellationToken = default)
    {
        await EnsureSessionAsync(cancellationToken).ConfigureAwait(false);

        // 串行化并限制频率：短时间连续查询会被携程限流，表现为返回空房型列表。
        await RequestGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            TimeSpan sinceLast = DateTimeOffset.Now - _lastRequestAt;
            if (sinceLast < MinRequestGap)
                await Task.Delay(MinRequestGap - sinceLast, cancellationToken).ConfigureAwait(false);
            _lastRequestAt = DateTimeOffset.Now;

            IReadOnlyList<HotelRoom> rooms = await QueryRoomsAsync(hotelId, checkIn, checkOut, cancellationToken).ConfigureAwait(false);
            if (rooms.Count > 0) return rooms;

            // 空房型列表多由会话被限流引起：换一个 GUID 重新预热会话后再试一次。
            CtripSession.CookieContainer.Add(new Cookie("GUID", Guid.NewGuid().ToString("N"), "/", ".ctrip.com"));
            _sessionInitialized = false;
            await EnsureSessionAsync(cancellationToken).ConfigureAwait(false);
            _lastRequestAt = DateTimeOffset.Now;
            return await QueryRoomsAsync(hotelId, checkIn, checkOut, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            RequestGate.Release();
        }
    }

    private static async Task<IReadOnlyList<HotelRoom>> QueryRoomsAsync(
        string hotelId, DateTime checkIn, DateTime checkOut, CancellationToken cancellationToken)
    {
        string? guid = CtripSession.CookieContainer.GetCookies(CtripSession.CookieUri)["GUID"]?.Value;
        string requestBody = BuildRequestBody(hotelId, checkIn, checkOut, guid);
        string referrer = string.Format(CultureInfo.InvariantCulture, ReferrerTemplate, Uri.EscapeDataString(hotelId));

        using HttpClient httpClient = CtripHttp.CreateClient(Timeout);
        using HttpRequestMessage request = CtripHttp.CreateJsonRequest(
            CtripHttp.BuildTraceUrl(ApiUrl, guid ?? ""), requestBody, referrer);
        using HttpResponseMessage response = await httpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        string body = await CtripHttp.ReadBodyAsync(response, nameof(CtripHotelRoomClient), $"hotelId={hotelId}", cancellationToken).ConfigureAwait(false);

        using JsonDocument document = JsonDocument.Parse(body);
        return ParseRooms(document.RootElement);
    }

    /// <summary>首次请求前访问一次首页，让携程下发必要的 Cookie。</summary>
    private static async Task EnsureSessionAsync(CancellationToken cancellationToken)
    {
        if (_sessionInitialized) return;

        await SessionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_sessionInitialized) return;

            using HttpClient httpClient = CtripHttp.CreateClient(Timeout);
            using HttpResponseMessage warmup = await httpClient.GetAsync(CtripHttp.HomeUrl, cancellationToken).ConfigureAwait(false);
            warmup.EnsureSuccessStatusCode();
            _sessionInitialized = true;
        }
        finally
        {
            SessionGate.Release();
        }
    }

    private static string BuildRequestBody(string hotelId, DateTime checkIn, DateTime checkOut, string? guid)
    {
        var payload = new HotelRoomRequest
        {
            Head = new HotelRoomRequestHead
            {
                Cid = string.IsNullOrWhiteSpace(guid) ? Guid.NewGuid().ToString("N") : guid,
                Cver = "999999",
                Lang = "01",
                Sid = "2611971",
                Syscode = "09",
                Platform = "H5",
                Aid = "4899",
                Locale = "zh-CN",
                Currency = "CNY",
                Timezone = "8",
                Guid = guid ?? "",
                Group = "ctrip",
                Bu = "HBU"
            },
            Search = new HotelRoomSearch
            {
                HotelId = long.Parse(hotelId, CultureInfo.InvariantCulture),
                CheckIn = checkIn.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                CheckOut = checkOut.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            }
        };

        return JsonSerializer.Serialize(payload, CtripHotelJsonContext.Default.HotelRoomRequest);
    }

    private static List<HotelRoom> ParseRooms(JsonElement root)
    {
        EnsureSuccessfulStatus(root);

        if (!JsonHelpers.TryGet(root, "data", out JsonElement data))
            throw new InvalidOperationException("携程返回的数据中缺少 data 字段。");

        Dictionary<string, IReadOnlyList<string>> picturesByRoomId = ReadPhysicalRoomPictures(data);
        var result = new List<HotelRoom>();

        if (!JsonHelpers.TryGet(data, "saleRoomMap", out JsonElement saleRooms) || saleRooms.ValueKind != JsonValueKind.Object)
            return result;

        foreach (JsonProperty item in saleRooms.EnumerateObject())
        {
            JsonElement room = item.Value;
            if (JsonHelpers.TryGet(room, "bookingStatusInfo", out JsonElement booking) &&
                JsonHelpers.TryGet(booking, "isBooking", out JsonElement canBook) &&
                canBook.ValueKind == JsonValueKind.False)
                continue;

            if (!JsonHelpers.TryGet(room, "price", out JsonElement priceInfo)) continue;

            string physicalRoomId = JsonHelpers.GetValue(room, "physicalRoomId");
            string price = JsonHelpers.GetValue(priceInfo, "roomAvgPriceText");
            if (price.Length == 0) price = JsonHelpers.GetValue(priceInfo, "roomPriceText");

            string currency = JsonHelpers.GetValue(priceInfo, "priceCurrencyText");
            if (price.Length > 0 && currency.Length > 0) price = currency + price;

            picturesByRoomId.TryGetValue(physicalRoomId, out IReadOnlyList<string>? imageUrls);
            imageUrls ??= Array.Empty<string>();
            result.Add(new HotelRoom(
                JsonHelpers.GetValue(room, "name"),
                price,
                imageUrls.Count > 0 ? imageUrls[0] : "",
                GetRoomDetails(room),
                imageUrls));
        }

        return result;
    }

    private static void EnsureSuccessfulStatus(JsonElement root)
    {
        if (!JsonHelpers.TryGet(root, "ResponseStatus", out JsonElement responseStatus) ||
            !JsonHelpers.TryGet(responseStatus, "Ack", out JsonElement ack) ||
            string.Equals(ack.GetString(), "Success", StringComparison.OrdinalIgnoreCase))
            return;

        string message = JsonHelpers.TryGet(responseStatus, "Errors", out JsonElement errors) &&
                         errors.ValueKind == JsonValueKind.Array &&
                         errors.GetArrayLength() > 0
            ? JsonHelpers.GetString(errors[0], "Message")
            : "";

        throw new InvalidOperationException(message.Length > 0 ? message : "携程未返回成功状态。");
    }

    private static Dictionary<string, IReadOnlyList<string>> ReadPhysicalRoomPictures(JsonElement data)
    {
        var pictures = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);

        if (!JsonHelpers.TryGet(data, "physicRoomMap", out JsonElement physicalRooms) ||
            physicalRooms.ValueKind != JsonValueKind.Object)
            return pictures;

        foreach (JsonProperty item in physicalRooms.EnumerateObject())
        {
            string id = JsonHelpers.GetValue(item.Value, "id");
            if (id.Length == 0) id = item.Name;

            IReadOnlyList<string> imageUrls = GetRoomImageUrls(item.Value);
            if (id.Length > 0 && imageUrls.Count > 0)
                pictures[id] = imageUrls;
        }

        return pictures;
    }

    /// <summary>
    /// 读取房型的完整图片列表。携程把多图放在 roomPhotoBrowseModel.imageItemList，
    /// 优先用 originalImageUrl，退回 imageUrl；旧结构再用 largePictureInfo / pictureInfo 兜底。
    /// </summary>
    private static IReadOnlyList<string> GetRoomImageUrls(JsonElement room)
    {
        var urls = new List<string>();

        void Add(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw) || urls.Count >= 6) return;

            string full = BuildFullImageUrl(raw);
            if (full.Length > 0 && !urls.Contains(full))
                urls.Add(full);
        }

        if (JsonHelpers.TryGet(room, "roomPhotoBrowseModel", out JsonElement photoModel) &&
            JsonHelpers.TryGet(photoModel, "imageItemList", out JsonElement imageItems) &&
            imageItems.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement imageItem in imageItems.EnumerateArray())
            {
                string imageUrl = JsonHelpers.GetValue(imageItem, "originalImageUrl");
                if (imageUrl.Length == 0) imageUrl = JsonHelpers.GetValue(imageItem, "imageUrl");
                Add(imageUrl);
                if (urls.Count >= 6) return urls;
            }
        }

        if (urls.Count == 0 &&
            JsonHelpers.TryGet(room, "largePictureInfo", out JsonElement largePictures) &&
            largePictures.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement picture in largePictures.EnumerateArray())
                Add(JsonHelpers.GetValue(picture, "url"));
        }

        if (urls.Count == 0 &&
            JsonHelpers.TryGet(room, "pictureInfo", out JsonElement pictures) &&
            pictures.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement picture in pictures.EnumerateArray())
                Add(JsonHelpers.GetValue(picture, "url"));
        }

        return urls;
    }

    private static string BuildFullImageUrl(string imageUrl)
    {
        if (!Uri.TryCreate(imageUrl, UriKind.Absolute, out Uri? uri)) return imageUrl;

        string fileName = uri.AbsolutePath[(uri.AbsolutePath.LastIndexOf('/') + 1)..];
        int extensionIndex = fileName.LastIndexOf('.');
        if (extensionIndex >= 0) fileName = fileName[..extensionIndex];
        int variantIndex = fileName.IndexOf('_');
        if (variantIndex >= 0) fileName = fileName[..variantIndex];
        if (fileName.Length == 0) return imageUrl;

        string directory = uri.AbsolutePath[..(uri.AbsolutePath.LastIndexOf('/') + 1)];
        return $"{uri.Scheme}://{uri.Authority}{directory}{fileName}_W_1280_0.jpg";
    }

    private static string GetRoomDetails(JsonElement room)
    {
        var details = new List<string>();
        AddDetail(details, JsonHelpers.GetNestedValue(room, "liveInfo", "title"));
        AddDetail(details, JsonHelpers.GetNestedValue(room, "bedInfo", "title"));
        AddDetail(details, JsonHelpers.GetNestedValue(room, "areaInfo", "title"));

        if (JsonHelpers.TryGet(room, "viewInfo", out JsonElement viewInfo) &&
            JsonHelpers.TryGet(viewInfo, "viewInfoItems", out JsonElement viewItems) &&
            viewItems.ValueKind == JsonValueKind.Array)
        {
            foreach (JsonElement item in viewItems.EnumerateArray())
                AddDetail(details, JsonHelpers.GetValue(item, "viewDesc"));
        }

        // 支付方式与担保提示（到店付 + 需额外支付担保金）是区分同价方案的关键信息。
        if (JsonHelpers.TryGet(room, "paymentInfo", out JsonElement paymentInfo))
        {
            AddDetail(details, JsonHelpers.GetValue(paymentInfo, "paymentTitleNew"));
            AddDetail(details, JsonHelpers.GetValue(paymentInfo, "guaranteeTip"));
        }

        AddPolicyAndBenefitTags(details, room, "tagInfoList");
        AddPolicyAndBenefitTags(details, room, "serviceTagList");
        return string.Join("  ·  ", details);
    }

    private static void AddPolicyAndBenefitTags(List<string> details, JsonElement room, string propertyName)
    {
        if (!JsonHelpers.TryGet(room, propertyName, out JsonElement tags) || tags.ValueKind != JsonValueKind.Array)
            return;

        foreach (JsonElement tag in tags.EnumerateArray())
        {
            string title = JsonHelpers.GetValue(tag, "tagTitle");
            string description = JsonHelpers.GetValue(tag, "tagDesc");
            string searchableText = title + description;

            if (!searchableText.Contains("入住", StringComparison.Ordinal) &&
                !searchableText.Contains("早餐", StringComparison.Ordinal) &&
                !searchableText.Contains("取消", StringComparison.Ordinal) &&
                !searchableText.Contains("赠", StringComparison.Ordinal) &&
                !searchableText.Contains("安检", StringComparison.Ordinal) &&
                !searchableText.Contains("粥", StringComparison.Ordinal) &&
                !searchableText.Contains("担保", StringComparison.Ordinal) &&
                !searchableText.Contains("押金", StringComparison.Ordinal) &&
                !searchableText.Contains("预付", StringComparison.Ordinal) &&
                !searchableText.Contains("等待确认", StringComparison.Ordinal) &&
                !searchableText.Contains("代理", StringComparison.Ordinal) &&
                !searchableText.Contains("特惠", StringComparison.Ordinal))
                continue;

            AddDetail(details, string.IsNullOrWhiteSpace(description) ? title : $"{title}：{description}");
        }
    }

    private static void AddDetail(List<string> details, string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return;

        string trimmed = value.Trim();
        if (!details.Exists(existing => string.Equals(existing, trimmed, StringComparison.Ordinal)))
            details.Add(trimmed);
    }
}

public sealed record HotelRoom(string Name, string Price, string ImageUrl, string Details, IReadOnlyList<string> ImageUrls);

internal sealed class HotelRoomRequest
{
    [JsonPropertyName("head")] public HotelRoomRequestHead Head { get; init; } = new();
    [JsonPropertyName("search")] public HotelRoomSearch Search { get; init; } = new();
}

internal sealed class HotelRoomRequestHead
{
    [JsonPropertyName("cid")] public string Cid { get; init; } = "";
    [JsonPropertyName("ctok")] public string Ctok { get; init; } = "";
    [JsonPropertyName("cver")] public string Cver { get; init; } = "";
    [JsonPropertyName("lang")] public string Lang { get; init; } = "";
    [JsonPropertyName("sid")] public string Sid { get; init; } = "";
    [JsonPropertyName("syscode")] public string Syscode { get; init; } = "";
    [JsonPropertyName("auth")] public string Auth { get; init; } = "";
    [JsonPropertyName("xsid")] public string Xsid { get; init; } = "";
    [JsonPropertyName("extension")] public string[] Extension { get; init; } = Array.Empty<string>();
    [JsonPropertyName("platform")] public string Platform { get; init; } = "";
    [JsonPropertyName("aid")] public string Aid { get; init; } = "";
    [JsonPropertyName("ouid")] public string Ouid { get; init; } = "";
    [JsonPropertyName("locale")] public string Locale { get; init; } = "";
    [JsonPropertyName("pageId")] public string PageId { get; init; } = "";
    [JsonPropertyName("currency")] public string Currency { get; init; } = "";
    [JsonPropertyName("vid")] public string Vid { get; init; } = "";
    [JsonPropertyName("timezone")] public string Timezone { get; init; } = "";
    [JsonPropertyName("isSSR")] public bool IsSsr { get; init; }
    [JsonPropertyName("guid")] public string Guid { get; init; } = "";
    [JsonPropertyName("group")] public string Group { get; init; } = "";
    [JsonPropertyName("bu")] public string Bu { get; init; } = "";
}

internal sealed class HotelRoomSearch
{
    [JsonPropertyName("hotelId")] public long HotelId { get; init; }
    [JsonPropertyName("checkIn")] public string CheckIn { get; init; } = "";
    [JsonPropertyName("checkOut")] public string CheckOut { get; init; } = "";
}

[JsonSourceGenerationOptions(GenerationMode = JsonSourceGenerationMode.Serialization)]
[JsonSerializable(typeof(HotelRoomRequest))]
internal partial class CtripHotelJsonContext : JsonSerializerContext { }



