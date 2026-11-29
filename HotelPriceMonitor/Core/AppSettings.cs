using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace HotelPriceMonitor.Core;

/// <summary>
/// 应用设置的统一本地存储（JSON 文件：优先 %LOCALAPPDATA%，回退程序目录）。
/// 启动时读取一次，界面修改后原子落盘。
/// </summary>
internal static class AppSettings
{
    private const string ThemeKey = "Appearance.Theme";
    private const string LanguageKey = "Appearance.Language";
    private const string IntervalKey = "Monitoring.IntervalMinutes";   // 换键名：旧版本按秒保存，避免把 60 当成 60 分钟
    private const string JitterKey = "Monitoring.RandomJitter";
    private const string HistoryKey = "History.RecordEnabled.v2";   // 换键名：旧版本默认关闭会残留 false，导致监控不写采样
    private const string ChartAnimationKey = "Appearance.ChartAnimation";
    private const string BadgeNotificationKey = "Appearance.BadgeNotification";
    private const string GotifyServerUrlKey = "Push.GotifyServerUrl";
    private const string GotifyTokenKey = "Push.GotifyToken";
    private const string GotifyPriorityKey = "Push.GotifyPriority";
    private const string GotifyNotificationKey = "Push.GotifyNotificationEnabled";
    private const string SystemNotificationKey = "Push.SystemNotificationEnabled";
    private const string AlertSoundPathKey = "Push.AlertSoundPath";
    private const string EncryptCookiesKey = "Security.EncryptCookies";
    private const string CloseToTrayKey = "Security.CloseToTray";
    private const string CloseBehaviorChosenKey = "Security.CloseBehaviorChosen";
    private const string WindowWidthKey = "Window.Width";
    private const string WindowHeightKey = "Window.Height";
    private const string LoggingLevelKey = "Logging.MinimumLevel";

    private const string DefaultTheme = "Default";
    private const string DefaultLanguage = "zh-CN";
    private const double DefaultIntervalMinutes = 10;
    private const int DefaultGotifyPriority = 5;
    private const int DefaultWindowWidth = 1600;
    private const int DefaultWindowHeight = 1060;
    private const bool DefaultRandomJitter = true;
    private const bool DefaultRecordHistory = true;
    private const bool DefaultChartAnimation = true;
    private const bool DefaultBadgeNotification = true;
    private const string DefaultLoggingLevel = "Info";
    private const bool DefaultGotifyNotification = false;

    /// <summary>检测间隔允许的最小/最大值（分钟）。0.01 分钟 ≈ 0.6 秒，最大值 1 天。</summary>
    public const double MinIntervalMinutes = 0.01;
    public const double MaxIntervalMinutes = 1440;

    private static readonly string LocalSettingsFile = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HotelPriceMonitor", "settings.json");

    private static readonly string PortableSettingsFile = Path.Combine(AppContext.BaseDirectory, "settings.json");

    private static readonly object Gate = new();
    private static string? _jsonFile;
    private static Dictionary<string, JsonElement>? _json;
    private static bool _initialized;

    static AppSettings()
    {
        try
        {
            Load();
        }
        catch (Exception)
        {
            // 设置存储/Windows App SDK 不可用时保持默认值，不能让类型初始化把整个应用带崩。
        }
    }

    public static string Theme { get; private set; } = DefaultTheme;

    public static string Language { get; private set; } = DefaultLanguage;

    /// <summary>检测间隔（分钟），支持两位小数。</summary>
    public static double IntervalMinutes { get; private set; } = DefaultIntervalMinutes;

    public static bool RandomJitter { get; private set; } = DefaultRandomJitter;

    public static bool RecordHistory { get; private set; } = DefaultRecordHistory;

    /// <summary>价格曲线是否播放动画（刷新时数据点/标签的补间过渡）。</summary>
    public static bool ChartAnimation { get; private set; } = DefaultChartAnimation;

    /// <summary>是否启用任务栏图标角标通知（BadgeNotification）。</summary>
    public static bool BadgeNotificationEnabled { get; private set; } = DefaultBadgeNotification;

    public static string GotifyServerUrl { get; private set; } = "";

    public static string GotifyToken { get; private set; } = "";

    public static int GotifyPriority { get; private set; } = DefaultGotifyPriority;

    /// <summary>价格达标时是否通过 Gotify 推送（默认关闭）。</summary>
    public static bool GotifyNotificationEnabled { get; private set; } = DefaultGotifyNotification;

    /// <summary>Cookie 是否加密保存（DPAPI）；关闭则明文保存，读写更快。</summary>
    public static bool EncryptCookies { get; private set; } = true;

    /// <summary>关闭主窗口时是否最小化到托盘。</summary>
    public static bool CloseToTray { get; private set; }

    /// <summary>用户是否已通过“记住选择”或设置页确定关闭行为。</summary>
    public static bool CloseBehaviorChosen { get; private set; }

    /// <summary>价格达标时是否发送 Windows 系统通知。</summary>
    public static bool SystemNotificationEnabled { get; private set; }

    /// <summary>主窗口上次关闭时的大小，用于下次启动恢复。</summary>
    public static int WindowWidth { get; private set; } = DefaultWindowWidth;

    public static int WindowHeight { get; private set; } = DefaultWindowHeight;

    /// <summary>本地配置中是否已保存过用户关闭时的窗口尺寸。</summary>
    public static bool HasSavedWindowSize { get; private set; }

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
        BadgeNotificationEnabled = GetBool(BadgeNotificationKey) ?? DefaultBadgeNotification;
        LoggingLevel = NormalizeLoggingLevel(GetString(LoggingLevelKey));

        GotifyServerUrl = GetString(GotifyServerUrlKey) ?? "";
        GotifyToken = GetString(GotifyTokenKey) ?? "";
        GotifyPriority = Math.Clamp(GetInt(GotifyPriorityKey) ?? DefaultGotifyPriority, 0, 10);
        GotifyNotificationEnabled = GetBool(GotifyNotificationKey) ?? DefaultGotifyNotification;

        EncryptCookies = GetBool(EncryptCookiesKey) ?? true;
        CloseToTray = GetBool(CloseToTrayKey) ?? false;
        CloseBehaviorChosen = GetBool(CloseBehaviorChosenKey) ?? false;
        SystemNotificationEnabled = GetBool(SystemNotificationKey) ?? false;
        AlertSoundPath = GetString(AlertSoundPathKey) ?? "";
        int? savedWidth = GetInt(WindowWidthKey);
        int? savedHeight = GetInt(WindowHeightKey);
        HasSavedWindowSize = savedWidth.HasValue && savedHeight.HasValue;
        WindowWidth = Math.Clamp(savedWidth ?? DefaultWindowWidth, 800, 10000);
        WindowHeight = Math.Clamp(savedHeight ?? DefaultWindowHeight, 600, 10000);

        // 首次运行或新增键时批量补写，统一落盘一次（避免启动时连续 18 次写盘）。
        bool dirty = false;
        dirty |= StageIfMissing(ThemeKey, Theme);
        dirty |= StageIfMissing(LanguageKey, Language);
        dirty |= StageIfMissing(IntervalKey, IntervalMinutes);
        dirty |= StageIfMissing(JitterKey, RandomJitter);
        dirty |= StageIfMissing(HistoryKey, RecordHistory);
        dirty |= StageIfMissing(ChartAnimationKey, ChartAnimation);
        dirty |= StageIfMissing(BadgeNotificationKey, BadgeNotificationEnabled);
        dirty |= StageIfMissing(LoggingLevelKey, LoggingLevel);
        dirty |= StageIfMissing(GotifyServerUrlKey, GotifyServerUrl);
        dirty |= StageIfMissing(GotifyTokenKey, GotifyToken);
        dirty |= StageIfMissing(GotifyPriorityKey, GotifyPriority);
        dirty |= StageIfMissing(GotifyNotificationKey, GotifyNotificationEnabled);
        dirty |= StageIfMissing(EncryptCookiesKey, EncryptCookies);
        dirty |= StageIfMissing(CloseToTrayKey, CloseToTray);
        dirty |= StageIfMissing(CloseBehaviorChosenKey, CloseBehaviorChosen);
        dirty |= StageIfMissing(SystemNotificationKey, SystemNotificationEnabled);
        dirty |= StageIfMissing(AlertSoundPathKey, AlertSoundPath);
        if (dirty) SaveJson();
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

    public static void SaveBadgeNotificationEnabled(bool enabled)
    {
        BadgeNotificationEnabled = enabled;
        Write(BadgeNotificationKey, BadgeNotificationEnabled);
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

    public static void SaveCloseBehavior(bool minimizeToTray, bool remember)
    {
        CloseToTray = minimizeToTray;
        if (remember) CloseBehaviorChosen = true;
        WriteBatch(
            (CloseToTrayKey, JsonSerializer.SerializeToElement(CloseToTray, AppJsonContext.Default.Boolean)),
            (CloseBehaviorChosenKey, JsonSerializer.SerializeToElement(CloseBehaviorChosen, AppJsonContext.Default.Boolean)));
    }

    public static void SaveCloseToTray(bool enabled)
    {
        CloseToTray = enabled;
        CloseBehaviorChosen = true;
        WriteBatch(
            (CloseToTrayKey, JsonSerializer.SerializeToElement(CloseToTray, AppJsonContext.Default.Boolean)),
            (CloseBehaviorChosenKey, JsonSerializer.SerializeToElement(CloseBehaviorChosen, AppJsonContext.Default.Boolean)));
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
        HasSavedWindowSize = true;
        WindowWidth = Math.Clamp(width, 800, 10000);
        WindowHeight = Math.Clamp(height, 600, 10000);
        WriteBatch(
            (WindowWidthKey, JsonSerializer.SerializeToElement((double)WindowWidth, AppJsonContext.Default.Double)),
            (WindowHeightKey, JsonSerializer.SerializeToElement((double)WindowHeight, AppJsonContext.Default.Double)));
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
        lock (Gate)
        {
            InitializeLocked();
            return _json is not null && _json.TryGetValue(key, out JsonElement element) ? element : null;
        }
    }

    private static bool StageIfMissing(string key, string value) =>
        StageIfMissingCore(key, JsonSerializer.SerializeToElement(value, AppJsonContext.Default.String));

    private static bool StageIfMissing(string key, bool value) =>
        StageIfMissingCore(key, JsonSerializer.SerializeToElement(value, AppJsonContext.Default.Boolean));

    private static bool StageIfMissing(string key, double value) =>
        StageIfMissingCore(key, JsonSerializer.SerializeToElement(value, AppJsonContext.Default.Double));

    private static bool StageIfMissingCore(string key, JsonElement jsonValue)
    {
        lock (Gate)
        {
            InitializeLocked();
            _json ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (_json.ContainsKey(key)) return false;

            _json[key] = jsonValue;
            return true;
        }
    }

    private static void Write(string key, string value) =>
        WriteCore(key, JsonSerializer.SerializeToElement(value, AppJsonContext.Default.String));

    private static void Write(string key, bool value) =>
        WriteCore(key, JsonSerializer.SerializeToElement(value, AppJsonContext.Default.Boolean));

    private static void Write(string key, double value) =>
        WriteCore(key, JsonSerializer.SerializeToElement(value, AppJsonContext.Default.Double));

    private static void WriteCore(string key, JsonElement jsonValue)
    {
        lock (Gate)
        {
            InitializeLocked();
            _json ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            _json[key] = jsonValue;
            SaveJsonLocked();
        }
    }

    private static void WriteBatch(params (string Key, JsonElement Value)[] items)
    {
        lock (Gate)
        {
            InitializeLocked();
            _json ??= new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach ((string key, JsonElement value) in items)
                _json[key] = value;
            SaveJsonLocked();
        }
    }

    private static void InitializeLocked()
    {
        if (_initialized) return;
        _initialized = true;

        // 不使用 Windows App SDK ApplicationData：部分系统/AOT 环境下该类型初始化会失败，
        // 设置统一落到 JSON，保证启动阶段不会因设置存储抛 TypeInitializationException。
        _json = ReadJson(LocalSettingsFile) ?? ReadJson(PortableSettingsFile) ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        _jsonFile = LocalSettingsFile;
    }

    private static void SaveJson()
    {
        lock (Gate)
            SaveJsonLocked();
    }

    private static void SaveJsonLocked()
    {
        if (_json is null) return;

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(
            _json, AppJsonContext.Default.DictionaryStringJsonElement);

        foreach (string candidate in new[] { _jsonFile ?? LocalSettingsFile, PortableSettingsFile })
        {
            if (LocalJsonFile.WriteBytes(candidate, payload))
            {
                _jsonFile = candidate;
                return;
            }
        }
    }

    private static Dictionary<string, JsonElement>? ReadJson(string path) =>
        LocalJsonFile.Read(path, AppJsonContext.Default.DictionaryStringJsonElement);
}
