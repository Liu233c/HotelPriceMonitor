using HotelPriceMonitor.Ctrip;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HotelPriceMonitor.Core;

/// <summary>一条价格或有房状态采样：查询时间 + 价格 + 是否有房。</summary>
public sealed class PriceSample
{
    public DateTimeOffset Timestamp { get; set; }

    public double Price { get; set; }

    /// <summary>这条采样是否触发过提醒（历史记录页的“是否推送”列）。</summary>
    public bool Pushed { get; set; }

    /// <summary>该次采样时房型是否可订；未显式写入的旧价格记录默认视为可订。</summary>
    public bool IsAvailable { get; set; } = true;
}

/// <summary>已添加的房型（可持久化）。</summary>
public sealed class WatchedRoomRecord
{
    public string Key { get; set; } = "";

    /// <summary>是否为售空房型“有房提醒”模式（false = 常规价格监控）。</summary>
    public bool IsAvailabilityAlert { get; set; }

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

    /// <summary>入住日期（yyyy-MM-dd）；旧记录为空，刷新时退回当前选择的日期。</summary>
    public string CheckIn { get; set; } = "";

    /// <summary>退房日期（yyyy-MM-dd）；旧记录为空。</summary>
    public string CheckOut { get; set; } = "";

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
        "HotelPriceMonitor",
        "watched-rooms.json");

    private static List<WatchedRoomRecord> _rooms = new();

    public static IReadOnlyList<WatchedRoomRecord> Rooms
    {
        get
        {
            lock (Gate)
                return _rooms.ToArray();
        }
    }

    public static void Load()
    {
        lock (Gate)
        {
            _rooms = ReadFromDisk();
        }
    }

    private static List<WatchedRoomRecord> ReadFromDisk()
    {
        var rooms = LocalJsonFile.Read(FilePath, AppJsonContext.Default.ListWatchedRoomRecord);
        if (rooms is null) return new List<WatchedRoomRecord>();

        foreach (WatchedRoomRecord room in rooms)
        {
            // 统一以“酒店 + 入住/退房日期 + 名称 + 详情”作为唯一键，避免同房型不同日期冲突。
            room.Key = RoomKey(room);
            room.Samples ??= new List<PriceSample>();
            room.Samples.Sort((left, right) => left.Timestamp.CompareTo(right.Timestamp));
        }

        rooms = rooms
            .GroupBy(room => room.Key, StringComparer.Ordinal)
            .Select(group => group.First())
            .ToList();

        return rooms.Where(room => room.Key.Length > 0).ToList();
    }

    public static bool Contains(WatchedRoomRecord record)
    {
        lock (Gate)
            return _rooms.Contains(record);
    }

    /// <summary>加入一个房型；同酒店同日期同房型已存在时直接返回原有记录。</summary>
    public static WatchedRoomRecord Add(
        HotelRoom room,
        string hotelId,
        string hotelName,
        DateTime checkIn,
        DateTime checkOut)
    {
        string normalizedHotelId = hotelId.Trim();
        string normalizedHotelName = hotelName.Trim();
        string stayIn = checkIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string stayOut = checkOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string key = RoomKey(normalizedHotelId, stayIn, stayOut, room);

        lock (Gate)
        {
            WatchedRoomRecord? existing = _rooms.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));
            if (existing is not null)
            {
                bool changed = false;

                // 旧记录可能还没有酒店名称，后来从搜索框加进来时补上。
                if (existing.HotelName.Length == 0 && normalizedHotelName.Length > 0)
                {
                    existing.HotelName = normalizedHotelName;
                    changed = true;
                }

                // 更早版本保存的记录没有入住日期，这里补一次。
                if (existing.CheckIn.Length == 0 || existing.CheckOut.Length == 0)
                {
                    existing.CheckIn = stayIn;
                    existing.CheckOut = stayOut;
                    existing.Key = RoomKey(existing);
                    changed = true;
                }

                if (changed) SaveLocked();

                return existing;
            }

            var record = new WatchedRoomRecord
            {
                Key = key,
                HotelId = normalizedHotelId,
                HotelName = normalizedHotelName,
                Name = room.Name,
                Details = room.Details,
                ImageUrl = room.ImageUrl,
                Price = room.Price,
                AddedAt = DateTimeOffset.Now,
                CheckIn = stayIn,
                CheckOut = stayOut
            };

            double price = ParsePrice(room.Price);
            if (price > 0)
                record.Samples.Add(new PriceSample { Timestamp = record.AddedAt, Price = price, IsAvailable = true });

            _rooms.Add(record);
            SaveLocked();
            return record;
        }
    }

    /// <summary>加入一个售空房型的“有房提醒”监控（按房型名称维度去重，方便任意套餐恢复可订即提醒）。</summary>
    public static WatchedRoomRecord AddAvailabilityAlert(
        string roomName,
        string details,
        string imageUrl,
        string hotelId,
        string hotelName,
        DateTime checkIn,
        DateTime checkOut)
    {
        string normalizedHotelId = hotelId.Trim();
        string normalizedHotelName = hotelName.Trim();
        string stayIn = checkIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string stayOut = checkOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string key = AvailabilityRoomKey(normalizedHotelId, stayIn, stayOut, roomName);

        lock (Gate)
        {
            WatchedRoomRecord? existing = _rooms.FirstOrDefault(item => string.Equals(item.Key, key, StringComparison.Ordinal));
            if (existing is not null)
            {
                bool changed = false;
                if (existing.HotelName.Length == 0 && normalizedHotelName.Length > 0)
                {
                    existing.HotelName = normalizedHotelName;
                    changed = true;
                }
                if (changed) SaveLocked();
                return existing;
            }

            DateTimeOffset now = DateTimeOffset.Now;
            var record = new WatchedRoomRecord
            {
                Key = key,
                IsAvailabilityAlert = true,
                HotelId = normalizedHotelId,
                HotelName = normalizedHotelName,
                Name = roomName,
                Details = details,
                ImageUrl = imageUrl,
                Price = "",
                AddedAt = now,
                CheckIn = stayIn,
                CheckOut = stayOut,
                Samples = new List<PriceSample>
                {
                    new() { Timestamp = now, Price = 0, IsAvailable = false }
                }
            };

            _rooms.Add(record);
            SaveLocked();
            return record;
        }
    }

    public static bool Remove(string key)
    {
        lock (Gate)
        {
            int removed = _rooms.RemoveAll(room => string.Equals(room.Key, key, StringComparison.Ordinal));
            if (removed == 0) return false;

            SaveLocked();
            return true;
        }
    }

    /// <summary>
    /// 将“有房提醒”记录转换为常规价格监控（若同日期同方案的价格监控已存在则合并并移除旧提醒）。
    /// </summary>
    public static (WatchedRoomRecord ActiveRecord, bool MergedIntoExisting) ConvertToPriceMonitor(
        WatchedRoomRecord record,
        HotelRoom availableOffer)
    {
        lock (Gate)
        {
            string targetKey = RoomKey(record.HotelId, record.CheckIn, record.CheckOut, availableOffer.Name, availableOffer.Details);
            WatchedRoomRecord? existing = _rooms.FirstOrDefault(item =>
                !ReferenceEquals(item, record) &&
                string.Equals(item.Key, targetKey, StringComparison.Ordinal));

            double parsedPrice = ParsePrice(availableOffer.Price);
            DateTimeOffset now = DateTimeOffset.Now;

            if (existing is not null)
            {
                existing.Price = availableOffer.Price;
                if (!string.IsNullOrWhiteSpace(availableOffer.ImageUrl) && existing.ImageUrl.Length == 0)
                    existing.ImageUrl = availableOffer.ImageUrl;
                if (AppSettings.RecordHistory && parsedPrice > 0)
                    AddSample(existing, availableOffer.Price, now);

                _rooms.Remove(record);
                SaveLocked();
                return (existing, true);
            }

            record.IsAvailabilityAlert = false;
            record.Name = availableOffer.Name;
            record.Details = availableOffer.Details;
            if (!string.IsNullOrWhiteSpace(availableOffer.ImageUrl))
                record.ImageUrl = availableOffer.ImageUrl;
            record.Price = availableOffer.Price;
            record.ExpectedPrice = 0;
            record.LastNotifiedPrice = 0;
            record.Key = targetKey;
            record.Samples ??= new List<PriceSample>();

            if (parsedPrice > 0)
            {
                PriceSample? latest = record.Samples.Count > 0 ? record.Samples[^1] : null;
                bool alreadyHasLatestPrice = latest is not null &&
                                             latest.IsAvailable &&
                                             Math.Abs(latest.Price - parsedPrice) < 0.01;
                if (!alreadyHasLatestPrice && (AppSettings.RecordHistory || record.Samples.All(s => s.Price <= 0)))
                {
                    record.Samples.Add(new PriceSample { Timestamp = now, Price = parsedPrice, IsAvailable = true });
                    if (record.Samples.Count > MaxSamplesPerRoom)
                        record.Samples.RemoveRange(0, record.Samples.Count - MaxSamplesPerRoom);
                }
            }

            SaveLocked();
            return (record, false);
        }
    }

    /// <summary>
    /// 将无房的常规价格监控记录转换为“有房提醒”（若同日期同房型的有房提醒已存在则合并并移除旧监控）。
    /// </summary>
    public static (WatchedRoomRecord ActiveRecord, bool MergedIntoExisting) ConvertToAvailabilityAlert(
        WatchedRoomRecord record)
    {
        lock (Gate)
        {
            string targetKey = AvailabilityRoomKey(record.HotelId, record.CheckIn, record.CheckOut, record.Name);
            WatchedRoomRecord? existing = _rooms.FirstOrDefault(item =>
                !ReferenceEquals(item, record) &&
                string.Equals(item.Key, targetKey, StringComparison.Ordinal));

            DateTimeOffset now = DateTimeOffset.Now;

            if (existing is not null)
            {
                existing.Price = "";
                existing.LastNotifiedPrice = 0;
                if (AppSettings.RecordHistory || existing.Samples.Count == 0)
                    AddAvailabilitySample(existing, isAvailable: false, "", now);

                _rooms.Remove(record);
                SaveLocked();
                return (existing, true);
            }

            record.IsAvailabilityAlert = true;
            record.Price = "";
            record.ExpectedPrice = 0;
            record.LastNotifiedPrice = 0;
            record.Key = targetKey;
            record.Samples ??= new List<PriceSample>();

            if (AppSettings.RecordHistory || record.Samples.Count == 0)
            {
                record.Samples.Add(new PriceSample { Timestamp = now, Price = 0, IsAvailable = false });
                if (record.Samples.Count > MaxSamplesPerRoom)
                    record.Samples.RemoveRange(0, record.Samples.Count - MaxSamplesPerRoom);
            }

            SaveLocked();
            return (record, false);
        }
    }

    /// <summary>判断房型记录的入住日期是否已早于今天（当天入住仍视为有效）。</summary>
    public static bool IsExpired(WatchedRoomRecord record, DateTime today) =>
        DateTime.TryParseExact(
            record.CheckIn,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateTime checkIn) && checkIn.Date < today.Date;

    /// <summary>自动移除所有入住日期早于今天的监控房型，并立即持久化；返回被清理的记录列表。</summary>
    public static List<WatchedRoomRecord> RemoveExpired(DateTime today)
    {
        DateTime cutoff = today.Date;
        lock (Gate)
        {
            var expired = new List<WatchedRoomRecord>();
            for (int i = _rooms.Count - 1; i >= 0; i--)
            {
                if (!IsExpired(_rooms[i], cutoff)) continue;

                expired.Add(_rooms[i]);
                _rooms.RemoveAt(i);
            }

            if (expired.Count > 0)
                SaveLocked();

            return expired;
        }
    }

    /// <summary>记录一次查询结果；价格无效时不写入。返回新增的采样（未记录历史时为 null）。</summary>
    public static PriceSample? AddSample(WatchedRoomRecord record, string priceText, DateTimeOffset timestamp)
    {
        double price = ParsePrice(priceText);
        if (price <= 0) return null;

        lock (Gate)
        {
            record.Price = priceText;
            record.Samples ??= new List<PriceSample>();
            var sample = new PriceSample { Timestamp = timestamp, Price = price, IsAvailable = true };
            record.Samples.Add(sample);

            if (record.Samples.Count > MaxSamplesPerRoom)
                record.Samples.RemoveRange(0, record.Samples.Count - MaxSamplesPerRoom);

            return sample;
        }
    }

    /// <summary>记录一次有房提醒房型的状态采样（可订/售空）。</summary>
    public static PriceSample AddAvailabilitySample(WatchedRoomRecord record, bool isAvailable, string priceText, DateTimeOffset timestamp)
    {
        double price = isAvailable ? ParsePrice(priceText) : 0;

        lock (Gate)
        {
            record.Price = isAvailable ? priceText : "";
            record.Samples ??= new List<PriceSample>();
            var sample = new PriceSample
            {
                Timestamp = timestamp,
                Price = price,
                IsAvailable = isAvailable
            };
            record.Samples.Add(sample);

            if (record.Samples.Count > MaxSamplesPerRoom)
                record.Samples.RemoveRange(0, record.Samples.Count - MaxSamplesPerRoom);

            return sample;
        }
    }

    /// <summary>清空指定房型的价格采样（保留房型条目本身）。</summary>
    public static void ClearSamples(WatchedRoomRecord record)
    {
        lock (Gate)
        {
            record.Samples.Clear();
            SaveLocked();
        }
    }

    /// <summary>清空所有房型的价格采样（保留房型条目本身）。</summary>
    public static void ClearAllSamples()
    {
        lock (Gate)
        {
            foreach (WatchedRoomRecord record in _rooms)
                record.Samples.Clear();

            SaveLocked();
        }
    }

    /// <summary>获取指定房型采样的线程安全快照，供图表渲染与导出使用。</summary>
    public static IReadOnlyList<PriceSample> GetSamplesSnapshot(WatchedRoomRecord record)
    {
        lock (Gate)
            return record.Samples.ToArray();
    }

    public static void Save()
    {
        lock (Gate)
            SaveLocked();
    }

    private static void SaveLocked() =>
        LocalJsonFile.Write(FilePath, _rooms, AppJsonContext.Default.ListWatchedRoomRecord);

    public static string RoomKey(string hotelId, string checkIn, string checkOut, HotelRoom room) =>
        RoomKey(hotelId, checkIn, checkOut, room.Name, room.Details);

    public static string RoomKey(WatchedRoomRecord record) =>
        record.IsAvailabilityAlert
            ? AvailabilityRoomKey(record.HotelId, record.CheckIn, record.CheckOut, record.Name)
            : RoomKey(record.HotelId, record.CheckIn, record.CheckOut, record.Name, record.Details);

    public static string RoomKey(string hotelId, string checkIn, string checkOut, string name, string details) =>
        $"{hotelId.Trim()}\n{checkIn.Trim()}\n{checkOut.Trim()}\n{name}\n{details}";

    public static string AvailabilityRoomKey(string hotelId, string checkIn, string checkOut, string name) =>
        $"{hotelId.Trim()}\n{checkIn.Trim()}\n{checkOut.Trim()}\n{name}\n__AVAILABILITY__";

    /// <summary>从“¥1,283”之类的文本里取出数值（栈上零分配解析）。</summary>
    public static double ParsePrice(string? priceText)
    {
        if (string.IsNullOrWhiteSpace(priceText)) return 0;

        Span<char> buffer = stackalloc char[32];
        int length = 0;
        bool hasDot = false;
        foreach (char c in priceText)
        {
            if (c is >= '0' and <= '9')
            {
                if (length < buffer.Length) buffer[length++] = c;
            }
            else if (c == '.' && !hasDot && length > 0)
            {
                hasDot = true;
                if (length < buffer.Length) buffer[length++] = c;
            }
        }

        return length > 0 &&
               double.TryParse(buffer[..length], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value)
            ? value
            : 0;
    }
}
