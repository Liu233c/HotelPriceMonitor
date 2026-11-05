using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Core;

/// <summary>各页面共用的少量 UI 辅助方法。</summary>
internal static class UiHelpers
{
    /// <summary>弹出“退出携程账号”确认框，返回用户是否确认。</summary>
    public static async Task<bool> ConfirmSignOutAsync(XamlRoot? xamlRoot)
    {
        try
        {
            var dialog = new ContentDialog
        {
            Title = AppLanguage.Get("Account.SignOutTitle"),
            Content = AppLanguage.Get("Account.SignOutConfirm"),
            PrimaryButtonText = AppLanguage.Get("Account.SignOut"),
            CloseButtonText = AppLanguage.Get("Common.Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot
        };

            return await dialog.ShowAsync() == ContentDialogResult.Primary;
        }
        catch (Exception)
        {
            // 已有对话框打开或 XamlRoot 未就绪时直接忽略，避免 async void 未捕获异常导致崩溃。
            return false;
        }
    }

    /// <summary>仅在地址是 http/https 绝对地址时设置头像图片，否则清空。</summary>
    public static void SetProfilePicture(PersonPicture picture, string url)
    {
        if (!string.IsNullOrWhiteSpace(url) &&
            Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
            IsHttpUri(uri))
        {
            picture.ProfilePicture = new BitmapImage(uri);
            return;
        }

        picture.ProfilePicture = null;
    }

    public static bool IsHttpUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;

    /// <summary>字符串是否为 http/https 绝对地址。</summary>
    public static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && IsHttpUri(uri);

    /// <summary>是否只由数字组成（用于酒店 ID 输入校验）。</summary>
    public static bool IsDigitsOnly(string value)
    {
        if (value.Length == 0) return false;

        foreach (char character in value)
            if (character is < '0' or > '9')
                return false;

        return true;
    }

    /// <summary>携程域名判断（含子域）。</summary>
    public static bool IsCtripHost(string host) =>
        host.Equals("ctrip.com", StringComparison.OrdinalIgnoreCase) ||
        host.EndsWith(".ctrip.com", StringComparison.OrdinalIgnoreCase);

    /// <summary>按 Tag 选中 ComboBox 中的项（找不到时保持不变）。</summary>
    public static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if ((string)item.Tag == tag)
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    /// <summary>设置 ComboBox 中指定 Tag 项的本地化文本。</summary>
    public static void SetComboItemText(ComboBox combo, string tag, string resourceKey)
    {
        foreach (ComboBoxItem item in combo.Items)
            if ((string)item.Tag == tag)
                item.Content = AppLanguage.Get(resourceKey);
    }
}
