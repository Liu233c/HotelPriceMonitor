using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Core;

/// <summary>应用对外链接：隐私政策与项目仓库。</summary>
internal static class AppLinks
{
    private const string PrivacyPolicyChinese = "https://liu233c.github.io/ctripHotelMonitor/privacy.html";
    private const string PrivacyPolicyEnglish = "https://liu233c.github.io/ctripHotelMonitor/privacy-en.html";

    /// <summary>按当前界面语言打开对应的隐私政策页面。</summary>
    public static string PrivacyPolicy =>
        AppLanguage.Selected.StartsWith("en", StringComparison.OrdinalIgnoreCase)
            ? PrivacyPolicyEnglish
            : PrivacyPolicyChinese;

    public const string Repository = "https://github.com/Liu233c/ctripHotelMonitor";

    public static async Task OpenAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri)) return;

        try
        {
            if (await Windows.System.Launcher.LaunchUriAsync(uri)) return;
        }
        catch (Exception)
        {
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception)
        {
        }
    }
}
