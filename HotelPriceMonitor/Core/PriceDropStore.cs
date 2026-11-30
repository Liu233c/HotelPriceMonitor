using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace HotelPriceMonitor.Core;

/// <summary>一条降价记录：某个房型从旧价格降到新价格。</summary>
public sealed class PriceDropRecord
{
    public string HotelId { get; set; } = "";

    public string HotelName { get; set; } = "";

    public string RoomName { get; set; } = "";

    /// <summary>入住日期（yyyy-MM-dd）；旧记录为空。</summary>
    public string CheckIn { get; set; } = "";

    /// <summary>退房日期（yyyy-MM-dd）；旧记录为空。</summary>
    public string CheckOut { get; set; } = "";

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
        "HotelPriceMonitor",
        "price-drops.json");

    private static List<PriceDropRecord> _drops = new();
    private static bool _loaded;

    public static IReadOnlyList<PriceDropRecord> Drops
    {
        get
        {
            lock (Gate)
            {
                EnsureLoadedLocked();
                return _drops.ToArray();
            }
        }
    }

    /// <summary>强制从磁盘重新读取最新降价记录（供独立常驻的小组件进程调用）。</summary>
    public static void Reload()
    {
        lock (Gate)
        {
            _loaded = false;
            EnsureLoadedLocked();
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

    private static void EnsureLoadedLocked()
    {
        if (_loaded) return;
        _loaded = true;

        var loaded = LocalJsonFile.Read(FilePath, AppJsonContext.Default.ListPriceDropRecord);
        if (loaded is null)
        {
            _drops = new List<PriceDropRecord>();
            return;
        }

        _drops = loaded
            .Where(item => !item.HotelId.StartsWith("demo-", StringComparison.Ordinal))
            .OrderBy(item => item.Timestamp)
            .TakeLast(MaxRecords)
            .ToList();

        // 若本地仍残留早期版本写入的示例记录，加载时自动清洗并回写。
        if (_drops.Count != loaded.Count)
            SaveLocked();
    }

    private static void SaveLocked() =>
        LocalJsonFile.Write(FilePath, _drops, AppJsonContext.Default.ListPriceDropRecord);
}
