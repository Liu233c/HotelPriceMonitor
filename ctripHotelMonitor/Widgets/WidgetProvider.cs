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
/// Windows 小组件提供程序：监控状态、价格曲线、降价历史。
/// 由小组件主机通过 COM 激活，不启动 XAML UI。
/// </summary>
internal sealed class WidgetProvider : IWidgetProvider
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
            switch (actionInvokedArgs.Verb)
            {
                case "toggleMonitor":
                    WidgetBridge.WriteMonitoring(!WidgetBridge.ReadMonitoring());
                    foreach (RunningWidget item in Running.Values
                                 .Where(item => item.DefinitionId == "MonitorStatus_Widget"))
                        UpdateWidget(item);
                    break;

                case "selectRoom":
                    string key = ReadRoomKey(actionInvokedArgs.Data);
                    if (key.Length > 0)
                    {
                        widget.CustomState = key;
                        UpdateWidget(widget);
                    }
                    break;
            }
        }
        catch (Exception exception)
        {
            WidgetLog(exception);
        }
    }

    private static string ReadRoomKey(string? data)
    {
        if (string.IsNullOrWhiteSpace(data)) return "";
        try
        {
            JsonNode? node = JsonNode.Parse(data);
            return node?["roomKey"]?.GetValue<string>() ?? "";
        }
        catch (Exception)
        {
            return "";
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
                "PriceChart_Widget" => BuildChart(widget),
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

    private static (string Template, string Data, string State) BuildChart(RunningWidget widget)
    {
        WatchedRoomStore.Load();
        IReadOnlyList<WatchedRoomRecord> rooms = WatchedRoomStore.Rooms;
        if (rooms.Count == 0)
        {
            string emptyTemplate = """
{
  "type": "AdaptiveCard",
  "version": "1.5",
  "body": [
    { "type": "TextBlock", "text": "价格曲线", "weight": "Bolder", "size": "Medium" },
    { "type": "TextBlock", "text": "暂无已添加房型", "isSubtle": true, "wrap": true }
  ]
}
""";
            return (emptyTemplate, "{}", widget.CustomState);
        }

        WatchedRoomRecord room = rooms.FirstOrDefault(
            item => string.Equals(item.Key, widget.CustomState, StringComparison.Ordinal)) ?? rooms[0];

        JsonArray choices = new();
        foreach (WatchedRoomRecord item in rooms.Take(20))
        {
            choices.Add(new JsonObject
            {
                ["title"] = RoomTitle(item),
                ["value"] = item.Key
            });
        }

        string choicesJson = choices.ToJsonString();
        string template = """
{
  "type": "AdaptiveCard",
  "version": "1.5",
  "body": [
    { "type": "TextBlock", "text": "价格曲线", "weight": "Bolder", "size": "Medium" },
    { "type": "TextBlock", "text": "${title}", "wrap": true, "size": "Small" },
    { "type": "TextBlock", "text": "${price}", "size": "ExtraLarge", "weight": "Bolder" },
    { "type": "Image", "url": "${chart}", "height": "130px", "altText": "价格曲线", "$when": "${hasChart}" },
    { "type": "TextBlock", "text": "${spark}", "fontType": "Monospace", "size": "Large", "wrap": true, "$when": "${noChart}" },
    { "type": "TextBlock", "text": "${detail}", "isSubtle": true, "wrap": true },
    {
      "type": "Input.ChoiceSet",
      "id": "roomChoice",
      "style": "compact",
      "value": "${selectedKey}",
      "choices": __CHOICES__
    }
  ],
  "actions": [
    {
      "type": "Action.Execute",
      "title": "选择房型",
      "verb": "selectRoom",
      "data": { "roomKey": "${roomChoice.value}" }
    }
  ]
}
""".Replace("__CHOICES__", choicesJson);

        List<PriceSample> samples = room.Samples
            .Where(sample => sample.Price > 0)
            .TakeLast(16)
            .ToList();
        string spark = BuildSparkline(samples.Select(sample => sample.Price).ToList());
        string chart = BuildChartDataUrl(samples.Select(sample => sample.Price).ToList());
        double current = ParsePrice(room.Price);
        if (current <= 0 && samples.Count > 0) current = samples[^1].Price;
        double low = samples.Count > 0 ? samples.Min(sample => sample.Price) : 0;
        double high = samples.Count > 0 ? samples.Max(sample => sample.Price) : 0;

        JsonObject data = new()
        {
            ["title"] = RoomTitle(room),
            ["price"] = current > 0 ? $"¥{current:0.##}" : "暂无价格",
            ["spark"] = spark.Length > 0 ? spark : "等待采样",
            ["chart"] = chart,
            ["hasChart"] = chart.Length > 0,
            ["noChart"] = chart.Length == 0,
            ["detail"] = samples.Count > 0
                ? $"最低 ¥{low:0.##} · 最高 ¥{high:0.##} · {samples.Count} 个采样点"
                : "开启监控后这里会显示价格曲线",
            ["selectedKey"] = room.Key
        };

        return (template, data.ToJsonString(), room.Key);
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

    private static string RoomTitle(WatchedRoomRecord room)
    {
        string hotel = room.HotelName.Length > 0 ? room.HotelName : room.HotelId;
        return hotel.Length > 0 ? $"{hotel} · {room.Name}" : room.Name;
    }

    private static double ParsePrice(string text)
    {
        string digits = new(text.Where(ch => char.IsDigit(ch) || ch == '.').ToArray());
        return double.TryParse(digits, out double value) ? value : 0;
    }

    private static string BuildSparkline(IReadOnlyList<double> values)
    {
        if (values.Count == 0) return "";
        const string blocks = "▁▂▃▄▅▆▇█";
        double min = values.Min();
        double max = values.Max();
        double range = Math.Max(0.0001, max - min);
        var builder = new System.Text.StringBuilder(values.Count);
        foreach (double value in values)
        {
            int index = Math.Clamp((int)Math.Round((value - min) / range * (blocks.Length - 1)), 0, blocks.Length - 1);
            builder.Append(blocks[index]);
        }
        return builder.ToString();
    }

    /// <summary>生成蓝色折线 SVG，用 data URI 传给 Adaptive Cards Image。</summary>
    private static string BuildChartDataUrl(IReadOnlyList<double> values)
    {
        if (values.Count < 2) return "";

        const int width = 640;
        const int height = 220;
        const int pad = 18;
        double min = values.Min();
        double max = values.Max();
        double range = Math.Max(0.0001, max - min);

        var points = new System.Text.StringBuilder();
        for (int i = 0; i < values.Count; i++)
        {
            double x = pad + i * (width - pad * 2.0) / (values.Count - 1);
            double y = height - pad - (values[i] - min) / range * (height - pad * 2.0);
            if (points.Length > 0) points.Append(' ');
            points.Append($"{x:0.#},{y:0.#}");
        }

        string line = points.ToString();
        string area = $"{pad},{height - pad} {line} {width - pad},{height - pad}";
        string svg =
            $"""
<svg xmlns="http://www.w3.org/2000/svg" width="{width}" height="{height}" viewBox="0 0 {width} {height}">
  <defs>
    <linearGradient id="f" x1="0" y1="0" x2="0" y2="1">
      <stop offset="0%" stop-color="#4CC2FF" stop-opacity="0.32"/>
      <stop offset="100%" stop-color="#4CC2FF" stop-opacity="0.02"/>
    </linearGradient>
  </defs>
  <polyline points="{area}" fill="url(#f)" stroke="none"/>
  <polyline points="{line}" fill="none" stroke="#4CC2FF" stroke-width="5" stroke-linejoin="round" stroke-linecap="round"/>
</svg>
""";
        return "data:image/svg+xml;base64," +
               Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg));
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
