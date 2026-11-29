using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Core;

/// <summary>导出到表格的一行历史记录（扁平结构，方便转 CSV / xlsx）。</summary>
public sealed class HistoryRow
{
    public string HotelId { get; set; } = "";

    /// <summary>酒店名称（旧记录可能为空，界面退回显示 ID）。</summary>
    public string HotelName { get; set; } = "";

    public string RoomName { get; set; } = "";

    public double Price { get; set; }

    public string Currency { get; set; } = "CNY";

    public string RecordedAt { get; set; } = "";

    public string Details { get; set; } = "";

    /// <summary>该次采样是否触发过价格提醒。</summary>
    public bool Pushed { get; set; }
}

/// <summary>
/// 历史记录导出为 CSV（UTF-8 带 BOM，Excel 双击可直接打开）。
/// 字段用 ISO 8601 本地时间、价格与币种分列，便于后续在 Excel 中继续计算或另存为 xlsx。
/// </summary>
internal static class HistoryExporter
{
    public static IReadOnlyList<HistoryRow> BuildRows()
    {
        var rows = new List<HistoryRow>();

        foreach (WatchedRoomRecord record in WatchedRoomStore.Rooms)
        {
            foreach (PriceSample sample in WatchedRoomStore.GetSamplesSnapshot(record))
            {
                rows.Add(new HistoryRow
                {
                    HotelId = record.HotelId,
                    HotelName = record.HotelName,
                    RoomName = record.Name,
                    Price = sample.Price,
                    RecordedAt = sample.Timestamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
                    Details = record.Details,
                    Pushed = sample.Pushed
                });
            }
        }

        return rows
            .OrderByDescending(row => row.RecordedAt, StringComparer.Ordinal)
            .ToList();
    }

    public static string ToCsv(IEnumerable<HistoryRow> rows)
    {
        var builder = new StringBuilder();
        builder.AppendLine("HotelId,HotelName,RoomName,Price,Currency,RecordedAt,Details,Pushed");

        foreach (HistoryRow row in rows)
        {
            builder.Append(Escape(row.HotelId)).Append(',')
                   .Append(Escape(row.HotelName)).Append(',')
                   .Append(Escape(row.RoomName)).Append(',')
                   .Append(row.Price.ToString("0.##", CultureInfo.InvariantCulture)).Append(',')
                   .Append(Escape(row.Currency)).Append(',')
                   .Append(Escape(row.RecordedAt)).Append(',')
                   .Append(Escape(row.Details)).Append(',')
                   .Append(row.Pushed ? "1" : "0").AppendLine();
        }

        return builder.ToString();
    }

    public static async Task WriteCsvAsync(string path, IEnumerable<HistoryRow> rows)
    {
        // 带 BOM，Excel 打开中文不乱码。
        await File.WriteAllTextAsync(path, ToCsv(rows), new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
    }

    private static string Escape(string? value)
    {
        if (string.IsNullOrEmpty(value)) return string.Empty;

        bool needQuote = value.IndexOfAny(new[] { ',', '"', '\r', '\n' }) >= 0;
        string escaped = value.Replace("\"", "\"\"");
        return needQuote ? $"\"{escaped}\"" : escaped;
    }
}
