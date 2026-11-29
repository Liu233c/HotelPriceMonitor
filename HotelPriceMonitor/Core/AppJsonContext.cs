using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace HotelPriceMonitor.Core;

/// <summary>
/// 本机数据文件的 JSON 源生成上下文。
/// Native AOT/裁剪下不依赖反射，设置、房型、代理和降价记录才能正常读写。
/// </summary>
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
[JsonSerializable(typeof(List<WatchedRoomRecord>))]
[JsonSerializable(typeof(List<PriceDropRecord>))]
[JsonSerializable(typeof(ProxyConfig))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(bool))]
[JsonSerializable(typeof(double))]
internal partial class AppJsonContext : JsonSerializerContext
{
}
