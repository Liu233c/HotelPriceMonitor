# 酒店价格监控（Hotel Price Monitor）隐私政策

**更新日期：2026 年 11 月 6 日**  
**版本：1.0**

感谢使用「酒店价格监控」（以下简称“本应用”）。本应用是一款运行在 Windows 上的本地桌面工具，用于按你设置的间隔查询酒店房型价格、记录价格变化，并在价格达到预期时提醒你。

我们重视你的隐私。本政策说明本应用会处理哪些信息、信息保存在哪里、会与哪些第三方发生网络通信，以及你可以如何删除这些信息。

**核心说明：本应用没有开发者运营的服务器，不会把你的账号、监控记录或价格历史上传到开发者处，也不包含广告、统计分析或行为追踪 SDK。**

---

## 1. 适用范围

本政策适用于本应用的 Windows 桌面版本（包括自包含发布和框架依赖发布）。

本应用是第三方工具，与任何酒店平台均无隶属或合作关系；相关平台名称及商标归其权利人所有。

## 2. 本应用处理的信息

### 2.1 酒店平台账号登录信息

- 你在本应用内通过内嵌的 Microsoft Edge WebView2 打开酒店平台登录页面并完成登录。**本应用不会读取、保存或传输你的平台密码**，登录过程由平台网页自行处理。
- 登录成功后，本应用会读取 `m.ctrip.com` 域下的登录 Cookie，用于代表你调用平台的查询接口。Cookie 保存在本机：
  - 默认使用 Windows DPAPI 加密后写入 `ctrip-session.dat`；
  - 如果你在设置中关闭“加密保存 Cookie”，则会以明文保存，请自行评估风险。
- WebView2 自身的浏览器数据（缓存、Cookie、本地存储等）保存在本机的 `CtripWebView` 目录中，由 Microsoft Edge WebView2 运行时管理。
- 为显示账号信息，本应用会通过平台接口读取你的昵称、头像地址和会员等级，仅用于界面展示，不会上传到开发者处。

### 2.2 监控配置与价格数据

以下信息由你主动填写或由本应用在监控过程中生成，仅保存在本机：

- 酒店名称、酒店 ID、房型名称、房型详情、入住/离店日期；
- 预期价格、检测间隔、随机检测间隔开关、历史记录开关；
- 已添加房型的当前价格、价格采样历史（时间、价格、是否已推送）；
- 降价记录（原价、现价、时间）；
- 通知设置：Windows 通知开关、Gotify 服务器地址、Gotify Token、优先级、提示音文件路径；
- 界面设置：主题、语言、窗口大小、首次引导完成标记。

### 2.3 本应用不收集的信息

本应用不会主动收集你的姓名、手机号、邮箱、通讯录、位置、摄像头、麦克风、剪贴板或其他与功能无关的个人信息，也不包含统计、埋点、崩溃上报或广告组件。

## 3. 信息存储位置与保留期限

上述数据保存在当前 Windows 用户目录下：

`%LOCALAPPDATA%\HotelPriceMonitor\`

| 文件/目录 | 内容 |
| --- | --- |
| `watched-rooms.json` | 已添加房型、价格采样历史 |
| `price-drops.json` | 降价历史 |
| `ctrip-session.dat` | 登录 Cookie（默认 DPAPI 加密） |
| `CtripWebView\` | WebView2 浏览器数据 |
| `onboarding.done` | 首次引导完成标记 |

部分设置通过 Windows App SDK 的本地设置（LocalSettings）保存；若该接口不可用，会退回保存为 `settings.json`。

这些数据会一直保留，直到你主动删除。本应用不进行云同步，也不会在其他设备上生成副本。

## 4. 网络请求与第三方

本应用只在实现功能所必需的范围内发起网络请求：

1. **酒店平台相关域名**（如 `m.ctrip.com` 及其接口域名）  
   用于登录、酒店搜索、房型与价格查询、账号资料读取。你与平台之间的数据处理适用该平台的隐私政策。使用微信、QQ、支付宝等第三方登录时，相关页面由对应平台提供，适用该平台的隐私政策。
2. **你自行配置的 Gotify 服务器**（可选）  
   仅在你开启 Gotify 推送并填写服务器地址和 Token 后，本应用才会向该地址发送价格提醒。该服务器由你或第三方运营，其数据处理适用相应运营者的政策。若服务器地址使用 HTTP，通信内容可能未加密。
3. **Windows 系统通知**（可选）  
   由 Windows 在本机展示，不经过开发者服务器。
4. **Microsoft Edge WebView2**  
   WebView2 运行时可能按其自身策略与 Microsoft 服务通信，具体请参阅 Microsoft 的隐私声明。

除上述情况外，本应用不会向任何第三方出售、出租或共享你的信息；法律法规另有规定的除外。

## 5. 系统权限

- 访问网络（查询酒店平台价格、可选的 Gotify 推送）；
- 读写当前用户的本地应用数据目录；
- 读取你选择的提示音文件；
- 发送 Windows 通知、显示托盘图标。

本应用不会请求摄像头、麦克风、定位、通讯录等权限。

## 6. 安全措施

- 登录 Cookie 默认使用 Windows DPAPI 加密，只有当前 Windows 用户能够解密；
- 本机数据文件位于你的用户目录下，受 Windows 账户权限保护；
- 与酒店平台的通信使用 HTTPS。

请注意：任何本地存储都无法完全避免风险。请保护好你的 Windows 账户，不要在不可信的电脑上登录平台账号。若你关闭 Cookie 加密，登录凭据将以明文形式保存在磁盘上。

## 7. 你的控制与删除方式

你可以随时在本应用内或本机删除数据：

- **退出登录**：清除本机保存的登录 Cookie 和登录状态；
- **降价历史页 → 清空记录**：删除全部降价记录；
- **设置 → 清空历史记录**：删除价格采样历史（不影响降价记录，除非另行清空）；
- **删除数据目录**：退出本应用后删除 `%LOCALAPPDATA%\HotelPriceMonitor`，即可清除全部本地数据；
- **卸载**：删除程序目录，并按上述方式删除数据目录。

删除后无法恢复。

## 8. 未成年人

本应用不面向 14 周岁以下的儿童。若你未满 14 周岁，请在监护人同意和指导下使用。

## 9. 政策更新

我们可能根据功能变化更新本政策。更新后的文本会发布在本页面，并标注新的更新日期。若变更涉及新的数据处理方式，我们会在应用或仓库中显著提示。

## 10. 联系方式

如对本政策或本应用的数据处理有疑问，可通过项目仓库提交 Issue：

https://github.com/Liu233c/HotelPriceMonitor/issues

## 11. 其他

本应用按“现状”提供。因酒店平台接口调整、网络状况、第三方服务或用户配置导致的功能异常，开发者不承担由此产生的间接损失；但我们会尽力维护应用的可用性。

---

# Hotel Price Monitor Privacy Policy

**Last updated: November 6, 2026**  
**Version: 1.0**

Thank you for using Hotel Price Monitor (the “App”). The App is a local Windows desktop tool that checks hotel room rates at an interval you choose, records price changes, and alerts you when a price reaches your target.

We respect your privacy. This policy explains what information the App processes, where it is stored, which third parties may be contacted over the network, and how you can delete your information.

**Key point: The App has no developer-operated server. It does not upload your account, monitored rooms, or price history to the developer, and it contains no advertising, analytics, or behavioral tracking SDKs.**

## 1. Scope

This policy applies to the Windows desktop version of the App, including self-contained and framework-dependent distributions.

The App is a third-party tool and is not affiliated with or endorsed by any hotel platform. Platform names and trademarks belong to their respective owners.

## 2. Information processed by the App

### 2.1 Hotel platform sign-in information

- You sign in through the embedded Microsoft Edge WebView2 browser. **The App does not read, store, or transmit your platform password**; the sign-in process is handled by the platform's web page.
- After sign-in, the App reads sign-in cookies for `m.ctrip.com` to call the platform's query APIs on your behalf. Cookies are stored locally:
  - By default, they are encrypted with Windows DPAPI and written to `ctrip-session.dat`.
  - If you disable “Encrypt saved cookies” in Settings, they are stored in plain text. Please assess the risk yourself.
- WebView2 browser data (cache, cookies, local storage, and similar) is stored locally in the `CtripWebView` directory and managed by the Microsoft Edge WebView2 runtime.
- To display your account details, the App reads your nickname, avatar URL, and membership level through the platform's API. This information is only displayed in the App and is not uploaded to the developer.

### 2.2 Monitoring settings and price data

The following information is provided by you or generated by the App while monitoring, and is stored only on this device:

- Hotel name, hotel ID, room name, room details, check-in/check-out dates;
- Target price, check interval, random interval setting, and history recording setting;
- Current prices and price sample history for monitored rooms (time, price, whether a notification was sent);
- Price-drop records (old price, new price, time);
- Notification settings: Windows notification switch, Gotify server URL, Gotify token, priority, and alert sound file path;
- Interface settings: theme, language, window size, and onboarding completion flag.

### 2.3 Information the App does not collect

The App does not collect your name, phone number, email address, contacts, location, camera, microphone, clipboard, or other personal information unrelated to its features. It contains no analytics, telemetry, crash reporting, or advertising components.

## 3. Storage location and retention

Data is stored under the current Windows user profile:

`%LOCALAPPDATA%\HotelPriceMonitor\`

| File / directory | Contents |
| --- | --- |
| `watched-rooms.json` | Monitored rooms and price sample history |
| `price-drops.json` | Price-drop history |
| `ctrip-session.dat` | Sign-in cookies (DPAPI-encrypted by default) |
| `CtripWebView\` | WebView2 browser data |
| `onboarding.done` | Onboarding completion flag |

Some settings are stored through Windows App SDK LocalSettings. If that API is unavailable, the App falls back to `settings.json`.

Data is retained until you delete it. The App does not sync to the cloud or create copies on other devices.

## 4. Network requests and third parties

The App makes network requests only as needed to provide its features:

1. **Hotel platform domains** (such as `m.ctrip.com` and its API domains)  
   Used for sign-in, hotel search, room and price queries, and account profile retrieval. Data processing between you and the platform is governed by that platform's privacy policy. When you use third-party sign-in such as WeChat, QQ, or Alipay, those pages are provided by the respective platforms and their policies apply.
2. **Your own Gotify server** (optional)  
   Only when you enable Gotify and provide a server URL and token will the App send price alerts to that address. The server is operated by you or a third party, and its data handling is governed by the operator's policy. If the server uses HTTP, communications may be unencrypted.
3. **Windows notifications** (optional)  
   Displayed locally by Windows and not routed through a developer server.
4. **Microsoft Edge WebView2**  
   The WebView2 runtime may communicate with Microsoft services under its own policies. See Microsoft's privacy statement for details.

Except as described above, the App does not sell, rent, or share your information with any third party, unless required by law.

## 5. System permissions

- Network access (hotel platform price queries and optional Gotify alerts);
- Read and write the current user's local app data directory;
- Read the alert sound file you select;
- Send Windows notifications and show a tray icon.

The App does not request camera, microphone, location, or contacts permissions.

## 6. Security

- Sign-in cookies are encrypted with Windows DPAPI by default; only the current Windows user can decrypt them.
- Local data files are stored in your user profile and protected by Windows account permissions.
- Communications with the hotel platform use HTTPS.

No local storage is completely risk-free. Protect your Windows account and avoid signing in on untrusted computers. If you disable cookie encryption, sign-in credentials are stored in plain text on disk.

## 7. Your controls and deletion

You can delete data at any time:

- **Sign out**: clears locally saved sign-in cookies and sign-in state;
- **Price drop history → Clear records**: deletes all price-drop records;
- **Settings → Clear history**: deletes price sample history (does not affect price-drop records unless cleared separately);
- **Delete data directory**: exit the App, then delete `%LOCALAPPDATA%\HotelPriceMonitor` to remove all local data;
- **Uninstall**: remove the program directory and delete the data directory as described above.

Deleted data cannot be recovered.

## 8. Children

The App is not intended for children under 14. If you are under 14, use the App with the consent and guidance of a guardian.

## 9. Policy updates

We may update this policy as the App changes. Updated text will be published on this page with a new date. If a change involves new data processing, we will provide a prominent notice in the App or repository.

## 10. Contact

If you have questions about this policy or the App's data processing, please open an issue in the project repository:

https://github.com/Liu233c/HotelPriceMonitor/issues

## 11. Miscellaneous

The App is provided “as is”. The developer is not liable for indirect losses caused by hotel platform API changes, network conditions, third-party services, or user configuration, but will make reasonable efforts to keep the App usable.
