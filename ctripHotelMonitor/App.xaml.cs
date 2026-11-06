using ctripHotelMonitor.Push;
using ctripHotelMonitor.Ctrip;
using ctripHotelMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Microsoft.Windows.AppNotifications;
using System;
using System.IO;

namespace ctripHotelMonitor
{
    /// <summary>
    /// Provides application-specific behavior to supplement the default Application class.
    /// </summary>
    public partial class App : Application
    {
        private static readonly NotificationManager SharedNotifications = new();
        private static Window? _window;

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
            // 尽早接管未处理异常：记录完整日志并弹窗提示用户到 GitHub 上报。
            ErrorReporter.Install(this);

            CtripSession.Load();


            AppDomain.CurrentDomain.ProcessExit += (_, _) => SharedNotifications.Unregister();

            InitializeComponent();
        }

        /// <summary>
        /// Invoked when the application is launched.
        /// </summary>
        /// <param name="args">Details about the launch request and process.</param>
        protected override void OnLaunched(Microsoft.UI.Xaml.LaunchActivatedEventArgs args)
        {
            _window = new MainWindow();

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

        /// <summary>把主窗口唤到前台（与示例一致，用 CsWin32 生成的 SwitchToThisWindow）。</summary>
        public static void ToForeground()
        {
            if (_window is null) return;

            _window.DispatcherQueue.TryEnqueue(() =>
            {
                _window.Activate();
                Windows.Win32.Foundation.HWND hwnd = (Windows.Win32.Foundation.HWND)WinRT.Interop.WindowNative.GetWindowHandle(_window);
                Windows.Win32.PInvoke.SwitchToThisWindow(hwnd, true);
            });
        }
    }
}