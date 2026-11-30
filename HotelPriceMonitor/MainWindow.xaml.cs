using HotelPriceMonitor.Ctrip;
using HotelPriceMonitor.Core;
using HotelPriceMonitor.Pages;
using HotelPriceMonitor.Push;
using HotelPriceMonitor.Controls;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;
using Windows.UI;
using Windows.UI.ViewManagement;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Windows.Graphics;
using WinRT.Interop;
using System.IO;

namespace HotelPriceMonitor;

public sealed partial class MainWindow : Window
{
    private bool _isInitializing = true;
    private bool _profileLoadStarted;
    private int _footerProfileVersion;
    private string _footerNickname = "";
    private string _appliedFooterAvatar = "";
    private string _footerProfileStateKey = "Account.NotSignedIn";
    private AccountManagementPage? _accountManagementPage;
    private SystemTrayIcon? _trayIcon;
    private int _onboardingStep = -1;
    private bool _onboardingActive;
    private bool _onboardingBusy;
    private bool _forceClose;
    private bool _closeDialogOpen;
    private readonly SemaphoreSlim _noticeDialogGate = new(1, 1);
    private enum BackStepKind
    {
        FramePage,
        MonitorSubView
    }

    private readonly record struct BackStep(BackStepKind Kind, int PreviousMonitorViewIndex = 0);

    private readonly Stack<BackStep> _backSteps = new();
    private int _monitoringBadgeVersion;
    private TextBlock? _settingsItemText;
    private IntPtr _subclassHwnd;
    private GCHandle _subclassHandle;
    private bool _xButton1PressedInXaml;
    private long _lastXamlXButton1Tick;
    private bool _onboardingTipLoaded;
    private bool _windowUncloaked;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _uncloakFailsafeTimer;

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

        // GrowlHost 会在 Loaded 时自动注册；这里确保它被标记为默认宿主，
        // 页面里不带 hostKey 的 Growl.Show 调用才会落到本窗口。
        Growl.SetDefault(GrowlHost);
        CtripSession.SessionCleared += CtripSession_SessionCleared;
        CtripSession.SessionChanged += CtripSession_SessionChanged;
        CtripSession.AccountsChanged += CtripSession_AccountsChanged;
        Closed += (_, _) =>
        {
            RevealCloakedWindow();
            DetachMouseBackSubclass();
            SaveWindowSize();

            // 关闭动画结束后再做清理。WebView2 的 Close() 偶尔会等浏览器进程，
            // 放在关闭流程里就会表现为“点 X 后要转一会才关”。
            if (!DispatcherQueue.TryEnqueue(ShutdownApplication))
                ShutdownApplication();
        };

        SavedAccountInfo? initialActive = CtripSession.GetActiveAccount();
        if (CtripSession.IsSignedIn && initialActive is not null && initialActive.Nickname.Length > 0)
        {
            _footerNickname = initialActive.Nickname;
            _appliedFooterAvatar = initialActive.AvatarUrl;
            _footerProfileStateKey = "Account.RestoredCookies";
            if (initialActive.AvatarUrl.Length > 0)
                UiHelpers.SetProfilePicture(FooterAvatar, initialActive.AvatarUrl);
        }
        else
        {
            _footerProfileStateKey = CtripSession.IsSignedIn
                ? "Account.ProfileLoading"
                : "Account.NotSignedIn";
        }

        // 首帧 XAML 与 Mica 完成渲染前先通过 DWM Cloak 隐匿窗口，消除 WinUI 3 启动时的白/黑块闪烁。
        SetWindowCloaked(WindowNative.GetWindowHandle(this), true);
        StartUncloakFailsafeTimer();

        RestoreWindowSize();
        AttachMouseBackNavigation();
        TaskbarBadgeService.AttachWindow(this);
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
        _backSteps.Clear();
        AppTitleBar.IsBackButtonVisible = CanGoBack;
        _isInitializing = false;
        NavView.SelectedItem = NavView.MenuItems[0];
        if (NavFrame.Content is PriceMonitorPage initialMonitorPage)
            initialMonitorPage.PrepareInitialEntrance();
        UiHelpers.AttachNavIconAnimation(Menu1, Menu1Icon, UiHelpers.NavIconMotion.Monitor);
        UiHelpers.AttachNavIconAnimation(Menu2, Menu2Icon, UiHelpers.NavIconMotion.Account);
        UiHelpers.AttachNavIconAnimation(Menu3, Menu3Icon, UiHelpers.NavIconMotion.Push);
        UiHelpers.AttachNavIconAnimation(Menu4, Menu4Icon, UiHelpers.NavIconMotion.History);
        RootGrid.Loaded += async (_, _) =>
        {
            // 窗口加载完成后再创建托盘图标，避免构造阶段 AppWindow 尚未就绪导致创建失败。
            InitializeTrayIcon();
            TaskbarBadgeService.Refresh();

            // 首帧之后再注册通知（注册本身约 300ms）及上报进程存活状态。
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => _ = Task.Run(WidgetBridge.MarkAppRunning));
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => App.InitNotifications());
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                () => _ = LoadFooterProfileAsync(silent: _footerNickname.Length > 0));
            // 等待 NavigationView 与首页的 Normal 优先级模板/自适应布局全部完成后再安排揭幕，避免未画完就露黑底。
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                ScheduleUncloakAfterFirstFrame);

            // 首次启动先要求同意隐私政策；不同意则退出。
            if (!PrivacyConsentStore.IsAccepted && !await ShowPrivacyConsentAsync())
                return;

            // 启动加载本地会话时若发现登录票据已过期，主动弹窗+通知提醒重新登录。
            if (CtripSession.ExpiredOnLoad)
                PriceAlertService.NotifySessionExpired("cticket cookie expired on startup");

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
            result = await UiHelpers.ShowAnimatedDialogAsync(dialog);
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
    /// 监控开关状态：开启时在“价格监控”菜单项上缓入显示成功图标角标（SuccessIconInfoBadgeStyle）并同步任务栏角标，关闭时缓出移除。
    /// </summary>
    public void SetMonitoringBadge(bool enabled)
    {
        int version = ++_monitoringBadgeVersion;
        if (enabled)
        {
            bool isNew = Menu1.InfoBadge is not InfoBadge badge;
            badge = Menu1.InfoBadge ?? new InfoBadge
            {
                Style = (Style)Application.Current.Resources["SuccessIconInfoBadgeStyle"]
            };

            if (isNew)
            {
                Menu1.InfoBadge = badge;
                UiHelpers.PrepareFadeScaleIn(badge);
            }

            DispatcherQueue.TryEnqueue(() =>
            {
                if (version == _monitoringBadgeVersion)
                    UiHelpers.PlayFadeScale(badge, visible: true);
            });
        }
        else if (Menu1.InfoBadge is InfoBadge existing)
        {
            UiHelpers.PlayFadeScale(existing, visible: false, onHidden: () =>
            {
                if (version == _monitoringBadgeVersion)
                    Menu1.InfoBadge = null;
            });
        }

        TaskbarBadgeService.SetMonitoring(enabled);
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

    /// <summary>跳到账号管理页并直接进入“添加新账号”流程。</summary>
    public void NavigateToAddAccount()
    {
        NavigateToAccount();
        if (NavFrame.Content is AccountManagementPage accountPage)
            accountPage.BeginAddAccount();
        else
            _accountManagementPage?.BeginAddAccount();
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

    private TeachingTip EnsureOnboardingTip()
    {
        if (!_onboardingTipLoaded)
        {
            _ = RootGrid.FindName(nameof(OnboardingTip));
            _onboardingTipLoaded = true;
        }
        return OnboardingTip;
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
            if (_onboardingTipLoaded)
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

            TeachingTip tip = EnsureOnboardingTip();
            tip.Target = target;
            tip.Title = AppLanguage.Get(titleKey);
            tip.Subtitle = AppLanguage.Get(bodyKey);
            bool isLastStep = index >= 6;
            if (isLastStep)
            {
                // WinUI 3 TeachingTip 在非轻触关闭模式下，只要设置了 ActionButtonContent 就会强制同时显示底部 CloseButton；
                // 最后一步只保留 CloseButtonContent="完成" 并清空 ActionButtonContent，即可仅显示单个“完成”按钮。
                tip.ClearValue(TeachingTip.ActionButtonContentProperty);
                tip.CloseButtonContent = AppLanguage.Get("Onboarding.Finish");
            }
            else
            {
                tip.ActionButtonContent = AppLanguage.Get("Onboarding.Next");
                tip.CloseButtonContent = AppLanguage.Get("Onboarding.Skip");
            }
            tip.IsOpen = true;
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
        if (_onboardingTipLoaded)
            OnboardingTip.IsOpen = false;
        OnboardingStore.MarkCompleted();
    }

    // ---- 托盘图标 ----

    /// <summary>
    /// 显示右上角的轻量提示（Growl）。
    /// 外观交给 GrowlHost 的默认样式（Fluent 卡片 + 主题色），这里只控制内容与自动关闭。
    /// </summary>
    public void ShowGrowl(string title, string message, InfoBarSeverity severity)
    {
        Growl.Show(new GrowlOptions
        {
            Title = title,
            SubTitle = message,
            Severity = severity switch
            {
                InfoBarSeverity.Success => GrowlCardSeverity.Success,
                InfoBarSeverity.Warning => GrowlCardSeverity.Warning,
                InfoBarSeverity.Error => GrowlCardSeverity.Error,
                InfoBarSeverity.Informational => GrowlCardSeverity.Info,
                _ => GrowlCardSeverity.Attention
            },
            Key = GrowlToken,
            ShowCloseButton = true,
            AutoClose = GrowlCardAutoClose.All,
            AutoCloseDuration = TimeSpan.FromSeconds(4)
        }, GrowlToken);
    }

    private void InitializeTrayIcon()
    {
        try
        {
            string iconPath = GetTrayIconPath();
            if (iconPath.Length == 0) return;

            _trayIcon = new SystemTrayIcon(1, iconPath, AppLanguage.Get("Tray.Tooltip"))
            {
                RequestedTheme = RootGrid.RequestedTheme
            };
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
                .GetManifestResourceStream("HotelPriceMonitor.TrayIcon.ico");
            if (embedded is null) return "";

            string directory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "HotelPriceMonitor");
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
            Icon = new FontIcon { Glyph = "\uE768" },
            IsEnabled = CtripSession.IsSignedIn || monitoring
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

        if (ReferenceEquals(item, Menu1)) UiHelpers.PlayNavIconMotion(Menu1Icon, UiHelpers.NavIconMotion.Monitor);
        else if (ReferenceEquals(item, Menu2)) UiHelpers.PlayNavIconMotion(Menu2Icon, UiHelpers.NavIconMotion.Account);
        else if (ReferenceEquals(item, Menu3)) UiHelpers.PlayNavIconMotion(Menu3Icon, UiHelpers.NavIconMotion.Push);
        else if (ReferenceEquals(item, Menu4)) UiHelpers.PlayNavIconMotion(Menu4Icon, UiHelpers.NavIconMotion.History);

        Type? pageType = GetPageType(item);
        if (pageType is not null && NavFrame.CurrentSourcePageType != pageType)
            NavFrame.Navigate(pageType);
    }

    private void NavView_ItemInvoked(NavigationView sender, NavigationViewItemInvokedEventArgs args)
    {
        if (ReferenceEquals(args.InvokedItemContainer, ProfileFooterItem))
        {
            ProfileFooterFlyout.ShowAt(ProfileFooterItem);
            return;
        }

        if (!args.IsSettingsInvoked) return;

        if (NavFrame.CurrentSourcePageType != typeof(SettingsPage))
            NavFrame.Navigate(typeof(SettingsPage));
    }

    private bool CanGoBack => _backSteps.Count > 0 || NavFrame.CanGoBack;

    /// <summary>记录“查找房型 / 价格监控”子视图切换，使鼠标侧键与标题栏返回按钮按真实浏览顺序回退。</summary>
    public void RecordMonitorSubViewChange(int previousViewIndex)
    {
        _backSteps.Push(new BackStep(BackStepKind.MonitorSubView, previousViewIndex));
        AppTitleBar.IsBackButtonVisible = CanGoBack;
    }

    internal void NotifyXamlXButton1Pressed()
    {
        _xButton1PressedInXaml = true;
        _lastXamlXButton1Tick = Environment.TickCount64;
    }

    internal void NotifyXamlXButton1Released()
    {
        _xButton1PressedInXaml = false;
        _lastXamlXButton1Tick = Environment.TickCount64;
    }

    private void NavFrame_Navigated(object sender, NavigationEventArgs e)
    {
        if (!_isInitializing && e.NavigationMode == NavigationMode.New && NavFrame.CanGoBack)
            _backSteps.Push(new BackStep(BackStepKind.FramePage));

        // 返回按钮跟随统一导航栈显示；x:Bind 对 Frame.CanGoBack 这种普通属性不会自动通知，这里显式同步。
        AppTitleBar.IsBackButtonVisible = CanGoBack;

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

    private void TitleBar_BackRequested(TitleBar sender, object args) => TryGoBack(allowCloseDialog: false);

    /// <summary>
    /// 按统一历史栈执行返回：
    /// 1) 存在模态 ContentDialog 时，若允许侧键关闭（如管理代理节点）则直接关闭该弹窗，否则拦截不穿透；
    /// 2) 按顺序回退“查找房型 / 价格监控”子视图切换或 Frame 页面切换。
    /// </summary>
    private bool TryGoBack(bool allowCloseDialog = true)
    {
        if (GetOpenContentDialog() is ContentDialog openDialog)
        {
            if (allowCloseDialog && UiHelpers.IsCloseOnMouseBackEnabled(openDialog))
            {
                openDialog.Hide();
                return true;
            }

            return false;
        }

        while (_backSteps.Count > 0)
        {
            BackStep step = _backSteps.Pop();
            if (step.Kind == BackStepKind.MonitorSubView)
            {
                if (NavFrame.CurrentSourcePageType == typeof(PriceMonitorPage) &&
                    PriceMonitorPage.CurrentInstance is PriceMonitorPage monitorPage)
                {
                    monitorPage.SwitchViewWithoutHistory(step.PreviousMonitorViewIndex);
                    AppTitleBar.IsBackButtonVisible = CanGoBack;
                    return true;
                }

                continue;
            }

            if (NavFrame.CanGoBack)
            {
                NavFrame.GoBack();
                return true;
            }
        }

        if (NavFrame.CanGoBack)
        {
            NavFrame.GoBack();
            return true;
        }

        AppTitleBar.IsBackButtonVisible = CanGoBack;
        return false;
    }

    private ContentDialog? GetOpenContentDialog()
    {
        if (RootGrid.XamlRoot is null) return null;

        foreach (Popup popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(RootGrid.XamlRoot))
        {
            if (popup.Child is ContentDialog dialog)
                return dialog;
        }

        return null;
    }

    /// <summary>
    /// 绑定鼠标侧键（XButton1）返回：
    /// 1) XAML 内容区通过 RootGrid 的 PointerPressed/PointerReleased 即时响应，避免被子控件吞掉；
    /// 2) 标题栏、空白非客户区或子窗口冒泡的 WM_APPCOMMAND(APPCOMMAND_BROWSER_BACKWARD) 通过 Win32 子类化兜底，
    ///    并与 XAML 按下事件去重，防止一次侧键点击触发两次返回。
    /// </summary>
    private unsafe void AttachMouseBackNavigation()
    {
        RootGrid.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler(RootGrid_PointerPressed), handledEventsToo: true);
        RootGrid.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler(RootGrid_PointerReleased), handledEventsToo: true);
        RootGrid.PointerExited += (_, _) => _xButton1PressedInXaml = false;
        RootGrid.PointerCanceled += (_, _) => _xButton1PressedInXaml = false;

        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        if (hwnd == IntPtr.Zero) return;

        _subclassHandle = GCHandle.Alloc(this);
        if (SetWindowSubclass(hwnd, &MouseBackSubclassProc, MouseBackSubclassId, (nuint)(nint)GCHandle.ToIntPtr(_subclassHandle)))
        {
            _subclassHwnd = hwnd;
        }
        else
        {
            _subclassHandle.Free();
        }
    }

    private unsafe void DetachMouseBackSubclass()
    {
        if (_subclassHwnd != IntPtr.Zero)
        {
            RemoveWindowSubclass(_subclassHwnd, &MouseBackSubclassProc, MouseBackSubclassId);
            _subclassHwnd = IntPtr.Zero;
        }

        if (_subclassHandle.IsAllocated)
            _subclassHandle.Free();
    }

    private void RootGrid_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(RootGrid).Properties.PointerUpdateKind != PointerUpdateKind.XButton1Pressed)
            return;

        _xButton1PressedInXaml = true;
        _lastXamlXButton1Tick = Environment.TickCount64;
        if (TryGoBack())
            e.Handled = true;
    }

    private void RootGrid_PointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (e.GetCurrentPoint(RootGrid).Properties.PointerUpdateKind != PointerUpdateKind.XButton1Released)
            return;

        _xButton1PressedInXaml = false;
        _lastXamlXButton1Tick = Environment.TickCount64;
    }

    private bool HandleAppCommandBack()
    {
        // 若刚在 XAML PointerPressed 中已处理本次侧键按下，则吞掉随后由 WM_XBUTTONUP 生成的 WM_APPCOMMAND。
        bool wasPressedInXaml = _xButton1PressedInXaml;
        _xButton1PressedInXaml = false;
        if (wasPressedInXaml || Environment.TickCount64 - _lastXamlXButton1Tick < 250)
            return true;

        return TryGoBack();
    }

    private const uint WmAppCommand = 0x0319;
    private const uint WmNcDestroy = 0x0082;
    private const int AppCommandBrowserBackward = 1;
    private const nuint MouseBackSubclassId = 1;

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe nint MouseBackSubclassProc(
        IntPtr hWnd, uint uMsg, nuint wParam, nint lParam, nuint uIdSubclass, nuint dwRefData)
    {
        try
        {
            if (uMsg == WmNcDestroy)
            {
                RemoveWindowSubclass(hWnd, &MouseBackSubclassProc, uIdSubclass);
            }
            else if (uMsg == WmAppCommand)
            {
                int command = (int)(((ulong)lParam >> 16) & 0x0FFF);
                if (command == AppCommandBrowserBackward && dwRefData != 0 &&
                    GCHandle.FromIntPtr((IntPtr)dwRefData).Target is MainWindow window &&
                    window.HandleAppCommandBack())
                {
                    return 1;
                }
            }
        }
        catch (Exception)
        {
            // 禁止托管异常穿透原生窗口过程。
        }

        return DefSubclassProc(hWnd, uMsg, wParam, lParam);
    }

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern unsafe bool SetWindowSubclass(
        IntPtr hWnd,
        delegate* unmanaged[Stdcall]<IntPtr, uint, nuint, nint, nuint, nuint, nint> pfnSubclass,
        nuint uIdSubclass,
        nuint dwRefData);

    [DllImport("comctl32.dll", SetLastError = true)]
    private static extern unsafe bool RemoveWindowSubclass(
        IntPtr hWnd,
        delegate* unmanaged[Stdcall]<IntPtr, uint, nuint, nint, nuint, nuint, nint> pfnSubclass,
        nuint uIdSubclass);

    [DllImport("comctl32.dll")]
    private static extern nint DefSubclassProc(IntPtr hWnd, uint uMsg, nuint wParam, nint lParam);

    private void TitleBar_PaneToggleRequested(TitleBar sender, object args) =>
        NavView.IsPaneOpen = !NavView.IsPaneOpen;

    /// <summary>每次打开左下角账号菜单时按最新账号列表动态构建：支持一键切换、添加账号、管理账号与退出当前账号。</summary>
    private void ProfileFooterFlyout_Opening(object? sender, object e)
    {
        ProfileFooterFlyout.Items.Clear();
        IReadOnlyList<SavedAccountInfo> accounts = CtripSession.GetSavedAccounts();

        if (accounts.Count > 0)
        {
            foreach (SavedAccountInfo account in accounts)
            {
                string displayName = account.Nickname.Length > 0
                    ? account.Nickname
                    : AppLanguage.Get("Account.NameNotSet");
                string label = account.Level.Length > 0
                    ? $"{displayName} · {account.Level}"
                    : displayName;

                var accountItem = new MenuFlyoutItem
                {
                    Text = label,
                    Icon = new FontIcon { Glyph = account.IsActive ? "\uE73E" : "\uE77B" }
                };

                if (!account.IsActive)
                {
                    SavedAccountInfo target = account;
                    string targetName = displayName;
                    accountItem.Click += (_, _) =>
                    {
                        if (CtripSession.SwitchAccount(target.Id))
                        {
                            ShowGrowl(
                                AppLanguage.Get("Account.SwitchedTitle"),
                                AppLanguage.Format("Account.SwitchedMessage", targetName),
                                InfoBarSeverity.Success);
                        }
                    };
                }

                ProfileFooterFlyout.Items.Add(accountItem);
            }

            ProfileFooterFlyout.Items.Add(new MenuFlyoutSeparator());
        }

        var addItem = new MenuFlyoutItem
        {
            Text = AppLanguage.Get("Account.AddAccount"),
            Icon = new FontIcon { Glyph = "\uE710" }
        };
        addItem.Click += (_, _) => NavigateToAddAccount();
        ProfileFooterFlyout.Items.Add(addItem);

        var manageItem = new MenuFlyoutItem
        {
            Text = AppLanguage.Get("Account.ManageAccounts"),
            Icon = new FontIcon { Glyph = "\uE77B" }
        };
        manageItem.Click += (_, _) => NavigateToAccount();
        ProfileFooterFlyout.Items.Add(manageItem);

        if (CtripSession.IsSignedIn)
        {
            ProfileFooterFlyout.Items.Add(new MenuFlyoutSeparator());
            var signOutItem = new MenuFlyoutItem
            {
                Text = AppLanguage.Get("Account.SignOutCurrent"),
                Icon = new FontIcon { Glyph = "\uE7E8" }
            };
            signOutItem.Click += async (_, _) =>
            {
                if (await UiHelpers.ConfirmSignOutAsync(RootGrid.XamlRoot))
                    CtripSession.Clear();
            };
            ProfileFooterFlyout.Items.Add(signOutItem);
        }
    }

    private void CtripSession_AccountsChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(SyncFooterFromActiveAccountCache);
    }

    private void SyncFooterFromActiveAccountCache()
    {
        SavedAccountInfo? active = CtripSession.GetActiveAccount();
        if (active is null || !CtripSession.IsSignedIn) return;
        if (active.Nickname.Length == 0 && active.AvatarUrl.Length == 0) return;

        bool changed = false;
        if (active.Nickname.Length > 0 && !string.Equals(_footerNickname, active.Nickname, StringComparison.Ordinal))
        {
            _footerNickname = active.Nickname;
            _footerProfileStateKey = "Account.RestoredCookies";
            changed = true;
        }

        if (!string.Equals(_appliedFooterAvatar, active.AvatarUrl, StringComparison.Ordinal))
        {
            _appliedFooterAvatar = active.AvatarUrl;
            UiHelpers.SetProfilePicture(FooterAvatar, active.AvatarUrl);
            changed = true;
        }

        if (changed)
            ApplyLanguage();
    }

    /// <summary>账号页登录/切换账号后：刷新左下角登录状态与当前监控页的账号信息。</summary>
    private void CtripSession_SessionChanged(object? sender, EventArgs e)
    {
        PriceAlertService.ResetSessionExpiredNotice();
        // 事件可能在账号页按钮点击/WebView 导航过程中触发，延后一拍再更新界面，避免重入。
        DispatcherQueue.TryEnqueue(RefreshAccountState);
    }

    private void RefreshAccountState()
    {
        bool signedIn = CtripSession.IsSignedIn;
        SavedAccountInfo? active = CtripSession.GetActiveAccount();

        if (signedIn && active is not null && (active.Nickname.Length > 0 || active.AvatarUrl.Length > 0))
        {
            _footerNickname = active.Nickname;
            _footerProfileStateKey = "Account.RestoredCookies";
            FooterAvatar.DisplayName = _footerNickname;
            if (!string.Equals(_appliedFooterAvatar, active.AvatarUrl, StringComparison.Ordinal))
            {
                _appliedFooterAvatar = active.AvatarUrl;
                UiHelpers.SetProfilePicture(FooterAvatar, active.AvatarUrl);
            }
            ApplyLanguage();
            _ = LoadFooterProfileAsync(force: true, silent: true);
            return;
        }

        _footerNickname = "";
        _appliedFooterAvatar = "";
        _footerProfileStateKey = signedIn
            ? "Account.ProfileLoading"
            : "Account.NotSignedIn";
        FooterAvatar.DisplayName = "";
        UiHelpers.SetProfilePicture(FooterAvatar, "");
        ApplyLanguage();

        if (signedIn)
            _ = LoadFooterProfileAsync(force: true, silent: false);
    }

    private void CtripSession_SessionCleared(object? sender, EventArgs e)
    {
        PriceAlertService.ResetSessionExpiredNotice();
        DispatcherQueue.TryEnqueue(ResetAccountState);
    }

    /// <summary>弹出登录态过期提醒对话框，确认后直达账号管理页重新登录。</summary>
    public void ShowSessionExpiredDialog() => _ = ShowSessionExpiredDialogAsync();

    private async Task ShowSessionExpiredDialogAsync()
    {
        await _noticeDialogGate.WaitAsync();
        try
        {
            if (!await WaitForDialogSlotAsync()) return;
            // 等待期间如果用户已经在账号页完成了重新登录，不再打扰。
            if (NavFrame.CurrentSourcePageType == typeof(AccountManagementPage)) return;

            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = AppLanguage.Get("Push.SessionExpiredTitle"),
                Content = new TextBlock
                {
                    Text = AppLanguage.Get("Push.SessionExpiredMessage"),
                    TextWrapping = TextWrapping.Wrap,
                    MaxWidth = 420
                },
                PrimaryButtonText = AppLanguage.Get("Push.SessionExpiredAction"),
                CloseButtonText = AppLanguage.Get("Push.SessionExpiredLater"),
                DefaultButton = ContentDialogButton.Primary
            };

            if (await UiHelpers.ShowAnimatedDialogAsync(dialog, closeOnMouseBack: true) == ContentDialogResult.Primary)
                NavigateToAccount();
        }
        catch (Exception)
        {
            // 窗口关闭或已有模态框时忽略。
        }
        finally
        {
            _noticeDialogGate.Release();
        }
    }

    /// <summary>弹出已自动清理过期入住日期监控房型的汇总对话框。</summary>
    public void ShowExpiredRoomsCleanedDialog(IReadOnlyList<WatchedRoomRecord> expiredRooms)
    {
        if (expiredRooms.Count == 0) return;
        _ = ShowExpiredRoomsCleanedDialogAsync(expiredRooms);
    }

    private async Task ShowExpiredRoomsCleanedDialogAsync(IReadOnlyList<WatchedRoomRecord> expiredRooms)
    {
        await _noticeDialogGate.WaitAsync();
        try
        {
            if (!await WaitForDialogSlotAsync()) return;

            var panel = new StackPanel { Spacing = 10, MaxWidth = 440 };
            panel.Children.Add(new TextBlock
            {
                Text = AppLanguage.Format("Price.ExpiredRoomsCleanedMessage", expiredRooms.Count),
                TextWrapping = TextWrapping.Wrap
            });

            var listPanel = new StackPanel { Spacing = 4 };
            foreach (WatchedRoomRecord room in expiredRooms)
            {
                string hotel = room.HotelName.Length > 0
                    ? room.HotelName
                    : AppLanguage.Format("Push.AlertHotelFallback", room.HotelId);
                string stay = room.CheckOut.Length > 0 ? $"{room.CheckIn} ~ {room.CheckOut}" : room.CheckIn;
                listPanel.Children.Add(new TextBlock
                {
                    Text = $"• {hotel} · {room.Name}（{stay}）",
                    TextWrapping = TextWrapping.Wrap,
                    Opacity = 0.85
                });
            }

            panel.Children.Add(new ScrollViewer
            {
                MaxHeight = 200,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                Content = listPanel
            });

            var dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = AppLanguage.Get("Price.ExpiredRoomsCleanedTitle"),
                Content = panel,
                CloseButtonText = AppLanguage.Get("Common.GotIt"),
                DefaultButton = ContentDialogButton.Close
            };

            await UiHelpers.ShowAnimatedDialogAsync(dialog, closeOnMouseBack: true);
        }
        catch (Exception)
        {
            // 窗口关闭或已有模态框时忽略。
        }
        finally
        {
            _noticeDialogGate.Release();
        }
    }

    /// <summary>在全局弹窗队列中串行等待 XamlRoot 就绪后执行弹窗回调，避免与其他系统/页面弹窗冲突。</summary>
    public async Task RunSerializedDialogAsync(Func<XamlRoot, Task> showDialogAsync)
    {
        await _noticeDialogGate.WaitAsync();
        try
        {
            if (!await WaitForDialogSlotAsync() || RootGrid.XamlRoot is not { } root)
                return;

            await showDialogAsync(root);
        }
        catch (Exception)
        {
            // 窗口关闭或已有模态框时忽略。
        }
        finally
        {
            _noticeDialogGate.Release();
        }
    }

    /// <summary>等待 XamlRoot 就绪且当前无其他 ContentDialog 占用，避免触发 WinUI 单弹窗并发异常。</summary>
    private async Task<bool> WaitForDialogSlotAsync()
    {
        for (int i = 0; i < 60; i++)
        {
            if (RootGrid.XamlRoot is not null && GetOpenContentDialog() is null)
                return true;

            await Task.Delay(250);
        }

        return RootGrid.XamlRoot is not null && GetOpenContentDialog() is null;
    }

    private void ResetAccountState()
    {
        _footerProfileVersion++;
        _footerNickname = "";
        _appliedFooterAvatar = "";
        _footerProfileStateKey = "Account.NotSignedIn";
        _profileLoadStarted = true;
        FooterAvatar.DisplayName = "";
        UiHelpers.SetProfilePicture(FooterAvatar, "");
        CtripProfileService.Reset();
        _accountManagementPage?.ResetAfterSignOut();

        ApplyLanguage();
    }

    public void ApplyTheme(ElementTheme theme)
    {
        RootGrid.RequestedTheme = theme;
        if (_trayIcon is not null)
            _trayIcon.RequestedTheme = theme;
        if (GetOpenContentDialog() is ContentDialog openDialog)
            openDialog.RequestedTheme = theme;
        UpdateDwmDarkModeAttribute(theme);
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
        SetNavItemLabel(Menu1, Menu1Text, AppLanguage.Get("MonitorMenu.Content"));
        SetNavItemLabel(Menu2, Menu2Text, AppLanguage.Get("AccountMenu.Content"));
        SetNavItemLabel(Menu3, Menu3Text, AppLanguage.Get("PushMenu.Content"));
        SetNavItemLabel(Menu4, Menu4Text, AppLanguage.Get("HistoryMenu.Content"));

        if (NavView.SettingsItem is NavigationViewItem settingsItem)
        {
            _settingsItemText ??= new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                TextLineBounds = TextLineBounds.Tight
            };
            SetNavItemLabel(settingsItem, _settingsItemText, AppLanguage.Get("SettingsItem.Content"));
        }

        // 已登录但没读到昵称时显示“未设置用户名”，而不是“未登录”或“未登录携程”。
        string footerFallbackKey = _footerProfileStateKey switch
        {
            "Account.ProfileUnavailable" or "Account.RestoredCookies" => "Account.NameNotSet",
            _ => _footerProfileStateKey
        };

        FooterNicknameText.Text = _footerNickname.Length > 0
            ? _footerNickname
            : AppLanguage.Get(footerFallbackKey);
        FooterAvatar.DisplayName = _footerNickname;
        AutomationProperties.SetName(ProfileFooterItem, FooterNicknameText.Text);

        if (NavFrame.Content is ILocalizedPage localizedPage)
            localizedPage.ApplyLanguage();
    }

    /// <summary>更新左侧导航项文本，并同步无障碍名称以便 UI 自动化与读屏器识别。</summary>
    private static void SetNavItemLabel(NavigationViewItem item, TextBlock label, string text)
    {
        label.Text = text;
        if (!ReferenceEquals(item.Content, label))
            item.Content = label;
        AutomationProperties.SetName(item, text);
    }

    private async Task LoadFooterProfileAsync(bool force = false, bool silent = false)
    {
        if (!force && _profileLoadStarted) return;
        _profileLoadStarted = true;
        int version = ++_footerProfileVersion;

        if (!CtripSession.IsSignedIn)
        {
            ApplyLanguage();
            return;
        }

        try
        {
            CtripUserProfile? profile = await CtripProfileService.GetProfileAsync();
            if (version != _footerProfileVersion || !CtripSession.IsSignedIn) return;

            if (profile is null)
            {
                if (!silent)
                {
                    _footerProfileStateKey = "Account.ProfileUnavailable";
                    ApplyLanguage();
                }
                PriceAlertService.NotifySessionExpired("profile API returned empty while signed in");
                return;
            }

            _footerNickname = profile.Nickname;
            FooterAvatar.DisplayName = _footerNickname;
            if (profile.AvatarUrl != _appliedFooterAvatar)
            {
                _appliedFooterAvatar = profile.AvatarUrl;
                UiHelpers.SetProfilePicture(FooterAvatar, profile.AvatarUrl);
            }
            _footerProfileStateKey = "Account.RestoredCookies";
            ApplyLanguage();
        }
        catch (Exception ex)
        {
            if (version != _footerProfileVersion || !CtripSession.IsSignedIn) return;
            if (PriceAlertService.IsSessionExpiredException(ex))
                PriceAlertService.NotifySessionExpired(ex.Message);
            if (silent) return;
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

    /// <summary>首次启动（或未保存过窗口尺寸）时使用的默认窗口逻辑尺寸（DIP，按当前屏幕 DPI 缩放）。</summary>
    private const int FirstRunWindowWidthDip = 1044;
    private const int FirstRunWindowHeightDip = 764;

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
        // 首次启动（未完成首启引导或尚未保存过尺寸）按逻辑像素 DIP × 当前显示器 DPI 换算，
        // 保证 100%/150%/200% 缩放下都呈现一致的默认布局；完成引导后按上次关闭时大小恢复。
        IntPtr hwnd = WindowNative.GetWindowHandle(this);
        double scale = GetWindowScaleFactor(hwnd);
        bool useFirstRunSize = !OnboardingStore.IsCompleted || !AppSettings.HasSavedWindowSize;
        int desiredWidth = useFirstRunSize
            ? (int)Math.Round(FirstRunWindowWidthDip * scale)
            : AppSettings.WindowWidth;
        int desiredHeight = useFirstRunSize
            ? (int)Math.Round(FirstRunWindowHeightDip * scale)
            : AppSettings.WindowHeight;
        int width = Math.Min(workArea.Width, Math.Max(MinimumWindowWidth, desiredWidth));
        int height = Math.Min(workArea.Height, Math.Max(MinimumWindowHeight, desiredHeight));

        // 用 Win32 外框尺寸，保证“关多大、开多大”。
        SetWindowPos(
            hwnd,
            IntPtr.Zero,
            workArea.X + (workArea.Width - width) / 2,
            workArea.Y + (workArea.Height - height) / 2,
            width,
            height,
            SwpNoZOrder | SwpNoActivate);
    }

    private static double GetWindowScaleFactor(IntPtr hwnd)
    {
        try
        {
            uint dpi = hwnd != IntPtr.Zero ? GetDpiForWindow(hwnd) : 96u;
            return dpi > 0 ? dpi / 96.0 : 1.0;
        }
        catch (Exception)
        {
            return 1.0;
        }
    }

    private void StartUncloakFailsafeTimer()
    {
        if (_windowUncloaked) return;
        _uncloakFailsafeTimer = DispatcherQueue.CreateTimer();
        _uncloakFailsafeTimer.Interval = TimeSpan.FromMilliseconds(1500);
        _uncloakFailsafeTimer.IsRepeating = false;
        _uncloakFailsafeTimer.Tick += (_, _) =>
        {
            Logger.Info("Uncloak failsafe timer triggered.");
            RevealCloakedWindow();
        };
        _uncloakFailsafeTimer.Start();
    }

    private void ScheduleUncloakAfterFirstFrame()
    {
        if (_windowUncloaked) return;

        // DWM Cloak 期间 CompositionTarget.Rendering 会被节流；
        // 在首轮 Low 优先级队列（NavView 与首页布局已全部完成）后再让出一个 Low 帧提交 DComp 表面即可立即揭幕。
        if (!DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, RevealCloakedWindow))
            RevealCloakedWindow();
    }

    private void RevealCloakedWindow()
    {
        if (_windowUncloaked) return;
        _windowUncloaked = true;
        _uncloakFailsafeTimer?.Stop();
        _uncloakFailsafeTimer = null;
        SetWindowCloaked(WindowNative.GetWindowHandle(this), false);

        if (NavFrame.Content is PriceMonitorPage initialMonitorPage)
            initialMonitorPage.PlayInitialEntrance();
    }

    private void UpdateDwmDarkModeAttribute(ElementTheme theme)
    {
        try
        {
            IntPtr hwnd = WindowNative.GetWindowHandle(this);
            if (hwnd == IntPtr.Zero) return;

            bool isDark = theme switch
            {
                ElementTheme.Dark => true,
                ElementTheme.Light => false,
                _ => Application.Current.RequestedTheme == ApplicationTheme.Dark
            };
            int value = isDark ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref value, sizeof(int));
        }
        catch (Exception)
        {
        }
    }

    private static void SetWindowCloaked(IntPtr hwnd, bool cloaked)
    {
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int value = cloaked ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmwaCloak, ref value, sizeof(int));
        }
        catch (Exception)
        {
        }
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int dwAttribute, ref int pvAttribute, int cbAttribute);

    private const int DwmwaCloak = 13;
    private const int DwmwaUseImmersiveDarkMode = 20;

    [DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(IntPtr hwnd);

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

            ContentDialogResult result = await UiHelpers.ShowAnimatedDialogAsync(dialog);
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
            TaskbarBadgeService.OnWindowHiddenToTray();
            TryGetAppWindow()?.Hide();
        }
        catch (Exception)
        {
        }
    }

    private void ShutdownApplication()
    {
        Logger.Info("Application shutting down.");
        PriceMonitorPage.CurrentInstance?.CancelPendingRefresh(disposeWatcher: true);
        WidgetBridge.MarkAppExited();

        _ = Task.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromSeconds(3)).ConfigureAwait(false);
            Environment.Exit(0);
        });

        try { _accountManagementPage?.CloseBrowser(); } catch (Exception) { }
        try { PriceAlertService.DisposeSoundPlayer(); } catch (Exception) { }
        try { TaskbarBadgeService.ClearAndDispose(); } catch (Exception) { }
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
