using HotelPriceMonitor.Ctrip;
using HotelPriceMonitor.Core;
using HotelPriceMonitor.Push;
using HotelPriceMonitor.Controls;
using Microsoft.UI.Composition;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Hosting;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Microsoft.UI.Xaml.Navigation;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Windows.System;

namespace HotelPriceMonitor.Pages;

public sealed partial class PriceMonitorPage : Page, ILocalizedPage
{
    private CancellationTokenSource? _queryCancellation;
    private CancellationTokenSource? _roomImageLoadCts;
    private int _queryVersion;
    private List<HotelRoom> _rooms = new();
    private List<RoomGroupItem> _groupItems = new();
    private readonly HashSet<string> _watchedRoomKeys = new(StringComparer.Ordinal);
    private string _statusKey = "Price.EmptyState";
    private int? _statusCount;
    private string? _statusDetail;
    private bool _profileInitialized;
    private bool _twoColumns;
    private bool? _narrowForm;
    private float _queryFadeEnd = 44f;
    private bool _queryScrollAnimationsAttached;
    private UIElement? _displayedPanel;
    private int _panelTransitionVersion;
    private bool _clippingLeftPanel;
    private string _displayedName = "";
    private string _displayedAvatar = "";
    private string _displayedLevel = "";
    private string _profileStateKey = "Account.NotSignedIn";
    private enum HotelSearchDropdownMode
    {
        Prompt,
        Recent,
        Searching,
        Results,
        Empty
    }

    private const double SearchDropdownStatusHeight = 54;
    private const double SearchDropdownRecentHeaderHeight = 32;
    private const double SearchDropdownRowHeight = 42;
    private const double SearchDropdownListChromeHeight = 12;
    private const double SearchDropdownMaxHeight = 308;

    private int _searchVersion;
    private int _searchPopupVersion;
    private CancellationTokenSource? _hotelSearchCts;
    private bool _isComposingSearch;
    private bool _suppressSearchTextChange;
    private long _suppressFocusReopenUntilTick;
    private bool _pointerOverSearchDropdown;
    private bool _searchDropdownOpen;
    private HotelSearchDropdownMode _searchDropdownMode = HotelSearchDropdownMode.Prompt;
    private string _lastSearchedKeyword = "";
    private string _recentListSignature = "";
    private ElementTheme _dropdownBuiltTheme = ElementTheme.Default;
    private readonly List<HotelSuggestion> _currentSearchResults = new();
    private double _dropdownAnimStartHeight = SearchDropdownStatusHeight;
    private double _dropdownAnimTargetHeight = SearchDropdownStatusHeight;
    private long _dropdownAnimStartTick;
    private bool _dropdownHeightAnimating;
    private Microsoft.UI.Xaml.Controls.TextBox? _hotelSearchTextBox;
    private string _selectedHotelId = "";
    private string _selectedHotelName = "";
    private string _queriedHotelId = "";
    private DateTime _queriedCheckIn;
    private DateTime _queriedCheckOut;

    private readonly DispatcherTimer _refreshTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly Dictionary<string, (TextBlock Subtitle, TextBlock Price, Border Badge, TextBlock BadgeText)> _watchedRowVisuals = new(StringComparer.Ordinal);
    private readonly HashSet<string> _dismissedConversionKeys = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingConversionKeys = new(StringComparer.Ordinal);
    private CancellationTokenSource? _monitorRefreshCts;
    private DateTimeOffset _nextRefreshAt;
    private bool _monitoring;
    private bool _refreshing;
    private bool _countdownHovered;
    private bool _fetchingRooms;
    private bool _exitingRoomCards;
    private bool _loadingOverlayVisible;
    private int _loadingEntranceVersion;
    private bool _settingsLoaded;
    private bool _watchedRoomsRestored;
    private DateTime _lastWidgetStateStamp;
    private FileSystemWatcher? _widgetStateWatcher;
    private bool _updatingExpectedPrice;
    private int _expectedPriceAlertVersion;
    private bool _suppressDateAutoFetch;
    private bool _pointerOverExpectedPriceBox;
    private bool _pointerOverIntervalBox;
    private bool _intervalRiskTipLoaded;
    private bool _loginPromptTipLoaded;
    private bool _initialEntrancePrepared;
    private bool _initialEntrancePlayed;

    /// <summary>当前实例（导航缓存复用），供托盘菜单读取监控状态、切换开关。</summary>
    public static PriceMonitorPage? CurrentInstance { get; private set; }

    /// <summary>在窗口揭幕前仅预置内容卡片与列表区的透明下移起始态；外壳与标题栏随窗口立即呈现，避免空窗黑/白闪。</summary>
    internal void PrepareInitialEntrance()
    {
        if (_initialEntrancePrepared || _initialEntrancePlayed) return;
        _initialEntrancePrepared = true;

        UiHelpers.PrepareEntrance(QueryHeaderHost, offsetY: 22f);
        UiHelpers.PrepareEntrance(RoomScrollHost, offsetY: 18f);
    }

    /// <summary>窗口揭幕时让“查询卡片 → 内容区域”错峰轻柔上浮淡入，与设置/历史页一致跳过标题栏。</summary>
    internal void PlayInitialEntrance()
    {
        if (_initialEntrancePlayed) return;
        _initialEntrancePlayed = true;

        UiHelpers.PlayEntrance(QueryHeaderHost, offsetY: 22f, delayMs: 0, durationMs: 260, fadeDurationMs: 180);
        UiHelpers.PlayEntrance(RoomScrollHost, offsetY: 18f, delayMs: 45, durationMs: 260, fadeDurationMs: 180);
    }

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
        _displayedAccountId = CtripSession.ActiveAccountId;
        SavedAccountInfo? initialActive = CtripSession.GetActiveAccount();
        if (CtripSession.IsSignedIn && initialActive is not null && initialActive.Nickname.Length > 0)
        {
            _displayedName = initialActive.Nickname;
            _displayedLevel = initialActive.Level;
            _displayedAvatar = initialActive.AvatarUrl;
            _appliedAvatar = initialActive.AvatarUrl;
            _profileStateKey = "Account.RestoredCookies";
            if (_displayedAvatar.Length > 0)
                UiHelpers.SetProfilePicture(AccountAvatar, _displayedAvatar);
        }
        else
        {
            _profileStateKey = CtripSession.IsSignedIn ? "Account.ProfileLoading" : "Account.NotSignedIn";
        }
        _suppressDateAutoFetch = true;
        try
        {
            CheckInPicker.MinDate = new DateTimeOffset(today);
            CheckOutPicker.MinDate = new DateTimeOffset(today.AddDays(1));
            CheckInPicker.Date = new DateTimeOffset(today);
            CheckOutPicker.Date = new DateTimeOffset(today.AddDays(1));
        }
        finally
        {
            _suppressDateAutoFetch = false;
        }

        // 登录 / 退出登录后自动刷新本页账号信息（本页可能处于缓存中、不在当前导航页）。
        CtripSession.SessionChanged += (_, _) => DispatcherQueue.TryEnqueue(RefreshAccountProfile);
        CtripSession.SessionCleared += (_, _) => DispatcherQueue.TryEnqueue(ResetAccountProfile);

        Loaded += PriceMonitorPage_Loaded;
        PageRoot.SizeChanged += (_, _) => { ApplyResponsiveLayout(); QueueOverlayLayout(); };
        RoomScrollViewer.ViewChanged += (_, _) => UpdateQueryCardHitTest();
        RoomScrollViewer.Loaded += (_, _) => SetupQueryCardScrollAnimations(forceRebind: true);
        RoomScrollHost.SizeChanged += (_, _) => QueueOverlayLayout();
        RoomEmptyState.SizeChanged += (_, _) => QueueOverlayLayout();
        RoomLoadingHost.SizeChanged += (_, _) => QueueOverlayLayout();
        QueryHeaderHost.SizeChanged += (_, _) => { UpdateQueryScrollInset(); QueueOverlayLayout(); };
        QueryCard.SizeChanged += (_, _) => UpdateQueryScrollInset();
        ApplyResponsiveLayout();
        ApplyLanguage();

        IntervalBox.Text = FormatInterval(AppSettings.IntervalMinutes);
        JitterToggle.IsOn = AppSettings.RandomJitter;
        _settingsLoaded = true;

        _refreshTimer.Tick += RefreshTimer_Tick;
        ActualThemeChanged += (_, _) =>
        {
            RefreshAllWatchedRoomVisuals();
            SyncHotelSearchDropdownTheme();
        };
        Unloaded += (_, _) => CloseHotelSearchDropdown(immediate: true);

        // 防止点击监控页/ScrollViewer/卡片空白处时焦点被重定向到首个输入框（ExpectedPriceBox 弹出上下调节浮层或 IntervalBox 弹提示）。
        ExpectedPriceBox.PointerEntered += (_, _) => _pointerOverExpectedPriceBox = true;
        ExpectedPriceBox.PointerExited += (_, _) => _pointerOverExpectedPriceBox = false;
        ExpectedPriceBox.PointerCanceled += (_, _) => _pointerOverExpectedPriceBox = false;
        ExpectedPriceBox.PointerCaptureLost += (_, _) => _pointerOverExpectedPriceBox = false;
        ExpectedPriceBox.GettingFocus += ExpectedPriceBox_GettingFocus;

        IntervalBox.PointerEntered += (_, _) => _pointerOverIntervalBox = true;
        IntervalBox.PointerExited += (_, _) => _pointerOverIntervalBox = false;
        IntervalBox.PointerCanceled += (_, _) => _pointerOverIntervalBox = false;
        IntervalBox.PointerCaptureLost += (_, _) => _pointerOverIntervalBox = false;
        IntervalBox.GettingFocus += IntervalBox_GettingFocus;

        UpdateFetchButtonState();
        UpdateMonitorToggleState();
        UpdateRoomAreaState();
    }

    /// <summary>启动时从本地文件恢复已添加的房型。</summary>
    private void RestoreWatchedRooms()
    {
        DateTime today = DateTime.Today;
        DateTime checkIn = CheckInPicker.Date?.Date ?? today;
        DateTime checkOut = CheckOutPicker.Date?.Date ?? checkIn.AddDays(1);
        if (checkOut <= checkIn) checkOut = checkIn.AddDays(1);

        bool changed = false;
        foreach (WatchedRoomRecord record in WatchedRoomStore.Rooms)
        {
            // 旧记录没有日期：先按当前选择补上，并同步升级唯一键。
            if (record.CheckIn.Length == 0 || record.CheckOut.Length == 0)
            {
                record.CheckIn = checkIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                record.CheckOut = checkOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                record.Key = WatchedRoomStore.RoomKey(record);
                changed = true;
            }

            _watchedRoomKeys.Add(record.Key);
            WatchedRoomsList.Items.Add(CreateWatchedRoomItem(record));
        }

        if (changed) WatchedRoomStore.Save();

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
        bool animateFormReflow = _narrowForm.HasValue &&
                                 _narrowForm.Value != narrow &&
                                 FormGrid.IsLoaded &&
                                 QueryCard.ActualWidth > 0;
        _narrowForm = narrow;

        // 单双行切换前记录旧坐标（FLIP 第一步），切换完成后直接用原生 Composition Translation 过渡，无首帧闪烁且不拖慢普通缩放。
        Windows.Foundation.Point oldCheckIn = default;
        Windows.Foundation.Point oldCheckOut = default;
        Windows.Foundation.Point oldActions = default;
        Windows.Foundation.Point oldStatus = default;
        double oldInset = RoomCardsHost.Margin.Top;
        if (animateFormReflow)
        {
            oldCheckIn = GetRelativeOrigin(CheckInPanel, FormGrid);
            oldCheckOut = GetRelativeOrigin(CheckOutPanel, FormGrid);
            oldActions = GetRelativeOrigin(ActionGroup, FormGrid);
            oldStatus = GetRelativeOrigin(StatusText, QueryHeaderHost);
        }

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
        SetPosition(MonitorLeftClipHost, column: 0, columnSpan: 1, row: 0);
        SetPosition(MonitorSettingsScroll, column: 1, columnSpan: 1, row: 0);
        // 卡片列数与“表单是否堆叠”分开判断：窗口不够宽但卡片区够宽时仍然显示两列。
        // 每列至少约 375 DIP 才排两列，否则一列。
        double available = Math.Max(0, PageRoot.ActualWidth - 72);
        bool twoColumns = available >= 760;
        _twoColumns = twoColumns;
        RoomCardsHost.Columns = twoColumns ? 2 : 1;

        if (animateFormReflow)
        {
            QueryHeaderHost.UpdateLayout();
            UpdateQueryScrollInset();

            PlayFormReflowFrom(CheckInPanel, FormGrid, oldCheckIn);
            PlayFormReflowFrom(CheckOutPanel, FormGrid, oldCheckOut);
            PlayFormReflowFrom(ActionGroup, FormGrid, oldActions);
            if (StatusText.Visibility == Visibility.Visible)
                PlayFormReflowFrom(StatusText, QueryHeaderHost, oldStatus);

            float deltaInset = (float)(oldInset - RoomCardsHost.Margin.Top);
            if (MathF.Abs(deltaInset) >= 1f)
                UiHelpers.PlayTranslationFromOffset(RoomCardsHost, new Vector3(0f, deltaInset, 0f));
        }
        else
        {
            UpdateQueryScrollInset();
        }
    }

    private static Windows.Foundation.Point GetRelativeOrigin(UIElement element, UIElement container)
    {
        try
        {
            return element.TransformToVisual(container).TransformPoint(new Windows.Foundation.Point(0, 0));
        }
        catch (Exception)
        {
            return new Windows.Foundation.Point(0, 0);
        }
    }

    private static void PlayFormReflowFrom(UIElement element, UIElement container, Windows.Foundation.Point oldPos)
    {
        Windows.Foundation.Point newPos = GetRelativeOrigin(element, container);
        var delta = new Vector3((float)(oldPos.X - newPos.X), (float)(oldPos.Y - newPos.Y), 0f);
        UiHelpers.PlayTranslationFromOffset(element, delta);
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
        double cardBottom = Math.Max(0, QueryCard.ActualHeight);
        double available = Math.Max(0, RoomScrollHost.ActualHeight - cardBottom);
        PositionOverlay(RoomEmptyState, cardBottom, available);
        PositionOverlay(RoomLoadingHost, cardBottom, available);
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

    /// <summary>
    /// 按顶部查询区实际高度为房型列表留出初始上边距，并将渐隐区间严格收束在查询卡片与房型卡片之间的间隙内，
    /// 确保房型卡片上滚接触查询卡片底边前，查询卡片就已完全淡出，避免宽/窄窗下出现任何画面叠加。
    /// </summary>
    private void UpdateQueryScrollInset()
    {
        double headerHeight = QueryHeaderHost.ActualHeight;
        double cardHeight = QueryCard.ActualHeight;
        if (headerHeight <= 0 || cardHeight <= 0) return;

        double inset = headerHeight + 16;
        if (Math.Abs(RoomCardsHost.Margin.Top - inset) > 0.5)
            RoomCardsHost.Margin = new Thickness(0, inset, 0, 0);

        // 查询卡片底边到首张房型卡片顶边的可用间距（含状态行与上下留白）：
        // 在房型卡片真正贴近查询卡片底边前完成 1 -> 0 淡出，避免任何重叠。
        double gap = Math.Max(16, inset - cardHeight);
        float nextFadeEnd = Math.Clamp((float)(gap - 2), 14f, 56f);
        bool rangeChanged = Math.Abs(nextFadeEnd - _queryFadeEnd) > 0.5f;
        _queryFadeEnd = nextFadeEnd;

        Visual queryVisual = ElementCompositionPreview.GetElementVisual(QueryCard);
        queryVisual.CenterPoint = new Vector3((float)(QueryCard.ActualWidth / 2.0), 0f, 0f);

        if (rangeChanged || !_queryScrollAnimationsAttached)
            SetupQueryCardScrollAnimations(forceRebind: true);

        UpdateQueryCardHitTest();
    }

    /// <summary>
    /// 使用 WinUI 3 原生 ScrollViewerManipulationPropertySet + Composition ExpressionAnimation：
    /// 当下方房型卡片向上滚动靠近顶部时，查询卡片在接触前平滑渐隐并轻微上浮收隐，房型卡片自然置顶；向下滚回时平滑复原。
    /// </summary>
    private void SetupQueryCardScrollAnimations(bool forceRebind)
    {
        if (!forceRebind && _queryScrollAnimationsAttached) return;
        if (!RoomScrollViewer.IsLoaded) return;

        CompositionPropertySet scroller = ElementCompositionPreview.GetScrollViewerManipulationPropertySet(RoomScrollViewer);
        Visual queryVisual = ElementCompositionPreview.GetElementVisual(QueryCard);
        Visual statusVisual = ElementCompositionPreview.GetElementVisual(StatusText);
        Compositor compositor = queryVisual.Compositor;

        ElementCompositionPreview.SetIsTranslationEnabled(QueryCard, true);
        queryVisual.CenterPoint = new Vector3((float)(QueryCard.ActualWidth / 2.0), 0f, 0f);

        float fadeStart = 2f;
        float fadeSpan = Math.Max(12f, _queryFadeEnd - fadeStart);
        float statusSpan = Math.Min(22f, fadeSpan);

        ExpressionAnimation queryOpacity = compositor.CreateExpressionAnimation(
            "Clamp(1.0f - ((-scroller.Translation.Y - fadeStart) / fadeSpan), 0.0f, 1.0f)");
        queryOpacity.SetReferenceParameter("scroller", scroller);
        queryOpacity.SetScalarParameter("fadeStart", fadeStart);
        queryOpacity.SetScalarParameter("fadeSpan", fadeSpan);

        ExpressionAnimation queryTranslation = compositor.CreateExpressionAnimation(
            "Vector3(0.0f, -16.0f * Clamp((-scroller.Translation.Y - fadeStart) / fadeSpan, 0.0f, 1.0f), 0.0f)");
        queryTranslation.SetReferenceParameter("scroller", scroller);
        queryTranslation.SetScalarParameter("fadeStart", fadeStart);
        queryTranslation.SetScalarParameter("fadeSpan", fadeSpan);

        ExpressionAnimation queryScale = compositor.CreateExpressionAnimation(
            "Vector3(1.0f - 0.025f * Clamp((-scroller.Translation.Y - fadeStart) / fadeSpan, 0.0f, 1.0f), " +
            "1.0f - 0.025f * Clamp((-scroller.Translation.Y - fadeStart) / fadeSpan, 0.0f, 1.0f), 1.0f)");
        queryScale.SetReferenceParameter("scroller", scroller);
        queryScale.SetScalarParameter("fadeStart", fadeStart);
        queryScale.SetScalarParameter("fadeSpan", fadeSpan);

        ExpressionAnimation statusOpacity = compositor.CreateExpressionAnimation(
            "Clamp(1.0f - (-scroller.Translation.Y / statusSpan), 0.0f, 1.0f)");
        statusOpacity.SetReferenceParameter("scroller", scroller);
        statusOpacity.SetScalarParameter("statusSpan", statusSpan);

        queryVisual.StartAnimation("Opacity", queryOpacity);
        queryVisual.StartAnimation("Translation", queryTranslation);
        queryVisual.StartAnimation("Scale", queryScale);
        statusVisual.StartAnimation("Opacity", statusOpacity);

        _queryScrollAnimationsAttached = true;
        UpdateQueryCardHitTest();
    }

    /// <summary>查询卡片渐隐过半后关闭命中测试，确保置顶的房型卡片可直接点击与悬停。</summary>
    private void UpdateQueryCardHitTest()
    {
        bool interactive = RoomScrollViewer.VerticalOffset < _queryFadeEnd * 0.55;
        if (QueryCard.IsHitTestVisible != interactive)
            QueryCard.IsHitTestVisible = interactive;
    }

    private Brush? GetThemeBrush(string key) => UiHelpers.GetThemeBrush(this, key);

    /// <summary>按当前查询结果重建房型卡片实例；单双列切换只改 TwoColumnPanel.Columns，不重建卡片。</summary>
    private void DistributeCards()
    {
        RoomCardsHost.Children.Clear();
        RoomCardsHost.Columns = _twoColumns ? 2 : 1;

        if (_groupItems.Count == 0) return;

        var template = (DataTemplate)Resources["RoomCardTemplate"];
        foreach (RoomGroupItem item in _groupItems)
        {
            var presenter = new ContentPresenter
            {
                Content = item,
                ContentTemplate = template,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            presenter.Loaded += RoomCardPresenter_Loaded;
            RoomCardsHost.Children.Add(presenter);
        }

        // 新查询结果出现时以柔和的纵向错峰方式依次叠入，随后由 Implicit Offset 负责单双列重排滑移。
        UiHelpers.PlayStaggeredVerticalEntrance(RoomCardsHost);
    }

    private void RoomCardPresenter_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not ContentPresenter presenter) return;
        presenter.Loaded -= RoomCardPresenter_Loaded;

        // 延后一拍待首帧网格定位完成后再挂 Implicit Offset 动画，避免首次出现时从 (0,0) 飞出。
        DispatcherQueue.TryEnqueue(() =>
        {
            if (presenter.IsLoaded)
                UiHelpers.AttachSmoothOffsetAnimation(presenter);
        });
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
        LoginButton.Content = AppLanguage.Get("Account.GoToLogin");        UpdateLoginButtonState();
        HotelIdLabel.Text = AppLanguage.Get("Price.HotelId");
        HotelIdBox.PlaceholderText = AppLanguage.Get("Price.HotelIdPlaceholder");
        HotelSearchBox.PlaceholderText = AppLanguage.Get("Price.HotelSearchPlaceholder");
        HotelSearchPromptText.Text = AppLanguage.Get("Price.SearchPrompt");
        HotelSearchLoadingText.Text = AppLanguage.Get("Price.SearchingHotels");
        HotelSearchEmptyText.Text = AppLanguage.Get("Price.SearchNoResults");
        HotelSearchRecentHeader.Text = AppLanguage.Get("Price.RecentSearches");
        HotelSearchRecentClearButton.Content = AppLanguage.Get("Price.ClearRecentSearches");
        RefreshRecentSearchList();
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
        if (_intervalRiskTipLoaded)
            ApplyIntervalRiskTipLanguage();
        if (_loginPromptTipLoaded)
            ApplyLoginPromptTipLanguage();
        JitterCard.Header = AppLanguage.Get("JitterCard.Header");
        JitterCard.Description = AppLanguage.Get("JitterCard.Description");
        JitterToggle.OnContent = AppLanguage.Get("JitterToggle.OnContent");
        JitterToggle.OffContent = AppLanguage.Get("JitterToggle.OffContent");
        MonitorSwitchCard.Header = AppLanguage.Get("Price.MonitorSwitchHeader");
        MonitorSwitchCard.Description = AppLanguage.Get("Price.MonitorSwitchDescription");
        PushSettingsCard.Header = AppLanguage.Get("Price.PushSettingsHeader");
        PushSettingsCard.Description = AppLanguage.Get("Price.PushSettingsDescription");
        MonitorCardToggle.Content = AppLanguage.Get(MonitorCardToggle.IsChecked == true ? "Price.MonitorOff" : "Price.MonitorOn");
        ToolTipService.SetToolTip(ClearWatchedRoomDataButton, AppLanguage.Get("Price.ClearWatchedRoomData"));
        ToolTipService.SetToolTip(RemoveWatchedRoomButton, AppLanguage.Get("Price.RemoveWatchedRoom"));
        RefreshNowLabel.Text = AppLanguage.Get("Price.RefreshNow");
        UpdateRemoveButtonState();
        UpdateCountdownText();
        RoomPriceChart.ApplyLanguage();
        RefreshAllWatchedRoomVisuals();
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

    private int _profileLoadVersion;
    private string _appliedAvatar = "";
    private string _displayedAccountId = "";

    /// <summary>登录 / 切换账号后刷新账号信息（由 CtripSession.SessionChanged 触发）。</summary>
    public void RefreshAccountProfile()
    {
        _profileInitialized = true;
        bool signedIn = CtripSession.IsSignedIn;
        string activeAccountId = CtripSession.ActiveAccountId;
        bool accountSwitched = !string.Equals(activeAccountId, _displayedAccountId, StringComparison.Ordinal);
        _displayedAccountId = activeAccountId;

        UpdateLoginButtonState();

        if (!signedIn)
        {
            ResetAccountProfile();
            return;
        }

        SavedAccountInfo? active = CtripSession.GetActiveAccount();
        bool hasCachedProfile = active is not null && (active.Nickname.Length > 0 || active.AvatarUrl.Length > 0);
        if (hasCachedProfile)
        {
            _displayedName = active!.Nickname;
            _displayedLevel = active.Level;
            _displayedAvatar = active.AvatarUrl;
            _profileStateKey = "Account.RestoredCookies";
            if (!string.Equals(_appliedAvatar, _displayedAvatar, StringComparison.Ordinal))
            {
                _appliedAvatar = _displayedAvatar;
                UiHelpers.SetProfilePicture(AccountAvatar, _displayedAvatar);
            }
            ApplyLanguage();
            _ = LoadProfileAsync(silent: true);
        }
        else
        {
            bool silent = !accountSwitched && _profileStateKey == "Account.RestoredCookies" && _displayedName.Length > 0;
            if (!silent)
            {
                _profileStateKey = "Account.ProfileLoading";
                _displayedName = _displayedAvatar = _displayedLevel = _appliedAvatar = "";
                UiHelpers.SetProfilePicture(AccountAvatar, "");
                ApplyLanguage();
            }

            _ = LoadProfileAsync(silent);
        }

        // 切换不同携程账号后，若当前已查询某酒店房型，自动按新账号会员等级重新获取房价。
        if (accountSwitched && _queriedHotelId.Length > 0 && !_fetchingRooms)
            _ = FetchRoomsAsync();
    }

    public void ResetAccountProfile()
    {
        _profileLoadVersion++;
        _profileInitialized = true;
        _displayedAccountId = "";
        _profileStateKey = "Account.NotSignedIn";
        _displayedName = _displayedAvatar = _displayedLevel = _appliedAvatar = "";
        UiHelpers.SetProfilePicture(AccountAvatar, "");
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
        UpdateMonitorToggleState();
        UpdateRefreshButtonVisualState();
        QueryCardOverlay.Visibility = signedIn ? Visibility.Collapsed : Visibility.Visible;
        if (signedIn)
        {
            if (_loginPromptTipLoaded)
                LoginPromptTip.IsOpen = false;
        }
        else
            CloseHotelSearchDropdown(immediate: true);
    }

    private TeachingTip EnsureLoginPromptTip()
    {
        if (!_loginPromptTipLoaded)
        {
            _ = FindName(nameof(LoginPromptTip));
            _loginPromptTipLoaded = true;
            LoginPromptTip.Target = QueryCard;
        }
        ApplyLoginPromptTipLanguage();
        return LoginPromptTip;
    }

    private void ApplyLoginPromptTipLanguage()
    {
        LoginPromptTip.Title = AppLanguage.Get("LoginPromptTip.Title");
        LoginPromptTip.Subtitle = AppLanguage.Get("LoginPromptTip.Subtitle");
        LoginPromptTip.ActionButtonContent = AppLanguage.Get("LoginPromptTip.Action");
        LoginPromptTip.CloseButtonContent = AppLanguage.Get("LoginPromptTip.Close");
    }

    private void QueryCardOverlay_Tapped(object sender, TappedRoutedEventArgs e)
    {
        e.Handled = true;
        if (CtripSession.IsSignedIn) return;
        EnsureLoginPromptTip().IsOpen = true;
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

    private int _currentViewIndex;
    private bool _suppressViewHistory;

    public void ShowFindRoomsView() => SwitchViewWithoutHistory(0);

    public void ShowMonitoringView() => SwitchViewWithoutHistory(1);

    /// <summary>由首次启动引导或返回栈调用：切换“查找房型 / 价格监控”子视图，但不重复写入返回历史。</summary>
    public void SwitchViewWithoutHistory(int index)
    {
        if (ViewSelector.SelectedIndex == index)
            return;

        _suppressViewHistory = true;
        try
        {
            ViewSelector.SelectedIndex = index;
        }
        finally
        {
            _suppressViewHistory = false;
        }
    }

    private void ViewSelector_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs e)
    {
        int nextIndex = ViewSelector.SelectedIndex;
        bool showFindRooms = nextIndex == 0;
        UIElement nextPanel = showFindRooms ? FindRoomsPanel : MonitoringPanel;
        if (ReferenceEquals(nextPanel, _displayedPanel))
            return;

        int previousIndex = _currentViewIndex;
        _currentViewIndex = nextIndex;
        if (!_suppressViewHistory && previousIndex != nextIndex &&
            (Application.Current as App)?.MainWindow is MainWindow mainWindow)
        {
            mainWindow.RecordMonitorSubViewChange(previousIndex);
        }

        if (!showFindRooms)
            CloseHotelSearchDropdown(immediate: true);

        // 只在真正切换面板时挂载一次过渡动画，切换后立即移除；这样窗口缩放等重排不会重播动画。
        // 用 EntranceThemeTransition 并把垂直位移设为 0：原生过渡里只有它支持分别指定水平/垂直起始偏移，
        // 这样得到的是纯左右平移（ContentThemeTransition 自带向上的位移，看起来是左下→右上）。
        if (showFindRooms)
        {
            _clippingLeftPanel = false;
            MonitorLeftClipHost.Clip = null;
            MonitorLeftPanel.Transitions?.Clear();

            ViewContent.ContentTransitions ??= new TransitionCollection();
            ViewContent.ContentTransitions.Clear();
            ViewContent.ContentTransitions.Add(new EntranceThemeTransition
            {
                FromHorizontalOffset = -240,
                FromVerticalOffset = 0,
                IsStaggeringEnabled = false
            });
        }
        else
        {
            // 切到“价格监控”：左列（监控列表+图表）纯水平滑入，右列设置卡片不叠加外层水平位移，
            // 保持与消息推送/设置页一致的错峰入场过渡。
            ViewContent.ContentTransitions?.Clear();

            _clippingLeftPanel = true;
            UpdateMonitorLeftClip(MonitorLeftClipHost.ActualWidth, MonitorLeftClipHost.ActualHeight);

            MonitorLeftPanel.Transitions ??= new TransitionCollection();
            MonitorLeftPanel.Transitions.Clear();
            MonitorLeftPanel.Transitions.Add(new EntranceThemeTransition
            {
                FromHorizontalOffset = 240,
                FromVerticalOffset = 0,
                IsStaggeringEnabled = false
            });
        }

        nextPanel.Visibility = Visibility.Visible;
        ViewContent.Content = nextPanel;
        _displayedPanel = nextPanel;
        int version = ++_panelTransitionVersion;
        _ = ClearPanelTransitionAsync(version);
    }

    private void MonitorSettingsPanel_Loaded(object sender, RoutedEventArgs e)
    {
        UiHelpers.PlayStaggeredVerticalEntrance(MonitorSettingsPanel);
    }

    private void ExpectedPriceBox_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (args.FocusState == FocusState.Pointer &&
            !_pointerOverExpectedPriceBox &&
            !IsDescendantOf(args.OldFocusedElement as DependencyObject, ExpectedPriceBox))
        {
            args.TryCancel();
        }
    }

    private void IntervalBox_GettingFocus(UIElement sender, GettingFocusEventArgs args)
    {
        if (args.FocusState == FocusState.Pointer &&
            !_pointerOverIntervalBox &&
            !IsDescendantOf(args.OldFocusedElement as DependencyObject, IntervalBox))
        {
            args.TryCancel();
        }
    }

    private void MonitorSettingsPanel_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (IsInteractiveControl(e.OriginalSource as DependencyObject)) return;

        ClearInputFocus();
        e.Handled = true;
    }

    private void PageRoot_PointerPressed(object sender, PointerRoutedEventArgs e)
    {
        DependencyObject? source = e.OriginalSource as DependencyObject;
        if (_searchDropdownOpen &&
            !_pointerOverSearchDropdown &&
            !IsDescendantOf(source, HotelSearchBox) &&
            !IsDescendantOf(source, HotelSearchDropdownCard))
        {
            CloseHotelSearchDropdown();
        }

        if (IsInteractiveControl(source)) return;

        ClearInputFocus();
    }

    private void ClearInputFocus()
    {
        object? focused = FocusManager.GetFocusedElement(XamlRoot);
        if (focused is not DependencyObject focusedElement) return;
        if (!IsDescendantOf(focusedElement, ExpectedPriceBox) &&
            !IsDescendantOf(focusedElement, IntervalBox))
        {
            return;
        }

        BlankFocusSink.IsTabStop = true;
        BlankFocusSink.Focus(FocusState.Programmatic);
        BlankFocusSink.IsTabStop = false;
    }

    private static bool IsDescendantOf(DependencyObject? element, DependencyObject ancestor)
    {
        for (DependencyObject? current = element; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, ancestor))
                return true;
        }
        return false;
    }

    private bool IsInteractiveControl(DependencyObject? source)
    {
        for (DependencyObject? current = source; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (ReferenceEquals(current, PageRoot) || ReferenceEquals(current, MonitorSettingsPanel))
                return false;

            if (current is NumberBox or Microsoft.UI.Xaml.Controls.TextBox or AutoSuggestBox or
                CalendarDatePicker or ComboBox or ToggleSwitch or Slider or ListViewItem or
                SelectorBarItem or Expander)
                return true;

            if (current is SettingsCard card)
                return card.IsClickEnabled;

            if (current is Microsoft.UI.Xaml.Controls.Primitives.ButtonBase)
                return true;
        }
        return false;
    }

    private void MonitorLeftClipHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_clippingLeftPanel)
            UpdateMonitorLeftClip(e.NewSize.Width, e.NewSize.Height);
    }

    private void UpdateMonitorLeftClip(double width, double height)
    {
        if (width <= 0 || height <= 0)
        {
            MonitorLeftClipHost.Clip = null;
            return;
        }

        // 仅裁掉左列右边界外溢避免滑入时压到右侧设置卡片；上/左/下保留余量避免裁切焦点框。
        MonitorLeftClipHost.Clip = new RectangleGeometry
        {
            Rect = new Windows.Foundation.Rect(-8, -8, width + 8, height + 16)
        };
    }

    private async Task ClearPanelTransitionAsync(int version)
    {
        await Task.Delay(400);
        DispatcherQueue.TryEnqueue(() =>
        {
            if (version != _panelTransitionVersion) return;
            ViewContent.ContentTransitions?.Clear();
            MonitorLeftPanel.Transitions?.Clear();
            _clippingLeftPanel = false;
            MonitorLeftClipHost.Clip = null;
        });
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
            () => _ = LoadProfileAsync(silent: _displayedName.Length > 0));
    }

    private void RestoreWatchedRoomsDeferred()
    {
        WatchedRoomStore.Load();
        CleanupExpiredWatchedRooms(DateTime.Today, syncUi: false);
        RestoreWatchedRooms();
        UpdateFetchButtonState();
        UpdateMonitorToggleState();
        UpdateRoomAreaState();

        // 启动时恢复小组件里最后一次设置的监控开关，并改为监听文件变更事件（不再每 2 秒轮询）。
        _lastWidgetStateStamp = WidgetBridge.GetLastWriteTimeUtc();
        StartWidgetStateWatcher();
        if (WidgetBridge.ReadMonitoring() && WatchedRoomsList.Items.Count > 0 && !_monitoring)
        {
            MonitorToggle.IsChecked = true;
            ApplyMonitorState(true, showNotification: false);
        }
    }

    /// <summary>自动清理入住日期早于今天的监控房型，并弹窗汇总提示用户。</summary>
    private int CleanupExpiredWatchedRooms(DateTime today, bool syncUi)
    {
        List<WatchedRoomRecord> expired = WatchedRoomStore.RemoveExpired(today);
        if (expired.Count == 0) return 0;

        Logger.Info($"Auto-removed {expired.Count} expired watched room(s) prior to {today:yyyy-MM-dd}.");

        if (syncUi)
        {
            var expiredKeys = new HashSet<string>(expired.Select(room => room.Key), StringComparer.Ordinal);
            foreach (string key in expiredKeys)
            {
                _watchedRoomKeys.Remove(key);
                _watchedRowVisuals.Remove(key);
            }

            for (int i = WatchedRoomsList.Items.Count - 1; i >= 0; i--)
            {
                if (WatchedRoomsList.Items[i] is ListViewItem { Tag: WatchedRoomRecord rec } &&
                    expiredKeys.Contains(rec.Key))
                {
                    WatchedRoomsList.Items.RemoveAt(i);
                }
            }

            foreach (RoomOfferItem offer in _groupItems.SelectMany(group => group.Offers))
            {
                if (!expiredKeys.Contains(offer.Key)) continue;
                offer.SetWatched(false);
                UpdateOfferButtons(offer.Key, offer);
            }

            WatchListEmptyText.Visibility = WatchedRoomsList.Items.Count == 0
                ? Visibility.Visible
                : Visibility.Collapsed;

            if (WatchedRoomsList.Items.Count == 0 && _monitoring)
            {
                MonitorToggle.IsChecked = false;
                ApplyMonitorState(false, showNotification: false);
            }

            UpdateMonitorToggleState();
            UpdateRemoveButtonState();
            RefreshChartForSelection();
        }

        if ((Application.Current as App)?.MainWindow is MainWindow mainWindow)
            mainWindow.ShowExpiredRoomsCleanedDialog(expired);

        return expired.Count;
    }

    private void StartWidgetStateWatcher()
    {
        if (_widgetStateWatcher is not null) return;

        try
        {
            string directory = WidgetBridge.StateDirectory;
            Directory.CreateDirectory(directory);
            var watcher = new FileSystemWatcher(directory, WidgetBridge.StateFileName)
            {
                NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.CreationTime | NotifyFilters.FileName,
                EnableRaisingEvents = true
            };
            FileSystemEventHandler onChanged = (_, _) => DispatcherQueue.TryEnqueue(SyncMonitoringFromWidget);
            watcher.Changed += onChanged;
            watcher.Created += onChanged;
            watcher.Renamed += (_, _) => DispatcherQueue.TryEnqueue(SyncMonitoringFromWidget);
            _widgetStateWatcher = watcher;
        }
        catch (Exception)
        {
            // 文件监听不可用时不影响主程序监控功能。
        }
    }

    private async Task LoadProfileAsync(bool silent = false)
    {
        int version = ++_profileLoadVersion;
        try
        {
            CtripUserProfile? profile = await CtripProfileService.GetProfileAsync();
            if (version != _profileLoadVersion || !CtripSession.IsSignedIn) return;

            if (profile is null)
            {
                if (!silent)
                {
                    _profileStateKey = "Account.ProfileUnavailable";
                    SetProfileHint(AppLanguage.Get(_profileStateKey));
                    AccountNameText.Text = AppLanguage.Get("Account.NameNotSet");
                    MembershipText.Text = AppLanguage.Get("Account.MembershipUnknown");
                }
                PriceAlertService.NotifySessionExpired("profile API returned empty while signed in");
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
            if (_displayedAvatar != _appliedAvatar)
            {
                _appliedAvatar = _displayedAvatar;
                UiHelpers.SetProfilePicture(AccountAvatar, _displayedAvatar);
            }
            if (_displayedLevel.Length > 0)
                MembershipText.Text = AppLanguage.Format("Account.Membership", _displayedLevel);

            _profileStateKey = "Account.RestoredCookies";
            SetProfileHint(AppLanguage.Format("Account.RestoredCookies", CtripSession.RestoredCookieCount));
        }
        catch (Exception ex)
        {
            if (version != _profileLoadVersion || !CtripSession.IsSignedIn) return;
            if (PriceAlertService.IsSessionExpiredException(ex))
                PriceAlertService.NotifySessionExpired(ex.Message);
            if (silent) return;
            _profileStateKey = "Account.ProfileUnavailable";
            SetProfileHint(AppLanguage.Get("Account.ProfileUnavailable") + " " + ex.Message);
            AccountNameText.Text = AppLanguage.Get("Account.NameNotSet");
            MembershipText.Text = AppLanguage.Get("Account.MembershipUnknown");
        }
    }

    // ---- 酒店名称搜索（自定义流畅动效下拉面板，选中后自动填入酒店 ID） ----

    private bool _searchBoxWired;

    private void HotelSearchBox_Loaded(object sender, RoutedEventArgs e)
    {
        SyncHotelSearchPopupLayout();
        if (_searchBoxWired || sender is not AutoSuggestBox box) return;

        // AutoSuggestBox 内部的 TextBox 暴露输入法组词、焦点与按键事件。
        if (FindVisualChild<Microsoft.UI.Xaml.Controls.TextBox>(box) is not Microsoft.UI.Xaml.Controls.TextBox textBox) return;

        _searchBoxWired = true;
        _hotelSearchTextBox = textBox;

        // 缩小搜索框右侧放大镜按钮尺寸，使其与清除按钮比例更协调。
        if (FindVisualChildByName(box, "QueryButton") is Button queryButton)
        {
            queryButton.Width = 26;
            queryButton.Height = 24;
            queryButton.Padding = new Thickness(0);
        }

        // 点击已聚焦的搜索框或首次获得焦点时，自动向下弹出搜索面板；点击清除按钮本身时不抢先按旧词触发，交由后续 TextChanged 打开空闲态。
        box.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, args) =>
        {
            if (!box.IsEnabled) return;
            if (IsOriginalSourceInsideElementNamed(args.OriginalSource as DependencyObject, box, "DeleteButton"))
                return;
            OpenHotelSearchDropdownForCurrentText();
        }), handledEventsToo: true);
        textBox.GotFocus += (_, _) =>
        {
            if (box.IsEnabled && Environment.TickCount64 >= _suppressFocusReopenUntilTick)
                OpenHotelSearchDropdownForCurrentText();
        };
        textBox.LostFocus += (_, _) =>
        {
            _isComposingSearch = false;
            // 延迟一拍再判定焦点去向，避免点击下拉结果项时在 ItemClick 之前被抢先关闭。
            DispatcherQueue.TryEnqueue(() =>
            {
                if (_pointerOverSearchDropdown) return;
                object? focused = FocusManager.GetFocusedElement(XamlRoot);
                if (focused is DependencyObject dep &&
                    (IsDescendantOf(dep, HotelSearchBox) || IsDescendantOf(dep, HotelSearchDropdownCard)))
                {
                    return;
                }

                CloseHotelSearchDropdown();
            });
        };
        textBox.TextCompositionStarted += (_, _) =>
        {
            _isComposingSearch = true;
            if (!box.IsEnabled) return;
            EnsureHotelSearchDropdownOpen();
            SetHotelSearchDropdownMode(HotelSearchDropdownMode.Searching);
        };
        textBox.TextCompositionEnded += (_, _) =>
        {
            _isComposingSearch = false;
            QueueHotelSearch(box, box.Text.Trim());
        };
        textBox.KeyDown += HotelSearchTextBox_KeyDown;
    }

    private void HotelSearchBox_SizeChanged(object sender, SizeChangedEventArgs e) => SyncHotelSearchPopupLayout();

    private void SyncHotelSearchPopupLayout()
    {
        if (HotelSearchBox.ActualWidth > 0)
            HotelSearchDropdownCard.Width = HotelSearchBox.ActualWidth;

        HotelSearchPopup.HorizontalOffset = 0;
        HotelSearchPopup.VerticalOffset = HotelSearchBox.ActualHeight > 0
            ? HotelSearchBox.ActualHeight + 4
            : 36;
    }

    private void HotelSearchDropdownCard_PointerEntered(object sender, PointerRoutedEventArgs e) =>
        _pointerOverSearchDropdown = true;

    private void HotelSearchDropdownCard_PointerExited(object sender, PointerRoutedEventArgs e) =>
        _pointerOverSearchDropdown = false;

    private void HotelSearchTextBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key == VirtualKey.Escape && _searchDropdownOpen)
        {
            CloseHotelSearchDropdown();
            e.Handled = true;
            return;
        }

        if (!_searchDropdownOpen)
            return;

        ListView? activeList = _searchDropdownMode switch
        {
            HotelSearchDropdownMode.Results => HotelSearchResultsList,
            HotelSearchDropdownMode.Recent => HotelSearchRecentList,
            _ => null
        };
        if (activeList is null || activeList.Items.Count == 0)
            return;

        if (e.Key == VirtualKey.Down)
        {
            int next = Math.Min(activeList.Items.Count - 1, activeList.SelectedIndex + 1);
            activeList.SelectedIndex = next;
            activeList.ScrollIntoView(activeList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Up)
        {
            int prev = Math.Max(0, activeList.SelectedIndex - 1);
            activeList.SelectedIndex = prev;
            activeList.ScrollIntoView(activeList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == VirtualKey.Enter &&
                 activeList.SelectedItem is ListViewItem { Tag: HotelSuggestion selected })
        {
            ApplySelectedHotelSuggestion(selected);
            e.Handled = true;
        }
    }

    private void HotelSearchBox_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        if (!sender.IsEnabled) return;

        ListView? activeList = _searchDropdownMode switch
        {
            HotelSearchDropdownMode.Results => HotelSearchResultsList,
            HotelSearchDropdownMode.Recent => HotelSearchRecentList,
            _ => null
        };
        if (_searchDropdownOpen &&
            activeList?.SelectedItem is ListViewItem { Tag: HotelSuggestion selected })
        {
            ApplySelectedHotelSuggestion(selected);
            return;
        }

        string keyword = sender.Text.Trim();
        if (keyword.Length == 0)
        {
            OpenHotelSearchDropdownForCurrentText();
            return;
        }

        QueueHotelSearch(sender, keyword, immediate: true);
    }

    private HotelSearchDropdownMode GetIdleDropdownMode() =>
        HotelSearchRecentList.Items.Count > 0
            ? HotelSearchDropdownMode.Recent
            : HotelSearchDropdownMode.Prompt;

    private void OpenHotelSearchDropdownForCurrentText()
    {
        string keyword = HotelSearchBox.Text.Trim();
        bool alreadyOpen = _searchDropdownOpen;
        EnsureHotelSearchDropdownOpen();

        if (keyword.Length == 0)
        {
            HotelSearchDropdownMode idleMode = GetIdleDropdownMode();
            if (alreadyOpen && _searchDropdownMode == idleMode)
                return;

            SetHotelSearchDropdownMode(idleMode, animateHeight: alreadyOpen);
            return;
        }

        if (string.Equals(keyword, _lastSearchedKeyword, StringComparison.Ordinal) &&
            _currentSearchResults.Count > 0 &&
            _hotelSearchCts is null)
        {
            if (alreadyOpen && _searchDropdownMode == HotelSearchDropdownMode.Results)
                return;

            SetHotelSearchDropdownMode(HotelSearchDropdownMode.Results, animateHeight: alreadyOpen);
            return;
        }

        if (!alreadyOpen || _searchDropdownMode is HotelSearchDropdownMode.Prompt or HotelSearchDropdownMode.Recent)
            QueueHotelSearch(HotelSearchBox, keyword);
    }

    private void SyncHotelSearchDropdownTheme()
    {
        ElementTheme effectiveTheme = UiHelpers.ResolveEffectiveTheme(this);
        HotelSearchDropdownCard.RequestedTheme = effectiveTheme;
        if (_dropdownBuiltTheme != effectiveTheme)
        {
            _dropdownBuiltTheme = effectiveTheme;
            RefreshRecentSearchList(force: true);
            if (_currentSearchResults.Count > 0)
            {
                HotelSearchResultsList.Items.Clear();
                ClearMaskSourcesFor(HotelSearchResultsList);
                foreach (HotelSuggestion suggestion in _currentSearchResults)
                    HotelSearchResultsList.Items.Add(CreateHotelSuggestionRow(suggestion));
            }
        }
    }

    private void EnsureHotelSearchDropdownOpen()
    {
        SyncHotelSearchPopupLayout();
        SyncHotelSearchDropdownTheme();

        if (_searchDropdownOpen && HotelSearchPopup.IsOpen)
        {
            // 若同帧内连续触发或尚未完成渐显，沿用当前版本号补一次展开动画，避免版本号递增导致回调自取消、卡片卡在 Opacity=0。
            if (HotelSearchDropdownCard.Opacity < 0.99)
                QueueAnimateDropdownOpen(_searchPopupVersion);
            return;
        }

        bool wasPopupOpen = HotelSearchPopup.IsOpen;
        int popupVersion = ++_searchPopupVersion;
        _searchDropdownOpen = true;

        if (!wasPopupOpen)
        {
            HotelSearchDropdownCard.OpacityTransition = null;
            HotelSearchDropdownCard.TranslationTransition = null;
            HotelSearchDropdownCard.Opacity = 0;
            HotelSearchDropdownCard.Translation = new Vector3(0f, -10f, 32f);
            HotelSearchPopup.IsOpen = true;
        }

        QueueAnimateDropdownOpen(popupVersion);
    }

    private void QueueAnimateDropdownOpen(int popupVersion)
    {
        void AnimateOpen()
        {
            if (popupVersion != _searchPopupVersion || !_searchDropdownOpen) return;
            HotelSearchDropdownCard.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(180) };
            HotelSearchDropdownCard.TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(220) };
            HotelSearchDropdownCard.Opacity = 1;
            HotelSearchDropdownCard.Translation = new Vector3(0f, 0f, 32f);
        }

        if (!DispatcherQueue.TryEnqueue(AnimateOpen))
            AnimateOpen();
    }

    private void CloseHotelSearchDropdown(bool immediate = false)
    {
        _pointerOverSearchDropdown = false;
        int popupVersion = ++_searchPopupVersion;
        if (!_searchDropdownOpen && !HotelSearchPopup.IsOpen)
            return;

        _searchDropdownOpen = false;
        HotelSearchLoadingRing.IsActive = false;
        StopDropdownHeightAnimation();

        if (immediate)
        {
            HotelSearchDropdownCard.OpacityTransition = null;
            HotelSearchDropdownCard.TranslationTransition = null;
            HotelSearchDropdownCard.Opacity = 0;
            HotelSearchDropdownCard.Translation = new Vector3(0f, -8f, 32f);
            HotelSearchPopup.IsOpen = false;
            return;
        }

        HotelSearchDropdownCard.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(150) };
        HotelSearchDropdownCard.TranslationTransition = new Vector3Transition { Duration = TimeSpan.FromMilliseconds(160) };
        HotelSearchDropdownCard.Opacity = 0;
        HotelSearchDropdownCard.Translation = new Vector3(0f, -8f, 32f);

        _ = HideHotelSearchPopupAfterDelayAsync(popupVersion);
    }

    private async Task HideHotelSearchPopupAfterDelayAsync(int popupVersion)
    {
        await Task.Delay(170);
        if (popupVersion != _searchPopupVersion || _searchDropdownOpen) return;
        HotelSearchPopup.IsOpen = false;
    }

    private void SetHotelSearchDropdownMode(HotelSearchDropdownMode mode, bool animateHeight = true)
    {
        _searchDropdownMode = mode;

        bool showResults = mode == HotelSearchDropdownMode.Results;
        bool showRecent = mode == HotelSearchDropdownMode.Recent;
        bool showStatus = !showResults && !showRecent;

        HotelSearchStatusView.Opacity = showStatus ? 1 : 0;
        HotelSearchStatusView.Translation = showStatus ? Vector3.Zero : new Vector3(0f, -6f, 0f);

        HotelSearchRecentView.Opacity = showRecent ? 1 : 0;
        HotelSearchRecentView.Translation = showRecent ? Vector3.Zero : new Vector3(0f, 8f, 0f);
        HotelSearchRecentView.IsHitTestVisible = showRecent;
        if (showRecent)
            HotelSearchRecentList.SelectedIndex = -1;

        HotelSearchResultsList.Opacity = showResults ? 1 : 0;
        HotelSearchResultsList.Translation = showResults ? Vector3.Zero : new Vector3(0f, 8f, 0f);
        HotelSearchResultsList.IsHitTestVisible = showResults;

        // 与“倒计时 ↔ 立即刷新”完全一致的上下错位淡入切换（退出项上移 -6px，待入场项在 +6px 候场）。
        bool isPrompt = mode == HotelSearchDropdownMode.Prompt;
        bool isSearching = mode == HotelSearchDropdownMode.Searching;
        bool isEmpty = mode == HotelSearchDropdownMode.Empty;

        HotelSearchPromptIcon.Opacity = isPrompt ? 1 : 0;
        HotelSearchPromptIcon.Translation = isPrompt ? Vector3.Zero : new Vector3(0f, -6f, 0f);
        HotelSearchPromptText.Opacity = isPrompt ? 1 : 0;
        HotelSearchPromptText.Translation = isPrompt ? Vector3.Zero : new Vector3(0f, -6f, 0f);

        HotelSearchLoadingRing.IsActive = isSearching;
        HotelSearchLoadingIconHost.Opacity = isSearching ? 1 : 0;
        HotelSearchLoadingIconHost.Translation = isSearching
            ? Vector3.Zero
            : (isPrompt ? new Vector3(0f, 6f, 0f) : new Vector3(0f, -6f, 0f));
        HotelSearchLoadingText.Opacity = isSearching ? 1 : 0;
        HotelSearchLoadingText.Translation = isSearching
            ? Vector3.Zero
            : (isPrompt ? new Vector3(0f, 6f, 0f) : new Vector3(0f, -6f, 0f));

        HotelSearchEmptyIcon.Opacity = isEmpty ? 1 : 0;
        HotelSearchEmptyIcon.Translation = isEmpty ? Vector3.Zero : new Vector3(0f, 6f, 0f);
        HotelSearchEmptyText.Opacity = isEmpty ? 1 : 0;
        HotelSearchEmptyText.Translation = isEmpty ? Vector3.Zero : new Vector3(0f, 6f, 0f);

        double targetHeight = mode switch
        {
            HotelSearchDropdownMode.Results when _currentSearchResults.Count > 0 =>
                Math.Min(SearchDropdownMaxHeight, _currentSearchResults.Count * SearchDropdownRowHeight + SearchDropdownListChromeHeight),
            HotelSearchDropdownMode.Recent when HotelSearchRecentList.Items.Count > 0 =>
                SearchDropdownRecentHeaderHeight + HotelSearchRecentList.Items.Count * SearchDropdownRowHeight + SearchDropdownListChromeHeight,
            _ => SearchDropdownStatusHeight
        };

        AnimateDropdownHeight(targetHeight, animateHeight);
    }

    private void AnimateDropdownHeight(double targetHeight, bool animate)
    {
        double currentHeight = double.IsNaN(HotelSearchDropdownCard.Height) || HotelSearchDropdownCard.Height <= 0
            ? SearchDropdownStatusHeight
            : HotelSearchDropdownCard.Height;

        if (!animate || Math.Abs(currentHeight - targetHeight) < 0.5)
        {
            StopDropdownHeightAnimation();
            HotelSearchDropdownCard.Height = targetHeight;
            return;
        }

        _dropdownAnimStartHeight = currentHeight;
        _dropdownAnimTargetHeight = targetHeight;
        _dropdownAnimStartTick = Stopwatch.GetTimestamp();

        if (!_dropdownHeightAnimating)
        {
            _dropdownHeightAnimating = true;
            CompositionTarget.Rendering += OnDropdownHeightRendering;
        }
    }

    private void StopDropdownHeightAnimation()
    {
        if (!_dropdownHeightAnimating) return;
        _dropdownHeightAnimating = false;
        CompositionTarget.Rendering -= OnDropdownHeightRendering;
    }

    private void OnDropdownHeightRendering(object? sender, object e)
    {
        const double durationMs = 240.0;
        double elapsedMs = Stopwatch.GetElapsedTime(_dropdownAnimStartTick).TotalMilliseconds;
        double t = Math.Clamp(elapsedMs / durationMs, 0.0, 1.0);

        // Fluent 减速曲线（ease-out cubic），展开与收缩均顺滑无顿挫。
        double eased = 1.0 - Math.Pow(1.0 - t, 3.0);
        HotelSearchDropdownCard.Height = _dropdownAnimStartHeight + (_dropdownAnimTargetHeight - _dropdownAnimStartHeight) * eased;

        if (t >= 1.0)
            StopDropdownHeightAnimation();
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

    private static bool IsOriginalSourceInsideElementNamed(DependencyObject? source, DependencyObject stopAt, string elementName)
    {
        for (DependencyObject? current = source; current is not null; current = VisualTreeHelper.GetParent(current))
        {
            if (current is FrameworkElement fe && fe.Name == elementName)
                return true;
            if (ReferenceEquals(current, stopAt))
                break;
        }
        return false;
    }

    private static FrameworkElement? FindVisualChildByName(DependencyObject root, string name)
    {
        int count = VisualTreeHelper.GetChildrenCount(root);
        for (int index = 0; index < count; index++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, index);
            if (child is FrameworkElement fe && fe.Name == name) return fe;
            if (FindVisualChildByName(child, name) is FrameworkElement nested) return nested;
        }

        return null;
    }

    private void HotelSearchBox_TextChanged(AutoSuggestBox sender, AutoSuggestBoxTextChangedEventArgs args)
    {
        if (_suppressSearchTextChange) return;
        // 仅响应用户实际输入/清空；代码回填选中酒店名产生的 ProgrammaticChange 不应重新打开或重新搜索。
        if (args.Reason != AutoSuggestionBoxTextChangeReason.UserInput) return;
        if (!sender.IsEnabled) return;

        // 始终禁用原生无动效建议框，统一由自定义弹出面板呈现。
        sender.IsSuggestionListOpen = false;

        string keyword = sender.Text.Trim();
        if (_isComposingSearch)
        {
            EnsureHotelSearchDropdownOpen();
            SetHotelSearchDropdownMode(keyword.Length > 0 ? HotelSearchDropdownMode.Searching : GetIdleDropdownMode());
            return;
        }

        QueueHotelSearch(sender, keyword);
    }

    private void QueueHotelSearch(AutoSuggestBox sender, string keyword, bool immediate = false)
    {
        int version = ++_searchVersion;

        _hotelSearchCts?.Cancel();
        _hotelSearchCts?.Dispose();
        _hotelSearchCts = null;

        EnsureHotelSearchDropdownOpen();

        if (keyword.Length == 0)
        {
            _lastSearchedKeyword = "";
            _currentSearchResults.Clear();
            HotelSearchResultsList.Items.Clear();
            ClearMaskSourcesFor(HotelSearchResultsList);
            SetHotelSearchDropdownMode(GetIdleDropdownMode());
            return;
        }

        // 用户开始输入或继续输入时，立即切回 ProgressRing + “正在搜索…”，并平滑收缩回状态高度。
        SetHotelSearchDropdownMode(HotelSearchDropdownMode.Searching);

        var cts = new CancellationTokenSource();
        _hotelSearchCts = cts;
        _ = SearchHotelsAsync(keyword, version, cts, immediate);
    }

    private async Task SearchHotelsAsync(
        string keyword, int version, CancellationTokenSource cts, bool immediate)
    {
        try
        {
            // 输入防抖：350ms 内继续输入就取消本次请求并保持 ProgressRing 状态。
            if (!immediate)
                await Task.Delay(350, cts.Token);
            if (version != _searchVersion) return;

            IReadOnlyList<HotelSuggestion> results =
                await CtripHotelSearchClient.SearchAsync(keyword, 8, cts.Token);
            if (version != _searchVersion || cts.IsCancellationRequested) return;

            // 输入法组词中继续保持 ProgressRing，等上屏后再搜最新词；面板已关闭时直接忽略。
            if (_isComposingSearch || !_searchDropdownOpen) return;

            _lastSearchedKeyword = keyword;
            _currentSearchResults.Clear();
            _currentSearchResults.AddRange(results);

            HotelSearchResultsList.Items.Clear();
            ClearMaskSourcesFor(HotelSearchResultsList);
            foreach (HotelSuggestion suggestion in results)
                HotelSearchResultsList.Items.Add(CreateHotelSuggestionRow(suggestion));

            if (results.Count > 0)
            {
                HotelSearchResultsList.SelectedIndex = -1;
                SetHotelSearchDropdownMode(HotelSearchDropdownMode.Results);
            }
            else
            {
                SetHotelSearchDropdownMode(HotelSearchDropdownMode.Empty);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex)
        {
            Logger.Warn("Failed to update hotel suggestions", ex);
            if (version == _searchVersion && _searchDropdownOpen)
            {
                _currentSearchResults.Clear();
                HotelSearchResultsList.Items.Clear();
                ClearMaskSourcesFor(HotelSearchResultsList);
                SetHotelSearchDropdownMode(HotelSearchDropdownMode.Empty);
            }
        }
        finally
        {
            if (ReferenceEquals(_hotelSearchCts, cts))
                _hotelSearchCts = null;

            cts.Dispose();
        }
    }

    private ListViewItem CreateHotelSuggestionRow(HotelSuggestion suggestion)
    {
        var row = new Grid { ColumnSpacing = 10, Tag = suggestion };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        FrameworkElement nameHost = CreateFadingHotelNameHost(suggestion.Name, HotelSearchResultsList);
        row.Children.Add(nameHost);

        if (suggestion.CityName.Length > 0)
        {
            var city = new TextBlock
            {
                Text = suggestion.CityName,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Foreground = UiHelpers.GetSecondaryTextBrush(this),
                VerticalAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(city, 1);
            row.Children.Add(city);
        }

        var item = new ListViewItem
        {
            Content = row,
            Tag = suggestion
        };
        AutomationProperties.SetName(item, suggestion.Name);
        return item;
    }

    private void RefreshRecentSearchList(bool force = false)
    {
        IReadOnlyList<HotelSuggestion> recentItems = RecentHotelSearchStore.GetItems();
        string signature = string.Join("\n", recentItems.Select(item => $"{item.HotelId}|{item.Name}|{item.CityName}"));
        if (!force && string.Equals(signature, _recentListSignature, StringComparison.Ordinal) &&
            HotelSearchRecentList.Items.Count == recentItems.Count)
        {
            return;
        }

        _dropdownBuiltTheme = UiHelpers.ResolveEffectiveTheme(this);
        _recentListSignature = signature;
        HotelSearchRecentList.Items.Clear();
        ClearMaskSourcesFor(HotelSearchRecentList);
        foreach (HotelSuggestion suggestion in recentItems)
            HotelSearchRecentList.Items.Add(CreateRecentHotelRow(suggestion));
    }

    private void ClearMaskSourcesFor(object ownerTag)
    {
        for (int i = HotelSearchMaskSourceHost.Children.Count - 1; i >= 0; i--)
        {
            if (HotelSearchMaskSourceHost.Children[i] is FrameworkElement fe && ReferenceEquals(fe.Tag, ownerTag))
                HotelSearchMaskSourceHost.Children.RemoveAt(i);
        }
    }

    private ListViewItem CreateRecentHotelRow(HotelSuggestion suggestion)
    {
        SolidColorBrush secondaryBrush = UiHelpers.GetSecondaryTextBrush(this);

        var row = new Grid { ColumnSpacing = 8, Tag = suggestion };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        row.Children.Add(new FontIcon
        {
            Glyph = "\uE81C",
            FontSize = 12,
            Foreground = secondaryBrush,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 1, 0, 0)
        });

        FrameworkElement nameHost = CreateFadingHotelNameHost(suggestion.Name, HotelSearchRecentList);
        Grid.SetColumn(nameHost, 1);
        row.Children.Add(nameHost);

        if (suggestion.CityName.Length > 0)
        {
            var city = new TextBlock
            {
                Text = suggestion.CityName,
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Foreground = secondaryBrush,
                VerticalAlignment = VerticalAlignment.Center,
                TextLineBounds = TextLineBounds.Tight
            };
            Grid.SetColumn(city, 2);
            row.Children.Add(city);
        }

        var removeBtn = new Button
        {
            Padding = new Thickness(6, 4, 6, 4),
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            VerticalAlignment = VerticalAlignment.Center,
            Content = new FontIcon
            {
                Glyph = "\uE711",
                FontSize = 10,
                Foreground = secondaryBrush
            }
        };
        string removeTip = AppLanguage.Get("Price.RemoveRecentSearch");
        ToolTipService.SetToolTip(removeBtn, removeTip);
        AutomationProperties.SetName(removeBtn, removeTip);
        long hotelId = suggestion.HotelId;
        removeBtn.Click += (_, _) =>
        {
            RecentHotelSearchStore.Remove(hotelId);
            RefreshRecentSearchList();
            if (_searchDropdownOpen && _searchDropdownMode == HotelSearchDropdownMode.Recent)
            {
                SetHotelSearchDropdownMode(
                    HotelSearchRecentList.Items.Count > 0 ? HotelSearchDropdownMode.Recent : HotelSearchDropdownMode.Prompt,
                    animateHeight: true);
                _hotelSearchTextBox?.Focus(FocusState.Programmatic);
            }
        };
        Grid.SetColumn(removeBtn, 3);
        row.Children.Add(removeBtn);

        var item = new ListViewItem
        {
            Content = row,
            Tag = suggestion
        };
        AutomationProperties.SetName(item, suggestion.Name);
        return item;
    }

    /// <summary>创建单行不换行、超出右侧宽度时通过合成遮罩在右侧平滑渐隐消失的酒店名称容器。</summary>
    private FrameworkElement CreateFadingHotelNameHost(string hotelName, object ownerTag)
    {
        Windows.UI.Color primaryColor = UiHelpers.GetPrimaryTextColor(this);
        var textBrush = new SolidColorBrush(primaryColor);
        var nameText = new TextBlock
        {
            Text = hotelName,
            Style = (Style)Application.Current.Resources["BodyTextBlockStyle"],
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.None,
            Foreground = textBrush
        };
        nameText.Measure(new Windows.Foundation.Size(double.PositiveInfinity, double.PositiveInfinity));
        double fullWidth = Math.Ceiling(nameText.DesiredSize.Width);
        double lineHeight = Math.Max(20.0, Math.Ceiling(nameText.DesiredSize.Height) + 2.0);
        nameText.Width = Math.Max(1.0, fullWidth);

        var directSlot = new Canvas
        {
            Height = lineHeight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        Canvas.SetLeft(nameText, 0);
        Canvas.SetTop(nameText, 0);
        directSlot.Children.Add(nameText);

        var spriteHost = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            IsHitTestVisible = false
        };

        var host = new Grid
        {
            MinWidth = 0,
            Height = lineHeight,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Center
        };
        host.Children.Add(directSlot);
        host.Children.Add(spriteHost);

        Grid? offscreenTextHost = null;
        SolidColorBrush? offscreenBrush = null;
        double lastAvailWidth = 0;

        void DetachOffscreenHost()
        {
            if (offscreenTextHost is not null)
            {
                HotelSearchMaskSourceHost.Children.Remove(offscreenTextHost);
                offscreenTextHost = null;
                offscreenBrush = null;
            }
        }

        void UpdateFadeAndClip(double availWidth)
        {
            if (availWidth <= 1) return;
            lastAvailWidth = availWidth;

            Windows.UI.Color textColor = UiHelpers.GetPrimaryTextColor(this);
            textBrush.Color = textColor;

            if (fullWidth <= availWidth + 0.5)
            {
                ElementCompositionPreview.SetElementChildVisual(spriteHost, null);
                DetachOffscreenHost();
                directSlot.Clip = new RectangleGeometry
                {
                    Rect = new Windows.Foundation.Rect(0, 0, availWidth, lineHeight)
                };
                directSlot.Visibility = Visibility.Visible;
                return;
            }

            // 超出宽度时改为由背景底色下方未裁剪的合成源层渲染单行文字，避免 DirectWrite 跨字形段重置渐变的缺陷
            directSlot.Visibility = Visibility.Collapsed;
            if (offscreenTextHost is null)
            {
                offscreenBrush = new SolidColorBrush(textColor);
                var offscreenText = new TextBlock
                {
                    Text = hotelName,
                    Style = (Style)Application.Current.Resources["BodyTextBlockStyle"],
                    TextWrapping = TextWrapping.NoWrap,
                    TextTrimming = TextTrimming.None,
                    Width = Math.Max(1.0, fullWidth),
                    Foreground = offscreenBrush
                };
                offscreenTextHost = new Grid
                {
                    Width = Math.Max(1.0, fullWidth),
                    Height = lineHeight,
                    Tag = ownerTag,
                    IsHitTestVisible = false
                };
                offscreenTextHost.Children.Add(offscreenText);
                Canvas.SetLeft(offscreenTextHost, 0);
                Canvas.SetTop(offscreenTextHost, 0);
            }
            else if (offscreenBrush is not null)
            {
                offscreenBrush.Color = textColor;
            }

            if (!HotelSearchMaskSourceHost.Children.Contains(offscreenTextHost))
                HotelSearchMaskSourceHost.Children.Add(offscreenTextHost);

            Visual hostVisual = ElementCompositionPreview.GetElementVisual(spriteHost);
            Compositor compositor = hostVisual.Compositor;
            float w = (float)availWidth;
            float h = (float)lineHeight;

            CompositionVisualSurface surface = compositor.CreateVisualSurface();
            surface.SourceVisual = ElementCompositionPreview.GetElementVisual(offscreenTextHost);
            surface.SourceOffset = Vector2.Zero;
            surface.SourceSize = new Vector2(w, h);

            CompositionSurfaceBrush contentBrush = compositor.CreateSurfaceBrush(surface);
            contentBrush.Stretch = CompositionStretch.Fill;

            float fadeSpan = MathF.Min(34f, w * 0.35f);
            float fadeStart = Math.Clamp((w - fadeSpan) / w, 0f, 1f);
            CompositionLinearGradientBrush alphaMask = compositor.CreateLinearGradientBrush();
            alphaMask.MappingMode = CompositionMappingMode.Relative;
            alphaMask.StartPoint = new Vector2(0f, 0.5f);
            alphaMask.EndPoint = new Vector2(1f, 0.5f);
            alphaMask.ColorStops.Add(compositor.CreateColorGradientStop(0f, Microsoft.UI.Colors.White));
            alphaMask.ColorStops.Add(compositor.CreateColorGradientStop(fadeStart, Microsoft.UI.Colors.White));
            alphaMask.ColorStops.Add(compositor.CreateColorGradientStop(1f, Microsoft.UI.Colors.Transparent));

            CompositionMaskBrush maskBrush = compositor.CreateMaskBrush();
            maskBrush.Source = contentBrush;
            maskBrush.Mask = alphaMask;

            SpriteVisual sprite = compositor.CreateSpriteVisual();
            sprite.Size = new Vector2(w, h);
            sprite.Brush = maskBrush;

            ElementCompositionPreview.SetElementChildVisual(spriteHost, sprite);
        }

        host.SizeChanged += (_, e) => UpdateFadeAndClip(e.NewSize.Width);
        host.Loaded += (_, _) => UpdateFadeAndClip(host.ActualWidth > 1 ? host.ActualWidth : lastAvailWidth);
        return host;
    }

    private void HotelSearchRecentClearButton_Click(object sender, RoutedEventArgs e)
    {
        RecentHotelSearchStore.Clear();
        RefreshRecentSearchList();
        if (_searchDropdownOpen && _searchDropdownMode == HotelSearchDropdownMode.Recent)
        {
            SetHotelSearchDropdownMode(HotelSearchDropdownMode.Prompt, animateHeight: true);
            _hotelSearchTextBox?.Focus(FocusState.Programmatic);
        }
    }

    private void HotelSearchResultsList_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is FrameworkElement { Tag: HotelSuggestion suggestion })
            ApplySelectedHotelSuggestion(suggestion);
        else if (e.ClickedItem is HotelSuggestion direct)
            ApplySelectedHotelSuggestion(direct);
    }

    private void ApplySelectedHotelSuggestion(HotelSuggestion suggestion)
    {
        RecentHotelSearchStore.Add(suggestion);
        RefreshRecentSearchList();

        SetHotelSearchBoxTextSilently(suggestion.Name);

        HotelIdBox.Text = suggestion.HotelId.ToString(CultureInfo.InvariantCulture);

        // 记下选中的酒店名称，加入监控时写进记录，推送通知里就能显示具体酒店名。
        _selectedHotelId = suggestion.HotelId.ToString(CultureInfo.InvariantCulture);
        _selectedHotelName = suggestion.Name;

        CloseHotelSearchDropdown();

        // 选中搜索结果后按当前已选（或默认今天/明天）日期自动拉取房型数据。
        if (CtripSession.IsSignedIn)
            _ = FetchRoomsAsync();
    }

    private void SetHotelSearchBoxTextSilently(string hotelName)
    {
        _searchVersion++;
        _hotelSearchCts?.Cancel();
        _hotelSearchCts?.Dispose();
        _hotelSearchCts = null;

        _lastSearchedKeyword = hotelName.Trim();
        _suppressFocusReopenUntilTick = Environment.TickCount64 + 350;
        _suppressSearchTextChange = true;
        HotelSearchBox.Text = hotelName;
        // AutoSuggestBox.TextChanged 在部分情况下会延迟到下一拍触发，推迟一拍解除抑制确保不会误触发重新搜索。
        DispatcherQueue.TryEnqueue(() => _suppressSearchTextChange = false);
    }

    private static string? TryGetLocalHotelName(string hotelId)
    {
        if (long.TryParse(hotelId, NumberStyles.None, CultureInfo.InvariantCulture, out long numericId))
        {
            foreach (HotelSuggestion item in RecentHotelSearchStore.GetItems())
            {
                if (item.HotelId == numericId && !string.IsNullOrWhiteSpace(item.Name))
                    return item.Name.Trim();
            }
        }

        foreach (WatchedRoomRecord room in WatchedRoomStore.Rooms)
        {
            if (string.Equals(room.HotelId, hotelId, StringComparison.Ordinal) &&
                !string.IsNullOrWhiteSpace(room.HotelName))
            {
                return room.HotelName.Trim();
            }
        }

        return null;
    }

    private void ApplyResolvedHotelName(string hotelId, string hotelName)
    {
        string trimmed = hotelName.Trim();
        if (trimmed.Length == 0) return;

        _selectedHotelId = hotelId;
        _selectedHotelName = trimmed;

        bool canUpdateSearchBox = HotelSearchBox.FocusState == FocusState.Unfocused ||
                                  string.IsNullOrWhiteSpace(HotelSearchBox.Text);
        if (canUpdateSearchBox && !string.Equals(HotelSearchBox.Text.Trim(), trimmed, StringComparison.Ordinal))
            SetHotelSearchBoxTextSilently(trimmed);
    }

    private void HotelIdBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateFetchButtonState();

    private void HotelIdBox_PreviewKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;

        e.Handled = true;
        if (!CtripSession.IsSignedIn || !FetchButton.IsEnabled) return;

        _ = FetchRoomsAsync();
    }

    /// <summary>
    /// 把选中房型的预期价格显示到 NumberBox；从未设置过时用“当前价格 - 10”作为初始值并写盘。
    /// </summary>
    private void RefreshExpectedPriceForSelection()
    {
        if (WatchedRoomsList.SelectedItem is not ListViewItem { Tag: WatchedRoomRecord record } ||
            record.IsAvailabilityAlert)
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
            UpdateWatchedRoomVisual(record);
        }

        _updatingExpectedPrice = true;
        ExpectedPriceBox.Value = record.ExpectedPrice;
        _updatingExpectedPrice = false;
    }

    private void ExpectedPriceBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (_updatingExpectedPrice) return;
        if (WatchedRoomsList.SelectedItem is not ListViewItem { Tag: WatchedRoomRecord record }) return;
        if (record.IsAvailabilityAlert || double.IsNaN(args.NewValue)) return;

        double value = Math.Max(0, args.NewValue);
        if (Math.Abs(value - record.ExpectedPrice) < 0.0001) return;

        record.ExpectedPrice = value;

        // 预期价被修改后重新允许提醒：同一价格此前推送过，也要按新的预期价再推一次。
        record.LastNotifiedPrice = 0;
        WatchedRoomStore.Save();
        UpdateWatchedRoomVisual(record);
        RoomPriceChart.SetTargetPrice(value);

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
        if (!WatchedRoomStore.Contains(record)) return;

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

    [GeneratedRegex(@"^\d*(\.\d{0,2})?$")]
    private static partial Regex IntervalInputRegex();

    private void IntervalBox_BeforeTextChanging(Microsoft.UI.Xaml.Controls.TextBox sender, TextBoxBeforeTextChangingEventArgs args)
    {
        // 允许空值、整数、最多两位小数（例如 10 / 0.5 / 2.25）。
        args.Cancel = !IntervalInputRegex().IsMatch(args.NewText);
    }

    private TeachingTip EnsureIntervalRiskTip()
    {
        if (!_intervalRiskTipLoaded)
        {
            _ = FindName(nameof(IntervalRiskTip));
            _intervalRiskTipLoaded = true;
            IntervalRiskTip.Target = IntervalBox;
        }
        ApplyIntervalRiskTipLanguage();
        return IntervalRiskTip;
    }

    private void ApplyIntervalRiskTipLanguage()
    {
        IntervalRiskTip.Title = AppLanguage.Get("IntervalRiskTip.Title");
        IntervalRiskTip.Subtitle = AppLanguage.Get("IntervalRiskTip.Subtitle");
        IntervalRiskTip.CloseButtonContent = AppLanguage.Get("IntervalRiskTip.Close");
    }

    private void IntervalBox_GotFocus(object sender, RoutedEventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IntervalBox.FocusState != FocusState.Unfocused)
                EnsureIntervalRiskTip().IsOpen = true;
        });
    }

    private void IntervalBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (TryGetInterval(out double minutes))
            AppSettings.SaveIntervalMinutes(minutes);
    }

    private void IntervalBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (_intervalRiskTipLoaded)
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
        if (!CtripSession.IsSignedIn)
        {
            MonitorCardToggle.IsChecked = MonitorToggle.IsChecked;
            return;
        }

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
        if (enable && !CtripSession.IsSignedIn)
            return;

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
        CancelPendingRefresh();
        WidgetBridge.WriteMonitoring(false);
        _lastWidgetStateStamp = WidgetBridge.GetLastWriteTimeUtc();
        _nextRefreshAt = default;
        _refreshTimer.Stop();
        RefreshCountdownText.Text = string.Empty;
        UpdateRefreshButtonVisualState();
    }

    /// <summary>取消进行中的监控刷新并释放监听资源（关闭监控或退出应用时调用）。</summary>
    public void CancelPendingRefresh(bool disposeWatcher = false)
    {
        try { _monitorRefreshCts?.Cancel(); } catch (ObjectDisposedException) { }

        if (disposeWatcher)
        {
            try { _widgetStateWatcher?.Dispose(); } catch (Exception) { }
            _widgetStateWatcher = null;
        }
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
            UpdateRefreshButtonVisualState();
            return;
        }

        TimeSpan remaining = _nextRefreshAt - DateTimeOffset.Now;
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;

        // 悬停期间后台照常更新倒计时文本，移出鼠标瞬间即可无缝衔接最新秒数。
        RefreshCountdownText.Text = AppLanguage.Format(
            "Price.NextRefresh",
            remaining.TotalHours >= 1
                ? remaining.ToString(@"hh\:mm\:ss")
                : remaining.ToString(@"mm\:ss"));
        UpdateRefreshButtonVisualState();
    }

    /// <summary>控制“倒计时 / 立即刷新”双层元素的平滑上下错位淡入淡出状态，并在刷新中旋转图标。</summary>
    private void UpdateRefreshButtonVisualState()
    {
        bool signedIn = CtripSession.IsSignedIn;
        bool hasRooms = WatchedRoomsList.Items.Count > 0;
        RefreshNowButton.Visibility = (_monitoring || hasRooms) ? Visibility.Visible : Visibility.Collapsed;
        RefreshNowButton.IsEnabled = signedIn && !_refreshing;
        RefreshNowButton.Opacity = signedIn ? 1.0 : 0.42;

        bool showAction = _countdownHovered || _refreshing || !_monitoring;
        if (showAction)
        {
            RefreshCountdownText.Opacity = 0;
            RefreshCountdownText.Translation = new Vector3(0, -6, 0);
            RefreshNowContent.Opacity = 1;
            RefreshNowContent.Translation = Vector3.Zero;
        }
        else
        {
            RefreshCountdownText.Opacity = 1;
            RefreshCountdownText.Translation = Vector3.Zero;
            RefreshNowContent.Opacity = 0;
            RefreshNowContent.Translation = new Vector3(0, 6, 0);
        }

        UiHelpers.SetSpinAnimation(RefreshNowIcon, _refreshing);
    }

    private void RefreshNowButton_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        _countdownHovered = true;
        UpdateRefreshButtonVisualState();
    }

    private void RefreshNowButton_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        _countdownHovered = false;
        UpdateRefreshButtonVisualState();
    }

    /// <summary>点击立即刷新价格，并把倒计时重置为完整的一个检测间隔。</summary>
    private async void RefreshNowButton_Click(object sender, RoutedEventArgs e)
    {
        if (_refreshing || !CtripSession.IsSignedIn) return;

        await RefreshAllWatchedRoomsAsync(isManualRefresh: true);

        if (_monitoring)
        {
            ScheduleNextRefresh();
            UpdateCountdownText();
        }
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
    }

    private sealed record ModeConversionPrompt(WatchedRoomRecord Record, HotelRoom? AvailableOffer);
    private sealed record StayFetchGroup(string HotelId, DateTime CheckIn, DateTime CheckOut, List<WatchedRoomRecord> Records);
    private sealed record StayFetchResult(StayFetchGroup Stay, string? FetchedHotelName, IReadOnlyList<HotelRoom>? Rooms, Exception? Error);

    /// <summary>按“酒店 + 日期”分组并发查询已添加房型，先返回先刷新界面并在本轮结束后批量保存与处理互转弹窗。</summary>
    private async Task RefreshAllWatchedRoomsAsync(bool isManualRefresh = false)
    {
        if (_refreshing) return;
        _refreshing = true;
        UpdateRefreshButtonVisualState();

        if (isManualRefresh)
            _dismissedConversionKeys.Clear();

        _monitorRefreshCts?.Cancel();
        _monitorRefreshCts?.Dispose();
        var cts = new CancellationTokenSource();
        _monitorRefreshCts = cts;
        CancellationToken ct = cts.Token;

        bool anyUpdated = false;
        WatchedRoomRecord? refreshedSelectedRecord = null;
        var conversionPrompts = new List<ModeConversionPrompt>();
        try
        {
            DateTime today = DateTime.Today;

            // 跨日运行或手动刷新前先自动清理入住日期已过期的房型，避免对过期日期继续发请求。
            CleanupExpiredWatchedRooms(today, syncUi: true);

            // 若监控期间本地登录票据已过期，主动弹窗/通知提醒并暂停监控。
            if (!CtripSession.IsSignedIn)
            {
                PriceAlertService.NotifySessionExpired("cticket cookie expired during monitoring");
                if (_monitoring)
                {
                    MonitorToggle.IsChecked = false;
                    ApplyMonitorState(false, showNotification: false);
                }
                return;
            }

            DateTime pickerIn = CheckInPicker.Date?.Date ?? today;
            DateTime pickerOut = CheckOutPicker.Date?.Date ?? pickerIn.AddDays(1);
            if (pickerOut <= pickerIn) pickerOut = pickerIn.AddDays(1);

            WatchedRoomRecord? currentSelected = (WatchedRoomsList.SelectedItem as ListViewItem)?.Tag as WatchedRoomRecord;

            // 每个房型可能对应不同的入住/退房日期，按“酒店 + 日期”分组并发查询；当前选中房型所在分组优先发包。
            List<StayFetchGroup> stayGroups = WatchedRoomStore.Rooms
                .Where(record => record.HotelId.Length > 0)
                .Select(record =>
                {
                    DateTime stayIn = ParseStayDate(record.CheckIn) ?? pickerIn;
                    DateTime stayOut = ParseStayDate(record.CheckOut) ?? pickerOut;
                    if (stayOut <= stayIn) stayOut = stayIn.AddDays(1);
                    return new { Record = record, StayIn = stayIn, StayOut = stayOut };
                })
                .GroupBy(item => (item.Record.HotelId, item.StayIn, item.StayOut))
                .Select(g => new StayFetchGroup(
                    g.Key.HotelId,
                    g.Key.StayIn,
                    g.Key.StayOut,
                    g.Select(item => item.Record).ToList()))
                .OrderByDescending(group => currentSelected is not null && group.Records.Contains(currentSelected))
                .ToList();

            if (stayGroups.Count == 0)
                return;

            int succeededGroups = 0;
            bool anyAuthFailure = false;
            int maxConcurrency = ProxyPool.Enabled
                ? Math.Clamp(ProxyPool.AvailableNodes().Count, 2, 4)
                : 3;

            var inFlight = new List<Task<StayFetchResult>>(Math.Min(maxConcurrency, stayGroups.Count));
            int nextIndex = 0;
            while (nextIndex < stayGroups.Count && inFlight.Count < maxConcurrency)
                inFlight.Add(FetchStayGroupAsync(stayGroups[nextIndex++], ct));

            while (inFlight.Count > 0)
            {
                Task<StayFetchResult> finished = await Task.WhenAny(inFlight);
                inFlight.Remove(finished);
                ct.ThrowIfCancellationRequested();

                if (nextIndex < stayGroups.Count)
                    inFlight.Add(FetchStayGroupAsync(stayGroups[nextIndex++], ct));

                StayFetchResult result = await finished;
                if (result.Error is OperationCanceledException && ct.IsCancellationRequested)
                    throw result.Error;

                if (result.Error is Exception ex)
                {
                    if (PriceAlertService.IsSessionExpiredException(ex))
                        anyAuthFailure = true;
                    Logger.Warn($"Price monitor refresh failed for hotelId={result.Stay.HotelId}", ex);
                    continue;
                }

                if (result.Rooms is not { } rooms)
                    continue;

                succeededGroups++;
                if (ApplyRefreshedRoomsForGroup(result.Stay, result.FetchedHotelName, rooms, isManualRefresh, conversionPrompts))
                    anyUpdated = true;

                if (WatchedRoomsList.SelectedItem is ListViewItem { Tag: WatchedRoomRecord selectedNow } &&
                    result.Stay.Records.Contains(selectedNow))
                {
                    RefreshChartForSelection();
                    refreshedSelectedRecord = selectedNow;
                }
            }

            if (anyAuthFailure && succeededGroups == 0)
            {
                await VerifySessionStillValidAsync(ct);
            }
        }
        catch (OperationCanceledException)
        {
            // 监控已关闭或退出时正常取消。
        }
        catch (Exception ex)
        {
            Logger.Error("Price monitor refresh failed", ex);
        }
        finally
        {
            if (anyUpdated)
                WatchedRoomStore.Save();

            // 若当前选中项未在流式刷新过程中重绘过，补一次重绘并归位到最新 8 个点。
            WatchedRoomRecord? finalSelected = (WatchedRoomsList.SelectedItem as ListViewItem)?.Tag as WatchedRoomRecord;
            if (finalSelected is null || !ReferenceEquals(finalSelected, refreshedSelectedRecord))
                RefreshChartForSelection();

            if (ReferenceEquals(_monitorRefreshCts, cts))
                _monitorRefreshCts = null;
            cts.Dispose();
            _refreshing = false;
            UpdateRefreshButtonVisualState();

            if (conversionPrompts.Count > 0)
            {
                foreach (ModeConversionPrompt prompt in conversionPrompts)
                    _pendingConversionKeys.Add(prompt.Record.Key);
                _ = PromptModeConversionsAsync(conversionPrompts);
            }
        }
    }

    private static async Task<StayFetchResult> FetchStayGroupAsync(StayFetchGroup stay, CancellationToken ct)
    {
        try
        {
            bool needHotelName = stay.Records.Any(record => record.HotelName.Length == 0);
            Task<string>? nameTask = needHotelName
                ? CtripHotelRoomClient.GetHotelNameAsync(stay.HotelId, ct)
                : null;
            Task<IReadOnlyList<HotelRoom>> roomsTask = CtripHotelRoomClient.GetRoomsAsync(
                stay.HotelId, stay.CheckIn, stay.CheckOut, ct, includeImages: false);

            if (nameTask is not null)
            {
                await Task.WhenAll(nameTask, roomsTask).ConfigureAwait(false);
                return new StayFetchResult(stay, await nameTask.ConfigureAwait(false), await roomsTask.ConfigureAwait(false), Error: null);
            }

            IReadOnlyList<HotelRoom> rooms = await roomsTask.ConfigureAwait(false);
            return new StayFetchResult(stay, FetchedHotelName: null, rooms, Error: null);
        }
        catch (Exception ex)
        {
            return new StayFetchResult(stay, FetchedHotelName: null, Rooms: null, ex);
        }
    }

    private bool ApplyRefreshedRoomsForGroup(
        StayFetchGroup stay,
        string? fetchedHotelName,
        IReadOnlyList<HotelRoom> rooms,
        bool isManualRefresh,
        List<ModeConversionPrompt> conversionPrompts)
    {
        bool anyUpdated = false;
        if (!string.IsNullOrEmpty(fetchedHotelName))
        {
            foreach (WatchedRoomRecord record in stay.Records)
            {
                if (record.HotelName.Length == 0)
                {
                    record.HotelName = fetchedHotelName;
                    anyUpdated = true;
                }
            }
        }

        foreach (WatchedRoomRecord record in stay.Records)
        {
            if (record.IsAvailabilityAlert)
            {
                // 有房提醒：只关注同房型是否至少出现一个可订方案（!IsSoldOut），出现多个时取最低价。
                HotelRoom? availableOffer = rooms
                    .Where(room => !room.IsSoldOut && IsMatchingRoomName(room.Name, record.Name))
                    .OrderBy(room =>
                    {
                        double p = WatchedRoomStore.ParsePrice(room.Price);
                        return p > 0 ? p : double.MaxValue;
                    })
                    .FirstOrDefault();

                bool isAvailable = availableOffer is not null;
                string priceText = availableOffer?.Price ?? "";
                bool pushed = false;

                if (isAvailable)
                {
                    pushed = PriceAlertService.TryNotifyAvailability(record, priceText);
                    if ((isManualRefresh || !_dismissedConversionKeys.Contains(record.Key)) &&
                        !_pendingConversionKeys.Contains(record.Key))
                    {
                        conversionPrompts.Add(new ModeConversionPrompt(record, availableOffer));
                    }
                }
                else
                {
                    // 再次售空后复位，下次重新放房仍可触发一次有房提醒及互转询问。
                    record.LastNotifiedPrice = 0;
                    _dismissedConversionKeys.Remove(record.Key);
                }

                PriceSample? availSample = AppSettings.RecordHistory
                    ? WatchedRoomStore.AddAvailabilitySample(record, isAvailable, priceText, DateTimeOffset.Now)
                    : null;
                if (!AppSettings.RecordHistory)
                    record.Price = isAvailable ? priceText : "";

                if (pushed && availSample is not null)
                    availSample.Pushed = true;

                UpdateWatchedRoomVisual(record);
                anyUpdated = true;
                continue;
            }

            if (rooms.Count == 0)
            {
                if (record.Price.Length == 0)
                    UpdateWatchedRoomVisual(record);
                continue;
            }

            // 价格监控只匹配可预订方案，避免售空方案的参考价触发误降价提醒。
            HotelRoom? match = rooms.FirstOrDefault(room => !room.IsSoldOut && room.Name == record.Name && room.Details == record.Details)
                               ?? rooms.FirstOrDefault(room => !room.IsSoldOut && room.Name == record.Name)
                               ?? rooms.FirstOrDefault(room => !room.IsSoldOut && IsMatchingRoomName(room.Name, record.Name));

            if (match is null)
            {
                // 原价格监控房型当前已无任何可订方案：置空当前价格，并在本轮结束后弹窗询问转为有房提醒或移除。
                if (record.Price.Length > 0)
                {
                    record.Price = "";
                    anyUpdated = true;
                }
                UpdateWatchedRoomVisual(record);

                if ((isManualRefresh || !_dismissedConversionKeys.Contains(record.Key)) &&
                    !_pendingConversionKeys.Contains(record.Key))
                {
                    conversionPrompts.Add(new ModeConversionPrompt(record, AvailableOffer: null));
                }
                continue;
            }

            _dismissedConversionKeys.Remove(record.Key);

            // 旧记录没有入住日期时，把本次实际查询用的日期补回去。
            if (record.CheckIn.Length == 0)
                record.CheckIn = stay.CheckIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            if (record.CheckOut.Length == 0)
                record.CheckOut = stay.CheckOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            // 降价历史独立记录：只要这次价格比上次低，就保存一条，和采样历史分开。
            double previousPrice = WatchedRoomStore.ParsePrice(record.Price);
            if (previousPrice <= 0 && record.Samples.Count > 0)
                previousPrice = record.Samples[^1].Price;
            double newPrice = WatchedRoomStore.ParsePrice(match.Price);

            // 先判断这次是否真的触发了推送，再决定降价历史的“是否推送”状态。
            bool pricePushed = PriceAlertService.TryNotify(record, match.Price);

            if (previousPrice > 0 && newPrice > 0 && newPrice < previousPrice)
            {
                PriceDropStore.Add(new PriceDropRecord
                {
                    HotelId = record.HotelId,
                    HotelName = record.HotelName,
                    RoomName = record.Name,
                    CheckIn = record.CheckIn,
                    CheckOut = record.CheckOut,
                    OldPrice = previousPrice,
                    NewPrice = newPrice,
                    Pushed = pricePushed,
                    Timestamp = DateTimeOffset.Now
                });
            }

            PriceSample? sample = null;
            if (AppSettings.RecordHistory)
                sample = WatchedRoomStore.AddSample(record, match.Price, DateTimeOffset.Now);
            else
                record.Price = match.Price;

            UpdateWatchedRoomVisual(record);

            if (pricePushed && sample is not null)
                sample.Pushed = true;

            anyUpdated = true;
        }

        return anyUpdated;
    }

    private async Task PromptModeConversionsAsync(List<ModeConversionPrompt> prompts)
    {
        MainWindow? mainWindow = Application.Current is App app ? app.MainWindow as MainWindow : null;
        if (mainWindow is null)
        {
            foreach (ModeConversionPrompt prompt in prompts)
                _pendingConversionKeys.Remove(prompt.Record.Key);
            return;
        }

        foreach (ModeConversionPrompt prompt in prompts)
        {
            try
            {
                WatchedRoomRecord record = prompt.Record;
                bool isAvailToPrice = prompt.AvailableOffer is not null;
                if (!WatchedRoomStore.Contains(record) || record.IsAvailabilityAlert != isAvailToPrice)
                    continue;

                await mainWindow.RunSerializedDialogAsync(async root =>
                {
                    if (!WatchedRoomStore.Contains(record) || record.IsAvailabilityAlert != isAvailToPrice)
                        return;

                    string hotelDisplay = record.HotelName.Length > 0
                        ? record.HotelName
                        : AppLanguage.Format("Push.AlertHotelFallback", record.HotelId);
                    string stayDisplay = FormatStay(record.CheckIn, record.CheckOut);
                    if (stayDisplay.Length == 0)
                        stayDisplay = AppLanguage.Get("Common.NotSet");
                    string roomDisplay = record.Name.Length > 0 ? record.Name : AppLanguage.Get("Price.UnknownRoom");

                    var contentPanel = new StackPanel { Spacing = 8, MaxWidth = 420 };
                    string titleKey;
                    string primaryKey;

                    if (prompt.AvailableOffer is { } offer)
                    {
                        string priceDisplay = string.IsNullOrWhiteSpace(offer.Price)
                            ? AppLanguage.Get("Price.PriceUnavailable")
                            : offer.Price.Trim();
                        titleKey = "Price.ConvertToPriceTitle";
                        primaryKey = "Price.ConvertToPricePrimary";
                        contentPanel.Children.Add(new TextBlock
                        {
                            Text = AppLanguage.Format("Price.ConvertToPriceMessage", hotelDisplay, roomDisplay, stayDisplay, priceDisplay),
                            TextWrapping = TextWrapping.Wrap
                        });
                        if (!string.IsNullOrWhiteSpace(offer.Details))
                        {
                            contentPanel.Children.Add(new TextBlock
                            {
                                Text = AppLanguage.Format("Price.ConvertToPriceOfferLabel", offer.Details),
                                TextWrapping = TextWrapping.Wrap,
                                Opacity = 0.72
                            });
                        }
                    }
                    else
                    {
                        titleKey = "Price.ConvertToAvailabilityTitle";
                        primaryKey = "Price.ConvertToAvailabilityPrimary";
                        contentPanel.Children.Add(new TextBlock
                        {
                            Text = AppLanguage.Format("Price.ConvertToAvailabilityMessage", hotelDisplay, roomDisplay, stayDisplay),
                            TextWrapping = TextWrapping.Wrap
                        });
                    }

                    var dialog = new ContentDialog
                    {
                        XamlRoot = root,
                        Title = AppLanguage.Get(titleKey),
                        Content = contentPanel,
                        PrimaryButtonText = AppLanguage.Get(primaryKey),
                        SecondaryButtonText = AppLanguage.Get("Price.ConvertDialogRemove"),
                        CloseButtonText = AppLanguage.Get("Price.ConvertDialogKeep"),
                        DefaultButton = ContentDialogButton.Primary
                    };

                    ContentDialogResult result = await UiHelpers.ShowAnimatedDialogAsync(dialog, closeOnMouseBack: true);
                    if (!WatchedRoomStore.Contains(record) || record.IsAvailabilityAlert != isAvailToPrice)
                        return;

                    if (result == ContentDialogResult.Primary)
                    {
                        if (prompt.AvailableOffer is { } matchedOffer)
                            ConvertWatchedRoomToPriceMonitor(record, matchedOffer);
                        else
                            ConvertWatchedRoomToAvailabilityAlert(record);
                    }
                    else if (result == ContentDialogResult.Secondary)
                    {
                        RemoveWatchedRoomRecord(record);
                    }
                    else
                    {
                        _dismissedConversionKeys.Add(record.Key);
                    }
                });
            }
            finally
            {
                _pendingConversionKeys.Remove(prompt.Record.Key);
            }
        }
    }

    /// <summary>监控整轮出现鉴权异常时，主动向账号资料接口校验一次，确认失效则触发登录过期提醒。</summary>
    private static async Task VerifySessionStillValidAsync(CancellationToken ct)
    {
        try
        {
            CtripUserProfile? profile = await CtripProfileClient.GetProfileAsync(ct);
            if (profile is null)
                PriceAlertService.NotifySessionExpired("monitoring auth probe returned empty profile");
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (PriceAlertService.IsSessionExpiredException(ex))
        {
            PriceAlertService.NotifySessionExpired(ex.Message);
        }
        catch (Exception)
        {
            // 网络波动等非鉴权错误不误报登录过期。
        }
    }

    private static bool IsMatchingRoomName(string candidate, string target) =>
        string.Equals(candidate, target, StringComparison.Ordinal) ||
        (target.Length > 0 && (candidate.Contains(target, StringComparison.Ordinal) ||
                            target.Contains(candidate, StringComparison.Ordinal)));

    private void RefreshChartForSelection()
    {
        // 没选中时自动选第一条，保证开启监控后图表能立刻出数据。
        if (WatchedRoomsList.SelectedItem is null && WatchedRoomsList.Items.Count > 0)
            WatchedRoomsList.SelectedIndex = 0;

        if (WatchedRoomsList.SelectedItem is ListViewItem { Tag: WatchedRoomRecord record })
            RoomPriceChart.SetData(WatchedRoomStore.GetSamplesSnapshot(record), record.ExpectedPrice, record.Key, record.IsAvailabilityAlert);
    }

    /// <summary>未登录或“已添加的房型”为空时禁用监控开关；条件不再满足时自动关闭并移除角标。</summary>
    private void UpdateMonitorToggleState()
    {
        bool canMonitor = CtripSession.IsSignedIn && WatchedRoomsList.Items.Count > 0;
        MonitorToggle.IsEnabled = canMonitor;
        MonitorCardToggle.IsEnabled = canMonitor;   // 设置卡片里的开关同样要求已登录且先有房型

        if (canMonitor || MonitorToggle.IsChecked != true) return;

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
        {
            _suppressDateAutoFetch = true;
            try
            {
                CheckOutPicker.Date = new DateTimeOffset(checkIn.AddDays(1));
            }
            finally
            {
                _suppressDateAutoFetch = false;
            }
        }

        if (!_suppressDateAutoFetch && args.NewDate is not null)
            TryAutoFetchForDateChange();
    }

    private void CheckOutPicker_DateChanged(CalendarDatePicker sender, CalendarDatePickerDateChangedEventArgs args)
    {
        if (!_suppressDateAutoFetch && args.NewDate is not null)
            TryAutoFetchForDateChange();
    }

    /// <summary>用户修改入住/离店日期后，若当前已填有效酒店 ID 且已登录，则自动重新拉取该日期房型数据。</summary>
    private void TryAutoFetchForDateChange()
    {
        if (!IsLoaded || !CtripSession.IsSignedIn) return;

        string hotelId = HotelIdBox.Text.Trim();
        if (!UiHelpers.IsDigitsOnly(hotelId)) return;

        DateTime today = DateTime.Today;
        DateTime checkIn = CheckInPicker.Date?.Date ?? today;
        DateTime checkOut = CheckOutPicker.Date?.Date ?? checkIn.AddDays(1);
        if (checkIn < today || (checkOut - checkIn).Days < 1) return;

        if (_queriedHotelId == hotelId && _queriedCheckIn == checkIn && _queriedCheckOut == checkOut && _rooms.Count > 0)
            return;

        _ = FetchRoomsAsync();
    }

    private void FetchButton_Click(object sender, RoutedEventArgs e) => _ = FetchRoomsAsync();

    private async Task FetchRoomsAsync()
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

        bool hasExistingCards = RoomCardsHost.Children.Count > 0;
        _fetchingRooms = true;
        _exitingRoomCards = hasExistingCards;
        UpdateFetchButtonState();

        if (!hasExistingCards)
        {
            _rooms.Clear();
            RebuildRoomCards();
            SetStatus("Price.Loading");
        }

        string? knownName = string.Equals(_selectedHotelId, hotelId, StringComparison.Ordinal) &&
                            !string.IsNullOrWhiteSpace(_selectedHotelName)
            ? _selectedHotelName
            : TryGetLocalHotelName(hotelId);
        Task<string>? hotelNameTask = null;
        if (!string.IsNullOrWhiteSpace(knownName))
            ApplyResolvedHotelName(hotelId, knownName);
        else
            hotelNameTask = CtripHotelRoomClient.GetHotelNameAsync(hotelId, currentRequest.Token);

        try
        {
            Task<IReadOnlyList<HotelRoom>> roomsTask = CtripHotelRoomClient.GetRoomsAsync(hotelId, checkIn, checkOut, currentRequest.Token);
            _ = roomsTask.ContinueWith(static t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously);

            if (hasExistingCards)
            {
                RoomCardsHost.IsHitTestVisible = false;
                UpdateRoomAreaState();

                await UiHelpers.PlayStaggeredVerticalExitAsync(RoomCardsHost, RoomScrollViewer, currentRequest.Token);
                if (version != _queryVersion) return;

                _exitingRoomCards = false;
                RoomCardsHost.IsHitTestVisible = true;
                _rooms.Clear();
                RebuildRoomCards();

                if (!roomsTask.IsCompleted)
                    SetStatus("Price.Loading");
            }

            IReadOnlyList<HotelRoom> rooms = await roomsTask;
            if (version != _queryVersion) return;

            _queriedHotelId = hotelId;
            _queriedCheckIn = checkIn;
            _queriedCheckOut = checkOut;
            _rooms = new List<HotelRoom>(rooms);
            RebuildRoomCards();

            int roomTypeCount = _rooms
                .Select(room => string.IsNullOrWhiteSpace(room.Name) ? AppLanguage.Get("Price.UnknownRoom") : room.Name)
                .Distinct(StringComparer.Ordinal)
                .Count();
            SetStatus(roomTypeCount > 0 ? "Price.ResultsCount" : "Price.NoResults", roomTypeCount > 0 ? roomTypeCount : null);
            _fetchingRooms = false;
            UpdateFetchButtonState();
            UpdateStatusText();

            if (hotelNameTask is not null)
            {
                try
                {
                    string resolvedName = await hotelNameTask;
                    if (version == _queryVersion &&
                        string.Equals(HotelIdBox.Text.Trim(), hotelId, StringComparison.Ordinal) &&
                        !string.IsNullOrWhiteSpace(resolvedName))
                    {
                        ApplyResolvedHotelName(hotelId, resolvedName);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (Exception)
                {
                    // 解析酒店名称失败不影响已获取的房型结果展示。
                }
            }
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
                _exitingRoomCards = false;
                RoomCardsHost.IsHitTestVisible = true;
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

        string hotelId = _queriedHotelId.Length > 0 ? _queriedHotelId : HotelIdBox.Text.Trim();
        (DateTime checkIn, DateTime checkOut) = GetEffectiveQueriedStay();
        string checkInText = checkIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string checkOutText = checkOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        _groupItems = _rooms
            .GroupBy(room => string.IsNullOrWhiteSpace(room.Name) ? AppLanguage.Get("Price.UnknownRoom") : room.Name,
                     StringComparer.Ordinal)
            .Select(group =>
            {
                List<RoomOfferItem> offers = group
                    .Select(room =>
                    {
                        var offer = new RoomOfferItem(room, hotelId, checkInText, checkOutText);
                        offer.SetWatched(_watchedRoomKeys.Contains(offer.Key));
                        return offer;
                    })
                    .OrderBy(offer => offer.IsSoldOut ? 1 : 0)
                    .ThenBy(offer =>
                    {
                        double price = WatchedRoomStore.ParsePrice(offer.Room.Price);
                        return price > 0 ? price : double.MaxValue;
                    })
                    .ToList();

                string availabilityKey = WatchedRoomStore.AvailabilityRoomKey(hotelId, checkInText, checkOutText, group.Key);
                var groupItem = new RoomGroupItem(group.Key, offers, availabilityKey);
                groupItem.SetAvailabilityWatched(_watchedRoomKeys.Contains(availabilityKey));
                return groupItem;
            })
            .OrderBy(group => group.IsSoldOut ? 1 : 0)
            .ToList();

        DistributeCards();
        StartPriorityRoomImageLoading(_groupItems);
    }

    /// <summary>
    /// 两阶段优先加载图片：先等待所有房型的首图全部显示（带超时兜底），
    /// 再按轮询顺序逐张补齐各房型的其余轮播图，避免后端图抢占带宽导致首图白屏。
    /// </summary>
    private void StartPriorityRoomImageLoading(IReadOnlyList<RoomGroupItem> groups)
    {
        _roomImageLoadCts?.Cancel();
        _roomImageLoadCts?.Dispose();
        _roomImageLoadCts = null;

        if (groups.Count == 0) return;

        var cts = new CancellationTokenSource();
        _roomImageLoadCts = cts;
        _ = LoadRoomImagesPriorityAsync(groups, cts.Token);
    }

    private async Task LoadRoomImagesPriorityAsync(IReadOnlyList<RoomGroupItem> groups, CancellationToken ct)
    {
        try
        {
            // 阶段 1：等待所有房型首图加载完成（最长等待 2.2 秒，防止个别慢图阻塞后续轮播图）。
            using var firstStageTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            firstStageTimeout.CancelAfter(TimeSpan.FromMilliseconds(2200));
            try
            {
                await Task.WhenAll(groups.Select(group => group.WaitForFirstImageAsync(firstStageTimeout.Token)));
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // 超时后进入阶段 2，继续补齐其余轮播图。
            }

            if (ct.IsCancellationRequested) return;

            // 阶段 2：按轮次（先所有房型的第 2 张，再第 3 张…）错峰补齐其余图片。
            bool anyLoaded;
            do
            {
                anyLoaded = false;
                foreach (RoomGroupItem group in groups)
                {
                    if (ct.IsCancellationRequested) return;
                    if (!group.HasRemainingImages) continue;

                    var tcs = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    if (!DispatcherQueue.TryEnqueue(() => tcs.TrySetResult(group.TryLoadNextImage())))
                        return;

                    if (await tcs.Task)
                    {
                        anyLoaded = true;
                        await Task.Delay(70, ct);
                    }
                }
            }
            while (anyLoaded && !ct.IsCancellationRequested);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private (DateTime CheckIn, DateTime CheckOut) GetEffectiveQueriedStay()
    {
        if (_queriedCheckIn != default && _queriedCheckOut > _queriedCheckIn)
            return (_queriedCheckIn, _queriedCheckOut);

        DateTime today = DateTime.Today;
        DateTime checkIn = CheckInPicker.Date?.Date ?? today;
        DateTime checkOut = CheckOutPicker.Date?.Date ?? checkIn.AddDays(1);
        if (checkOut <= checkIn) checkOut = checkIn.AddDays(1);
        return (checkIn, checkOut);
    }

    /// <summary>每张卡片里“添加”按钮的引用，按方案键索引，便于添加后同步置灰。</summary>
    private readonly Dictionary<string, List<Button>> _offerButtons = new(StringComparer.Ordinal);

    /// <summary>
    /// 一次性生成价格方案行。放在 Loaded 里而不是 ItemsControl，是为了让内容在展开动画前就完成布局，
    /// 避免动画先用空高度展开、随后才补上内容的闪烁。
    /// </summary>
    private void RoomCardImage_Loaded(object sender, RoutedEventArgs e)
    {
        // 已解码/命中缓存的图直接显示，避免二次淡入闪烁；未就绪的图等待 ImageOpened 后平滑淡入。
        if (sender is Image { Source: BitmapImage { PixelWidth: > 0 } } image)
            image.Opacity = 1;
    }

    private void RoomCardImage_ImageOpened(object sender, RoutedEventArgs e)
    {
        if (sender is Image image)
            image.Opacity = 1;
    }

    private void RoomImageHost_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is Border host && host.ActualWidth > 0 && host.ActualHeight > 0)
            host.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, host.ActualWidth, host.ActualHeight) };
    }

    private void RoomImageHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Border host && e.NewSize.Width > 0 && e.NewSize.Height > 0)
            host.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
    }

    private void RoomImageClipHost_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not Grid host) return;

        UpdateRoomImageClip(host);
        if (host.DataContext is RoomGroupItem group)
            SyncRoomImageOverlay(host, group);
    }

    private void RoomImageClipHost_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (sender is Grid host)
            UpdateRoomImageClip(host, e.NewSize.Width, e.NewSize.Height);
    }

    private static void UpdateRoomImageClip(Grid host, double? width = null, double? height = null)
    {
        double w = width ?? host.ActualWidth;
        double h = height ?? host.ActualHeight;
        if (w <= 0 || h <= 0) return;

        // 外层卡片 Border 为 CornerRadius=8, BorderThickness=1，内沿圆角与图片左上角同心圆半径精确为 7。
        const float innerRadius = 7f;
        Visual visual = ElementCompositionPreview.GetElementVisual(host);
        if (visual.Clip is CompositionGeometricClip { Geometry: CompositionRoundedRectangleGeometry existing })
        {
            existing.Size = new Vector2((float)w + innerRadius, (float)h + innerRadius);
            return;
        }

        CompositionRoundedRectangleGeometry rounded = visual.Compositor.CreateRoundedRectangleGeometry();
        rounded.CornerRadius = new Vector2(innerRadius, innerRadius);
        rounded.Offset = Vector2.Zero;
        rounded.Size = new Vector2((float)w + innerRadius, (float)h + innerRadius);
        visual.Clip = visual.Compositor.CreateGeometricClip(rounded);
    }

    private void RoomImageFlip_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is not FlipView flip) return;

        // FlipView 的圆角关掉后，模板里的左右翻页按钮也会变成直角；
        // 这里单独给按钮补回圆角，不影响图片内容。
        DispatcherQueue.TryEnqueue(() => SetFlipViewButtonCorners(flip));
    }

    private void RoomImageFlip_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is not FlipView { DataContext: RoomGroupItem group } flip) return;

        int selectedIndex = flip.SelectedIndex;
        if (selectedIndex >= 0)
            group.SetCurrentImageIndex(selectedIndex + 1);
        if (selectedIndex >= group.Images.Count - 1)
            group.EnsureRemainingImagesLoaded();

        if (VisualTreeHelper.GetParent(flip) is Grid host)
            SyncRoomImageOverlay(host, group);
    }

    private static void SyncRoomImageOverlay(Grid host, RoomGroupItem group)
    {
        if (host.FindName("EmptyImageIcon") is UIElement emptyIcon)
            emptyIcon.Visibility = group.EmptyImageVisibility;

        if (host.FindName("ImageCounterPill") is UIElement counterPill)
            counterPill.Visibility = group.ImageCounterVisibility;

        if (host.FindName("ImageCounterLabel") is TextBlock counterLabel)
            counterLabel.Text = group.ImageCounterText;
    }

    private void RoomImageFlip_PointerEntered(object sender, Microsoft.UI.Xaml.Input.PointerRoutedEventArgs e)
    {
        if (sender is not FlipView flip) return;

        // 悬停到某张房型图集时立即补齐它的其余轮播图，无需等待全局后台队列轮到它。
        if (flip.DataContext is RoomGroupItem group)
            group.EnsureRemainingImagesLoaded();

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

        var successBorderStyle = (Style)Resources["OfferTagSuccessBorderStyle"];
        var neutralBorderStyle = (Style)Resources["OfferTagNeutralBorderStyle"];
        var soldOutBorderStyle = (Style)Resources["OfferTagSoldOutBorderStyle"];
        var successTextStyle = (Style)Resources["OfferTagSuccessTextStyle"];
        var primaryTextStyle = (Style)Resources["OfferTagPrimaryTextStyle"];
        var mutedTextStyle = (Style)Resources["OfferTagMutedTextStyle"];
        var soldOutTextStyle = (Style)Resources["OfferTagSoldOutTextStyle"];
        var detailTextStyle = (Style)Resources["OfferDetailTextStyle"];
        var priceTextStyle = (Style)Resources["OfferPriceTextStyle"];
        var rowContainerStyle = (Style)Resources["OfferRowContainerStyle"];

        for (int offerIndex = 0; offerIndex < offers.Count; offerIndex++)
        {
            RoomOfferItem offer = offers[offerIndex];
            var row = new Grid { ColumnSpacing = 12 };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto, MinWidth = 72 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // 左侧：直接平铺展示核心权益胶囊标签（含售空标识）+ 补充说明，不再二次折叠。
            var infoPanel = new StackPanel { Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
            (List<(string Label, OfferTagTone Tone)> tags, List<string> notes) = ParseOfferPresentation(offer.Details);

            if (offer.IsSoldOut || tags.Count > 0)
            {
                var tagWrap = new FlowWrapPanel { HorizontalSpacing = 6, VerticalSpacing = 6 };
                if (offer.IsSoldOut)
                {
                    tagWrap.Children.Add(new Border
                    {
                        Style = soldOutBorderStyle,
                        Child = new TextBlock
                        {
                            Text = AppLanguage.Get("Price.SoldOutTag"),
                            Style = soldOutTextStyle
                        }
                    });
                }

                foreach ((string label, OfferTagTone tone) in tags)
                {
                    var chip = new Border
                    {
                        Style = tone == OfferTagTone.Positive ? successBorderStyle : neutralBorderStyle,
                        Child = new TextBlock
                        {
                            Text = label,
                            Style = tone switch
                            {
                                OfferTagTone.Positive => successTextStyle,
                                OfferTagTone.Muted => mutedTextStyle,
                                _ => primaryTextStyle
                            }
                        }
                    };
                    tagWrap.Children.Add(chip);
                }

                infoPanel.Children.Add(tagWrap);
            }

            if (notes.Count > 0)
            {
                infoPanel.Children.Add(new TextBlock
                {
                    Text = string.Join(" · ", notes),
                    Style = detailTextStyle
                });
            }
            else if (tags.Count == 0)
            {
                infoPanel.Children.Add(new TextBlock
                {
                    Text = AppLanguage.Get("Price.PolicyDetails"),
                    Style = detailTextStyle
                });
            }

            row.Children.Add(infoPanel);

            // 中右：等宽右对齐价格，去掉重复的“价格”字样。
            var price = new TextBlock
            {
                Text = offer.Price,
                Style = priceTextStyle
            };
            Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(price, FontNumeralAlignment.Tabular);
            Grid.SetColumn(price, 1);
            row.Children.Add(price);

            // 最右：添加 / 已添加 按钮。
            var button = new Button
            {
                Content = offer.ButtonText,
                IsEnabled = offer.IsEnabled,
                Tag = offer.Room,
                MinWidth = 68,
                VerticalAlignment = VerticalAlignment.Center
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

            host.Children.Add(new Border
            {
                Style = rowContainerStyle,
                BorderThickness = new Thickness(0, 0, 0, offerIndex < offers.Count - 1 ? 1 : 0),
                Child = row
            });
        }
    }

    private enum OfferTagTone
    {
        Positive,
        Neutral,
        Muted
    }

    /// <summary>
    /// 将携程返回的房型详情串拆分为“关键权益/政策标签”和“补充说明文本”，
    /// 让早餐、取消政策、支付方式等差异点一目了然，同时避免把冗长条款塞进胶囊。
    /// </summary>
    private static (List<(string Label, OfferTagTone Tone)> Tags, List<string> Notes) ParseOfferPresentation(string details)
    {
        var tags = new List<(string Label, OfferTagTone Tone)>();
        var notes = new List<string>();
        if (string.IsNullOrWhiteSpace(details)) return (tags, notes);

        string[] parts = details.Split('·', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (string rawPart in parts)
        {
            if (string.IsNullOrWhiteSpace(rawPart)) continue;

            // 拆分“标题：详细说明”（如“30分钟内免费取消：订单确认后30分钟内免费取消”）
            string head = rawPart;
            string tail = "";
            int colonIdx = rawPart.IndexOf('：');
            if (colonIdx < 0) colonIdx = rawPart.IndexOf(':');
            if (colonIdx > 0 && colonIdx < rawPart.Length - 1)
            {
                head = rawPart[..colonIdx].Trim();
                tail = rawPart[(colonIdx + 1)..].Trim();
            }

            bool isNegativeBreakfast = head.Contains("无早", StringComparison.Ordinal) ||
                                       head.Contains("不含早", StringComparison.Ordinal);
            bool isPositive = !isNegativeBreakfast && (
                head.Contains("免费取消", StringComparison.Ordinal) ||
                head.Contains("早餐", StringComparison.Ordinal) ||
                head.Contains("含早", StringComparison.Ordinal) ||
                head.Contains("赠", StringComparison.Ordinal) ||
                head.Contains("特惠", StringComparison.Ordinal));
            bool isMutedPolicy = isNegativeBreakfast ||
                                 head.Contains("不可取消", StringComparison.Ordinal) ||
                                 head.Contains("担保", StringComparison.Ordinal) ||
                                 head.Contains("押金", StringComparison.Ordinal);
            bool isPaymentOrKey = head.Contains("在线付", StringComparison.Ordinal) ||
                                  head.Contains("到店付", StringComparison.Ordinal) ||
                                  head.Contains("预付", StringComparison.Ordinal) ||
                                  head.Contains("取消", StringComparison.Ordinal);

            if ((isPositive || isMutedPolicy || isPaymentOrKey) && head.Length <= 16)
            {
                OfferTagTone tone = isPositive
                    ? OfferTagTone.Positive
                    : (isMutedPolicy ? OfferTagTone.Muted : OfferTagTone.Neutral);
                if (!tags.Any(t => string.Equals(t.Label, head, StringComparison.Ordinal)))
                    tags.Add((head, tone));

                if (tail.Length > 0 && !string.Equals(tail, head, StringComparison.Ordinal))
                    notes.Add(tail);
            }
            else
            {
                notes.Add(rawPart);
            }
        }

        // 若没有命中的权益标签，把前两条短规格提为中性胶囊，保持行结构一致。
        if (tags.Count == 0 && notes.Count > 0)
        {
            for (int i = notes.Count - 1; i >= 0; i--)
            {
                if (notes[i].Length <= 12 && tags.Count < 2)
                {
                    tags.Insert(0, (notes[i], OfferTagTone.Neutral));
                    notes.RemoveAt(i);
                }
            }
        }

        return (tags, notes);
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

        string hotelId = _queriedHotelId.Length > 0 ? _queriedHotelId : HotelIdBox.Text.Trim();
        string hotelName = _selectedHotelId == hotelId ? _selectedHotelName : "";

        // 记录本次查询对应的入住/退房日期，列表中与推送、降价历史都会带上这条日期信息。
        (DateTime checkIn, DateTime checkOut) = GetEffectiveQueriedStay();
        string checkInText = checkIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string checkOutText = checkOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        string key = RoomOfferItem.BuildKey(hotelId, checkInText, checkOutText, room);
        if (!_watchedRoomKeys.Add(key)) return;

        // 同一房型的其它价格方案同步变成“已添加”。
        foreach (RoomOfferItem offer in _groupItems.SelectMany(group => group.Offers))
        {
            if (offer.Key != key) continue;

            offer.SetWatched(true);
            UpdateOfferButtons(key, offer);
        }

        _ = button;

        WatchedRoomRecord record = WatchedRoomStore.Add(room, hotelId, hotelName, checkIn, checkOut);
        _watchedRoomKeys.Add(record.Key);

        WatchedRoomsList.Items.Add(CreateWatchedRoomItem(record));
        WatchListEmptyText.Visibility = Visibility.Collapsed;
        WatchedRoomsList.SelectedIndex = WatchedRoomsList.Items.Count - 1;
        UpdateMonitorToggleState();
        UpdateRemoveButtonState();

        string roomDisplay = record.Name.Length > 0 ? record.Name : AppLanguage.Get("Price.UnknownRoom");
        ShowGrowl("Price.RoomAddedTitle", "Price.RoomAddedMessage", InfoBarSeverity.Success, roomDisplay);
    }

    private void AddAvailabilityAlert_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: RoomGroupItem group }) return;

        string hotelId = _queriedHotelId.Length > 0 ? _queriedHotelId : HotelIdBox.Text.Trim();
        string hotelName = _selectedHotelId == hotelId ? _selectedHotelName : "";

        (DateTime checkIn, DateTime checkOut) = GetEffectiveQueriedStay();
        string checkInText = checkIn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string checkOutText = checkOut.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        string key = WatchedRoomStore.AvailabilityRoomKey(hotelId, checkInText, checkOutText, group.Name);
        if (!_watchedRoomKeys.Add(key)) return;

        group.SetAvailabilityWatched(true);
        string firstImage = group.Offers.Select(o => o.Room.ImageUrl).FirstOrDefault(u => !string.IsNullOrWhiteSpace(u)) ?? "";
        WatchedRoomRecord record = WatchedRoomStore.AddAvailabilityAlert(
            group.Name,
            group.Summary,
            firstImage,
            hotelId,
            hotelName,
            checkIn,
            checkOut);
        _watchedRoomKeys.Add(record.Key);

        WatchedRoomsList.Items.Add(CreateWatchedRoomItem(record));
        WatchListEmptyText.Visibility = Visibility.Collapsed;
        WatchedRoomsList.SelectedIndex = WatchedRoomsList.Items.Count - 1;
        UpdateMonitorToggleState();
        UpdateRemoveButtonState();

        string roomDisplay = record.Name.Length > 0 ? record.Name : AppLanguage.Get("Price.UnknownRoom");
        ShowGrowl("Price.RoomAddedTitle", "Price.AvailabilityAddedMessage", InfoBarSeverity.Success, roomDisplay);
    }

    private ListViewItem CreateWatchedRoomItem(WatchedRoomRecord record)
    {
        // 左侧：房型名 + 酒店/日期副标题；右侧：价格 + 目标/达标状态徽章。
        var left = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };

        left.Children.Add(new TextBlock
        {
            Text = record.Name.Length > 0 ? record.Name : AppLanguage.Get("Price.UnknownRoom"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextWrapping = TextWrapping.Wrap,
            MaxLines = 2
        });

        var subtitleBlock = new TextBlock
        {
            Style = (Style)Resources["WatchedSubtitleTextStyle"]
        };
        left.Children.Add(subtitleBlock);

        var priceBlock = new TextBlock
        {
            Style = (Style)Resources["WatchedPriceTextStyle"]
        };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(priceBlock, FontNumeralAlignment.Tabular);

        var badgeText = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
        };
        Microsoft.UI.Xaml.Documents.Typography.SetNumeralAlignment(badgeText, FontNumeralAlignment.Tabular);

        var badge = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(8, 2, 8, 2),
            HorizontalAlignment = HorizontalAlignment.Right,
            BackgroundTransition = new BrushTransition { Duration = TimeSpan.FromMilliseconds(250) },
            Child = badgeText
        };

        var right = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(12, 0, 0, 0)
        };
        right.Children.Add(priceBlock);
        right.Children.Add(badge);

        var grid = new Grid { Margin = new Thickness(6, 4, 6, 4), ColumnSpacing = 8 };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(left);
        Grid.SetColumn(right, 1);
        grid.Children.Add(right);

        _watchedRowVisuals[record.Key] = (subtitleBlock, priceBlock, badge, badgeText);
        UpdateWatchedRoomVisual(record);

        return new ListViewItem { Content = grid, Tag = record };
    }

    private void UpdateWatchedRoomVisual(WatchedRoomRecord record)
    {
        if (!_watchedRowVisuals.TryGetValue(record.Key, out var visual)) return;

        string stay = FormatStay(record.CheckIn, record.CheckOut);
        string hotel = record.HotelName.Trim();
        string subtitle = (hotel.Length > 0, stay.Length > 0) switch
        {
            (true, true) => $"{hotel} · {stay}",
            (true, false) => hotel,
            (false, true) => stay,
            _ => ""
        };
        visual.Subtitle.Text = subtitle;
        visual.Subtitle.Visibility = subtitle.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        if (record.IsAvailabilityAlert)
        {
            double availPrice = WatchedRoomStore.ParsePrice(record.Price);
            bool availableNow = availPrice > 0 || (record.Samples.Count > 0 && record.Samples[^1].IsAvailable && record.Samples[^1].Price > 0);
            visual.Price.Text = availableNow && record.Price.Length > 0
                ? record.Price
                : AppLanguage.Get("Price.AvailabilityStatusSoldOut");
            visual.BadgeText.Text = availableNow
                ? AppLanguage.Get("Price.AvailabilityAlertAvailableSimple")
                : AppLanguage.Get("Price.AvailabilityAlertBadge");
            if (availableNow)
            {
                (Brush badgeBg, Brush badgeFg) = UiHelpers.GetSuccessBadgeBrushes(this);
                visual.Badge.Background = badgeBg;
                visual.BadgeText.Foreground = badgeFg;
            }
            else
            {
                visual.Badge.Background = GetThemeBrush("SubtleFillColorSecondaryBrush")
                    ?? GetThemeBrush("ControlFillColorDefaultBrush")
                    ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                visual.BadgeText.Foreground = GetThemeBrush("AccentTextFillColorPrimaryBrush")
                    ?? GetThemeBrush("TextFillColorSecondaryBrush")
                    ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            }
            visual.Badge.Visibility = Visibility.Visible;
            return;
        }

        visual.Price.Text = record.Price.Length > 0 ? record.Price : AppLanguage.Get("Price.PriceUnavailable");

        double current = WatchedRoomStore.ParsePrice(record.Price);
        if (current <= 0 && record.Samples.Count > 0)
            current = record.Samples[^1].Price;

        if (record.ExpectedPrice > 0)
        {
            bool reached = current > 0 && current <= record.ExpectedPrice;
            visual.BadgeText.Text = reached
                ? AppLanguage.Get("Price.BadgeReached")
                : AppLanguage.Format("Price.BadgeTarget", record.ExpectedPrice.ToString("0.##", CultureInfo.InvariantCulture));
            if (reached)
            {
                (Brush badgeBg, Brush badgeFg) = UiHelpers.GetSuccessBadgeBrushes(this);
                visual.Badge.Background = badgeBg;
                visual.BadgeText.Foreground = badgeFg;
            }
            else
            {
                visual.Badge.Background = GetThemeBrush("ControlFillColorDefaultBrush")
                    ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);
                visual.BadgeText.Foreground = GetThemeBrush("TextFillColorSecondaryBrush")
                    ?? new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            }
            visual.Badge.Visibility = Visibility.Visible;
        }
        else
        {
            visual.Badge.Visibility = Visibility.Collapsed;
        }
    }

    private void RefreshAllWatchedRoomVisuals()
    {
        foreach (object item in WatchedRoomsList.Items)
        {
            if (item is ListViewItem { Tag: WatchedRoomRecord record })
                UpdateWatchedRoomVisual(record);
        }
    }

    /// <summary>把记录里的入住/退房日期格式化成列表与历史里显示的文本。</summary>
    private static string FormatStay(string checkIn, string checkOut)
    {
        if (checkIn.Length == 0 || checkOut.Length == 0) return "";

        return AppLanguage.Format(
            "Price.StayRange",
            ShortStayDate(checkIn),
            ShortStayDate(checkOut));
    }

    private static string ShortStayDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
            ? date.ToString("MM-dd", CultureInfo.CurrentCulture)
            : value;

    /// <summary>解析记录中的 yyyy-MM-dd 日期；失败时返回 null。</summary>
    private static DateTime? ParseStayDate(string value) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
            ? date.Date
            : null;

    /// <summary>移除当前选中的房型：从列表、去重集合与卡片按钮状态里一并撤销。</summary>
    private void RemoveWatchedRoom_Click(object sender, RoutedEventArgs e)
    {
        if (WatchedRoomsList.SelectedItem is not ListViewItem { Tag: WatchedRoomRecord record }) return;
        RemoveWatchedRoomRecord(record);
    }

    private void RemoveWatchedRoomRecord(WatchedRoomRecord record)
    {
        string key = record.Key;
        _dismissedConversionKeys.Remove(key);
        RemoveWatchedListItemByRecord(record, key);
        WatchedRoomStore.Remove(key);
        SyncSearchCardButtonsForKey(key, watched: false);

        WatchListEmptyText.Visibility = WatchedRoomsList.Items.Count == 0
            ? Visibility.Visible
            : Visibility.Collapsed;

        UpdateMonitorToggleState();
        UpdateRemoveButtonState();
        RefreshExpectedPriceForSelection();
        RefreshChartForSelection();
    }

    private void ConvertWatchedRoomToPriceMonitor(WatchedRoomRecord record, HotelRoom availableOffer)
    {
        string oldKey = record.Key;
        (WatchedRoomRecord activeRecord, bool mergedIntoExisting) = WatchedRoomStore.ConvertToPriceMonitor(record, availableOffer);
        ApplyModeConversionUiUpdate(
            oldKey,
            record,
            activeRecord,
            mergedIntoExisting,
            "Price.ConvertedToPriceTitle",
            "Price.ConvertedToPriceMessage");
    }

    private void ConvertWatchedRoomToAvailabilityAlert(WatchedRoomRecord record)
    {
        string oldKey = record.Key;
        (WatchedRoomRecord activeRecord, bool mergedIntoExisting) = WatchedRoomStore.ConvertToAvailabilityAlert(record);
        ApplyModeConversionUiUpdate(
            oldKey,
            record,
            activeRecord,
            mergedIntoExisting,
            "Price.ConvertedToAvailabilityTitle",
            "Price.ConvertedToAvailabilityMessage");
    }

    private void ApplyModeConversionUiUpdate(
        string oldKey,
        WatchedRoomRecord oldRecord,
        WatchedRoomRecord activeRecord,
        bool mergedIntoExisting,
        string growlTitleKey,
        string growlMessageKey)
    {
        _dismissedConversionKeys.Remove(oldKey);
        _dismissedConversionKeys.Remove(activeRecord.Key);

        if (mergedIntoExisting)
        {
            RemoveWatchedListItemByRecord(oldRecord, oldKey);
        }
        else
        {
            _watchedRoomKeys.Remove(oldKey);
            _watchedRoomKeys.Add(activeRecord.Key);
            if (_watchedRowVisuals.Remove(oldKey, out var visual))
                _watchedRowVisuals[activeRecord.Key] = visual;
        }

        SyncSearchCardButtonsForKey(oldKey, watched: false);
        SyncSearchCardButtonsForKey(activeRecord.Key, watched: true);

        UpdateWatchedRoomVisual(activeRecord);

        ListViewItem? targetItem = FindWatchedListItem(activeRecord);
        bool alreadySelected = ReferenceEquals(WatchedRoomsList.SelectedItem, targetItem);
        if (targetItem is not null && !alreadySelected)
            WatchedRoomsList.SelectedItem = targetItem;

        // 即使本来就选中了同一行，模式或目标价变更后仍需同步刷新预期价输入框与图表模式。
        RefreshExpectedPriceForSelection();
        RefreshChartForSelection();

        string roomDisplay = activeRecord.Name.Length > 0 ? activeRecord.Name : AppLanguage.Get("Price.UnknownRoom");
        ShowGrowl(growlTitleKey, growlMessageKey, InfoBarSeverity.Success, roomDisplay);
    }

    private void RemoveWatchedListItemByRecord(WatchedRoomRecord record, string key)
    {
        _watchedRoomKeys.Remove(key);
        _watchedRowVisuals.Remove(key);

        for (int i = WatchedRoomsList.Items.Count - 1; i >= 0; i--)
        {
            if (WatchedRoomsList.Items[i] is ListViewItem { Tag: WatchedRoomRecord itemRecord } &&
                (ReferenceEquals(itemRecord, record) || string.Equals(itemRecord.Key, key, StringComparison.Ordinal)))
            {
                WatchedRoomsList.Items.RemoveAt(i);
                break;
            }
        }
    }

    private ListViewItem? FindWatchedListItem(WatchedRoomRecord record)
    {
        foreach (object item in WatchedRoomsList.Items)
        {
            if (item is ListViewItem { Tag: WatchedRoomRecord itemRecord } listItem &&
                (ReferenceEquals(itemRecord, record) || string.Equals(itemRecord.Key, record.Key, StringComparison.Ordinal)))
            {
                return listItem;
            }
        }
        return null;
    }

    private void SyncSearchCardButtonsForKey(string key, bool watched)
    {
        foreach (RoomGroupItem group in _groupItems)
        {
            if (string.Equals(group.AvailabilityKey, key, StringComparison.Ordinal))
                group.SetAvailabilityWatched(watched);
        }

        foreach (RoomOfferItem offer in _groupItems.SelectMany(group => group.Offers))
        {
            if (!string.Equals(offer.Key, key, StringComparison.Ordinal)) continue;
            offer.SetWatched(watched);
            UpdateOfferButtons(key, offer);
        }
    }

    /// <summary>清空选中房型的价格历史（房型本身保留），图表随之回到空状态。</summary>
    private void ClearWatchedRoomData_Click(object sender, RoutedEventArgs e)
    {
        if (WatchedRoomsList.SelectedItem is not ListViewItem { Tag: WatchedRoomRecord record }) return;

        WatchedRoomStore.ClearSamples(record);
        RefreshChartForSelection();
    }

    /// <summary>只有列表里选中了房型时，“清空记录 / 移除”按钮才可用。</summary>
    private void UpdateRemoveButtonState()
    {
        bool hasSelection = WatchedRoomsList.SelectedItem is ListViewItem;
        RemoveWatchedRoomButton.IsEnabled = hasSelection;
        ClearWatchedRoomDataButton.IsEnabled = hasSelection;
        UpdateRefreshButtonVisualState();
    }

    private void WatchedRoomsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateRemoveButtonState();
        RefreshExpectedPriceForSelection();

        if (WatchedRoomsList.SelectedItem is ListViewItem { Tag: WatchedRoomRecord record })
        {
            RoomPriceChart.SetData(WatchedRoomStore.GetSamplesSnapshot(record), record.ExpectedPrice, record.Key, record.IsAvailabilityAlert);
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
        bool loading = _fetchingRooms && !_exitingRoomCards;
        bool hasRooms = _rooms.Count > 0;

        bool wasLoadingVisible = RoomLoadingHost.Visibility == Visibility.Visible;
        if (loading)
        {
            if (!wasLoadingVisible)
            {
                _loadingOverlayVisible = true;
                int entranceVersion = ++_loadingEntranceVersion;
                UiHelpers.PrepareFadeScaleIn(RoomLoadingState, initialScale: 0.86f);
                RoomLoadingHost.Visibility = Visibility.Visible;
                RoomLoadingRing.IsActive = true;
                DispatcherQueue.TryEnqueue(() =>
                {
                    if (entranceVersion != _loadingEntranceVersion || !_fetchingRooms || _exitingRoomCards)
                        return;

                    RoomLoadingHost.UpdateLayout();
                    UpdateOverlayLayout();
                    UiHelpers.PlayFadeScale(RoomLoadingState, visible: true, hiddenScale: 0.86f, durationMs: 300);
                });
            }
            else if (!_loadingOverlayVisible)
            {
                // 正在淡出收起时重新进入加载：取消旧收起回调并平滑恢复为完全可见。
                _loadingOverlayVisible = true;
                ++_loadingEntranceVersion;
                UiHelpers.PlayFadeScale(RoomLoadingState, visible: true, hiddenScale: 0.86f, durationMs: 220);
            }
        }
        else if (wasLoadingVisible && _loadingOverlayVisible)
        {
            _loadingOverlayVisible = false;
            int exitVersion = ++_loadingEntranceVersion;
            UiHelpers.PlayFadeScale(
                RoomLoadingState,
                visible: false,
                hiddenScale: 0.88f,
                durationMs: 160,
                onHidden: () =>
                {
                    if (exitVersion != _loadingEntranceVersion) return;
                    RoomLoadingHost.Visibility = Visibility.Collapsed;
                    RoomLoadingRing.IsActive = false;
                });
        }

        // 只有“尚未查询”时才显示占位；查询失败/无房型由状态行说明，避免同一句话出现两次。
        RoomEmptyState.Visibility = !loading && !_exitingRoomCards && !hasRooms && _statusKey == "Price.EmptyState"
            ? Visibility.Visible
            : Visibility.Collapsed;

        // 占位和加载状态已经在中间区域表达，状态行不再重复；卡片离场过渡期间同步淡出状态行。
        StatusText.Visibility = loading || _statusKey == "Price.EmptyState"
            ? Visibility.Collapsed
            : Visibility.Visible;
        StatusTextHost.Opacity = _exitingRoomCards ? 0 : 1;

        if ((loading || (!hasRooms && !_exitingRoomCards)) && RoomScrollViewer.VerticalOffset > 0)
            RoomScrollViewer.ChangeView(null, 0, null, disableAnimation: true);

        UpdateQueryScrollInset();
        QueueOverlayLayout();
    }

    private void RoomCard_PointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement card)
            card.Translation = new Vector3(0, -2, card.Translation.Z);
    }

    private void RoomCard_PointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is UIElement card)
            card.Translation = new Vector3(0, 0, card.Translation.Z);
    }
}




