using System;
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
            WidgetServer.Run();
            return;
        }

        XamlGeneratedProgram.XamlGeneratedMain();
    }
}
