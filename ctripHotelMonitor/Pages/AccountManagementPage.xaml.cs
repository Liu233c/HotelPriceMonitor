using ctripHotelMonitor.Core;
using ctripHotelMonitor.Ctrip;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace ctripHotelMonitor.Pages;

/// <summary>
/// 账号管理页：WebView2 负责登录与 Cookie 同步；右上角账号资料直接调用携程接口
/// （CtripProfileService，带进程内缓存），不再注入脚本抓页面 DOM。
/// </summary>
public sealed partial class AccountManagementPage : Page, ILocalizedPage
{
    private const string AccountUrl = "https://m.ctrip.com/webapp/h5myinfo/accounts";
    private const string CookieUrl = "https://m.ctrip.com/";

    /// <summary>ERROR_BUSY：WebView2 用户数据目录被另一个浏览器进程占用。</summary>
    private const int ErrorBusy = unchecked((int)0x800700AA);

    private readonly DispatcherTimer _cookieTimer = new() { Interval = TimeSpan.FromSeconds(1) };

    private bool _sessionRestored;
    private bool _profileLoadStarted;
    private string _cookieSignature = "";
    private string _authSignature = "";
    private string _displayedName = "";
    private string _displayedAvatar = "";
    private string _displayedLevel = "";
    private string _appliedAvatar = "";
    private string _profileStateKey = "Account.NotSignedIn";
    private int _cookieSyncVersion;
    private int _profileRefreshVersion;

    /// <summary>WebView2 是否已经完成一次导航（成功或失败）。</summary>
    private bool _webViewReady;

    /// <summary>账号资料接口是否已经有结果（成功或失败）。</summary>
    private bool _profileResolved;

    /// <summary>本机 Cookie 是否能成功登录；能登录时不展示网页。</summary>
    private bool _isLoggedIn;

    public AccountManagementPage()
    {
        InitializeComponent();
        NavigationCacheMode = Microsoft.UI.Xaml.Navigation.NavigationCacheMode.Required;

        Browser.CoreWebView2Initialized += Browser_CoreWebView2Initialized;
        Browser.NavigationStarting += Browser_NavigationStarting;
        Browser.NavigationCompleted += Browser_NavigationCompleted;
        _cookieTimer.Tick += CookieTimer_Tick;

        ApplyLanguage();
        Loaded += AccountPage_Loaded;
    }

    public void ApplyLanguage()
    {
        PageTitle.Text = AppLanguage.Get("AccountManagementTitle.Text");
        ProfileCard.Header = AppLanguage.Get("Account.ProfileHeader");
        SignOutButton.Content = AppLanguage.Get("Account.SignOut");
        LoadingText.Text = AppLanguage.Get("Account.LoadingWebView");
        LoggedInHintText.Text = AppLanguage.Get("Account.LoggedInHint");
        ApplyProfileState();
        SignOutButton.IsEnabled = CtripSession.IsSignedIn;
    }

    /// <summary>账号资料显示状态（加载中 / 未登录 / 接口不可用 / 已登录）。</summary>
    private void ApplyProfileState()
    {
        switch (_profileStateKey)
        {
            case "Account.ProfileLoading":
                ProfileCard.Description = AppLanguage.Get("Account.ProfileLoading");
                AccountNameText.Text = AppLanguage.Get("Account.ProfileLoading");
                MembershipText.Text = AppLanguage.Get("Account.ProfileLoading");
                break;
            case "Account.RestoredCookies":
                ProfileCard.Description = AppLanguage.Format("Account.RestoredCookies", CtripSession.RestoredCookieCount);
                AccountNameText.Text = _displayedName.Length > 0
                    ? _displayedName
                    : AppLanguage.Get("Account.NameNotSet");
                MembershipText.Text = _displayedLevel.Length > 0
                    ? AppLanguage.Format("Account.Membership", _displayedLevel)
                    : AppLanguage.Get("Account.MembershipUnknown");
                break;
            default:
                ProfileCard.Description = AppLanguage.Get(_profileStateKey);

                // 已登录但没读到用户名时显示“未设置用户名”；只有真的没登录才显示“尚未登录”。
                AccountNameText.Text = AppLanguage.Get(
                    _profileStateKey == "Account.NotSignedIn" ? "Account.NotSignedIn" : "Account.NameNotSet");
                MembershipText.Text = AppLanguage.Get("Account.MembershipUnknown");
                break;
        }

        AccountAvatar.DisplayName = _displayedName;

        // 头像地址没变就不重设，避免静默刷新时重新加载图片造成闪烁。
        if (_displayedAvatar == _appliedAvatar) return;
        _appliedAvatar = _displayedAvatar;
        if (_displayedAvatar.Length > 0)
            UiHelpers.SetProfilePicture(AccountAvatar, _displayedAvatar);
        else
            AccountAvatar.ProfilePicture = null;
    }

    private void AccountPage_Loaded(object sender, RoutedEventArgs e)
    {
        if (_profileLoadStarted) return;
        _profileLoadStarted = true;

        if (CtripSession.RestoredCookieCount == 0)
        {
            _profileStateKey = "Account.NotSignedIn";
            _isLoggedIn = false;
            _profileResolved = true;
            ApplyLanguage();
            UpdateAccountStage();
            return;
        }

        _profileStateKey = "Account.ProfileLoading";
        ApplyProfileState();
        UpdateAccountStage();

        // 接口请求放到首帧之后、低优先级执行，避免和页面初始化抢时间。
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () => _ = LoadProfileAsync());
    }

    /// <summary>
    /// 加载阶段的状态切换：
    /// 资料还没结果时只显示进度环；确认已登录时隐藏网页、显示“已登录”提示；
    /// 资料确认不可用（未登录）并且网页加载完成后才显示登录页。
    /// </summary>
    private void UpdateAccountStage()
    {
        if (_isLoggedIn)
        {
            Browser.Opacity = 0;
            Browser.IsHitTestVisible = false;
            LoadingOverlay.Visibility = Visibility.Collapsed;
            LoggedInHint.Visibility = Visibility.Visible;
            return;
        }

        LoggedInHint.Visibility = Visibility.Collapsed;

        bool showBrowser = _profileResolved && _webViewReady;
        Browser.Opacity = showBrowser ? 1 : 0;
        Browser.IsHitTestVisible = showBrowser;
        LoadingOverlay.Visibility = showBrowser ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>
    /// 与价格监控页共用 CtripProfileService 的缓存，切页/重复进入不会重复请求。
    /// silent=true 表示登录后的后台刷新：不清空现有显示，避免界面闪烁。
    /// </summary>
    private async Task LoadProfileAsync(bool silent = false)
    {
        try
        {
            CtripUserProfile? profile = await CtripProfileService.GetProfileAsync();
            if (CtripSession.RestoredCookieCount == 0)
            {
                _isLoggedIn = false;
                _profileResolved = true;
                UpdateAccountStage();
                return;
            }

            if (profile is null)
            {
                if (silent) return;
                _isLoggedIn = false;
                _profileResolved = true;
                _profileStateKey = "Account.ProfileUnavailable";
                ApplyProfileState();
                UpdateAccountStage();
                return;
            }

            _displayedName = profile.Nickname;
            _displayedLevel = profile.Level;
            _displayedAvatar = profile.AvatarUrl;
            _isLoggedIn = true;
            _profileResolved = true;
            _profileStateKey = "Account.RestoredCookies";
            ApplyProfileState();
            UpdateAccountStage();
        }
        catch (Exception)
        {
            if (CtripSession.RestoredCookieCount == 0)
            {
                _isLoggedIn = false;
                _profileResolved = true;
                UpdateAccountStage();
                return;
            }
            if (silent) return;
            _isLoggedIn = false;
            _profileResolved = true;
            _profileStateKey = "Account.ProfileUnavailable";
            ApplyProfileState();
            UpdateAccountStage();
        }
    }

    /// <summary>
    /// 登录后 Cookie 会连续变化（页面跳转、异步写入），这里做防抖：
    /// 等安静一段时间后只刷新一次，并且是静默刷新，不闪“载入中”。
    /// </summary>
    private void QueueProfileRefresh()
    {
        int version = ++_profileRefreshVersion;

        // 刚登录时尽快拉一次资料（300ms 防抖）；已经是登录状态的 Cookie 刷新则放宽到 1 秒。
        int delay = _isLoggedIn ? 1000 : 300;
        _ = RefreshProfileAfterDelayAsync(version, delay);
    }

    private async Task RefreshProfileAfterDelayAsync(int version, int delayMilliseconds)
    {
        await Task.Delay(delayMilliseconds);
        if (version != _profileRefreshVersion) return;

        CtripProfileService.Reset();
        await LoadProfileAsync(silent: true);
    }

    /// <summary>
    /// CoreWebView2 就绪后先清空并恢复本机保存的登录 Cookie，再用 Source 导航到携程账号页；
    /// 初始化失败时显示可读提示，而不是解引用 null 抛异常。
    /// </summary>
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

            core.CookieManager.DeleteAllCookies();
            CtripSession.RestoreToWebView(core);

   Browser.Source = new Uri(AccountUrl);
            _cookieTimer.Start();
        }
        catch (Exception exception)
        {
            ShowWebViewError(exception);
        }
    }

    /// <summary>
    /// 导航过滤：只拦截非 http/https 的跳转。
    /// 第三方登录（微信 / QQ / 支付宝等）需要跳到外部域名，不能像以前那样限定 ctrip.com。
    /// </summary>
    private void Browser_NavigationStarting(WebView2 sender, CoreWebView2NavigationStartingEventArgs args)
    {
        if (!Uri.TryCreate(args.Uri, UriKind.Absolute, out Uri? uri) || !UiHelpers.IsHttpUri(uri))
            args.Cancel = true;
    }

    private async void Browser_NavigationCompleted(WebView2 sender, CoreWebView2NavigationCompletedEventArgs args)
    {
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

    /// <summary>把 WebView2 里的携程 Cookie 同步到本机存储，保证下次启动仍是登录状态。</summary>
    private async Task SaveCookiesAsync()
    {
        CoreWebView2? core = Browser.CoreWebView2;
        if (core is null) return;

        int syncVersion = _cookieSyncVersion;
        try
        {
            IReadOnlyList<CoreWebView2Cookie> webCookies = await core.CookieManager.GetCookiesAsync(CookieUrl);
            if (syncVersion != _cookieSyncVersion) return;

            List<Cookie> cookies = new();
            foreach (CoreWebView2Cookie webCookie in webCookies)
            {
                if (CtripSession.IsCookieExpired(webCookie)) continue;
                cookies.Add(CtripSession.ToNetCookie(webCookie));
            }

            string signature = CtripSession.BuildCookieSignature(cookies);

            if (cookies.Count == 0 || signature == _cookieSignature) return;
            _cookieSignature = signature;

            // 只关心登录态 Cookie 的变化；页面加载时其它 Cookie 频繁变动不应触发资料刷新。
            string authSignature = CtripSession.BuildAuthSignature(cookies);
            bool authChanged = authSignature != _authSignature;
            _authSignature = authSignature;

            bool saved = CtripSession.ReplaceCookies(cookies);
            ProfileCard.Description = saved
                ? AppLanguage.Format("Account.SavedCookies", cookies.Count)
                : AppLanguage.Get("Account.CookieSaveFailed");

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

        ProfileCard.Description = exception.HResult == ErrorBusy
            ? AppLanguage.Get("Account.WebViewBusy")
            : AppLanguage.Get("Account.WebViewError") + " " + detail;

        _webViewReady = true;
        UpdateAccountStage();
    }

    /// <summary>退出登录：清空 WebView2 中的 Cookie 并重新加载账号页。</summary>
    public void ResetAfterSignOut()
    {
        _cookieSyncVersion++;
        _cookieSignature = "";
        _authSignature = "";
        _displayedName = _displayedAvatar = _displayedLevel = "";
        _appliedAvatar = "";
        _profileStateKey = "Account.NotSignedIn";
        CtripProfileService.Reset();
        AccountAvatar.DisplayName = "";
        AccountAvatar.ProfilePicture = null;

        // 退出后重新显示登录网页：先回到加载状态，等页面导航完成再展示。
        _isLoggedIn = false;
        _profileResolved = true;
        _webViewReady = false;
        UpdateAccountStage();

        ApplyLanguage();

        // 延后重置 WebView：避免与对话框关闭/正在进行的导航重入导致崩溃。
        DispatcherQueue.TryEnqueue(() =>
        {
            try
            {
                CoreWebView2? core = Browser.CoreWebView2;
                core?.CookieManager.DeleteAllCookies();
                if (core is not null)
                    Browser.Source = new Uri(AccountUrl);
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

    private bool _signOutDialogOpen;

    private async void SignOutButton_Click(object sender, RoutedEventArgs e)
    {
        if (_signOutDialogOpen) return;

        _signOutDialogOpen = true;
        SignOutButton.IsEnabled = false;
        try
        {
            if (await UiHelpers.ConfirmSignOutAsync(XamlRoot))
                CtripSession.Clear();
        }
        finally
        {
            _signOutDialogOpen = false;
            SignOutButton.IsEnabled = CtripSession.IsSignedIn;
        }
    }
}
