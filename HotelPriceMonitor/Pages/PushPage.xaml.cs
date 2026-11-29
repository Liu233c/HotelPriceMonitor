using HotelPriceMonitor.Push;
using HotelPriceMonitor.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Threading.Tasks;
using Windows.Storage.Pickers;

namespace HotelPriceMonitor.Pages;

/// <summary>消息推送页：Windows 系统通知与提示音配置、Gotify 推送配置。所有改动自动保存。</summary>
public sealed partial class PushPage : Page, ILocalizedPage
{
    /// <summary>MediaPlayer（Media Foundation）支持的常见音频格式。</summary>
    private static readonly string[] SupportedSoundExtensions = { ".mp3", ".wav", ".wma", ".m4a", ".aac", ".flac" };

    private bool _isLoading = true;
    private string? _statusKey;
    private string? _statusDetail;

    public PushPage()
    {
        InitializeComponent();
        ApplyLanguage();

        // 启动时恢复已保存的推送设置。
        GotifyURLBox.Text = AppSettings.GotifyServerUrl;
        GotifyTokenBox.Password = AppSettings.GotifyToken;
        PriorityCombo.SelectedIndex = AppSettings.GotifyPriority;
        UseGotifyPush.IsOn = AppSettings.GotifyNotificationEnabled;

        UseNotification.IsOn = AppSettings.SystemNotificationEnabled;
        ShowSoundFileName(AppSettings.AlertSoundPath);

        _isLoading = false;
    }

    private void PushSettingsPanel_Loaded(object sender, RoutedEventArgs e)
    {
        UiHelpers.PlayStaggeredVerticalEntrance(PushSettingsPanel);
    }

    /// <summary>托盘菜单切换了 Windows / Gotify 通知后，同步本页的开关状态。</summary>
    public void SyncNotificationState()
    {
        bool previous = _isLoading;
        _isLoading = true;

        UseNotification.IsOn = AppSettings.SystemNotificationEnabled;
        UseGotifyPush.IsOn = AppSettings.GotifyNotificationEnabled;

        _isLoading = previous;
    }

    public void ApplyLanguage()
    {
        PageTitle.Text = AppLanguage.Get("PushTitle.Text");
        LocalNotificationHeading.Text = AppLanguage.Get("PushLocalHeading.Text");
        SystemNotificationCard.Header = AppLanguage.Get("PushSystemNotification.Header");
        SystemNotificationCard.Description = AppLanguage.Get("PushSystemNotification.Description");
        UseNotification.OnContent = AppLanguage.Get("PushEnabled");
        UseNotification.OffContent = AppLanguage.Get("PushDisabled");
        SoundCard.Header = AppLanguage.Get("PushSound.Header");
        SoundCard.Description = AppLanguage.Get("PushSound.Description");
        SelectFileButton.Content = AppLanguage.Get("PushSelectFile");
        ResetSoundButton.Content = AppLanguage.Get("PushResetSound");
        TestLocalNotificationButton.Content = AppLanguage.Get("PushTestWindows");
        GotifyHeading.Text = AppLanguage.Get("PushGotifyHeading.Text");
        GotifyNotifyCard.Header = AppLanguage.Get("PushGotifyNotification.Header");
        GotifyNotifyCard.Description = AppLanguage.Get("PushGotifyNotification.Description");
        UseGotifyPush.OnContent = AppLanguage.Get("PushEnabled");
        UseGotifyPush.OffContent = AppLanguage.Get("PushDisabled");
        ServerUrlCard.Header = AppLanguage.Get("PushServerUrl.Header");
        ServerUrlCard.Description = AppLanguage.Get("PushServerUrl.Description");
        TokenCard.Header = AppLanguage.Get("PushToken.Header");
        TokenCard.Description = AppLanguage.Get("PushToken.Description");
        PriorityCard.Header = AppLanguage.Get("PushPriority.Header");
        PriorityCard.Description = AppLanguage.Get("PushPriority.Description");
        TestPushButton.Content = AppLanguage.Get("PushTest");
        ShowSoundFileName(AppSettings.AlertSoundPath);
        if (_statusKey is not null)
            SetGotifyStatus(_statusKey, _statusDetail);
    }

    private void ShowSoundFileName(string path)
    {
        bool hasSound = !string.IsNullOrEmpty(path);
        SoundFileName.Text = hasSound
            ? Path.GetFileName(path)
            : AppLanguage.Get("PushNoSound");
        ResetSoundButton.IsEnabled = hasSound;
    }

    // ---- 系统通知与提示音（自动保存） ----

    private void UseNotification_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isLoading) AppSettings.SaveSystemNotificationEnabled(UseNotification.IsOn);
    }

    private async void SelectFileButton_Click(object sender, RoutedEventArgs e)
    {
        var picker = new FileOpenPicker();
        foreach (string extension in SupportedSoundExtensions)
            picker.FileTypeFilter.Add(extension);

        // 未打包应用需要把选择器关联到当前窗口。
        if ((Application.Current as App)?.MainWindow is Window window)
            WinRT.Interop.InitializeWithWindow.Initialize(picker, WinRT.Interop.WindowNative.GetWindowHandle(window));

        Windows.Storage.StorageFile? file;
        try
        {
            file = await picker.PickSingleFileAsync();
        }
        catch (Exception)
        {
            return;
        }

        if (file is null) return;

        AppSettings.SaveAlertSoundPath(file.Path);
        ShowSoundFileName(file.Path);
    }

    private void ResetSoundButton_Click(object sender, RoutedEventArgs e)
    {
        AppSettings.SaveAlertSoundPath("");
        PriceAlertService.DisposeSoundPlayer();
        ShowSoundFileName("");
    }

    private void TestLocalNotificationButton_Click(object sender, RoutedEventArgs e)
    {
        TestLocalNotificationButton.IsEnabled = false;
        try
        {
            if (!App.Notifications.IsAvailable)
                App.Notifications.Init();

            if (!App.Notifications.IsAvailable)
            {
                SetGotifyStatus("Push.WindowsUnavailable", App.Notifications.LastError);
                return;
            }

            bool shown = AppToast.SendToast(
                AppLanguage.Get("Push.WindowsTestTitle"),
                AppLanguage.Get("Push.WindowsTestMessage"));

            PriceAlertService.PlayAlertSound();
            if (shown) SetGotifyStatus("Push.WindowsTestSuccess");
            else SetGotifyStatus("Push.WindowsTestFailedDetail", App.Notifications.LastError);
        }
        finally
        {
            TestLocalNotificationButton.IsEnabled = true;
        }
    }

    // ---- Gotify 推送（自动保存） ----

    private void GotifyURLBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!_isLoading) AppSettings.SaveGotifyServerUrl(GotifyURLBox.Text);
    }

    private void UseGotifyPush_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        AppSettings.SaveGotifyNotificationEnabled(UseGotifyPush.IsOn);

        if (UseGotifyPush.IsOn &&
            (!GotifyPushClient.TryCreateMessageUri(GotifyURLBox.Text.Trim(), out _) ||
             GotifyTokenBox.Password.Trim().Length == 0))
        {
            if ((Application.Current as App)?.MainWindow is MainWindow mainWindow)
            {
                mainWindow.ShowGrowl(
                    AppLanguage.Get("Push.GotifyNotConfiguredTitle"),
                    AppLanguage.Get("Push.GotifyNotConfiguredMessage"),
                    InfoBarSeverity.Warning);
            }
        }
    }

    private void GotifyTokenBox_PasswordChanged(object sender, RoutedEventArgs e)
    {
        if (!_isLoading) AppSettings.SaveGotifyToken(GotifyTokenBox.Password);
    }

    private void PriorityCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_isLoading) AppSettings.SaveGotifyPriority(GetPriority());
    }

    private async void TestPushButton_Click(object sender, RoutedEventArgs e)
    {
        string serverUrl = GotifyURLBox.Text.Trim();
        string token = GotifyTokenBox.Password.Trim();
        if (!GotifyPushClient.TryCreateMessageUri(serverUrl, out _) || token.Length == 0)
        {
            SetGotifyStatus("Push.GotifyConfigurationInvalid");
            return;
        }

        TestPushButton.IsEnabled = false;
        try
        {
            await GotifyPushClient.SendMessageAsync(
                serverUrl,
                token,
                AppLanguage.Get("Push.GotifyTestTitle"),
                AppLanguage.Get("Push.GotifyTestMessage"),
                GetPriority());
            SetGotifyStatus("Push.GotifyTestSuccess");
        }
        catch (GotifyPushException exception)
        {
            SetGotifyStatus("Push.GotifyHttpError", ((int)exception.StatusCode).ToString(CultureInfo.InvariantCulture));
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or ArgumentException)
        {
            SetGotifyStatus(GotifyPushClient.GetFailureResourceKey(exception));
        }
        finally
        {
            TestPushButton.IsEnabled = true;
        }
    }

    private int GetPriority()
    {
        return PriorityCombo.SelectedItem is ComboBoxItem { Content: string value } &&
               int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int priority)
            ? Math.Clamp(priority, 0, 10)
            : 5;
    }

    private void SetGotifyStatus(string key, string? detail = null)
    {
        _statusKey = key;
        _statusDetail = detail;
        GotifyStatusText.Text = string.IsNullOrEmpty(detail)
            ? AppLanguage.Get(key)
            : AppLanguage.Format(key, detail);
    }
}
