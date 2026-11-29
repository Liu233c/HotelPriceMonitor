using HotelPriceMonitor.Ctrip;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json.Serialization;

namespace HotelPriceMonitor.Core;

/// <summary>酒店搜索框“最近搜索”本地持久化存储（最多保留最近 3 条，按最近使用时间倒序）。</summary>
internal static partial class RecentHotelSearchStore
{
    public const int MaxItems = 3;

    private static readonly string StorePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "HotelPriceMonitor",
        "recent-hotel-searches.json");

    private static readonly object Gate = new();
    private static List<StoredRecentHotel>? _items;

    private sealed record StoredRecentHotel(string Name, long HotelId, string CityName);

    public static IReadOnlyList<HotelSuggestion> GetItems()
    {
        lock (Gate)
        {
            List<StoredRecentHotel> list = EnsureLoadedLocked();
            if (list.Count == 0) return Array.Empty<HotelSuggestion>();

            var result = new List<HotelSuggestion>(list.Count);
            foreach (StoredRecentHotel item in list)
                result.Add(new HotelSuggestion(item.Name, item.HotelId, item.CityName));
            return result;
        }
    }

    public static void Add(HotelSuggestion suggestion)
    {
        if (suggestion.HotelId <= 0 || string.IsNullOrWhiteSpace(suggestion.Name))
            return;

        string name = suggestion.Name.Trim();
        string city = suggestion.CityName?.Trim() ?? "";

        lock (Gate)
        {
            List<StoredRecentHotel> list = EnsureLoadedLocked();
            list.RemoveAll(item => item.HotelId == suggestion.HotelId);
            list.Insert(0, new StoredRecentHotel(name, suggestion.HotelId, city));
            if (list.Count > MaxItems)
                list.RemoveRange(MaxItems, list.Count - MaxItems);

            SaveLocked(list);
        }
    }

    public static bool Remove(long hotelId)
    {
        if (hotelId <= 0) return false;

        lock (Gate)
        {
            List<StoredRecentHotel> list = EnsureLoadedLocked();
            int removed = list.RemoveAll(item => item.HotelId == hotelId);
            if (removed == 0) return false;

            SaveLocked(list);
            return true;
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            List<StoredRecentHotel> list = EnsureLoadedLocked();
            if (list.Count == 0) return;

            list.Clear();
            SaveLocked(list);
        }
    }

    private static List<StoredRecentHotel> EnsureLoadedLocked()
    {
        if (_items is not null) return _items;

        List<StoredRecentHotel>? loaded = LocalJsonFile.Read(StorePath, RecentHotelSearchJsonContext.Default.ListStoredRecentHotel);
        _items = new List<StoredRecentHotel>(MaxItems);
        if (loaded is not null)
        {
            var seen = new HashSet<long>();
            foreach (StoredRecentHotel item in loaded)
            {
                if (item.HotelId <= 0 || string.IsNullOrWhiteSpace(item.Name) || !seen.Add(item.HotelId))
                    continue;

                _items.Add(new StoredRecentHotel(item.Name.Trim(), item.HotelId, item.CityName?.Trim() ?? ""));
                if (_items.Count >= MaxItems) break;
            }
        }

        return _items;
    }

    private static void SaveLocked(List<StoredRecentHotel> list)
    {
        if (list.Count == 0)
        {
            try { if (File.Exists(StorePath)) File.Delete(StorePath); } catch (Exception) { }
            return;
        }

        LocalJsonFile.Write(StorePath, list, RecentHotelSearchJsonContext.Default.ListStoredRecentHotel);
    }

    [JsonSerializable(typeof(List<StoredRecentHotel>))]
    private partial class RecentHotelSearchJsonContext : JsonSerializerContext { }
}
