using System;
using System.Collections.Generic;
using HotelPriceMonitor.Core;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace HotelPriceMonitor.Ctrip;

/// <summary>携程接口共用的 HTTP 客户端、请求头与 URL 构造（按代理节点复用连接池）。</summary>
internal static class CtripHttp
{
    public const string UserAgent =
        "Mozilla/5.0 (Linux; Android 10; K) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/134.0.0.0 Mobile Safari/537.36";

    public const string Origin = "https://m.ctrip.com";

    public const string HomeUrl = "https://m.ctrip.com/";

    private static readonly MediaTypeHeaderValue JsonMediaType = new("application/json") { CharSet = "utf-8" };
    private static readonly object PoolGate = new();
    private static readonly Dictionary<string, HttpClient> ClientPool = new(StringComparer.Ordinal);

    static CtripHttp()
    {
        ProxyPool.Changed += InvalidateClients;
        CtripSession.ContainerReplaced += InvalidateClients;
    }

    /// <summary>代理池配置变化或会话 CookieContainer 替换后清空客户端缓存，确保后续请求用新连接配置。</summary>
    public static void InvalidateClients()
    {
        lock (PoolGate)
        {
            ClientPool.Clear();
        }
    }

    private static HttpClient GetOrCreateClient(ProxyNode? node)
    {
        string key = node is null ? "" : ProxyPool.GetNodeKey(node);

        lock (PoolGate)
        {
            if (ClientPool.TryGetValue(key, out HttpClient? existing))
                return existing;

            var handler = new SocketsHttpHandler
            {
                UseCookies = true,
                CookieContainer = CtripSession.CookieContainer,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
                PooledConnectionLifetime = TimeSpan.FromMinutes(3),
                PooledConnectionIdleTimeout = TimeSpan.FromMinutes(2),
                ConnectTimeout = TimeSpan.FromSeconds(10)
            };

            if (node is not null)
            {
                handler.Proxy = node.CreateWebProxy();
                handler.UseProxy = true;
            }

            var client = new HttpClient(handler) { Timeout = Timeout.InfiniteTimeSpan };
            client.DefaultRequestHeaders.UserAgent.ParseAdd(UserAgent);
            client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
            client.DefaultRequestHeaders.AcceptLanguage.ParseAdd("zh-CN,zh;q=0.9");
            client.DefaultRequestHeaders.TryAddWithoutValidation("Origin", Origin);

            ClientPool[key] = client;
            return client;
        }
    }

    /// <summary>
    /// 执行一次携程请求；启用代理池时自动排除本轮已失败节点切换重试，并记录节点健康状态；
    /// 所有代理节点均失败时自动回退直连再试一次。
    /// </summary>
    public static async Task<T> ExecuteAsync<T>(
        TimeSpan timeout,
        Func<HttpClient, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        bool useProxyPool = ProxyPool.Enabled;
        int proxyAttempts = useProxyPool
            ? Math.Clamp(ProxyPool.AvailableNodes().Count, 1, 3)
            : 0;

        HashSet<string>? triedProxyKeys = proxyAttempts > 0 ? new HashSet<string>(StringComparer.Ordinal) : null;

        for (int i = 0; i < proxyAttempts; i++)
        {
            ProxyNode? node = ProxyPool.Acquire(triedProxyKeys);
            if (node is null) break;

            triedProxyKeys!.Add(ProxyPool.GetNodeKey(node));
            try
            {
                T result = await SendOnceAsync(node, timeout, action, cancellationToken).ConfigureAwait(false);
                ProxyPool.ReportSuccess(node);
                return result;
            }
            catch (Exception exception) when (IsRetryableTransportFailure(exception, cancellationToken))
            {
                // 每次传输层/代理超时/HTTP 非 2xx 失败都计入健康状态，确保单节点也能正常触发冷却。
                ProxyPool.ReportFailure(node);
            }
        }

        // 未启用代理、无可用节点，或所有尝试过的代理节点都失败时：直连执行一次，并保留直连的真实异常。
        return await SendOnceAsync(node: null, timeout, action, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<T> SendOnceAsync<T>(
        ProxyNode? node,
        TimeSpan timeout,
        Func<HttpClient, CancellationToken, Task<T>> action,
        CancellationToken cancellationToken)
    {
        HttpClient client = GetOrCreateClient(node);
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(timeout);

        return await action(client, timeoutCts.Token).ConfigureAwait(false);
    }

    private static bool IsRetryableTransportFailure(Exception exception, CancellationToken callerToken)
    {
        if (callerToken.IsCancellationRequested)
            return false;

        return exception is HttpRequestException or IOException or TimeoutException or OperationCanceledException;
    }

    /// <summary>按携程接口习惯拼接带 _fxpcqlniredt 与 x-traceID 的地址。</summary>
    public static string BuildTraceUrl(string endpoint, string guid) =>
        $"{endpoint}?_fxpcqlniredt={Uri.EscapeDataString(guid)}&x-traceID={Uri.EscapeDataString(GenerateTraceId(guid))}";

    public static string GenerateTraceId(string guid) =>
        $"{guid}-{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}-{RandomNumberGenerator.GetInt32(1_000_000, 10_000_000)}";

    /// <summary>构造零额外字符串分配的 UTF-8 JSON POST 请求（含 Referer）。</summary>
    public static HttpRequestMessage CreateJsonRequest(string url, ReadOnlyMemory<byte> utf8Body, string referrer)
    {
        var content = new ReadOnlyMemoryContent(utf8Body);
        content.Headers.ContentType = JsonMediaType;

        var request = new HttpRequestMessage(HttpMethod.Post, url)
        {
            Content = content
        };

        if (Uri.TryCreate(referrer, UriKind.Absolute, out Uri? referrerUri))
            request.Headers.Referrer = referrerUri;

        return request;
    }

    /// <summary>直接读取 UTF-8 响应字节并写入不含响应正文的统一日志；在非 2xx 时抛出。</summary>
    public static async Task<byte[]> ReadBytesAsync(
        HttpResponseMessage response, string tag, string detail, CancellationToken cancellationToken)
    {
        byte[] bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken).ConfigureAwait(false);
        string status = $"HTTP {(int)response.StatusCode} {response.StatusCode}";
        Logger.Info($"[{tag}] {status}; {detail}; responseBytes={bytes.Length}");
        if (!response.IsSuccessStatusCode)
            Logger.Warn($"[{tag}] request failed; {status}; {detail}");

        // Never persist the response body: it may contain account, cookie, or profile data.
        response.EnsureSuccessStatusCode();
        return bytes;
    }
}
