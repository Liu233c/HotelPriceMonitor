using System;
using System.IO;

namespace HotelPriceMonitor.Core;

/// <summary>
/// 首次启动引导的完成标记。
/// 使用独立文件而不是设置项：删除该文件即可重新播放引导，也不受设置存储位置影响。
/// </summary>
internal static class OnboardingStore
{
    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HotelPriceMonitor",
        "onboarding.done");

    public static bool IsCompleted => File.Exists(FilePath);

    public static void MarkCompleted()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, DateTimeOffset.Now.ToString("O"));
        }
        catch (Exception)
        {
            // 标记写入失败不影响本次使用，下次启动会再次显示引导。
        }
    }
}
