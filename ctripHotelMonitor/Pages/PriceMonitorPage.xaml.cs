using ctripHotelMonitor.Ctrip;
using ctripHotelMonitor.Core;
using ctripHotelMonitor.Push;
using DevWinUI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Pages;

public sealed partial class PriceMonitorPage : Page, ILocalizedPage
{
    private CancellationTokenSource? _queryCancellation;
    private int _queryVersion;
    private List<HotelRoom> _rooms = new();
    private List<RoomGroupItem> _groupItems = new();
    private readonly HashSet<string> _watchedRoomKeys = new(StringComparer.Ordinal);
    private string _statusKey = "Price.EmptyState";
    private int? _statusCount;
    private string? _statusDetail;
    private bool _profileInitialized;
    private bool _twoColumns;
    private bool _narrowScrollMode;
    private bool _insetUpdateQueued;
    private Brush? _narrowAcrylicBrush;
    private readonly ThemeShadow _queryCardShadow = new();
    private UIElement? _displayedPanel;
    private string _displayedName = "";
    private string _displayedAvatar = "";
    private string _displayedLevel = "";
    private string _profileStateKey = "Account.NotSignedIn";
    private int _searchVersion;
    private CancellationTokenSource? _hotelSearchCts;
    private bool _isComposingSearch;
    private Microsoft.UI.Xaml.Controls.TextBox? _hotelSearchTextBox;
    private readonly Dictionary<string, HotelSuggestion> _hotelSuggestions = new();
    private string _selectedHotelId = "";
    private string _selectedHotelName = "";

    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, TextBlock> _priceBlocks = new(StringComparer.Ordinal);
    private DateTimeOffset _nextRefreshAt;
    private bool _monitoring;
    private bool _refreshing;
    private bool _fetchingRooms;
    private bool _settingsLoaded;
    private bool _watchedRoomsRestored;
    private DateTime _lastWidgetStateStamp;
    private readonly DispatcherTimer _widgetSyncTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private bool _updatingExpectedPrice;
    private int _expectedPriceAlertVersion;

    /// <summary>当前实例（导航缓存复用），供托盘菜单读取监控状态、切换开关。</summary>
    public static PriceMonitorPage? CurrentInstance { get; private set; }

    public PriceMonitorPage()
    {
        InitializeComponent();
        CurrentInstance = this;

        // 切到其它页面再回来时复用同一个实例，已加载的数据不会重新请求。
        NavigationCacheMode = NavigationCacheMode.Required;

        PanelTemplates.Children.Remove(FindRoomsPanel);
        PanelTemplates.Children.Remove(MonitoringPanel);
        _displayedPanel = FindRoomsPanel;
        ViewContent.Content = FindRoomsPanel;
        ViewSelector.SelectionChanged += ViewSelector_SelectionChanged;

        DateTime today = DateTime.Today;
        _profileStateKey = CtripSession.IsSignedIn ? "Account.ProfileLoading" : "Account.NotSignedIn";
        CheckInPicker.MinDate = new DateTimeOffset(today);
        CheckOutPicker.MinDate = new DateTimeOffset(today.AddDays(1));

        // 登录 / 退出登录后自动刷新本页账号信息（本页可能处于缓存中、不在当前导航页）。
        CtripSession.SessionChanged += (_, _) => DispatcherQueue.TryEnqueue(RefreshAccountProfile);
        CtripSession.SessionCleared += (_, _) => DispatcherQueue.TryEnqueue(ResetAccountProfile);

        QueryCard.Shadow = _queryCardShadow;
        QueryCard.Translation = new Vector3(0, 0, 20);

        Loaded += PriceMonitorPage_Loaded;
        PageRoot.SizeChanged += (_, _) => { ApplyResponsiveLayout(); QueueOverlayLayout(); };
        RoomScrollViewer.ViewChanged += (_, _) => UpdateRoomScrollVisuals();
        RoomScrollViewer.SizeChanged += (_, _) => UpdateRoomScrollClip();
        RoomScrollHost.SizeChanged += (_, _) => QueueOverlayLayout();
        RoomEmptyState.SizeChanged += (_, _) => QueueOverlayLayout();
        RoomLoadingState.SizeChanged += (_, _) => QueueOverlayLayout();
        QueryCard.SizeChanged += (_, _) => { UpdateNarrowScrollInset(); UpdateRoomScrollClip(); QueueOverlayLayout(); };
        StatusText.SizeChanged += (_, _) => { UpdateNarrowScrollInset(); UpdateRoomScrollClip(); };
        ApplyResponsiveLayout();
        ApplyLanguage();

        IntervalBox.Text = FormatInterval(AppSettings.IntervalMinutes);
        JitterToggle.IsOn = AppSettings.RandomJitter;
        _settingsLoaded = true;

        _refreshTimer.Tick += RefreshTimer_Tick;
        _widgetSyncTimer.Tick += (_, _) => SyncMonitoringFromWidget();
        _widgetSyncTimer.Start();

        UpdateFetchButtonState();
        UpdateMonitorToggleState();
        UpdateRoomAreaState();
    }

    /// <summary>启动时从本地文件恢复已添加的房型。</summary>
    private void RestoreWatchedRooms()
    {
        foreach (WatchedRoomRecord record in WatchedRoomStore.Rooms)
        {
            _watchedRoomKeys.Add(record.Key);
            WatchedRoomsList.Items.Add(CreateWatchedRoomItem(record));
        }

        WatchListEmptyText.Visibility = WatchedRoomsList.Items.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        if (WatchedRoomsList.Items.Count > 0)
            WatchedRoomsList.SelectedIndex = 0;
    }

    /// <summary>
    /// 按页面实际宽度切换排布：窄窗时查询表单纵向堆叠、监控面板上下排列，宽窗时还原为一行/左右并排。
    /// 判据用实际宽度而不是 AdaptiveTrigger，避免高 DPI 下按物理像素误判。
    /// </summary>
    private void ApplyResponsiveLayout()
    {
        bool narrow = PageRoot.ActualWidth < 1000;
        PageRoot.Padding = new Thickness(36);

        // 列间距统一用 8px（与“搜索框 ↔ ID”一致），需要更大分隔的地方用 Margin 补出来，
        // 这样宽窄两种布局下两个日期之间的间距都保持一致。
        FormGrid.ColumnSpacing = 8;

        // 宽窗：搜索 + 酒店 ID 适当缩窄，给右侧“获取数据 / 开启监控”腾出空间。
        HotelGridColumn.Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(1.8, GridUnitType.Star);
        HotelExtraColumn.Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(1, GridUnitType.Star);
        CheckInColumn.Width = narrow ? new GridLength(1, GridUnitType.Star) : new GridLength(1.1, GridUnitType.Star);
        CheckOutColumn.Width = narrow ? GridLength.Auto : new GridLength(1.1, GridUnitType.Star);
        // 按钮组放在最后一列，右边缘才能和上方输入框/卡片内边距对齐（列间距只在列与列之间产生）。
        FetchColumn.Width = new GridLength(0);
        MonitorColumn.Width = GridLength.Auto;

        SetPosition(HotelIdPanel, column: 0, columnSpan: narrow ? 6 : 2, row: 0);
        SetPosition(CheckInPanel, column: narrow ? 0 : 2, columnSpan: 1, row: narrow ? 1 : 0);
        SetPosition(CheckOutPanel, column: narrow ? 1 : 3, columnSpan: 1, row: narrow ? 1 : 0);
        SetPosition(ActionGroup, column: 5, columnSpan: 1, row: narrow ? 1 : 0);

        // 窄窗：日期与按钮之间是行间距；宽窗：离店 ↔ 按钮保留 24px 分隔（8px 列间距 ×2 + 8px 外边距）。
        CheckInPanel.Margin = narrow ? new Thickness(0, 16, 0, 0) : new Thickness(16, 0, 0, 0);
        CheckOutPanel.Margin = narrow ? new Thickness(0, 16, 0, 0) : new Thickness(0);
        ActionGroup.HorizontalAlignment = narrow ? HorizontalAlignment.Right : HorizontalAlignment.Stretch;
        ActionGroup.Margin = narrow ? new Thickness(0, 16, 0, 0) : new Thickness(8, 0, 0, 0);

        // 左列：房型列表 + 图表；右列：监控设置卡片。
        MonitorSettingsColumn.Width = new GridLength(narrow ? 280 : 320);
        SetPosition(WatchListCard, column: 0, columnSpan: 1, row: 0);
        SetPosition(MonitorPreview, column: 0, columnSpan: 1, row: 1);
        SetPosition(MonitorSettingsPanel, column: 1, columnSpan: 1, row: 0);
        Grid.SetRowSpan(MonitorSettingsPanel, 2);
        // 卡片列数与“表单是否堆叠”分开判断：窗口不够宽但卡片区够宽时仍然显示两列。
        // 每列至少约 375 DIP 才排两列，否则一列。
        double available = Math.Max(0, PageRoot.ActualWidth - 72);
        bool twoColumns = available >= 760;
        CardsRightColumn.Width = twoColumns ? new GridLength(1, GridUnitType.Star) : new GridLength(0);

        // 单列时右列宽度为 0，但 Grid 的列间距仍会占 16px，导致卡片右边缘比上方搜索框短一截。
        RoomCardsHost.ColumnSpacing = twoColumns ? 16 : 0;
        RoomCardsRight.Visibility = twoColumns ? Visibility.Visible : Visibility.Collapsed;

        ApplyNarrowScrollMode(narrow);

        if (twoColumns == _twoColumns) return;

        _twoColumns = twoColumns;
        DistributeCards();
    }

    private void ApplyNarrowScrollMode(bool narrow)
    {
        _narrowScrollMode = narrow;
        RoomScrollViewer.VerticalScrollBarVisibility = narrow ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Auto;

        if (narrow)
        {
            // 窄窗：房型列表铺满整个面板，滚动时从查询卡片下方穿过。
            Grid.SetRow(RoomScrollHost, 0);
            Grid.SetRowSpan(RoomScrollHost, 3);
            _narrowAcrylicBrush ??= CreateNarrowAcrylicBrush();
            QueryCard.Background = _narrowAcrylicBrush ?? QueryCard.Background;
            UpdateNarrowScrollInset();
            UpdateRoomScrollClip();
        }
        else
        {
            Grid.SetRow(RoomScrollHost, 2);
            Grid.SetRowSpan(RoomScrollHost, 1);
            QueryCard.Background = GetThemeBrush("CardBackgroundFillColorDefaultBrush") ?? QueryCard.Background;
            RoomScrollViewer.Clip = null;
            RoomScrollHost.Clip = null;
            RoomScrollHost.Margin = new Thickness(0);
            RoomCardsHost.Margin = new Thickness(0);
            StatusText.Margin = new Thickness(0);
            StatusText.Opacity = 1;
        }
    }

    private void QueueOverlayLayout()
    {
        DispatcherQueue.TryEnqueue(UpdateOverlayLayout);
    }

    /// <summary>
    /// 空状态/加载状态固定在查询卡片底边与窗口底部之间；空间不足时先上移贴住卡片，再渐隐。
    /// </summary>
    private void UpdateOverlayLayout()
    {
        double cardBottom = 0;
        try
        {
            cardBottom = QueryCard.TransformToVisual(RoomScrollHost)
                .TransformPoint(new Windows.Foundation.Point(0, QueryCard.ActualHeight)).Y;
        }
        catch (Exception)
        {
            cardBottom = 0;
        }

        cardBottom = Math.Max(0, cardBottom);
        double available = Math.Max(0, RoomScrollHost.ActualHeight - cardBottom);
        PositionOverlay(RoomEmptyState, cardBottom, available);
        PositionOverlay(RoomLoadingState, cardBottom, available);
    }

    private static void PositionOverlay(FrameworkElement element, double top, double available)
    {
        if (element.Visibility == Visibility.Collapsed) return;
        double height = element.ActualHeight;
        if (height <= 0) return;

        double slack = available - height;
        element.Margin = new Thickness(0, top + Math.Max(0, slack / 2), 0, 0);
        element.Opacity = Math.Clamp(slack / 80.0, 0, 1);
    }

    private void UpdateNarrowScrollInset()
    {
        if (!_narrowScrollMode)
        {
            RoomCardsHost.Margin = new Thickness(0);
            return;
        }

        double inset = QueryCard.ActualHeight + StatusText.ActualHeight + 14;
        if (inset <= 0)
        {
            if (_insetUpdateQueued) return;
            _insetUpdateQueued = true;
            DispatcherQueue.TryEnqueue(() =>
            {
                _insetUpdateQueued = false;
                UpdateNarrowScrollInset();
            });
            return;
        }

        // 让滚动区域的顶边和查询卡片顶边对齐，避免卡片内容从卡片上方露出。
        try
        {
            double currentShift = RoomScrollHost.Margin.Top;
            double hostTop = RoomScrollHost.TransformToVisual(FindRoomsPanel)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            double cardTop = QueryCard.TransformToVisual(FindRoomsPanel)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            double desiredShift = Math.Max(0, cardTop - (hostTop - currentShift)) + 14;
            if (Math.Abs(currentShift - desiredShift) > 0.5)
                RoomScrollHost.Margin = new Thickness(0, desiredShift, 0, 0);
        }
        catch (Exception)
        {
        }

        RoomCardsHost.Margin = new Thickness(0, inset, 0, 0);

        try
        {
            double cardLeft = RoomCardsHost.TransformToVisual(FindRoomsPanel)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            double textLeft = StatusText.TransformToVisual(FindRoomsPanel)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).X;
            double offset = cardLeft - textLeft;
            if (Math.Abs(StatusText.Margin.Left - offset) > 0.5 ||
                Math.Abs(StatusText.Margin.Top + 4) > 0.5)
                StatusText.Margin = new Thickness(offset, -4, 0, 0);
        }
        catch (Exception)
        {
        }

        UpdateRoomScrollClip();
        UpdateRoomScrollVisuals();
    }

    private void UpdateRoomScrollVisuals()
    {
        if (!_narrowScrollMode)
        {
            StatusText.Opacity = 1;
            return;
        }

        UpdateRoomScrollClip();

        double offset = RoomScrollViewer.VerticalOffset;

        bool touching = false;
        try
        {
            double cardTop = RoomCardsHost.TransformToVisual(FindRoomsPanel)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
            double queryBottom = QueryCard.TransformToVisual(FindRoomsPanel)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).Y + QueryCard.ActualHeight;
            touching = cardTop <= queryBottom + 0.5;
        }
        catch (Exception)
        {
        }

        QueryCard.Background = touching
            ? _narrowAcrylicBrush ?? QueryCard.Background
            : GetThemeBrush("CardBackgroundFillColorDefaultBrush") ?? QueryCard.Background;

        StatusText.Opacity = Math.Clamp(1 - offset / 20.0, 0, 1);
    }

    private void UpdateRoomScrollClip()
    {
        if (!_narrowScrollMode)
        {
            RoomScrollViewer.Clip = null;
            RoomScrollHost.Clip = null;
            return;
        }

        double width = RoomScrollViewer.ActualWidth;
        double height = RoomScrollViewer.ActualHeight;
        if (width <= 0 || height <= 0) return;

        if (RoomScrollHost.ActualWidth > 0 && RoomScrollHost.ActualHeight > 0)
        {
            RoomScrollHost.Clip = new RectangleGeometry
            {
                Rect = new Windows.Foundation.Rect(0, 0, RoomScrollHost.ActualWidth, RoomScrollHost.ActualHeight)
            };
        }

        double top = 0;
        try
        {
            top = QueryCard.TransformToVisual(RoomScrollViewer)
                .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
        }
        catch (Exception)
        {
        }

        top = Math.Clamp(top, 0, height);
        RoomScrollViewer.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(0, top, width, Math.Max(0, height - top))
        };
    }

    private static Brush? CreateNarrowAcrylicBrush()
    {
        if (GetThemeBrush("AcrylicInAppFillColorDefaultBrush") is not AcrylicBrush source)
            return null;

        return new AcrylicBrush
        {
            TintColor = source.TintColor,
            TintOpacity = 0.45,
            TintLuminosityOpacity = 0.65,
            FallbackColor = source.FallbackColor
        };
    }

    private static Brush? GetThemeBrush(string key)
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

    /// <summary>把房型卡片按当前列数分配到左右两栏。</summary>
    private void DistributeCards()
    {
        var left = new List<RoomGroupItem>();
        var right = new List<RoomGroupItem>();

        for (int index = 0; index < _groupItems.Count; index++)
        {
            bool toRight = _twoColumns && index % 2 == 1;
            (toRight ? right : left).Add(_groupItems[index]);
        }

        RoomCardsLeft.ItemsSource = left;
        RoomCardsRight.ItemsSource = right;
    }

    private static void SetPosition(FrameworkElement element, int column, int columnSpan, int row)
    {
        Grid.SetColumn(element, column);
        Grid.SetColumnSpan(element, columnSpan);
        Grid.SetRow(element, row);
    }

    private void SetProfileHint(string text) => ToolTipService.SetToolTip(ProfileSummary, text);

    public void ApplyLanguage()
    {
        PageTitle.Text = AppLanguage.Get("PriceMonitorTitle.Text");
        LoginButton.Content = AppLanguage.Get("Account.GoToLogin");
        UpdateLoginButtonState();
        HotelIdLabel.Text = AppLanguage.Get("Price.HotelId");
        HotelIdBox.PlaceholderText = AppLanguage.Get("Price.HotelIdPlaceholder");
        HotelSearchBox.PlaceholderText = AppLanguage.Get("Price.HotelSearchPlaceholder");
        CheckInLabel.Text = AppLanguage.Get("Price.CheckIn");
        CheckOutLabel.Text = AppLanguage.Get("Price.CheckOut");
        FetchButton.Content = AppLanguage.Get("Price.Fetch");
        MonitorToggle.Content = AppLanguage.Get(MonitorToggle.IsChecked == true ? "Price.MonitorOff" : "Price.MonitorOn");
        ((SelectorBarItem)ViewSelector.Items[0]).Text = AppLanguage.Get("Price.FindRooms");
        ((SelectorBarItem)ViewSelector.Items[1]).Text = AppLanguage.Get("Price.Monitoring");
        WatchListCard.Title = AppLanguage.Get("Price.WatchedRooms");
        RemoveWatchedRoomButton.Content = AppLanguage.Get("Price.RemoveWatchedRoom");
        ClearWatchedRoomDataButton.Content = AppLanguage.Get("Price.ClearWatchedRoomData");
        ExpectedPriceCard.Header = AppLanguage.Get("Price.ExpectedPriceHeader");
        ExpectedPriceCard.Description = AppLanguage.Get("Price.ExpectedPriceDescription");
        IntervalCard.Header = AppLanguage.Get("IntervalCard.Header");
        IntervalCard.Description = AppLanguage.Get("IntervalCard.Description");
        IntervalUnitText.Text = AppLanguage.Get("IntervalCard.Unit");
        IntervalRiskTip.Title = AppLanguage.Get("IntervalRiskTip.Title");
        IntervalRiskTip.Subtitle = AppLanguage.Get("IntervalRiskTip.Subtitle");
        IntervalRiskTip.CloseButtonContent = AppLanguage.Get("IntervalRiskTip.Close");
        LoginPromptTip.Title = AppLanguage.Get("LoginPromptTip.Title");
        LoginPromptTip.Subtitle = AppLanguage.Get("LoginPromptTip.Subtitle");
        LoginPromptTip.ActionButtonContent = AppLanguage.Get("LoginPromptTip.Action");
        LoginPromptTip.CloseButtonContent = AppLanguage.Get("LoginPromptTip.Close");
        JitterCard.Header = AppLanguage.Get("JitterCard.Header");
        JitterCard.Description = AppLanguage.Get("JitterCard.Description");
        MonitorSwitchCard.Header = AppLanguage.Get("Price.MonitorSwitchHeader");
        MonitorSwitchCard.Description = AppLanguage.Get("Price.MonitorSwitchDescription");
        PushSettingsCard.Header = AppLanguage.Get("Price.PushSettingsHeader");
        PushSettingsCard.Description = AppLanguage.Get("Price.PushSettingsDescription");
        MonitorCardToggle.Content = AppLanguage.Get(MonitorCardToggle.IsChecked == true ? "Price.MonitorOff" : "Price.MonitorOn");
        ToolTipService.SetToolTip(ClearWatchedRoomDataButton, AppLanguage.Get("Price.ClearWatchedRoomData"));
        ToolTipService.SetToolTip(RemoveWatchedRoomButton, AppLanguage.Get("Price.RemoveWatchedRoom"));
        UpdateRemoveButtonState();
        UpdateCountdownText();
        RoomPriceChart.ApplyLanguage();
        WatchListEmptyText.Text = AppLanguage.Get("Price.WatchListEmpty");
        MonitorEmptyText.Text = AppLanguage.Get("Price.SelectWatchedRoom");
        RoomEmptyText.Text = AppLanguage.Get("Price.EmptyState");
        RoomLoadingText.Text = AppLanguage.Get("Price.RoomLoading");

        if (_profileStateKey == "Account.ProfileLoading")
        {
            SetProfileHint(AppLanguage.Get("Account.ProfileLoading"));
            AccountNameText.Text = AppLanguage.Get("Account.ProfileLoading");
            MembershipText.Text = AppLanguage.Get("Account.ProfileLoading");
        }
        else if (_profileStateKey is "Account.NotSignedIn" or "Account.ProfileUnavailable")
        {
            SetProfileHint(AppLanguage.Get(_profileStateKey));

            // 登录成功但接口没返回昵称时，不要显示“尚未登录”，改成“未设置用户名”。
            AccountNameText.Text = AppLanguage.Get(
                _profileStateKey == "Account.NotSignedIn" ? "Account.NotSignedIn" : "Account.NameNotSet");
            MembershipText.Text = AppLanguage.Get("Account.MembershipUnknown");
        }
        else
        {
            SetProfileHint(AppLanguage.Format("Account.RestoredCookies", CtripSession.RestoredCookieCount));
            AccountNameText.Text = _displayedName.Length > 0
                ? _displayedName
                : AppLanguage.Get("Account.NameNotSet");
            MembershipText.Text = _displayedLevel.Length > 0
                ? AppLanguage.Format("Account.Membership", _displayedLevel)
                : AppLanguage.Get("Account.MembershipUnknown");
        }

        AccountAvatar.DisplayName = _displayedName;
        UpdateStatusText();
        RebuildRoomCards();
    }

    /// <summary>登录 / 切换账号后刷新账号信息（由 MainWindow 在会话变化时调用）。</summary>
    public void RefreshAccountProfile()
    {
        CtripProfileService.Reset();
        _profileInitialized = false;
        _profileStateKey = CtripSession.IsSignedIn ? "Account.ProfileLoading" : "Account.NotSignedIn";
        _displayedName = _displayedAvatar = _displayedLevel = "";
        AccountAvatar.ProfilePicture = null;
        ApplyLanguage();
        _ = LoadProfileAsync();
    }

    public void ResetAccountProfile()
    {
        _profileInitialized = true;
        _profileStateKey = "Account.NotSignedIn";
        _displayedName = _displayedAvatar = _displayedLevel = "";
        AccountAvatar.ProfilePicture = null;
        ApplyLanguage();
    }

    /// <summary>未登录时在右上角显示“去登录”，登录后隐藏；查询卡片整体禁用。</summary>
    private void UpdateLoginButtonState()
    {
        LoginButton.Visibility = CtripSession.IsSignedIn ? Visibility.Collapsed : Visibility.Visible;
        UpdateQueryCardEnabled();
    }

    private void UpdateQueryCardEnabled()
    {
        bool signedIn = CtripSession.IsSignedIn;
        HotelSearchBox.IsEnabled = signedIn;
        HotelIdBox.IsEnabled = signedIn;
        CheckInPicker.IsEnabled = signedIn;
        CheckOutPicker.IsEnabled = signedIn;
        FetchButton.IsEnabled = signedIn;
        MonitorToggle.IsEnabled = signedIn;
        QueryCardOverlay.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        if (signedIn)
            LoginPromptTip.IsOpen = false;
        else
            HotelSearchBox.IsSuggestionListOpen = false;
    }

    private void QueryCardOverlay_Tapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (CtripSession.IsSignedIn) return;
        LoginPromptTip.IsOpen = true;
    }

    private void LoginPromptTip_ActionButtonClick(TeachingTip sender, object args)
    {
        sender.IsOpen = false;
        if (Application.Current is App app && app.MainWindow is MainWindow mainWindow)
            mainWindow.NavigateToAccount();
    }

    private void LoginButton_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app && app.MainWindow is MainWindow mainWindow)
            mainWindow.NavigateToAccount();
    }

    // ---- 首次启动引导：暴露目标元素，由 MainWindow 依次展示 TeachingTip ----

    public FrameworkElement OnboardingSearchTarget => HotelSearchBox;

    public FrameworkElement OnboardingCheckInTarget => CheckInPicker;

    public FrameworkElement OnboardingFetchTarget => FetchButton;

    public FrameworkElement? OnboardingMonitorTabTarget =>
        ViewSelector.Items.Count > 1 ? ViewSelector.Items[1] as FrameworkElement : null;

    public FrameworkElement OnboardingExpectedPriceTarget => ExpectedPriceBox;

    public FrameworkElement OnboardingMonitorToggleTarget => MonitorCardToggle;

    public void ShowFindRoomsView()
    {
        if (ViewSelector.SelectedIndex != 0)
            ViewSelector.SelectedIndex = 0;
    }

    public void ShowMonitoringView()
    {
        if (ViewSelector.SelectedIndex != 1)
            ViewSelector.SelectedIndex = 1;
    }

    private void ViewSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        bool showFindRooms = ViewSelector.SelectedIndex == 0;
        UIElement nextPanel = showFindRooms ? FindRoomsPanel : MonitoringPanel;
        if (ReferenceEquals(nextPanel, _displayedPanel))
            return;

        // 只在真正切换面板时挂载一次过渡动画，切换后立即移除；这样窗口缩放等重排不会重播动画。
        // 用 EntranceThemeTransition 并把垂直位移设为 0：原生过渡里只有它支持分别指定水平/垂直起始偏移，
        // 这样得到的是纯左右平移（ContentThemeTransition 自带向上的位移，看起来是左下→右上）。
        ViewContent.ContentTransitions.Clear();
        ViewContent.ContentTransitions.Add(new EntranceThemeTransition
        {
            FromHorizontalOffset = showFindRooms ? -240 : 240,
            FromVerticalOffset = 0,
            IsStaggeringEnabled = false
        });

        nextPanel.Visibility = Visibility.Visible;
        ViewContent.Content = nextPanel;
        _displayedPanel = nextPanel;
        _ = ClearPanelTransitionAsync();
    }

    private async Task ClearPanelTransitionAsync()
    {
        await Task.Delay(400);
        DispatcherQueue.TryEnqueue(() => ViewContent.ContentTransitions.Clear());
    }

    private void PriceMonitorPage_Loaded(object sender, RoutedEventArgs e)
    {
        // 已添加房型的本地读取和卡片创建推迟到首帧后，避免阻塞窗口首次显示。
        if (!_watchedRoomsRestored)
        {
            _watchedRoomsRestored = true;
            DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                RestoreWatchedRoomsDeferred);
        }

        if (_profileInitialized) return;
        _profileInitialized = true;

        if (!CtripSession.IsSignedIn)
        {
            ApplyLanguage();
            return;
        }

        ApplyLanguage();

        // 账号资料需要网络请求，推迟到首帧之后、低优先级执行，避免拖慢启动。
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => _ = LoadProfileAsync());
    }

    private void RestoreWatchedRoomsDeferred()
    {
        WatchedRoomStore.Load();
        RestoreWatchedRooms();
        UpdateFetchButtonState();
        UpdateMonitorToggleState();
        UpdateRoomAreaState();

        // 启动时恢复小组件里最后一次设置的监控开关。
        _lastWidgetStateStamp = WidgetBridge.GetLastWriteTimeUtc();
        if (WidgetBridge.ReadMonitoring() && WatchedRoomsList.Items.Count > 0 && !_monitoring)
        {
            MonitorToggle.IsChecked = true;
            ApplyMonitorState(true, showNotification: false);
        }
    }

    private async Task LoadProfileAsync()
    {
        try
        {
            CtripUserProfile? profile = await CtripProfileService.GetProfileAsync();
            if (!CtripSession.IsSignedIn) return;

            if (profile is null)
            {
                _profileStateKey = "Account.ProfileUnavailable";
                SetProfileHint(AppLanguage.Get(_profileStateKey));
                AccountNameText.Text = AppLanguage.Get("Account.NameNotSet");
                MembershipText.Text = AppLanguage.Get("Account.MembershipUnknown");
                return;
            }

            _displayedName = profile.Nickname;
            _displayedLevel = profile.Level;
            _displayedAvatar = profile.AvatarUrl;

            // 昵称为空时显示“未设置用户名”，而不是继续显示上一个账号的名字。
            AccountNameText.Text = _displayedName.Length > 0
                ? _displayedName
                : AppLanguage.Get("Account.NameNotSet");
            AccountAvatar.DisplayName = _displayedName;
            UiHelpers.SetProfilePicture(AccountAvatar, _displayedAvatar);
            if (_displayedLevel.Length > 0)
                MembershipText.Text = AppLanguage.Format("Account.Membership", _displayedLevel);

            _profileStateKey = "Account.RestoredCookies";
            SetProfileHint(AppLanguage.Format("Account.RestoredCookies", CtripSession.RestoredCookieCount));
        }
        catch (Exception ex)
        {
            if (!CtripSession.IsSignedIn) return;
            _profileStateKey = "Account.ProfileUnavailable";
            SetProfileHint(AppLanguage.Get("Account.ProfileUnavailable") + " " + ex.Message);
            AccountNameText.Text = AppLanguage.Get("Account.NameNotSet");
            MembershipText.Text = AppLanguage.Get("Account.MembershipUnknown");
        }
    }

    // ---- 酒店名称搜索（左侧搜索框，选中后自动填入酒店 ID） ----

    private bool _searchBoxWired;

    private void HotelSearchBox_Loaded(object sender, RoutedEventArgs e)
    {
        if (_searchBoxWired || sender is not AutoSuggestBox box) return;

        // AutoSuggestBox 内部的 TextBox 才暴露输入法组词事件；组词期间不能刷新/展开联想列表。
        if (FindVisualChild<Microsoft.UI.Xaml.Controls.TextBox>(box) is not Microsoft.UI.Xaml.Controls.TextBox textBox) return;

        _searchBoxWired = true;
        _hotelSearchTextBox = textBox;
        textBox.TextCompositionStarted += (_, _) => _isComposingSearch = true;
        textBox.TextCompositionEnded += (_, _) =>
        {
            _isComposingSearch = false;
            QueueHotelSearch(box, box.Text.Trim());
        };
        textBox.LostFocus += (_, _) => _isComposingSearch = false;
    }

    private static T? FindVisualChild<T>(DependencyObject root) where T : DependencyObject
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is T match) return match;
            if (FindVisualChild<T>(child) is T nested) return nested;
        }

        return null;
    }

    private void HotelSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;

        // 输入法组词期间不发起联想、不打开列表，避免打断上屏。
        if (_isComposingSearch) return;

        QueueHotelSearch(sender, sender.Text.Trim());
    }

    private void QueueHotelSearch(AutoSuggestBox sender, string keyword)
    {
        int version = ++_searchVersion;

        _hotelSearchCts?.Cancel();
        _hotelSearchCts?.Dispose();
        _hotelSearchCts = null;

        if (keyword.Length < 2)
        {
            _hotelSuggestions.Clear();
            sender.ItemsSource = null;
            sender.IsSuggestionListOpen = false;
            return;
        }

        var cts = new CancellationTokenSource();
        _hotelSearchCts = cts;
        _ = SearchHotelsAsync(sender, keyword, version, cts);
    }

    private async Task SearchHotelsAsync(
        AutoSuggestBox sender, string keyword, int version, CancellationTokenSource cts)
    {
        try
        {
            // 输入防抖：350ms 内继续输入就取消本次请求。
            await Task.Delay(350, cts.Token);
            if (version != _searchVersion) return;

            IReadOnlyList<HotelSuggestion> results =
                await CtripHotelSearchClient.SearchAsync(keyword, 8, cts.Token);
            if (version != _searchVersion || cts.IsCancellationRequested) return;

            // 输入法组词/输入框失焦时不要替换或展开建议列表，否则 AutoSuggestBox 可能在原生层崩溃。
            if (_isComposingSearch) return;
            if (_hotelSearchTextBox?.FocusState == FocusState.Unfocused) return;

            _hotelSuggestions.Clear();
            var names = new List<string>(results.Count);
            foreach (HotelSuggestion suggestion in results)
            {
                names.Add(suggestion.Name);
                _hotelSuggestions[suggestion.Name] = suggestion;
            }

            try
            {
                sender.ItemsSource = names;
                sender.IsSuggestionListOpen = names.Count > 0;
            }
            catch (Exception ex)
            {
                Logger.Warn("Failed to update hotel suggestions", ex);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception)
        {
            if (version == _searchVersion)
            {
                sender.ItemsSource = null;
                sender.IsSuggestionListOpen = false;
            }
        }
        finally
        {
            if (ReferenceEquals(_hotelSearchCts, cts))
                _hotelSearchCts = null;

            cts.Dispose();
        }
    }

    private void HotelSearchBox_SuggestionChosen(AutoSuggestBox sender, AutoSuggestBoxSuggestionChosenEventArgs args)
    {
        if (args.SelectedItem is string name &&
            _hotelSuggestions.TryGetValue(name, out HotelSuggestion? suggestion))
        {
            // 选中后把酒店名回填到搜索框，同时把酒店 ID 填到右侧输入框。
            sender.Text = suggestion.Name;
            HotelIdBox.Text = suggestion.HotelId.ToString(CultureInfo.InvariantCulture);

            // 记下选中的酒店名称，加入监控时写进记录，推送通知里就能显示具体酒店名。
            _selectedHotelId = suggestion.HotelId.ToString(CultureInfo.InvariantCulture);
            _selectedHotelName = suggestion.Name;
        }
    }

    private void HotelIdBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateFetchButtonState();

    /// <summary>
    /// 把选中房型的预期价格显示到 NumberBox；从未设置过时用“当前价格 - 10”作为初始值并写盘。
    /// </summary>
    private void RefreshExpectedPriceForSelection()
    {
        if (WatchedRoomsList.SelectedItem is not ListViewItem { Tag: WatchedRoomRecord record } item)
        {
            ExpectedPriceBox.IsEnabled = false;
            _updatingExpectedPrice = true;
            ExpectedPriceBox.Value = double.NaN;
            _updatingExpectedPrice = false;
            return;
        }

        ExpectedPriceBox.IsEnabled = true;

        if (record.ExpectedPrice <= 0)
        {
            double current = WatchedRoomStore.ParsePrice(record.Price);
            if (current <= 0 && record.Samples.Count > 0)
                current = record.Samples[^1].Price;

            record.ExpectedPrice = Math.Max(0, current - 10);
            WatchedRoomStore.Save();
        }

        _updatingExpectedPrice = true;
        ExpectedPriceBox.Value = record.ExpectedPrice;
        _updatingExpectedPrice = false;
    }

    private void ExpectedPriceBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_updatingExpectedPrice) return;
        if (WatchedRoomsList.SelectedItem is not ListViewItem { Tag: WatchedRoomRecord record }) return;
        if (double.IsNaN(args.NewValue)) return;

        double value = Math.Max(0, args.NewValue);
        if (Math.Abs(value - record.ExpectedPrice) < 0.0001) return;

        record.ExpectedPrice = value;

        // 预期价被修改后重新允许提醒：同一价格此前推送过，也要按新的预期价再推一次。
        record.LastNotifiedPrice = 0;
        WatchedRoomStore.Save();

        QueueExpectedPriceAlertCheck(record);
    }

    /// <summary>
    /// 修改预期价后短暂防抖再检查一次当前价格：满足条件就立即补推一条，
    /// 不用等下一轮定时刷新，同时避免连续微调价格时连发多条。
    /// </summary>
    private async void QueueExpectedPriceAlertCheck(WatchedRoomRecord record)
    {
        int version = ++_expectedPriceAlertVersion;
        await Task.Delay(900);

        if (version != _expectedPriceAlertVersion) return;
        if (!_monitoring) return;
        if (!WatchedRoomStore.Rooms.Contains(record)) return;

        if (PriceAlertService.TryNotify(record, record.Price))
            WatchedRoomStore.Save();
    }

    /// <summary>点击“推送设置”卡片：自动导航到消息推送页。</summary>
    private void PushSettingsCard_Click(object sender, RoutedEventArgs e)
    {
        if (Application.Current is App app && app.MainWindow is MainWindow mainWindow)
            mainWindow.NavigateToPush();
    }

    private void HotelIdBox_BeforeTextChanging(Microsoft.UI.Xaml.Controls.TextBox sender, TextBoxBeforeTextChangingEventArgs args)
    {
        args.Cancel = args.NewText.Any(c => !char.IsAsciiDigit(c));
    }

    private void IntervalBox_BeforeTextChanging(Microsoft.UI.Xaml.Controls.TextBox sender, TextBoxBeforeTextChangingEventArgs args)
    {
        // 允许空值、整数、最多两位小数（例如 10 / 0.5 / 2.25）。
        args.Cancel = !System.Text.RegularExpressions.Regex.IsMatch(
            args.NewText, @"^\d*(\.\d{0,2})?$");
    }

    private void IntervalBox_GotFocus(object sender, RoutedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IntervalBox.FocusState != FocusState.Unfocused)
                IntervalRiskTip.IsOpen = true;
        });
    }

    private void IntervalBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TryGetInterval(out double minutes))
            AppSettings.SaveIntervalMinutes(minutes);
    }

    private void IntervalBox_LostFocus(object sender, RoutedEventArgs e)
    {
        IntervalRiskTip.IsOpen = false;
        IntervalBox.Text = FormatInterval(AppSettings.IntervalMinutes);
    }

    /// <summary>解析输入的分钟数（支持两位小数）；超出范围或非法输入时不保存。</summary>
    private bool TryGetInterval(out double minutes)
    {
        minutes = 0;
        return double.TryParse(
                   IntervalBox.Text.Trim(),
                   NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign,
                   CultureInfo.InvariantCulture,
                   out minutes) &&
               minutes >= AppSettings.MinIntervalMinutes &&
               minutes <= AppSettings.MaxIntervalMinutes;
    }

    private static string FormatInterval(double minutes) =>
        minutes.ToString("0.##", CultureInfo.InvariantCulture);

    private void JitterToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_settingsLoaded)
            AppSettings.SaveRandomJitter(JitterToggle.IsOn);
    }

    /// <summary>右侧设置卡片里的开关按钮：与查询表单里的“开启/关闭监控”共用同一套逻辑。</summary>
    private void MonitorCardToggle_Click(object sender, RoutedEventArgs e)
    {
        bool enabled = MonitorCardToggle.IsChecked == true;
        MonitorToggle.IsChecked = enabled;
        ApplyMonitorState(enabled);
    }

    /// <summary>同步两个监控开关的显示状态与文案。</summary>
    private void SyncMonitorToggles()
    {
        bool enabled = MonitorToggle.IsChecked == true;
        MonitorCardToggle.IsChecked = enabled;
        MonitorCardToggle.Content = AppLanguage.Get(enabled ? "Price.MonitorOff" : "Price.MonitorOn");
    }

    /// <summary>开启/关闭监控：切换按钮文案，并在左侧“价格监控”菜单项上显示/隐藏成功角标。</summary>
    private void MonitorToggle_Click(object sender, RoutedEventArgs e) =>
        ApplyMonitorState(MonitorToggle.IsChecked == true);

    /// <summary>当前是否正在监控（供托盘菜单显示“开启/关闭监控”）。</summary>
    public bool IsMonitoring => _monitoring;

    /// <summary>托盘菜单：切换监控状态。</summary>
    public void ToggleMonitoringFromTray()
    {
        bool enable = !_monitoring;
        if (enable && WatchedRoomsList.Items.Count == 0)
        {
            ShowGrowl("Monitor.NeedRoomsTitle", "Monitor.NeedRoomsMessage", InfoBarSeverity.Warning);
            return;
        }

        MonitorToggle.IsChecked = enable;
        ApplyMonitorState(enable);
    }

    private void ApplyMonitorState(bool enabled, bool showNotification = true)
    {
        MonitorToggle.Content = AppLanguage.Get(enabled ? "Price.MonitorOff" : "Price.MonitorOn");
        SyncMonitorToggles();

        if (Application.Current is App app && app.MainWindow is MainWindow mainWindow)
            mainWindow.SetMonitoringBadge(enabled);

        if (enabled)
            StartMonitoring();
        else
            StopMonitoring();

        if (showNotification)
            ShowMonitorGrowl(enabled);
    }

    /// <summary>监控开关的轻量提示：显示在右上角，4 秒后自动消失。</summary>
    private void ShowMonitorGrowl(bool started)
    {
        ShowGrowl(
            started ? "Monitor.StartedTitle" : "Monitor.StoppedTitle",
            started ? "Monitor.StartedMessage" : "Monitor.StoppedMessage",
            started ? InfoBarSeverity.Success : InfoBarSeverity.Informational,
            started ? FormatInterval(AppSettings.IntervalMinutes) : null);
    }

    private void ShowGrowl(string titleKey, string messageKey, InfoBarSeverity severity, string? messageArgument = null)
    {
        string title = AppLanguage.Get(titleKey);
        string message = messageArgument is null
            ? AppLanguage.Get(messageKey)
            : AppLanguage.Format(messageKey, messageArgument);

        if ((Application.Current as App)?.MainWindow is MainWindow mainWindow)
            mainWindow.ShowGrowl(title, message, severity);
    }

    private void StartMonitoring()
    {
        _monitoring = true;
        WidgetBridge.WriteMonitoring(true);
        _lastWidgetStateStamp = WidgetBridge.GetLastWriteTimeUtc();
        ScheduleNextRefresh();
        _refreshTimer.Start();
        UpdateCountdownText();

        // 开启后立刻查询一轮，避免要等一个间隔才看到数据和图表。
        RefreshChartForSelection();
        _ = RefreshAllWatchedRoomsAsync();
    }

    private void SyncMonitoringFromWidget()
    {
        DateTime stamp = WidgetBridge.GetLastWriteTimeUtc();
        if (stamp == DateTime.MinValue || stamp == _lastWidgetStateStamp) return;
        _lastWidgetStateStamp = stamp;

        bool desired = WidgetBridge.ReadMonitoring();
        if (desired == _monitoring) return;

        if (!desired)
        {
            MonitorToggle.IsChecked = false;
            ApplyMonitorState(false, showNotification: false);
            return;
        }

        // 没有已添加房型时不能开启监控；小组件侧会显示为“已停止”。
        if (WatchedRoomsList.Items.Count == 0) return;
        MonitorToggle.IsChecked = true;
        ApplyMonitorState(true, showNotification: false);
    }

    private void StopMonitoring()
    {
        _monitoring = false;
        WidgetBridge.WriteMonitoring(false);
        _lastWidgetStateStamp = WidgetBridge.GetLastWriteTimeUtc();
        _nextRefreshAt = default;
        _refreshTimer.Stop();
        RefreshCountdownText.Text = string.Empty;
        RoomPriceChart.SetSchedule(null, TimeSpan.FromMinutes(AppSettings.IntervalMinutes));
    }

    /// <summary>按设置页的间隔（分钟）+ 可选随机抖动（±10%）计算下一次刷新时间。</summary>
    private void ScheduleNextRefresh()
    {
        double minutes = AppSettings.IntervalMinutes;
        if (AppSettings.RandomJitter)
            minutes *= 0.9 + Random.Shared.NextDouble() * 0.2;

        _nextRefreshAt = DateTimeOffset.Now.AddMinutes(Math.Max(AppSettings.MinIntervalMinutes, minutes));
    }

    private void UpdateCountdownText()
    {
        if (!_monitoring)
        {
            RefreshCountdownText.Text = string.Empty;
            return;
        }

        TimeSpan remaining = _nextRefreshAt - DateTimeOffset.Now;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;

        RoomPriceChart.SetSchedule(
            _nextRefreshAt,
            TimeSpan.FromMinutes(AppSettings.IntervalMinutes));

        RefreshCountdownText.Text = AppLanguage.Format(
            "Price.NextRefresh",
            remaining.TotalHours >= 1
                ? remaining.ToString(@"hh\:mm\:ss")
                : remaining.ToString(@"mm\:ss"));
    }

    private async void RefreshTimer_Tick(object? sender, object e)
    {
        if (!_monitoring) return;

        if (DateTimeOffset.Now >= _nextRefreshAt)
        {
            ScheduleNextRefresh();
            await RefreshAllWatchedRoomsAsync();
        }

        UpdateCountdownText();
        RoomPriceChart.ApplyLanguage();
    }

    /// <summary>按酒店分组查询所有已添加房型的价格，写入历史并刷新列表/图表。</summary>
    private async Task RefreshAllWatchedRoomsAsync()
    {
        if (_refreshing) return;
        _refreshing = true;

        try
        {
            DateTime today = DateTime.Today;
            DateTime checkIn = CheckInPicker.Date?.Date ?? today;
            DateTime checkOut = CheckOutPicker.Date?.Date ?? checkIn.AddDays(1);

            foreach (IGrouping<string, WatchedRoomRecord> group in WatchedRoomStore.Rooms
                         .Where(record => record.HotelId.Length > 0)
                         .GroupBy(record => record.HotelId)
                         .ToList())
            {
                // 旧版本保存的记录没有酒店名称：从详情页标题补一次，通知里就能显示具体酒店。
                List<WatchedRoomRecord> missingNames = group.Where(record => record.HotelName.Length == 0).ToList();
                if (missingNames.Count > 0)
                {
                    string hotelName = await CtripHotelRoomClient.GetHotelNameAsync(group.Key, CancellationToken.None);
                    if (hotelName.Length > 0)
                    {
                        foreach (WatchedRoomRecord record in missingNames)
                            record.HotelName = hotelName;
                    }
                }

                IReadOnlyList<HotelRoom> rooms = await CtripHotelRoomClient.GetRoomsAsync(
                    group.Key, checkIn, checkOut, CancellationToken.None);

                if (rooms.Count == 0)
                {
                    // 偶发空结果是携程限流/瞬时失败，重试一次；仍为空则保留上一次价格，避免把有效价格刷成“暂无价格”。
                    await Task.Delay(1500);
                    rooms = await CtripHotelRoomClient.GetRoomsAsync(group.Key, checkIn, checkOut, CancellationToken.None);
                }

                if (rooms.Count == 0)
                {
                    // 确实没有可售房型：只有从未拿到过价格时才标注无报价。
                    foreach (WatchedRoomRecord empty in group)
                    {
                        if (empty.Price.Length > 0) continue;
                        if (_priceBlocks.TryGetValue(empty.Key, out TextBlock? emptyBlock))
                            emptyBlock.Text = AppLanguage.Get("Price.PriceUnavailable");
                    }

                    continue;
                }


                foreach (WatchedRoomRecord record in group)
                {
                    HotelRoom? match = rooms.FirstOrDefault(room => room.Name == record.Name && room.Details == record.Details)
                                       ?? rooms.FirstOrDefault(room => room.Name == record.Name)
                                       ?? rooms.FirstOrDefault(room => room.Name.Contains(record.Name, StringComparison.Ordinal)
                                                                      || record.Name.Contains(room.Name, StringComparison.Ordinal));

                    if (match is null) continue;

                    // 降价历史独立记录：只要这次价格比上次低，就保存一条，和采样历史分开。
                    double previousPrice = WatchedRoomStore.ParsePrice(record.Price);
                    if (previousPrice <= 0 && record.Samples.Count > 0)
                        previousPrice = record.Samples[^1].Price;
                    double newPrice = WatchedRoomStore.ParsePrice(match.Price);

                    // 先判断这次是否真的触发了推送，再决定降价历史的“是否推送”状态。
                    bool pushed = PriceAlertService.TryNotify(record, match.Price);

                    if (previousPrice > 0 && newPrice > 0 && newPrice < previousPrice)
                    {
                        PriceDropStore.Add(new PriceDropRecord
                        {
                            HotelId = record.HotelId,
                            HotelName = record.HotelName,
                            RoomName = record.Name,
                            OldPrice = previousPrice,
                            NewPrice = newPrice,
                            Pushed = pushed,
                            Timestamp = DateTimeOffset.Now
                        });
                    }

                    PriceSample? sample = null;
                    if (AppSettings.RecordHistory)
                        sample = WatchedRoomStore.AddSample(record, match.Price, DateTimeOffset.Now);
                    else
                        record.Price = match.Price;

                    if (_priceBlocks.TryGetValue(record.Key, out TextBlock? block))
                        block.Text = match.Price.Length > 0 ? match.Price : AppLanguage.Get("Price.PriceUnavailable");

                    if (pushed && sample is not null)
                        sample.Pushed = true;
                }
            }

            WatchedRoomStore.Save();
            RefreshChartForSelection();
        }
        catch (Exception ex)
        {
            Logger.Error("Price monitor refresh failed", ex);
        }
        finally
        {
            _refreshing = false;
        }
    }

    private void RefreshChartForSelection()
    {
        // 没选中时自动选第一条，保证开启监控后图表能立刻出数据。
        if (WatchedRoomsList.SelectedItem is null && WatchedRoomsList.Items.Count > 0)
            WatchedRoomsList.SelectedIndex = 0;

        if (WatchedRoomsList.SelectedItem is ListViewItem { Tag: WatchedRoomRecord record })
            RoomPriceChart.SetData(record.Samples);
    }

    /// <summary>只有“已添加的房型”不为空时才能开启监控；列表变空时自动关闭并移除角标。</summary>
    private void UpdateMonitorToggleState()
    {
        bool hasWatchedRooms = WatchedRoomsList.Items.Count > 0;
        MonitorToggle.IsEnabled = hasWatchedRooms;
        MonitorCardToggle.IsEnabled = hasWatchedRooms;   // 设置卡片里的开关同样要求先有房型

        if (hasWatchedRooms || MonitorToggle.IsChecked != true) return;

        MonitorToggle.IsChecked = false;
        ApplyMonitorState(enabled: false, showNotification: false);
    }

    /// <summary>酒店 ID 为空时禁用“获取数据”，避免发出必失败的请求。</summary>
    private void UpdateFetchButtonState() =>
        FetchButton.IsEnabled = HotelIdBox.Text.Trim().Length > 0 && _queryCancellation is null;

    private void CheckInPicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        DateTime checkIn = sender.Date?.Date ?? DateTime.Today;
        CheckOutPicker.MinDate = new DateTimeOffset(checkIn.AddDays(1));
        if (CheckOutPicker.Date is DateTimeOffset checkOut && checkOut.Date <= checkIn)
            CheckOutPicker.Date = null;
    }

    private async void FetchButton_Click(object sender, RoutedEventArgs e)
    {
        string hotelId = HotelIdBox.Text.Trim();
        if (!UiHelpers.IsDigitsOnly(hotelId))
        {
            SetStatus("Price.InvalidHotelId");
            return;
        }

        DateTime today = DateTime.Today;
        DateTime checkIn = CheckInPicker.Date?.Date ?? today;
        if (checkIn.Date < today)
        {
            SetStatus("Price.CheckInInPast");
            return;
        }

        DateTime checkOut = CheckOutPicker.Date?.Date ?? checkIn.AddDays(1);
        if ((checkOut.Date - checkIn.Date).Days < 1)
        {
            SetStatus("Price.InvalidDateRange");
            return;
        }

        // 日期留空时用的是默认值（今天 / 明天），查询后把选择框也显示成对应日期，避免一直是“选择日期”。
        if (CheckInPicker.Date is null)
            CheckInPicker.Date = new DateTimeOffset(checkIn);

        if (CheckOutPicker.Date is null)
            CheckOutPicker.Date = new DateTimeOffset(checkOut);

        _queryCancellation?.Cancel();
        _queryCancellation?.Dispose();
        _queryCancellation = new CancellationTokenSource();
        CancellationTokenSource currentRequest = _queryCancellation;
        int version = ++_queryVersion;

        _fetchingRooms = true;
        _rooms.Clear();
        RebuildRoomCards();
        SetStatus("Price.Loading");
        FetchButton.IsEnabled = false;

        try
        {
            IReadOnlyList<HotelRoom> rooms = await CtripHotelRoomClient.GetRoomsAsync(hotelId, checkIn, checkOut, currentRequest.Token);
            if (version != _queryVersion) return;

            _rooms = new List<HotelRoom>(rooms);
            RebuildRoomCards();

            int roomTypeCount = _rooms
                .Select(room => string.IsNullOrWhiteSpace(room.Name) ? AppLanguage.Get("Price.UnknownRoom") : room.Name)
                .Distinct(StringComparer.Ordinal)
                .Count();
            SetStatus(roomTypeCount > 0 ? "Price.ResultsCount" : "Price.NoResults", roomTypeCount > 0 ? roomTypeCount : null);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (version == _queryVersion)
                SetStatus("Price.RequestFailed", detail: ex.Message);
        }
        finally
        {
            if (version == _queryVersion)
            {
                _fetchingRooms = false;
                _queryCancellation?.Dispose();
                _queryCancellation = null;
                UpdateFetchButtonState();
                UpdateStatusText();
            }
        }
    }

    /// <summary>把房型按名称分组后交给 ItemsControl，卡片由 XAML 模板生成，展开/收起不重建已有项。</summary>
    private void RebuildRoomCards()
    {
        _offerButtons.Clear();


        _groupItems = _rooms
            .GroupBy(room => string.IsNullOrWhiteSpace(room.Name) ? AppLanguage.Get("Price.UnknownRoom") : room.Name,
                     StringComparer.Ordinal)
            .Select(group => new RoomGroupItem(
                group.Key,
                group.Select(room =>
                {
                    var offer = new RoomOfferItem(room);
                    offer.SetWatched(_watchedRoomKeys.Contains(offer.Key));
                    return offer;
                }).ToList()))
            .ToList();

        DistributeCards();
    }

    /// <summary>每张卡片里“添加”按钮的引用，按方案键索引，便于添加后同步置灰。</summary>
    private readonly Dictionary<string, List<Button>> _offerButtons = new(StringComparer.Ordinal);

    /// <summary>
    /// 一次性生成价格方案行。放在 Loaded 里而不是 ItemsControl，是为了让内容在展开动画前就完成布局，
    /// 避免动画先用空高度展开、随后才补上内容的闪烁。
    /// </summary>
    private void RoomImageFlip_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FlipView flip) return;

        // FlipView 的圆角关掉后，模板里的左右翻页按钮也会变成直角；
        // 这里单独给按钮补回圆角，不影响图片内容。
        DispatcherQueue.TryEnqueue(() => SetFlipViewButtonCorners(flip));
    }

    private void RoomImageFlip_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is FlipView flip)
            DispatcherQueue.TryEnqueue(() => SetFlipViewButtonCorners(flip));
    }

    private static void SetFlipViewButtonCorners(DependencyObject root)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is Button button)
                button.CornerRadius = new CornerRadius(4);

            SetFlipViewButtonCorners(child);
        }
    }

    private void OfferHost_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is StackPanel host)
            BuildOfferRows(host);
    }

    private void RoomOfferExpander_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Expander { Content: StackPanel host })
            BuildOfferRows(host);
    }

    private void RoomOfferExpander_Expanding(Expander sender, ExpanderExpandingEventArgs args)
    {
        if (sender.Content is not StackPanel host) return;

        BuildOfferRows(host);
        // 展开动画开始前先量好内容高度，默认动画才能拿到正确的目标高度。
        host.UpdateLayout();
        sender.UpdateLayout();
    }

    private void BuildOfferRows(StackPanel host)
    {
        if (host.Children.Count > 0) return;
        if (host.Tag is not IReadOnlyList<RoomOfferItem> offers) return;

        for (int offerIndex = 0; offerIndex < offers.Count; offerIndex++)
        {
            RoomOfferItem offer = offers[offerIndex];
            var row = new Grid { ColumnSpacing = 12, Padding = new Thickness(0, 6, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // 价格列和按钮列固定宽度：不同方案的价格文本宽度不同时，“价格”仍从同一位置开始。
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });

            // 用原生 Expander 代替 Reasoning：原生展开动画走 composition clip，不逐帧改布局。
            var policy = new Expander
            {
                Header = AppLanguage.Get("Price.PolicyDetails"),
                IsExpanded = false,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Center,
                MinHeight = 32,
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                BorderThickness = new Thickness(0),
                Content = new TextBlock
                {
                    Text = offer.Details,
                    Style = (Style)Application.Current.Resources["BodyTextBlockStyle"],
                    Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"],
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(24, 2, 0, 4)
                }
            };
            policy.Resources["ExpanderHeaderPadding"] = new Thickness(0, 4, 8, 4);
            policy.Resources["ExpanderHeaderBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            policy.Resources["ExpanderHeaderBorderThickness"] = new Thickness(0);
            // 去掉内容区的描边/浅色底，避免出现一圈“阴影”感。
            policy.Resources["ExpanderContentDownBorderThickness"] = new Thickness(0);
            policy.Resources["ExpanderContentUpBorderThickness"] = new Thickness(0);
            policy.Resources["ExpanderContentBorderBrush"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            policy.Resources["ExpanderContentBackground"] = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            row.Children.Add(policy);

            var price = new TextBlock
            {
                Text = offer.PriceText,
                Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
                Foreground = (Brush)Application.Current.Resources["AccentTextFillColorPrimaryBrush"],
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Left,
                TextAlignment = TextAlignment.Left,
                Margin = new Thickness(0, 7, 0, 0)
            };
            Grid.SetColumn(price, 1);
            row.Children.Add(price);

            var button = new Button
            {
                Content = offer.ButtonText,
                IsEnabled = offer.IsEnabled,
                Tag = offer.Room,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 3, 0, 0)
            };
            button.Click += AddRoomToMonitor_Click;
            Grid.SetColumn(button, 2);
            row.Children.Add(button);

            if (!_offerButtons.TryGetValue(offer.Key, out List<Button>? buttons))
            {
                buttons = new List<Button>();
                _offerButtons[offer.Key] = buttons;
            }

            buttons.Add(button);

            // 分隔线放进每一行的容器里，随行一起参与 Reposition 动画，不会单独跳位。
            host.Children.Add(new Border
            {
                BorderBrush = (Brush)Application.Current.Resources["DividerStrokeColorDefaultBrush"],
                BorderThickness = new Thickness(0, 0, 0, offerIndex < offers.Count - 1 ? 1 : 0),
                Child = row
            });
        }
    }

    /// <summary>把某个方案对应的所有“添加”按钮同步为已添加状态。</summary>
    private void UpdateOfferButtons(string key, RoomOfferItem offer)
    {
        if (!_offerButtons.TryGetValue(key, out List<Button>? buttons)) return;

        foreach (Button button in buttons)
        {
            button.Content = offer.ButtonText;
            button.IsEnabled = offer.IsEnabled;
        }
    }

    private void AddRoomToMonitor_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: HotelRoom room } button) return;

        string key = RoomOfferItem.BuildKey(room);
        if (!_watchedRoomKeys.Add(key)) return;

        // 同一房型的其它价格方案同步变成“已添加”。
        foreach (RoomOfferItem offer in _groupItems.SelectMany(group => group.Offers))
        {
            if (offer.Key != key) continue;

            offer.SetWatched(true);
            UpdateOfferButtons(key, offer);
        }

        _ = button;

        string hotelId = HotelIdBox.Text.Trim();
        string hotelName = _selectedHotelId == hotelId ? _selectedHotelName : "";
        WatchedRoomRecord record = WatchedRoomStore.Add(room, hotelId, hotelName);
        _watchedRoomKeys.Add(record.Key);

        WatchedRoomsList.Items.Add(CreateWatchedRoomItem(record));
        WatchListEmptyText.Visibility = Visibility.Collapsed;
        WatchedRoomsList.SelectedIndex = WatchedRoomsList.Items.Count - 1;
        UpdateMonitorToggleState();
        UpdateRemoveButtonState();
    }

    private ListViewItem CreateWatchedRoomItem(WatchedRoomRecord record)
    {
        var content = new StackPanel { Spacing = 4, Margin = new Thickness(8, 4, 8, 4) };
        content.Children.Add(new TextBlock
        {
            Text = record.Name.Length > 0 ? record.Name : AppLanguage.Get("Price.UnknownRoom"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2
        });

        var priceBlock = new TextBlock
        {
            Text = record.Price.Length > 0 ? record.Price : AppLanguage.Get("Price.PriceUnavailable"),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = (Brush)Application.Current.Resources["TextFillColorSecondaryBrush"]
        };

        content.Children.Add(priceBlock);
        _priceBlocks[record.Key] = priceBlock;

        return new ListViewItem { Content = content, Tag = record };
    }

    /// <summary>移除当前选中的房型：从列表、去重集合与卡片按钮状态里一并撤销。</summary>
    private void RemoveWatchedRoom_Click(object sender, RoutedEventArgs e)
    {
        if (WatchedRoomsList.SelectedItem is not ListViewItem { Tag: WatchedRoomRecord record } item) return;

        string key = record.Key;
        _watchedRoomKeys.Remove(key);
        _priceBlocks.Remove(key);
        WatchedRoomStore.Remove(key);

        // 对应房型的所有价格方案按钮恢复成“添加”。
        foreach (RoomOfferItem offer in _groupItems.SelectMany(group => group.Offers))
        {
            if (offer.Key != key) continue;

            offer.SetWatched(false);
            UpdateOfferButtons(key, offer);
        }

        WatchedRoomsList.Items.Remove(item);
        WatchListEmptyText.Visibility = WatchedRoomsList.Items.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateMonitorToggleState();
        UpdateRemoveButtonState();
        RefreshChartForSelection();
    }

    /// <summary>清空选中房型的价格历史（房型本身保留），图表随之回到空状态。</summary>
    private void ClearWatchedRoomData_Click(object sender, RoutedEventArgs e)
    {
        if (WatchedRoomsList.SelectedItem is not ListViewItem { Tag: WatchedRoomRecord record }) return;

        record.Samples.Clear();
        WatchedRoomStore.Save();
        RefreshChartForSelection();
    }

    /// <summary>只有列表里选中了房型时，“清空记录 / 移除”按钮才可用。</summary>
    private void UpdateRemoveButtonState()
    {
        bool hasSelection = WatchedRoomsList.SelectedItem is ListViewItem;
        RemoveWatchedRoomButton.IsEnabled = hasSelection;
        ClearWatchedRoomDataButton.IsEnabled = hasSelection;
    }

    private void WatchedRoomsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateRemoveButtonState();
        RefreshExpectedPriceForSelection();

        if (WatchedRoomsList.SelectedItem is ListViewItem { Tag: WatchedRoomRecord record })
        {
            RoomPriceChart.SetData(record.Samples);
            RoomPriceChart.Visibility = Visibility.Visible;
            MonitorEmptyState.Visibility = Visibility.Collapsed;
        }
        else
        {
            RoomPriceChart.Visibility = Visibility.Collapsed;
            MonitorEmptyState.Visibility = Visibility.Visible;
        }
    }

    private void SetStatus(string resourceKey, int? count = null, string? detail = null)
    {
        _statusKey = resourceKey;
        _statusCount = count;
        _statusDetail = detail;
        UpdateStatusText();
    }

    private void UpdateStatusText()
    {
        StatusText.Text = _statusCount is int count
            ? AppLanguage.Format(_statusKey, count)
            : AppLanguage.Get(_statusKey);
        if (!string.IsNullOrWhiteSpace(_statusDetail))
            StatusText.Text += " " + _statusDetail;

        UpdateRoomAreaState();
    }

    /// <summary>
    /// 中间区域的状态：未查询时显示图标 + 占位文字，查询中显示进度环，有结果时只显示房型卡片。
    /// </summary>
    private void UpdateRoomAreaState()
    {
        bool loading = _fetchingRooms;
        bool hasRooms = _rooms.Count > 0;

        RoomLoadingState.Visibility = loading ? Visibility.Visible : Visibility.Collapsed;
        RoomLoadingRing.IsActive = loading;

        // 只有“尚未查询”时才显示占位；查询失败/无房型由状态行说明，避免同一句话出现两次。
        RoomEmptyState.Visibility = !loading && !hasRooms && _statusKey == "Price.EmptyState"
            ? Visibility.Visible
            : Visibility.Collapsed;

        // 占位和加载状态已经在中间区域表达，状态行不再重复。
        StatusText.Visibility = loading || _statusKey == "Price.EmptyState"
            ? Visibility.Collapsed
            : Visibility.Visible;

        QueueOverlayLayout();
    }
}




