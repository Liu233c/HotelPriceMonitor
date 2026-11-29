using ctripHotelMonitor.Core;
using Microsoft.Windows.Widgets.Providers;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;

namespace ctripHotelMonitor.Widgets;

internal sealed class RunningWidget
{
    public required string Id { get; init; }
    public required string DefinitionId { get; init; }
    public string CustomState { get; set; } = "";
}

/// <summary>
/// Windows 小组件提供程序：监控状态、降价历史。
/// 由小组件主机通过 COM 激活，不启动 XAML UI。
/// </summary>
internal sealed partial class WidgetProvider : IWidgetProvider
{
    private static readonly Dictionary<string, RunningWidget> Running = new(StringComparer.Ordinal);
    private static readonly ManualResetEvent EmptyEvent = new(false);

    public static ManualResetEvent GetEmptyEvent() => EmptyEvent;

    public WidgetProvider()
    {
        try
        {
            var infos = WidgetManager.GetDefault().GetWidgetInfos();
            if (infos is null) return;

            foreach (WidgetInfo info in infos)
            {
                WidgetContext context = info.WidgetContext;
                if (context is null || string.IsNullOrEmpty(context.Id)) continue;
                if (!Running.ContainsKey(context.Id))
                {
                    Running[context.Id] = new RunningWidget
                    {
                        Id = context.Id,
                        DefinitionId = context.DefinitionId ?? "",
                        CustomState = info.CustomState ?? ""
                    };
                }
            }
        }
        catch (Exception exception)
        {
            WidgetLog(exception);
        }
    }

    public void CreateWidget(WidgetContext widgetContext)
    {
        Running[widgetContext.Id] = new RunningWidget
        {
            Id = widgetContext.Id,
            DefinitionId = widgetContext.DefinitionId
        };
        UpdateWidget(Running[widgetContext.Id]);
    }

    public void DeleteWidget(string widgetId, string customState)
    {
        Running.Remove(widgetId);
        if (Running.Count == 0) EmptyEvent.Set();
    }

    public void Activate(WidgetContext widgetContext)
    {
        if (Running.TryGetValue(widgetContext.Id, out RunningWidget? widget))
            UpdateWidget(widget);
    }

    public void Deactivate(string widgetId)
    {
    }

    public void OnWidgetContextChanged(WidgetContextChangedArgs contextChangedArgs)
    {
        string id = contextChangedArgs.WidgetContext.Id;
        if (Running.TryGetValue(id, out RunningWidget? widget))
            UpdateWidget(widget);
    }

    public void OnActionInvoked(WidgetActionInvokedArgs actionInvokedArgs)
    {
        string id = actionInvokedArgs.WidgetContext.Id;
        if (!Running.TryGetValue(id, out RunningWidget? widget)) return;

        try
        {
            if (actionInvokedArgs.Verb == "toggleMonitor")
            {
                WidgetBridge.WriteMonitoring(!WidgetBridge.ReadMonitoring());
                foreach (RunningWidget item in Running.Values
                             .Where(item => item.DefinitionId == "MonitorStatus_Widget"))
                    UpdateWidget(item);
            }
        }
        catch (Exception exception)
        {
            WidgetLog(exception);
        }
    }

    private static void UpdateWidget(RunningWidget widget)
    {
        try
        {
            WidgetUpdateRequestOptions options = new(widget.Id);
            (string template, string data, string state) = widget.DefinitionId switch
            {
                "MonitorStatus_Widget" => BuildMonitor(),
                "PriceDropHistory_Widget" => BuildHistory(),
                _ => ("", "{}", widget.CustomState)
            };

            if (template.Length == 0) return;
            options.Template = template;
            options.Data = data;
            options.CustomState = state;
            options.IsPlaceholderContent = false;
            WidgetManager.GetDefault().UpdateWidget(options);
            widget.CustomState = state;
        }
        catch (Exception exception)
        {
            WidgetLog(exception);
        }
    }

    private static (string Template, string Data, string State) BuildMonitor()
    {
        bool running = WidgetBridge.ReadMonitoring();
        string template = """
{
  "type": "AdaptiveCard",
  "version": "1.5",
  "body": [
    { "type": "TextBlock", "text": "${status}", "size": "ExtraLarge", "weight": "Bolder", "color": "${statusColor}" },
    { "type": "TextBlock", "text": "${detail}", "isSubtle": true, "wrap": true },
    { "type": "TextBlock", "text": "${rooms}", "isSubtle": true, "size": "Small", "wrap": true, "spacing": "Small" }
  ],
  "actions": [
    { "type": "Action.Execute", "title": "切换监控", "verb": "toggleMonitor", "$when": "${appRunning}" }
  ]
}
""";

        WatchedRoomStore.Load();
        int roomCount = WatchedRoomStore.Rooms.Count;
        bool appRunning = WidgetBridge.IsAppRunning();
        JsonObject data = new()
        {
            ["status"] = !appRunning ? "已退出" : running ? "监控中" : "已停止",
            ["statusColor"] = !appRunning ? "Attention" : running ? "Good" : "Attention",
            ["detail"] = !appRunning
                ? "应用已退出，打开应用后可继续监控"
                : running ? "正在按设定间隔检查已添加房型" : "点击下方按钮开始监控",
            ["rooms"] = roomCount > 0
                ? $"已添加 {roomCount} 个房型 · 每 {AppSettings.IntervalMinutes} 分钟检查"
                : "尚未添加房型",
            ["appRunning"] = appRunning
        };
        return (template, data.ToJsonString(), "");
    }

    private static (string Template, string Data, string State) BuildHistory()
    {
        string template = """
{
  "type": "AdaptiveCard",
  "version": "1.5",
  "body": [
    { "type": "TextBlock", "text": "${summary}", "isSubtle": true, "size": "Small", "wrap": true },
    { "type": "TextBlock", "text": "${empty}", "isSubtle": true, "wrap": true, "$when": "${isEmpty}" },
    {
      "type": "Container",
      "$data": "${rows}",
      "items": [
        { "type": "TextBlock", "text": "${line}", "wrap": true, "spacing": "Small" },
        { "type": "TextBlock", "text": "${meta}", "isSubtle": true, "size": "Small", "wrap": true, "spacing": "None" }
      ]
    }
  ]
}
""";

        PriceDropStore.Reload();
        List<PriceDropRecord> drops = PriceDropStore.Drops
            .OrderByDescending(item => item.Timestamp)
            .Take(5)
            .ToList();
        JsonArray rows = new();
        foreach (PriceDropRecord drop in drops)
        {
            string hotel = drop.HotelName.Length > 0 ? drop.HotelName : drop.HotelId;
            rows.Add((JsonNode)new JsonObject
            {
                ["line"] = $"¥{drop.OldPrice:0.##} → ¥{drop.NewPrice:0.##}",
                ["meta"] = $"{hotel} · {drop.RoomName} · {(drop.Pushed ? "已推送" : "未推送")}"
            });
        }

        JsonObject data = new()
        {
            ["summary"] = drops.Count > 0 ? $"最近 {drops.Count} 条降价记录" : "最近降价记录",
            ["empty"] = drops.Count == 0 ? "暂无降价记录，监控到降价后会显示在这里" : "",
            ["isEmpty"] = drops.Count == 0,
            ["rows"] = rows
        };
        return (template, data.ToJsonString(), "");
    }

    private static void WidgetLog(Exception exception)
    {
        try
        {
            string directory = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ctripHotelMonitor", "Logs");
            System.IO.Directory.CreateDirectory(directory);
            System.IO.File.AppendAllText(
                System.IO.Path.Combine(directory, "widget-provider.log"),
                $"{DateTimeOffset.Now:O} {exception}{Environment.NewLine}");
        }
        catch (Exception)
        {
        }
    }
}
