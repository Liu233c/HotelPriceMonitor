using System;
using System.IO;

namespace ctripHotelMonitor.Core;

/// <summary>小组件与应用之间的监控开关桥接状态。</summary>
internal static class WidgetBridge
{
    public static string StateDirectory => Path.GetDirectoryName(StatePath)!;

    public static string StateFileName => Path.GetFileName(StatePath);

    private static readonly string StatePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ctripHotelMonitor",
        "widget-monitor-state.txt");

    private static readonly string AppPidPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ctripHotelMonitor",
        "widget-app-pid.txt");

    public static bool ReadMonitoring()
    {
        try
        {
            return File.Exists(StatePath) && File.ReadAllText(StatePath).Trim() == "1";
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static DateTime GetLastWriteTimeUtc()
    {
        try
        {
            return File.Exists(StatePath) ? File.GetLastWriteTimeUtc(StatePath) : DateTime.MinValue;
        }
        catch (Exception)
        {
            return DateTime.MinValue;
        }
    }

    public static void WriteMonitoring(bool enabled)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
            string temp = StatePath + ".tmp";
            File.WriteAllText(temp, enabled ? "1" : "0");
            File.Move(temp, StatePath, overwrite: true);
        }
        catch (Exception)
        {
        }
    }

    public static void MarkAppRunning()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppPidPath)!);
            File.WriteAllText(AppPidPath, Environment.ProcessId.ToString());
        }
        catch (Exception)
        {
        }
    }

    public static void MarkAppExited()
    {
        try
        {
            File.WriteAllText(AppPidPath, "0");
        }
        catch (Exception)
        {
        }
    }

    public static bool IsAppRunning()
    {
        try
        {
            if (!File.Exists(AppPidPath)) return false;
            if (!int.TryParse(File.ReadAllText(AppPidPath).Trim(), out int pid) || pid <= 0) return false;
            // .NET 11 新增的安全查找 API，避免进程不存在时抛异常。
            if (!System.Diagnostics.Process.TryGetProcessById(pid, out System.Diagnostics.Process? process))
                return false;
            using (process)
            {
                if (process.HasExited) return false;
                string name = process.ProcessName;
                return name.Equals("HotelPriceMonitor", StringComparison.OrdinalIgnoreCase) ||
                       name.Equals("ctripHotelMonitor", StringComparison.OrdinalIgnoreCase);
            }
        }
        catch (Exception)
        {
            return false;
        }
    }
}
