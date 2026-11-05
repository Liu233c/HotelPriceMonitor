using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Ctrip;

/// <summary>携程酒店名称联想搜索（h5api 全局搜索），只返回酒店类结果。</summary>
internal static class CtripHotelSearchClient
{
    private const string SearchUrl =
        "https://m.ctrip.com/restapi/h5api/globalsearch/search?action=online&source=globalonline&keyword=";

    private static readonly HttpClient HttpClient = CtripHttp.CreateClient(TimeSpan.FromSeconds(15));

    public static async Task<IReadOnlyList<HotelSuggestion>> SearchAsync(
        string keyword, int maxResults, CancellationToken cancellationToken = default)
    {
        string trimmed = keyword.Trim();
        if (trimmed.Length == 0) return Array.Empty<HotelSuggestion>();

        string url = SearchUrl + Uri.EscapeDataString(trimmed);
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Referrer = new Uri(CtripHttp.HomeUrl);

        using HttpResponseMessage response = await HttpClient.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) return Array.Empty<HotelSuggestion>();

        string body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
        return Parse(body, maxResults);
    }

    private static List<HotelSuggestion> Parse(string body, int maxResults)
    {
        var results = new List<HotelSuggestion>();
        try
        {
            using JsonDocument document = JsonDocument.Parse(body);
            if (!JsonHelpers.TryGet(document.RootElement, "data", out JsonElement data) ||
                data.ValueKind != JsonValueKind.Array)
                return results;

            foreach (JsonElement item in data.EnumerateArray())
            {
                if (!string.Equals(JsonHelpers.GetString(item, "type"), "hotel", StringComparison.Ordinal))
                    continue;

                string name = JsonHelpers.GetString(item, "word");
                long hotelId = ParseId(item);
                if (name.Length == 0 || hotelId <= 0) continue;

                results.Add(new HotelSuggestion(
                    name,
                    hotelId,
                    JsonHelpers.GetString(item, "cityName")));

                if (results.Count >= maxResults) break;
            }
        }
        catch (JsonException)
        {
        }

        return results;
    }

    private static long ParseId(JsonElement item)
    {
        if (JsonHelpers.TryGet(item, "id", out JsonElement id) && id.ValueKind == JsonValueKind.Number &&
            id.TryGetInt64(out long idValue) && idValue > 0)
            return idValue;

        if (JsonHelpers.TryGet(item, "productId", out JsonElement product) && product.ValueKind == JsonValueKind.Number &&
            product.TryGetInt64(out long productValue) && productValue > 0)
            return productValue;

        return 0;
    }
}

/// <summary>一条酒店联想结果。</summary>
internal sealed record HotelSuggestion(string Name, long HotelId, string CityName)
{
    public override string ToString() => Name;
}
