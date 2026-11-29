using Microsoft.Windows.ApplicationModel.Resources;
using System.Globalization;

namespace HotelPriceMonitor.Core;

internal static class AppLanguage
{
    private static readonly ResourceManager Manager = new();
    private static readonly ResourceContext Context = Manager.CreateResourceContext();
    private static readonly ResourceMap Resources = Manager.MainResourceMap.GetSubtree("Resources");

    /// <summary>当前界面语言，持久化在 <see cref="AppSettings"/> 中。</summary>
    public static string Selected => AppSettings.Language;

    /// <summary>切换语言：立即生效并写入本地设置，写入失败也不影响本次切换。</summary>
    public static void Set(string language)
    {
        AppSettings.SaveLanguage(language);
        Context.QualifierValues["Language"] = AppSettings.Language;
    }

    public static string Get(string key)
    {
        Context.QualifierValues["Language"] = Selected;
        return Resources.GetValue(key.Replace('.', '/'), Context).ValueAsString;
    }

    /// <summary>取本地化文本并套用占位符，省去各页面重复的 string.Format。</summary>
    public static string Format(string key, params object?[] arguments)
    {
        string text = Get(key);
        return arguments.Length == 0
            ? text
            : string.Format(CultureInfo.CurrentCulture, text, arguments);
    }
}
