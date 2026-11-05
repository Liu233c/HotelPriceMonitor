using ctripHotelMonitor.Core;
using System;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using Windows.Media.Core;
using Windows.Media.Playback;

namespace ctripHotelMonitor.Push;

/// <summary>
/// 价格达标提醒：判断“新价格低于预期价”，再分发到 Windows 系统通知 / 提示音 / Gotify。
/// 同一价格只提醒一次；价格继续下降时会再次提醒，避免每轮刷新都重复弹窗。
/// </summary>
internal static class PriceAlertService
{
    private static readonly object SoundGate = new();
    private static MediaPlayer? _soundPlayer;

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

        bool toastEnabled = AppSettings.SystemNotificationEnabled;
        bool soundEnabled = !string.IsNullOrEmpty(AppSettings.AlertSoundPath) && File.Exists(AppSettings.AlertSoundPath);
        bool gotifyEnabled = AppSettings.GotifyNotificationEnabled &&
                             AppSettings.GotifyToken.Length > 0 &&
                             GotifyPushClient.TryCreateMessageUri(AppSettings.GotifyServerUrl, out _);

        if (!toastEnabled && !soundEnabled && !gotifyEnabled) return false;

        record.LastNotifiedPrice = price;

        string hotel = HotelDisplayName(record);
        string priceDisplay = priceText.Trim();
        string title = AppLanguage.Format("Push.AlertTitle", hotel, record.Name, priceDisplay);
        string message = AppLanguage.Format(
            "Push.AlertMessage",
            hotel,
            record.Name,
            priceDisplay,
            record.ExpectedPrice.ToString("0.##", CultureInfo.InvariantCulture),
            record.Details.Trim());

        if (toastEnabled)
        {
            // 通知注册在启动首帧后才做；如果提醒来得更早，这里补一次注册。
            if (!App.Notifications.IsAvailable) App.Notifications.Init();
            if (App.Notifications.IsAvailable)
                AppToast.SendToast(title, message);
        }

        if (soundEnabled) PlayAlertSound();

        if (gotifyEnabled) _ = SendGotifyAsync(title, message);

        return true;
    }

    /// <summary>通知标题/正文里显示酒店名；没有名称时退回酒店 ID。</summary>
    public static string HotelDisplayName(WatchedRoomRecord record) =>
        record.HotelName.Length > 0
            ? record.HotelName
            : AppLanguage.Format("Push.AlertHotelFallback", record.HotelId);

    private static void PlayAlertSound()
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
