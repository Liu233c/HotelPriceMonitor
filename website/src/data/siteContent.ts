import type {
  ChangelogItem,
  DownloadOption,
  FaqEntry,
  FeatureItem,
  ScreenshotSlide,
  StorageRow,
} from '../types/site';

export const REPO_URL = 'https://github.com/Liu233c/HotelPriceMonitor';
export const RELEASES_URL = 'https://github.com/Liu233c/HotelPriceMonitor/releases';
export const ISSUES_URL = 'https://github.com/Liu233c/HotelPriceMonitor/issues';
export const STORE_URL = 'https://apps.microsoft.com/detail/9NMB8WT6NLF8';
export const SELF_CONTAINED_URL =
  'https://github.com/Liu233c/HotelPriceMonitor/releases/download/v1.3.0/HotelPriceMonitor-1.3.0-win-x64-selfcontained.zip';
export const FRAMEWORK_DEP_URL =
  'https://github.com/Liu233c/HotelPriceMonitor/releases/download/v1.3.0/HotelPriceMonitor-1.3.0-win-x64-frameworkdependent.zip';
export const MSIX_SIDELOAD_URL =
  'https://github.com/Liu233c/HotelPriceMonitor/releases/download/v1.3.0/HotelPriceMonitor-1.3.0-win-x64-msix-sideload.zip';

export const APP_VERSION = 'v1.3.0';

export const HOME_STATS = [
  { value: 'Native AOT', label: '原生机器码编译启动' },
  { value: '100% 本地', label: '无服务器不上传凭据' },
  { value: '±10% 抖动', label: '可自定义区间防风控' },
  { value: '双语主题', label: 'WinUI 3 浅/深色自适应' },
];

export const SCREENSHOTS: ScreenshotSlide[] = [
  {
    id: 'find-rooms',
    tabLabel: '查找房型',
    title: '毫秒级检索酒店房型与权益方案',
    caption: '示例：上海浦东丽思卡尔顿酒店（ID: 346412）实时房型与取消/早餐政策展示',
    lightSrc: './images/screenshot-find-rooms.png',
    darkSrc: './images/screenshot-find-rooms-dark.png',
    alt: '携程酒店价格监控查找房型界面截图：展示上海浦东丽思卡尔顿酒店 346412 的房型卡片与权益方案',
    highlights: [
      '关键词联想 + 酒店 ID 直查 + 最近 3 条搜索历史缓存',
      '自动展开查看含早、免费取消、担保条件等细分方案并一键加入监控',
      '单/双列卡片随窗口宽度自动流畅重排，遵循 Fluent 2 原生设计语言',
    ],
  },
  {
    id: 'monitor',
    tabLabel: '价格监控',
    title: '纯 WinUI 3 自绘连续形变价格走势图',
    caption: 'v1.3.0 全新升级：切换房型时折线、数据点、目标线与坐标刻度连续平滑运动',
    lightSrc: './images/screenshot-monitor.png',
    darkSrc: './images/screenshot-monitor-dark.png',
    alt: '携程酒店价格监控走势图界面截图：展示上海浦东丽思卡尔顿酒店房型连续曲线、目标价虚线与上方汇总指标',
    highlights: [
      '切换关注房型时折线与 X/Y 轴刻度连续过渡，顶部仅滚动刷新价格数字',
      '放大数据点圆点（12px）与点上方价格字号（14px），目标达标状态一目了然',
      '支持滚轮缩放历史区间、左键拖拽浏览及悬停查看精确采样时间戳',
    ],
  },
  {
    id: 'push',
    tabLabel: '消息推送',
    title: 'Windows 本地通知、提示音与 Gotify 多通道提醒',
    caption: '价格低于预设预期价即刻触发桌面弹窗、自定义音频提示或私有 Gotify 推送',
    lightSrc: './images/screenshot-push.png',
    darkSrc: './images/screenshot-push-dark.png',
    alt: '携程酒店价格监控消息推送界面截图：展示本地 Windows 通知、提示音选择与 Gotify 推送配置',
    highlights: [
      '支持系统原生 Toast 通知（附带房型封面与直达操作）及自定义提示音播放',
      '可配置私有 Gotify 服务器地址、Token、优先级并内置连通性测试按钮',
      '消息推送与设置页面采用无阴影扁平卡片边框，信息层级清爽直观',
    ],
  },
];

export const FEATURES: FeatureItem[] = [
  {
    id: 'search',
    badge: '房型检索',
    title: '联想搜索与精细方案对比',
    description:
      '支持按酒店名称联想或直接输入酒店 ID（如 346412）查询房型、早餐份数、取消政策与会员价，快速添加关注的特定方案。',
    iconPath: 'M15.5 14h-.79l-.28-.27A6.47 6.47 0 0 0 16 9.5 6.5 6.5 0 1 0 9.5 16c1.61 0 3.09-.59 4.23-1.57l.27.28v.79l5 5 1.49-1.49-5-5zm-6 0C7.01 14 5 11.99 5 9.5S7.01 5 9.5 5 14 7.01 14 9.5 11.99 14 9.5 14z',
  },
  {
    id: 'chart',
    badge: '连续曲线',
    title: '原生矢量走势与连续形变动画',
    description:
      '零三方重型依赖的自绘 WinUI 3 图表：切换不同房型时折线与坐标平滑过渡到新位置，支持目标虚线、历史平移缩放与悬停读数。',
    iconPath: 'M3.5 18.49l6-6.01 4 4L22 6.92l-1.41-1.41-7.09 7.97-4-4L2 16.99z',
  },
  {
    id: 'accounts',
    badge: '多账号对比',
    title: '多携程账号保存与一键切换',
    description:
      '通过内置 WebView2 登录并托管多个携程账号，一键切换即可实时重查当前酒店房价，轻松对比不同会员等级的真实报价。',
    iconPath: 'M16 11c1.66 0 2.99-1.34 2.99-3S17.66 5 16 5s-3 1.34-3 3 1.34 3 3 3zm-8 0c1.66 0 2.99-1.34 2.99-3S9.66 5 8 5 5 6.34 5 8s1.34 3 3 3zm0 2c-2.33 0-7 1.17-7 3.5V19h14v-2.5c0-2.33-4.67-3.5-7-3.5zm8 0c-.29 0-.62.02-.97.05 1.16.84 1.97 1.97 1.97 3.45V19h6v-2.5c0-2.33-4.67-3.5-7-3.5z',
  },
  {
    id: 'alerts',
    badge: '降价提醒',
    title: '阈值检测与多通道即时触达',
    description:
      '支持两位小数分钟间隔与 ±10% 随机抖动；跌破预期价格时同步更新任务栏角标、系统托盘通知、自定义提示音与 Gotify。',
    iconPath: 'M12 22c1.1 0 2-.9 2-2h-4a2 2 0 0 0 2 2zm6-6v-5c0-3.07-1.63-5.64-4.5-6.32V4c0-.83-.67-1.5-1.5-1.5s-1.5.67-1.5 1.5v.68C7.64 5.36 6 7.92 6 11v5l-2 2v1h16v-1l-2-2z',
  },
  {
    id: 'proxy',
    badge: '代理与托盘',
    title: 'HTTP/HTTPS 代理池与后台托盘',
    description:
      '内置自定义代理池（支持账号密码 DPAPI 加密与轮询/随机/顺序切换策略），支持关闭主窗口后最小化到托盘静默运行。',
    iconPath: 'M19.35 10.04A7.49 7.49 0 0 0 12 4C9.11 4 6.6 5.64 5.35 8.04A5.994 5.994 0 0 0 0 14c0 3.31 2.69 6 6 6h13c2.76 0 5-2.24 5-5 0-2.64-2.05-4.78-4.65-4.96z',
  },
  {
    id: 'privacy',
    badge: '安全透明',
    title: '纯本机存储与 Native AOT 精简',
    description:
      '无任何开发者服务器与遥测 SDK，登录凭据默认经 Windows DPAPI 加密保存；Release 全线启用 Native AOT 并剔除冗余 AI/ML 组件。',
    iconPath: 'M12 1L3 5v6c0 5.55 3.84 10.74 9 12 5.16-1.26 9-6.45 9-12V5l-9-4zm0 10.99h7c-.53 4.12-3.28 7.79-7 8.94V12H5V6.3l7-3.11v8.8z',
  },
];

export const DOWNLOAD_OPTIONS: DownloadOption[] = [
  {
    id: 'selfcontained',
    title: 'GitHub 自包含便携版 (x64)',
    subtitle: '解压即用，内置 Windows App SDK 与 Native AOT 运行时',
    badge: '⭐ 最推荐下载',
    recommended: true,
    meta: 'HotelPriceMonitor-1.3.0-win-x64-selfcontained.zip · 约 29.5 MB',
    href: SELF_CONTAINED_URL,
    ctaLabel: '立即下载自包含版',
  },
  {
    id: 'store',
    title: 'Microsoft Store 官方商店',
    subtitle: '由微软商店签发安装与自动更新，集成系统级安全校验',
    badge: '商店渠道',
    meta: 'Windows 10 (1809+) / Windows 11 · 自动托管更新',
    href: STORE_URL,
    ctaLabel: '前往 Microsoft Store',
  },
  {
    id: 'frameworkdependent',
    title: '精简非自包含版 (x64)',
    subtitle: '极小体积便携压缩包，需本机已安装 Windows App Runtime 2.x',
    meta: 'HotelPriceMonitor-1.3.0-win-x64-frameworkdependent.zip · 约 7.6 MB',
    href: FRAMEWORK_DEP_URL,
    ctaLabel: '下载精简版',
  },
  {
    id: 'sideload',
    title: 'MSIX 侧载安装包 (x64)',
    subtitle: '内含自包含 `.msix`、自签名 `.cer` 证书与 `Install.ps1` 脚本',
    meta: 'HotelPriceMonitor-1.3.0-win-x64-msix-sideload.zip · 约 29.7 MB',
    href: MSIX_SIDELOAD_URL,
    ctaLabel: '下载 MSIX 侧载包',
  },
];

export const CHANGELOGS: ChangelogItem[] = [
  {
    version: 'v1.3.0',
    date: '2026-11-29',
    tagUrl: 'https://github.com/Liu233c/HotelPriceMonitor/releases/tag/v1.3.0',
    highlights: [
      '切换关注房型时折线、数据点、目标线与 X/Y 坐标刻度支持连续平滑形变动画',
      '图表上方汇总条（当前 / 最低 / 最高 / 距目标还差）仅滚动刷新数字，静态文字保持静止不闪烁',
      '放大图表数据点圆点尺寸（12px）与点上方价格数字字号（14px），读数更清晰',
      '统一浅色模式下“已达标 / 已低于目标”柔和绿色徽章，并取消消息推送与设置页卡片阴影',
    ],
  },
  {
    version: 'v1.2.8',
    date: '2026-11-29',
    tagUrl: 'https://github.com/Liu233c/HotelPriceMonitor/releases/tag/v1.2.8',
    highlights: [
      '项目更名为 HotelPriceMonitor，专注携程酒店监控体验与 Native AOT 全链路发布工作流',
      '新增多账号管理与 DPAPI 加密持久化，支持切换账号实时重查并对比会员价',
      '用纯 WinUI 3 原生矢量图表替代三方重型依赖，支持历史平移、滚轮缩放与悬停卡片',
      '新增自定义 HTTP/HTTPS 代理池、任务栏状态角标及未捕获异常复制上报弹窗',
    ],
  },
];

export const HOME_FAQS: FaqEntry[] = [
  {
    id: 'faq-platform',
    question: '目前支持哪些酒店预订平台？与携程官方有关联吗？',
    answer:
      '本应用目前仅支持携程（Ctrip）酒店房型检索与价格监控。它是一款独立的第三方开源 Windows 桌面工具，与携程集团（Trip.com Group）无任何隶属或合作关系。',
  },
  {
    id: 'faq-download',
    question: 'GitHub Releases 里的三个压缩包应该选哪一个？',
    answer:
      '最推荐普通用户下载带「selfcontained」标识的压缩包（HotelPriceMonitor-*-win-x64-selfcontained.zip），无需配置证书或额外安装运行库，解压后直接运行 HotelPriceMonitor.exe 即可。如果系统已安装 Windows App Runtime 2.x 且追求极致体积，可选 frameworkdependent 版；如需微软商店安装更新可前往 Microsoft Store。',
  },
  {
    id: 'faq-login',
    question: '为什么必须先在“账号管理”里登录携程账号？',
    answer:
      '携程房型列表与会员实时报价依赖有效会话 Cookie，且通过你自己的本地账号发起请求更符合正常会员价格展示。你的账号密码只会在内嵌 Edge WebView2 官网登录页输入，本程序不会读取或上传密码，登录 Cookie 默认使用当前 Windows 用户的 DPAPI 加密存储在本地。',
  },
  {
    id: 'faq-data',
    question: '如何迁移或彻底删除本机存储的全部监控数据？',
    answer:
      '所有数据均存放在当前用户的 %LOCALAPPDATA%\\HotelPriceMonitor\\ 目录下（不含云同步）。退出程序后直接删除该目录即可彻底清除所有 Cookie、代理配置与价格历史记录。',
  },
];

export const STORAGE_ROWS_ZH: StorageRow[] = [
  { path: 'ctrip-accounts.dat', purpose: '已保存的多账号会话元数据与登录 Cookie（兼容迁移旧版 ctrip-session.dat）', encryption: '默认 Windows DPAPI 加密' },
  { path: 'watched-rooms.json', purpose: '已关注房型列表、预期价格阈值与采样价格历史', encryption: '本机用户目录明文 JSON' },
  { path: 'price-drops.json', purpose: '触发提醒后的历史降价记录与已推送状态', encryption: '本机用户目录明文 JSON' },
  { path: 'recent-hotel-searches.json', purpose: '最近搜索的酒店名称与酒店 ID 缓存（最多 3 条）', encryption: '本机用户目录明文 JSON' },
  { path: 'proxies.json', purpose: '自定义代理池节点地址、策略与代理认证密码', encryption: '密码字段经 DPAPI 加密' },
  { path: 'settings.json', purpose: '主题、语言、检测间隔、图表动画、通知开关与窗口尺寸', encryption: '本机用户目录明文 JSON' },
  { path: 'CtripWebView\\', purpose: '内嵌 Microsoft Edge WebView2 浏览器运行缓存与存储', encryption: '由 WebView2 运行时管理' },
  { path: 'Logs\\', purpose: '本机运行日志与异常诊断文本（仅在本地保留，供用户自查或手动上报）', encryption: '本地日志（导出时常见敏感字段脱敏）' },
  { path: 'onboarding.done / privacy-consent.txt', purpose: '首次引导完成标记与当前已同意的隐私政策版本号', encryption: '本机状态标记文件' },
];

export const STORAGE_ROWS_EN: StorageRow[] = [
  { path: 'ctrip-accounts.dat', purpose: 'Saved multi-account session metadata and sign-in cookies (migrates legacy ctrip-session.dat)', encryption: 'Windows DPAPI encrypted by default' },
  { path: 'watched-rooms.json', purpose: 'Monitored room list, target price thresholds, and historical price samples', encryption: 'Local user-profile JSON' },
  { path: 'price-drops.json', purpose: 'Recorded price drops and notification delivery status', encryption: 'Local user-profile JSON' },
  { path: 'recent-hotel-searches.json', purpose: 'Recent hotel search history cache (up to 3 items)', encryption: 'Local user-profile JSON' },
  { path: 'proxies.json', purpose: 'Custom proxy pool nodes, selection strategy, and proxy credentials', encryption: 'Passwords encrypted with DPAPI' },
  { path: 'settings.json', purpose: 'Theme, language, check interval, chart animation, alerts, and window bounds', encryption: 'Local user-profile JSON' },
  { path: 'CtripWebView\\', purpose: 'Embedded Microsoft Edge WebView2 browser cache and storage', encryption: 'Managed by WebView2 runtime' },
  { path: 'Logs\\', purpose: 'Local diagnostic logs and error reports (retained locally unless manually shared)', encryption: 'Local logs (common secrets redacted on view/copy)' },
  { path: 'onboarding.done / privacy-consent.txt', purpose: 'First-run tour completion flag and accepted privacy policy version', encryption: 'Local state marker files' },
];
