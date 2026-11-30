using System.Collections.Generic;
using HotelPriceMonitor.Core;
using HotelPriceMonitor.Ctrip;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using System;
using System.Globalization;
using System.Linq;
using System.Threading;

namespace HotelPriceMonitor.Pages;

public sealed partial class SettingsPage : Page, ILocalizedPage
{
    private bool _isLoading = true;
    private bool _clearingHistory;
    private bool _proxyDialogOpen;

    public SettingsPage()
    {
        InitializeComponent();

        // 启动时从本地设置恢复界面，加载期间不触发保存。
        UiHelpers.SelectComboByTag(ThemeComboBox, AppSettings.Theme);
        UiHelpers.SelectComboByTag(LanguageComboBox, AppSettings.Language);

        HistoryToggle.IsOn = AppSettings.RecordHistory;
        ChartAnimationToggle.IsOn = AppSettings.ChartAnimation;
        BadgeNotificationToggle.IsOn = AppSettings.BadgeNotificationEnabled;
        EncryptCookiesToggle.IsOn = AppSettings.EncryptCookies;
        CloseToTrayToggle.IsOn = AppSettings.CloseToTray;
        ProxyPoolToggle.IsOn = ProxyPool.Config.Enabled;
        UiHelpers.SelectComboByTag(ProxyStrategyComboBox, ProxyPool.Config.Strategy.ToString());

        ApplyLanguage();

        _isLoading = false;
    }

    private void SettingsCardsPanel_Loaded(object sender, RoutedEventArgs e)
    {
        // 跳过页面标题（第 0 项），让分组标题与设置卡片逐个从下往上叠入。
        UiHelpers.PlayStaggeredVerticalEntrance(SettingsCardsPanel, skipCount: 1);
    }

    public void ApplyLanguage()
    {
        SettingsTitleText.Text = AppLanguage.Get("SettingsTitle.Text");
        AppearanceHeadingText.Text = AppLanguage.Get("AppearanceHeading.Text");
        HistoryHeadingText.Text = AppLanguage.Get("HistoryHeading.Text");
        ThemeCard.Header = AppLanguage.Get("ThemeSetting.Header");
        ThemeCard.Description = AppLanguage.Get("ThemeSetting.Description");
        LanguageCard.Header = AppLanguage.Get("LanguageSetting.Header");
        LanguageCard.Description = AppLanguage.Get("LanguageSetting.Description");
        HistoryToggleCard.Header = AppLanguage.Get("HistoryToggleCard.Header");
        HistoryToggleCard.Description = AppLanguage.Get("HistoryToggleCard.Description");
        ChartAnimationCard.Header = AppLanguage.Get("ChartAnimationCard.Header");
        ChartAnimationCard.Description = AppLanguage.Get("ChartAnimationCard.Description");
        ChartAnimationToggle.OnContent = AppLanguage.Get("ChartAnimation.OnContent");
        ChartAnimationToggle.OffContent = AppLanguage.Get("ChartAnimation.OffContent");
        BadgeNotificationCard.Header = AppLanguage.Get("BadgeNotificationCard.Header");
        BadgeNotificationCard.Description = AppLanguage.Get("BadgeNotificationCard.Description");
        BadgeNotificationToggle.OnContent = AppLanguage.Get("BadgeNotification.OnContent");
        BadgeNotificationToggle.OffContent = AppLanguage.Get("BadgeNotification.OffContent");
        HistoryToggle.OnContent = AppLanguage.Get("HistoryToggle.OnContent");
        HistoryToggle.OffContent = AppLanguage.Get("HistoryToggle.OffContent");
        ClearHistoryCard.Header = AppLanguage.Get("ClearHistoryCard.Header");
        ClearHistoryCard.Description = AppLanguage.Get("ClearHistoryCard.Description");
        ClearHistoryButton.Content = AppLanguage.Get("ClearHistoryButton.Content");
        ExportHistoryCard.Header = AppLanguage.Get("ExportHistoryCard.Header");
        ExportHistoryCard.Description = AppLanguage.Get("ExportHistoryCard.Description");
        ExportHistoryButton.Content = AppLanguage.Get("ExportHistoryButton.Content");
        SecurityHeadingText.Text = AppLanguage.Get("SecurityHeading.Text");
        CookieEncryptionCard.Header = AppLanguage.Get("CookieEncryptionCard.Header");
        CookieEncryptionCard.Description = AppLanguage.Get("CookieEncryptionCard.Description");
        EncryptCookiesToggle.OnContent = AppLanguage.Get("CookieEncryption.OnContent");
        EncryptCookiesToggle.OffContent = AppLanguage.Get("CookieEncryption.OffContent");
        CloseToTrayCard.Header = AppLanguage.Get("CloseToTrayCard.Header");
        CloseToTrayCard.Description = AppLanguage.Get("CloseToTrayCard.Description");
        CloseToTrayToggle.OnContent = AppLanguage.Get("CloseToTray.OnContent");
        CloseToTrayToggle.OffContent = AppLanguage.Get("CloseToTray.OffContent");
        NetworkHeadingText.Text = AppLanguage.Get("NetworkHeading.Text");
        ProxyPoolCard.Header = AppLanguage.Get("ProxyPoolCard.Header");
        ProxyPoolToggle.OnContent = AppLanguage.Get("ProxyPool.OnContent");
        ProxyPoolToggle.OffContent = AppLanguage.Get("ProxyPool.OffContent");
        ProxyStrategyCard.Header = AppLanguage.Get("ProxyStrategyCard.Header");
        ProxyStrategyCard.Description = AppLanguage.Get("ProxyStrategyCard.Description");
        ProxyNodesCard.Header = AppLanguage.Get("ProxyNodesCard.Header");
        ProxyNodesButton.Content = AppLanguage.Get("ProxyNodesButton.Content");
        UiHelpers.SetComboItemText(ProxyStrategyComboBox, "RoundRobin", "ProxyStrategy.RoundRobin");
        UiHelpers.SetComboItemText(ProxyStrategyComboBox, "Random", "ProxyStrategy.Random");
        UiHelpers.SetComboItemText(ProxyStrategyComboBox, "Failover", "ProxyStrategy.Failover");
        UpdateProxySummary();
        AboutHeadingText.Text = AppLanguage.Get("AboutHeading.Text");
        PrivacyCard.Header = AppLanguage.Get("PrivacyCard.Header");
        PrivacyCard.Description = AppLanguage.Get("PrivacyCard.Description");
        PrivacyButton.Content = AppLanguage.Get("PrivacyButton.Content");
        RepositoryCard.Header = AppLanguage.Get("RepositoryCard.Header");
        RepositoryCard.Description = AppLanguage.Get("RepositoryCard.Description");
        RepositoryButton.Content = AppLanguage.Get("RepositoryButton.Content");
        TestErrorCard.Header = AppLanguage.Get("TestErrorCard.Header");
        TestErrorCard.Description = AppLanguage.Get("TestErrorCard.Description");
        TestErrorButton.Content = AppLanguage.Get("TestErrorButton.Content");
        UiHelpers.SetComboItemText(ThemeComboBox, "Default", "ThemeSystem.Content");
        UiHelpers.SetComboItemText(ThemeComboBox, "Light", "ThemeLight.Content");
        UiHelpers.SetComboItemText(ThemeComboBox, "Dark", "ThemeDark.Content");
        UiHelpers.SetComboItemText(LanguageComboBox, "en-US", "LanguageEnglish.Content");
        UiHelpers.SetComboItemText(LanguageComboBox, "zh-CN", "LanguageChinese.Content");
    }

    private void UpdateProxySummary()
    {
        int validCount = ProxyPool.Config.Nodes.Count(node => node.IsValid);
        bool enabled = ProxyPoolToggle.IsOn;

        ProxyPoolCard.Description = enabled && validCount == 0
            ? AppLanguage.Get("ProxyPoolCard.NoNodesWarning")
            : AppLanguage.Get("ProxyPoolCard.Description");

        ProxyNodesCard.Description = validCount > 0
            ? AppLanguage.Format("ProxyNodesCard.CountDescription", validCount)
            : AppLanguage.Get("ProxyNodesCard.EmptyDescription");

        ProxyStrategyComboBox.IsEnabled = enabled;
    }

    private void ChartAnimationToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        AppSettings.SaveChartAnimation(ChartAnimationToggle.IsOn);
    }

    private void BadgeNotificationToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        AppSettings.SaveBadgeNotificationEnabled(BadgeNotificationToggle.IsOn);
        TaskbarBadgeService.SetEnabled(BadgeNotificationToggle.IsOn);
    }

    /// <summary>打开隐私政策网页。</summary>
    private async void PrivacyButton_Click(object sender, RoutedEventArgs e) =>
        await AppLinks.OpenAsync(AppLinks.PrivacyPolicy);

    /// <summary>打开 GitHub 项目仓库。</summary>
    private async void RepositoryButton_Click(object sender, RoutedEventArgs e) =>
        await AppLinks.OpenAsync(AppLinks.Repository);

    /// <summary>
    /// 测试按钮：故意抛出未捕获异常，完整走一遍全局错误处理（日志 → 弹窗 → 复制/GitHub 上报）。
    /// </summary>
    private void TestErrorButton_Click(object sender, RoutedEventArgs e)
    {
        throw new InvalidOperationException(
            "Simulated unexpected error: test button on the Settings page (this error is intentional).");
    }

    private async void ClearHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        // 防重入：连点会让 ContentDialog 二次 ShowAsync 抛异常，进而把应用直接打闪退。
        if (_clearingHistory) return;
        _clearingHistory = true;
        if (sender is Button clearButton) clearButton.IsEnabled = false;

        try
        {
        var dialog = new ContentDialog
        {
            XamlRoot = XamlRoot,
            Title = AppLanguage.Get("ClearHistoryCard.Header"),
            Content = AppLanguage.Get("ClearHistoryConfirm"),
            PrimaryButtonText = AppLanguage.Get("ClearHistoryButton.Content"),
            CloseButtonText = AppLanguage.Get("Common.Cancel"),
            DefaultButton = ContentDialogButton.Close
        };

        if (await UiHelpers.ShowAnimatedDialogAsync(dialog) != ContentDialogResult.Primary) return;

        WatchedRoomStore.ClearAllSamples();
        HistoryPage.RefreshFromStore();
        }
        finally
        {
            _clearingHistory = false;
            if (sender is Button restoreButton) restoreButton.IsEnabled = true;
        }
    }

    private async void ExportHistoryButton_Click(object sender, RoutedEventArgs e)
    {
        IReadOnlyList<HistoryRow> rows = HistoryExporter.BuildRows();
        if (rows.Count == 0)
        {
            if ((Application.Current as App)?.MainWindow is MainWindow warnWindow)
            {
                warnWindow.ShowGrowl(
                    AppLanguage.Get("ExportHistory.EmptyTitle"),
                    AppLanguage.Get("ExportHistory.EmptyMessage"),
                    InfoBarSeverity.Informational);
            }
            return;
        }

        var picker = new Windows.Storage.Pickers.FileSavePicker
        {
            SuggestedStartLocation = Windows.Storage.Pickers.PickerLocationId.DocumentsLibrary,
            SuggestedFileName = $"ctrip-history-{DateTime.Now:yyyyMMdd-HHmm}"
        };
        picker.FileTypeChoices.Add("CSV", new List<string> { ".csv" });

        WinRT.Interop.InitializeWithWindow.Initialize(
            picker, WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindowInstance));

        Windows.Storage.StorageFile? file = await picker.PickSaveFileAsync();
        if (file is null) return;

        await HistoryExporter.WriteCsvAsync(file.Path, rows);
        if ((Application.Current as App)?.MainWindow is MainWindow okWindow)
        {
            okWindow.ShowGrowl(
                AppLanguage.Get("ExportHistory.SuccessTitle"),
                AppLanguage.Format("ExportHistory.SuccessMessage", rows.Count),
                InfoBarSeverity.Success);
        }
    }

    private void HistoryToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (!_isLoading)
            AppSettings.SaveRecordHistory(HistoryToggle.IsOn);
    }

    /// <summary>切换 Cookie 是否加密保存，并按新格式立即重写本地会话文件。</summary>
    private void EncryptCookiesToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;

        AppSettings.SaveEncryptCookies(EncryptCookiesToggle.IsOn);
        CtripSession.Repersist();
    }

    private void CloseToTrayToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        AppSettings.SaveCloseToTray(CloseToTrayToggle.IsOn);
    }

    private void ProxyPoolToggle_Toggled(object sender, RoutedEventArgs e)
    {
        if (_isLoading) return;
        ProxyPool.SetEnabled(ProxyPoolToggle.IsOn);
        UpdateProxySummary();

        if (ProxyPoolToggle.IsOn && !ProxyPool.Config.Nodes.Any(node => node.IsValid))
        {
            if ((Application.Current as App)?.MainWindow is MainWindow mainWindow)
            {
                mainWindow.ShowGrowl(
                    AppLanguage.Get("ProxyPoolCard.NeedNodesTitle"),
                    AppLanguage.Get("ProxyPoolCard.NeedNodesMessage"),
                    InfoBarSeverity.Warning);
            }
        }
    }

    private void ProxyStrategyComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading) return;
        if (ProxyStrategyComboBox.SelectedItem is not ComboBoxItem { Tag: string tag }) return;
        if (!Enum.TryParse(tag, out ProxyStrategy strategy)) return;

        ProxyPool.SetStrategy(strategy);
    }

    /// <summary>代理节点管理：左侧列表（含草稿与删除），右侧表单带必填校验、端到端测试与防丢草稿。</summary>
    private async void ProxyNodesButton_Click(object sender, RoutedEventArgs e)
    {
        if (_proxyDialogOpen) return;
        _proxyDialogOpen = true;
        if (sender is Button openButton) openButton.IsEnabled = false;

        CancellationTokenSource? testCts = null;

        try
        {
            var working = ProxyPool.Config.Nodes.Select(CloneNode).ToList();
            var titles = new Dictionary<ProxyNode, TextBlock>();
            var rows = new Dictionary<ProxyNode, ListViewItem>();
            ProxyNode? draft = null;
            ListViewItem? draftRow = null;
            string draftPortText = "";
            string draftPassword = "";
            bool syncing = false;

            var list = new ListView
            {
                Width = 240,
                Height = 470,
                SelectionMode = ListViewSelectionMode.Single,
                VerticalAlignment = VerticalAlignment.Top,
                ItemContainerTransitions = new TransitionCollection
                {
                    new AddDeleteThemeTransition(),
                    new RepositionThemeTransition()
                }
            };

            var emptyHint = new TextBlock
            {
                Width = 220,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
                Text = AppLanguage.Get("ProxyDialog.EmptyHint")
            };

            void RefreshEmptyHint() =>
                emptyHint.Visibility = list.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

            const double FieldWidth = 240;

            var nameBox = new TextBox
            {
                Header = AppLanguage.Get("ProxyForm.Name"),
                PlaceholderText = AppLanguage.Get("ProxyForm.NamePlaceholder"),
                Width = FieldWidth
            };
            var schemeBox = new ComboBox { Header = AppLanguage.Get("ProxyForm.Scheme"), Width = FieldWidth };
            schemeBox.Items.Add(new ComboBoxItem { Content = "HTTP", Tag = nameof(ProxyScheme.Http) });
            schemeBox.Items.Add(new ComboBoxItem { Content = "HTTPS", Tag = nameof(ProxyScheme.Https) });
            schemeBox.SelectedIndex = 0;

            var hostBox = new TextBox
            {
                Header = AppLanguage.Get("ProxyForm.Host"),
                PlaceholderText = AppLanguage.Get("ProxyForm.HostPlaceholder"),
                Width = FieldWidth
            };
            var portBox = new TextBox
            {
                Header = AppLanguage.Get("ProxyForm.Port"),
                PlaceholderText = AppLanguage.Get("ProxyForm.PortPlaceholder"),
                MaxLength = 5,
                Width = FieldWidth,
                InputScope = new InputScope
                {
                    Names = { new InputScopeName(InputScopeNameValue.Number) }
                }
            };
            portBox.BeforeTextChanging += (_, args) =>
            {
                foreach (char ch in args.NewText)
                {
                    if (ch is < '0' or > '9')
                    {
                        args.Cancel = true;
                        return;
                    }
                }
            };

            var userBox = new TextBox
            {
                Header = AppLanguage.Get("ProxyForm.Username"),
                PlaceholderText = AppLanguage.Get("ProxyForm.UsernamePlaceholder"),
                Width = FieldWidth
            };
            var passBox = new PasswordBox
            {
                Header = AppLanguage.Get("ProxyForm.PasswordOptional"),
                Width = FieldWidth
            };
            var clearPasswordButton = new HyperlinkButton
            {
                Content = AppLanguage.Get("ProxyForm.ClearPassword"),
                Padding = new Thickness(0, 2, 0, 2),
                Visibility = Visibility.Collapsed
            };

            var addButton = new Button
            {
                Content = AppLanguage.Get("ProxyDialog.Add"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            Style? defaultButtonStyle = Application.Current.Resources.TryGetValue("DefaultButtonStyle", out object? defaultObj)
                ? defaultObj as Style
                : null;
            Style? accentButtonStyle = Application.Current.Resources.TryGetValue("AccentButtonStyle", out object? accentObj)
                ? accentObj as Style
                : defaultButtonStyle;

            var testButton = new Button
            {
                Content = AppLanguage.Get("ProxyDialog.Test"),
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Center
            };
            var status = new TextBlock
            {
                Width = FieldWidth,
                TextWrapping = TextWrapping.Wrap
            };

            var incompleteTip = new TeachingTip
            {
                Target = hostBox,
                Title = AppLanguage.Get("ProxyDialog.MissingTitle"),
                Subtitle = AppLanguage.Get("ProxyDialog.MissingBody"),
                PreferredPlacement = TeachingTipPlacementMode.Top,
                IsLightDismissEnabled = true,
                IsOpen = false
            };

            bool IsDraftNode(ProxyNode? node) => node is not null && ReferenceEquals(node, draft);

            bool DraftHasAnyInput() =>
                draft is not null &&
                (draft.HasAnyInput || draftPortText.Trim().Length > 0 || draftPassword.Length > 0);

            ProxyNode? SelectedNode() =>
                list.SelectedItem is ListViewItem { Tag: ProxyNode node } ? node : null;

            ProxyNode? CurrentTarget() => SelectedNode() ?? draft;

            string GetRowTitle(ProxyNode node) =>
                IsDraftNode(node) ? AppLanguage.Format("ProxyDialog.DraftBadge", node.DisplayName) : node.DisplayName;

            void UpdateDeleteButtons()
            {
                foreach (object item in list.Items)
                {
                    if (item is not ListViewItem row || row.Content is not Grid grid) continue;
                    bool selected = ReferenceEquals(list.SelectedItem, row);
                    foreach (UIElement child in grid.Children)
                    {
                        if (child is Button delete)
                            delete.Visibility = selected ? Visibility.Visible : Visibility.Collapsed;
                    }
                }
            }

            void UpdateFormHints(ProxyNode? node)
            {
                bool isDraft = IsDraftNode(node);
                addButton.Content = AppLanguage.Get(isDraft ? "ProxyDialog.CommitDraft" : "ProxyDialog.Add");
                if (isDraft)
                {
                    if (accentButtonStyle is not null)
                        addButton.Style = accentButtonStyle;
                }
                else if (defaultButtonStyle is not null)
                {
                    addButton.Style = defaultButtonStyle;
                }
                else
                {
                    addButton.ClearValue(FrameworkElement.StyleProperty);
                }

                if (!isDraft && node is { HasSavedPassword: true })
                {
                    passBox.Header = AppLanguage.Get("ProxyForm.PasswordOptional");
                    passBox.PlaceholderText = AppLanguage.Get("ProxyForm.PasswordSavedHint");
                    clearPasswordButton.Visibility = Visibility.Visible;
                }
                else
                {
                    passBox.Header = AppLanguage.Get("ProxyForm.PasswordOptional");
                    passBox.PlaceholderText = "";
                    clearPasswordButton.Visibility = Visibility.Collapsed;
                }
            }

            void FillForm(ProxyNode? node)
            {
                syncing = true;

                bool isDraft = IsDraftNode(node);
                nameBox.Text = node?.Name ?? "";
                schemeBox.SelectedIndex = node?.Scheme == ProxyScheme.Https ? 1 : 0;
                hostBox.Text = node?.Host ?? "";
                portBox.Text = isDraft
                    ? draftPortText
                    : (node is { Port: > 0 } ? node.Port.ToString(CultureInfo.InvariantCulture) : "");
                userBox.Text = node?.Username ?? "";
                passBox.Password = isDraft ? draftPassword : "";
                UpdateFormHints(node);

                syncing = false;
            }

            ProxyValidationError ValidateNodeInContext(ProxyNode node, bool isCurrentForm)
            {
                ProxyValidationError error = isCurrentForm
                    ? node.Validate(portBox.Text, passBox.Password.Length > 0)
                    : node.Validate();

                if (error != ProxyValidationError.None)
                    return error;

                if (ProxyPool.IsDuplicate(node, working, IsDraftNode(node) ? null : node))
                    return ProxyValidationError.DuplicateNode;

                return ProxyValidationError.None;
            }

            void ShowValidationError(ProxyValidationError error)
            {
                (FrameworkElement target, string titleKey, string bodyKey) = error switch
                {
                    ProxyValidationError.MissingHost => (hostBox, "ProxyDialog.MissingTitle", "ProxyDialog.MissingHost"),
                    ProxyValidationError.InvalidHost => (hostBox, "ProxyDialog.ErrorTitle", "ProxyDialog.InvalidHost"),
                    ProxyValidationError.MissingPort => (portBox, "ProxyDialog.MissingTitle", "ProxyDialog.MissingPort"),
                    ProxyValidationError.InvalidPort => (portBox, "ProxyDialog.ErrorTitle", "ProxyDialog.InvalidPort"),
                    ProxyValidationError.PasswordWithoutUsername => (userBox, "ProxyDialog.ErrorTitle", "ProxyDialog.PasswordWithoutUsername"),
                    ProxyValidationError.DuplicateNode => (hostBox, "ProxyDialog.DuplicateTitle", "ProxyDialog.DuplicateBody"),
                    _ => (hostBox, "ProxyDialog.MissingTitle", "ProxyDialog.Invalid")
                };

                incompleteTip.Target = target;
                incompleteTip.Title = AppLanguage.Get(titleKey);
                incompleteTip.Subtitle = AppLanguage.Get(bodyKey);
                incompleteTip.IsOpen = true;
                status.Text = AppLanguage.Get(bodyKey);
                target.Focus(FocusState.Programmatic);
            }

            ListViewItem CreateRow(ProxyNode node)
            {
                var title = new TextBlock
                {
                    Text = GetRowTitle(node),
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                titles[node] = title;

                var delete = new Button
                {
                    Content = new FontIcon { Glyph = "\uE74D", FontSize = 12 },
                    Padding = new Thickness(6),
                    Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent),
                    BorderThickness = new Thickness(0),
                    Visibility = Visibility.Collapsed
                };
                ToolTipService.SetToolTip(delete, AppLanguage.Get(IsDraftNode(node) ? "ProxyDialog.DiscardDraft" : "ProxyDialog.Delete"));

                var grid = new Grid { ColumnSpacing = 8 };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                grid.Children.Add(title);
                Grid.SetColumn(delete, 1);
                grid.Children.Add(delete);

                var row = new ListViewItem { Content = grid, Tag = node };
                rows[node] = row;

                delete.Click += (_, _) =>
                {
                    if (IsDraftNode(node))
                    {
                        draft = null;
                        draftRow = null;
                        draftPortText = "";
                        draftPassword = "";
                    }
                    else
                    {
                        working.Remove(node);
                    }

                    titles.Remove(node);
                    rows.Remove(node);
                    list.Items.Remove(row);

                    if (list.Items.Count > 0)
                    {
                        if (list.SelectedItem is null)
                            list.SelectedIndex = 0;
                    }
                    else
                    {
                        EnterDraftMode(focusHost: true);
                    }

                    UpdateDeleteButtons();
                    RefreshEmptyHint();
                    incompleteTip.IsOpen = false;
                };

                return row;
            }

            void RefreshDraftRowPresence()
            {
                if (draft is null) return;

                bool hasInput = DraftHasAnyInput();
                if (hasInput && draftRow is null)
                {
                    draftRow = CreateRow(draft);
                    list.Items.Add(draftRow);
                    syncing = true;
                    list.SelectedItem = draftRow;
                    syncing = false;
                    UpdateDeleteButtons();
                    RefreshEmptyHint();
                }
                else if (!hasInput && draftRow is not null)
                {
                    list.Items.Remove(draftRow);
                    titles.Remove(draft);
                    rows.Remove(draft);
                    draftRow = null;
                    UpdateDeleteButtons();
                    RefreshEmptyHint();
                }
            }

            void EnterDraftMode(bool focusHost)
            {
                if (draft is null)
                {
                    draft = new ProxyNode { Scheme = ProxyScheme.Http };
                    draftPortText = "";
                    draftPassword = "";
                }

                syncing = true;
                list.SelectedItem = draftRow;
                UpdateDeleteButtons();
                syncing = false;

                FillForm(draft);
                incompleteTip.IsOpen = false;
                status.Text = AppLanguage.Get(
                    ValidateNodeInContext(draft, true) == ProxyValidationError.None
                        ? "ProxyDialog.DraftReadyHint"
                        : "ProxyDialog.DraftHint");
                RefreshEmptyHint();

                if (focusHost)
                    hostBox.Focus(FocusState.Programmatic);
            }

            bool CommitDraft()
            {
                if (draft is null) return true;

                bool isCurrent = ReferenceEquals(CurrentTarget(), draft);
                ProxyValidationError error = ValidateNodeInContext(draft, isCurrent);
                if (error != ProxyValidationError.None)
                {
                    if (!isCurrent)
                        EnterDraftMode(focusHost: false);

                    ShowValidationError(error);
                    return false;
                }

                ProxyNode committed = draft;
                committed.Name = committed.Name.Trim();
                committed.Host = ProxyNode.NormalizeHost(committed.Host);
                committed.Username = committed.Username.Trim();
                if (draftPassword.Length > 0)
                    committed.Password = draftPassword;

                working.Add(committed);
                if (draftRow is null)
                {
                    draftRow = CreateRow(committed);
                    list.Items.Add(draftRow);
                }

                ListViewItem committedRow = draftRow;
                draft = null;
                draftRow = null;
                draftPortText = "";
                draftPassword = "";

                if (titles.TryGetValue(committed, out TextBlock? title))
                    title.Text = GetRowTitle(committed);
                if (committedRow.Content is Grid grid)
                {
                    foreach (UIElement child in grid.Children)
                    {
                        if (child is Button deleteBtn)
                            ToolTipService.SetToolTip(deleteBtn, AppLanguage.Get("ProxyDialog.Delete"));
                    }
                }

                syncing = true;
                list.SelectedItem = committedRow;
                syncing = false;

                UpdateDeleteButtons();
                UpdateFormHints(committed);
                RefreshEmptyHint();
                incompleteTip.IsOpen = false;
                status.Text = AppLanguage.Get("ProxyDialog.AddedHint");
                return true;
            }

            void ApplyFormToCurrent()
            {
                if (syncing) return;

                ProxyNode? node = CurrentTarget();
                if (node is null) return;

                bool isDraft = IsDraftNode(node);
                node.Name = nameBox.Text.Trim();
                node.Scheme = schemeBox.SelectedIndex == 1 ? ProxyScheme.Https : ProxyScheme.Http;
                node.Host = hostBox.Text.Trim();
                node.Username = userBox.Text.Trim();

                if (isDraft)
                    draftPortText = portBox.Text;

                node.Port = int.TryParse(portBox.Text.Trim(), out int port) ? port : 0;

                if (isDraft)
                {
                    draftPassword = passBox.Password;
                    node.Password = draftPassword;
                    RefreshDraftRowPresence();
                }
                else if (passBox.Password.Length > 0)
                {
                    node.Password = passBox.Password;
                }

                if (titles.TryGetValue(node, out TextBlock? title))
                    title.Text = GetRowTitle(node);

                incompleteTip.IsOpen = false;
                if (isDraft)
                {
                    status.Text = AppLanguage.Get(
                        ValidateNodeInContext(node, true) == ProxyValidationError.None
                            ? "ProxyDialog.DraftReadyHint"
                            : "ProxyDialog.DraftHint");
                }
                else
                {
                    status.Text = AppLanguage.Get("ProxyDialog.AutoHint");
                }
            }

            nameBox.TextChanged += (_, _) => ApplyFormToCurrent();
            hostBox.TextChanged += (_, _) =>
            {
                if (!syncing && ProxyNode.TryParseEndpoint(hostBox.Text, out ProxyScheme? parsedScheme, out string parsedHost, out int parsedPort))
                {
                    syncing = true;
                    if (parsedScheme.HasValue)
                        schemeBox.SelectedIndex = parsedScheme.Value == ProxyScheme.Https ? 1 : 0;
                    hostBox.Text = parsedHost;
                    hostBox.SelectionStart = parsedHost.Length;
                    if (parsedPort > 0)
                        portBox.Text = parsedPort.ToString(CultureInfo.InvariantCulture);
                    syncing = false;

                    ApplyFormToCurrent();
                    status.Text = AppLanguage.Get("ProxyDialog.DraftParsedHint");
                    return;
                }

                ApplyFormToCurrent();
            };
            portBox.TextChanged += (_, _) => ApplyFormToCurrent();
            userBox.TextChanged += (_, _) => ApplyFormToCurrent();
            passBox.PasswordChanged += (_, _) => ApplyFormToCurrent();
            schemeBox.SelectionChanged += (_, _) => ApplyFormToCurrent();

            clearPasswordButton.Click += (_, _) =>
            {
                ProxyNode? node = CurrentTarget();
                if (node is null || IsDraftNode(node)) return;

                node.PasswordProtected = "";
                syncing = true;
                passBox.Password = "";
                syncing = false;
                UpdateFormHints(node);
                incompleteTip.IsOpen = false;
                status.Text = AppLanguage.Get("ProxyDialog.PasswordClearedHint");
            };

            list.SelectionChanged += (_, _) =>
            {
                if (syncing) return;

                ProxyNode? selected = SelectedNode();
                if (selected is null)
                {
                    if (draft is not null)
                        EnterDraftMode(focusHost: false);
                    return;
                }

                if (!IsDraftNode(selected) && draft is not null && !DraftHasAnyInput())
                {
                    draft = null;
                    draftPortText = "";
                    draftPassword = "";
                }

                UpdateDeleteButtons();
                FillForm(selected);
                incompleteTip.IsOpen = false;

                status.Text = IsDraftNode(selected)
                    ? AppLanguage.Get(ValidateNodeInContext(selected, true) == ProxyValidationError.None
                        ? "ProxyDialog.DraftReadyHint"
                        : "ProxyDialog.DraftHint")
                    : AppLanguage.Get("ProxyDialog.AutoHint");
            };

            addButton.Click += (_, _) =>
            {
                ProxyNode? current = CurrentTarget();
                if (IsDraftNode(current))
                {
                    CommitDraft();
                    return;
                }

                if (current is not null)
                {
                    ProxyValidationError err = ValidateNodeInContext(current, true);
                    if (err != ProxyValidationError.None)
                    {
                        ShowValidationError(err);
                        return;
                    }
                }

                EnterDraftMode(focusHost: true);
            };

            testButton.Click += async (_, _) =>
            {
                ProxyNode? target = CurrentTarget();
                if (target is null)
                {
                    EnterDraftMode(focusHost: true);
                    return;
                }

                ProxyValidationError err = ValidateNodeInContext(target, true);
                if (err != ProxyValidationError.None)
                {
                    ShowValidationError(err);
                    return;
                }

                testCts?.Cancel();
                testCts?.Dispose();
                testCts = new CancellationTokenSource();
                CancellationToken token = testCts.Token;

                ProxyNode snapshot = CloneNode(target);
                testButton.IsEnabled = false;
                status.Text = AppLanguage.Get("ProxyDialog.Testing");

                try
                {
                    (bool ok, string detail) = await ProxyPool.TestAsync(snapshot, token);
                    if (!token.IsCancellationRequested)
                    {
                        status.Text = ok
                            ? AppLanguage.Format("ProxyDialog.TestOk", detail)
                            : AppLanguage.Format("ProxyDialog.TestFail", detail);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                finally
                {
                    testButton.IsEnabled = true;
                }
            };

            var form = new StackPanel
            {
                Spacing = 6,
                Width = FieldWidth,
                VerticalAlignment = VerticalAlignment.Top
            };
            form.Children.Add(nameBox);
            form.Children.Add(schemeBox);
            form.Children.Add(hostBox);
            form.Children.Add(portBox);
            form.Children.Add(userBox);
            form.Children.Add(passBox);
            form.Children.Add(clearPasswordButton);

            // 表单过高时内部滚动，底部按钮始终可见。
            var formScroll = new ScrollViewer
            {
                Content = form,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };

            // 两个按钮等宽平分表单宽度，左右自动对齐。
            var formButtons = new Grid
            {
                ColumnSpacing = 8,
                Margin = new Thickness(0, 8, 0, 0)
            };
            formButtons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            formButtons.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            formButtons.Children.Add(addButton);
            Grid.SetColumn(testButton, 1);
            formButtons.Children.Add(testButton);

            var footer = new StackPanel { Spacing = 6, Width = FieldWidth };
            footer.Children.Add(formButtons);
            footer.Children.Add(status);

            var listHost = new Grid
            {
                Width = 240,
                Height = 470,
                VerticalAlignment = VerticalAlignment.Top
            };
            listHost.Children.Add(list);
            listHost.Children.Add(emptyHint);

            var body = new Grid { ColumnSpacing = 16, Height = 470 };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            body.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            body.Children.Add(listHost);
            Grid.SetRowSpan(listHost, 2);

            Grid.SetColumn(formScroll, 1);
            body.Children.Add(formScroll);

            Grid.SetColumn(footer, 1);
            Grid.SetRow(footer, 1);
            body.Children.Add(footer);

            Grid.SetColumnSpan(incompleteTip, 2);
            Grid.SetRowSpan(incompleteTip, 2);
            body.Children.Add(incompleteTip);

            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot,
                RequestedTheme = UiHelpers.GetWindowRequestedTheme(),
                Title = AppLanguage.Get("ProxyDialog.Title"),
                Content = body,
                PrimaryButtonText = AppLanguage.Get("ProxyDialog.Save"),
                CloseButtonText = AppLanguage.Get("Common.Cancel"),
                DefaultButton = ContentDialogButton.Primary
            };

            void ApplyDialogThemeBrushes()
            {
                Brush? muted = UiHelpers.GetThemeBrush(dialog, "TextFillColorSecondaryBrush");
                emptyHint.Foreground = muted;
                status.Foreground = muted;
            }

            ApplyDialogThemeBrushes();
            dialog.ActualThemeChanged += (_, _) => ApplyDialogThemeBrushes();

            dialog.PrimaryButtonClick += (_, args) =>
            {
                // 若有非空草稿，先校验并转正；完全未填写的空草稿直接丢弃。
                if (draft is not null)
                {
                    if (DraftHasAnyInput())
                    {
                        if (!CommitDraft())
                        {
                            args.Cancel = true;
                            return;
                        }
                    }
                    else
                    {
                        draft = null;
                        draftRow = null;
                        draftPortText = "";
                        draftPassword = "";
                    }
                }

                // 逐个校验已存在列表中的节点，防止误删必填项或改出重复项后被静默丢弃。
                ProxyNode? current = SelectedNode();
                foreach (ProxyNode node in working)
                {
                    bool isCurrent = ReferenceEquals(node, current);
                    ProxyValidationError err = ValidateNodeInContext(node, isCurrent);
                    if (err == ProxyValidationError.None) continue;

                    if (!isCurrent && rows.TryGetValue(node, out ListViewItem? badRow))
                        list.SelectedItem = badRow;

                    ShowValidationError(err);
                    args.Cancel = true;
                    return;
                }
            };

            foreach (ProxyNode node in working)
                list.Items.Add(CreateRow(node));

            RefreshEmptyHint();
            if (list.Items.Count > 0)
                list.SelectedIndex = 0;
            else
                EnterDraftMode(focusHost: false);

            if (await UiHelpers.ShowAnimatedDialogAsync(dialog, closeOnMouseBack: true) != ContentDialogResult.Primary) return;

            ProxyPool.Save(new ProxyConfig
            {
                Enabled = ProxyPoolToggle.IsOn,
                Strategy = ProxyPool.Config.Strategy,
                Nodes = working
            });
            UpdateProxySummary();
        }
        finally
        {
            testCts?.Cancel();
            testCts?.Dispose();
            _proxyDialogOpen = false;
            if (sender is Button restoreButton) restoreButton.IsEnabled = true;
        }
    }
    private static ProxyNode CloneNode(ProxyNode node) => new()
    {
        Name = node.Name,
        Scheme = node.Scheme,
        Host = node.Host,
        Port = node.Port,
        Username = node.Username,
        PasswordProtected = node.PasswordProtected
    };


    private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || LanguageComboBox.SelectedItem is not ComboBoxItem item)
            return;
        AppLanguage.Set((string)item.Tag);
        (Application.Current as App)?.MainWindow?.DispatcherQueue.TryEnqueue(() =>
        {
            if ((Application.Current as App)?.MainWindow is MainWindow window)
                window.ApplyLanguage();
        });
    }

    private void ThemeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_isLoading || ThemeComboBox.SelectedItem is not ComboBoxItem item)
            return;

        string theme = (string)item.Tag;
        AppSettings.SaveTheme(theme);
        ElementTheme selectedTheme = theme switch
        {
            "Light" => ElementTheme.Light,
            "Dark" => ElementTheme.Dark,
            _ => ElementTheme.Default
        };
        if ((Application.Current as App)?.MainWindow is MainWindow window)
            window.ApplyTheme(selectedTheme);
    }
}

