using Microsoft.UI.Composition;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.UI.ViewManagement;

namespace HotelPriceMonitor.Core;

/// <summary>各页面共用的少量 UI 辅助方法。</summary>
internal static class UiHelpers
{
    /// <summary>弹出“退出携程账号”确认框，返回用户是否确认。</summary>
    public static async Task<bool> ConfirmSignOutAsync(XamlRoot? xamlRoot)
    {
        try
        {
            var dialog = new ContentDialog
        {
            Title = AppLanguage.Get("Account.SignOutTitle"),
            Content = AppLanguage.Get("Account.SignOutConfirm"),
            PrimaryButtonText = AppLanguage.Get("Account.SignOut"),
            CloseButtonText = AppLanguage.Get("Common.Cancel"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = xamlRoot
        };

            return await ShowAnimatedDialogAsync(dialog) == ContentDialogResult.Primary;
        }
        catch (Exception)
        {
            // 已有对话框打开或 XamlRoot 未就绪时直接忽略，避免 async void 未捕获异常导致崩溃。
            return false;
        }
    }

    /// <summary>弹出“移除已保存账号”确认框，返回用户是否确认。</summary>
    public static async Task<bool> ConfirmRemoveAccountAsync(XamlRoot? xamlRoot, string displayName)
    {
        try
        {
            string label = string.IsNullOrWhiteSpace(displayName)
                ? AppLanguage.Get("Account.NameNotSet")
                : displayName;
            var dialog = new ContentDialog
            {
                Title = AppLanguage.Get("Account.RemoveTitle"),
                Content = AppLanguage.Format("Account.RemoveConfirm", label),
                PrimaryButtonText = AppLanguage.Get("Account.Remove"),
                CloseButtonText = AppLanguage.Get("Common.Cancel"),
                DefaultButton = ContentDialogButton.Close,
                XamlRoot = xamlRoot
            };

            return await ShowAnimatedDialogAsync(dialog) == ContentDialogResult.Primary;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static readonly ConditionalWeakTable<PersonPicture, AvatarBindingState> AvatarStates = new();
    private static readonly Dictionary<string, BitmapImage> AvatarBitmapCache = new(StringComparer.Ordinal);

    private sealed class AvatarBindingState
    {
        public string Url = "";
        public ElementTheme AppliedTheme;
        public bool Hooked;
    }

    private static BitmapImage GetOrCreateCachedAvatarBitmap(string url, Uri uri)
    {
        if (AvatarBitmapCache.TryGetValue(url, out BitmapImage? cached))
            return cached;

        if (AvatarBitmapCache.Count >= 64)
            AvatarBitmapCache.Clear();

        var bitmap = new BitmapImage(uri);
        AvatarBitmapCache[url] = bitmap;
        return bitmap;
    }

    /// <summary>
    /// 仅在地址是 http/https 绝对地址时设置头像图片，否则清空。
    /// 复用已解码的 BitmapImage 缓存避免切换账号或重排列表时头像闪烁；
    /// 同时监听主题变化与缓存页重新加载，避免 WinUI 3 切换主题后 PersonPicture 丢失 Photo 视觉状态。
    /// </summary>
    public static void SetProfilePicture(PersonPicture picture, string url)
    {
        AvatarBindingState state = AvatarStates.GetOrCreateValue(picture);
        EnsureAvatarThemeHooks(picture, state);

        if (!string.IsNullOrWhiteSpace(url) &&
            Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
            IsHttpUri(uri))
        {
            BitmapImage bitmap = GetOrCreateCachedAvatarBitmap(url, uri);
            bool sameUrl = string.Equals(state.Url, url, StringComparison.Ordinal);
            bool sameTheme = state.AppliedTheme == picture.ActualTheme;
            state.Url = url;
            state.AppliedTheme = picture.ActualTheme;
            if (sameUrl && sameTheme && ReferenceEquals(picture.ProfilePicture, bitmap))
                return;

            picture.ProfilePicture = bitmap;
            return;
        }

        state.Url = "";
        state.AppliedTheme = picture.ActualTheme;
        if (picture.ProfilePicture is not null)
            picture.ProfilePicture = null;
    }

    private static void EnsureAvatarThemeHooks(PersonPicture picture, AvatarBindingState state)
    {
        if (state.Hooked) return;
        state.Hooked = true;

        picture.ActualThemeChanged += (_, _) => ReapplyProfilePicture(picture, state);
        picture.Loaded += (_, _) =>
        {
            if (state.Url.Length > 0 && picture.ActualTheme != state.AppliedTheme)
                ReapplyProfilePicture(picture, state);
        };
    }

    private static void ReapplyProfilePicture(PersonPicture picture, AvatarBindingState state)
    {
        string url = state.Url;
        state.AppliedTheme = picture.ActualTheme;
        if (string.IsNullOrWhiteSpace(url) ||
            !Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) ||
            !IsHttpUri(uri))
        {
            return;
        }

        void Apply()
        {
            if (!string.Equals(state.Url, url, StringComparison.Ordinal))
                return;

            state.AppliedTheme = picture.ActualTheme;
            BitmapImage bitmap = GetOrCreateCachedAvatarBitmap(url, uri);
            picture.ProfilePicture = null;
            picture.ProfilePicture = bitmap;
        }

        if (!picture.DispatcherQueue.TryEnqueue(Apply))
            Apply();
    }

    public static bool IsHttpUri(Uri uri) =>
        uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;

    /// <summary>字符串是否为 http/https 绝对地址。</summary>
    public static bool IsHttpUrl(string value) =>
        Uri.TryCreate(value, UriKind.Absolute, out Uri? uri) && IsHttpUri(uri);

    /// <summary>是否只由数字组成（用于酒店 ID 输入校验）。</summary>
    public static bool IsDigitsOnly(string value)
    {
        if (value.Length == 0) return false;

        foreach (char character in value)
            if (character is < '0' or > '9')
                return false;

        return true;
    }

    /// <summary>按 Tag 选中 ComboBox 中的项（找不到时保持不变）。</summary>
    public static void SelectComboByTag(ComboBox combo, string tag)
    {
        foreach (ComboBoxItem item in combo.Items)
        {
            if ((string)item.Tag == tag)
            {
                combo.SelectedItem = item;
                return;
            }
        }
    }

    /// <summary>设置 ComboBox 中指定 Tag 项的本地化文本。</summary>
    public static void SetComboItemText(ComboBox combo, string tag, string resourceKey)
    {
        foreach (ComboBoxItem item in combo.Items)
            if ((string)item.Tag == tag)
                item.Content = AppLanguage.Get(resourceKey);
    }

    /// <summary>系统是否开启“动画效果”（无障碍设置关闭时跳过动效）。</summary>
    private static bool IsSystemAnimationEnabled()
    {
        try { return new UISettings().AnimationsEnabled; }
        catch (Exception) { return true; }
    }

    /// <summary>获取主窗口根容器配置的 RequestedTheme（未显式设置或无窗口时返回 Default）。</summary>
    public static ElementTheme GetWindowRequestedTheme() =>
        (Application.Current as App)?.MainWindow?.Content is FrameworkElement root
            ? root.RequestedTheme
            : ElementTheme.Default;

    /// <summary>
    /// 让挂载于 PopupRoot（RootGrid 外部）的 ContentDialog 同步主窗口配置的主题，
    /// 避免浅色/深色设置与系统主题不一致时弹窗仍跟随系统主题。
    /// </summary>
    public static void SyncThemeWithWindow(FrameworkElement element)
    {
        ElementTheme windowTheme = GetWindowRequestedTheme();
        if (element.RequestedTheme != windowTheme)
            element.RequestedTheme = windowTheme;
    }

    /// <summary>解析元素的实际有效主题，若仍为 Default 则回退到主窗口或应用全局主题。</summary>
    public static ElementTheme ResolveEffectiveTheme(FrameworkElement element)
    {
        ElementTheme theme = element.ActualTheme;
        if (theme == ElementTheme.Default)
            theme = element.RequestedTheme;
        if (theme == ElementTheme.Default && Application.Current is App app && app.MainWindow?.Content is FrameworkElement root)
            theme = root.ActualTheme;
        if (theme == ElementTheme.Default && Application.Current is not null)
            theme = Application.Current.RequestedTheme == ApplicationTheme.Light ? ElementTheme.Light : ElementTheme.Dark;
        return theme;
    }

    /// <summary>获取与“账号管理-当前使用”一致的成功态胶囊背景与前景文字画刷。</summary>
    public static (Brush Background, Brush Foreground) GetSuccessBadgeBrushes(FrameworkElement element)
    {
        bool isLight = ResolveEffectiveTheme(element) == ElementTheme.Light;
        return (
            new SolidColorBrush(isLight
                ? Windows.UI.Color.FromArgb(0xFF, 0xDF, 0xF6, 0xDD)
                : Windows.UI.Color.FromArgb(0xFF, 0x39, 0x3D, 0x1B)),
            new SolidColorBrush(isLight
                ? Windows.UI.Color.FromArgb(0xFF, 0x0F, 0x7B, 0x0F)
                : Windows.UI.Color.FromArgb(0xFF, 0x6C, 0xCB, 0x5F)));
    }

    /// <summary>按元素有效主题获取主文本颜色（与 WinUI TextFillColorPrimary 一致）。</summary>
    public static Windows.UI.Color GetPrimaryTextColor(FrameworkElement element) =>
        ResolveEffectiveTheme(element) == ElementTheme.Light
            ? Windows.UI.Color.FromArgb(0xE4, 0x00, 0x00, 0x00)
            : Windows.UI.Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF);

    /// <summary>按元素有效主题获取次级文本/图标画刷（与 WinUI TextFillColorSecondary 一致），避免读取静态字典缓存时在浅色模式下拿到深色画刷。</summary>
    public static SolidColorBrush GetSecondaryTextBrush(FrameworkElement element) =>
        new(ResolveEffectiveTheme(element) == ElementTheme.Light
            ? Windows.UI.Color.FromArgb(0x9E, 0x00, 0x00, 0x00)
            : Windows.UI.Color.FromArgb(0xC5, 0xFF, 0xFF, 0xFF));

    /// <summary>
    /// 按元素实际主题（Light/Dark）递归检索应用资源及 MergedDictionaries 中的主题画刷，
    /// 避免系统主题与页面 RequestedTheme 不一致时直接读 Application.Current.Resources 拿到反色画刷。
    /// </summary>
    public static Brush? GetThemeBrush(FrameworkElement element, string key) =>
        TryFindThemeResource(ResolveEffectiveTheme(element), key, out object? value) && value is Brush brush
            ? brush
            : null;

    /// <summary>按指定 ElementTheme 递归搜索 Application.Current.Resources（含 XamlControlsResources）。</summary>
    public static bool TryFindThemeResource(ElementTheme theme, string key, out object? value)
    {
        if (Application.Current?.Resources is ResourceDictionary root)
        {
            string themeKey = theme == ElementTheme.Light ? "Light" : "Dark";
            if (TryFindInThemeDictionaries(root, themeKey, key, out value))
                return true;
            // WinUI 原生 XamlControlsResources 将深色主题资源存放在 "Default" 字典中
            if (theme != ElementTheme.Light && TryFindInThemeDictionaries(root, "Default", key, out value))
                return true;
            if (root.TryGetValue(key, out value))
                return true;
        }

        value = null;
        return false;
    }

    private static bool TryFindInThemeDictionaries(ResourceDictionary dictionary, string themeKey, string key, out object? value)
    {
        if (dictionary.ThemeDictionaries.TryGetValue(themeKey, out object? dictObj) &&
            dictObj is ResourceDictionary themeDict &&
            themeDict.TryGetValue(key, out value))
        {
            return true;
        }

        for (int i = dictionary.MergedDictionaries.Count - 1; i >= 0; i--)
        {
            if (TryFindInThemeDictionaries(dictionary.MergedDictionaries[i], themeKey, key, out value))
                return true;
        }

        value = null;
        return false;
    }

    /// <summary>
    /// 使用 WinUI 3 原生 Composition 动画，让容器内卡片纯纵向逐个从下往上叠入。
    /// 先将合成层置于透明起始位，待首帧模板与自适应折叠布局稳定后再启动动画，避免首次切换出现跳动或混乱。
    /// </summary>
    public static void PlayStaggeredVerticalEntrance(Panel panel, int skipCount = 0)
    {
        if (!IsSystemAnimationEnabled()) return;

        var targets = new List<UIElement>(panel.Children.Count);
        for (int i = skipCount; i < panel.Children.Count; i++)
        {
            if (panel.Children[i] is not UIElement child || child.Visibility != Visibility.Visible)
                continue;

            ElementCompositionPreview.SetIsTranslationEnabled(child, true);
            Visual visual = ElementCompositionPreview.GetElementVisual(child);
            visual.StopAnimation("Translation");
            visual.StopAnimation("Opacity");
            visual.Properties.InsertVector3("Translation", new Vector3(0f, 52f, 0f));
            visual.Opacity = 0f;
            targets.Add(child);
        }

        if (targets.Count == 0) return;

        bool queued = panel.DispatcherQueue.TryEnqueue(() =>
        {
            if (!panel.IsLoaded)
            {
                foreach (UIElement child in targets)
                {
                    Visual v = ElementCompositionPreview.GetElementVisual(child);
                    v.Properties.InsertVector3("Translation", Vector3.Zero);
                    v.Opacity = 1f;
                }
                return;
            }

            StartStaggeredVerticalAnimations(panel, targets);
        });

        if (!queued)
            StartStaggeredVerticalAnimations(panel, targets);
    }

    private static void StartStaggeredVerticalAnimations(Panel panel, List<UIElement> targets)
    {
        Visual panelVisual = ElementCompositionPreview.GetElementVisual(panel);
        Compositor compositor = panelVisual.Compositor;

        // WinUI 3 Fluent 减速曲线（Fast Out, Slow In）
        CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        for (int step = 0; step < targets.Count; step++)
        {
            UIElement child = targets[step];
            Visual visual = ElementCompositionPreview.GetElementVisual(child);

            // 恢复基础静息值，再由动画接管并在延迟前保持起始状态。
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
            visual.Opacity = 1f;

            // 每张卡片间隔 50ms 依次上移叠入；长页面封顶在 8 步内，避免底部等待过久。
            int delayMs = Math.Min(step, 8) * 50;

            Vector3KeyFrameAnimation translate = compositor.CreateVector3KeyFrameAnimation();
            translate.Target = "Translation";
            translate.InsertKeyFrame(0f, new Vector3(0f, 52f, 0f));
            translate.InsertKeyFrame(1f, Vector3.Zero, easeOut);
            translate.Duration = TimeSpan.FromMilliseconds(360);
            translate.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            translate.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

            ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Target = "Opacity";
            fade.InsertKeyFrame(0f, 0f);
            fade.InsertKeyFrame(1f, 1f, easeOut);
            fade.Duration = TimeSpan.FromMilliseconds(220);
            fade.DelayTime = TimeSpan.FromMilliseconds(delayMs);
            fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

            visual.StartAnimation("Translation", translate);
            visual.StartAnimation("Opacity", fade);
        }
    }

    /// <summary>
    /// 已有卡片时再次查询数据：从当前可见区域的卡片开始，播放柔和的纯纵向错峰轻降 + 淡出离场动画，
    /// 并在动画收束后返回，便于随后平滑切换到 ProgressRing。
    /// </summary>
    public static async Task PlayStaggeredVerticalExitAsync(
        Panel panel,
        ScrollViewer? scrollViewer = null,
        CancellationToken cancellationToken = default)
    {
        if (!IsSystemAnimationEnabled() || !panel.IsLoaded || panel.Children.Count == 0)
            return;

        var targets = new List<UIElement>(panel.Children.Count);
        double viewportHeight = scrollViewer is { ViewportHeight: > 0 } ? scrollViewer.ViewportHeight : double.PositiveInfinity;
        int firstVisibleIndex = -1;

        for (int i = 0; i < panel.Children.Count; i++)
        {
            if (panel.Children[i] is not UIElement child || child.Visibility != Visibility.Visible)
                continue;

            if (firstVisibleIndex < 0 && scrollViewer is not null && !double.IsInfinity(viewportHeight))
            {
                try
                {
                    Windows.Foundation.Point topLeft = child.TransformToVisual(scrollViewer).TransformPoint(new Windows.Foundation.Point(0, 0));
                    double bottom = topLeft.Y + child.ActualSize.Y;
                    if (bottom >= -20 && topLeft.Y <= viewportHeight + 40)
                        firstVisibleIndex = targets.Count;
                }
                catch (Exception)
                {
                    firstVisibleIndex = 0;
                }
            }

            targets.Add(child);
        }

        if (targets.Count == 0)
            return;

        if (firstVisibleIndex < 0)
            firstVisibleIndex = 0;

        Visual panelVisual = ElementCompositionPreview.GetElementVisual(panel);
        Compositor compositor = panelVisual.Compositor;

        // 轻缓起步后柔和加速下沉离场，与从下往上减速叠入的入场曲线对称。
        CubicBezierEasingFunction easeExit = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.4f, 0.0f),
            new Vector2(0.9f, 0.45f));

        CubicBezierEasingFunction easeFade = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.25f, 0.1f),
            new Vector2(0.25f, 1.0f));

        const int stepDelayMs = 26;
        const int maxStaggerSteps = 4;
        const int translateDurationMs = 210;
        const int fadeDurationMs = 170;

        int maxFinishMs = fadeDurationMs;
        for (int i = 0; i < targets.Count; i++)
        {
            UIElement child = targets[i];
            ElementCompositionPreview.SetIsTranslationEnabled(child, true);
            Visual visual = ElementCompositionPreview.GetElementVisual(child);

            int relativeStep = i >= firstVisibleIndex ? Math.Min(i - firstVisibleIndex, maxStaggerSteps) : 0;
            int delayMs = relativeStep * stepDelayMs;

            Vector3KeyFrameAnimation translate = compositor.CreateVector3KeyFrameAnimation();
            translate.Target = "Translation";
            translate.InsertExpressionKeyFrame(0f, "this.StartingValue");
            translate.InsertKeyFrame(1f, new Vector3(0f, 28f, 0f), easeExit);
            translate.Duration = TimeSpan.FromMilliseconds(translateDurationMs);
            translate.DelayTime = TimeSpan.FromMilliseconds(delayMs);

            ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
            fade.Target = "Opacity";
            fade.InsertExpressionKeyFrame(0f, "this.StartingValue");
            fade.InsertKeyFrame(1f, 0f, easeFade);
            fade.Duration = TimeSpan.FromMilliseconds(fadeDurationMs);
            fade.DelayTime = TimeSpan.FromMilliseconds(delayMs);

            visual.StartAnimation("Translation", translate);
            visual.StartAnimation("Opacity", fade);

            maxFinishMs = Math.Max(maxFinishMs, delayMs + translateDurationMs);
        }

        await Task.Delay(maxFinishMs, cancellationToken);
    }

    /// <summary>
    /// 为元素挂载 WinUI 3 原生 Composition Implicit Offset 动画，
    /// 当单双列切换或同列卡片展开/收起导致坐标变化时，在合成线程平滑滑向新位置。
    /// </summary>
    public static void AttachSmoothOffsetAnimation(UIElement element, int durationMs = 260)
    {
        if (!IsSystemAnimationEnabled()) return;

        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        Compositor compositor = visual.Compositor;

        CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        Vector3KeyFrameAnimation offsetAnimation = compositor.CreateVector3KeyFrameAnimation();
        offsetAnimation.Target = "Offset";
        offsetAnimation.InsertExpressionKeyFrame(1f, "this.FinalValue", easeOut);
        offsetAnimation.Duration = TimeSpan.FromMilliseconds(durationMs);

        ImplicitAnimationCollection implicitAnimations = compositor.CreateImplicitAnimationCollection();
        implicitAnimations["Offset"] = offsetAnimation;
        visual.ImplicitAnimations = implicitAnimations;
    }

    /// <summary>
    /// 使用 WinUI 3 原生 Composition Translation 关键帧动画，将元素从旧布局偏移量平滑过渡到新位置（FLIP 模式）。
    /// 仅在发生行列切换时一次性触发，日常拖拉窗口缩放时零拖尾。
    /// </summary>
    public static void PlayTranslationFromOffset(UIElement element, Vector3 fromOffset, int durationMs = 280)
    {
        if (!IsSystemAnimationEnabled()) return;
        if (MathF.Abs(fromOffset.X) < 1f && MathF.Abs(fromOffset.Y) < 1f) return;

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        Compositor compositor = visual.Compositor;

        CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        Vector3KeyFrameAnimation anim = compositor.CreateVector3KeyFrameAnimation();
        anim.Target = "Translation";
        anim.InsertKeyFrame(0f, fromOffset);
        anim.InsertKeyFrame(1f, Vector3.Zero, easeOut);
        anim.Duration = TimeSpan.FromMilliseconds(durationMs);

        visual.StartAnimation("Translation", anim);
    }

    /// <summary>
    /// 为列表首屏可见项播放纯纵向错峰入场动画（用于降价历史列表行逐条平滑浮现）。
    /// </summary>
    public static void PlayStaggeredItemEntrance(UIElement item, int index, int baseDelayMs = 60, int stepDelayMs = 36, float offsetY = 22f, int durationMs = 300)
    {
        if (!IsSystemAnimationEnabled()) return;

        ElementCompositionPreview.SetIsTranslationEnabled(item, true);
        Visual visual = ElementCompositionPreview.GetElementVisual(item);
        Compositor compositor = visual.Compositor;

        CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        TimeSpan delay = TimeSpan.FromMilliseconds(baseDelayMs + Math.Max(0, index) * stepDelayMs);

        Vector3KeyFrameAnimation translate = compositor.CreateVector3KeyFrameAnimation();
        translate.Target = "Translation";
        translate.InsertKeyFrame(0f, new Vector3(0f, offsetY, 0f));
        translate.InsertKeyFrame(1f, Vector3.Zero, easeOut);
        translate.Duration = TimeSpan.FromMilliseconds(durationMs);
        translate.DelayTime = delay;
        translate.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Target = "Opacity";
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, easeOut);
        fade.Duration = TimeSpan.FromMilliseconds(Math.Min(durationMs, 220));
        fade.DelayTime = delay;
        fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;

        visual.StartAnimation("Translation", translate);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>预先将元素合成为透明下移起始态，供首帧揭幕时同步播放流畅入场动画。</summary>
    public static void PrepareEntrance(UIElement element, float offsetY = 0f)
    {
        if (!IsSystemAnimationEnabled()) return;

        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.Opacity = 0f;
        if (offsetY != 0f)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            visual.StopAnimation("Translation");
            visual.Properties.InsertVector3("Translation", new Vector3(0f, offsetY, 0f));
        }
    }

    /// <summary>播放单元素 Composition 淡入与可选纵向轻缓上浮（Fluent 减速曲线），并保持静息值干净。</summary>
    public static void PlayEntrance(UIElement element, float offsetY = 0f, int delayMs = 0, int durationMs = 280, int fadeDurationMs = 200)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!IsSystemAnimationEnabled())
        {
            visual.StopAnimation("Opacity");
            visual.Opacity = 1f;
            if (offsetY != 0f)
            {
                ElementCompositionPreview.SetIsTranslationEnabled(element, true);
                visual.StopAnimation("Translation");
                visual.Properties.InsertVector3("Translation", Vector3.Zero);
            }
            return;
        }

        // 先恢复基础静息值，再由动画接管，确保动画完毕或中断后终态始终可交互。
        visual.Opacity = 1f;
        if (offsetY != 0f)
        {
            ElementCompositionPreview.SetIsTranslationEnabled(element, true);
            visual.Properties.InsertVector3("Translation", Vector3.Zero);
        }

        Compositor compositor = visual.Compositor;
        CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.16f, 1.0f),
            new Vector2(0.30f, 1.0f));

        TimeSpan delay = TimeSpan.FromMilliseconds(Math.Max(0, delayMs));

        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Target = "Opacity";
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, easeOut);
        fade.Duration = TimeSpan.FromMilliseconds(Math.Max(60, fadeDurationMs));
        if (delayMs > 0)
        {
            fade.DelayTime = delay;
            fade.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
        }
        visual.StartAnimation("Opacity", fade);

        if (offsetY != 0f)
        {
            Vector3KeyFrameAnimation translate = compositor.CreateVector3KeyFrameAnimation();
            translate.Target = "Translation";
            translate.InsertKeyFrame(0f, new Vector3(0f, offsetY, 0f));
            translate.InsertKeyFrame(1f, Vector3.Zero, easeOut);
            translate.Duration = TimeSpan.FromMilliseconds(Math.Max(80, durationMs));
            if (delayMs > 0)
            {
                translate.DelayTime = delay;
                translate.DelayBehavior = AnimationDelayBehavior.SetInitialValueBeforeDelay;
            }
            visual.StartAnimation("Translation", translate);
        }
    }

    /// <summary>
    /// 轻量纯纵向微幅上浮 + 淡入（用于图表切换、空状态与卡片容器入场）。
    /// </summary>
    public static void PlaySubtleFadeUp(UIElement element, float offsetY = 10f, int durationMs = 260)
    {
        if (!IsSystemAnimationEnabled()) return;

        ElementCompositionPreview.SetIsTranslationEnabled(element, true);
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        Compositor compositor = visual.Compositor;

        CubicBezierEasingFunction easeOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        Vector3KeyFrameAnimation translate = compositor.CreateVector3KeyFrameAnimation();
        translate.Target = "Translation";
        translate.InsertKeyFrame(0f, new Vector3(0f, offsetY, 0f));
        translate.InsertKeyFrame(1f, Vector3.Zero, easeOut);
        translate.Duration = TimeSpan.FromMilliseconds(durationMs);

        ScalarKeyFrameAnimation fade = compositor.CreateScalarKeyFrameAnimation();
        fade.Target = "Opacity";
        fade.InsertKeyFrame(0f, 0f);
        fade.InsertKeyFrame(1f, 1f, easeOut);
        fade.Duration = TimeSpan.FromMilliseconds(Math.Min(durationMs, 200));

        visual.StartAnimation("Translation", translate);
        visual.StartAnimation("Opacity", fade);
    }

    /// <summary>
    /// 控制图标连续平滑旋转（用于“立即刷新”请求期间的视觉反馈）。
    /// </summary>
    public static void SetSpinAnimation(FrameworkElement element, bool spinning)
    {
        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        if (!spinning || !IsSystemAnimationEnabled())
        {
            visual.StopAnimation("RotationAngleInDegrees");
            visual.RotationAngleInDegrees = 0f;
            return;
        }

        float cx = element.ActualWidth > 0 ? (float)(element.ActualWidth / 2.0) : 5.5f;
        float cy = element.ActualHeight > 0 ? (float)(element.ActualHeight / 2.0) : 5.5f;
        visual.CenterPoint = new Vector3(cx, cy, 0f);

        Compositor compositor = visual.Compositor;
        LinearEasingFunction linear = compositor.CreateLinearEasingFunction();
        ScalarKeyFrameAnimation spin = compositor.CreateScalarKeyFrameAnimation();
        spin.Target = "RotationAngleInDegrees";
        spin.InsertKeyFrame(0f, 0f);
        spin.InsertKeyFrame(1f, 360f, linear);
        spin.Duration = TimeSpan.FromMilliseconds(850);
        spin.IterationBehavior = AnimationIterationBehavior.Forever;

        visual.StartAnimation("RotationAngleInDegrees", spin);
    }

    public enum NavIconMotion
    {
        Monitor,
        Account,
        Push,
        History
    }

    /// <summary>
    /// 为左侧 NavigationViewItem 的 FontIcon 挂载与底部设置齿轮一致的悬停/按下/选中微动效（基于 WinUI 3 Composition）。
    /// </summary>
    public static void AttachNavIconAnimation(NavigationViewItem item, FontIcon icon, NavIconMotion motion)
    {
        ElementCompositionPreview.SetIsTranslationEnabled(icon, true);

        item.PointerEntered += (_, _) => PlayNavIconMotion(icon, motion);
        item.PointerExited += (_, _) => ResetNavIconScale(icon);
        item.AddHandler(UIElement.PointerPressedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => PressNavIconScale(icon)),
            handledEventsToo: true);
        item.AddHandler(UIElement.PointerReleasedEvent,
            new Microsoft.UI.Xaml.Input.PointerEventHandler((_, _) => ResetNavIconScale(icon)),
            handledEventsToo: true);
        item.PointerCaptureLost += (_, _) => ResetNavIconScale(icon);
    }

    /// <summary>播放导航图标对应的语义化微动效（悬停或选中时触发）。</summary>
    public static void PlayNavIconMotion(FrameworkElement icon, NavIconMotion motion)
    {
        if (!IsSystemAnimationEnabled()) return;

        ElementCompositionPreview.SetIsTranslationEnabled(icon, true);
        Visual visual = ElementCompositionPreview.GetElementVisual(icon);
        Compositor compositor = visual.Compositor;

        float cx = icon.ActualWidth > 0 ? (float)(icon.ActualWidth / 2.0) : 8f;
        float cy = icon.ActualHeight > 0 ? (float)(icon.ActualHeight / 2.0) : 8f;
        visual.CenterPoint = new Vector3(cx, cy, 0f);

        CubicBezierEasingFunction ease = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        Vector3KeyFrameAnimation scale = compositor.CreateVector3KeyFrameAnimation();
        scale.Target = "Scale";
        scale.InsertKeyFrame(0f, Vector3.One);
        scale.InsertKeyFrame(0.4f, new Vector3(1.14f, 1.14f, 1f), ease);
        scale.InsertKeyFrame(1f, Vector3.One, ease);
        scale.Duration = TimeSpan.FromMilliseconds(340);
        visual.StartAnimation("Scale", scale);

        switch (motion)
        {
            case NavIconMotion.Monitor:
            {
                ScalarKeyFrameAnimation tilt = compositor.CreateScalarKeyFrameAnimation();
                tilt.Target = "RotationAngleInDegrees";
                tilt.InsertKeyFrame(0f, 0f);
                tilt.InsertKeyFrame(0.35f, -10f, ease);
                tilt.InsertKeyFrame(0.7f, 6f, ease);
                tilt.InsertKeyFrame(1f, 0f, ease);
                tilt.Duration = TimeSpan.FromMilliseconds(360);
                visual.StartAnimation("RotationAngleInDegrees", tilt);
                break;
            }
            case NavIconMotion.Account:
            {
                Vector3KeyFrameAnimation hop = compositor.CreateVector3KeyFrameAnimation();
                hop.Target = "Translation";
                hop.InsertKeyFrame(0f, Vector3.Zero);
                hop.InsertKeyFrame(0.4f, new Vector3(0f, -2.2f, 0f), ease);
                hop.InsertKeyFrame(1f, Vector3.Zero, ease);
                hop.Duration = TimeSpan.FromMilliseconds(320);
                visual.StartAnimation("Translation", hop);
                break;
            }
            case NavIconMotion.Push:
            {
                Vector3KeyFrameAnimation send = compositor.CreateVector3KeyFrameAnimation();
                send.Target = "Translation";
                send.InsertKeyFrame(0f, Vector3.Zero);
                send.InsertKeyFrame(0.4f, new Vector3(3.0f, 0f, 0f), ease);
                send.InsertKeyFrame(1f, Vector3.Zero, ease);
                send.Duration = TimeSpan.FromMilliseconds(340);
                visual.StartAnimation("Translation", send);
                break;
            }
            case NavIconMotion.History:
            {
                ScalarKeyFrameAnimation rewind = compositor.CreateScalarKeyFrameAnimation();
                rewind.Target = "RotationAngleInDegrees";
                rewind.InsertKeyFrame(0f, 0f);
                rewind.InsertKeyFrame(0.4f, -30f, ease);
                rewind.InsertKeyFrame(1f, 0f, ease);
                rewind.Duration = TimeSpan.FromMilliseconds(360);
                visual.StartAnimation("RotationAngleInDegrees", rewind);
                break;
            }
        }
    }

    private static void PressNavIconScale(FrameworkElement icon)
    {
        if (!IsSystemAnimationEnabled()) return;

        Visual visual = ElementCompositionPreview.GetElementVisual(icon);
        float cx = icon.ActualWidth > 0 ? (float)(icon.ActualWidth / 2.0) : 8f;
        float cy = icon.ActualHeight > 0 ? (float)(icon.ActualHeight / 2.0) : 8f;
        visual.CenterPoint = new Vector3(cx, cy, 0f);

        Vector3KeyFrameAnimation press = visual.Compositor.CreateVector3KeyFrameAnimation();
        press.Target = "Scale";
        press.InsertKeyFrame(1f, new Vector3(0.88f, 0.88f, 1f));
        press.Duration = TimeSpan.FromMilliseconds(80);
        visual.StartAnimation("Scale", press);
    }

    private static void ResetNavIconScale(FrameworkElement icon)
    {
        if (!IsSystemAnimationEnabled()) return;

        Visual visual = ElementCompositionPreview.GetElementVisual(icon);
        CubicBezierEasingFunction ease = visual.Compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.1f, 0.9f),
            new Vector2(0.2f, 1.0f));

        Vector3KeyFrameAnimation release = visual.Compositor.CreateVector3KeyFrameAnimation();
        release.Target = "Scale";
        release.InsertKeyFrame(1f, Vector3.One, ease);
        release.Duration = TimeSpan.FromMilliseconds(160);
        visual.StartAnimation("Scale", release);
    }

    /// <summary>预先将元素合成为透明缩小心形起始态，避免首帧闪现。</summary>
    public static void PrepareFadeScaleIn(FrameworkElement element, float initialScale = 0.6f)
    {
        if (!IsSystemAnimationEnabled()) return;

        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        visual.StopAnimation("Opacity");
        visual.StopAnimation("Scale");
        visual.Opacity = 0f;
        visual.Scale = new Vector3(initialScale, initialScale, 1f);
    }

    /// <summary>
    /// 使用 WinUI 3 原生 Composition 对元素播放缓入缓出（Opacity + 居中 Scale），
    /// 适用于导航角标（InfoBadge）的出现与消失过渡。
    /// </summary>
    public static void PlayFadeScale(FrameworkElement element, bool visible, Action? onHidden = null, float hiddenScale = 0.6f, int durationMs = 220)
    {
        if (!IsSystemAnimationEnabled())
        {
            Visual immediate = ElementCompositionPreview.GetElementVisual(element);
            immediate.StopAnimation("Opacity");
            immediate.StopAnimation("Scale");
            immediate.Opacity = visible ? 1f : 0f;
            immediate.Scale = Vector3.One;
            if (!visible) onHidden?.Invoke();
            return;
        }

        Visual visual = ElementCompositionPreview.GetElementVisual(element);
        Compositor compositor = visual.Compositor;

        float cx = element.ActualWidth > 0 ? (float)(element.ActualWidth / 2.0) : 8f;
        float cy = element.ActualHeight > 0 ? (float)(element.ActualHeight / 2.0) : 8f;
        visual.CenterPoint = new Vector3(cx, cy, 0f);

        // 标准缓入缓出曲线：cubic-bezier(0.42, 0.0, 0.58, 1.0)
        CubicBezierEasingFunction easeInOut = compositor.CreateCubicBezierEasingFunction(
            new Vector2(0.42f, 0f),
            new Vector2(0.58f, 1f));

        TimeSpan duration = TimeSpan.FromMilliseconds(durationMs);

        ScalarKeyFrameAnimation opacityAnim = compositor.CreateScalarKeyFrameAnimation();
        opacityAnim.Target = "Opacity";
        opacityAnim.InsertKeyFrame(1f, visible ? 1f : 0f, easeInOut);
        opacityAnim.Duration = duration;

        Vector3KeyFrameAnimation scaleAnim = compositor.CreateVector3KeyFrameAnimation();
        scaleAnim.Target = "Scale";
        scaleAnim.InsertKeyFrame(1f, visible ? Vector3.One : new Vector3(hiddenScale, hiddenScale, 1f), easeInOut);
        scaleAnim.Duration = duration;

        if (!visible && onHidden is not null)
        {
            CompositionScopedBatch batch = compositor.CreateScopedBatch(CompositionBatchTypes.Animation);
            batch.Completed += (_, _) =>
            {
                batch.Dispose();
                onHidden();
            };
            visual.StartAnimation("Opacity", opacityAnim);
            visual.StartAnimation("Scale", scaleAnim);
            batch.End();
        }
        else
        {
            visual.StartAnimation("Opacity", opacityAnim);
            visual.StartAnimation("Scale", scaleAnim);
        }
    }

    private static readonly ConditionalWeakTable<ContentDialog, object> MouseBackCloseDialogs = new();

    /// <summary>判断指定 ContentDialog 是否允许通过鼠标侧键（XButton1）返回关闭。</summary>
    public static bool IsCloseOnMouseBackEnabled(ContentDialog dialog) =>
        MouseBackCloseDialogs.TryGetValue(dialog, out _);

    /// <summary>
    /// 以 WinUI 3 原生 Composition 缓动动画（Scale + Translation + Opacity）展示 ContentDialog，
    /// 直接驱动整体卡片容器 BackgroundElement 与遮罩层 SmokeLayerBackground，
    /// 并中和原生模板 1.05→1.0 的反向缩放冲突，保证入场整洁跟手且退场自然柔和。
    /// </summary>
    public static async Task<ContentDialogResult> ShowAnimatedDialogAsync(ContentDialog dialog, bool closeOnMouseBack = false)
    {
        if (dialog.RequestedTheme == ElementTheme.Default)
            SyncThemeWithWindow(dialog);

        (PointerEventHandler? pressed, PointerEventHandler? released) mouseBackHandlers = default;
        if (closeOnMouseBack)
            mouseBackHandlers = AttachMouseBackCloseHandlers(dialog);

        if (IsSystemAnimationEnabled())
            AttachDialogEntranceAnimation(dialog);

        try
        {
            return await dialog.ShowAsync();
        }
        finally
        {
            if (mouseBackHandlers.pressed is not null)
                dialog.RemoveHandler(UIElement.PointerPressedEvent, mouseBackHandlers.pressed);
            if (mouseBackHandlers.released is not null)
                dialog.RemoveHandler(UIElement.PointerReleasedEvent, mouseBackHandlers.released);
        }
    }

    private static (PointerEventHandler Pressed, PointerEventHandler Released) AttachMouseBackCloseHandlers(ContentDialog dialog)
    {
        MouseBackCloseDialogs.AddOrUpdate(dialog, new object());
        PointerEventHandler pressed = (_, e) =>
        {
            if (e.GetCurrentPoint(dialog).Properties.PointerUpdateKind != PointerUpdateKind.XButton1Pressed)
                return;

            if ((Application.Current as App)?.MainWindow is MainWindow mainWindow)
                mainWindow.NotifyXamlXButton1Pressed();
            e.Handled = true;
            dialog.Hide();
        };
        PointerEventHandler released = (_, e) =>
        {
            if (e.GetCurrentPoint(dialog).Properties.PointerUpdateKind != PointerUpdateKind.XButton1Released)
                return;

            if ((Application.Current as App)?.MainWindow is MainWindow mainWindow)
                mainWindow.NotifyXamlXButton1Released();
        };
        dialog.AddHandler(UIElement.PointerPressedEvent, pressed, handledEventsToo: true);
        dialog.AddHandler(UIElement.PointerReleasedEvent, released, handledEventsToo: true);
        return (pressed, released);
    }

    private static void AttachDialogEntranceAnimation(ContentDialog dialog)
    {
        void OnDialogLoaded(object sender, RoutedEventArgs e)
        {
            dialog.Loaded -= OnDialogLoaded;

            NormalizeBuiltInDialogTransitions(dialog);

            FrameworkElement? cardHost = FindVisualChildByName(dialog, "BackgroundElement")
                                      ?? FindVisualChildByName(dialog, "DialogSpace");
            if (cardHost is null) return;

            FrameworkElement? smokeLayer = FindVisualChildByName(dialog, "SmokeLayerBackground");

            // BackgroundElement 默认模板同时设置了 RenderTransform（ScaleTransform）与 RenderTransformOrigin="0.5,0.5"，
            // 二者都会阻止后续读写 Scale / Translation / CenterPoint / *Transition；停用内置时间线后一并清除。
            cardHost.ClearValue(UIElement.RenderTransformProperty);
            cardHost.ClearValue(UIElement.RenderTransformOriginProperty);

            // 先置为透明起始态，避免等待布局测量期间闪出一帧静止画面。
            cardHost.Opacity = 0;
            cardHost.Translation = new Vector3(0f, 12f, 0f);
            cardHost.Scale = new Vector3(0.95f, 0.95f, 1f);
            if (smokeLayer is not null)
                smokeLayer.Opacity = 0;

            bool started = false;
            void StartEntrance()
            {
                if (started || !cardHost.IsLoaded) return;
                started = true;

                float cx = cardHost.ActualWidth > 0 ? (float)(cardHost.ActualWidth / 2.0) : 200f;
                float cy = cardHost.ActualHeight > 0 ? (float)(cardHost.ActualHeight / 2.0) : 140f;
                cardHost.CenterPoint = new Vector3(cx, cy, 0f);

                // 恢复最终静息属性值，再由 GPU Composition 关键帧接管，确保动画结束后命中测试完全同步。
                cardHost.Opacity = 1;
                cardHost.Translation = Vector3.Zero;
                cardHost.Scale = Vector3.One;
                if (smokeLayer is not null)
                    smokeLayer.Opacity = 1;

                Compositor compositor = CompositionTarget.GetCompositorForCurrentThread();
                // Fluent 指数型柔和减速曲线，避免突兀刹停。
                CubicBezierEasingFunction motionEase = compositor.CreateCubicBezierEasingFunction(
                    new Vector2(0.16f, 1.0f),
                    new Vector2(0.30f, 1.0f));
                CubicBezierEasingFunction fadeEase = compositor.CreateCubicBezierEasingFunction(
                    new Vector2(0.10f, 0.9f),
                    new Vector2(0.20f, 1.0f));

                ScalarKeyFrameAnimation cardOpacity = compositor.CreateScalarKeyFrameAnimation();
                cardOpacity.Target = "Opacity";
                cardOpacity.InsertKeyFrame(0f, 0f);
                cardOpacity.InsertKeyFrame(1f, 1f, fadeEase);
                cardOpacity.Duration = TimeSpan.FromMilliseconds(180);

                Vector3KeyFrameAnimation cardTranslation = compositor.CreateVector3KeyFrameAnimation();
                cardTranslation.Target = "Translation";
                cardTranslation.InsertKeyFrame(0f, new Vector3(0f, 12f, 0f));
                cardTranslation.InsertKeyFrame(1f, Vector3.Zero, motionEase);
                cardTranslation.Duration = TimeSpan.FromMilliseconds(260);

                Vector3KeyFrameAnimation cardScale = compositor.CreateVector3KeyFrameAnimation();
                cardScale.Target = "Scale";
                cardScale.InsertKeyFrame(0f, new Vector3(0.95f, 0.95f, 1f));
                cardScale.InsertKeyFrame(1f, Vector3.One, motionEase);
                cardScale.Duration = TimeSpan.FromMilliseconds(260);

                cardHost.StartAnimation(cardOpacity);
                cardHost.StartAnimation(cardTranslation);
                cardHost.StartAnimation(cardScale);

                if (smokeLayer is not null)
                {
                    ScalarKeyFrameAnimation smokeOpacity = compositor.CreateScalarKeyFrameAnimation();
                    smokeOpacity.Target = "Opacity";
                    smokeOpacity.InsertKeyFrame(0f, 0f);
                    smokeOpacity.InsertKeyFrame(1f, 1f, fadeEase);
                    smokeOpacity.Duration = TimeSpan.FromMilliseconds(200);
                    smokeLayer.StartAnimation(smokeOpacity);
                }
            }

            if (cardHost.ActualWidth > 0 && cardHost.ActualHeight > 0)
                StartEntrance();
            else if (!dialog.DispatcherQueue.TryEnqueue(StartEntrance))
                StartEntrance();
        }

        dialog.Loaded += OnDialogLoaded;
    }

    private static void NormalizeBuiltInDialogTransitions(ContentDialog dialog)
    {
        if (FindVisualChildByName(dialog, "Container") is not FrameworkElement container)
            return;

        foreach (VisualStateGroup group in VisualStateManager.GetVisualStateGroups(container))
        {
            if (group.Name != "DialogShowingStates") continue;

            foreach (VisualTransition transition in group.Transitions)
            {
                if (transition.To == "DialogShowing")
                {
                    // 停掉并清除模板内置的 1.05→1.0 反向缩放，防止与自定义入场缩放叠加抖动。
                    transition.Storyboard?.Stop();
                    transition.Storyboard = null;
                }
                else if (transition.To == "DialogHidden" && transition.Storyboard is Storyboard hideStoryboard)
                {
                    // 清理未使用的 ScaleTransform 缩放时间线，让退场通过 LayoutRoot 透明淡出柔和结束。
                    for (int i = hideStoryboard.Children.Count - 1; i >= 0; i--)
                    {
                        if (Storyboard.GetTargetName(hideStoryboard.Children[i]) == "ScaleTransform")
                            hideStoryboard.Children.RemoveAt(i);
                    }
                }
            }

            break;
        }
    }

    private static FrameworkElement? FindVisualChildByName(DependencyObject root, string name)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int i = 0; i < count; i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && fe.Name == name)
                return fe;

            if (FindVisualChildByName(child, name) is FrameworkElement nested)
                return nested;
        }
        return null;
    }
}
