using ctripHotelMonitor.Ctrip;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ctripHotelMonitor.Core;

/// <summary>一条价格采样：查询时间 + 价格。</summary>
public sealed class PriceSample
{
    public DateTimeOffset Timestamp { get; set; }

    public double Price { get; set; }

    /// <summary>这条采样是否触发过价格提醒（历史记录页的“是否推送”列）。</summary>
    public bool Pushed { get; set; }
}

/// <summary>已添加的房型（可持久化）。</summary>
public sealed class WatchedRoomRecord
{
    public string Key { get; set; } = "";

    public string HotelId { get; set; } = "";

    /// <summary>酒店名称（来自搜索框）；为空时通知里退回显示酒店 ID。</summary>
    public string HotelName { get; set; } = "";

    public string Name { get; set; } = "";

    public string Details { get; set; } = "";

    public string ImageUrl { get; set; } = "";

    /// <summary>最近一次查询到的价格文本（可能带货币符号）。</summary>
    public string Price { get; set; } = "";

    /// <summary>预期价格；0 表示未设置。</summary>
    public double ExpectedPrice { get; set; }

    /// <summary>上一次已提醒过的价格；用于避免同一价格每轮刷新都推送。</summary>
    public double LastNotifiedPrice { get; set; }

    public DateTimeOffset AddedAt { get; set; } = DateTimeOffset.Now;

    public List<PriceSample> Samples { get; set; } = new();
}

/// <summary>
/// 已添加房型与价格历史的本地存储。JSON 单文件，写入用临时文件替换，避免写坏。
/// 每个房型最多保留 <see cref="MaxSamplesPerRoom"/> 条采样，超出后丢弃最早的数据。
/// </summary>
internal static class WatchedRoomStore
{
    private const int MaxSamplesPerRoom = 2000;

    private static readonly object Gate = new();

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ctripHotelMonitor",
        "watched-rooms.json");

    private static List<WatchedRoomRecord> _rooms = new();

    public static IReadOnlyList<WatchedRoomRecord> Rooms => _rooms;

    public static void Load()
    {
        lock (Gate)
        {
            _rooms = ReadFromDisk();
        }
    }

    private static List<WatchedRoomRecord> ReadFromDisk()
    {
        try
        {
            if (!File.Exists(FilePath)) return new List<WatchedRoomRecord>();

            // 容忍 UTF-8 BOM：外部工具写过的文件带 BOM 时，直接解析会失败导致记录“消失”。
            byte[] raw = File.ReadAllBytes(FilePath);
            int offset = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
            var rooms = JsonSerializer.Deserialize(raw.AsSpan(offset), AppJsonContext.Default.ListWatchedRoomRecord);
            if (rooms is null) return new List<WatchedRoomRecord>();

            foreach (WatchedRoomRecord room in rooms)
            {
                // 旧版本的 Key 含价格/图片，价格变化会产生重复项；这里统一迁移为“名称 + 详情”。
                room.Key = $"{room.Name}\n{room.Details}";
                room.Samples ??= new List<PriceSample>();
                room.Samples.Sort((left, right) => left.Timestamp.CompareTo(right.Timestamp));
            }

            rooms = rooms
                .GroupBy(room => room.Key, StringComparer.Ordinal)
                .Select(group => group.First())
                .ToList();

            return rooms.Where(room => room.Key.Length > 0).ToList();
        }
        catch (Exception)
        {
            return new List<WatchedRoomRecord>();
        }
    }

    public static WatchedRoomRecord? Find(string key) =>
        _rooms.FirstOrDefault(room => string.Equals(room.Key, key, StringComparison.Ordinal));

    /// <summary>加入一个房型；已存在时直接返回原有记录。</summary>
    public static WatchedRoomRecord Add(HotelRoom room, string hotelId, string hotelName = "")
    {
        string key = RoomKey(room);
        WatchedRoomRecord? existing = Find(key);
        if (existing is not null)
        {
            // 旧记录可能还没有酒店名称，后来从搜索框加进来时补上。
            if (existing.HotelName.Length == 0 && hotelName.Trim().Length > 0)
            {
                existing.HotelName = hotelName.Trim();
                Save();
            }

            return existing;
        }

        var record = new WatchedRoomRecord
        {
            Key = key,
            HotelId = hotelId.Trim(),
            HotelName = hotelName.Trim(),
            Name = room.Name,
            Details = room.Details,
            ImageUrl = room.ImageUrl,
            Price = room.Price,
            AddedAt = DateTimeOffset.Now
        };

        double price = ParsePrice(room.Price);
        if (price > 0)
            record.Samples.Add(new PriceSample { Timestamp = record.AddedAt, Price = price });

        _rooms.Add(record);
        Save();
        return record;
    }

    public static bool Remove(string key)
    {
        int removed = _rooms.RemoveAll(room => string.Equals(room.Key, key, StringComparison.Ordinal));
        if (removed == 0) return false;

        Save();
        return true;
    }

    /// <summary>记录一次查询结果；价格无效时不写入。返回新增的采样（未记录历史时为 null）。</summary>
    public static PriceSample? AddSample(WatchedRoomRecord record, string priceText, DateTimeOffset timestamp)
    {
        double price = ParsePrice(priceText);
        if (price <= 0) return null;

        record.Price = priceText;
        record.Samples ??= new List<PriceSample>();
        var sample = new PriceSample { Timestamp = timestamp, Price = price };
        record.Samples.Add(sample);

        if (record.Samples.Count > MaxSamplesPerRoom)
            record.Samples.RemoveRange(0, record.Samples.Count - MaxSamplesPerRoom);

        return sample;
    }

    /// <summary>清空所有房型的价格采样（保留房型条目本身）。</summary>
    public static void ClearAllSamples()
    {
        foreach (WatchedRoomRecord record in _rooms)
            record.Samples.Clear();

        Save();
    }

    public static void Save()
    {
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
                byte[] payload = JsonSerializer.SerializeToUtf8Bytes(_rooms, AppJsonContext.Default.ListWatchedRoomRecord);
                string temp = FilePath + ".tmp";
                File.WriteAllBytes(temp, payload);
                File.Move(temp, FilePath, overwrite: true);
            }
            catch (Exception)
            {
                // 本地保存失败不应打断监控流程。
            }
        }
    }

    public static string RoomKey(HotelRoom room) => $"{room.Name}\n{room.Details}";

    /// <summary>从“¥1,283”之类的文本里取出数值。</summary>
    public static double ParsePrice(string? priceText)
    {
        if (string.IsNullOrWhiteSpace(priceText)) return 0;

        var builder = new System.Text.StringBuilder();
        foreach (char c in priceText)
        {
            if (char.IsDigit(c) || c == '.') builder.Append(c);
        }

        return double.TryParse(builder.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            ? value
            : 0;
    }
}
