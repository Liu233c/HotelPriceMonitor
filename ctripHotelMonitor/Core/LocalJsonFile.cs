using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace ctripHotelMonitor.Core;

/// <summary>
/// AOT 安全的本机 JSON 文件读写辅助：读盘容忍 UTF-8 BOM，写盘用临时文件原子替换。
/// </summary>
internal static class LocalJsonFile
{
    public static T? Read<T>(string path, JsonTypeInfo<T> typeInfo)
    {
        try
        {
            if (!File.Exists(path)) return default;

            byte[] raw = File.ReadAllBytes(path);
            int offset = raw.Length >= 3 && raw[0] == 0xEF && raw[1] == 0xBB && raw[2] == 0xBF ? 3 : 0;
            return JsonSerializer.Deserialize(raw.AsSpan(offset), typeInfo);
        }
        catch (Exception)
        {
            return default;
        }
    }

    public static bool Write<T>(string path, T value, JsonTypeInfo<T> typeInfo)
    {
        try
        {
            byte[] payload = JsonSerializer.SerializeToUtf8Bytes(value, typeInfo);
            return WriteBytes(path, payload);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool WriteBytes(string path, byte[] payload)
    {
        try
        {
            string? directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);

            string temp = path + ".tmp";
            File.WriteAllBytes(temp, payload);
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
