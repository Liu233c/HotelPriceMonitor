using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;

namespace ctripHotelMonitor.Core;

/// <summary>
/// 全局未处理异常入口：记录完整日志，并弹窗请用户到 GitHub 提交问题。
/// UI 线程异常会被标记为已处理，避免应用直接退出；后台线程异常无法阻止进程结束，
/// 因此保存报告并在下次启动时提示。
/// </summary>
internal static class ErrorReporter
{
    public const string IssuesUrl = "https://github.com/Liu233c/ctripHotelMonitor/issues/new";

    private static bool _installed;
    private static int _dialogOpen;

    /// <summary>
    /// 接管所有未处理异常（UI 线程、后台线程、未观察的 Task）。
    /// 只在 <see cref="App"/> 构造函数中调用一次；业务代码不要重复调用。
    /// </summary>
    /// <param name="application">当前的 <see cref="Application"/> 实例（传入 <c>this</c>）。</param>
    public static void Install(Application application)
    {
        if (_installed) return;
        _installed = true;

        AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

        // 直接使用 App 实例订阅，避免构造阶段 Application.Current 尚未就绪。
        application.UnhandledException += OnXamlUnhandledException;

        Logger.Info($"Application started (version {Logger.AppVersion}); XAML unhandled handler attached.");
        Logger.Info($"Session log: {Logger.SessionLogPath}");
    }

    /// <summary>
    /// 上次运行遗留了未处理异常（后台线程崩溃）时，在窗口就绪后补弹提示。
    /// 由 <see cref="App.OnLaunched"/> 在窗口激活后调用一次；业务代码无需使用。
    /// </summary>
    public static void ReportPendingCrashWhenReady()
    {
        string? report = Logger.TryTakePendingCrash();
        if (string.IsNullOrWhiteSpace(report)) return;

        Logger.Info("Previous crash report found; scheduling pending crash dialog.");
        QueueDialog(report, isPreviousCrash: true);
    }

    /// <summary>
    /// 记录并弹出错误报告：写独立错误文件、追加完整报告到整程序日志，并向用户展示
    /// “复制日志 / 前往 GitHub 报告”弹窗。
    /// <para>
    /// 适合“已捕获、但属于意外情况且用户需要知道”的错误。
    /// 只记录不打扰用户请用 <see cref="Logger.Error(string, Exception?)"/>；
    /// 预期内的校验失败、取消操作等不要调用本方法。
    /// 全局未处理异常由 <see cref="Install"/> 自动处理，无需手动调用。
    /// </para>
    /// </summary>
    /// <param name="source">错误来源/功能名，例如 <c>Settings test button</c>。</param>
    /// <param name="exception">要上报的异常；完整堆栈会写入日志与报告。</param>
    /// <example>
    /// <code>
    /// try { await SaveAsync(); }
    /// catch (Exception ex) { ErrorReporter.Report("Save settings", ex); }
    /// </code>
    /// </example>
    public static void Report(string source, Exception exception)
    {
        try
        {
            // 每次错误写入独立的 yyyyMMdd-HHmmss-N.log，不会覆盖之前的错误日志。
            Logger.ErrorLogEntry entry = Logger.LogUnhandled(source, exception);
            QueueDialog(entry.Report, isPreviousCrash: false);
        }
        catch (Exception)
        {
            // 上报流程自身失败时也不能让进程退出。
        }
    }

    private static void OnXamlUnhandledException(object sender, Microsoft.UI.Xaml.UnhandledExceptionEventArgs e)
    {
        // 先拦下默认的进程退出，再异步弹窗；日志始终完整落盘。
        e.Handled = true;
        Report("UI thread", e.Exception);
    }

    private static void OnAppDomainUnhandledException(object sender, System.UnhandledExceptionEventArgs e)
    {
        try
        {
            if (e.ExceptionObject is Exception exception)
            {
                Logger.ErrorLogEntry entry = Logger.LogUnhandled("Background thread", exception);
                Logger.SavePendingCrash(entry.Report);
            }
            else
            {
                string message = $"Unhandled non-exception object: {e.ExceptionObject}";
                Logger.ErrorLogEntry entry = Logger.LogUnhandled(
                    "Background thread", new InvalidOperationException(message));
                Logger.SavePendingCrash(entry.Report);
            }
        }
        catch (Exception)
        {
            // 进程即将终止，不能再抛出。
        }
    }

    private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        // 未观察的任务异常不会终止进程，只在 GC 时出现；记录即可，避免随机弹窗打扰用户。
        try { Logger.Error("Unobserved task exception", e.Exception); }
        catch (Exception) { }

        e.SetObserved();
    }

    private static void QueueDialog(string report, bool isPreviousCrash)
    {
        try
        {
            Window? window = App.MainWindowInstance;
            if (window is null)
            {
                Logger.Warn("No main window; error dialog skipped.");
                return;
            }

            // 必须排队到下一轮低优先级调度：在 XAML 异常尚未解开时的调用栈里创建
            // ContentDialog 会重入 UI 框架，可能导致卡死或进程被终止。
            bool queued = window.DispatcherQueue.TryEnqueue(
                Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => _ = ShowDialogAsync(report, isPreviousCrash));

            if (!queued)
                Logger.Warn("Failed to enqueue error dialog.");
        }
        catch (Exception exception)
        {
            // 弹窗失败时日志已经写好，不能让异常处理本身再崩溃。
            Logger.Error("Failed to queue error dialog", exception);
        }
    }

    private static async Task ShowDialogAsync(string report, bool isPreviousCrash)
    {
        // 同时出现多个错误时只弹一个，避免对话框堆叠。
        if (Interlocked.CompareExchange(ref _dialogOpen, 1, 0) != 0) return;

        try
        {
            XamlRoot? root = null;
            for (int attempt = 0; attempt < 8 && root is null; attempt++)
            {
                root = App.MainWindowInstance?.Content?.XamlRoot;
                if (root is null) await Task.Delay(250);
            }

            if (root is null) return;

            // 已有其它 ContentDialog 打开时 ShowAsync 会抛异常，稍后重试。
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    await ShowDialogCoreAsync(root, report, isPreviousCrash);
                    return;
                }
                catch (Exception exception) when (attempt < 2)
                {
                    Logger.Warn("Error dialog failed, retrying", exception);
                    await Task.Delay(500 * (attempt + 1));
                    root = App.MainWindowInstance?.Content?.XamlRoot ?? root;
                }
            }
        }
        catch (Exception exception)
        {
            Logger.Error("Failed to show error dialog", exception);
        }
        finally
        {
            Volatile.Write(ref _dialogOpen, 0);
        }
    }

    private static async Task ShowDialogCoreAsync(XamlRoot root, string report, bool isPreviousCrash)
    {
        var message = new TextBlock
        {
            Text = AppLanguage.Get(isPreviousCrash
                ? "ErrorReport.PreviousCrashMessage"
                : "ErrorReport.Message"),
            TextWrapping = TextWrapping.Wrap
        };

        var logBox = new TextBox
        {
            IsReadOnly = true,
            // 必须先允许换行，再赋值 Text；否则 WinUI 会把多行文本截断在第一行。
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            MinHeight = 280,
            MaxHeight = 520,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            IsSpellCheckEnabled = false,
            IsTextPredictionEnabled = false,
            // 报告只包含本次异常及其日志文件路径，不会叠加其它错误。
            Text = report
        };
        ScrollViewer.SetVerticalScrollBarVisibility(logBox, ScrollBarVisibility.Auto);
        ScrollViewer.SetHorizontalScrollBarVisibility(logBox, ScrollBarVisibility.Disabled);

        var openLogFolder = new HyperlinkButton
        {
            Content = AppLanguage.Get("ErrorReport.OpenLogFolder"),
            Padding = new Thickness(0)
        };
        openLogFolder.Click += (_, _) => OpenLogFolder();

        var status = new TextBlock
        {
            Text = "",
            Opacity = 0.8,
            Visibility = Visibility.Collapsed
        };

        var panel = new StackPanel
        {
            Spacing = 8,
            MinWidth = 640
        };
        panel.Children.Add(message);
        panel.Children.Add(logBox);
        panel.Children.Add(openLogFolder);
        panel.Children.Add(status);

        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = AppLanguage.Get("ErrorReport.Title"),
            Content = panel,
            PrimaryButtonText = AppLanguage.Get("ErrorReport.Send"),
            SecondaryButtonText = AppLanguage.Get("ErrorReport.Copy"),
            CloseButtonText = AppLanguage.Get("ErrorReport.Close"),
            DefaultButton = ContentDialogButton.Close
        };
        // 不能直接在 ContentDialog 上设 MaxWidth（会约束整个全屏遮罩宿主，导致弹窗偏左）；
        // 通过 ContentDialogMaxWidth 资源放宽内容卡片宽度，弹窗会自动在窗口正中对齐。
        dialog.Resources["ContentDialogMaxWidth"] = 760d;
        dialog.Resources["ContentDialogMaxHeight"] = 820d;

        dialog.SecondaryButtonClick += (_, args) =>
        {
            // 保持对话框打开，方便复制后继续点“前往 GitHub 报告”。
            args.Cancel = true;

            status.Visibility = Visibility.Visible;
            status.Text = CopyToClipboard(report)
                ? AppLanguage.Get("ErrorReport.Copied")
                : AppLanguage.Get("ErrorReport.CopyFailed");
        };

        dialog.PrimaryButtonClick += (_, _) =>
        {
            // 本次错误的完整报告放进剪贴板，并预填到 GitHub 新问题正文里。
            CopyToClipboard(report);

            string url = $"{IssuesUrl}" +
                $"?title={Uri.EscapeDataString("Unexpected error in ctripHotelMonitor")}" +
                $"&body={Uri.EscapeDataString(BuildIssueBody(report))}";
            _ = Launcher.LaunchUriAsync(new Uri(url));
        };

        await UiHelpers.ShowAnimatedDialogAsync(dialog);
    }

    /// <summary>
    /// GitHub 新问题正文：包含本次异常的堆栈与环境信息；过长时截断，避免 URL 被浏览器或 GitHub 拒绝。
    /// </summary>
    private static string BuildIssueBody(string report)
    {
        const int maxLength = 4000;

        string body = report.TrimEnd();
        if (body.Length > maxLength)
            body = body[..maxLength] + "\n\n... (truncated)";

        return body +
            "\n\n(The full log was copied to the clipboard; paste it below if more detail is needed.)" +
            $"\nLog folder: {Logger.DirectoryPath}";
    }

    private static bool CopyToClipboard(string text)
    {
        try
        {
            var package = new DataPackage();
            package.SetText(text);
            Clipboard.SetContent(package);
            Clipboard.Flush();
            return true;
        }
        catch (Exception exception)
        {
            Logger.Warn("Failed to copy log to clipboard", exception);
            return false;
        }
    }

    private static void OpenLogFolder()
    {
        try
        {
            Directory.CreateDirectory(Logger.DirectoryPath);
            _ = Launcher.LaunchFolderPathAsync(Logger.DirectoryPath);
        }
        catch (Exception exception)
        {
            Logger.Warn("Failed to open log folder", exception);
        }
    }
}
