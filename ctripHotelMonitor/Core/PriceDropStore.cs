using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ctripHotelMonitor.Core;

/// <summary>一条降价记录：某个房型从旧价格降到新价格。</summary>
public sealed class PriceDropRecord
{
    public string HotelId { get; set; } = "";

    public string HotelName { get; set; } = "";

    public string RoomName { get; set; } = "";

    public double OldPrice { get; set; }

    public double NewPrice { get; set; }

    /// <summary>这次降价是否实际推送了提醒（系统通知/声音/Gotify 任一成功）。</summary>
    public bool Pushed { get; set; }

    public DateTimeOffset Timestamp { get; set; } = DateTimeOffset.Now;
}

/// <summary>
/// 降价历史独立保存在本机，和逐条价格采样分开：
/// 即使清空价格历史，已经发生的降价记录仍然保留，直到手动清空。
/// </summary>
internal static class PriceDropStore
{
    private const int MaxRecords = 5000;

    private static readonly object Gate = new();

    private static readonly string FilePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "ctripHotelMonitor",
        "price-drops.json");

    private static List<PriceDropRecord> _drops = new();
    private static bool _loaded;

    public static IReadOnlyList<PriceDropRecord> Drops
    {
        get
        {
            EnsureLoaded();
            return _drops;
        }
    }

    public static void Add(PriceDropRecord drop)
    {
        lock (Gate)
        {
            EnsureLoadedLocked();
            _drops.Add(drop);

            if (_drops.Count > MaxRecords)
                _drops.RemoveRange(0, _drops.Count - MaxRecords);

            SaveLocked();
        }
    }

    public static void Clear()
    {
        lock (Gate)
        {
            _drops.Clear();
            _loaded = true;
            SaveLocked();
        }
    }

    private static void EnsureLoaded()
    {
        lock (Gate)
        {
            EnsureLoadedLocked();
        }
    }

    private static void EnsureLoadedLocked()
    {
        if (_loaded) return;
        _loaded = true;

        try
        {
            if (!File.Exists(FilePath))
            {
                _drops = new List<PriceDropRecord>();
                return;
            }

            byte[] raw = File.ReadAllBytes(FilePath);
            int offset = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
            _drops = JsonSerializer.Deserialize(raw.AsSpan(offset), AppJsonContext.Default.ListPriceDropRecord) ?? new List<PriceDropRecord>();
            _drops = _drops
                .OrderBy(item => item.Timestamp)
                .TakeLast(MaxRecords)
                .ToList();
        }
        catch (Exception)
        {
            _drops = new List<PriceDropRecord>();
        }
    }

    private static void SaveLocked()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(_drops, AppJsonContext.Default.ListPriceDropRecord);
            string temp = FilePath + ".tmp";
            File.WriteAllBytes(temp, payload);
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception)
        {
            // 保存失败不影响监控流程。
        }
    }
}
