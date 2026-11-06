using System;
using System.Diagnostics;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Core;

/// <summary>应用对外链接：隐私政策与项目仓库。</summary>
internal static class AppLinks
{
    public const string PrivacyPolicy = "https://liu233c.github.io/ctripHotelMonitor/privacy.html";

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
