using ctripHotelMonitor.Core;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ctripHotelMonitor.Ctrip;

internal static partial class CtripSession
{
    private static CookieContainer _cookieContainer = new();
    private static readonly string SessionFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ctripHotelMonitor", "ctrip-session.dat");
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ctripHotelMonitor.CookieStore.v1");
    private sealed record StoredCookie(string Name, string Value, string Path, DateTime Expires, bool Secure, bool HttpOnly);

    public static CookieContainer CookieContainer => _cookieContainer;
    public static int RestoredCookieCount { get; private set; }

    /// <summary>退出登录（清空会话）时触发。</summary>
    public static event EventHandler? SessionCleared;

    /// <summary>登录态 Cookie 发生变化（登录 / 切换账号）时触发，供各页面刷新账号显示。</summary>
    public static event EventHandler? SessionChanged;

    private static string _authSignature = "";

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

    public static bool ReplaceCookies(IEnumerable<Cookie> cookies)
    {
        ResetContainer();
        var target = CookieUri;
        var stored = new List<StoredCookie>();
        foreach (Cookie cookie in cookies)
        {
            try
            {
                var normalized = new Cookie(cookie.Name, cookie.Value, NormalizePath(cookie.Path), target.Host)
                {
                    Secure = cookie.Secure,
                    HttpOnly = cookie.HttpOnly,
                    Expires = cookie.Expires
                };
                _cookieContainer.Add(target, normalized);
                stored.Add(new StoredCookie(normalized.Name, normalized.Value, normalized.Path, normalized.Expires, normalized.Secure, normalized.HttpOnly));
            }
            catch (CookieException) { }
        }

        RestoredCookieCount = stored.Count;
        bool saved = Persist(stored);

        string authSignature = BuildAuthSignature(cookies);
        if (saved && stored.Count > 0 && authSignature != _authSignature)
        {
            _authSignature = authSignature;
            SessionChanged?.Invoke(null, EventArgs.Empty);
        }

        return saved;
    }

    /// <summary>CookieContainer 不提供清空 API，只能替换实例。</summary>
    private static void ResetContainer() => _cookieContainer = new CookieContainer();

    private static string NormalizePath(string? path) => string.IsNullOrEmpty(path) ? "/" : path;

    /// <summary>读取本地会话 Cookie：按设置识别加密或明文，格式不一致时按设置重写。</summary>
    public static void Load()
    {
        try
        {
            if (!File.Exists(SessionFile)) return;

            byte[] raw = File.ReadAllBytes(SessionFile);
            bool isPlainText = raw.Length > 0 && (raw[0] == (byte)'[' || raw[0] == (byte)'{');

            List<StoredCookie>? stored = isPlainText ? TryDeserialize(raw) : TryUnprotect(raw);
            if (stored is null) return;

            if (isPlainText != !AppSettings.EncryptCookies) Persist(stored);

            ResetContainer();
            var target = CookieUri;
            foreach (var item in stored)
            {
                if (item.Expires != DateTime.MinValue && item.Expires <= DateTime.UtcNow) continue;
                try
                {
                    Cookie cookie = new(item.Name, item.Value, NormalizePath(item.Path), target.Host)
                    {
                        Expires = item.Expires,
                        Secure = item.Secure,
                        HttpOnly = item.HttpOnly
                    };
                    _cookieContainer.Add(target, cookie);
                }
                catch (CookieException) { }
            }

            RestoredCookieCount = stored.Count(item => item.Expires == DateTime.MinValue || item.Expires > DateTime.UtcNow);
        }
        catch
        {
            ResetContainer();
            RestoredCookieCount = 0;
        }
    }

    private static List<StoredCookie>? TryDeserialize(byte[] data)
    {
        try { return JsonSerializer.Deserialize(data, CtripSessionJsonContext.Default.ListStoredCookie); }
        catch (Exception) { return null; }
    }

    private static List<StoredCookie>? TryUnprotect(byte[] data)
    {
        try { return JsonSerializer.Deserialize(Unprotect(data), CtripSessionJsonContext.Default.ListStoredCookie); }
        catch (Exception) { return null; }
    }

    public static void Clear()
    {
        ResetContainer();
        RestoredCookieCount = 0;
        _authSignature = "";
        try { if (File.Exists(SessionFile)) File.Delete(SessionFile); } catch { }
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
    public static readonly System.Text.RegularExpressions.Regex AuthCookiePattern =
        new("ticket|login|uid|guid|token|auth", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>仅登录态 Cookie 的签名，用于判断是否需要刷新账号信息。</summary>
    public static string BuildAuthSignature(IEnumerable<Cookie> cookies) =>
        BuildCookieSignature(cookies.Where(cookie => AuthCookiePattern.IsMatch(cookie.Name)));

    /// <summary>用于判断 Cookie 是否发生变化的稳定签名。</summary>
    public static string BuildCookieSignature(IEnumerable<Cookie> cookies) =>
        string.Join("\n", cookies
            .OrderBy(cookie => cookie.Name, StringComparer.Ordinal)
            .ThenBy(cookie => cookie.Path, StringComparer.Ordinal)
            .Select(cookie => $"{cookie.Name}={cookie.Value};{cookie.Path};{cookie.Expires:O}"));

    /// <summary>按当前“Cookie 加密”设置重写本地会话文件（切换开关后调用）。</summary>
    public static bool Repersist()
    {
        var target = CookieUri;
        var stored = new List<StoredCookie>();
        foreach (Cookie cookie in _cookieContainer.GetCookies(target))
            stored.Add(new StoredCookie(cookie.Name, cookie.Value, NormalizePath(cookie.Path), cookie.Expires, cookie.Secure, cookie.HttpOnly));

        return Persist(stored);
    }

    private static bool Persist(List<StoredCookie> cookies)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(SessionFile)!);
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(cookies, CtripSessionJsonContext.Default.ListStoredCookie);
            if (AppSettings.EncryptCookies)
                payload = Transform(payload, protect: true);

            var temp = SessionFile + ".tmp";
            File.WriteAllBytes(temp, payload);
            File.Move(temp, SessionFile, overwrite: true);
            return true;
        }
        catch { return false; }
    }

    [JsonSerializable(typeof(List<StoredCookie>))]
    private partial class CtripSessionJsonContext : JsonSerializerContext { }

    private static byte[] Unprotect(byte[] data) => Transform(data, protect: false);

    private static byte[] Transform(byte[] data, bool protect) => Transform(data, protect, Entropy);

    private static byte[] Transform(byte[] data, bool protect, byte[] entropyValue)
    {
        var input = new DataBlob(data);
        var entropy = new DataBlob(entropyValue);
        try
        {
            DATA_BLOB output;
            bool success;
            if (protect) success = CryptProtectData(ref input.Blob, null, ref entropy.Blob, IntPtr.Zero, IntPtr.Zero, 1, out output);
            else success = CryptUnprotectData(ref input.Blob, IntPtr.Zero, ref entropy.Blob, IntPtr.Zero, IntPtr.Zero, 1, out output);
            if (!success) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, result.Length);
                return result;
            }
            finally { LocalFree(output.pbData); }
        }
        finally { input.Dispose(); entropy.Dispose(); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB { public int cbData; public IntPtr pbData; }

    private sealed class DataBlob : IDisposable
    {
        public DATA_BLOB Blob;
        public DataBlob(byte[] value)
        {
            Blob.cbData = value.Length;
            Blob.pbData = Marshal.AllocHGlobal(value.Length);
            Marshal.Copy(value, 0, Blob.pbData, value.Length);
        }
        public void Dispose() { if (Blob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(Blob.pbData); }
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(ref DATA_BLOB input, string? description, ref DATA_BLOB entropy, IntPtr reserved, IntPtr prompt, uint flags, out DATA_BLOB output);

    [DllImport("crypt32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(ref DATA_BLOB input, IntPtr description, ref DATA_BLOB entropy, IntPtr reserved, IntPtr prompt, uint flags, out DATA_BLOB output);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
