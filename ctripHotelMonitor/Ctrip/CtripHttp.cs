using System;
using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Ctrip;

/// <summary>携程接口共用的 HTTP 客户端、请求头与 URL 构造。</summary>
internal static class CtripHttp
{
    public const string UserAgent =
        "Mozilla/5.0 (Linux; Android 6.0; Nexus 5 Build/MRA58N) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/115.0.0.0 Mobile Safari/537.36";

    public const string Origin = "https://m.ctrip.com";

    public const string HomeUrl = "https://m.ctrip.com/";

    /// <summary>创建带携程 Cookie 容器、移动端 UA 与 JSON 请求头的客户端。</summary>
    public static HttpClient CreateClient(TimeSpan timeout)
    {
        var handler = new HttpClientHandler
        {
            UseCookies = true,
            CookieContainer = CtripSession.CookieContainer,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli
        };

        var client = new HttpClient(handler) { Timeout = timeout };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
        client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
        client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", Origin);
        return client;
    }

    /// <summary>按携程接口习惯拼接带 _fxpcqlniredt 与 x-traceID 的地址。</summary>
    public static string BuildTraceUrl(string endpoint, string guid) =>
        $"{endpoint}?_fxpcqlniredt={Uri.EscapeDataString(guid)}&x-traceID={Uri.EscapeDataString(GenerateTraceId(guid))}";

    public static string GenerateTraceId(string guid) =>
        $"{guid}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{RandomNumberGenerator.GetInt32(1_000_000, 10_000_000)}";

    /// <summary>构造 JSON POST 请求（含 Referer）。</summary>
    public static HttpRequestMessage CreateJsonRequest(string url, string body, string referrer)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };

        if (Uri.TryCreate(referrer, UriKind.Absolute, out Uri? referrerUri))
            request.Headers.Referrer = referrerUri;

        return request;
    }

    /// <summary>读取响应文本，写入调试日志，并在非 2xx 时抛出。</summary>
    public static async Task<string> ReadBodyAsync(
        HttpResponseMessage response, string tag, string detail, CancellationToken cancellationToken)
    {
        string body = await response.Content.ReadAsStringAsync(cancellationToken);
        Debug.WriteLine($"[{tag}] HTTP {(int)response.StatusCode} {response.StatusCode}; {detail}; length={body.Length}");
        Debug.WriteLine($"[{tag}] Raw response JSON: {body}");
        response.EnsureSuccessStatusCode();
        return body;
    }
}
