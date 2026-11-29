<p align="center">
  <img src="HotelPriceMonitor/Assets/Comment.png" width="112" alt="携程酒店价格监控" />
</p>

<h1 align="center">携程酒店价格监控</h1>

<p align="center">
  面向 Windows 10 / 11 的本地携程酒店房价查询、走势记录与降价提醒工具
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-yellow.svg" alt="License: MIT" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-0078D4.svg" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-11-512BD4.svg" alt=".NET 11" />
  <img src="https://img.shields.io/badge/UI-WinUI%203-0067C0.svg" alt="WinUI 3" />
</p>

<p align="center">
  <a href="https://get.microsoft.com/installer/download/9nmb8wt6nlf8?referrer=appbadge" target="_self">
    <img src="https://get.microsoft.com/images/zh-cn%20light.svg" width="190" alt="从 Microsoft Store 获取" />
  </a>
</p>

<p align="center">
  <a href="https://liu233c.github.io/HotelPriceMonitor/">项目主页</a> ·
  <a href="https://apps.microsoft.com/detail/9NMB8WT6NLF8">Microsoft Store</a> ·
  <a href="https://liu233c.github.io/HotelPriceMonitor/privacy.html">隐私政策</a> ·
  <a href="https://github.com/Liu233c/HotelPriceMonitor/issues">问题反馈</a>
</p>

> **非官方声明**：本项目为第三方开源桌面工具，与携程集团（Trip.com Group）无任何隶属或合作关系；“携程”及相关商标归其权利人所有。

---

## 简介

**HotelPriceMonitor（携程酒店价格监控）** 是一款运行于本地的 Windows 桌面应用（**目前仅支持携程酒店监控**），用于持续追踪携程酒店房型价格变化：

- 按酒店名称或 ID 检索房型、权益方案与实时报价，自动保留最近搜索记录
- 将关注的房型加入监控列表，按自定义分钟间隔自动轮询，并支持随时点击「立即刷新」
- 记录每次价格采样并绘制走势折线图，单独归档每次降价记录
- 价格低于预期阈值时，通过 Windows 系统通知（可选自定义提示音）、任务栏角标或 Gotify 发送提醒
- 支持多携程账号保存与一键切换，所有账号 Cookie、配置及历史数据均仅保留在本机

---

## 界面预览

### 查找房型

![查找房型：搜索酒店、查看房型与价格](docs/images/screenshot-find-rooms.png)

### 价格监控

![价格监控：价格曲线、预期价格与检测间隔](docs/images/screenshot-monitor.png)

### 消息推送

![消息推送：Windows 通知与 Gotify 设置](docs/images/screenshot-push.png)

> 截图中展示的酒店、价格与账号信息仅作示意。

---

## 主要功能

| 模块 | 说明 |
| --- | --- |
| **酒店检索与最近搜索** | 支持酒店名称联想或直接输入酒店 ID，自动缓存最近 3 条搜索记录；离店日期默认晚于入住一天 |
| **房型监控与立即刷新** | 支持同时关注多个酒店房型并独立设定预期价格；已登录状态下可随时手动触发「立即刷新」 |
| **价格曲线与降价历史** | 原生绘制价格走势图并标注目标价线与悬停时间；单独记录原价、现价与降幅，支持导出 CSV |
| **多账号保存与切换** | 支持在内嵌浏览器中登录并保存多个携程账号，在「账号管理」或左下角账号栏一键切换对比会员价 |
| **系统托盘与多通道提醒** | 支持 Windows 通知、自定义音频提醒、Gotify 推送与任务栏角标；可最小化至托盘后台监控并由托盘菜单启停 |
| **代理与外观设置** | 可选 HTTP / HTTPS 代理池（支持用户名密码，轮询 / 随机 / 故障转移）；支持浅色 / 深色 / 跟随系统主题及中英文切换 |

---

## 安装与使用

### 获取方式

- **Microsoft Store（推荐）**：前往 [Microsoft Store 商店页面](https://apps.microsoft.com/detail/9NMB8WT6NLF8) 安装。
- **GitHub Releases**：在 [Releases 页面](https://github.com/Liu233c/HotelPriceMonitor/releases) 获取构建产物。
- **环境要求**：Windows 10 1809（Build 17763）及以上系统（推荐 Windows 11），x64 架构，已安装 Microsoft Edge WebView2 Runtime（Windows 11 默认内置）。

### 快速上手

1. **同意隐私声明**：首次启动请阅读并点击「同意并继续」。
2. **登录账号**：进入「账号管理」，通过内嵌页面登录携程账号（可点击「+ 添加账号」维护多个账号；未登录时仅开放基础设置与历史浏览，查询和监控操作处于禁用状态）。
3. **查找并添加房型**：在「价格监控 → 查找房型」搜索酒店并获取数据，展开目标房型方案并点击「添加」加入监控列表。
4. **设置阈值与通知**：在「价格监控」右侧卡片设置预期价格、检测间隔（支持两位小数及 ±10% 随机波动），并在「消息推送」按需启用 Windows 通知或 Gotify 推送。
5. **开启监控**：在页面或系统托盘右键菜单点击「开启监控」。若需关闭主窗口后继续后台运行，可在「设置」中开启关闭至系统托盘。

---

## 数据与隐私

所有运行数据均保存在当前用户的本地目录中：

```text
%LOCALAPPDATA%\HotelPriceMonitor\
├─ settings.json               应用外观、语言、间隔、推送及窗口状态设置
├─ ctrip-accounts.dat          已保存的多账号会话与 Cookie（默认 DPAPI 加密，兼容迁移旧版 ctrip-session.dat）
├─ watched-rooms.json          已关注房型列表与历史价格采样
├─ price-drops.json            降价历史记录
├─ recent-hotel-searches.json  最近搜索的酒店（最多 3 条）
├─ proxies.json                代理池配置
├─ CtripWebView\               内嵌 WebView2 浏览器数据目录
├─ Logs\                       运行日志与错误报告
├─ onboarding.done             首次引导完成标记
└─ privacy-consent.txt         已同意的隐私政策版本号
```

- **本地优先**：不设开发者后台服务器，不上传任何账号凭据、监控列表或价格历史。
- **零第三方追踪**：不含广告、埋点统计或遥测 SDK。
- **可控清理**：可在应用内随时切换或移除账号、清空或关闭历史记录，也可退出应用后直接删除上述目录彻底清除。

完整隐私政策见 [PRIVACY.md](PRIVACY.md) 或 [在线页面](https://liu233c.github.io/HotelPriceMonitor/privacy.html)。

---

## 从源码构建

### 构建环境

- Windows 10 1809+ / Windows 11
- [.NET 11 SDK](https://dotnet.microsoft.com/)（仓库根目录 `global.json` 指定 `11.0.100`）
- Visual Studio 2026（含「Windows 应用开发」工作负载与 Windows SDK `10.0.19041`+，以及 Native AOT C++ 桌面开发工具链）

### 调试构建

```powershell
git clone https://github.com/Liu233c/HotelPriceMonitor.git
cd HotelPriceMonitor

dotnet build .\HotelPriceMonitor\HotelPriceMonitor.csproj -c Debug -p:Platform=x64 -p:AppxPackageSigningEnabled=false
```

也可直接用 Visual Studio 打开 `HotelPriceMonitor.slnx`，选择 `x64` 平台按 `F5` 运行调试。

### 发布构建

项目在 `Release` 配置下默认启用 Native AOT 与剪裁（`PublishAot=true`、`PublishTrimmed=true`），提供两套文件夹发布配置：

- **自包含文件夹**（包含 Windows App SDK 运行时，开箱即用）：
  ```powershell
  dotnet publish .\HotelPriceMonitor\HotelPriceMonitor.csproj -c Release -p:Platform=x64 -p:PublishProfile=ReleaseSelfContained
  ```
- **精简框架依赖文件夹**（体积更小，需目标系统已安装对应 Windows App Runtime）：
  ```powershell
  dotnet publish .\HotelPriceMonitor\HotelPriceMonitor.csproj -c Release -p:Platform=x64 -p:PublishProfile=ReleaseFrameworkDependent
  ```

> 发布产物请保留输出目录中的全部文件（包含 `HotelPriceMonitor.exe`、`.pri` 与资源文件），不要单独复制单个 `.exe` 移动到其他目录运行。

---

## 常见问题

**为什么无法点击「立即刷新」或「开启监控」？**  
未登录携程账号时查询、立即刷新与监控开关（含托盘右键菜单项）均会禁用；此外开启监控前需至少向监控列表添加 1 个房型。请先在「账号管理」完成登录。

**登录后界面仍未更新登录状态？**  
内嵌 WebView2 页面每 2 秒同步一次登录 Cookie；刚完成登录时稍候片刻即可自动识别。若 Cookie 已失效，请在「账号管理」重新登录或切换其他可用账号。

**Windows 通知或 Gotify 未收到提醒？**  
请确认已在「消息推送」开启对应开关，且 Windows「设置 → 系统 → 通知」允许本应用通知；使用 Gotify 时可先填妥服务器地址与 Token 并点击测试按钮核验连通性。

**如何彻底清理本地数据？**  
退出应用后删除 `%LOCALAPPDATA%\HotelPriceMonitor` 目录即可移除所有本地配置、加密凭据及缓存记录。

---

## 许可证与免责声明

- 本项目基于 [MIT License](LICENSE) 开源（`Copyright (c) 2026 Liu233c`）。
- 软件按“现状”提供，不作任何明示或暗示的担保；因第三方网页或接口变更导致的可用性波动，以及使用本工具产生的一切风险由使用者自行承担。
