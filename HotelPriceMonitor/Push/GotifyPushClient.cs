using System;
using System.Buffers;
using System.Net;
using System.Net.Http;
using System.Security.Authentication;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HotelPriceMonitor.Push;

internal static class GotifyPushClient
{
    private static readonly HttpClient HttpClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    public static bool TryCreateMessageUri(string serverUrl, out Uri? messageUri)
    {
        messageUri = null;
        if (string.IsNullOrWhiteSpace(serverUrl) ||
            !Uri.TryCreate(serverUrl.Trim(), UriKind.Absolute, out Uri? baseUri) ||
            (baseUri.Scheme != Uri.UriSchemeHttp && baseUri.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(baseUri.Host) || baseUri.UserInfo.Length > 0 ||
            baseUri.Query.Length > 0 || baseUri.Fragment.Length > 0)
            return false;

        var builder = new UriBuilder(baseUri)
        {
            Path = $"{baseUri.AbsolutePath.TrimEnd('/')}/message",
            Query = "",
            Fragment = ""
        };
        messageUri = builder.Uri;
        return true;
    }

    public static async Task SendMessageAsync(
        string serverUrl,
        string token,
        string title,
        string message,
        int priority,
        CancellationToken cancellationToken = default)
    {
        if (!TryCreateMessageUri(serverUrl, out Uri? messageUri))
            throw new ArgumentException("The Gotify server URL is invalid.", nameof(serverUrl));
        if (string.IsNullOrWhiteSpace(token))
            throw new ArgumentException("The Gotify application token is required.", nameof(token));

        using var request = new HttpRequestMessage(HttpMethod.Post, messageUri);
        if (!request.Headers.TryAddWithoutValidation("X-Gotify-Key", token.Trim()))
            throw new ArgumentException("The Gotify application token is invalid.", nameof(token));
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString("message", message);
            writer.WriteString("title", title);
            writer.WriteNumber("priority", Math.Clamp(priority, 0, 10));
            writer.WriteEndObject();
        }
        request.Content = new ReadOnlyMemoryContent(buffer.WrittenMemory);
        request.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

        using HttpResponseMessage response = await HttpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new GotifyPushException(response.StatusCode);
    }

    public static string GetFailureResourceKey(Exception exception) => exception switch
    {
        GotifyPushException => "Push.GotifyHttpError",
        HttpRequestException { InnerException: AuthenticationException } => "Push.GotifyTlsError",
        HttpRequestException { InnerException: System.Security.Cryptography.CryptographicException } => "Push.GotifyTlsError",
        _ => "Push.GotifyNetworkError"
    };
}

internal sealed class GotifyPushException(HttpStatusCode statusCode)
    : Exception($"Gotify returned HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;
}
