using HotelPriceMonitor.Push;
using HotelPriceMonitor.Ctrip;
using HotelPriceMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;

namespace HotelPriceMonitor
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private static readonly NotificationManager SharedNotifications = new();
        private static Window? _window;
        private readonly Task? _sessionPreloadTask;

        public Window? MainWindow => _window;

        /// <summary>供文件选择器等 WinRT 互操作使用的窗口引用。</summary>
        public static Window? MainWindowInstance => _window;

        /// <summary>通知注册与激活分发（写法参照官方 CsUnpackagedAppNotifications 示例）。</summary>
        public static NotificationManager Notifications => SharedNotifications;

        /// <summary>通知注册较慢（约 300ms），延迟到首帧之后执行。</summary>
        public static void InitNotifications() => SharedNotifications.Init();

        /// <summary>
        /// Initializes the singleton application object.  This is the first line of authored code
        /// executed, and as such is the logical equivalent of main() or WinMain().
        /// </summary>
        public App()
        {
            try
            {
#if DEBUG
                if (Environment.GetEnvironmentVariable("CTRIP_TEST_STARTUP_FAILURE") == "1")
                    throw new InvalidOperationException("启动测试：外层异常", new InvalidOperationException("启动测试：内层异常"));
#endif

                // 尽早接管未处理异常：记录完整日志并弹窗提示用户到 GitHub 上报。
                ErrorReporter.Install(this);

                // 会话读盘 + DPAPI 解密与 WinUI XAML 资源初始化并发执行，减少冷启动关键路径等待。
                _sessionPreloadTask = Task.Run(CtripSession.Load);

                AppDomain.CurrentDomain.ProcessExit += (_, _) => SharedNotifications.Unregister();

                InitializeComponent();
            }
            catch (Exception ex)
            {
                // 此时 WinUI 可能尚未初始化完成，只能用原生 MessageBox 报错。
                ShowStartupFailure(ex);
            }
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            try
            {
                _sessionPreloadTask?.GetAwaiter().GetResult();
                _window = new MainWindow();
            }
            catch (Exception ex)
            {
                ShowStartupFailure(ex);
                return;
            }

            // 先让窗口显出来，再做激活参数检查，缩短可交互时间。
            _window.Activate();
            Logger.Info("Main window launched.");

            // 上次运行因后台线程未处理异常而结束时，窗口就绪后提示用户上报。
            ErrorReporter.ReportPendingCrashWhenReady();

            // 与示例一致：检查是否由通知点击启动，并据此处理激活参数。
            AppInstance currentInstance = AppInstance.GetCurrent();
            if (currentInstance.IsCurrent)
            {
                AppActivationArguments activationArgs = currentInstance.GetActivatedEventArgs();
                if (activationArgs?.Kind == ExtendedActivationKind.AppNotification &&
                    activationArgs.Data is AppNotificationActivatedEventArgs notificationArgs)
                {
                    SharedNotifications.ProcessLaunchActivationArgs(notificationArgs);
                }
            }
        }

        /// <summary>
        /// XAML/窗口初始化失败时用 user32 原生 MessageBox 报错；此时 WinUI 可能尚未初始化，不能使用 ContentDialog。
        /// 弹窗会带上完整异常链和堆栈首帧，便于用户截图上报（TypeInitializationException 本身不包含失败类型）。
        /// </summary>
        private static void ShowStartupFailure(Exception exception)
        {
            try { Logger.Error("Startup failure", exception); } catch (Exception) { }

            string logPath = "";
            try { logPath = Logger.SessionLogPath; } catch (Exception) { }

            // 启动早期 Logger 本身也可能不可用；用最原始的 File API 再落一份，
            // 保证用户至少能看到一条非空启动失败日志。
            string fallbackLog = WriteFallbackStartupLog(exception);
            if (string.IsNullOrEmpty(logPath)) logPath = fallbackLog;

            string message = BuildStartupFailureText(exception, logPath);
            if (!string.IsNullOrEmpty(fallbackLog))
                message += "\n启动失败日志：" + fallbackLog;

            try
            {
                int result = MessageBoxW(IntPtr.Zero, message, "HotelPriceMonitor 启动失败", 0x00000010 | 0x00040000 | 0x00010000);
                try { Logger.Info($"Startup failure dialog closed, result={result}, lastError={Marshal.GetLastWin32Error()}"); } catch (Exception) { }
            }
            catch (Exception)
            {
            }

            Environment.Exit(1);
        }

        /// <summary>Logger 不可用时的最后兜底日志，不依赖任何静态初始化。</summary>
        private static string WriteFallbackStartupLog(Exception exception)
        {
            try
            {
                string directory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "HotelPriceMonitor", "Logs");
                Directory.CreateDirectory(directory);
                string path = Path.Combine(directory, $"startup-failure-{DateTime.Now:yyyyMMdd-HHmmss}.log");
                File.AppendAllText(path,
                    $"Time: {DateTimeOffset.Now:O}\r\nOS: {Environment.OSVersion}\r\n{exception}\r\n",
                    new System.Text.UTF8Encoding(false));
                return path;
            }
            catch (Exception)
            {
                return "";
            }
        }

        /// <summary>把异常链（最外层 → InnerException）、HResult、堆栈首帧、系统版本和日志路径拼成可截图的文本。</summary>
        private static string BuildStartupFailureText(Exception exception, string logPath)
        {
            var builder = new StringBuilder();
            builder.AppendLine("应用启动失败：");
            builder.AppendLine();

            int depth = 0;
            for (Exception? current = exception; current is not null && depth < 5; current = current.InnerException, depth++)
            {
                if (depth > 0) builder.Append("---> ");
                builder.Append(current.GetType().FullName);
                if (current.HResult != 0)
                    builder.Append(" (0x").Append(current.HResult.ToString("X8")).Append(')');
                builder.AppendLine();
                builder.AppendLine(current.Message);

                if (!string.IsNullOrWhiteSpace(current.StackTrace))
                {
                    foreach (string frame in current.StackTrace
                                 .Split('\n')
                                 .Where(line => !string.IsNullOrWhiteSpace(line))
                                 .Take(4))
                        builder.AppendLine(frame.TrimEnd());
                }

                builder.AppendLine();
            }

            builder.Append("系统：").AppendLine(Environment.OSVersion.VersionString);
            if (!string.IsNullOrEmpty(logPath)) builder.Append("日志：").AppendLine(logPath);

            string text = builder.ToString().TrimEnd();
            const int maxLength = 3500;
            return text.Length > maxLength ? text[..maxLength] + "\n…" : text;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);

        [DllImport("user32.dll")]
        private static extern void SwitchToThisWindow(IntPtr hWnd, [MarshalAs(UnmanagedType.Bool)] bool turnOn);

        /// <summary>把主窗口唤到前台。</summary>
        public static void ToForeground()
        {
            if (_window is null) return;

            _window.DispatcherQueue.TryEnqueue(() =>
            {
                _window.Activate();
                IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(_window);
                if (hwnd != IntPtr.Zero)
                    SwitchToThisWindow(hwnd, true);
            });
        }
    }
}
