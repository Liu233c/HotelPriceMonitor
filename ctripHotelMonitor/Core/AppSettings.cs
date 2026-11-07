using Microsoft.Windows.Storage;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ctripHotelMonitor.Core;

/// <summary>
/// 应用设置的统一本地存储。
/// 优先使用 Windows App SDK 的 ApplicationData（未打包应用用 GetForUnpackaged）写入 LocalSettings；
/// 该接口不可用时退回 JSON 设置文件（先 %LOCALAPPDATA%，再 exe 目录），保证设置始终可以保存。
/// 启动时读取一次，界面修改后立即写入。
/// </summary>
internal static class AppSettings
{
    private const string ThemeKey = "Appearance.Theme";
    private const string LanguageKey = "Appearance.Language";
    private const string IntervalKey = "Monitoring.IntervalMinutes";   // 换键名：旧版本按秒保存，避免把 60 当成 60 分钟
    private const string JitterKey = "Monitoring.RandomJitter";
    private const string HistoryKey = "History.RecordEnabled.v2";   // 换键名：旧版本默认关闭会残留 false，导致监控不写采样
    private const string ChartAnimationKey = "Appearance.ChartAnimation";
    private const string GotifyServerUrlKey = "Push.GotifyServerUrl";
    private const string GotifyTokenKey = "Push.GotifyToken";
    private const string GotifyPriorityKey = "Push.GotifyPriority";
    private const string GotifyNotificationKey = "Push.GotifyNotificationEnabled";
    private const string SystemNotificationKey = "Push.SystemNotificationEnabled";
    private const string AlertSoundPathKey = "Push.AlertSoundPath";
    private const string EncryptCookiesKey = "Security.EncryptCookies";
    private const string WindowWidthKey = "Window.Width";
    private const string WindowHeightKey = "Window.Height";
    private const string LoggingLevelKey = "Logging.MinimumLevel";

    private const string DefaultTheme = "Default";
    private const string DefaultLanguage = "zh-CN";
    private const double DefaultIntervalMinutes = 0.2;
    private const int DefaultGotifyPriority = 5;
    private const int DefaultWindowWidth = 1600;
    private const int DefaultWindowHeight = 1060;
    private const bool DefaultRandomJitter = true;
    private const bool DefaultRecordHistory = true;
    private const bool DefaultChartAnimation = true;
    private const string DefaultLoggingLevel = "Info";
    private const bool DefaultGotifyNotification = false;

    /// <summary>检测间隔允许的最小/最大值（分钟）。0.01 分钟 ≈ 0.6 秒，最大值 1 天。</summary>
    public const double MinIntervalMinutes = 0.01;
    public const double MaxIntervalMinutes = 1440;

    private static readonly string LocalSettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ctripHotelMonitor", "settings.json");

    private static readonly string PortableSettingsFile = Path.Combine(AppContext.BaseDirectory, "settings.json");

    private static ApplicationDataContainer? _container;
    private static string? _jsonFile;
    private static Dictionary<string, JsonElement>? _json;
    private static bool _initialized;

    static AppSettings()
    {
        Load();
    }

    public static string Theme { get; private set; } = DefaultTheme;

    public static string Language { get; private set; } = DefaultLanguage;

    /// <summary>检测间隔（分钟），支持两位小数。</summary>
    public static double IntervalMinutes { get; private set; } = DefaultIntervalMinutes;

    public static bool RandomJitter { get; private set; } = DefaultRandomJitter;

    public static bool RecordHistory { get; private set; } = DefaultRecordHistory;

    /// <summary>价格曲线是否播放动画（刷新时数据点/标签的补间过渡）。</summary>
    public static bool ChartAnimation { get; private set; } = DefaultChartAnimation;

    public static string GotifyServerUrl { get; private set; } = "";

    public static string GotifyToken { get; private set; } = "";

    public static int GotifyPriority { get; private set; } = DefaultGotifyPriority;

    /// <summary>价格达标时是否通过 Gotify 推送（默认关闭）。</summary>
    public static bool GotifyNotificationEnabled { get; private set; } = DefaultGotifyNotification;

    /// <summary>Cookie 是否加密保存（DPAPI）；关闭则明文保存，读写更快。</summary>
    public static bool EncryptCookies { get; private set; } = true;

    /// <summary>价格达标时是否发送 Windows 系统通知。</summary>
    public static bool SystemNotificationEnabled { get; private set; }

    /// <summary>主窗口上次关闭时的大小，用于下次启动恢复。</summary>
    public static int WindowWidth { get; private set; } = DefaultWindowWidth;

    public static int WindowHeight { get; private set; } = DefaultWindowHeight;

    /// <summary>价格达标时播放的音频文件路径，空字符串表示不播放。</summary>
    public static string AlertSoundPath { get; private set; } = "";

    /// <summary>最低日志级别；Debug/Info/Warn/Error/None。默认持久化为 Info。</summary>
    public static string LoggingLevel { get; private set; } = DefaultLoggingLevel;

    /// <summary>启动时读取全部设置；读取失败时保持默认值，不影响应用运行。</summary>
    public static void Load()
    {
        Theme = NormalizeTheme(GetString(ThemeKey));

        string? storedLanguage = GetString(LanguageKey);
        Language = storedLanguage is null ? DefaultLanguage : NormalizeLanguage(storedLanguage);

        IntervalMinutes = GetDouble(IntervalKey) is double minutes ? NormalizeInterval(minutes) : DefaultIntervalMinutes;
        RandomJitter = GetBool(JitterKey) ?? DefaultRandomJitter;
        RecordHistory = GetBool(HistoryKey) ?? DefaultRecordHistory;
        ChartAnimation = GetBool(ChartAnimationKey) ?? DefaultChartAnimation;
        LoggingLevel = NormalizeLoggingLevel(GetString(LoggingLevelKey));

        GotifyServerUrl = GetString(GotifyServerUrlKey) ?? "";
        GotifyToken = GetString(GotifyTokenKey) ?? "";
        GotifyPriority = Math.Clamp(GetInt(GotifyPriorityKey) ?? DefaultGotifyPriority, 0, 10);
        GotifyNotificationEnabled = GetBool(GotifyNotificationKey) ?? DefaultGotifyNotification;

        EncryptCookies = GetBool(EncryptCookiesKey) ?? true;
        SystemNotificationEnabled = GetBool(SystemNotificationKey) ?? false;
        AlertSoundPath = GetString(AlertSoundPathKey) ?? "";
        WindowWidth = Math.Clamp(GetInt(WindowWidthKey) ?? DefaultWindowWidth, 800, 10000);
        WindowHeight = Math.Clamp(GetInt(WindowHeightKey) ?? DefaultWindowHeight, 600, 10000);

        // 首次运行或新增键时补写一次，已存在的键不重复写。
        StoreIfMissing(ThemeKey, Theme);
        StoreIfMissing(LanguageKey, Language);
        StoreIfMissing(IntervalKey, IntervalMinutes);
        StoreIfMissing(JitterKey, RandomJitter);
        StoreIfMissing(HistoryKey, RecordHistory);
        StoreIfMissing(ChartAnimationKey, ChartAnimation);
        StoreIfMissing(LoggingLevelKey, LoggingLevel);
        StoreIfMissing(GotifyServerUrlKey, GotifyServerUrl);
        StoreIfMissing(GotifyTokenKey, GotifyToken);
        StoreIfMissing(GotifyPriorityKey, GotifyPriority);
        StoreIfMissing(GotifyNotificationKey, GotifyNotificationEnabled);
        StoreIfMissing(EncryptCookiesKey, EncryptCookies);
        StoreIfMissing(SystemNotificationKey, SystemNotificationEnabled);
        StoreIfMissing(AlertSoundPathKey, AlertSoundPath);
        StoreIfMissing(WindowWidthKey, WindowWidth);
        StoreIfMissing(WindowHeightKey, WindowHeight);
    }

    public static void SaveTheme(string theme)
    {
        Theme = NormalizeTheme(theme);
        Write(ThemeKey, Theme);
    }

    public static void SaveLanguage(string language)
    {
        Language = NormalizeLanguage(language);
        Write(LanguageKey, Language);
    }

    public static void SaveIntervalMinutes(double minutes)
    {
        IntervalMinutes = NormalizeInterval(minutes);
        Write(IntervalKey, IntervalMinutes);
    }

    public static void SaveRandomJitter(bool enabled)
    {
        RandomJitter = enabled;
        Write(JitterKey, RandomJitter);
    }

    public static void SaveRecordHistory(bool enabled)
    {
        RecordHistory = enabled;
        Write(HistoryKey, RecordHistory);
    }

    public static void SaveChartAnimation(bool enabled)
    {
        ChartAnimation = enabled;
        Write(ChartAnimationKey, ChartAnimation);
    }

    public static void SaveLoggingLevel(string level)
    {
        LoggingLevel = NormalizeLoggingLevel(level);
        Write(LoggingLevelKey, LoggingLevel);
    }

    public static void SaveGotifyServerUrl(string serverUrl)
    {
        GotifyServerUrl = serverUrl.Trim();
        Write(GotifyServerUrlKey, GotifyServerUrl);
    }

    public static void SaveGotifyToken(string token)
    {
        GotifyToken = token.Trim();
        Write(GotifyTokenKey, GotifyToken);
    }

    public static void SaveGotifyPriority(int priority)
    {
        GotifyPriority = Math.Clamp(priority, 0, 10);
        Write(GotifyPriorityKey, GotifyPriority);
    }

    public static void SaveGotifyNotificationEnabled(bool enabled)
    {
        GotifyNotificationEnabled = enabled;
        Write(GotifyNotificationKey, GotifyNotificationEnabled);
    }

    public static void SaveEncryptCookies(bool enabled)
    {
        EncryptCookies = enabled;
        Write(EncryptCookiesKey, EncryptCookies);
    }

    public static void SaveSystemNotificationEnabled(bool enabled)
    {
        SystemNotificationEnabled = enabled;
        Write(SystemNotificationKey, SystemNotificationEnabled);
    }

    public static void SaveAlertSoundPath(string path)
    {
        AlertSoundPath = path ?? "";
        Write(AlertSoundPathKey, AlertSoundPath);
    }

    public static void SaveWindowSize(int width, int height)
    {
        WindowWidth = Math.Clamp(width, 800, 10000);
        WindowHeight = Math.Clamp(height, 600, 10000);
        Write(WindowWidthKey, WindowWidth);
        Write(WindowHeightKey, WindowHeight);
    }

    private static string NormalizeTheme(string? theme) => theme switch
    {
        "Light" => "Light",
        "Dark" => "Dark",
        _ => DefaultTheme
    };

    private static string NormalizeLanguage(string? language) => language == "zh-CN" ? "zh-CN" : "en-US";

    private static string NormalizeLoggingLevel(string? level) => level switch
    {
        "Debug" => "Debug",
        "Info" => "Info",
        "Warn" => "Warn",
        "Error" => "Error",
        "None" => "None",
        _ => DefaultLoggingLevel
    };

    private static double NormalizeInterval(double minutes)
    {
        if (double.IsNaN(minutes) || double.IsInfinity(minutes)) return DefaultIntervalMinutes;

        // 只保留两位小数：0.55 分钟会按 0.55 保存，0.555 变成 0.56。
        double clamped = Math.Clamp(minutes, MinIntervalMinutes, MaxIntervalMinutes);
        return Math.Round(clamped, 2, MidpointRounding.AwayFromZero);
    }

    private static void Initialize()
    {
        if (_initialized) return;
        _initialized = true;

        // 1) Windows App SDK 推荐的 ApplicationData（未打包应用需要发布者/产品名）。
        try
        {
            _container = ApplicationData.GetForUnpackaged("Liu-2", "ctripHotelMonitor").LocalSettings;
            ImportLegacyJsonIfEmpty();
            return;
        }
        catch (Exception) { }

        try
        {
            _container = ApplicationData.GetDefault().LocalSettings;
            ImportLegacyJsonIfEmpty();
            return;
        }
        catch (Exception) { }

        // 2) 退回 JSON 文件，优先 %LOCALAPPDATA%，不可写时放在应用目录。
        _json = ReadJson(LocalSettingsFile) ?? ReadJson(PortableSettingsFile) ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        _jsonFile = LocalSettingsFile;
    }

    /// <summary>首次使用 LocalSettings 时，把旧版 JSON 设置文件里的值搬过来（只搬一次）。</summary>
    private static void ImportLegacyJsonIfEmpty()
    {
        if (_container is null) return;
        try { if (_container.Values.ContainsKey(ThemeKey)) return; }
        catch (Exception) { return; }

        Dictionary<string, JsonElement>? legacy = ReadJson(LocalSettingsFile) ?? ReadJson(PortableSettingsFile);
        if (legacy is null) return;

        foreach (KeyValuePair<string, JsonElement> item in legacy)
        {
            object? value = item.Value.ValueKind switch
            {
                JsonValueKind.String => item.Value.GetString(),
                JsonValueKind.Number when item.Value.TryGetInt32(out int number) => number,
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => null
            };

            if (value is null) continue;
            try { _container.Values[item.Key] = value; } catch (Exception) { }
        }
    }
    private static string? GetString(string key) => GetValue(key) switch
    {
        string text => text,
        JsonElement element when element.ValueKind == JsonValueKind.String => element.GetString(),
        _ => null
    };

    private static int? GetInt(string key) => GetValue(key) switch
    {
        int number => number,
        JsonElement element when element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out int parsed) => parsed,
        _ => null
    };

    private static bool? GetBool(string key) => GetValue(key) switch
    {
        bool flag => flag,
        JsonElement element when element.ValueKind is JsonValueKind.True or JsonValueKind.False => element.GetBoolean(),
        _ => null
    };

    private static double? GetDouble(string key) => GetValue(key) switch
    {
        double number => number,
        int number => number,
        JsonElement element when element.ValueKind == JsonValueKind.Number && element.TryGetDouble(out double parsed) => parsed,
        _ => null
    };

    private static object? GetValue(string key)
    {
        Initialize();

        if (_container is not null)
        {
            try { return _container.Values.TryGetValue(key, out object? value) ? value : null; }
            catch (Exception) { return null; }
        }

        return _json is not null && _json.TryGetValue(key, out JsonElement element) ? element : null;
    }

    private static void StoreIfMissing(string key, string value)
    {
        if (GetValue(key) is null) Write(key, value);
    }

    private static void StoreIfMissing(string key, bool value)
    {
        if (GetValue(key) is null) Write(key, value);
    }

    private static void StoreIfMissing(string key, double value)
    {
        if (GetValue(key) is null) Write(key, value);
    }

    private static void Write(string key, string value) =>
        WriteCore(key, value, JsonSerializer.SerializeToElement(value));

    private static void Write(string key, bool value) =>
        WriteCore(key, value, JsonSerializer.SerializeToElement(value));

    private static void Write(string key, double value) =>
        WriteCore(key, value, JsonSerializer.SerializeToElement(value));

    private static void WriteCore(string key, object containerValue, JsonElement jsonValue)
    {
        Initialize();

        if (_container is not null)
        {
            try
            {
                _container.Values[key] = containerValue;
                return;
            }
            catch (Exception)
            {
                // 写入失败时退回文件，避免设置丢失。
                _container = null;
                _jsonFile ??= LocalSettingsFile;
                _json ??= ReadJson(_jsonFile) ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            }
        }

        _json ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        _json[key] = jsonValue;
        SaveJson();
    }

    private static void SaveJson()
    {
        if (_json is null) return;

        foreach (string candidate in new[] { _jsonFile ?? LocalSettingsFile, PortableSettingsFile })
        {
            try
            {
                string? directory = Path.GetDirectoryName(candidate);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
                File.WriteAllText(candidate, JsonSerializer.Serialize(
                    _json, AppSettingsJsonContext.Default.DictionaryStringJsonElement));
                _jsonFile = candidate;
                return;
            }
            catch (Exception) { }
        }
    }

    private static Dictionary<string, JsonElement>? ReadJson(string path)
    {
        try
        {
            return File.Exists(path)
                ? JsonSerializer.Deserialize(
                    File.ReadAllText(path), AppSettingsJsonContext.Default.DictionaryStringJsonElement)
                : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}

[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal partial class AppSettingsJsonContext : JsonSerializerContext
{
}
