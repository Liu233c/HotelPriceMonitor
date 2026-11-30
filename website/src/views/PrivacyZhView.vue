<script setup lang="ts">
import SiteHeader from '../components/SiteHeader.vue';
import SiteFooter from '../components/SiteFooter.vue';
import { ISSUES_URL, REPO_URL, STORAGE_ROWS_ZH } from '../data/siteContent';
import type { NavLinkItem } from '../types/site';

const navLinks: NavLinkItem[] = [
  { id: 'home', label: '项目主页', href: './index.html' },
  { id: 'privacy-zh', label: '隐私政策', href: './privacy.html', current: true },
  { id: 'privacy-en', label: 'English', href: './privacy-en.html' },
  { id: 'github', label: 'GitHub', href: REPO_URL, external: true },
];
</script>

<template>
  <div class="page-shell">
    <SiteHeader
      brand-title="携程酒店价格监控"
      brand-subtitle="隐私政策 · 中文"
      home-href="./index.html"
      nav-aria-label="主导航"
      menu-label="菜单"
      theme-toggle-label="切换浅色 / 深色主题"
      :links="navLinks"
    />

    <main class="container doc-layout">
      <aside class="doc-toc" aria-label="页面目录">
        <div class="toc-card">
          <div class="toc-title">目录导航</div>
          <ul>
            <li><a href="#scope">1. 适用范围</a></li>
            <li><a href="#processed">2. 处理的信息</a></li>
            <li><a href="#storage">3. 本地存储位置</a></li>
            <li><a href="#network">4. 网络与第三方</a></li>
            <li><a href="#permissions">5. 系统权限</a></li>
            <li><a href="#security">6. 安全措施</a></li>
            <li><a href="#deletion">7. 控制与删除</a></li>
            <li><a href="#contact">8. 更新与联系</a></li>
          </ul>
          <a class="toc-lang" href="./privacy-en.html">Read in English →</a>
        </div>
      </aside>

      <article class="doc-card">
        <header class="doc-header">
          <div class="doc-meta-bar">
            <span class="badge-pill">本地优先</span>
            <span class="meta-text">更新日期：2026 年 11 月 29 日 · 适用于 v1.3.0 及以上</span>
          </div>
          <h1>酒店价格监控（HotelPriceMonitor）隐私政策</h1>
          <p class="lead">
            感谢使用「酒店价格监控」（以下简称“本应用”）。本应用是一款运行在 Windows 10 / 11 上的本地桌面工具，用于按你设定的间隔查询酒店房型价格、记录走势并在价格低于预期时提醒你。
          </p>
        </header>

        <div class="callout">
          <strong>核心承诺：</strong>本应用不设开发者运营服务器，不会把你的账号、Cookie、代理密码、监控列表或价格历史上传到开发者处；应用内不含任何广告、统计分析或自动行为追踪 SDK。
        </div>

        <section id="scope">
          <h2>1. 适用范围</h2>
          <p>本政策适用于本应用的 Windows 桌面发行版本，包括 Microsoft Store 版、GitHub 自包含便携版（Self-Contained）、框架依赖版以及 MSIX 侧载包。</p>
          <p>本应用目前仅支持携程酒店价格监控，属于独立第三方开源工具，与携程集团或任何酒店平台均无隶属或合作关系；相关品牌与商标归其权利人所有。</p>
        </section>

        <section id="processed">
          <h2>2. 本应用处理的信息</h2>
          <h3>2.1 酒店平台账号与登录状态</h3>
          <ul>
            <li>你在「账号管理」中通过内嵌的 Microsoft Edge WebView2 网页完成携程账号登录。<strong>本应用不会读取、记录或发送你的登录密码</strong>，认证流程完全由平台网页自身处理。</li>
            <li>登录成功后，本应用读取并保存 <code>m.ctrip.com</code> 域下的有效登录 Cookie 与账号展示信息（昵称、头像 URL、会员等级），支持多账号保存与一键切换比价：
              <ul>
                <li>默认通过 Windows DPAPI（当前用户作用域）加密写入本地 <code>ctrip-accounts.dat</code>；</li>
                <li>若你在「设置 → 安全」中手动关闭“加密保存登录 Cookie”，则会以明文形式保存于本地，请自行评估环境风险。</li>
              </ul>
            </li>
            <li>WebView2 自身的浏览器数据（缓存、网页本地存储等）由 Edge WebView2 运行时独立存放于 <code>CtripWebView\</code> 目录。</li>
          </ul>

          <h3>2.2 监控配置、价格记录与可选代理</h3>
          <ul>
            <li>你主动添加的酒店名称、酒店 ID、房型与方案信息、入住/离店日期、预期价格及最近 3 条酒店检索历史；</li>
            <li>价格采样历史（采样时间、价格、是否已推送）与降价记录（原价、现价、降幅与时间）；</li>
            <li>推送设置：Windows 系统通知开关、自定义音频提示文件路径、可选的 Gotify 服务器地址、Token 与优先级；</li>
            <li>可选代理池配置：节点名称、协议类型、主机、端口、用户名及密码（代理密码同样经 Windows DPAPI 加密保存）；</li>
            <li>界面偏好与本地异常日志：主题、语言、图表动画与任务栏角标开关、窗口大小，以及发生未处理异常时仅写入本机的崩溃诊断日志（供你主动查看或手动复制提交 Issue 时参考）。</li>
          </ul>

          <h3>2.3 本应用不收集的信息</h3>
          <p>本应用不会主动收集你的真实姓名、身份证号、手机号、邮箱、通讯录、地理位置、摄像头、麦克风、剪贴板或其他与核心功能无关的个人信息，也绝不自动静默上报崩溃日志或使用遥测统计。</p>
        </section>

        <section id="storage">
          <h2>3. 本地存储位置与保留期限</h2>
          <p>全部应用数据均保存在你当前 Windows 用户的本地应用数据目录中：</p>
          <p><code>%LOCALAPPDATA%\HotelPriceMonitor\</code></p>

          <div tabindex="0" role="region" aria-labelledby="storage-table-caption-zh" class="table-wrapper">
            <table class="storage-table zh-table">
              <caption id="storage-table-caption-zh" class="sr-only">本地数据文件清单与保护方式</caption>
              <thead>
                <tr>
                  <th>文件 / 目录</th>
                  <th>用途说明</th>
                  <th>存储与保护方式</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="row in STORAGE_ROWS_ZH" :key="row.path">
                  <th><code>{{ row.path }}</code></th>
                  <td>{{ row.purpose }}</td>
                  <td>{{ row.encryption }}</td>
                </tr>
              </tbody>
            </table>
          </div>

          <p>以上数据仅存于本机并持续保留，直到你主动清空或删除；本应用不进行任何云端同步。</p>
        </section>

        <section id="network">
          <h2>4. 网络请求与第三方服务</h2>
          <ol>
            <li><strong>携程平台接口域名</strong>（如 <code>m.ctrip.com</code> 及其关联接口）：用于网页登录、酒店关键词联想、房型价格轮询与会员昵称/等级展示；若配置了自定义代理池，接口查询流量将通过你指定的代理节点转发。</li>
            <li><strong>你自行配置的 Gotify 服务器</strong>（可选）：仅当你开启 Gotify 推送并填入地址与 Token 后，应用才会向该地址推送降价提醒；使用非加密 HTTP 协议的通信安全性由服务器与网络环境决定。</li>
            <li><strong>Windows 系统通知与提示音</strong>（可选）：完全在本地系统通知中心与本机音频播放设备完成，不经过任何外部服务器。</li>
            <li><strong>Microsoft Edge WebView2 运行时</strong>：嵌入式网页内核按微软自身的运行时策略工作，详情请参考 Microsoft 隐私声明。</li>
          </ol>
        </section>

        <section id="permissions">
          <h2>5. 系统权限说明</h2>
          <ul>
            <li>访问互联网（仅用于携程价格查询及你主动启用的 Gotify 推送）；</li>
            <li>读写当前用户的本地应用数据目录 <code>%LOCALAPPDATA%\HotelPriceMonitor\</code>；</li>
            <li>读取你手动挑选的提示音文件与导出 CSV 文件时访问你指定的保存路径；</li>
            <li>发送 Windows 系统通知、显示任务栏状态角标及系统托盘图标。</li>
          </ul>
          <p>本应用不请求摄像头、麦克风、地理位置、通讯录等敏感系统权限。</p>
        </section>

        <section id="security">
          <h2>6. 安全措施</h2>
          <ul>
            <li>携程登录 Cookie 与自定义代理密码默认采用 Windows DPAPI（数据保护 API）加密，仅当前 Windows 用户账户可在本机解密。</li>
            <li>数据目录受 Windows 用户账户隔离权限保护，且与平台接口的请求通过 HTTPS 传输。</li>
            <li>若发生意外错误弹窗时提供日志预览与复制功能，内置脱敏机制以保护常见敏感凭据。</li>
          </ul>
        </section>

        <section id="deletion">
          <h2>7. 你的控制权与彻底删除方式</h2>
          <ul>
            <li><strong>账号退出 / 移除</strong>：在「账号管理」随时切换或移除单个账号，退出登录将立即清除对应本地凭据与 WebView 会话。</li>
            <li><strong>清空历史数据</strong>：在「降价历史」或「设置」页面一键清空降价记录及价格曲线采样，也可在「价格监控」对单个房型清空记录或移除监控。</li>
            <li><strong>彻底卸载与抹除</strong>：退出应用后直接删除 <code>%LOCALAPPDATA%\HotelPriceMonitor\</code> 文件夹并移除程序目录（或通过 Windows 设置卸载商店 / MSIX 版）即可抹除全部遗留数据。</li>
          </ul>
        </section>

        <section id="contact">
          <h2>8. 政策更新与联系方式</h2>
          <p>若应用新增涉及数据处理的功能，我们会同步更新本页面内容并标注最新日期。使用过程中如有任何隐私疑问或建议，欢迎在 GitHub 仓库提交 Issue：</p>
          <p><a :href="ISSUES_URL" target="_blank" rel="noopener noreferrer">{{ ISSUES_URL }}</a></p>
        </section>

        <footer class="doc-end">
          <a href="./index.html">← 返回项目主页</a>
          <a href="./privacy-en.html">English Privacy Policy</a>
        </footer>
      </article>
    </main>

    <SiteFooter locale="zh" />
  </div>
</template>

<style scoped>
.zh-table {
  --label-2: "用途说明";
  --label-3: "保护方式";
}
</style>
