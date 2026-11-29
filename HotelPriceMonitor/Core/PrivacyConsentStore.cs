using System;
using System.IO;

namespace HotelPriceMonitor.Core;

/// <summary>
/// 首次启动的隐私政策同意标记。
/// 保存政策版本号：政策更新后修改 <see cref="Version"/> 即可再次要求同意。
/// </summary>
internal static class PrivacyConsentStore
{
    private const string Version = "2026-11-06";

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HotelPriceMonitor",
        "privacy-consent.txt");

    public static bool IsAccepted
    {
        get
        {
            try
            {
                return File.Exists(FilePath) && File.ReadAllText(FilePath).Trim() == Version;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    public static void Accept()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, Version);
        }
        catch (Exception)
        {
            // 写入失败时下次启动会再次提示，不影响本次使用。
        }
    }
}
