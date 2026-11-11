using System.Collections.Generic;
using ctripHotelMonitor.Core;
using ctripHotelMonitor.Ctrip;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System;
using System.Globalization;

namespace ctripHotelMonitor.Pages;

public sealed partial class SettingsPage : Page, ILocalizedPage
{
    private bool _isLoading = true;

    public SettingsPage()
    {
        InitializeComponent();

        ApplyLanguage();

        // 启动时从本地设置恢复界面，加载期间不触发保存。
        UiHelpers.SelectComboByTag(ThemeComboBox, AppSettings.Theme);
        UiHelpers.SelectComboByTag(LanguageComboBox, AppSettings.Language);

        HistoryToggle.IsOn = AppSettings.RecordHistory;
        ChartAnimationToggle.IsOn = AppSettings.ChartAnimation;
        EncryptCookiesToggle.IsOn = AppSettings.EncryptCookies;
        CloseToTrayToggle.IsOn = AppSettings.CloseToTray;

        _isLoading = false;
    }

    public void ApplyLanguage()
    {
        SettingsTitleText.Text = AppLanguage.Get("SettingsTitle.Text");
        AppearanceHeadingText.Text = AppLanguage.Get("AppearanceHeading.Text");
        HistoryHeadingText.Text = AppLanguage.Get("HistoryHeading.Text");
        ThemeCard.Header = AppLanguage.Get("ThemeSetting.Header");
        ThemeCard.Description = AppLanguage.Get("ThemeSetting.Description");
        LanguageCard.Header = AppLanguage.Get("LanguageSetting.Header");
        LanguageCard.Description = AppLanguage.Get("LanguageSetting.Description");
        HistoryToggleCard.Header = AppLanguage.Get("HistoryToggleCard.Header");
        HistoryToggleCard.Description = AppLanguage.Get("HistoryToggleCard.Description");
        ChartAnimationCard.Header = AppLanguage.Get("ChartAnimationCard.Header");
        ChartAnimationCard.Description = AppLanguage.Get("ChartAnimationCard.Description");
        ChartAnimationToggle.OnContent = AppLanguage.Get("ChartAnimation.OnContent");
        ChartAnimationToggle.OffContent = AppLanguage.Get("ChartAnimation.OffContent");
        HistoryToggle.OnContent = AppLanguage.Get("HistoryToggle.OnContent");
        HistoryToggle.OffContent = AppLanguage.Get("HistoryToggle.OffContent");
        ClearHistoryCard.Header = AppLanguage.Get("ClearHistoryCard.Header");
        ClearHistoryCard.Description = AppLanguage.Get("ClearHistoryCard.Description");
        ClearHistoryButton.Content = AppLanguage.Get("ClearHistoryButton.Content");
        ExportHistoryCard.Header = AppLanguage.Get("ExportHistoryCard.Header");
        ExportHistoryCard.Description = AppLanguage.Get("ExportHistoryCard.Description");
        ExportHistoryButton.Content = AppLanguage.Get("ExportHistoryButton.Content");
        SecurityHeadingText.Text = AppLanguage.Get("SecurityHeading.Text");
        CookieEncryptionCard.Header = AppLanguage.Get("CookieEncryptionCard.Header");
        CookieEncryptionCard.Description = AppLanguage.Get("CookieEncryptionCard.Description");
        EncryptCookiesToggle.OnContent = AppLanguage.Get("CookieEncryption.OnContent");
        EncryptCookiesToggle.OffContent = AppLanguage.Get("CookieEncryption.OffContent");
        CloseToTrayCard.Header = AppLanguage.Get("CloseToTrayCard.Header");
        CloseToTrayCard.Description = AppLanguage.Get("CloseToTrayCard.Description");
        CloseToTrayToggle.OnContent = AppLanguage.Get("CloseToTray.OnContent");
        CloseToTrayToggle.OffContent = AppLanguage.Get("CloseToTray.OffContent");
        AboutHeadingText.Text = AppLanguage.Get("AboutHeading.Text");
        PrivacyCard.Header = AppLanguage.Get("PrivacyCard.Header");
        PrivacyCard.Description = AppLanguage.Get("PrivacyCard.Description");
        PrivacyButton.Content = AppLanguage.Get("PrivacyButton.Content");
        RepositoryCard.Header = AppLanguage.Get("RepositoryCard.Header");
        RepositoryCard.Description = AppLanguage.Get("RepositoryCard.Description");
        RepositoryButton.Content = AppLanguage.Get("RepositoryButton.Content");
        TestErrorCard.Header = AppLanguage.Get("TestErrorCard.Header");
        TestErrorCard.Description = AppLanguage.Get("TestErrorCard.Description");
        TestErrorButton.Content = AppLanguage.Get("TestErrorButton.Content");
        UiHelpers.SetComboItemText(ThemeComboBox, "Default", "ThemeSystem.Content");
        UiHelpers.SetComboItemText(ThemeComboBox, "Light", "ThemeLight.Content");
        UiHelpers.SetComboItemText(ThemeComboBox, "Dark", "ThemeDark.Content");
        UiHelpers.SetComboItemText(LanguageComboBox, "en-US", "LanguageEnglish.Content");
        UiHelpers.SetComboItemText(LanguageComboBox, "zh-CN", "LanguageChinese.Content");
    }

    private bool _clearingHistory;

    private void ChartAnimationToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        AppSettings.SaveChartAnimation(ChartAnimationToggle.IsOn);
    }

    /// <summary>打开隐私政策网页。</summary>
    private async void PrivacyButton_Click(object sender, RoutedEventArgs e) =>
        await AppLinks.OpenAsync(AppLinks.PrivacyPolicy);

    /// <summary>打开 GitHub 项目仓库。</summary>
    private async void RepositoryButton_Click(object sender, RoutedEventArgs e) =>
        await AppLinks.OpenAsync(AppLinks.Repository);

    /// <summary>
    /// 测试按钮：故意抛出未捕获异常，完整走一遍全局错误处理（日志 → 弹窗 → 复制/GitHub 上报）。
    /// </summary>
    private void TestErrorButton_Click(object sender, RoutedEventArgs e)
    {
        throw new InvalidOperationException(
            "Simulated unexpected error: test button on the Settings page (this error is intentional).");
    }

    private async void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        // 防重入：连点会让 ContentDialog 二次 ShowAsync 抛异常，进而把应用直接打闪退。
        if (_clearingHistory) return;
        _clearingHistory = true;
        if (sender is Button clearButton) clearButton.IsEnabled = false;

        try
        {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Get("ClearHistoryCard.Header"),
            Content = AppLanguage.Get("ClearHistoryConfirm"),
            PrimaryButtonText = AppLanguage.Get("ClearHistoryButton.Content"),
            CloseButtonText = AppLanguage.Get("Common.Cancel"),
            DefaultButton = ContentDialogButton.Close
        };

        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;

        WatchedRoomStore.ClearAllSamples();
        HistoryPage.RefreshFromStore();
        }
        finally
        {
            _clearingHistory = false;
            if (sender is Button restoreButton) restoreButton.IsEnabled = true;
        }
    }

    private async void ExportHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<HistoryRow> rows = HistoryExporter.BuildRows();
        if (rows.Count == 0) return;

        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = $"ctrip-history-{DateTime.Now:yyyyMMdd-HHmm}"
        };
        picker.FileTypeChoices.Add("CSV", new List<string> { ".csv" });

        WinRT.Interop.InitializeWithWindow.Initialize(
            picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance));

        Windows.Storage.StorageFile? file = await picker.PickSaveFileAsync();
        if (file is null) return;

        await HistoryExporter.WriteCsvAsync(file.Path, rows);
    }

    private void HistoryToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isLoading)
            AppSettings.SaveRecordHistory(HistoryToggle.IsOn);
    }

    /// <summary>切换 Cookie 是否加密保存，并按新格式立即重写本地会话文件。</summary>
    private void EncryptCookiesToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;

        AppSettings.SaveEncryptCookies(EncryptCookiesToggle.IsOn);
        CtripSession.Repersist();
    }

    private void CloseToTrayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        AppSettings.SaveCloseToTray(CloseToTrayToggle.IsOn);
    }


    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || LanguageComboBox.SelectedItem is not ComboBoxItem item)
            return;
        AppLanguage.Set((string)item.Tag);
        (Application.Current as App)?.MainWindow?.DispatcherQueue.TryEnqueue(() =>
        {
            if ((Application.Current as App)?.MainWindow is MainWindow window)
                window.ApplyLanguage();
        });
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || ThemeComboBox.SelectedItem is not ComboBoxItem item)
            return;

        string theme = (string)item.Tag;
        AppSettings.SaveTheme(theme);
        ElementTheme selectedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        if ((Application.Current as App)?.MainWindow is MainWindow window)
            window.ApplyTheme(selectedTheme);
    }
}

