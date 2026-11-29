using Microsoft.UI.Xaml;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using ctripHotelMonitor.Core;
using System;
using System.Collections.Generic;
using System.IO;

namespace ctripHotelMonitor.Push;

/// <summary>
/// 本地应用通知：构造/发送（AppToast）与注册/激活分发（NotificationManager）。
/// 写法参照官方示例 CsUnpackagedAppNotifications。
/// </summary>
internal static class AppToast
{
    /// <summary>通知场景标记，用于在点击时把通知分发到对应处理逻辑。</summary>
    public const int ScenarioId = 1;

    /// <summary>登录态过期提醒场景：点击通知或按钮后唤起主窗口并直达账号管理页。</summary>
    public const int SessionExpiredScenarioId = 2;

    public const string ScenarioTag = "scenarioId";

    /// <summary>发送一条通知，返回是否成功送出（有 Id 即认为成功）。</summary>
    public static bool SendToast(string title, string message, string? roomImageUrl = null)
    {
        try
        {
            var builder = new AppNotificationBuilder()
                .AddArgument("action", "ToastClick")
                .AddArgument(ScenarioTag, ScenarioId.ToString())
                .AddText(title)
                .AddText(message)
                .AddButton(new AppNotificationButton(AppLanguage.Get("Push.NotificationOpen"))
                    .AddArgument("action", "OpenApp")
                    .AddArgument(ScenarioTag, ScenarioId.ToString()));

            if (RoomImageUri(roomImageUrl) is Uri roomImage)
                builder.SetHeroImage(roomImage);

            // 自定义提示音由应用自己播放（通知的 SetAudioUri 只支持 ms-appx/ms-resource），这里静音避免双响。
            if (!string.IsNullOrEmpty(AppSettings.AlertSoundPath))
                builder.MuteAudio();

            AppNotification notification = builder.BuildNotification();
            AppNotificationManager.Default.Show(notification);
            return notification.Id != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>发送登录态过期提醒通知，带“前往登录”操作按钮。</summary>
    public static bool SendSessionExpiredToast(string title, string message)
    {
        try
        {
            var builder = new AppNotificationBuilder()
                .AddArgument("action", "OpenAccount")
                .AddArgument(ScenarioTag, SessionExpiredScenarioId.ToString())
                .AddText(title)
                .AddText(message)
                .AddButton(new AppNotificationButton(AppLanguage.Get("Push.SessionExpiredAction"))
                    .AddArgument("action", "OpenAccount")
                    .AddArgument(ScenarioTag, SessionExpiredScenarioId.ToString()));

            if (!string.IsNullOrEmpty(AppSettings.AlertSoundPath))
                builder.MuteAudio();

            AppNotification notification = builder.BuildNotification();
            AppNotificationManager.Default.Show(notification);
            return notification.Id != 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static void NotificationReceived(AppNotificationActivatedEventArgs args) => App.ToForeground();

    public static void SessionExpiredNotificationReceived(AppNotificationActivatedEventArgs args)
    {
        App.ToForeground();
        if (App.MainWindowInstance is MainWindow mainWindow)
            mainWindow.DispatcherQueue.TryEnqueue(mainWindow.NavigateToAccount);
    }

    private static Uri? RoomImageUri(string? roomImageUrl)
    {
        if (string.IsNullOrWhiteSpace(roomImageUrl)) return null;

        if (Uri.TryCreate(roomImageUrl, UriKind.Absolute, out Uri? remote) &&
            (remote.Scheme == Uri.UriSchemeHttps || remote.Scheme == Uri.UriSchemeHttp))
            return remote;

        if (File.Exists(roomImageUrl))
            return new Uri("file:///" + roomImageUrl.Replace('\\', '/'));

        return null;
    }
}

/// <summary>
/// 未打包应用的通知注册与激活分发：先挂接 NotificationInvoked 再 Register()，
/// 保证通知点击在当前进程内处理；退出时 Unregister()，避免残留注册。
/// </summary>
public sealed class NotificationManager
{
    private readonly Dictionary<int, Action<AppNotificationActivatedEventArgs>> _notificationHandlers;

    private bool _isRegistered;
    private bool _handlerAttached;

    public NotificationManager()
    {
        _notificationHandlers = new Dictionary<int, Action<AppNotificationActivatedEventArgs>>
        {
            [AppToast.ScenarioId] = AppToast.NotificationReceived,
            [AppToast.SessionExpiredScenarioId] = AppToast.SessionExpiredNotificationReceived
        };
    }

    public bool IsAvailable { get; private set; }

    /// <summary>注册失败原因，便于在界面上显示。</summary>
    public string LastError { get; private set; } = "";

    ~NotificationManager()
    {
        Unregister();
    }

    public void Init()
    {
        if (_isRegistered) return;

        try
        {
            AppNotificationManager notificationManager = AppNotificationManager.Default;

            // 必须在 Register() 之前挂接事件，否则通知点击会另起一个进程；只挂接一次，避免失败重试后重复订阅。
            if (!_handlerAttached)
            {
                notificationManager.NotificationInvoked += OnNotificationInvoked;
                _handlerAttached = true;
            }
            notificationManager.Register();

            _isRegistered = true;
            IsAvailable = true;
            LastError = "";
        }
        catch (Exception exception)
        {
            IsAvailable = false;
            LastError = $"Register 失败 0x{exception.HResult:X8} {Trim(exception.Message)}";
        }
    }

    public void Unregister()
    {
        if (!_isRegistered) return;

        try { AppNotificationManager.Default.Unregister(); } catch (Exception) { }
        _isRegistered = false;
    }

    /// <summary>应用由通知点击启动时，由 App.OnLaunched 调用。</summary>
    public void ProcessLaunchActivationArgs(AppNotificationActivatedEventArgs notificationActivatedEventArgs)
    {
        DispatchNotification(notificationActivatedEventArgs);
        App.ToForeground();
    }

    public bool DispatchNotification(AppNotificationActivatedEventArgs notificationActivatedEventArgs)
    {
        if (!notificationActivatedEventArgs.Arguments.TryGetValue(AppToast.ScenarioTag, out string? scenarioTag) ||
            string.IsNullOrEmpty(scenarioTag))
            return false;

        if (!int.TryParse(scenarioTag, out int scenarioId)) return false;
        if (!_notificationHandlers.TryGetValue(scenarioId, out Action<AppNotificationActivatedEventArgs>? handler)) return false;

        try
        {
            handler(notificationActivatedEventArgs);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private void OnNotificationInvoked(object? sender, AppNotificationActivatedEventArgs notificationActivatedEventArgs)
        => DispatchNotification(notificationActivatedEventArgs);

    private static string Trim(string message) =>
        message.Replace('\r', ' ').Replace('\n', ' ').Trim();
}
