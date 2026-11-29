using HotelPriceMonitor.Core;
using System;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace HotelPriceMonitor.Ctrip;

/// <summary>携程账号资料查询客户端（共享 HttpClient 与 Cookie 容器）。</summary>
internal static class CtripProfileClient
{
    private const string UsersUrl = "https://m.ctrip.com/restapi/soa2/11838/selectUsersInfo.json";
    private const string LevelUrl = "https://m.ctrip.com/restapi/soa2/10258/GetUserLevelInfo.json";
    private const string AccountsReferrer = "https://m.ctrip.com/webapp/h5myinfo/accounts";
    private static readonly ReadOnlyMemory<byte> EmptyObjectBody = Encoding.UTF8.GetBytes("{}");
    private static readonly ReadOnlyMemory<byte> UserRequestBody = Encoding.UTF8.GetBytes(
        "{\"parameterList\":[{\"Key\":\"BizType\",\"Value\":\"BASE\"}],\"queryConditionList\":[{\"Key\":\"NeedBindInfo\",\"Value\":\"1\"},{\"Key\":\"self\",\"Value\":\"1\"}]}");

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public static async Task<CtripUserProfile?> GetProfileAsync(CancellationToken cancellationToken = default)
    {
        string? guid = CtripSession.CookieContainer.GetCookies(CtripSession.CookieUri)["GUID"]?.Value;
        if (string.IsNullOrWhiteSpace(guid))
            throw new InvalidOperationException(AppLanguage.Get("Account.MissingGuid"));

        Task<JsonDocument> levelTask = PostAsync(LevelUrl, EmptyObjectBody, guid!, cancellationToken);
        Task<JsonDocument> userTask = PostAsync(UsersUrl, UserRequestBody, guid!, cancellationToken);
        JsonDocument[] responses = await Task.WhenAll(levelTask, userTask).ConfigureAwait(false);

        using JsonDocument levelDocument = responses[0];
        using JsonDocument userDocument = responses[1];

        string levelName = JsonHelpers.TryGet(levelDocument.RootElement, "LevelInfoItems", out JsonElement levels) &&
                           levels.ValueKind == JsonValueKind.Array && levels.GetArrayLength() > 0
            ? JsonHelpers.GetString(levels[0], "CurLevelName")
            : "";
        if (levelName.Length == 0) return null;

        if (!JsonHelpers.TryGet(userDocument.RootElement, "userInfos", out JsonElement users) ||
            users.ValueKind != JsonValueKind.Array || users.GetArrayLength() == 0)
            return null;

        JsonElement user = users[0];
        return new CtripUserProfile(GetNickname(user), GetAvatarUrl(user), levelName);
    }

    private static string GetNickname(JsonElement user)
    {
        if (JsonHelpers.TryGet(user, "multilingualUserinfoList", out JsonElement multilingual) &&
            multilingual.ValueKind == JsonValueKind.Array && multilingual.GetArrayLength() > 0)
        {
            string localized = JsonHelpers.GetString(multilingual[0], "nickname");
            if (localized.Length > 0) return localized;
        }

        string nickname = JsonHelpers.GetString(user, "nickName");
        return nickname.Length > 0 ? nickname : JsonHelpers.GetString(user, "username");
    }

    private static string GetAvatarUrl(JsonElement user)
    {
        string avatarPath = JsonHelpers.GetString(user, "avatarPictureURL").TrimStart('/');
        return avatarPath.Length > 0 ? "https://dimg04.c-ctrip.com/images/" + avatarPath : "";
    }

    private static async Task<JsonDocument> PostAsync(string endpoint, ReadOnlyMemory<byte> body, string guid, CancellationToken cancellationToken)
    {
        byte[] responseBytes = await CtripHttp.ExecuteAsync(Timeout, async (client, ct) =>
        {
            // 每次重试（含切换代理节点）生成新的 x-traceID。
            string url = CtripHttp.BuildTraceUrl(endpoint, guid);
            using HttpRequestMessage request = CtripHttp.CreateJsonRequest(url, body, AccountsReferrer);
            using HttpResponseMessage response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            return await CtripHttp
                .ReadBytesAsync(response, nameof(CtripProfileClient), endpoint, ct)
                .ConfigureAwait(false);
        }, cancellationToken).ConfigureAwait(false);

        JsonDocument document = JsonDocument.Parse(responseBytes);
        if (JsonHelpers.TryGet(document.RootElement, "result", out JsonElement result) &&
            JsonHelpers.TryGetInt(result, "resultCode", out int code) && code != 0)
        {
            string error = JsonHelpers.GetString(result, "errMessage");
            document.Dispose();
            throw new InvalidOperationException(error.Length > 0 ? error : $"携程接口业务错误：{code}");
        }

        return document;
    }
}

internal sealed record CtripUserProfile(string Nickname, string AvatarUrl, string Level);

/// <summary>账号资料的进程内缓存：多个页面共用一次请求结果，失败或返回空后允许重试。</summary>
internal static class CtripProfileService
{
    private static readonly object Gate = new();
    private static Task<CtripUserProfile?>? _profileTask;

    public static Task<CtripUserProfile?> GetProfileAsync()
    {
        if (CtripSession.RestoredCookieCount == 0)
            return Task.FromResult<CtripUserProfile?>(null);

        lock (Gate)
        {
            if (_profileTask is not null)
                return _profileTask;

            Task<CtripUserProfile?>? created = null;
            created = LoadProfileAsync(() => created);
            _profileTask = created;
            return created;
        }
    }

    /// <summary>退出登录或重新登录后清空缓存。</summary>
    public static void Reset()
    {
        lock (Gate)
            _profileTask = null;
    }

    private static async Task<CtripUserProfile?> LoadProfileAsync(Func<Task<CtripUserProfile?>?> selfProvider)
    {
        try
        {
            CtripUserProfile? profile = await CtripProfileClient.GetProfileAsync().ConfigureAwait(false);
            if (profile is null)
                ClearIfCurrent(selfProvider());
            else
                CtripSession.UpdateActiveAccountProfile(profile);
            return profile;
        }
        catch
        {
            ClearIfCurrent(selfProvider());
            throw;
        }
    }

    private static void ClearIfCurrent(Task<CtripUserProfile?>? self)
    {
        lock (Gate)
        {
            if (ReferenceEquals(_profileTask, self))
                _profileTask = null;
        }
    }
}
