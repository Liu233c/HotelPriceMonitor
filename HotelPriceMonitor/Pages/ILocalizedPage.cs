namespace HotelPriceMonitor.Pages;

/// <summary>实现该接口的页面支持在切换语言后刷新自身文案（由 MainWindow 统一调用）。</summary>
public interface ILocalizedPage
{
    void ApplyLanguage();
}
