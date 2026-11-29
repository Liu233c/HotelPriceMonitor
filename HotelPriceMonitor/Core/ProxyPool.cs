using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace HotelPriceMonitor.Core;

/// <summary>代理协议。只支持 HTTP/HTTPS 代理（HTTPS 代理同样是明文 CONNECT 隧道）。</summary>
public enum ProxyScheme
{
    Http,
    Https
}

/// <summary>代理池的取用策略。</summary>
public enum ProxyStrategy
{
    /// <summary>按顺序轮流使用。</summary>
    RoundRobin,

    /// <summary>每个请求随机挑选。</summary>
    Random,

    /// <summary>优先用第一个可用节点，失败后换下一个。</summary>
    Failover
}

/// <summary>代理节点校验结果。</summary>
public enum ProxyValidationError
{
    None,
    MissingHost,
    InvalidHost,
    MissingPort,
    InvalidPort,
    PasswordWithoutUsername,
    DuplicateNode
}

/// <summary>代理池里的一个节点。</summary>
public sealed class ProxyNode
{
    public string Name { get; set; } = "";

    public ProxyScheme Scheme { get; set; } = ProxyScheme.Http;

    public string Host { get; set; } = "";

    public int Port { get; set; }

    public string Username { get; set; } = "";

    /// <summary>DPAPI 加密后的 Base64 密码；空表示无密码。</summary>
    public string PasswordProtected { get; set; } = "";

    [JsonIgnore]
    public string Password
    {
        get => DpapiHelper.UnprotectString(PasswordProtected);
        set => PasswordProtected = DpapiHelper.ProtectString(value);
    }

    [JsonIgnore]
    public bool HasSavedPassword => !string.IsNullOrEmpty(PasswordProtected);

    [JsonIgnore]
    public bool HasAnyInput =>
        Name.Trim().Length > 0 ||
        Host.Trim().Length > 0 ||
        Port > 0 ||
        Username.Trim().Length > 0 ||
        HasSavedPassword;

    [JsonIgnore]
    public bool IsValid => Validate() == ProxyValidationError.None;

    [JsonIgnore]
    public string DisplayName
    {
        get
        {
            string name = Name.Trim();
            if (IsValid)
                return name.Length > 0 ? $"{name} · {Endpoint}" : Endpoint;

            string host = NormalizeHost(Host);
            if (name.Length > 0) return name;
            if (host.Length > 0)
                return Port is > 0 and <= 65535 ? $"{FormatHostForUri(host)}:{Port}" : host;

            return AppLanguage.Get("ProxyDialog.DraftNode");
        }
    }

    [JsonIgnore]
    public string Endpoint => $"{Scheme.ToString().ToLowerInvariant()}://{FormatHostForUri(NormalizeHost(Host))}:{Port}";

    /// <summary>
    /// 校验必填项与字段格式：
    /// 1. 主机地址必填且须为合法域名 / IPv4 / IPv6；
    /// 2. 端口必填且须在 1–65535；
    /// 3. 填写密码时必须同时填写用户名。
    /// </summary>
    public ProxyValidationError Validate(string? rawPortText = null, bool hasPendingPassword = false)
    {
        string trimmedHost = Host.Trim();
        if (trimmedHost.Length == 0)
            return ProxyValidationError.MissingHost;

        if (!IsValidHost(trimmedHost))
            return ProxyValidationError.InvalidHost;

        if (rawPortText is not null)
        {
            string trimmedPort = rawPortText.Trim();
            if (trimmedPort.Length == 0)
                return ProxyValidationError.MissingPort;

            if (!int.TryParse(trimmedPort, out int parsedPort) || parsedPort is < 1 or > 65535)
                return ProxyValidationError.InvalidPort;
        }
        else
        {
            if (Port == 0)
                return ProxyValidationError.MissingPort;

            if (Port is < 1 or > 65535)
                return ProxyValidationError.InvalidPort;
        }

        if (Username.Trim().Length == 0 && (HasSavedPassword || hasPendingPassword))
            return ProxyValidationError.PasswordWithoutUsername;

        return ProxyValidationError.None;
    }

    /// <summary>规范化主机名（去首尾空格，去掉 IPv6 外层方括号）。</summary>
    public static string NormalizeHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return "";
        string trimmed = host.Trim();
        if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
            trimmed = trimmed[1..^1].Trim();
        return trimmed;
    }

    /// <summary>校验是否为合法的域名、IPv4 或 IPv6 主机名（拒绝空格、路径、协议头或混入端口）。</summary>
    public static bool IsValidHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return false;

        string trimmed = host.Trim();
        if (trimmed.Contains("://", StringComparison.Ordinal) ||
            trimmed.IndexOfAny([' ', '\t', '\r', '\n', '/', '\\', '@', '?', '#']) >= 0)
            return false;

        string clean = NormalizeHost(trimmed);
        if (clean.Length == 0) return false;

        UriHostNameType hostType = Uri.CheckHostName(clean);
        if (hostType == UriHostNameType.IPv6)
            return true;

        // 非 IPv6 主机名中不允许出现冒号（防止把 host:port 整串误填进主机框）。
        if (clean.Contains(':'))
            return false;

        return hostType is UriHostNameType.Dns or UriHostNameType.IPv4;
    }

    /// <summary>
    /// 识别粘贴进主机框的完整代理地址（如 http://127.0.0.1:7890、127.0.0.1:7890、[::1]:7890），
    /// 自动拆分为协议、主机与端口。
    /// </summary>
    public static bool TryParseEndpoint(string? input, out ProxyScheme? scheme, out string host, out int port)
    {
        scheme = null;
        host = "";
        port = 0;

        if (string.IsNullOrWhiteSpace(input)) return false;
        string trimmed = input.Trim();

        bool hasScheme = trimmed.Contains("://", StringComparison.Ordinal);
        if (hasScheme)
        {
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out Uri? uri)) return false;
            if (uri.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
                scheme = ProxyScheme.Http;
            else if (uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
                scheme = ProxyScheme.Https;
            else
                return false;

            string parsedHost = NormalizeHost(uri.Host);
            if (!IsValidHost(parsedHost)) return false;

            host = parsedHost;
            port = uri.IsDefaultPort ? 0 : uri.Port;
            return true;
        }

        // 无协议头但包含 host:port（含 [IPv6]:port）
        int colon = trimmed.LastIndexOf(':');
        if (colon <= 0 || colon >= trimmed.Length - 1) return false;

        // 纯裸 IPv6（多个冒号且没有方括号）不当作 host:port 拆分。
        if (trimmed.IndexOf(':') != colon && !(trimmed[0] == '[' && trimmed[colon - 1] == ']'))
            return false;

        string hostPart = NormalizeHost(trimmed[..colon]);
        string portPart = trimmed[(colon + 1)..];
        if (!IsValidHost(hostPart)) return false;
        if (!int.TryParse(portPart, out int parsed) || parsed is < 1 or > 65535) return false;

        host = hostPart;
        port = parsed;
        return true;
    }

    private static string FormatHostForUri(string normalizedHost) =>
        Uri.CheckHostName(normalizedHost) == UriHostNameType.IPv6
            ? $"[{normalizedHost}]"
            : normalizedHost;

    public WebProxy CreateWebProxy()
    {
        var proxy = new WebProxy(Endpoint)
        {
            BypassProxyOnLocal = false
        };

        if (Username.Trim().Length > 0)
        {
            string password = Password;
            proxy.Credentials = new NetworkCredential(Username.Trim(), password);
        }

        return proxy;
    }

    public override string ToString() => DisplayName;
}

/// <summary>代理池配置，保存在 proxies.json。</summary>
public sealed class ProxyConfig
{
    public bool Enabled { get; set; }

    public ProxyStrategy Strategy { get; set; } = ProxyStrategy.RoundRobin;

    public List<ProxyNode> Nodes { get; set; } = new();
}

/// <summary>
/// 用户自定义代理池：负责配置读写、按策略挑选节点、记录失败冷却。
/// 只作用于携程接口请求（CtripHttp），登录用的 WebView2 仍走系统网络。
/// </summary>
internal static class ProxyPool
{
    private const int MaxFailuresBeforeCooldown = 2;
    private static readonly TimeSpan Cooldown = TimeSpan.FromMinutes(3);

    private static readonly object Gate = new();

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HotelPriceMonitor",
        "proxies.json");

    private static readonly Dictionary<string, (int Failures, DateTimeOffset Until)> Health =
        new(StringComparer.Ordinal);

    private static ProxyConfig _config = new();
    private static bool _loaded;
    private static int _cursor;

    public static event Action? Changed;

    public static ProxyConfig Config
    {
        get
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                return _config;
            }
        }
    }

    public static bool Enabled => Config.Enabled && Config.Nodes.Any(node => node.IsValid);

    /// <summary>当前策略下可用的节点快照（已过滤无效与冷却中的节点）。</summary>
    public static IReadOnlyList<ProxyNode> AvailableNodes()
    {
        lock (Gate)
        {
            EnsureLoadedLocked();
            DateTimeOffset now = DateTimeOffset.Now;
            var list = _config.Nodes
                .Where(node => node.IsValid)
                .Where(node => !Health.TryGetValue(Key(node), out var h) ||
                               h.Failures < MaxFailuresBeforeCooldown ||
                               h.Until <= now)
                .ToList();

            return list;
        }
    }

    /// <summary>取下一个要用的代理；可排除本轮已失败节点，返回 null 表示直连。</summary>
    public static ProxyNode? Acquire(IReadOnlySet<string>? excludeKeys = null)
    {
        if (!Enabled) return null;

        lock (Gate)
        {
            DateTimeOffset now = DateTimeOffset.Now;
            List<ProxyNode> usable = _config.Nodes
                .Where(node => node.IsValid)
                .Where(node => excludeKeys is null || !excludeKeys.Contains(Key(node)))
                .Where(node => !Health.TryGetValue(Key(node), out var h) ||
                               h.Failures < MaxFailuresBeforeCooldown ||
                               h.Until <= now)
                .ToList();

            if (usable.Count == 0) return null;

            switch (_config.Strategy)
            {
                case ProxyStrategy.Random:
                    return usable[Random.Shared.Next(usable.Count)];

                case ProxyStrategy.Failover:
                    return usable[0];

                default:
                    ProxyNode node = usable[_cursor % usable.Count];
                    _cursor = (_cursor + 1) % Math.Max(1, usable.Count);
                    return node;
            }
        }
    }

    public static string GetNodeKey(ProxyNode node) => Key(node);

    /// <summary>判断候选节点是否与已有列表中的有效节点重复（协议 + 主机 + 端口 + 用户名相同）。</summary>
    public static bool IsDuplicate(ProxyNode candidate, IEnumerable<ProxyNode> existing, ProxyNode? ignore = null)
    {
        if (!candidate.IsValid) return false;
        string targetKey = Key(candidate);
        return existing.Any(node =>
            !ReferenceEquals(node, ignore) &&
            node.IsValid &&
            string.Equals(Key(node), targetKey, StringComparison.Ordinal));
    }

    public static void ReportSuccess(ProxyNode? node)
    {
        if (node is null) return;
        lock (Gate)
        {
            Health[Key(node)] = (0, DateTimeOffset.MinValue);
        }
    }

    public static void ReportFailure(ProxyNode? node)
    {
        if (node is null) return;
        lock (Gate)
        {
            string key = Key(node);
            int failures = Health.TryGetValue(key, out var h) ? h.Failures + 1 : 1;
            DateTimeOffset until = failures >= MaxFailuresBeforeCooldown
                ? DateTimeOffset.Now + Cooldown
                : DateTimeOffset.MinValue;
            Health[key] = (failures, until);
        }
    }

    public static void Save(ProxyConfig config)
    {
        lock (Gate)
        {
            _config = Normalize(config);
            _loaded = true;
            SaveLocked();
        }

        Changed?.Invoke();
    }

    public static void SetEnabled(bool enabled)
    {
        lock (Gate)
        {
            EnsureLoadedLocked();
            _config.Enabled = enabled;
            SaveLocked();
        }

        Changed?.Invoke();
    }

    public static void SetStrategy(ProxyStrategy strategy)
    {
        lock (Gate)
        {
            EnsureLoadedLocked();
            _config.Strategy = strategy;
            SaveLocked();
        }

        Changed?.Invoke();
    }

    /// <summary>用指定节点发一次请求，返回 (是否成功, 耗时/错误说明)。</summary>
    public static async Task<(bool Ok, string Detail)> TestAsync(ProxyNode node, CancellationToken cancellationToken = default)
    {
        if (!node.IsValid) return (false, "地址无效");

        Stopwatch watch = Stopwatch.StartNew();
        try
        {
            using var handler = new HttpClientHandler
            {
                Proxy = node.CreateWebProxy(),
                UseProxy = true
            };
            using var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(10) };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
            using HttpResponseMessage response = await client
                .GetAsync("https://m.ctrip.com/", HttpCompletionOption.ResponseHeadersRead, cancellationToken)
                .ConfigureAwait(false);

            watch.Stop();
            return response.IsSuccessStatusCode
                ? (true, $"{watch.ElapsedMilliseconds} ms")
                : (false, $"HTTP {(int)response.StatusCode}");
        }
        catch (Exception exception)
        {
            watch.Stop();
            return (false, Short(exception.Message));
        }
    }

    private static string Key(ProxyNode node) =>
        $"{node.Scheme}|{ProxyNode.NormalizeHost(node.Host).ToLowerInvariant()}|{node.Port}|{node.Username.Trim()}";

    private static string Short(string text) =>
        text.Length <= 60 ? text.Replace('\r', ' ').Replace('\n', ' ') : text[..60];

    private static ProxyConfig Normalize(ProxyConfig config) => new()
    {
        Enabled = config.Enabled,
        Strategy = config.Strategy,
        Nodes = (config.Nodes ?? new List<ProxyNode>())
            .Select(node => new ProxyNode
            {
                Name = node.Name.Trim(),
                Scheme = node.Scheme,
                Host = ProxyNode.NormalizeHost(node.Host),
                Port = node.Port,
                Username = node.Username.Trim(),
                PasswordProtected = node.Username.Trim().Length > 0 ? node.PasswordProtected : ""
            })
            .Where(node => node.IsValid)
            .GroupBy(Key, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList()
    };

    private static void EnsureLoadedLocked()
    {
        if (_loaded) return;
        _loaded = true;

        ProxyConfig? loaded = LocalJsonFile.Read(FilePath, AppJsonContext.Default.ProxyConfig);
        _config = loaded is null ? new ProxyConfig() : Normalize(loaded);
    }

    private static void SaveLocked() =>
        LocalJsonFile.Write(FilePath, _config, AppJsonContext.Default.ProxyConfig);
}
