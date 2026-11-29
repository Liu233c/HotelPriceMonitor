using ctripHotelMonitor.Core;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ctripHotelMonitor.Ctrip;

/// <summary>已保存的携程账号摘要（供账号管理页与左下角快捷切号菜单展示）。</summary>
internal sealed record SavedAccountInfo(
    string Id,
    string Nickname,
    string AvatarUrl,
    string Level,
    int CookieCount,
    bool IsActive);

internal static partial class CtripSession
{
    private static readonly object StoreGate = new();
    private static CookieContainer _cookieContainer = new();

    private static readonly string LegacySessionFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ctripHotelMonitor", "ctrip-session.dat");
    private static readonly string AccountsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ctripHotelMonitor", "ctrip-accounts.dat");
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ctripHotelMonitor.CookieStore.v1");

    private sealed record StoredCookie(string Name, string Value, string Path, DateTime Expires, bool Secure, bool HttpOnly);

    private sealed class StoredAccount
    {
        public string Id { get; set; } = "";
        public string Nickname { get; set; } = "";
        public string AvatarUrl { get; set; } = "";
        public string Level { get; set; } = "";
        public List<StoredCookie> Cookies { get; set; } = new();
    }

    private sealed class StoredAccountStore
    {
        public string ActiveAccountId { get; set; } = "";
        public List<StoredAccount> Accounts { get; set; } = new();
    }

    private static List<StoredAccount> _accounts = new();
    private static string _activeAccountId = "";

    public static CookieContainer CookieContainer => _cookieContainer;
    public static int RestoredCookieCount { get; private set; }

    /// <summary>当前活跃账号 ID；未登录时为空。</summary>
    public static string ActiveAccountId => _activeAccountId;

    /// <summary>启动加载本地会话时是否检测到登录票据 cticket 已过期。</summary>
    public static bool ExpiredOnLoad { get; private set; }

    /// <summary>退出登录且不再有可用活跃账号时触发。</summary>
    public static event EventHandler? SessionCleared;

    /// <summary>登录态 Cookie 发生变化（登录 / 切换账号）时触发，供各页面刷新账号显示。</summary>
    public static event EventHandler? SessionChanged;

    /// <summary>已保存账号列表、资料或选中项变化时触发，供账号管理页与快捷菜单刷新。</summary>
    public static event EventHandler? AccountsChanged;

    /// <summary>CookieContainer 实例被替换时触发，供 HTTP 连接池刷新容器引用。</summary>
    internal static event Action? ContainerReplaced;

    private static string _authSignature = "";

    /// <summary>当前已加载会话的登录态 Cookie 签名（仅比较 Name=Value，忽略过期时间滑动刷新）。</summary>
    public static string CurrentAuthSignature => _authSignature;

    /// <summary>获取所有已保存账号的只读快照。</summary>
    public static IReadOnlyList<SavedAccountInfo> GetSavedAccounts()
    {
        lock (StoreGate)
        {
            var list = new List<SavedAccountInfo>(_accounts.Count);
            foreach (StoredAccount account in _accounts)
            {
                int validCount = account.Cookies.Count(item => item.Expires == DateTime.MinValue || item.Expires > DateTime.UtcNow);
                list.Add(new SavedAccountInfo(
                    account.Id,
                    account.Nickname,
                    account.AvatarUrl,
                    account.Level,
                    validCount,
                    string.Equals(account.Id, _activeAccountId, StringComparison.Ordinal)));
            }
            return list;
        }
    }

    /// <summary>获取当前活跃账号摘要；无活跃账号时返回 null。</summary>
    public static SavedAccountInfo? GetActiveAccount()
    {
        lock (StoreGate)
        {
            StoredAccount? active = _accounts.FirstOrDefault(a => string.Equals(a.Id, _activeAccountId, StringComparison.Ordinal));
            if (active is null) return null;

            int validCount = active.Cookies.Count(item => item.Expires == DateTime.MinValue || item.Expires > DateTime.UtcNow);
            return new SavedAccountInfo(active.Id, active.Nickname, active.AvatarUrl, active.Level, validCount, true);
        }
    }

    public static void RestoreToWebView(CoreWebView2 coreWebView)
    {
        foreach (Cookie cookie in _cookieContainer.GetCookies(CookieUri))
        {
            try
            {
                var webCookie = coreWebView.CookieManager.CreateCookie(
                    cookie.Name, cookie.Value, ".ctrip.com", NormalizePath(cookie.Path));
                webCookie.IsHttpOnly = cookie.HttpOnly;
                webCookie.IsSecure = cookie.Secure;
                if (cookie.Expires != DateTime.MinValue)
                    webCookie.Expires = new DateTimeOffset(DateTime.SpecifyKind(cookie.Expires, DateTimeKind.Utc)).ToUnixTimeSeconds();
                coreWebView.CookieManager.AddOrUpdateCookie(webCookie);
            }
            catch (ArgumentException) { }
        }
    }

    /// <summary>
    /// 用 WebView2 同步到的 Cookie 更新当前账号；当 <paramref name="createNewSlot"/> 为 true 时
    /// （添加新账号流程中检测到新的登录票据），自动保存为新账号（若与已有账号同用户则更新原槽位）并切为当前活跃账号。
    /// </summary>
    public static bool ReplaceCookies(IEnumerable<Cookie> cookies, bool createNewSlot = false)
    {
        List<Cookie> cookieList = cookies.ToList();
        var target = CookieUri;
        var stored = new List<StoredCookie>(cookieList.Count);
        var normalizedCookies = new List<Cookie>(cookieList.Count);

        foreach (Cookie cookie in cookieList)
        {
            try
            {
                var normalized = new Cookie(cookie.Name, cookie.Value, NormalizePath(cookie.Path), target.Host)
                {
                    Secure = cookie.Secure,
                    HttpOnly = cookie.HttpOnly,
                    Expires = cookie.Expires
                };
                normalizedCookies.Add(normalized);
                stored.Add(new StoredCookie(normalized.Name, normalized.Value, normalized.Path, normalized.Expires, normalized.Secure, normalized.HttpOnly));
            }
            catch (CookieException) { }
        }

        bool hasAuthTicket = normalizedCookies.Any(c =>
            string.Equals(c.Name, "cticket", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(c.Value));

        bool saved;
        bool shouldFireSessionChanged = false;
        bool shouldFireAccountsChanged = false;

        lock (StoreGate)
        {
            StoredAccount? targetAccount = null;
            if (createNewSlot)
            {
                if (!hasAuthTicket)
                    return false;

                targetAccount = FindMatchingAccountLocked(normalizedCookies);
                if (targetAccount is null)
                {
                    targetAccount = new StoredAccount { Id = Guid.NewGuid().ToString("N") };
                    _accounts.Add(targetAccount);
                }

                targetAccount.Cookies = stored;
                _activeAccountId = targetAccount.Id;
                shouldFireAccountsChanged = true;
            }
            else
            {
                targetAccount = _accounts.FirstOrDefault(a => string.Equals(a.Id, _activeAccountId, StringComparison.Ordinal));
                if (targetAccount is null && hasAuthTicket)
                {
                    targetAccount = FindMatchingAccountLocked(normalizedCookies);
                    if (targetAccount is null)
                    {
                        targetAccount = new StoredAccount { Id = Guid.NewGuid().ToString("N") };
                        _accounts.Add(targetAccount);
                    }
                    _activeAccountId = targetAccount.Id;
                    shouldFireAccountsChanged = true;
                }

                if (targetAccount is not null)
                    targetAccount.Cookies = stored;
            }

            ResetContainer();
            foreach (Cookie normalized in normalizedCookies)
            {
                try { _cookieContainer.Add(target, normalized); }
                catch (CookieException) { }
            }

            RestoredCookieCount = stored.Count;
            saved = PersistAccountsLocked();
            if (IsSignedIn)
                ExpiredOnLoad = false;

            string authSignature = BuildAuthSignature(normalizedCookies);
            if (saved && stored.Count > 0 && (createNewSlot || authSignature != _authSignature))
            {
                _authSignature = authSignature;
                CtripProfileService.Reset();
                shouldFireSessionChanged = true;
            }
        }

        if (shouldFireAccountsChanged)
            AccountsChanged?.Invoke(null, EventArgs.Empty);
        if (shouldFireSessionChanged)
            SessionChanged?.Invoke(null, EventArgs.Empty);

        return saved;
    }

    /// <summary>切换到已保存的指定账号；切换成功返回 true。</summary>
    public static bool SwitchAccount(string accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return false;

        lock (StoreGate)
        {
            if (string.Equals(_activeAccountId, accountId, StringComparison.Ordinal))
                return false;

            StoredAccount? targetAccount = _accounts.FirstOrDefault(a => string.Equals(a.Id, accountId, StringComparison.Ordinal));
            if (targetAccount is null)
                return false;

            _activeAccountId = targetAccount.Id;
            LoadAccountIntoContainerLocked(targetAccount);
            PersistAccountsLocked();
            CtripProfileService.Reset();
        }

        AccountsChanged?.Invoke(null, EventArgs.Empty);
        SessionChanged?.Invoke(null, EventArgs.Empty);
        return true;
    }

    /// <summary>移除指定账号；若移除的是当前活跃账号，有其余账号时自动切到下一个，无剩余账号时回到未登录态。</summary>
    public static bool RemoveAccount(string accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId)) return false;

        bool switchedToAnother = false;
        bool clearedAll = false;

        lock (StoreGate)
        {
            int idx = _accounts.FindIndex(a => string.Equals(a.Id, accountId, StringComparison.Ordinal));
            if (idx < 0) return false;

            bool wasActive = string.Equals(_accounts[idx].Id, _activeAccountId, StringComparison.Ordinal);
            _accounts.RemoveAt(idx);

            if (wasActive)
            {
                if (_accounts.Count > 0)
                {
                    StoredAccount next = _accounts[0];
                    _activeAccountId = next.Id;
                    LoadAccountIntoContainerLocked(next);
                    CtripProfileService.Reset();
                    switchedToAnother = true;
                }
                else
                {
                    _activeAccountId = "";
                    ResetContainer();
                    RestoredCookieCount = 0;
                    _authSignature = "";
                    ExpiredOnLoad = false;
                    CtripProfileService.Reset();
                    clearedAll = true;
                }
            }

            PersistAccountsLocked();
        }

        AccountsChanged?.Invoke(null, EventArgs.Empty);
        if (switchedToAnother)
            SessionChanged?.Invoke(null, EventArgs.Empty);
        else if (clearedAll)
            SessionCleared?.Invoke(null, EventArgs.Empty);

        return true;
    }

    /// <summary>将刚拉取到的昵称、头像与会员等级回写到当前活跃账号缓存中，供列表与快捷菜单即时展示。</summary>
    public static void UpdateActiveAccountProfile(CtripUserProfile profile)
    {
        bool changed = false;
        lock (StoreGate)
        {
            StoredAccount? active = _accounts.FirstOrDefault(a => string.Equals(a.Id, _activeAccountId, StringComparison.Ordinal));
            if (active is null) return;

            if (!string.Equals(active.Nickname, profile.Nickname, StringComparison.Ordinal) ||
                !string.Equals(active.AvatarUrl, profile.AvatarUrl, StringComparison.Ordinal) ||
                !string.Equals(active.Level, profile.Level, StringComparison.Ordinal))
            {
                active.Nickname = profile.Nickname;
                active.AvatarUrl = profile.AvatarUrl;
                active.Level = profile.Level;
                PersistAccountsLocked();
                changed = true;
            }
        }

        if (changed)
            AccountsChanged?.Invoke(null, EventArgs.Empty);
    }

    private static StoredAccount? FindMatchingAccountLocked(List<Cookie> cookies)
    {
        string? uid = cookies.FirstOrDefault(c =>
            string.Equals(c.Name, "login_uid", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(c.Value))?.Value;
        string? ticket = cookies.FirstOrDefault(c =>
            string.Equals(c.Name, "cticket", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(c.Value))?.Value;

        foreach (StoredAccount account in _accounts)
        {
            if (!string.IsNullOrWhiteSpace(uid) &&
                account.Cookies.Any(c => string.Equals(c.Name, "login_uid", StringComparison.OrdinalIgnoreCase) &&
                                         string.Equals(c.Value, uid, StringComparison.Ordinal)))
            {
                return account;
            }

            if (!string.IsNullOrWhiteSpace(ticket) &&
                account.Cookies.Any(c => string.Equals(c.Name, "cticket", StringComparison.OrdinalIgnoreCase) &&
                                         string.Equals(c.Value, ticket, StringComparison.Ordinal)))
            {
                return account;
            }
        }

        return null;
    }

    private static void LoadAccountIntoContainerLocked(StoredAccount account)
    {
        ResetContainer();
        var target = CookieUri;
        var loadedCookies = new List<Cookie>(account.Cookies.Count);
        bool sawExpiredAuthTicket = false;

        foreach (StoredCookie item in account.Cookies)
        {
            if (item.Expires != DateTime.MinValue && item.Expires <= DateTime.UtcNow)
            {
                if (string.Equals(item.Name, "cticket", StringComparison.OrdinalIgnoreCase))
                    sawExpiredAuthTicket = true;
                continue;
            }

            try
            {
                Cookie cookie = new(item.Name, item.Value, NormalizePath(item.Path), target.Host)
                {
                    Expires = item.Expires,
                    Secure = item.Secure,
                    HttpOnly = item.HttpOnly
                };
                _cookieContainer.Add(target, cookie);
                loadedCookies.Add(cookie);
            }
            catch (CookieException) { }
        }

        RestoredCookieCount = loadedCookies.Count;
        _authSignature = BuildAuthSignature(loadedCookies);
        ExpiredOnLoad = sawExpiredAuthTicket && !IsSignedIn;
    }

    /// <summary>CookieContainer 不提供清空 API，只能替换实例。</summary>
    private static void ResetContainer()
    {
        _cookieContainer = new CookieContainer();
        ContainerReplaced?.Invoke();
    }

    private static string NormalizePath(string? path) => string.IsNullOrEmpty(path) ? "/" : path;

    /// <summary>读取本地多账号会话（不存在时自动从旧版单账号 ctrip-session.dat 无损迁移）；按设置识别加密或明文。</summary>
    public static void Load()
    {
        lock (StoreGate)
        {
            try
            {
                if (File.Exists(AccountsFile))
                {
                    byte[] raw = File.ReadAllBytes(AccountsFile);
                    ReadOnlySpan<byte> payload = StripUtf8Bom(raw);
                    bool isPlainText = payload.Length > 0 && (payload[0] == (byte)'{' || payload[0] == (byte)'[');
                    StoredAccountStore? store = isPlainText ? TryDeserializeStore(payload) : TryUnprotectStore(raw);
                    if (store is not null)
                    {
                        _accounts = store.Accounts ?? new List<StoredAccount>();
                        foreach (StoredAccount acc in _accounts)
                        {
                            if (string.IsNullOrWhiteSpace(acc.Id))
                                acc.Id = Guid.NewGuid().ToString("N");
                            acc.Cookies ??= new List<StoredCookie>();
                        }

                        StoredAccount? active = _accounts.FirstOrDefault(a => string.Equals(a.Id, store.ActiveAccountId, StringComparison.Ordinal))
                                                ?? _accounts.FirstOrDefault();
                        _activeAccountId = active?.Id ?? "";
                        if (active is not null)
                            LoadAccountIntoContainerLocked(active);
                        else
                        {
                            ResetContainer();
                            RestoredCookieCount = 0;
                            _authSignature = "";
                            ExpiredOnLoad = false;
                        }

                        if (isPlainText != !AppSettings.EncryptCookies)
                            PersistAccountsLocked();
                        return;
                    }
                }

                // 兼容旧版单账号文件：自动迁移为多账号存储中的首个账号。
                if (!File.Exists(LegacySessionFile)) return;

                byte[] legacyRaw = File.ReadAllBytes(LegacySessionFile);
                ReadOnlySpan<byte> legacyPayload = StripUtf8Bom(legacyRaw);
                bool legacyPlain = legacyPayload.Length > 0 && (legacyPayload[0] == (byte)'[' || legacyPayload[0] == (byte)'{');
                List<StoredCookie>? legacyStored = legacyPlain ? TryDeserializeLegacy(legacyPayload) : TryUnprotectLegacy(legacyRaw);
                if (legacyStored is null || legacyStored.Count == 0) return;

                var migrated = new StoredAccount
                {
                    Id = Guid.NewGuid().ToString("N"),
                    Cookies = legacyStored
                };
                _accounts = new List<StoredAccount> { migrated };
                _activeAccountId = migrated.Id;
                LoadAccountIntoContainerLocked(migrated);
                PersistAccountsLocked();
            }
            catch
            {
                _accounts = new List<StoredAccount>();
                _activeAccountId = "";
                ResetContainer();
                RestoredCookieCount = 0;
                _authSignature = "";
                ExpiredOnLoad = false;
            }
        }
    }

    private static ReadOnlySpan<byte> StripUtf8Bom(byte[] data) =>
        data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF
            ? data.AsSpan(3)
            : data.AsSpan();

    private static StoredAccountStore? TryDeserializeStore(ReadOnlySpan<byte> data)
    {
        try { return JsonSerializer.Deserialize(data, CtripSessionJsonContext.Default.StoredAccountStore); }
        catch (Exception) { return null; }
    }

    private static StoredAccountStore? TryUnprotectStore(byte[] data)
    {
        try { return JsonSerializer.Deserialize(Unprotect(data), CtripSessionJsonContext.Default.StoredAccountStore); }
        catch (Exception) { return null; }
    }

    private static List<StoredCookie>? TryDeserializeLegacy(ReadOnlySpan<byte> data)
    {
        try { return JsonSerializer.Deserialize(data, CtripSessionJsonContext.Default.ListStoredCookie); }
        catch (Exception) { return null; }
    }

    private static List<StoredCookie>? TryUnprotectLegacy(byte[] data)
    {
        try { return JsonSerializer.Deserialize(Unprotect(data), CtripSessionJsonContext.Default.ListStoredCookie); }
        catch (Exception) { return null; }
    }

    /// <summary>退出当前活跃账号；若还有其他已保存账号则自动切到下一个，否则彻底清空会话。</summary>
    public static void Clear()
    {
        string activeId = _activeAccountId;
        if (activeId.Length > 0 && RemoveAccount(activeId))
            return;

        lock (StoreGate)
        {
            _accounts.Clear();
            _activeAccountId = "";
            ResetContainer();
            RestoredCookieCount = 0;
            _authSignature = "";
            ExpiredOnLoad = false;
            CtripProfileService.Reset();
            try { if (File.Exists(AccountsFile)) File.Delete(AccountsFile); } catch { }
            try { if (File.Exists(LegacySessionFile)) File.Delete(LegacySessionFile); } catch { }
        }

        AccountsChanged?.Invoke(null, EventArgs.Empty);
        SessionCleared?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>携程移动站首页（Cookie 归属域）。</summary>
    public const string CookieUrl = "https://m.ctrip.com/";

    public static readonly Uri CookieUri = new(CookieUrl);

    /// <summary>会话 Cookie（Expires 为 0）视为有效；其余按过期时间判断。</summary>
    public static bool IsCookieExpired(CoreWebView2Cookie cookie) =>
        cookie.Expires > 0 && DateTimeOffset.FromUnixTimeSeconds((long)cookie.Expires) <= DateTimeOffset.UtcNow;

    /// <summary>WebView2 Cookie 转 System.Net.Cookie。</summary>
    public static Cookie ToNetCookie(CoreWebView2Cookie webCookie) =>
        new(webCookie.Name, webCookie.Value, NormalizePath(webCookie.Path))
        {
            Expires = webCookie.Expires > 0
                ? DateTimeOffset.FromUnixTimeSeconds((long)webCookie.Expires).UtcDateTime
                : DateTime.MinValue,
            Secure = webCookie.IsSecure,
            HttpOnly = webCookie.IsHttpOnly
        };

    /// <summary>是否处于登录状态（以携程登录票据 cticket 是否存在为准）。</summary>
    public static bool IsSignedIn
    {
        get
        {
            try { return _cookieContainer.GetCookies(CookieUri)["cticket"] is not null; }
            catch (Exception) { return false; }
        }
    }

    /// <summary>登录态相关 Cookie 的名称特征（携程用 cticket / uid / GUID 等标识登录）。</summary>
    [System.Text.RegularExpressions.GeneratedRegex("ticket|login|uid|guid|token|auth", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex AuthCookieRegex();

    /// <summary>仅登录态 Cookie 的键值签名（忽略 Expires 滑动续期），用于判断账号/登录票据是否真正变化。</summary>
    public static string BuildAuthSignature(IEnumerable<Cookie> cookies) =>
        string.Join("\n", cookies
            .Where(cookie => AuthCookieRegex().IsMatch(cookie.Name))
            .OrderBy(cookie => cookie.Name, StringComparer.Ordinal)
            .ThenBy(cookie => cookie.Value, StringComparer.Ordinal)
            .Select(cookie => $"{cookie.Name}={cookie.Value}")
            .Distinct(StringComparer.Ordinal));

    /// <summary>用于判断 Cookie 是否发生变化的稳定签名。</summary>
    public static string BuildCookieSignature(IEnumerable<Cookie> cookies) =>
        string.Join("\n", cookies
            .OrderBy(cookie => cookie.Name, StringComparer.Ordinal)
            .ThenBy(cookie => cookie.Path, StringComparer.Ordinal)
            .Select(cookie => $"{cookie.Name}={cookie.Value};{cookie.Path};{cookie.Expires:O}"));

    /// <summary>按当前“Cookie 加密”设置重写本地多账号会话文件（切换开关后调用）。</summary>
    public static bool Repersist()
    {
        lock (StoreGate)
        {
            bool saved = PersistAccountsLocked();
            if (saved)
            {
                try { if (File.Exists(LegacySessionFile)) File.Delete(LegacySessionFile); } catch { }
            }
            return saved;
        }
    }

    private static bool PersistAccountsLocked()
    {
        try
        {
            if (_accounts.Count == 0)
            {
                try { if (File.Exists(AccountsFile)) File.Delete(AccountsFile); } catch { }
                try { if (File.Exists(LegacySessionFile)) File.Delete(LegacySessionFile); } catch { }
                return true;
            }

            var store = new StoredAccountStore
            {
                ActiveAccountId = _activeAccountId,
                Accounts = _accounts
            };
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(store, CtripSessionJsonContext.Default.StoredAccountStore);
            if (AppSettings.EncryptCookies)
                payload = DpapiHelper.Protect(payload, Entropy);

            bool ok = LocalJsonFile.WriteBytes(AccountsFile, payload);
            if (ok)
            {
                try { if (File.Exists(LegacySessionFile)) File.Delete(LegacySessionFile); } catch { }
            }
            return ok;
        }
        catch { return false; }
    }

    [JsonSerializable(typeof(StoredAccountStore))]
    [JsonSerializable(typeof(List<StoredCookie>))]
    private partial class CtripSessionJsonContext : JsonSerializerContext { }

    private static byte[] Unprotect(byte[] data) => DpapiHelper.Unprotect(data, Entropy);
}
