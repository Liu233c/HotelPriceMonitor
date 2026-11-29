using System.Linq;
using Microsoft.UI.Xaml;

namespace HotelPriceMonitor.Controls;

public static partial class StyleExtensions
{
    private sealed partial class StyleExtensionResourceDictionary : ResourceDictionary
    {
    }

    public static ResourceDictionary? GetResources(DependencyObject obj)
        => (ResourceDictionary?)obj.GetValue(ResourcesProperty);

    public static void SetResources(DependencyObject obj, ResourceDictionary? value)
        => obj.SetValue(ResourcesProperty, value);

    public static readonly DependencyProperty ResourcesProperty =
        DependencyProperty.RegisterAttached("Resources", typeof(ResourceDictionary), typeof(StyleExtensions), new PropertyMetadata(null, ResourcesChanged));

    private static void ResourcesChanged(DependencyObject sender, DependencyPropertyChangedEventArgs e)
    {
        if (sender is not FrameworkElement frameworkElement)
            return;

        var mergedDictionaries = frameworkElement.Resources?.MergedDictionaries;
        if (mergedDictionaries == null)
            return;

        var existing = mergedDictionaries.FirstOrDefault(c => c is StyleExtensionResourceDictionary);
        if (existing != null)
            mergedDictionaries.Remove(existing);

        if (e.NewValue is ResourceDictionary resource)
        {
            var cloned = new StyleExtensionResourceDictionary();
            foreach (var item in resource)
                cloned[item.Key] = item.Value;
            mergedDictionaries.Add(cloned);
        }
    }
}
