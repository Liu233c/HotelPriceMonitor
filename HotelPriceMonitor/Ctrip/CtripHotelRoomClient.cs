using System;
using System.Buffers;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using HotelPriceMonitor.Core;

namespace HotelPriceMonitor.Ctrip;

/// <summary>携程酒店房型查询客户端。通过 CtripHttp 共享连接池与 Cookie 容器。</summary>
internal static partial class CtripHotelRoomClient
{
    private const string ApiUrl = "https://m.ctrip.com/restapi/soa2/33278/getHotelRoomListInland";
    private const string ReferrerTemplate = "https://m.ctrip.com/webapp/hotels/xtaro/detail?hotelid={0}";
    private const int MaxTitleScanChars = 64 * 1024;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(18);
    private static readonly SemaphoreSlim SessionGate = new(1, 1);
    private static bool _sessionInitialized;

    /// <summary>
    /// 使用有界并发 + 错峰发包调度代替整段串行阻塞：不同酒店/日期分组可并发等待网络返回，
    /// 发包间隔仅错开数百毫秒；仅当接口疑似触发限流（空结构）时才临时放宽间隔。
    /// </summary>
    private static readonly SemaphoreSlim ConcurrencyGate = new(4, 4);
    private static readonly SemaphoreSlim PacingGate = new(1, 1);
    private const int MinLaunchGapMs = 240;
    private const int MaxLaunchGapMs = 420;
    private const int MinProxyLaunchGapMs = 80;
    private const int MaxProxyLaunchGapMs = 150;
    private const int MinRateLimitedGapMs = 1100;
    private const int MaxRateLimitedGapMs = 1500;
    private static long _nextAllowedLaunchTicks;
    private static long _rateLimitedUntilTicks;

    /// <summary>酒店 ID → 酒店名称缓存；非空结果长期缓存，失败空串仅缓存 5 分钟以便网络恢复后重试。</summary>
    private static readonly TimeSpan FailedNameCacheTtl = TimeSpan.FromMinutes(5);
    private static readonly Dictionary<string, (string Name, DateTimeOffset CachedAt)> HotelNameCache = new(StringComparer.Ordinal);

    private static readonly SearchValues<string> PolicyKeywords = SearchValues.Create(
        ["入住", "早餐", "取消", "赠", "安检", "粥", "担保", "押金", "预付", "等待确认", "代理", "特惠"],
        StringComparison.Ordinal);

    [GeneratedRegex("<title>(.*?)</title>", RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex HtmlTitleRegex();

    /// <summary>
    /// 取酒店名称：房型接口不返回酒店名，改从酒店详情页的 &lt;title&gt; 里流式解析（读到 &lt;/title&gt; 即停止）。
    /// 旧版本的记录没有保存酒店名，通知里需要显示具体酒店时用它补齐。
    /// </summary>
    public static async Task<string> GetHotelNameAsync(string hotelId, CancellationToken cancellationToken = default)
    {
        lock (HotelNameCache)
        {
            if (HotelNameCache.TryGetValue(hotelId, out var cached) &&
                (cached.Name.Length > 0 || DateTimeOffset.UtcNow - cached.CachedAt < FailedNameCacheTtl))
                return cached.Name;
        }

        string name = "";
        try
        {
            string url = string.Format(CultureInfo.InvariantCulture, ReferrerTemplate, Uri.EscapeDataString(hotelId));
            string htmlHead = await CtripHttp.ExecuteAsync(Timeout, async (httpClient, ct) =>
            {
                using HttpResponseMessage response = await httpClient
                    .GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                // 非 2xx 时抛出以便代理池标记异常节点并切换重试。
                response.EnsureSuccessStatusCode();

                await using Stream stream = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                return await ReadUntilTitleEndAsync(stream, ct).ConfigureAwait(false);
            }, cancellationToken).ConfigureAwait(false);
            if (htmlHead.Length > 0)
                name = ExtractHotelName(htmlHead);
        }
        catch (Exception)
        {
            // 取不到名称不影响价格监控，通知里会退回显示酒店 ID。
        }

        lock (HotelNameCache)
        {
            HotelNameCache[hotelId] = (name, DateTimeOffset.UtcNow);
        }

        return name;
    }

    private static async Task<string> ReadUntilTitleEndAsync(Stream stream, CancellationToken ct)
    {
        using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, bufferSize: 4096, leaveOpen: true);
        var sb = new StringBuilder(4096);
        char[] buffer = ArrayPool<char>.Shared.Rent(4096);
        try
        {
            while (sb.Length < MaxTitleScanChars)
            {
                int read = await reader.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, MaxTitleScanChars - sb.Length)), ct).ConfigureAwait(false);
                if (read <= 0) break;

                sb.Append(buffer, 0, read);
                if (sb.ToString().IndexOf("</title>", StringComparison.OrdinalIgnoreCase) >= 0)
                    break;
            }

            return sb.ToString();
        }
        finally
        {
            ArrayPool<char>.Shared.Return(buffer);
        }
    }

    /// <summary>详情页标题形如“携程酒店-海友酒店(上海大学宝山校区沪太路店)预订-…”。</summary>
    private static string ExtractHotelName(string html)
    {
        Match title = HtmlTitleRegex().Match(html);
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
        string hotelId,
        DateTime checkIn,
        DateTime checkOut,
        CancellationToken cancellationToken = default,
        bool includeImages = true)
    {
        await EnsureSessionAsync(force: false, cancellationToken).ConfigureAwait(false);

        await ConcurrencyGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await WaitForLaunchSlotAsync(cancellationToken).ConfigureAwait(false);

            (IReadOnlyList<HotelRoom> rooms, bool hasHotelData) =
                await QueryRoomsAsync(hotelId, checkIn, checkOut, overrideCid: null, includeImages, cancellationToken).ConfigureAwait(false);
            if (rooms.Count > 0 || hasHotelData)
                return rooms;

            // 命中瞬时限流（无 physicRoomMap/saleRoomMap）：临时拉长后续并发发包间隔，并在短延迟后重试一次。
            Volatile.Write(
                ref _rateLimitedUntilTicks,
                Stopwatch.GetTimestamp() + (long)(20 * Stopwatch.Frequency));

            if (!CtripSession.IsSignedIn)
            {
                CtripSession.CookieContainer.Add(new Cookie("GUID", Guid.NewGuid().ToString("N"), "/", ".ctrip.com"));
                await EnsureSessionAsync(force: true, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await Task.Delay(RandomNumberGenerator.GetInt32(700, 1101), cancellationToken).ConfigureAwait(false);
            }

            (IReadOnlyList<HotelRoom> retryRooms, _) =
                await QueryRoomsAsync(hotelId, checkIn, checkOut, overrideCid: Guid.NewGuid().ToString("N"), includeImages, cancellationToken).ConfigureAwait(false);
            return retryRooms;
        }
        finally
        {
            ConcurrencyGate.Release();
        }
    }

    private static async Task WaitForLaunchSlotAsync(CancellationToken cancellationToken)
    {
        bool rateLimited = Stopwatch.GetTimestamp() < Volatile.Read(ref _rateLimitedUntilTicks);
        bool multiProxy = ProxyPool.Enabled && ProxyPool.AvailableNodes().Count >= 2;
        (int minGapMs, int maxGapMs) = rateLimited
            ? (MinRateLimitedGapMs, MaxRateLimitedGapMs)
            : multiProxy
                ? (MinProxyLaunchGapMs, MaxProxyLaunchGapMs)
                : (MinLaunchGapMs, MaxLaunchGapMs);

        long gapTicks = (long)(RandomNumberGenerator.GetInt32(minGapMs, maxGapMs + 1) * (Stopwatch.Frequency / 1000.0));
        long slotTicks;

        await PacingGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            long now = Stopwatch.GetTimestamp();
            slotTicks = Math.Max(now, _nextAllowedLaunchTicks);
            _nextAllowedLaunchTicks = slotTicks + gapTicks;
        }
        finally
        {
            PacingGate.Release();
        }

        long waitTicks = slotTicks - Stopwatch.GetTimestamp();
        if (waitTicks > 0)
            await Task.Delay(TimeSpan.FromSeconds(waitTicks / (double)Stopwatch.Frequency), cancellationToken).ConfigureAwait(false);
    }

    private static async Task<(IReadOnlyList<HotelRoom> Rooms, bool HasHotelData)> QueryRoomsAsync(
        string hotelId,
        DateTime checkIn,
        DateTime checkOut,
        string? overrideCid,
        bool includeImages,
        CancellationToken cancellationToken)
    {
        string? guid = CtripSession.CookieContainer.GetCookies(CtripSession.CookieUri)["GUID"]?.Value;
        byte[] requestBody = BuildRequestBody(hotelId, checkIn, checkOut, guid, overrideCid);
        string referrer = string.Format(CultureInfo.InvariantCulture, ReferrerTemplate, Uri.EscapeDataString(hotelId));
        string traceGuid = overrideCid ?? guid ?? "";

        // 启用代理池时，ExecuteAsync 会在失败后自动换节点重试；每次尝试均重新生成 x-traceID。
        byte[] bodyBytes = await CtripHttp.ExecuteAsync(Timeout, async (client, ct) =>
        {
            string url = CtripHttp.BuildTraceUrl(ApiUrl, traceGuid);
            using HttpRequestMessage request = CtripHttp.CreateJsonRequest(url, requestBody, referrer);
            using HttpResponseMessage response = await client
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);
            return await CtripHttp
                .ReadBytesAsync(response, nameof(CtripHotelRoomClient), $"hotelId={hotelId}", ct)
                .ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        using JsonDocument document = JsonDocument.Parse(bodyBytes);
        return ParseRooms(document.RootElement, includeImages);
    }

    private static bool HasGuidCookie()
    {
        try
        {
            return !string.IsNullOrWhiteSpace(CtripSession.CookieContainer.GetCookies(CtripSession.CookieUri)["GUID"]?.Value);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>仅在缺少基础 GUID Cookie（或显式强制刷新）时访问一次首页响应头，让携程下发必要 Cookie。</summary>
    private static async Task EnsureSessionAsync(bool force, CancellationToken cancellationToken)
    {
        if (!force && (_sessionInitialized || HasGuidCookie()))
        {
            _sessionInitialized = true;
            return;
        }

        await SessionGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!force && (_sessionInitialized || HasGuidCookie()))
            {
                _sessionInitialized = true;
                return;
            }

            await CtripHttp.ExecuteAsync(Timeout, async (httpClient, ct) =>
            {
                using HttpResponseMessage warmup = await httpClient
                    .GetAsync(CtripHttp.HomeUrl, HttpCompletionOption.ResponseHeadersRead, ct)
                    .ConfigureAwait(false);
                warmup.EnsureSuccessStatusCode();
                return true;
            }, cancellationToken).ConfigureAwait(false);
            _sessionInitialized = true;
        }
        finally
        {
            SessionGate.Release();
        }
    }

    private static byte[] BuildRequestBody(string hotelId, DateTime checkIn, DateTime checkOut, string? guid, string? overrideCid)
    {
        if (!long.TryParse(hotelId, NumberStyles.None, CultureInfo.InvariantCulture, out long parsedHotelId) || parsedHotelId <= 0)
            throw new ArgumentException($"无效的酒店 ID：{hotelId}", nameof(hotelId));

        string cid = !string.IsNullOrWhiteSpace(overrideCid)
            ? overrideCid
            : (!string.IsNullOrWhiteSpace(guid) ? guid : Guid.NewGuid().ToString("N"));

        var payload = new HotelRoomRequest
        {
            Head = new HotelRoomRequestHead
            {
                Cid = cid,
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
                HotelId = parsedHotelId,
                CheckIn = checkIn.ToString("yyyyMMdd", CultureInfo.InvariantCulture),
                CheckOut = checkOut.ToString("yyyyMMdd", CultureInfo.InvariantCulture)
            }
        };

        return JsonSerializer.SerializeToUtf8Bytes(payload, CtripHotelJsonContext.Default.HotelRoomRequest);
    }

    private static (List<HotelRoom> Rooms, bool HasHotelData) ParseRooms(JsonElement root, bool includeImages)
    {
        EnsureSuccessfulStatus(root);

        if (!JsonHelpers.TryGet(root, "data", out JsonElement data))
            throw new InvalidOperationException("携程返回的数据中缺少 data 字段。");

        Dictionary<string, IReadOnlyList<string>>? picturesByRoomId = includeImages ? ReadPhysicalRoomPictures(data) : null;
        bool hasPhysicalRooms = picturesByRoomId is not null
            ? picturesByRoomId.Count > 0
            : JsonHelpers.TryGet(data, "physicRoomMap", out JsonElement physicalRooms) &&
              physicalRooms.ValueKind == JsonValueKind.Object &&
              physicalRooms.EnumerateObject().MoveNext();
        var result = new List<HotelRoom>();

        bool hasSaleRooms = false;
        if (!JsonHelpers.TryGet(data, "saleRoomMap", out JsonElement saleRooms) || saleRooms.ValueKind != JsonValueKind.Object)
            return (result, hasPhysicalRooms);

        foreach (JsonProperty item in saleRooms.EnumerateObject())
        {
            hasSaleRooms = true;
            JsonElement room = item.Value;
            bool isSoldOut = JsonHelpers.TryGet(room, "bookingStatusInfo", out JsonElement booking) &&
                             JsonHelpers.TryGet(booking, "isBooking", out JsonElement canBook) &&
                             canBook.ValueKind == JsonValueKind.False;

            string price = "";
            if (JsonHelpers.TryGet(room, "price", out JsonElement priceInfo))
            {
                price = JsonHelpers.GetValue(priceInfo, "roomAvgPriceText");
                if (price.Length == 0) price = JsonHelpers.GetValue(priceInfo, "roomPriceText");

                string currency = JsonHelpers.GetValue(priceInfo, "priceCurrencyText");
                if (price.Length > 0 && currency.Length > 0) price = currency + price;
            }
            else if (!isSoldOut)
            {
                continue;
            }

            IReadOnlyList<string> imageUrls = Array.Empty<string>();
            if (picturesByRoomId is not null)
            {
                string physicalRoomId = JsonHelpers.GetValue(room, "physicalRoomId");
                if (picturesByRoomId.TryGetValue(physicalRoomId, out IReadOnlyList<string>? foundImages))
                    imageUrls = foundImages;
            }

            result.Add(new HotelRoom(
                JsonHelpers.GetValue(room, "name"),
                price,
                imageUrls.Count > 0 ? imageUrls[0] : "",
                GetRoomDetails(room),
                imageUrls,
                isSoldOut));
        }

        return (result, hasSaleRooms || hasPhysicalRooms);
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

            if (!title.AsSpan().ContainsAny(PolicyKeywords) &&
                !description.AsSpan().ContainsAny(PolicyKeywords))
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

public sealed record HotelRoom(string Name, string Price, string ImageUrl, string Details, IReadOnlyList<string> ImageUrls, bool IsSoldOut = false);

internal sealed class HotelRoomRequest
{
    [JsonPropertyName("head")] public HotelRoomRequestHead Head { get; init; } = new();
    [JsonPropertyName("search")] public HotelRoomSearch Search { get; init; } = new();
}

internal sealed class HotelRoomRequestHead
{
    [JsonPropertyName("cid")] public string Cid { get; init; } = "";
    [JsonPropertyName("ctok"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Ctok { get; init; }
    [JsonPropertyName("cver")] public string Cver { get; init; } = "";
    [JsonPropertyName("lang")] public string Lang { get; init; } = "";
    [JsonPropertyName("sid")] public string Sid { get; init; } = "";
    [JsonPropertyName("syscode")] public string Syscode { get; init; } = "";
    [JsonPropertyName("auth"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Auth { get; init; }
    [JsonPropertyName("xsid"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Xsid { get; init; }
    [JsonPropertyName("extension")] public string[] Extension { get; init; } = Array.Empty<string>();
    [JsonPropertyName("platform")] public string Platform { get; init; } = "";
    [JsonPropertyName("aid")] public string Aid { get; init; } = "";
    [JsonPropertyName("ouid"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Ouid { get; init; }
    [JsonPropertyName("locale")] public string Locale { get; init; } = "";
    [JsonPropertyName("pageId"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? PageId { get; init; }
    [JsonPropertyName("currency")] public string Currency { get; init; } = "";
    [JsonPropertyName("vid"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public string? Vid { get; init; }
    [JsonPropertyName("timezone")] public string Timezone { get; init; } = "";
    [JsonPropertyName("isSSR"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool IsSsr { get; init; }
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



