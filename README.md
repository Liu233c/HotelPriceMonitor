<p align="center">
  <img src="ctripHotelMonitor/Assets/Comment.png" width="120" alt="ctripHotelMonitor" />
</p>

<h1 align="center">携程酒店价格监控</h1>

<p align="center">
  Windows 桌面端的携程酒店价格查询、降价历史与价格提醒工具
</p>

<p align="center">
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-yellow.svg" alt="License: MIT" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%20%2F%2011-blue.svg" alt="Platform" />
  <img src="https://img.shields.io/badge/.NET-11-512BD4.svg" alt=".NET 11" />
  <img src="https://img.shields.io/badge/UI-WinUI%203-0067C0.svg" alt="WinUI 3" />
</p>

<p align="center">
  <a href="https://get.microsoft.com/installer/download/9nmb8wt6nlf8?referrer=appbadge" target="_self" >
    <img src="https://get.microsoft.com/images/zh-cn%20light.svg" width="200"/>
  </a>
</p>

<p align="center">
  <a href="https://liu233c.github.io/ctripHotelMonitor/">项目主页</a> ·
  <a href="https://apps.microsoft.com/detail/9NMB8WT6NLF8">Microsoft Store</a> ·
  <a href="https://liu233c.github.io/ctripHotelMonitor/privacy.html">隐私政策</a> ·
  <a href="https://github.com/Liu233c/ctripHotelMonitor/issues">问题反馈</a>
</p>

> **非官方工具**：本项目是第三方开源软件，与携程集团（Trip.com Group）没有任何关系。“携程”及相关商标归其权利人所有。

---

## 简介

**ctripHotelMonitor** 是一个基于 WinUI 3 的本地桌面应用，用于持续关注携程酒店房型价格波动：

- 输入酒店名称或 ID，选择入住日期，即可查看房型和价格
- 把关注的房型加入监控列表，应用按设定间隔自动查询
- 每次查询都会记录价格，生成价格曲线
- 单独记录每一次降价（原价、现价、降幅、时间）
- 设置预期价格，价格达标时通过 Windows 通知或 Gotify 提醒

登录 Cookie、监控配置、价格历史都保存在本地，不会上传到任何服务器。

## 界面预览

### 查找房型

![查找房型：搜索酒店、查看房型与价格](docs/images/screenshot-find-rooms.png)

### 价格监控

![价格监控：价格曲线、预期价格与检测间隔](docs/images/screenshot-monitor.png)

### 消息推送

![消息推送：Windows 通知与 Gotify 设置](docs/images/screenshot-push.png)

> 截图中的酒店、价格与账号信息仅作示例。

## 功能特性

| 功能 | 说明 |
| --- | --- |
| 酒店搜索 | 支持酒店名称或酒店 ID，选中建议后自动填入名称与 ID |
| 日期选择 | 入住/离店日期；离店留空时默认住一晚 |
| 房型列表 | 展示房型名称、价格、政策与权益方案 |
| 多房型监控 | 可添加多个房型，随时切换查看 |
| 价格曲线 | 记录每次采样，曲线展示价格走势，支持悬停查看完整时间 |
| 降价历史 | 记录价格下降的采样：原价、现价、降幅、时间 |
| 预期价格 | 低于目标价时提醒；同一价格不会重复提醒 |
| 灵活间隔 | 以分钟为单位，支持两位小数与可选随机波动 |
| Windows 通知 | 本地系统通知，支持托盘常驻 |
| Gotify 推送 | 可配置自己的 Gotify 服务器、Token 与优先级 |
| 历史记录 | 可开关价格采样记录，支持导出 CSV（Excel 可打开） |
| 本地数据 | 登录 Cookie 默认 DPAPI 加密，数据仅保存在本机 |
| 界面 | 浅色/深色主题、简体中文/英文、系统托盘图标 |

## 系统要求

- **操作系统**：Windows 10 1809（build 17763）或更高版本，推荐 Windows 11
- **架构**：x64（项目同时支持 x86 / ARM64，可按需构建）
- **运行时**：Microsoft Edge WebView2 Runtime（Windows 11 通常已内置；Windows 10 一般随 Edge 安装）

## 安装与运行

### 方式一：从源码构建（当前推荐）

见下方[从源码构建](#从源码构建)。

### 方式二：Microsoft Store

<a href="https://apps.microsoft.com/detail/9NMB8WT6NLF8">
  <img src="https://get.microsoft.com/images/zh-cn%20light.svg" width="200" alt="从 Microsoft Store 获取" />
</a>

商店页面：

https://apps.microsoft.com/detail/9NMB8WT6NLF8

### 方式三：GitHub Releases

https://github.com/Liu233c/ctripHotelMonitor/releases

> 也可以从 [Microsoft Store](https://apps.microsoft.com/detail/9NMB8WT6NLF8) 安装正式版本；GitHub Releases 主要提供源码与构建产物。

## 使用指南

1. **登录携程账号**  
   打开「账号管理」，在内嵌浏览器中完成携程登录。应用只保存登录后的 Cookie（默认 DPAPI 加密），不会读取或保存密码。

2. **查询酒店**  
   在「价格监控 → 查找房型」中输入酒店名称或 ID，选择入住/离店日期，点击「获取数据」。

3. **添加监控**  
   在房型列表中点击「添加」，房型会出现在「价格监控」视图的已添加列表里。

4. **设置预期价格**  
   在价格监控视图右侧填写预期价格。价格低于该值时，应用会触发提醒。

5. **开启监控**  
   点击「开启监控」，应用会按检测间隔自动查询。关闭窗口会退出应用，监控也会停止；需要常驻时可保持窗口运行。

6. **查看结果**  
   - 「价格监控」：价格曲线、当前价格、预期价格、检测间隔
   - 「降价历史」：只显示价格下降的记录，可清空
   - 「设置 → 历史记录」：开启/关闭采样记录、导出 CSV、清空历史

首次启动会弹出隐私政策对话框，点击「同意并继续」后才能使用；不同意会直接退出。

## 通知设置

### Windows 通知

在「消息推送」页开启 Windows 通知，并确保系统「设置 → 系统 → 通知」中允许本应用发送通知。

### Gotify 推送

1. 在「消息推送」中填写 Gotify 服务器地址（例如 `https://gotify.example.com`）和应用 Token
2. 设置优先级（0–10）
3. 使用「测试推送」验证
4. 开启 Gotify 通知开关

价格提醒内容包含酒店、房型与价格。Gotify 服务器由你自行提供，应用不会把数据发送到开发者服务器。

## 数据与隐私

### 数据保存位置

```
%LOCALAPPDATA%\ctripHotelMonitor\
├─ watched-rooms.json   已添加房型与价格采样
├─ price-drops.json     降价历史
├─ ctrip-session.dat    携程登录 Cookie（默认 DPAPI 加密）
├─ CtripWebView\        WebView2 浏览器数据
├─ onboarding.done      首次引导完成标记
└─ privacy-consent.txt  隐私政策同意版本
```

部分设置通过 Windows App SDK 的本地设置保存；若不可用会退回 `settings.json`。

### 隐私承诺

- 没有开发者运营的服务器，不上传账号、监控配置或价格历史
- 不含广告、统计、埋点或崩溃上报 SDK
- 登录 Cookie 默认使用 Windows DPAPI 加密
- 可随时退出登录、清空降价记录、清空历史，或直接删除数据目录

完整说明见 [PRIVACY.md](PRIVACY.md)，在线版本：

https://liu233c.github.io/ctripHotelMonitor/privacy.html

## 从源码构建

### 环境要求

- Windows 10 1809+ / Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- Visual Studio 2026（或支持 .NET 10 的 Visual Studio 2022），安装「Windows 应用开发」工作负载
- Windows 10 SDK 10.0.19041 或更高
- Microsoft Edge WebView2 Runtime

### 克隆与还原

```powershell
git clone https://github.com/Liu233c/ctripHotelMonitor.git
cd ctripHotelMonitor

msbuild .\ctripHotelMonitor\ctripHotelMonitor.csproj /t:Restore
```

### 调试构建

```powershell
msbuild .\ctripHotelMonitor\ctripHotelMonitor.csproj /p:Configuration=Debug /p:Platform=x64
```

输出：

```
ctripHotelMonitor\bin\x64\Debug\net10.0-windows10.0.19041.0\ctripHotelMonitor.exe
```

也可以直接用 Visual Studio 打开 `ctripHotelMonitor.slnx`，选择 `x64` 后 F5 运行。

### 发布构建（非打包）

```powershell
msbuild .\ctripHotelMonitor\ctripHotelMonitor.csproj `
  /t:Publish /p:Configuration=Release /p:Platform=x64 `
  /p:PublishProfile=ReleaseSelfContained `
  /p:PublishDir=C:\path\to\output\
```

项目自带两个发布配置：

- `ReleaseSelfContained.pubxml`：推荐。`.NET` 运行时和 Windows App SDK 都随应用输出，目标机器无需预装运行时
- `ReleaseFrameworkDependent.pubxml`：体积小，但要求目标机器已安装 Windows App Runtime 2.6 与 .NET 10 运行时；缺少任一运行时会**在进入托管代码前直接退出**（没有日志、也没有错误弹窗）

发布时请不要开启裁剪或 Native AOT，项目默认已关闭：

```xml
<PublishTrimmed>false</PublishTrimmed>
<PublishAot>false</PublishAot>
<PublishSingleFile>false</PublishSingleFile>
```

> WinUI 3 的 XAML 解析依赖完整的 WinRT 类型元数据与内置类型转换器（例如把
> `ResourceDictionary.Source` 的字符串转换成 `Windows.Foundation.Uri`）。
> IL 裁剪会删掉这些只在 XAML 里用到的类型，导致部分机器启动时抛
> `XamlParseException`，或被包装成 `TypeInitializationException`
> （参考 [microsoft-ui-xaml#10020](https://github.com/microsoft/microsoft-ui-xaml/issues/10020)）。
> 因此本项目默认不裁剪、不使用 Native AOT；发布产物必须拷贝**整个文件夹**，
> 只拷 `ctripHotelMonitor.exe` 会因为缺少同目录的 `.pri`、`Microsoft.UI.Xaml` 等资源而启动失败。


## 项目结构

```
ctripHotelMonitor/
├─ ctripHotelMonitor.slnx          解决方案
├─ LICENSE                         MIT 许可证
├─ PRIVACY.md                      隐私政策
├─ docs/                           GitHub Pages（隐私政策、项目主页）
└─ ctripHotelMonitor/
   ├─ App.xaml / App.xaml.cs       应用入口
   ├─ MainWindow.xaml / .cs        主窗口、导航、托盘、引导、隐私对话框
   ├─ Package.appxmanifest         MSIX 清单
   ├─ ctripHotelMonitor.csproj     项目与打包配置
   ├─ Assets/                      图标与图片资源
   ├─ Core/                        设置、本地存储、会话、降价记录、隐私同意
   ├─ Ctrip/                       携程接口、Cookie、酒店/房型模型
   ├─ Push/                        Windows 通知、Gotify、价格提醒
   ├─ Strings/                     中英文资源
   └─ Pages/
      ├─ PriceMonitorPage          价格监控（查找房型 / 监控视图）
      ├─ PriceHistoryChart         价格曲线
      ├─ HistoryPage               降价历史
      ├─ AccountManagementPage     账号管理（WebView2 登录）
      ├─ PushPage                  消息推送设置
      └─ SettingsPage              设置 / 关于
```

## 技术栈

| 组件 | 用途 |
| --- | --- |
| [.NET 10](https://dotnet.microsoft.com/) | 运行时与基础库 |
| [WinUI 3 / Windows App SDK](https://learn.microsoft.com/windows/apps/winui/winui3/) | 桌面 UI 与窗口管理 |
| 本地自研 WinUI 控件（`Controls/`） | SettingsCard、Card、ElementGroup、SelectorBarSegmented、Growl、SystemTrayIcon |
| [LiveCharts2](https://github.com/beto-rodriguez/LiveCharts2) | 价格曲线 |
| [CommunityToolkit DataGrid](https://github.com/CommunityToolkit/WindowsCommunityToolkit) | 降价历史表格 |
| [Microsoft Edge WebView2](https://learn.microsoft.com/microsoft-edge/webview2/) | 携程登录与浏览器数据 |
| [Microsoft.Windows.CsWin32](https://github.com/microsoft/CsWin32) | Win32 API 调用 |
| System.Text.Json | 本地数据序列化 |

## 版本与发布

- 版本遵循语义化版本：`MAJOR.MINOR.PATCH`
- Git 标签：`v1.2.3`
- `Package.appxmanifest` 使用四段版本：`1.2.3.0`
- 每次向 Microsoft Store 提交时，包版本必须大于上次已发布版本（例如 `1.2.3.1`）

发布流程建议：

```powershell
git tag -a v1.2.3 -m "v1.2.3"
git push --tags

msbuild .\ctripHotelMonitor\ctripHotelMonitor.csproj `
  /p:Configuration=Release /p:Platform=x64 /p:PackageBuild=true
```

## 常见问题

**登录后仍显示未登录？**  
WebView2 的 Cookie 会每秒同步一次；如果刚登录，等几秒或重新打开账号页。仍不行时退出后重新登录。

**获取数据失败 / 价格为空？**  
携程接口可能调整，或登录状态已过期。重新登录后再试；也可能是酒店/日期没有可售房型。

**Windows 通知不弹？**  
检查「设置 → 系统 → 通知」是否允许本应用；应用需要保持运行。Windows 10 还需确认通知助手未被关闭。

**Gotify 收不到？**  
检查服务器地址、Token、优先级和网络连通性；可用「测试推送」验证。HTTP 服务器可能被系统或网络策略拦截。

**数据存在哪里？如何彻底删除？**  
所有数据在 `%LOCALAPPDATA%\ctripHotelMonitor`。退出应用后删除该目录即可；也可以在应用内退出登录、清空历史/降价记录。

**安装包为什么比较大？**  
自包含发布包含 .NET 与 Windows App SDK 运行时，因此体积较大；可使用框架依赖发布，但要求系统已安装对应运行时。

## 贡献

欢迎通过 [Issues](https://github.com/Liu233c/ctripHotelMonitor/issues) 反馈问题，或提交 Pull Request。

- 提交前请确保 `Debug` 与 `Release` 构建通过
- 保持现有代码风格与中英文资源同步
- 不要在代码或提交中放入 Cookie、Token、账号等敏感信息
- UI 改动请附截图或说明

## 许可证

本项目使用 [MIT License](LICENSE)。

```
Copyright (c) 2026 Liu233c
```

## 免责声明

- 本项目是非官方第三方工具，与携程集团无隶属或合作关系
- “携程”及相关商标、服务归其权利人所有
- 携程接口可能随时调整，应用不保证始终可用
- 使用本应用查询价格、登录账号所产生的风险由使用者自行承担
- 软件按“现状”提供，不提供任何明示或暗示的担保
