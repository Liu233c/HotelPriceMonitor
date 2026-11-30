using HotelPriceMonitor.Core;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace HotelPriceMonitor.Push;

/// <summary>
/// 价格达标与登录态过期提醒：分发到 Windows 系统通知 / 提示音 / Gotify / 应用内浮层。
/// 同一价格只提醒一次；登录态过期每次失效周期仅主动提醒一次，重新登录后自动重置。
/// </summary>
internal static class PriceAlertService
{
    private static readonly object SoundGate = new();
    private static readonly object SessionAlertGate = new();
    private static MediaPlayer? _soundPlayer;
    private static bool _sessionExpiredNotified;

    /// <summary>重新登录或手动退出登录后重置登录过期提醒状态。</summary>
    public static void ResetSessionExpiredNotice()
    {
        lock (SessionAlertGate)
            _sessionExpiredNotified = false;
    }

    /// <summary>判断异常是否明确指示携程登录态已失效（HTTP 401 或接口返回登录过期业务错误）。</summary>
    public static bool IsSessionExpiredException(Exception exception)
    {
        if (exception is HttpRequestException { StatusCode: HttpStatusCode.Unauthorized })
            return true;

        if (exception is InvalidOperationException && !string.IsNullOrWhiteSpace(exception.Message))
        {
            string msg = exception.Message;
            return msg.Contains("未登录", StringComparison.OrdinalIgnoreCase) ||
                   msg.Contains("登录已过期", StringComparison.OrdinalIgnoreCase) ||
                   msg.Contains("登录失效", StringComparison.OrdinalIgnoreCase) ||
                   msg.Contains("请先登录", StringComparison.OrdinalIgnoreCase) ||
                   msg.Contains("重新登录", StringComparison.OrdinalIgnoreCase) ||
                   msg.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
                   msg.Contains("not login", StringComparison.OrdinalIgnoreCase) ||
                   msg.Contains("login expired", StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// 携程登录态过期主动提醒：同一失效周期仅触发一次，同时发送应用内提示、系统通知（含“前往登录”按钮）、
    /// 提示音、Gotify 与任务栏未读角标。
    /// </summary>
    public static bool NotifySessionExpired(string? reason = null)
    {
        lock (SessionAlertGate)
        {
            if (_sessionExpiredNotified)
                return false;
            _sessionExpiredNotified = true;
        }

        Logger.Warn(string.IsNullOrWhiteSpace(reason)
            ? "Ctrip session expired; notifying user."
            : $"Ctrip session expired ({reason}); notifying user.");

        string title = AppLanguage.Get("Push.SessionExpiredTitle");
        string message = AppLanguage.Get("Push.SessionExpiredMessage");

        if (App.MainWindowInstance is MainWindow mainWindow)
        {
            mainWindow.DispatcherQueue.TryEnqueue(mainWindow.ShowSessionExpiredDialog);
        }

        bool toastEnabled = AppSettings.SystemNotificationEnabled;
        bool soundEnabled = !string.IsNullOrEmpty(AppSettings.AlertSoundPath) && File.Exists(AppSettings.AlertSoundPath);
        bool gotifyEnabled = AppSettings.GotifyNotificationEnabled &&
                             AppSettings.GotifyToken.Length > 0 &&
                             GotifyPushClient.TryCreateMessageUri(AppSettings.GotifyServerUrl, out _);

        if (toastEnabled)
        {
            if (!App.Notifications.IsAvailable) App.Notifications.Init();
            if (App.Notifications.IsAvailable)
                AppToast.SendSessionExpiredToast(title, message);
        }

        if (soundEnabled) PlayAlertSound();

        if (gotifyEnabled) _ = SendGotifyAsync(title, message);

        TaskbarBadgeService.OnPushSent();
        return true;
    }

    /// <summary>
    /// 需要提醒时立即分发，并返回是否真的发出了提醒。
    /// 三个通道（系统通知 / 提示音 / Gotify）都关闭时不提醒，也不记住该价格，之后打开开关仍可补发。
    /// </summary>
    public static bool TryNotify(WatchedRoomRecord record, string priceText)
    {
        double price = WatchedRoomStore.ParsePrice(priceText);
        if (price <= 0 || record.ExpectedPrice <= 0) return false;

        if (price > record.ExpectedPrice)
        {
            // 已回到预期价之上：清掉上次提醒价，之后再降下来（即使还是同一个价格）也会重新提醒。
            record.LastNotifiedPrice = 0;
            return false;
        }

        // 同价不重复；0.005 用来容忍浮点误差。
        if (Math.Abs(price - record.LastNotifiedPrice) < 0.005) return false;

        string hotel = HotelDisplayName(record);
        string priceDisplay = priceText.Trim();
        string title = AppLanguage.Get("Push.AlertTitle");
        string notSet = AppLanguage.Get("Common.NotSet");
        string stayIn = record.CheckIn.Length > 0 ? record.CheckIn : notSet;
        string stayOut = record.CheckOut.Length > 0 ? record.CheckOut : notSet;
        string message = AppLanguage.Format(
            "Push.AlertMessage",
            hotel,
            record.Name,
            stayIn,
            stayOut,
            priceDisplay,
            record.ExpectedPrice.ToString("0.##", CultureInfo.InvariantCulture));

        if (!TryDispatchAlert(title, message, record.ImageUrl)) return false;

        record.LastNotifiedPrice = price;
        return true;
    }

    /// <summary>
    /// 售空房型恢复可订时的有房提醒：每次由“售空→可订”仅提醒一次；若再次售空并恢复可订则会重新触发。
    /// </summary>
    public static bool TryNotifyAvailability(WatchedRoomRecord record, string priceText)
    {
        if (!record.IsAvailabilityAlert || record.LastNotifiedPrice > 0) return false;

        string hotel = HotelDisplayName(record);
        string priceDisplay = string.IsNullOrWhiteSpace(priceText)
            ? AppLanguage.Get("Price.PriceUnavailable")
            : priceText.Trim();
        string title = AppLanguage.Get("Price.AvailabilityAlertTitle");
        string notSet = AppLanguage.Get("Common.NotSet");
        string stayIn = record.CheckIn.Length > 0 ? record.CheckIn : notSet;
        string stayOut = record.CheckOut.Length > 0 ? record.CheckOut : notSet;
        string message = AppLanguage.Format(
            "Price.AvailabilityAlertMessage",
            hotel,
            record.Name,
            stayIn,
            stayOut,
            priceDisplay);

        if (!TryDispatchAlert(title, message, record.ImageUrl)) return false;

        double parsed = WatchedRoomStore.ParsePrice(priceText);
        record.LastNotifiedPrice = parsed > 0 ? parsed : 1;
        return true;
    }

    private static bool TryDispatchAlert(string title, string message, string? imageUrl)
    {
        bool toastEnabled = AppSettings.SystemNotificationEnabled;
        bool soundEnabled = !string.IsNullOrEmpty(AppSettings.AlertSoundPath) && File.Exists(AppSettings.AlertSoundPath);
        bool gotifyEnabled = AppSettings.GotifyNotificationEnabled &&
                             AppSettings.GotifyToken.Length > 0 &&
                             GotifyPushClient.TryCreateMessageUri(AppSettings.GotifyServerUrl, out _);

        if (!toastEnabled && !soundEnabled && !gotifyEnabled) return false;

        if (toastEnabled)
        {
            // 通知注册在启动首帧后才做；如果提醒来得更早，这里补一次注册。
            if (!App.Notifications.IsAvailable) App.Notifications.Init();
            if (App.Notifications.IsAvailable)
                AppToast.SendToast(title, message, imageUrl);
        }

        if (soundEnabled) PlayAlertSound();

        if (gotifyEnabled) _ = SendGotifyAsync(title, message);

        TaskbarBadgeService.OnPushSent();
        return true;
    }

    /// <summary>通知标题/正文里显示酒店名；没有名称时退回酒店 ID。</summary>
    public static string HotelDisplayName(WatchedRoomRecord record) =>
        record.HotelName.Length > 0
            ? record.HotelName
            : AppLanguage.Format("Push.AlertHotelFallback", record.HotelId);

    /// <summary>播放设置里选择的提示音（供价格提醒与推送测试页共用）。</summary>
    public static void PlayAlertSound()
    {
        string path = AppSettings.AlertSoundPath;
        if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;

        try
        {
            lock (SoundGate)
            {
                _soundPlayer ??= new MediaPlayer();
                _soundPlayer.Source = MediaSource.CreateFromUri(new Uri(path));
                _soundPlayer.Play();
            }
        }
        catch (Exception)
        {
            // 音频设备不可用等情况下静默失败，不影响监控。
        }
    }

    /// <summary>释放全局提示音播放器（重置提示音或应用退出时调用）。</summary>
    public static void DisposeSoundPlayer()
    {
        lock (SoundGate)
        {
            try { _soundPlayer?.Dispose(); } catch (Exception) { }
            _soundPlayer = null;
        }
    }

    private static async Task SendGotifyAsync(string title, string message)
    {
        try
        {
            await GotifyPushClient.SendMessageAsync(
                AppSettings.GotifyServerUrl,
                AppSettings.GotifyToken,
                title,
                message,
                AppSettings.GotifyPriority);
        }
        catch (Exception)
        {
            // 推送失败不打断监控；可在消息推送页用“测试推送”排查配置。
        }
    }
}
