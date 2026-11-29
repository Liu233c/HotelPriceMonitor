using System;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace HotelPriceMonitor.Core;

/// <summary>
/// 应用日志入口。线程安全，且所有写盘失败都会被吞掉，不会影响业务流程。
/// <para>
/// 日志位置：<see cref="DirectoryPath"/>。每次进程启动创建一个
/// <c>app_yyyyMMdd-HHmmss.log</c> 作为整程序日志，所有 INFO/WARN/ERROR
/// 与完整未处理异常报告都会写入其中；每个未处理异常另写一份
/// <c>yyyyMMdd-HHmmss-N.log</c>，互不覆盖。
/// </para>
/// <para>按场景选择方法：</para>
/// <list type="bullet">
/// <item><description><see cref="Info"/>：启动、退出、关键状态变化等正常运行信息。</description></item>
/// <item><description><see cref="Warn"/>：可恢复的问题；有异常对象时一并传入。</description></item>
/// <item><description><see cref="Error"/>：已捕获但需要排查的错误；有异常对象时一并传入。</description></item>
/// <item><description><see cref="LogUnhandled"/>：未处理异常，额外生成独立错误文件；通常由 <see cref="ErrorReporter"/> 自动调用。</description></item>
/// </list>
/// <example>
/// <code>
/// Logger.Info("Main window launched.");
/// Logger.Warn("Gotify push failed, will retry", exception);
/// Logger.Error("Price monitor refresh failed", exception);
/// </code>
/// </example>
/// <para>不要记录密码、Cookie、Token 等敏感数据；写盘与上报前会对常见敏感字段脱敏。</para>
/// </summary>
internal enum LogLevel
{
    Debug,
    Info,
    Warn,
    Error,
    None
}

internal static partial class Logger
{
    private const int RetentionDays = 14;
    private const long MaxFileSizeBytes = 5 * 1024 * 1024;

    private static readonly DateTime SessionStartedAt = DateTime.Now;
    private static readonly string SessionStamp =
        SessionStartedAt.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private static readonly object Gate = new();

    // 使用源生成正则，在 Native AOT 下零 JIT/反射开销。
    [GeneratedRegex(@"(?im)^(?<key>Authorization|Cookie|Set-Cookie)\s*:\s*[^\r\n]*")]
    private static partial Regex SensitiveHeaderRegex();

    [GeneratedRegex(@"""(?<prefix>(?:password|passwd|token|secret|cookie|authorization|access_token|refresh_token|api[_-]?key|client[_-]?secret|signature|guid)""\s*:\s*)""(?:\\.|[^""\\])*""", RegexOptions.IgnoreCase)]
    private static partial Regex SensitiveJsonRegex();

    [GeneratedRegex(@"(?<key>\b(?:password|passwd|token|secret|access_token|refresh_token|api[_-]?key|client[_-]?secret|signature|guid)\b)(?<separator>\s*[:=]\s*)(?<value>[^\s,;&}\]]+)", RegexOptions.IgnoreCase)]
    private static partial Regex SensitivePairRegex();

    private static string _cachedLevelText = "";
    private static LogLevel _cachedLevel = LogLevel.Info;
    private static string _errorLogStamp = "";
    private static int _errorLogIndex;
    private static string? _sessionLogPath;

    /// <summary>
    /// <see cref="LogUnhandled"/> 的返回值。
    /// <paramref name="Path"/> 是独立错误文件路径（创建失败时为空字符串），
    /// <paramref name="Report"/> 是可直接展示、复制或提交到 GitHub 的完整报告文本。
    /// </summary>
    public readonly record struct ErrorLogEntry(string Path, string Report);

    static Logger()
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            DeleteExpiredLogs();
        }
        catch (Exception)
        {
            // 日志目录不可用时仍然可以运行，只是不落盘。
        }
    }

    /// <summary>
    /// 日志目录（优先 %LOCALAPPDATA%\HotelPriceMonitor\Logs，取不到时退回程序目录）。
    /// 可直接用于“打开日志文件夹”等诊断入口。
    /// </summary>
    public static string DirectoryPath { get; } = ResolveLogDirectory();

    /// <summary>
    /// 本次进程运行的整程序日志（app_yyyyMMdd-HHmmss.log）。
    /// 首次访问时在 Gate 内原子创建；无法创建时返回空字符串，日志退化为不落盘。
    /// 主要用于在界面或上报内容中显示日志位置，记录日志请用 Info/Warn/Error。
    /// </summary>
    public static string SessionLogPath
    {
        get
        {
            lock (Gate)
            {
                try { return EnsureSessionLogPathLocked(); }
                catch (Exception) { return ""; }
            }
        }
    }

    /// <summary>调用方必须持有 <see cref="Gate"/>。</summary>
    private static string EnsureSessionLogPathLocked()
    {
        if (_sessionLogPath is not null) return _sessionLogPath;

        Directory.CreateDirectory(DirectoryPath);

        for (int index = 0; index < 1000; index++)
        {
            string candidate = Path.Combine(
                DirectoryPath,
                index == 0 ? $"app_{SessionStamp}.log" : $"app_{SessionStamp}-{index}.log");

            try
            {
                // CreateNew 原子占位：同秒启动的多个实例会各自拿到不同文件。
                using (new FileStream(candidate, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
                _sessionLogPath = candidate;
                return candidate;
            }
            catch (IOException) when (File.Exists(candidate))
            {
                // 文件名已被其它实例占用，尝试下一个索引。
            }
        }

        // 理论上不会走到这里；用 GUID 兜底，保证日志仍能落盘。
        string fallback = Path.Combine(DirectoryPath, $"app_{SessionStamp}-{Guid.NewGuid():N}.log");
        using (new FileStream(fallback, FileMode.CreateNew, FileAccess.Write, FileShare.Read)) { }
        _sessionLogPath = fallback;
        return fallback;
    }

    /// <summary>调用方必须持有 <see cref="Gate"/>。</summary>
    private static string SafeSessionLogPathLocked()
    {
        try { return EnsureSessionLogPathLocked(); }
        catch (Exception) { return ""; }
    }

    /// <summary>调用方必须持有 <see cref="Gate"/>。</summary>
    private static void AppendToSessionLocked(string text)
    {
        string path = EnsureSessionLogPathLocked();
        RotateIfNeeded(path);
        File.AppendAllText(path, text, Utf8NoBom);
    }

    /// <summary>
    /// 上次运行因后台线程未处理异常而留下的报告文件。
    /// 由 <see cref="ErrorReporter"/> 在下次启动时读取并弹窗，业务代码无需直接使用。
    /// </summary>
    public static string PendingCrashPath => Path.Combine(DirectoryPath, "pending-crash.txt");

    /// <summary>当前应用版本（含 git 版本信息），用于日志与问题报告。</summary>
    public static string AppVersion => GetAppVersion();

    /// <summary>当前最低持久化日志级别；由 AppSettings 保存，默认 Info。</summary>
    public static LogLevel MinimumLevel
    {
        get
        {
            string current = AppSettings.LoggingLevel;
            if (!ReferenceEquals(current, _cachedLevelText) &&
                !string.Equals(current, _cachedLevelText, StringComparison.Ordinal))
            {
                _cachedLevel = ParseMinimumLevel(current);
                _cachedLevelText = current;
            }
            return _cachedLevel;
        }
    }

    /// <summary>
    /// 记录正常运行信息（INFO），写入本次运行的整程序日志。
    /// 适合启动、退出、关键状态变化等低频事件。
    /// </summary>
    /// <param name="message">日志内容；不要包含密码、Cookie、Token 等敏感数据。</param>
    /// <example>
    /// <code>Logger.Info("Main window launched.");</code>
    /// </example>
    /// <summary>记录调试信息；默认不写入，需将最低级别设为 Debug。</summary>
    public static void Debug(string message, Exception? exception = null) => Write(LogLevel.Debug, message, exception);

    public static void Info(string message) => Write(LogLevel.Info, message, null);

    /// <summary>
    /// 记录可恢复的问题（WARN），写入整程序日志；传入 <paramref name="exception"/> 时会附带完整堆栈。
    /// 适合“忽略后仍可继续运行”的情况，例如网络重试、推送失败、可选功能不可用。
    /// </summary>
    /// <param name="message">发生了什么、有什么影响。</param>
    /// <param name="exception">相关异常；可省略。异常内容会完整记录（不脱敏）。</param>
    /// <example>
    /// <code>Logger.Warn("Gotify push failed, will retry", exception);</code>
    /// </example>
    public static void Warn(string message, Exception? exception = null) => Write(LogLevel.Warn, message, exception);

    /// <summary>
    /// 记录已捕获但需要排查的错误（ERROR），写入整程序日志；传入 <paramref name="exception"/> 时会附带完整堆栈。
    /// 适合 catch 后需要继续运行、但希望开发者知道的失败。
    /// 如果需要同时向用户弹窗上报，请改用 <see cref="ErrorReporter.Report"/>。
    /// </summary>
    /// <param name="message">发生了什么、在哪个功能里。</param>
    /// <param name="exception">相关异常；可省略。异常内容会完整记录（不脱敏）。</param>
    /// <example>
    /// <code>Logger.Error("Price monitor refresh failed", exception);</code>
    /// </example>
    public static void Error(string message, Exception? exception = null) => Write(LogLevel.Error, message, exception);

    /// <summary>
    /// 记录未处理异常：写一份独立日志 <c>yyyyMMdd-HHmmss-N.log</c>（同一秒内 N 递增），
    /// 同时把完整报告追加到本次运行的整程序日志，返回文件路径和报告内容。
    /// <para>
    /// 一般不需要直接调用：UI 线程与后台线程的未处理异常已由
    /// <see cref="ErrorReporter"/> 自动接入。业务代码中已捕获、但仍需弹窗提示用户的错误，
    /// 请调用 <see cref="ErrorReporter.Report"/>；只记录不弹窗请用 <see cref="Error"/>。
    /// </para>
    /// </summary>
    /// <param name="source">错误来源，例如 <c>UI thread</c> 或 <c>Background thread</c>。</param>
    /// <param name="exception">未处理异常；会记录完整 <see cref="Exception.ToString"/>（含内部异常）。</param>
    /// <returns>独立错误文件路径与完整报告，可直接交给弹窗/复制功能使用。</returns>
    /// <example>
    /// <code>
    /// ErrorLogEntry entry = Logger.LogUnhandled("Worker", exception);
    /// string report = entry.Report;
    /// </code>
    /// </example>
    public static ErrorLogEntry LogUnhandled(string source, Exception exception)
    {
        try
        {
            lock (Gate)
            {
                ErrorLogEntry entry = CreateErrorLogEntryLocked(source, exception);
                AppendUnhandledToSessionLocked(source, entry);
                return entry;
            }
        }
        catch (Exception)
        {
            // 连报告生成都失败时也要返回可用内容，避免影响弹窗。
            string report;
            try { report = Sanitize(exception.ToString()); }
            catch (Exception) { report = "Unhandled exception (report generation failed)."; }

            return new ErrorLogEntry("", report);
        }
    }

    /// <summary>调用方必须持有 <see cref="Gate"/>。</summary>
    private static ErrorLogEntry CreateErrorLogEntryLocked(string source, Exception exception)
    {
        string appLogPath = SafeSessionLogPathLocked();
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            string path = NextErrorLogPath();

            string report = BuildReport(source, exception, path, appLogPath);
            File.WriteAllText(path, report, Utf8NoBom);
            return new ErrorLogEntry(path, report);
        }
        catch (Exception)
        {
            // 独立文件写失败时仍返回报告，保证弹窗与会话日志可用。
            string report;
            try { report = BuildReport(source, exception, null, appLogPath); }
            catch (Exception) { report = Sanitize(exception.ToString()); }

            return new ErrorLogEntry("", report);
        }
    }

    /// <summary>把完整错误报告追加到整程序日志；调用方必须持有 <see cref="Gate"/>。</summary>
    private static void AppendUnhandledToSessionLocked(string source, ErrorLogEntry entry)
    {
        try
        {
            var builder = new StringBuilder();
            builder.AppendLine();
            builder.AppendLine("==================== UNHANDLED ERROR ====================");
            builder.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                .Append(" [ERROR] ").AppendLine(source);
            builder.Append("Error file: ")
                .AppendLine(string.IsNullOrEmpty(entry.Path) ? "(could not be created)" : entry.Path);
            builder.AppendLine("---------------------------------------------------------");
            builder.AppendLine(entry.Report);
            builder.AppendLine("=========================================================");
            builder.AppendLine();

            Directory.CreateDirectory(DirectoryPath);
            AppendToSessionLocked(builder.ToString());
        }
        catch (Exception)
        {
            // 会话日志写入失败不能影响独立错误文件与弹窗。
        }
    }

    /// <summary>同一秒内多次出错时依次使用 -0.log、-1.log、-2.log…</summary>
    private static string NextErrorLogPath()
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss");
        if (!string.Equals(stamp, _errorLogStamp, StringComparison.Ordinal))
        {
            _errorLogStamp = stamp;
            _errorLogIndex = 0;
        }

        string path;
        do
        {
            path = Path.Combine(DirectoryPath, $"{stamp}-{_errorLogIndex}.log");
            _errorLogIndex++;
        }
        while (File.Exists(path));

        return path;
    }

    /// <summary>
    /// 生成给用户上报用的完整报告：异常堆栈在前，随后是运行环境；每个报告只包含本次异常，
    /// 不拼接其它日志，避免之前错误的内容叠加进来。通常由 <see cref="LogUnhandled"/> 调用，
    /// 只有需要自定义上报内容时才直接使用。
    /// </summary>
    /// <param name="source">错误来源，例如 <c>UI thread</c>。</param>
    /// <param name="exception">要记录的异常；完整堆栈与内部异常都会保留（不脱敏）。</param>
    /// <param name="errorLogPath">独立错误文件路径；为空时报告中不显示。</param>
    /// <param name="appLogPath">整程序日志路径；为空时报告中不显示。</param>
    /// <returns>可直接展示、复制或粘贴到 GitHub 问题的纯文本报告。</returns>
    public static string BuildReport(
        string source, Exception exception, string? errorLogPath = null, string? appLogPath = null)
    {
        // 异常堆栈放在最前面，保证弹窗里不用滚动就能看到 trace。
        var builder = new StringBuilder();
        builder.AppendLine("=== HotelPriceMonitor error report ===");
        builder.AppendLine($"Time    : {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}");
        builder.AppendLine($"Source  : {Sanitize(source)}");
        builder.AppendLine($"Version : {AppVersion}");
        if (!string.IsNullOrEmpty(appLogPath))
            builder.AppendLine($"App log : {appLogPath}");
        if (!string.IsNullOrEmpty(errorLogPath))
            builder.AppendLine($"Log file: {errorLogPath}");
        builder.AppendLine();
        builder.AppendLine("--- unhandled exception ---");
        builder.AppendLine(Sanitize(exception.ToString()));
        builder.AppendLine();
        builder.AppendLine("--- environment ---");
        builder.AppendLine($"Windows App SDK : {GetWindowsAppSdkVersion()}");
        builder.AppendLine($"OS              : {RuntimeInformation.OSDescription}");
        builder.AppendLine($"Runtime         : {RuntimeInformation.FrameworkDescription}");
        builder.AppendLine($"Architecture    : {RuntimeInformation.ProcessArchitecture}");
        builder.AppendLine($"App language    : {GetAppLanguage()}");
        builder.AppendLine($"UI culture      : {CultureInfo.CurrentUICulture.Name}");
        return builder.ToString();
    }

    /// <summary>
    /// 保存未处理异常报告，供下次启动时提示用户上报。
    /// 仅用于无法当场弹窗、进程即将结束的后台线程崩溃；由 <see cref="ErrorReporter"/> 调用。
    /// </summary>
    /// <param name="report"><see cref="BuildReport"/> 或 <see cref="LogUnhandled"/> 生成的完整报告。</param>
    public static void SavePendingCrash(string report)
    {
        try
        {
            Directory.CreateDirectory(DirectoryPath);
            File.WriteAllText(PendingCrashPath, Sanitize(report), Utf8NoBom);
        }
        catch (Exception)
        {
            // 进程即将退出，保存失败也只能放弃。
        }
    }

    /// <summary>
    /// 读取并删除上次运行保存的待上报报告；没有则返回 <c>null</c>。
    /// 由 <see cref="ErrorReporter"/> 在窗口就绪后调用一次，业务代码无需使用。
    /// </summary>
    /// <returns>完整报告文本；文件不存在或读取失败时为 <c>null</c>。</returns>
    public static string? TryTakePendingCrash()
    {
        try
        {
            if (!File.Exists(PendingCrashPath)) return null;

            string report = File.ReadAllText(PendingCrashPath, Encoding.UTF8);
            return string.IsNullOrWhiteSpace(report) ? null : Sanitize(report);
        }
        catch (Exception)
        {
            return null;
        }
        finally
        {
            try { File.Delete(PendingCrashPath); } catch (Exception) { }
        }
    }

    /// <summary>
    /// 所有 Info/Warn/Error 的统一写入口：生成一条带时间戳和级别前缀的记录，
    /// 追加到本次运行的整程序日志。写入失败会被吞掉，不会影响调用方。
    /// </summary>
    private static void Write(LogLevel level, string message, Exception? exception = null)
    {
        try
        {
            if (level < MinimumLevel || level == LogLevel.None) return;

            var builder = new StringBuilder();
            builder.Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                .Append(" [").Append(level.ToString().ToUpperInvariant()).Append("] ")
                .AppendLine(Sanitize(message));

            if (exception is not null)
                builder.AppendLine(Sanitize(exception.ToString()));

            builder.AppendLine();

            lock (Gate)
            {
                try
                {
                    Directory.CreateDirectory(DirectoryPath);
                    AppendToSessionLocked(builder.ToString());
                }
                catch (Exception)
                {
                    // 单次写入失败时继续运行，不影响后续日志。
                }
            }
        }
        catch (Exception)
        {
            // 记录日志本身失败时不能影响应用运行。
        }
    }

    /// <summary>单日日志超过上限时轮转为 .1（只保留一份归档）。</summary>
    private static void RotateIfNeeded(string path)
    {
        try
        {
            var file = new FileInfo(path);
            if (!file.Exists || file.Length < MaxFileSizeBytes) return;

            string archived = path + ".1";
            File.Delete(archived);
            File.Move(path, archived);
        }
        catch (Exception)
        {
            // 轮转失败时继续追加，避免丢日志。
        }
    }

    private static void DeleteExpiredLogs()
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-RetentionDays);

        foreach (string file in Directory.EnumerateFiles(DirectoryPath, "*.log*"))
        {
            try
            {
                if (File.GetLastWriteTimeUtc(file) < cutoff)
                    File.Delete(file);
            }
            catch (Exception)
            {
                // 个别文件被占用时跳过。
            }
        }
    }

    private static string ResolveLogDirectory()
    {
        try
        {
            string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrEmpty(localAppData))
                return Path.Combine(localAppData, "HotelPriceMonitor", "Logs");
        }
        catch (Exception)
        {
            // 退回程序目录。
        }

        return Path.Combine(AppContext.BaseDirectory, "Logs");
    }

    private static string Sanitize(string? value)
    {
        if (string.IsNullOrEmpty(value)) return value ?? "";

        string sanitized = SensitiveHeaderRegex().Replace(value, match =>
            $"{match.Groups["key"].Value}: [REDACTED]");
        sanitized = SensitiveJsonRegex().Replace(sanitized, match =>
            $"{match.Groups["prefix"].Value}\"[REDACTED]\"");
        return SensitivePairRegex().Replace(sanitized, match =>
            $"{match.Groups["key"].Value}{match.Groups["separator"].Value}[REDACTED]");
    }

    private static LogLevel ParseMinimumLevel(string? value) => value switch
    {
        "Debug" => LogLevel.Debug,
        "Info" => LogLevel.Info,
        "Warn" => LogLevel.Warn,
        "Error" => LogLevel.Error,
        "None" => LogLevel.None,
        _ => LogLevel.Info
    };

    private static string GetAppLanguage()
    {
        try { return AppSettings.Language; }
        catch (Exception) { return "unknown"; }
    }

    private static string GetAppVersion()
    {
        try
        {
            Assembly assembly = typeof(Logger).Assembly;
            return assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                ?? assembly.GetName().Version?.ToString()
                ?? "unknown";
        }
        catch (Exception)
        {
            return "unknown";
        }
    }

    private static string GetWindowsAppSdkVersion()
    {
        try
        {
            return typeof(Microsoft.UI.Xaml.Application).Assembly.GetName().Version?.ToString() ?? "unknown";
        }
        catch (Exception)
        {
            return "unknown";
        }
    }
}
