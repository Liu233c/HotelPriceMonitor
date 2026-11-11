using ctripHotelMonitor.Ctrip;
using ctripHotelMonitor.Core;
using ctripHotelMonitor.Pages;
using DevWinUI;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI;
using Windows.UI.ViewManagement;
using System;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Windows.Graphics;
using WinRT.Interop;
using System.IO;

namespace ctripHotelMonitor;

public sealed partial class MainWindow : Window
{
    private bool _isInitializing = true;
    private bool _profileLoadStarted;
    private string _footerNickname = "";
    private string _footerProfileStateKey = "Account.NotSignedIn";
    private AccountManagementPage? _accountManagementPage;
    private SystemTrayIcon? _trayIcon;
    private int _onboardingStep = -1;
    private bool _onboardingActive;
    private bool _onboardingBusy;
    private bool _forceClose;
    private bool _closeDialogOpen;

    /// <summary>全局提醒浮层的标识，价格监控页通过它显示监控开关提示。</summary>
    public const string GrowlToken = "price-monitor";

    /// <summary>标题栏副标题显示程序版本号（取前三位，例如 1.0.5）。</summary>
    private static string DisplayVersion
    {
        get
        {
            Version? version = typeof(App).Assembly.GetName().Version;
            return version is null ? "" : $"{version.Major}.{version.Minor}.{version.Build}";
        }
    }


    public MainWindow()
    {
        InitializeComponent();
        Growl.Register(GrowlToken, GrowlHost);
        CtripSession.SessionCleared += CtripSession_SessionCleared;
        CtripSession.SessionChanged += CtripSession_SessionChanged;
        Closed += (_, _) =>
        {
            SaveWindowSize();

            // 关闭动画结束后再做清理。WebView2 的 Close() 偶尔会等浏览器进程，
            // 放在关闭流程里就会表现为“点 X 后要转一会才关”。
            if (!DispatcherQueue.TryEnqueue(ShutdownApplication))
                ShutdownApplication();
        };

        _footerProfileStateKey = CtripSession.IsSignedIn
            ? "Account.ProfileLoading"
            : "Account.NotSignedIn";

        RestoreWindowSize();
        if (TryGetAppWindow() is AppWindow windowForClose)
            windowForClose.Closing += OnAppWindowClosing;
        // 使用原生 TitleBar 控件：扩展内容到标题栏区域，由控件自己处理拖动与返回/导航按钮。
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        ApplyWindowIcon();

        // 标题栏 48px 时窗口按钮也要跟着变高（必须在 ExtendsContentIntoTitleBar = true 之后设置）。
        if (TryGetAppWindow() is AppWindow appWindow && AppWindowTitleBar.IsCustomizationSupported())
            appWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        ApplyLanguage();
        ApplyTheme(AppSettings.Theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        });

        RootGrid.ActualThemeChanged += (_, _) => UpdateTitleBarButtonColors();
        ApplyMinimumWindowSize();

        NavView.SizeChanged += (_, e) =>
        {
            bool compact = e.NewSize.Width < 900;
            if (compact == (NavView.PaneDisplayMode == NavigationViewPaneDisplayMode.LeftCompact)) return;

            NavView.PaneDisplayMode = compact
                ? NavigationViewPaneDisplayMode.LeftCompact
                : NavigationViewPaneDisplayMode.Left;
            NavView.IsPaneOpen = !compact;
            UpdateProfileFooterLayout();
        };

        // 紧凑栏里点汉堡按钮会把导航栏重新展开，此时头像要恢复成展开态。
        NavView.PaneOpened += (_, _) => UpdateProfileFooterLayout();
        NavView.PaneClosed += (_, _) => UpdateProfileFooterLayout();


        NavFrame.Navigate(typeof(PriceMonitorPage));
        NavFrame.BackStack.Clear();
        _isInitializing = false;
        NavView.SelectedItem = NavView.MenuItems[0];
        RootGrid.Loaded += async (_, _) =>
        {
            // 窗口加载完成后再创建托盘图标，避免构造阶段 AppWindow 尚未就绪导致创建失败。
            InitializeTrayIcon();

            // 首帧之后再注册通知（注册本身约 300ms）。
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => App.InitNotifications());
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => _ = LoadFooterProfileAsync());

            // 首次启动先要求同意隐私政策；不同意则退出。
            if (!PrivacyConsentStore.IsAccepted && !await ShowPrivacyConsentAsync())
                return;

            // 首次启动时展示引导。
            if (!OnboardingStore.IsCompleted)
                _ = StartOnboardingAsync();
        };
    }

    /// <summary>首次启动的隐私政策同意对话框；返回 false 表示用户不同意并已退出。</summary>
    private async Task<bool> ShowPrivacyConsentAsync()
    {
        var panel = new StackPanel { Spacing = 10, MaxWidth = 460 };
        panel.Children.Add(new TextBlock
        {
            Text = AppLanguage.Get("Privacy.Body"),
            TextWrapping = TextWrapping.Wrap
        });

        var link = new HyperlinkButton
        {
            Content = AppLanguage.Get("Privacy.Link"),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Left
        };
        link.Click += async (_, _) => await AppLinks.OpenAsync(AppLinks.PrivacyPolicy);
        panel.Children.Add(link);

        var dialog = new ContentDialog
        {
            XamlRoot = RootGrid.XamlRoot,
            Title = AppLanguage.Get("Privacy.Title"),
            Content = panel,
            PrimaryButtonText = AppLanguage.Get("Privacy.Accept"),
            CloseButtonText = AppLanguage.Get("Privacy.Decline"),
            DefaultButton = ContentDialogButton.Primary
        };

        ContentDialogResult result;
        try
        {
            result = await dialog.ShowAsync();
        }
        catch (Exception)
        {
            Application.Current.Exit();
            return false;
        }

        if (result == ContentDialogResult.Primary)
        {
            PrivacyConsentStore.Accept();
            return true;
        }

        Application.Current.Exit();
        return false;
    }

    /// <summary>
    /// 导航栏折叠时只保留头像并居中显示；展开时显示昵称，头像用 -2 边距对准菜单图标。
    /// 紧凑条目的内容区左边距是 8，20 宽的头像再补 2 正好在 40 宽的条目里居中。
    /// </summary>
    private void UpdateProfileFooterLayout()
    {
        bool collapsed = NavView.PaneDisplayMode == NavigationViewPaneDisplayMode.LeftCompact
                         && !NavView.IsPaneOpen;

        FooterNicknameText.Visibility = collapsed ? Visibility.Collapsed : Visibility.Visible;
        FooterAvatar.Margin = collapsed ? new Thickness(2, 0, 0, 0) : new Thickness(-2, 0, 0, 0);
    }

    private static Type? GetPageType(NavigationViewItem item) => item.Tag?.ToString() switch
    {
        "monitor" => typeof(PriceMonitorPage),
        "accounts" => typeof(AccountManagementPage),
        "push" => typeof(PushPage),
        "history" => typeof(HistoryPage),
        _ => null
    };

    /// <summary>
    /// 监控开关状态：开启时在“价格监控”菜单项上显示成功图标角标（SuccessIconInfoBadgeStyle），关闭时移除。
    /// </summary>
    public void SetMonitoringBadge(bool enabled)
    {
        if (enabled)
        {
            Menu1.InfoBadge = new InfoBadge
            {
                Style = (Style)Application.Current.Resources["SuccessIconInfoBadgeStyle"]
            };
        }
        else
        {
            Menu1.InfoBadge = null;
        }
    }

    /// <summary>供价格监控页调用：跳到消息推送页并同步左侧选中项。</summary>
    public void NavigateToPush()
    {
        if (NavFrame.CurrentSourcePageType != typeof(PushPage))
            NavFrame.Navigate(typeof(PushPage));

        SyncNavSelection(typeof(PushPage));
    }

    /// <summary>供“去登录”按钮调用：跳到账号管理页并同步左侧选中项。</summary>
    public void NavigateToAccount()
    {
        if (NavFrame.CurrentSourcePageType != typeof(AccountManagementPage))
            NavFrame.Navigate(typeof(AccountManagementPage));

        SyncNavSelection(typeof(AccountManagementPage));
    }

    // ---- 首次启动引导 ----

    private async Task StartOnboardingAsync()
    {
        await Task.Delay(800);
        if (OnboardingStore.IsCompleted) return;
        if (PriceMonitorPage.CurrentInstance is not PriceMonitorPage) return;

        _onboardingActive = true;
        await ShowOnboardingStepAsync(0);
    }

    /// <summary>
    /// 依次展示引导：账号管理 → 酒店搜索框 → 入住日期 → 获取数据 → 价格监控 →
    /// 预期价格 → 开启监控。后两步需要先切到“价格监控”面板。
    /// </summary>
    private async Task ShowOnboardingStepAsync(int index)
    {
        if (!_onboardingActive || _onboardingBusy) return;

        if (PriceMonitorPage.CurrentInstance is not PriceMonitorPage page)
        {
            CompleteOnboarding();
            return;
        }

        _onboardingBusy = true;
        try
        {
            _onboardingStep = index;

            // 每一步都先关闭再重新打开：只改 Target 时提示会原地跳过去，没有入场动画，
            // 首页那几步看起来就像“突然出现”，而切换视图那一步反而有动画。
            OnboardingTip.IsOpen = false;
            await Task.Delay(200);

            if (index >= 5)
            {
                page.ShowMonitoringView();
                await Task.Delay(450);
            }
            else
            {
                page.ShowFindRoomsView();
                await Task.Delay(index == 0 ? 100 : 150);
            }

            if (!_onboardingActive) return;

            FrameworkElement? target;
            string titleKey;
            string bodyKey;

            switch (index)
            {
                case 0:
                    target = Menu2;
                    titleKey = "Onboarding.Account.Title";
                    bodyKey = "Onboarding.Account.Body";
                    break;
                case 1:
                    target = page.OnboardingSearchTarget;
                    titleKey = "Onboarding.Search.Title";
                    bodyKey = "Onboarding.Search.Body";
                    break;
                case 2:
                    target = page.OnboardingCheckInTarget;
                    titleKey = "Onboarding.CheckIn.Title";
                    bodyKey = "Onboarding.CheckIn.Body";
                    break;
                case 3:
                    target = page.OnboardingFetchTarget;
                    titleKey = "Onboarding.Fetch.Title";
                    bodyKey = "Onboarding.Fetch.Body";
                    break;
                case 4:
                    target = page.OnboardingMonitorTabTarget;
                    titleKey = "Onboarding.MonitorTab.Title";
                    bodyKey = "Onboarding.MonitorTab.Body";
                    break;
                case 5:
                    target = page.OnboardingExpectedPriceTarget;
                    titleKey = "Onboarding.ExpectedPrice.Title";
                    bodyKey = "Onboarding.ExpectedPrice.Body";
                    break;
                case 6:
                    target = page.OnboardingMonitorToggleTarget;
                    titleKey = "Onboarding.MonitorToggle.Title";
                    bodyKey = "Onboarding.MonitorToggle.Body";
                    break;
                default:
                    CompleteOnboarding();
                    return;
            }

            if (target is null)
            {
                _onboardingBusy = false;
                await ShowOnboardingStepAsync(index + 1);
                return;
            }

            OnboardingTip.Target = target;
            OnboardingTip.Title = AppLanguage.Get(titleKey);
            OnboardingTip.Subtitle = AppLanguage.Get(bodyKey);
            bool isLastStep = index >= 6;
            OnboardingTip.ActionButtonContent = AppLanguage.Get(isLastStep ? "Onboarding.Finish" : "Onboarding.Next");
            OnboardingTip.CloseButtonContent = isLastStep ? string.Empty : AppLanguage.Get("Onboarding.Skip");
            OnboardingTip.IsOpen = true;
        }
        finally
        {
            _onboardingBusy = false;
        }
    }

    private void OnboardingTip_ActionButtonClick(TeachingTip sender, object args)
    {
        if (!_onboardingActive || _onboardingBusy) return;

        if (_onboardingStep >= 6)
        {
            CompleteOnboarding();
            return;
        }

        _ = ShowOnboardingStepAsync(_onboardingStep + 1);
    }

    private void OnboardingTip_CloseButtonClick(TeachingTip sender, object args) => CompleteOnboarding();

    private void CompleteOnboarding()
    {
        _onboardingActive = false;
        _onboardingStep = -1;
        OnboardingTip.IsOpen = false;
        OnboardingStore.MarkCompleted();
    }

    // ---- 托盘图标 ----

    /// <summary>
    /// 显示右上角的轻量提示（Growl）。
    /// 背景使用应用内 Mica/Acrylic 材质，避免半透明提示透出下面的页面文字。
    /// </summary>
    public void ShowGrowl(string title, string message, InfoBarSeverity severity)
    {
        Growl.Info(new GrowlInfo
        {
            Title = title,
            Message = message,
            Token = GrowlToken,
            Severity = severity,
            ShowDateTime = false,
            IsClosable = true,
            WaitTime = TimeSpan.FromSeconds(4)
        });

        if (GrowlHost.Children.Count == 0 || GrowlHost.Children[0] is not Growl growl) return;

        growl.Background = GetGrowlBackground();
        growl.BorderBrush = TryGetThemeBrush("CardStrokeColorDefaultBrush");
        growl.BorderThickness = new Thickness(1);
        growl.CornerRadius = new CornerRadius(8);
    }

    private static Brush GetGrowlBackground()
    {
        // AcrylicInAppFillColorDefaultBrush 是 WinUI 自带的应用内亚克力材质，观感接近 Mica。
        Brush? brush = TryGetThemeBrush("AcrylicInAppFillColorDefaultBrush")
                       ?? TryGetThemeBrush("CardBackgroundFillColorDefaultBrush");
        return brush ?? new SolidColorBrush(Colors.Black);
    }

    private static Brush? TryGetThemeBrush(string key)
    {
        try
        {
            return Application.Current.Resources[key] as Brush;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private void InitializeTrayIcon()
    {
        try
        {
            string iconPath = GetTrayIconPath();
            if (iconPath.Length == 0) return;

            _trayIcon = new SystemTrayIcon(1, iconPath, AppLanguage.Get("Tray.Tooltip"));
            _trayIcon.LeftClick += (_, _) => App.ToForeground();
            _trayIcon.RightClick += (_, e) => e.Flyout = BuildTrayMenu();
            _trayIcon.IsVisible = true;
        }
        catch (Exception)
        {
            // 托盘不可用时不影响主窗口与监控功能。
            _trayIcon = null;
        }
    }

    /// <summary>
    /// 未打包发布不再带 Assets 文件夹；优先用目录里的图标，否则从程序集内嵌资源释放到本地缓存。
    /// </summary>
    private static string GetTrayIconPath()
    {
        string direct = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
        if (File.Exists(direct)) return direct;

        try
        {
            using Stream? embedded = typeof(MainWindow).Assembly
                .GetManifestResourceStream("ctripHotelMonitor.TrayIcon.ico");
            if (embedded is null) return "";

            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "ctripHotelMonitor");
            Directory.CreateDirectory(directory);
            string cached = Path.Combine(directory, "tray-icon.ico");
            if (!File.Exists(cached) || new FileInfo(cached).Length == 0)
            {
                using FileStream output = File.Create(cached);
                embedded.CopyTo(output);
            }

            return cached;
        }
        catch (Exception)
        {
            return "";
        }
    }

    /// <summary>
    /// 托盘右键菜单：打开窗口 / 开关监控 / 开关通知 / 分隔线 / 退出。
    /// 每次打开都按当前状态重建，菜单文字与实际状态一致。
    /// </summary>
    private MenuFlyout BuildTrayMenu()
    {
        var menu = new MenuFlyout();

        var openItem = new MenuFlyoutItem
        {
            Text = AppLanguage.Get("Tray.OpenWindow"),
            Icon = new FontIcon { Glyph = "\uE8A7" }
        };
        openItem.Click += (_, _) => App.ToForeground();
        menu.Items.Add(openItem);

        bool monitoring = PriceMonitorPage.CurrentInstance?.IsMonitoring == true;
        var monitorItem = new MenuFlyoutItem
        {
            Text = AppLanguage.Get(monitoring ? "Tray.StopMonitoring" : "Tray.StartMonitoring"),
            Icon = new FontIcon { Glyph = "\uE768" }
        };
        monitorItem.Click += (_, _) => PriceMonitorPage.CurrentInstance?.ToggleMonitoringFromTray();
        menu.Items.Add(monitorItem);

        // “通知”二级菜单：分别控制 Windows 通知与 Gotify 通知。
        var notificationsMenu = new MenuFlyoutSubItem
        {
            Text = AppLanguage.Get("Tray.Notifications"),
            Icon = new FontIcon { Glyph = "\uEA8F" }
        };

        var windowsNotifications = new ToggleMenuFlyoutItem
        {
            Text = AppLanguage.Get("Tray.WindowsNotifications"),
            IsChecked = AppSettings.SystemNotificationEnabled
        };
        windowsNotifications.Click += (_, _) =>
        {
            AppSettings.SaveSystemNotificationEnabled(windowsNotifications.IsChecked);
            SyncPushPageNotificationState();
        };
        notificationsMenu.Items.Add(windowsNotifications);

        var gotifyNotifications = new ToggleMenuFlyoutItem
        {
            Text = AppLanguage.Get("Tray.GotifyNotifications"),
            IsChecked = AppSettings.GotifyNotificationEnabled
        };
        gotifyNotifications.Click += (_, _) =>
        {
            AppSettings.SaveGotifyNotificationEnabled(gotifyNotifications.IsChecked);
            SyncPushPageNotificationState();
        };
        notificationsMenu.Items.Add(gotifyNotifications);

        menu.Items.Add(notificationsMenu);

        // 与截图一致：退出前加一条分隔线，避免误点。
        menu.Items.Add(new MenuFlyoutSeparator());

        var exitItem = new MenuFlyoutItem
        {
            Text = AppLanguage.Get("Tray.Exit"),
            Icon = new FontIcon { Glyph = "\uE7E8" }
        };
        exitItem.Click += (_, _) => Close();   // Closed 中会释放托盘并退出进程
        menu.Items.Add(exitItem);

        return menu;
    }

    private void SyncPushPageNotificationState()
    {
        // 消息推送页正在显示时同步它的两个通知开关。
        if (NavFrame.Content is PushPage pushPage)
            pushPage.SyncNotificationState();
    }
    private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
    {
        if (_isInitializing || args.SelectedItem is not NavigationViewItem item)
            return;

        Type? pageType = GetPageType(item);
        if (pageType is not null && NavFrame.CurrentSourcePageType != pageType)
            NavFrame.Navigate(pageType);
    }

    private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (!args.IsSettingsInvoked) return;

        if (NavFrame.CurrentSourcePageType != typeof(SettingsPage))
            NavFrame.Navigate(typeof(SettingsPage));
    }

    private void NavFrame_Navigated(object sender, NavigationEventArgs e)
    {
        // 返回按钮跟随导航栈显示；x:Bind 对 Frame.CanGoBack 这种普通属性不会自动通知，这里显式同步。
        AppTitleBar.IsBackButtonVisible = NavFrame.CanGoBack;

        // 用返回按钮回退时，左侧导航的高亮要跟着回到对应页面。
        SyncNavSelection(e.SourcePageType);

        if (e.Content is AccountManagementPage accountPage)
            _accountManagementPage = accountPage;

        ApplyLanguage();
    }

    /// <summary>把左侧导航选中项切换到当前页面，避免返回后高亮与实际页面不一致。</summary>
    private void SyncNavSelection(Type? pageType)
    {
        if (pageType == typeof(SettingsPage))
        {
            NavView.SelectedItem = NavView.SettingsItem;
            return;
        }

        foreach (object item in NavView.MenuItems)
        {
            if (item is NavigationViewItem navItem && GetPageType(navItem) == pageType)
            {
                if (!ReferenceEquals(NavView.SelectedItem, navItem))
                {
                    _isInitializing = true;
                    NavView.SelectedItem = navItem;
                    _isInitializing = false;
                }

                return;
            }
        }
    }

    private void TitleBar_BackRequested(TitleBar sender, object args)
    {
        if (NavFrame.CanGoBack)
            NavFrame.GoBack();
    }

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args) =>
        NavView.IsPaneOpen = !NavView.IsPaneOpen;

    private void ProfileFooterItem_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (ProfileFooterItem.ContextFlyout is MenuFlyout flyout)
            flyout.ShowAt(ProfileFooterItem);
    }

    private async void ProfileSignOutMenuItem_Click(object sender, RoutedEventArgs e)
    {
        if (await UiHelpers.ConfirmSignOutAsync(RootGrid.XamlRoot))
            CtripSession.Clear();
    }

    /// <summary>账号页登录/切换账号后：刷新左下角登录状态与当前监控页的账号信息。</summary>
    private void CtripSession_SessionChanged(object? sender, EventArgs e)
    {
        // 事件可能在账号页按钮点击/WebView 导航过程中触发，延后一拍再更新界面，避免重入。
        DispatcherQueue.TryEnqueue(RefreshAccountState);
    }

    private void RefreshAccountState()
    {
        _footerNickname = "";
        _footerProfileStateKey = CtripSession.IsSignedIn
            ? "Account.ProfileLoading"
            : "Account.NotSignedIn";
        _profileLoadStarted = false;
        FooterAvatar.DisplayName = "";
        FooterAvatar.ProfilePicture = null;
        CtripProfileService.Reset();


        ApplyLanguage();
        _ = LoadFooterProfileAsync();
    }

    private void CtripSession_SessionCleared(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(ResetAccountState);
    }

    private void ResetAccountState()
    {
        _footerNickname = "";
        _footerProfileStateKey = "Account.NotSignedIn";
        _profileLoadStarted = true;
        FooterAvatar.DisplayName = "";
        FooterAvatar.ProfilePicture = null;
        CtripProfileService.Reset();
        _accountManagementPage?.ResetAfterSignOut();

        ApplyLanguage();
    }

    public void ApplyTheme(ElementTheme theme)
    {
        RootGrid.RequestedTheme = theme;
        UpdateTitleBarButtonColors();
    }

    /// <summary>高对比度检测失败时按普通模式处理，避免影响启动。</summary>
    private static bool IsHighContrastEnabled()
    {
        try { return new AccessibilitySettings().HighContrast; }
        catch (Exception) { return false; }
    }

    /// <summary>扩展内容到标题栏后，系统描述文字按钮不会跟随应用主题，需要手动配色。</summary>
    private void UpdateTitleBarButtonColors()
    {
        try
        {
            UpdateTitleBarButtonColorsCore();
        }
        catch (Exception)
        {
            // 主题切换/窗口未就绪时配色失败不应影响应用运行。
        }
    }

    private void UpdateTitleBarButtonColorsCore()
    {
        AppWindow? appWindow = TryGetAppWindow();
        if (appWindow is null) return;

        AppWindowTitleBar titleBar = appWindow.TitleBar;

        // 高对比度下交给系统着色，避免覆盖无障碍配色。
        if (IsHighContrastEnabled())
        {
            titleBar.ButtonBackgroundColor = null;
            titleBar.ButtonInactiveBackgroundColor = null;
            titleBar.ButtonForegroundColor = null;
            titleBar.ButtonInactiveForegroundColor = null;
            titleBar.ButtonHoverBackgroundColor = null;
            titleBar.ButtonHoverForegroundColor = null;
            titleBar.ButtonPressedBackgroundColor = null;
            titleBar.ButtonPressedForegroundColor = null;
            return;
        }

        bool isLight = RootGrid.ActualTheme != ElementTheme.Dark;

        titleBar.ButtonBackgroundColor = Colors.Transparent;
        titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
        titleBar.ButtonForegroundColor = isLight ? Colors.Black : Colors.White;
        titleBar.ButtonInactiveForegroundColor = isLight
            ? Color.FromArgb(255, 128, 128, 128)
            : Color.FromArgb(255, 168, 168, 168);
        titleBar.ButtonHoverBackgroundColor = isLight
            ? Color.FromArgb(255, 232, 232, 232)
            : Color.FromArgb(255, 58, 58, 58);
        titleBar.ButtonHoverForegroundColor = isLight ? Colors.Black : Colors.White;
        titleBar.ButtonPressedBackgroundColor = isLight
            ? Color.FromArgb(255, 208, 208, 208)
            : Color.FromArgb(255, 92, 92, 92);
        titleBar.ButtonPressedForegroundColor = isLight ? Colors.Black : Colors.White;
    }


    public void ApplyLanguage()
    {
        Title = AppLanguage.Get("MainWindow.Title");
        AppTitleBar.Title = AppLanguage.Get("MainTitleBar.Title");
        AppTitleBar.Subtitle = DisplayVersion;
        if (_trayIcon is not null) _trayIcon.Tooltip = AppLanguage.Get("Tray.Tooltip");
        Menu1.Content = AppLanguage.Get("MonitorMenu.Content");
        Menu2.Content = AppLanguage.Get("AccountMenu.Content");
        Menu3.Content = AppLanguage.Get("PushMenu.Content");
        Menu4.Content = AppLanguage.Get("HistoryMenu.Content");

        if (NavView.SettingsItem is NavigationViewItem settingsItem)
            settingsItem.Content = AppLanguage.Get("SettingsItem.Content");

        // 已登录但没读到昵称时显示“未设置用户名”，而不是“未登录”或“未登录携程”。
        string footerFallbackKey = _footerProfileStateKey switch
        {
            "Account.ProfileUnavailable" => "Account.NameNotSet",
            _ => _footerProfileStateKey
        };

        FooterNicknameText.Text = _footerNickname.Length > 0
            ? _footerNickname
            : AppLanguage.Get(footerFallbackKey);
        FooterAvatar.DisplayName = _footerNickname;

        if (ProfileFooterItem.ContextFlyout is MenuFlyout profileMenu &&
            profileMenu.Items.Count > 0 && profileMenu.Items[0] is MenuFlyoutItem signOutMenuItem)
            signOutMenuItem.Text = AppLanguage.Get("Account.SignOut");

        if (NavFrame.Content is ILocalizedPage localizedPage)
            localizedPage.ApplyLanguage();
    }

    private async Task LoadFooterProfileAsync()
    {
        if (_profileLoadStarted) return;
        _profileLoadStarted = true;

        if (!CtripSession.IsSignedIn)
        {
            ApplyLanguage();
            return;
        }

        try
        {
            CtripUserProfile? profile = await CtripProfileService.GetProfileAsync();
            if (!CtripSession.IsSignedIn) return;

            if (profile is null)
            {
                _footerProfileStateKey = "Account.ProfileUnavailable";
                ApplyLanguage();
                return;
            }

            _footerNickname = profile.Nickname;
            FooterAvatar.DisplayName = _footerNickname;
            UiHelpers.SetProfilePicture(FooterAvatar, profile.AvatarUrl);
            _footerProfileStateKey = "Account.ProfileUnavailable";
            ApplyLanguage();
        }
        catch
        {
            if (!CtripSession.IsSignedIn) return;
            _footerProfileStateKey = "Account.ProfileUnavailable";
            ApplyLanguage();
        }
    }

    /// <summary>
    /// 窗口允许缩到的最小尺寸（物理像素），与保存/恢复窗口大小用的下限一致。
    /// 再窄就折叠导航栏，页面内容自己滚动。
    /// </summary>
    private const int MinimumWindowWidth = 800;
    private const int MinimumWindowHeight = 600;

    /// <summary>首次启动（尚未完成引导）时使用的默认窗口尺寸。</summary>
    private const int FirstRunWindowWidth = 1600;
    private const int FirstRunWindowHeight = 1060;

    /// <summary>
    /// 设置窗口最小尺寸。最小值不能超过当前显示器的工作区，否则窗口会永远比屏幕大：
    /// 例如 1440p 屏幕工作区约 1400px，而之前按设计稿写死的最小高度是 1408px，
    /// 结果窗口溢出屏幕底边，并且拖边框也无法再缩小。
    /// </summary>
    private void ApplyMinimumWindowSize()
    {
        AppWindow? appWindow = TryGetAppWindow();
        if (appWindow?.Presenter is not OverlappedPresenter presenter) return;

        RectInt32 workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        presenter.PreferredMinimumWidth = Math.Min(MinimumWindowWidth, workArea.Width);
        presenter.PreferredMinimumHeight = Math.Min(MinimumWindowHeight, workArea.Height);
    }

    /// <summary>按上次关闭时的大小恢复窗口，并夹到当前显示器工作区内，最后居中。</summary>
    private void RestoreWindowSize()
    {
        // 构造阶段 Window.AppWindow 可能尚未就绪，这里用窗口句柄取得 AppWindow。
        AppWindow? appWindow = TryGetAppWindow();
        if (appWindow is null) return;

        RectInt32 workArea = DisplayArea.GetFromWindowId(appWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        // AppSettings 里的尺寸已经夹在 [600, 10000]，这里再夹到工作区，
        // 避免工作区比最小尺寸还小时 Math.Clamp 的 min > max 异常。
        // 首次启动（未完成首启引导）使用固定的首次启动尺寸；完成引导后按上次关闭时大小恢复。
        bool firstRun = !OnboardingStore.IsCompleted;
        int desiredWidth = firstRun ? FirstRunWindowWidth : AppSettings.WindowWidth;
        int desiredHeight = firstRun ? FirstRunWindowHeight : AppSettings.WindowHeight;
        int width = Math.Min(workArea.Width, Math.Max(MinimumWindowWidth, desiredWidth));
        int height = Math.Min(workArea.Height, Math.Max(MinimumWindowHeight, desiredHeight));

        // 用 Win32 外框尺寸，保证“关多大、开多大”。
        SetWindowPos(
            WindowNative.GetWindowHandle(this),
            IntPtr.Zero,
            workArea.X + (workArea.Width - width) / 2,
            workArea.Y + (workArea.Height - height) / 2,
            width,
            height,
            SwpNoZOrder | SwpNoActivate);
    }

    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool GetWindowRect(IntPtr hWnd, out NativeRect rect);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    private AppWindow? TryGetAppWindow()
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            return hwnd == IntPtr.Zero
                ? null
                : AppWindow.GetFromWindowId(Microsoft.UI.Win32Interop.GetWindowIdFromWindow(hwnd));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 窗口关闭后的清理：WebView2 关闭和托盘释放都可能阻塞，放到关闭流程之后执行，
    /// 并加 3 秒兜底，避免个别情况下进程迟迟不退出。
    /// </summary>
    private async void OnAppWindowClosing(AppWindow sender, AppWindowClosingEventArgs args)
    {
        if (_forceClose) return;

        if (!AppSettings.CloseBehaviorChosen)
        {
            args.Cancel = true;
            if (_closeDialogOpen) return;

            _closeDialogOpen = true;
            (bool? minimize, bool remember) = await ShowCloseChoiceAsync();
            _closeDialogOpen = false;

            if (minimize is null) return;
            if (remember) AppSettings.SaveCloseBehavior(minimize.Value, remember: true);

            if (minimize.Value)
            {
                HideToTray();
            }
            else
            {
                _forceClose = true;
                Close();
            }
            return;
        }

        if (AppSettings.CloseToTray)
        {
            args.Cancel = true;
            HideToTray();
        }
    }

    private async Task<(bool? Minimize, bool Remember)> ShowCloseChoiceAsync()
    {
        try
        {
            var remember = new CheckBox
            {
                Content = AppLanguage.Get("CloseDialog.Remember"),
                IsChecked = false
            };
            var panel = new StackPanel { Spacing = 12, MaxWidth = 420 };
            panel.Children.Add(new TextBlock
            {
                Text = AppLanguage.Get("CloseDialog.Message"),
                TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(remember);

            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = AppLanguage.Get("CloseDialog.Title"),
                Content = panel,
                PrimaryButtonText = AppLanguage.Get("CloseDialog.Minimize"),
                SecondaryButtonText = AppLanguage.Get("CloseDialog.Exit"),
                CloseButtonText = AppLanguage.Get("Common.Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };

            ContentDialogResult result = await dialog.ShowAsync();
            return (result switch
            {
                ContentDialogResult.Primary => true,
                ContentDialogResult.Secondary => false,
                _ => (bool?)null
            }, remember.IsChecked == true);
        }
        catch (Exception)
        {
            return (null, false);
        }
    }

    private void HideToTray()
    {
        try
        {
            TryGetAppWindow()?.Hide();
        }
        catch (Exception)
        {
        }
    }

    private void ShutdownApplication()
    {
        Logger.Info("Application shutting down.");
        WidgetBridge.MarkAppExited();

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Environment.Exit(0);
        });

        try { _accountManagementPage?.CloseBrowser(); } catch (Exception) { }
        try { _trayIcon?.Dispose(); } catch (Exception) { }
        _trayIcon = null;

        try { Application.Current.Exit(); } catch (Exception) { }
    }

    /// <summary>
    /// 设置窗口/任务栏/Alt+Tab 使用的图标。
    /// csproj 的 ApplicationIcon 只决定 exe 文件图标，已经运行的窗口需要显式设置一次。
    /// </summary>
    private void ApplyWindowIcon()
    {
        try
        {
            string iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
            if (File.Exists(iconPath) && TryGetAppWindow() is AppWindow appWindow)
                appWindow.SetIcon(iconPath);
        }
        catch (Exception)
        {
            // 图标设置失败不应影响窗口显示。
        }
    }

    /// <summary>关闭时记住窗口大小（最大化时保留上一次的还原尺寸）。</summary>
    private void SaveWindowSize()
    {
        try
        {
            AppWindow? appWindow = TryGetAppWindow();
            if (appWindow is null) return;
            if (appWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Maximized }) return;

            if (!GetWindowRect(WindowNative.GetWindowHandle(this), out NativeRect rect)) return;
            AppSettings.SaveWindowSize(rect.Right - rect.Left, rect.Bottom - rect.Top);
        }
        catch (Exception)
        {
            // 关闭阶段保存失败不影响退出。
        }
    }
}
