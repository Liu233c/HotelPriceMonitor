# Copilot Instructions

## 项目指南
- 本项目为 .NET 10 WinUI 3 应用。
- 价格监控页同级面板切换使用 WinUI 自带的 `ContentThemeTransition`，通过水平偏移实现左右切换动画，不使用自定义 Storyboard；其它顶层 Frame 导航保持普通导航。
- 用户偏好简单的 code-behind 实现，不使用 MVVM。
- 页面布局遵循 WinUI 设计规范，优先使用 DevWinUI/WinUI 控件和主题资源，不做自绘。
- 中英文文案统一使用 resw，默认中文。

## 产品上下文
- 这是携程酒店价格监控应用，页面包括价格监控、账号管理、历史记录、消息推送和设置。
- 价格监控页用 `SelectorBarSegmented` 切换查找房型与价格监控；页面控件排版、卡片和图片呈现需保持一致并遵循 WinUI 规范。
- 设置项涉及语言、主题、监控间隔与推送；添加或调整功能时优先沿用现有页面、资源和控件模式。

## 参考文档
- [Windows 应用设计指南](https://learn.microsoft.com/zh-cn/windows/apps/design/)
- [WinUI Gallery TitleBar 示例](https://github.com/microsoft/WinUI-Gallery/tree/main/WinUIGallery/Samples/TitleBar)
- [NavigationView 控件](https://learn.microsoft.com/zh-cn/windows/apps/develop/ui/controls/navigationview)
- [DevWinUI QuickStart](https://ghost1372.github.io/QuickStart/DevWinUIQuickStart)
- [Windows App SDK 本地化字符串（MRT Core）](https://learn.microsoft.com/zh-cn/windows/apps/windows-app-sdk/mrtcore/localize-strings)
- [WebView2 WinUI 入门](https://learn.microsoft.com/zh-cn/microsoft-edge/webview2/get-started/winui)
- [WinUI TableView API 规范](https://github.com/microsoft/microsoft-ui-xaml/blob/main/docs/api-specs/TableView/TableView-spec.md)
