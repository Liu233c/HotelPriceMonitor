using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace ctripHotelMonitor.Core;

/// <summary>
/// 本机数据文件的 JSON 源生成上下文。
/// Native AOT/裁剪下不依赖反射，房型和降价记录才能正常读写。
/// </summary>
[JsonSerializable(typeof(List<WatchedRoomRecord>))]
[JsonSerializable(typeof(List<PriceDropRecord>))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(double))]
internal partial class AppJsonContext : JsonSerializerContext
{
}
