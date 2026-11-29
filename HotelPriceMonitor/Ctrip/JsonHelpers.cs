using System.Text.Json;

namespace HotelPriceMonitor.Ctrip;

/// <summary>System.Text.Json 的只读取值辅助方法，供各携程接口客户端与页面共用。</summary>
internal static class JsonHelpers
{
    /// <summary>对象含指定属性时返回 true。</summary>
    public static bool TryGet(JsonElement element, string name, out JsonElement value)
    {
        if (element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out value))
            return true;

        value = default;
        return false;
    }

    /// <summary>取字符串属性（不存在或类型不符时返回空串）。</summary>
    public static string GetString(JsonElement element, string name) =>
        TryGet(element, name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() ?? ""
            : "";

    /// <summary>取字符串或数字属性并统一转成文本。</summary>
    public static string GetValue(JsonElement element, string name)
    {
        if (!TryGet(element, name, out JsonElement value)) return "";

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString() ?? "",
            JsonValueKind.Number => value.ToString(),
            _ => ""
        };
    }

    /// <summary>取嵌套对象的字符串属性。</summary>
    public static string GetNestedValue(JsonElement element, string objectName, string valueName) =>
        TryGet(element, objectName, out JsonElement nested) ? GetValue(nested, valueName) : "";

    /// <summary>取整数属性。</summary>
    public static bool TryGetInt(JsonElement element, string name, out int value)
    {
        if (TryGet(element, name, out JsonElement property) &&
            property.ValueKind == JsonValueKind.Number &&
            property.TryGetInt32(out value))
            return true;

        value = 0;
        return false;
    }
}
