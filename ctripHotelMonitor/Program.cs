using System;
using System.IO;
using System.Linq;
using ctripHotelMonitor.Widgets;

namespace ctripHotelMonitor;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // 小组件主机通过 COM 激活时带 --widget-provider，此时只运行小组件服务，不启动 XAML。
        if (args.Any(arg => string.Equals(arg, "--widget-provider", StringComparison.OrdinalIgnoreCase)))
        {
            // NativeAOT 下 classic COM class factory 目前无法注册；直接退出，避免宿主反复拉起崩溃进程。
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            {
                try
                {
                    string logDir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "ctripHotelMonitor", "Logs");
                    Directory.CreateDirectory(logDir);
                    File.AppendAllText(
                        Path.Combine(logDir, "widget-provider.log"),
                        $"{DateTimeOffset.Now:O} AOT skipped: classic COM class factory is unavailable{Environment.NewLine}");
                }
                catch (Exception)
                {
                }
                return;
            }

            WidgetServer.Run();
            return;
        }

        XamlGeneratedProgram.XamlGeneratedMain();
    }
}
