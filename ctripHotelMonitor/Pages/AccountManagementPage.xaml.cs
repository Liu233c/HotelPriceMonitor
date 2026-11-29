using ctripHotelMonitor.Core;
using ctripHotelMonitor.Ctrip;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Numerics;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Pages;

/// <summary>
/// 多账号管理页：顶部展示已保存的所有携程账号（支持一键切换、移除与添加新账号），
/// 下方 WebView2 仅在未登录或“添加新账号”流程中展示，完成登录后自动保存并切到新账号。
/// </summary>
public sealed partial class AccountManagementPage : Page, ILocalizedPage
{
    private const string AccountUrl = "https://m.ctrip.com/webapp/h5myinfo/accounts";
    private const string CookieUrl = "https://m.ctrip.com/";
    private const int MaxVisibleAccounts = 2;
    private const double OverflowMaxHeight = 202;
    private const string HideOuterScrollbarScript = """
        (function () {
            const styleId = '__ctrip_hide_outer_scrollbar';
            const apply = () => {
                if (!document.documentElement || document.getElementById(styleId)) return;
                const style = document.createElement('style');
                style.id = styleId;
                style.textContent = 'html, body { scrollbar-width: none !important; } html::-webkit-scrollbar, body::-webkit-scrollbar { display: none !important; width: 0 !important; height: 0 !important; }';
                (document.head || document.documentElement).appendChild(style);
            };
            apply();
            document.addEventListener('DOMContentLoaded', apply, { once: true });
        })();
        """;

    /// <summary>ERROR_BUSY：WebView2 用户数据目录被另一个浏览器进程占用。</summary>
    private const int ErrorBusy = unchecked((int)0x800700AA);

    private readonly DispatcherTimer _cookieTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly Dictionary<string, AccountRowVisual> _accountRows = new(StringComparer.Ordinal);
    private Border? _emptyAccountRow;
    private double _overflowAnimStartHeight;
    private double _overflowAnimTargetHeight;
    private double _overflowAnimStartOpacity;
    private double _overflowAnimTargetOpacity;
    private long _overflowAnimStartTick;
    private bool _overflowHeightAnimating;

    private sealed class AccountRowVisual
    {
        public required Border Root { get; init; }
        public required PersonPicture Avatar { get; init; }
        public required TextBlock NameText { get; init; }
        public required TextBlock MembershipText { get; init; }
        public required Border ActiveBadge { get; init; }
        public required TextBlock ActiveBadgeText { get; init; }
        public required Button SwitchButton { get; init; }
        public required Button RemoveButton { get; init; }
        public string AppliedAvatarUrl { get; set; } = "";
        public SavedAccountInfo Account { get; set; } = new("", "", "", "", 0, false);
    }

    private bool _sessionRestored;
    private bool _profileLoadStarted;
    private bool _addingAccount;
    private bool _accountsExpanded;
    private bool _removeDialogOpen;
    private ElementTheme _builtAccountsTheme = ElementTheme.Default;
    private string _cookieSignature = "";
    private string _authSignature = CtripSession.CurrentAuthSignature;
    private string _profileStateKey = "Account.NotSignedIn";
    private string? _statusOverride;
    private int _cookieSyncVersion;
    private int _profileRefreshVersion;
    private int _profileLoadVersion;

    /// <summary>WebView2 是否已经完成一次导航（成功或失败）。</summary>
    private bool _webViewReady;

    /// <summary>账号资料接口是否已经有结果（成功或失败）。</summary>
    private bool _profileResolved;

    /// <summary>当前活跃账号是否已登录有效；有效且非添加流程时不展示网页。</summary>
    private bool _isLoggedIn;

    public AccountManagementPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;

        Browser.CoreWebView2Initialized += Browser_CoreWebView2Initialized;
        Browser.NavigationStarting += Browser_NavigationStarting;
        Browser.NavigationCompleted += Browser_NavigationCompleted;
        _cookieTimer.Tick += CookieTimer_Tick;

        CtripSession.AccountsChanged += CtripSession_AccountsChanged;
        CtripSession.SessionChanged += CtripSession_SessionChanged;
        ActualThemeChanged += (_, _) => RebuildAccountsList();
        Unloaded += (_, _) => StopOverflowHeightAnimation();

        ApplyLanguage();
        Loaded += AccountPage_Loaded;
    }

    public void ApplyLanguage()
    {
        PageTitle.Text = AppLanguage.Get("AccountManagementTitle.Text");
        AccountsHeaderText.Text = AppLanguage.Get("Account.ListHeader");
        LoadingText.Text = AppLanguage.Get("Account.LoadingWebView");
        LoggedInHintText.Text = AppLanguage.Get("Account.LoggedInHint");
        AddAccountBannerText.Text = AppLanguage.Get("Account.AddingBanner");
        HintAddAccountButtonText.Text = AppLanguage.Get("Account.AddAccount");
        UpdateAddAccountControls();
        UpdateAccountsStatusText();
        RebuildAccountsList();
    }

    private void UpdateAddAccountControls()
    {
        bool canAddOrCancel = _addingAccount || CtripSession.GetSavedAccounts().Count > 0;
        AddAccountButton.Visibility = canAddOrCancel ? Visibility.Visible : Visibility.Collapsed;
        AddAccountButtonIcon.Glyph = _addingAccount ? "\uE711" : "\uE710";
        AddAccountButtonText.Text = AppLanguage.Get(_addingAccount ? "Account.CancelAdd" : "Account.AddAccount");
        AddAccountBanner.Visibility = _addingAccount ? Visibility.Visible : Visibility.Collapsed;
    }

    private void UpdateAccountsStatusText()
    {
        if (!string.IsNullOrWhiteSpace(_statusOverride))
        {
            AccountsStatusText.Text = _statusOverride;
            return;
        }

        int count = CtripSession.GetSavedAccounts().Count;
        if (count > 0)
        {
            AccountsStatusText.Text = _profileStateKey switch
            {
                "Account.ProfileLoading" => AppLanguage.Get("Account.ProfileLoading"),
                "Account.ProfileUnavailable" => AppLanguage.Get("Account.ProfileUnavailable"),
                _ => AppLanguage.Format("Account.ListCount", count)
            };
            return;
        }

        AccountsStatusText.Text = AppLanguage.Get(_profileStateKey);
    }

    private void RebuildAccountsList()
    {
        ElementTheme effectiveTheme = ActualTheme;
        if (effectiveTheme == ElementTheme.Default && Application.Current is App app && app.MainWindow?.Content is FrameworkElement rootElement)
            effectiveTheme = rootElement.ActualTheme;
        _builtAccountsTheme = effectiveTheme;

        IReadOnlyList<SavedAccountInfo> accounts = CtripSession.GetSavedAccounts();

        if (accounts.Count == 0)
        {
            _accountsExpanded = false;
            _accountRows.Clear();
            UpdateOverflowVisibility(overflowCount: 0, animate: false);

            _emptyAccountRow = BuildEmptyAccountRow();
            SyncPanelChildren(VisibleAccountsPanel, new UIElement[] { _emptyAccountRow });
            SyncPanelChildren(OverflowAccountsPanel, Array.Empty<UIElement>());
            return;
        }

        _emptyAccountRow = null;

        // 切换账号后当前活跃账号始终置于首位，并用 FLIP 动画平滑上升。
        var ordered = new List<SavedAccountInfo>(accounts);
        int activeIndex = ordered.FindIndex(a => a.IsActive);
        if (activeIndex > 0)
        {
            SavedAccountInfo activeAccount = ordered[activeIndex];
            ordered.RemoveAt(activeIndex);
            ordered.Insert(0, activeAccount);
        }

        // FLIP 第一步：重排前记录已挂载账号行相对 AccountsListRoot 的纵向坐标。
        bool canAnimateReorder = AccountsListRoot.IsLoaded && AccountsListRoot.ActualHeight > 0;
        Dictionary<string, double>? oldRowYs = null;
        if (canAnimateReorder && _accountRows.Count > 0)
        {
            oldRowYs = new Dictionary<string, double>(_accountRows.Count, StringComparer.Ordinal);
            foreach ((string id, AccountRowVisual existing) in _accountRows)
            {
                if (existing.Root.IsLoaded && existing.Root.ActualHeight > 0 &&
                    (VisibleAccountsPanel.Children.Contains(existing.Root) ||
                     (_accountsExpanded && OverflowAccountsPanel.Children.Contains(existing.Root))))
                {
                    try
                    {
                        oldRowYs[id] = existing.Root.TransformToVisual(AccountsListRoot).TransformPoint(default).Y;
                    }
                    catch (Exception) { }
                }
            }
        }

        Brush? activeRowBg = UiHelpers.GetThemeBrush(this, "SubtleFillColorSecondaryBrush");
        Brush? inactiveRowBg = UiHelpers.GetThemeBrush(this, "CardBackgroundFillColorSecondaryBrush")
            ?? UiHelpers.GetThemeBrush(this, "SubtleFillColorTransparentBrush");
        Brush? cardBorder = UiHelpers.GetThemeBrush(this, "CardStrokeColorDefaultBrush");
        Brush? secondaryText = UiHelpers.GetThemeBrush(this, "TextFillColorSecondaryBrush");
        // 按当前页面实际主题明确指定“当前使用”成功徽章配色，避免离线重建或缓存页面误读反色画刷。
        bool isLight = effectiveTheme == ElementTheme.Light;
        Brush successBg = new SolidColorBrush(isLight
            ? Windows.UI.Color.FromArgb(0xFF, 0xDF, 0xF6, 0xDD)
            : Windows.UI.Color.FromArgb(0xFF, 0x39, 0x3D, 0x1B));
        Brush successFg = new SolidColorBrush(isLight
            ? Windows.UI.Color.FromArgb(0xFF, 0x0F, 0x7B, 0x0F)
            : Windows.UI.Color.FromArgb(0xFF, 0x6C, 0xCB, 0x5F));

        string activeBadgeLabel = AppLanguage.Get("Account.ActiveBadge");
        string switchLabel = AppLanguage.Get("Account.Switch");
        string removeLabel = AppLanguage.Get("Account.Remove");

        var aliveIds = new HashSet<string>(StringComparer.Ordinal);
        var visibleTarget = new List<UIElement>(Math.Min(MaxVisibleAccounts, ordered.Count));
        var overflowTarget = new List<UIElement>(Math.Max(0, ordered.Count - MaxVisibleAccounts));

        for (int i = 0; i < ordered.Count; i++)
        {
            SavedAccountInfo account = ordered[i];
            aliveIds.Add(account.Id);

            if (!_accountRows.TryGetValue(account.Id, out AccountRowVisual? row))
            {
                row = CreateAccountRowVisual(account);
                _accountRows[account.Id] = row;
            }

            row.Account = account;

            string displayName = account.Nickname.Length > 0
                ? account.Nickname
                : account.IsActive && _profileStateKey == "Account.ProfileLoading"
                    ? AppLanguage.Get("Account.ProfileLoading")
                    : AppLanguage.Get("Account.NameNotSet");

            string membershipText = account.Level.Length > 0
                ? AppLanguage.Format("Account.Membership", account.Level)
                : account.IsActive && _profileStateKey == "Account.ProfileLoading"
                    ? AppLanguage.Get("Account.ProfileLoading")
                    : AppLanguage.Get("Account.MembershipUnknown");

            row.NameText.Text = displayName;
            row.MembershipText.Text = membershipText;
            row.MembershipText.Foreground = secondaryText;
            row.Avatar.DisplayName = account.Nickname;

            // 复用已有 PersonPicture 与缓存 BitmapImage，仅在头像 URL 真正变化时更新，避免切号时闪烁。
            if (!string.Equals(row.AppliedAvatarUrl, account.AvatarUrl, StringComparison.Ordinal))
            {
                row.AppliedAvatarUrl = account.AvatarUrl;
                UiHelpers.SetProfilePicture(row.Avatar, account.AvatarUrl);
            }

            row.ActiveBadge.Background = successBg;
            row.ActiveBadgeText.Text = activeBadgeLabel;
            row.ActiveBadgeText.Foreground = successFg;
            row.ActiveBadge.Visibility = account.IsActive ? Visibility.Visible : Visibility.Collapsed;

            row.SwitchButton.Content = switchLabel;
            row.SwitchButton.Visibility = account.IsActive ? Visibility.Collapsed : Visibility.Visible;

            ToolTipService.SetToolTip(row.RemoveButton, removeLabel);
            AutomationProperties.SetName(row.RemoveButton, removeLabel);

            // 当前账号与普通账号统一使用柔和边框，仅通过轻微底色与“当前使用”徽章区分，不用白边高亮。
            row.Root.Background = account.IsActive ? activeRowBg : inactiveRowBg;
            row.Root.BorderBrush = cardBorder;
            Canvas.SetZIndex(row.Root, account.IsActive ? 1 : 0);

            if (i < MaxVisibleAccounts)
                visibleTarget.Add(row.Root);
            else
                overflowTarget.Add(row.Root);
        }

        // 清理已删除账号的行缓存。
        foreach (string staleId in _accountRows.Keys.Where(id => !aliveIds.Contains(id)).ToList())
            _accountRows.Remove(staleId);

        bool orderChanged = SyncSplitPanels(VisibleAccountsPanel, visibleTarget, OverflowAccountsPanel, overflowTarget);

        int overflowCount = overflowTarget.Count;
        if (overflowCount == 0)
            _accountsExpanded = false;

        UpdateOverflowVisibility(overflowCount, animate: canAnimateReorder && _accountsExpanded);

        // FLIP 第二步：重排完成后按旧新坐标差播放平滑纵向位移动画，让新活跃账号丝滑上升到首位。
        if (orderChanged && oldRowYs is not null && oldRowYs.Count > 0)
        {
            AccountsListRoot.UpdateLayout();
            foreach (SavedAccountInfo account in ordered)
            {
                if (!_accountRows.TryGetValue(account.Id, out AccountRowVisual? row)) continue;
                bool isVisibleNow = VisibleAccountsPanel.Children.Contains(row.Root) ||
                                    (_accountsExpanded && OverflowAccountsPanel.Children.Contains(row.Root));
                if (!isVisibleNow) continue;

                try
                {
                    double newY = row.Root.TransformToVisual(AccountsListRoot).TransformPoint(default).Y;
                    if (oldRowYs.TryGetValue(account.Id, out double oldY))
                    {
                        double deltaY = oldY - newY;
                        if (Math.Abs(deltaY) >= 1.0)
                            UiHelpers.PlayTranslationFromOffset(row.Root, new Vector3(0f, (float)deltaY, 0f), durationMs: 280);
                    }
                    else if (account.IsActive)
                    {
                        // 从折叠区晋升到首位的新活跃账号，自下而上平滑浮入。
                        UiHelpers.PlayTranslationFromOffset(row.Root, new Vector3(0f, 48f, 0f), durationMs: 280);
                    }
                }
                catch (Exception) { }
            }
        }
    }

    private Border BuildEmptyAccountRow()
    {
        var emptyGrid = new Grid { ColumnSpacing = 12 };
        emptyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        emptyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var avatar = new PersonPicture { Width = 36, Height = 36, DisplayName = "" };
        emptyGrid.Children.Add(avatar);

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        info.Children.Add(new TextBlock
        {
            Text = AppLanguage.Get("Account.NotSignedIn"),
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"]
        });
        info.Children.Add(new TextBlock
        {
            Text = AppLanguage.Get("Account.MembershipUnknown"),
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Foreground = UiHelpers.GetThemeBrush(this, "TextFillColorSecondaryBrush")
        });
        Grid.SetColumn(info, 1);
        emptyGrid.Children.Add(info);

        return new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            Background = UiHelpers.GetThemeBrush(this, "SubtleFillColorSecondaryBrush"),
            BorderBrush = UiHelpers.GetThemeBrush(this, "CardStrokeColorDefaultBrush"),
            BorderThickness = new Thickness(1),
            Child = emptyGrid
        };
    }

    private AccountRowVisual CreateAccountRowVisual(SavedAccountInfo initialAccount)
    {
        var rowGrid = new Grid { ColumnSpacing = 12 };
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        rowGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var avatar = new PersonPicture
        {
            Width = 36,
            Height = 36,
            DisplayName = initialAccount.Nickname
        };
        rowGrid.Children.Add(avatar);

        var nameText = new TextBlock
        {
            Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var membershipText = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            TextTrimming = TextTrimming.CharacterEllipsis
        };
        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
        info.Children.Add(nameText);
        info.Children.Add(membershipText);
        Grid.SetColumn(info, 1);
        rowGrid.Children.Add(info);

        var activeBadgeText = new TextBlock
        {
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"]
        };
        var activeBadge = new Border
        {
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(10, 3, 10, 3),
            VerticalAlignment = VerticalAlignment.Center,
            Child = activeBadgeText
        };
        var switchButton = new Button
        {
            Padding = new Thickness(12, 4, 12, 4),
            VerticalAlignment = VerticalAlignment.Center
        };
        var actionSlot = new Grid { VerticalAlignment = VerticalAlignment.Center };
        actionSlot.Children.Add(activeBadge);
        actionSlot.Children.Add(switchButton);
        Grid.SetColumn(actionSlot, 2);
        rowGrid.Children.Add(actionSlot);

        var removeButton = new Button
        {
            Padding = new Thickness(8, 6, 8, 6),
            VerticalAlignment = VerticalAlignment.Center,
            Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
            BorderThickness = new Thickness(0),
            Content = new FontIcon { Glyph = "\uE74D", FontSize = 13 }
        };
        Grid.SetColumn(removeButton, 3);
        rowGrid.Children.Add(removeButton);

        var root = new Border
        {
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(12, 8, 12, 8),
            BorderThickness = new Thickness(1),
            Child = rowGrid
        };

        var visual = new AccountRowVisual
        {
            Root = root,
            Avatar = avatar,
            NameText = nameText,
            MembershipText = membershipText,
            ActiveBadge = activeBadge,
            ActiveBadgeText = activeBadgeText,
            SwitchButton = switchButton,
            RemoveButton = removeButton,
            Account = initialAccount
        };

        switchButton.Click += (_, _) => SwitchToAccount(visual.Account);
        removeButton.Click += async (_, _) =>
        {
            SavedAccountInfo current = visual.Account;
            string label = current.Nickname.Length > 0 ? current.Nickname : AppLanguage.Get("Account.NameNotSet");
            await ConfirmAndRemoveAccountAsync(current.Id, label);
        };

        return visual;
    }

    private static bool MatchesPanelChildren(Panel panel, IReadOnlyList<UIElement> target)
    {
        if (panel.Children.Count != target.Count) return false;
        for (int i = 0; i < target.Count; i++)
        {
            if (!ReferenceEquals(panel.Children[i], target[i]))
                return false;
        }
        return true;
    }

    private static void SyncPanelChildren(Panel panel, IReadOnlyList<UIElement> target)
    {
        if (MatchesPanelChildren(panel, target)) return;
        panel.Children.Clear();
        foreach (UIElement element in target)
            panel.Children.Add(element);
    }

    private static bool SyncSplitPanels(
        Panel firstPanel, IReadOnlyList<UIElement> firstTarget,
        Panel secondPanel, IReadOnlyList<UIElement> secondTarget)
    {
        bool firstUnchanged = MatchesPanelChildren(firstPanel, firstTarget);
        bool secondUnchanged = MatchesPanelChildren(secondPanel, secondTarget);
        if (firstUnchanged && secondUnchanged) return false;

        // 仅同容器内重排时使用 Move 原地移动，避免触发 PersonPicture 卸载/重载。
        if (!firstUnchanged && secondUnchanged && HasSameElementSet(firstPanel, firstTarget))
        {
            ReorderPanelInPlace(firstPanel, firstTarget);
            return true;
        }

        if (firstUnchanged && !secondUnchanged && HasSameElementSet(secondPanel, secondTarget))
        {
            ReorderPanelInPlace(secondPanel, secondTarget);
            return true;
        }

        // 跨容器移动或增删节点时先清空再按目标顺序挂载。
        if (!firstUnchanged) firstPanel.Children.Clear();
        if (!secondUnchanged) secondPanel.Children.Clear();

        if (!firstUnchanged)
        {
            foreach (UIElement element in firstTarget)
                firstPanel.Children.Add(element);
        }

        if (!secondUnchanged)
        {
            foreach (UIElement element in secondTarget)
                secondPanel.Children.Add(element);
        }

        return true;
    }

    private static bool HasSameElementSet(Panel panel, IReadOnlyList<UIElement> target)
    {
        if (panel.Children.Count != target.Count) return false;
        foreach (UIElement element in target)
        {
            if (!panel.Children.Contains(element))
                return false;
        }
        return true;
    }

    private static void ReorderPanelInPlace(Panel panel, IReadOnlyList<UIElement> target)
    {
        for (int i = 0; i < target.Count; i++)
        {
            int currentIndex = panel.Children.IndexOf(target[i]);
            if (currentIndex >= 0 && currentIndex != i)
                panel.Children.Move((uint)currentIndex, (uint)i);
        }
    }

    private double MeasureOverflowTargetHeight()
    {
        if (OverflowAccountsPanel.Children.Count == 0) return 0;

        double availableWidth = AccountsListRoot.ActualWidth > 0
            ? AccountsListRoot.ActualWidth
            : 600;
        OverflowAccountsPanel.Measure(new Windows.Foundation.Size(availableWidth, double.PositiveInfinity));
        return Math.Min(OverflowMaxHeight, Math.Ceiling(OverflowAccountsPanel.DesiredSize.Height));
    }

    private void UpdateOverflowVisibility(int overflowCount, bool animate = false)
    {
        bool hasOverflow = overflowCount > 0;
        ToggleOverflowAccountsButton.Visibility = hasOverflow ? Visibility.Visible : Visibility.Collapsed;

        if (!hasOverflow)
        {
            StopOverflowHeightAnimation();
            ToggleOverflowChevron.Rotation = 0f;
            OverflowAccountsHost.Height = 0;
            OverflowAccountsHost.Opacity = 0;
            OverflowAccountsHost.Visibility = Visibility.Collapsed;
            return;
        }

        ToggleOverflowAccountsText.Text = _accountsExpanded
            ? AppLanguage.Get("Account.CollapseMore")
            : AppLanguage.Format("Account.ExpandMore", overflowCount);
        ToggleOverflowChevron.Rotation = _accountsExpanded ? 180f : 0f;

        double targetHeight = _accountsExpanded ? MeasureOverflowTargetHeight() : 0;
        double targetOpacity = _accountsExpanded ? 1 : 0;

        if (!animate || !AccountsListRoot.IsLoaded)
        {
            StopOverflowHeightAnimation();
            OverflowAccountsHost.Height = targetHeight;
            OverflowAccountsHost.Opacity = targetOpacity;
            OverflowAccountsHost.Visibility = _accountsExpanded ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        StartOverflowHeightAnimation(targetHeight, targetOpacity);
    }

    private void StartOverflowHeightAnimation(double targetHeight, double targetOpacity)
    {
        double currentHeight = OverflowAccountsHost.Visibility == Visibility.Visible
            ? (double.IsNaN(OverflowAccountsHost.Height) ? OverflowAccountsHost.ActualHeight : OverflowAccountsHost.Height)
            : 0;
        double currentOpacity = OverflowAccountsHost.Visibility == Visibility.Visible
            ? OverflowAccountsHost.Opacity
            : 0;

        if (Math.Abs(currentHeight - targetHeight) < 0.5 && Math.Abs(currentOpacity - targetOpacity) < 0.02)
        {
            StopOverflowHeightAnimation();
            OverflowAccountsHost.Height = targetHeight;
            OverflowAccountsHost.Opacity = targetOpacity;
            OverflowAccountsHost.Visibility = targetHeight > 0 ? Visibility.Visible : Visibility.Collapsed;
            return;
        }

        OverflowAccountsHost.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        OverflowAccountsHost.Visibility = Visibility.Visible;
        OverflowAccountsHost.Height = currentHeight;
        OverflowAccountsHost.Opacity = currentOpacity;

        _overflowAnimStartHeight = currentHeight;
        _overflowAnimTargetHeight = targetHeight;
        _overflowAnimStartOpacity = currentOpacity;
        _overflowAnimTargetOpacity = targetOpacity;
        _overflowAnimStartTick = Environment.TickCount64;

        if (!_overflowHeightAnimating)
        {
            _overflowHeightAnimating = true;
            CompositionTarget.Rendering += OverflowHeightAnimation_Rendering;
        }
    }

    private void OverflowHeightAnimation_Rendering(object? sender, object e)
    {
        const double durationMs = 240.0;
        double elapsed = Environment.TickCount64 - _overflowAnimStartTick;
        double t = Math.Clamp(elapsed / durationMs, 0.0, 1.0);
        // 三次缓出，使上方账号卡片与下方内容卡片同步顺滑伸缩。
        double eased = 1.0 - Math.Pow(1.0 - t, 3.0);

        OverflowAccountsHost.Height = _overflowAnimStartHeight + (_overflowAnimTargetHeight - _overflowAnimStartHeight) * eased;
        OverflowAccountsHost.Opacity = _overflowAnimStartOpacity + (_overflowAnimTargetOpacity - _overflowAnimStartOpacity) * eased;

        if (t >= 1.0)
        {
            StopOverflowHeightAnimation();
            OverflowAccountsHost.Height = _overflowAnimTargetHeight;
            OverflowAccountsHost.Opacity = _overflowAnimTargetOpacity;
            OverflowAccountsHost.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            if (_overflowAnimTargetHeight <= 0.0)
                OverflowAccountsHost.Visibility = Visibility.Collapsed;
        }
    }

    private void StopOverflowHeightAnimation()
    {
        if (!_overflowHeightAnimating) return;
        _overflowHeightAnimating = false;
        CompositionTarget.Rendering -= OverflowHeightAnimation_Rendering;
    }

    private void ToggleOverflowAccountsButton_Click(object sender, RoutedEventArgs e)
    {
        int overflowCount = OverflowAccountsPanel.Children.Count;
        if (overflowCount == 0) return;

        _accountsExpanded = !_accountsExpanded;
        UpdateOverflowVisibility(overflowCount, animate: true);
    }

    private void SwitchToAccount(SavedAccountInfo account)
    {
        if (_addingAccount)
        {
            _addingAccount = false;
            _cookieTimer.Stop();
            UpdateAddAccountControls();
        }

        if (!CtripSession.SwitchAccount(account.Id))
            return;

        string label = account.Nickname.Length > 0 ? account.Nickname : AppLanguage.Get("Account.NameNotSet");
        if ((Application.Current as App)?.MainWindow is MainWindow mainWindow)
        {
            mainWindow.ShowGrowl(
                AppLanguage.Get("Account.SwitchedTitle"),
                AppLanguage.Format("Account.SwitchedMessage", label),
                InfoBarSeverity.Success);
        }
    }

    private async Task ConfirmAndRemoveAccountAsync(string accountId, string displayName)
    {
        if (_removeDialogOpen) return;

        _removeDialogOpen = true;
        try
        {
            if (await UiHelpers.ConfirmRemoveAccountAsync(XamlRoot, displayName))
                CtripSession.RemoveAccount(accountId);
        }
        finally
        {
            _removeDialogOpen = false;
        }
    }

    private void CtripSession_AccountsChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(() =>
        {
            UpdateAddAccountControls();
            UpdateAccountsStatusText();
            RebuildAccountsList();
        });
    }

    private void CtripSession_SessionChanged(object? sender, EventArgs e)
    {
        DispatcherQueue.TryEnqueue(HandleExternalSessionChanged);
    }

    private void HandleExternalSessionChanged()
    {
        if (_addingAccount) return;

        _statusOverride = null;
        _cookieSyncVersion++;
        _cookieSignature = "";
        _authSignature = CtripSession.CurrentAuthSignature;

        if (!CtripSession.IsSignedIn)
        {
            _isLoggedIn = false;
            _profileResolved = true;
            _profileStateKey = "Account.NotSignedIn";
            UpdateAddAccountControls();
            UpdateAccountsStatusText();
            RebuildAccountsList();
            UpdateAccountStage();
            return;
        }

        // 若 WebView2 已初始化，将新活跃账号的 Cookie 同步进去，保持内嵌网页与请求池一致。
        if (Browser.CoreWebView2 is CoreWebView2 core)
        {
            try
            {
                core.CookieManager.DeleteAllCookies();
                CtripSession.RestoreToWebView(core);
            }
            catch (Exception) { }
        }

        SavedAccountInfo? active = CtripSession.GetActiveAccount();
        bool hasCachedProfile = active is not null && active.Nickname.Length > 0;
        _isLoggedIn = true;
        _profileResolved = true;
        _profileStateKey = hasCachedProfile ? "Account.RestoredCookies" : "Account.ProfileLoading";
        UpdateAddAccountControls();
        UpdateAccountsStatusText();
        RebuildAccountsList();
        UpdateAccountStage();

        _ = LoadProfileAsync(silent: hasCachedProfile);
    }

    private void AccountPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_profileLoadStarted)
        {
            if (_builtAccountsTheme != ActualTheme)
                RebuildAccountsList();
            return;
        }
        _profileLoadStarted = true;

        if (_addingAccount)
        {
            UpdateAddAccountControls();
            UpdateAccountsStatusText();
            RebuildAccountsList();
            UpdateAccountStage();
            return;
        }

        if (CtripSession.RestoredCookieCount == 0 || !CtripSession.IsSignedIn)
        {
            _profileStateKey = "Account.NotSignedIn";
            _isLoggedIn = false;
            _profileResolved = true;
            ApplyLanguage();
            UpdateAccountStage();
            return;
        }

        SavedAccountInfo? active = CtripSession.GetActiveAccount();
        bool hasCachedProfile = active is not null && active.Nickname.Length > 0;
        _profileStateKey = hasCachedProfile ? "Account.RestoredCookies" : "Account.ProfileLoading";
        _isLoggedIn = hasCachedProfile;
        _profileResolved = hasCachedProfile;
        UpdateAddAccountControls();
        UpdateAccountsStatusText();
        RebuildAccountsList();
        UpdateAccountStage();

        // 接口请求放到首帧之后、低优先级执行，避免和页面初始化抢时间。
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => _ = LoadProfileAsync(silent: hasCachedProfile));
    }

    /// <summary>进入“添加新账号”流程：不清空已保存账号，只将下方 WebView2 切到干净的登录页。</summary>
    public void BeginAddAccount()
    {
        if (_addingAccount) return;

        _addingAccount = true;
        if (_accountsExpanded)
        {
            _accountsExpanded = false;
            UpdateOverflowVisibility(OverflowAccountsPanel.Children.Count, animate: true);
        }
        _statusOverride = null;
        _cookieSyncVersion++;
        _cookieSignature = "";
        _authSignature = "";
        _profileResolved = true;
        _webViewReady = false;
        UpdateAddAccountControls();
        UpdateAccountsStatusText();
        UpdateAccountStage();

        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                if (Browser.CoreWebView2 is CoreWebView2 core)
                {
                    core.CookieManager.DeleteAllCookies();
                    core.Navigate(AccountUrl);
                    if (!_cookieTimer.IsEnabled)
                        _cookieTimer.Start();
                }
            }
            catch (Exception ex)
            {
                ShowWebViewError(ex);
            }
        });
    }

    /// <summary>取消“添加新账号”，恢复当前活跃账号状态与 WebView2 Cookie。</summary>
    public void CancelAddAccount()
    {
        if (!_addingAccount) return;

        _addingAccount = false;
        _statusOverride = null;
        _cookieSyncVersion++;
        _cookieTimer.Stop();
        _cookieSignature = "";
        _authSignature = CtripSession.CurrentAuthSignature;

        if (Browser.CoreWebView2 is CoreWebView2 core)
        {
            try
            {
                core.CookieManager.DeleteAllCookies();
                CtripSession.RestoreToWebView(core);
            }
            catch (Exception) { }
        }

        _isLoggedIn = CtripSession.IsSignedIn;
        _profileResolved = true;
        _profileStateKey = _isLoggedIn ? "Account.RestoredCookies" : "Account.NotSignedIn";
        UpdateAddAccountControls();
        UpdateAccountsStatusText();
        RebuildAccountsList();
        UpdateAccountStage();
    }

    private void AddAccountButton_Click(object sender, RoutedEventArgs e)
    {
        if (_addingAccount)
            CancelAddAccount();
        else
            BeginAddAccount();
    }

    /// <summary>
    /// 加载阶段的状态切换：
    /// 处于添加账号模式时显示干净登录页；否则资料未就绪显示进度环，已登录显示提示卡片，未登录显示网页。
    /// </summary>
    private void UpdateAccountStage()
    {
        if (_isLoggedIn && !_addingAccount)
        {
            _cookieTimer.Stop();
            Browser.Opacity = 0;
            Browser.IsHitTestVisible = false;
            SetOverlayState(LoadingOverlay, visible: false);
            LoadingRing.IsActive = false;
            SetOverlayState(LoggedInHint, visible: true);
            LoggedInHint.IsHitTestVisible = true;
            return;
        }

        if (Browser.CoreWebView2 is not null && !_cookieTimer.IsEnabled)
            _cookieTimer.Start();

        SetOverlayState(LoggedInHint, visible: false);
        LoggedInHint.IsHitTestVisible = false;

        bool showBrowser = _profileResolved && _webViewReady;
        Browser.Opacity = showBrowser ? 1 : 0;
        Browser.IsHitTestVisible = showBrowser;
        SetOverlayState(LoadingOverlay, visible: !showBrowser);
        LoadingRing.IsActive = !showBrowser;
    }

    private void AccountContentGrid_Loaded(object sender, RoutedEventArgs e)
    {
        UiHelpers.PlayStaggeredVerticalEntrance(AccountContentGrid);
    }

    private static void SetOverlayState(UIElement element, bool visible)
    {
        element.Opacity = visible ? 1 : 0;
        element.Translation = visible ? Vector3.Zero : new Vector3(0, 8, 0);
    }

    /// <summary>
    /// 与价格监控页共用 CtripProfileService 的缓存，切页/重复进入不会重复请求。
    /// silent=true 表示后台刷新：不清空现有显示，避免界面闪烁。
    /// </summary>
    private async Task LoadProfileAsync(bool silent = false)
    {
        int version = ++_profileLoadVersion;
        try
        {
            CtripUserProfile? profile = await CtripProfileService.GetProfileAsync();
            if (version != _profileLoadVersion || _addingAccount) return;

            if (CtripSession.RestoredCookieCount == 0 || !CtripSession.IsSignedIn)
            {
                _isLoggedIn = false;
                _profileResolved = true;
                _profileStateKey = "Account.NotSignedIn";
                UpdateAccountsStatusText();
                RebuildAccountsList();
                UpdateAccountStage();
                return;
            }

            if (profile is null)
            {
                if (silent) return;
                _isLoggedIn = false;
                _profileResolved = true;
                _profileStateKey = "Account.ProfileUnavailable";
                UpdateAccountsStatusText();
                RebuildAccountsList();
                UpdateAccountStage();
                return;
            }

            _statusOverride = null;
            _isLoggedIn = true;
            _profileResolved = true;
            _profileStateKey = "Account.RestoredCookies";
            UpdateAddAccountControls();
            UpdateAccountsStatusText();
            RebuildAccountsList();
            UpdateAccountStage();
        }
        catch (Exception)
        {
            if (version != _profileLoadVersion || _addingAccount) return;

            if (CtripSession.RestoredCookieCount == 0 || !CtripSession.IsSignedIn)
            {
                _isLoggedIn = false;
                _profileResolved = true;
                _profileStateKey = "Account.NotSignedIn";
                UpdateAccountsStatusText();
                RebuildAccountsList();
                UpdateAccountStage();
                return;
            }
            if (silent) return;
            _isLoggedIn = false;
            _profileResolved = true;
            _profileStateKey = "Account.ProfileUnavailable";
            UpdateAccountsStatusText();
            RebuildAccountsList();
            UpdateAccountStage();
        }
    }

    /// <summary>登录后 Cookie 会连续变化（页面跳转、异步写入），防抖后静默刷新资料。</summary>
    private void QueueProfileRefresh()
    {
        int version = ++_profileRefreshVersion;
        int delay = _isLoggedIn ? 1000 : 300;
        _ = RefreshProfileAfterDelayAsync(version, delay);
    }

    private async Task RefreshProfileAfterDelayAsync(int version, int delayMilliseconds)
    {
        await Task.Delay(delayMilliseconds);
        if (version != _profileRefreshVersion || _addingAccount) return;

        await LoadProfileAsync(silent: true);
    }

    private void Browser_CoreWebView2Initialized(WebView2 sender, CoreWebView2InitializedEventArgs args)
    {
        if (args.Exception is not null)
        {
            _webViewReady = true;
            UpdateAccountStage();
            ShowWebViewError(args.Exception);
            return;
        }

        if (_sessionRestored) return;
        _sessionRestored = true;

        try
        {
            CoreWebView2 core = sender.CoreWebView2;

            // 第三方登录常用 window.open 弹出新窗口；接管到当前控件内，避免弹窗被丢弃导致无法跳转。
            core.NewWindowRequested += (_, e) =>
            {
                e.Handled = true;
                if (Uri.TryCreate(e.Uri, UriKind.Absolute, out Uri? target) && UiHelpers.IsHttpUri(target))
                    Browser.Source = target;
            };

            // 隐藏 WebView2 外层无效的根滚动条，保留页面内自身滚动容器。
            _ = core.AddScriptToExecuteOnDocumentCreatedAsync(HideOuterScrollbarScript);

            core.CookieManager.DeleteAllCookies();
            if (!_addingAccount)
                CtripSession.RestoreToWebView(core);

            core.Navigate(AccountUrl);
            _cookieTimer.Start();
        }
        catch (Exception exception)
        {
            ShowWebViewError(exception);
        }
    }

    private void Browser_NavigationStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out Uri? uri) || !UiHelpers.IsHttpUri(uri))
            args.Cancel = true;
    }

    private async void Browser_NavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
        if (args.IsSuccess && Browser.CoreWebView2 is CoreWebView2 core)
        {
            try { await core.ExecuteScriptAsync(HideOuterScrollbarScript); }
            catch (Exception) { }
        }

        _webViewReady = true;
        UpdateAccountStage();

        if (!args.IsSuccess) return;

        await SaveCookiesAsync();
    }

    private async void CookieTimer_Tick(object? sender, object e)
    {
        if (Browser.CoreWebView2 is null)
        {
            _cookieTimer.Stop();
            return;
        }

        await SaveCookiesAsync();
    }

    /// <summary>把 WebView2 里的携程 Cookie 同步到本机存储；添加账号模式下仅在检测到登录票据 cticket 后创建新槽位。</summary>
    private async Task SaveCookiesAsync()
    {
        CoreWebView2? core = Browser.CoreWebView2;
        if (core is null) return;

        int syncVersion = _cookieSyncVersion;
        bool addingMode = _addingAccount;
        try
        {
            IReadOnlyList<CoreWebView2Cookie> webCookies = await core.CookieManager.GetCookiesAsync(CookieUrl);
            if (syncVersion != _cookieSyncVersion || addingMode != _addingAccount) return;

            List<Cookie> cookies = new();
            foreach (CoreWebView2Cookie webCookie in webCookies)
            {
                if (CtripSession.IsCookieExpired(webCookie)) continue;
                cookies.Add(CtripSession.ToNetCookie(webCookie));
            }

            if (cookies.Count == 0) return;

            if (addingMode)
            {
                bool hasAuthTicket = cookies.Any(c =>
                    string.Equals(c.Name, "cticket", StringComparison.OrdinalIgnoreCase) &&
                    !string.IsNullOrWhiteSpace(c.Value));
                if (!hasAuthTicket) return;

                bool added = CtripSession.ReplaceCookies(cookies, createNewSlot: true);
                if (!added) return;

                _addingAccount = false;
                _cookieTimer.Stop();
                _cookieSignature = CtripSession.BuildCookieSignature(cookies);
                _authSignature = CtripSession.CurrentAuthSignature;
                _statusOverride = null;
                _isLoggedIn = true;
                _profileResolved = true;
                _profileStateKey = "Account.ProfileLoading";
                UpdateAddAccountControls();
                UpdateAccountsStatusText();
                RebuildAccountsList();
                UpdateAccountStage();

                if ((Application.Current as App)?.MainWindow is MainWindow mainWindow)
                {
                    mainWindow.ShowGrowl(
                        AppLanguage.Get("Account.AddedTitle"),
                        AppLanguage.Get("Account.AddedMessage"),
                        InfoBarSeverity.Success);
                }

                _ = LoadProfileAsync(silent: false);
                return;
            }

            string signature = CtripSession.BuildCookieSignature(cookies);
            if (signature == _cookieSignature) return;
            _cookieSignature = signature;

            // 只关心登录态 Cookie 的变化；页面加载时其它 Cookie 频繁变动不应触发资料刷新。
            string authSignature = CtripSession.BuildAuthSignature(cookies);
            bool authChanged = authSignature != _authSignature;
            _authSignature = authSignature;

            bool saved = CtripSession.ReplaceCookies(cookies);
            _statusOverride = saved ? null : AppLanguage.Get("Account.CookieSaveFailed");
            UpdateAccountsStatusText();

            // 只有登录态 Cookie 变化时才刷新（防抖 + 静默）。
            if (saved && authChanged)
                QueueProfileRefresh();
        }
        catch (Exception)
        {
            // 页面跳转期间读取 Cookie 可能失败，下一轮定时器会重试。
        }
    }

    private void ShowWebViewError(Exception exception)
    {
        string detail = $"0x{exception.HResult:X8}";
        if (!string.IsNullOrEmpty(exception.Message)) detail += " " + exception.Message;
        if (exception.InnerException is not null && !string.IsNullOrEmpty(exception.InnerException.Message))
            detail += " / " + exception.InnerException.Message;

        _statusOverride = exception.HResult == ErrorBusy
            ? AppLanguage.Get("Account.WebViewBusy")
            : AppLanguage.Get("Account.WebViewError") + " " + detail;
        UpdateAccountsStatusText();

        _webViewReady = true;
        UpdateAccountStage();
    }

    /// <summary>所有已保存账号都被移除/清空时，清空 WebView2 中的 Cookie 并重新加载登录页。</summary>
    public void ResetAfterSignOut()
    {
        _addingAccount = false;
        _statusOverride = null;
        _cookieSyncVersion++;
        _cookieSignature = "";
        _authSignature = "";
        _profileStateKey = "Account.NotSignedIn";
        CtripProfileService.Reset();

        // 退出后重新显示登录网页：先回到加载状态，等页面导航完成再展示。
        _isLoggedIn = false;
        _profileResolved = true;
        _webViewReady = false;
        ApplyLanguage();
        UpdateAccountStage();

        // 延后重置 WebView：避免与对话框关闭/正在进行的导航重入导致崩溃。
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                CoreWebView2? core = Browser.CoreWebView2;
                core?.CookieManager.DeleteAllCookies();
                core?.Navigate(AccountUrl);
            }
            catch (Exception)
            {
            }
        });
    }

    /// <summary>关闭窗口时释放浏览器进程，避免异常退出后残留 msedgewebview2.exe 占用用户数据目录。</summary>
    public void CloseBrowser()
    {
        _cookieTimer.Stop();
        try { Browser.Close(); } catch (Exception) { }
    }
}
