<script setup lang="ts">
import SiteHeader from '../components/SiteHeader.vue';
import SiteFooter from '../components/SiteFooter.vue';
import ScreenshotShowcase from '../components/ScreenshotShowcase.vue';
import appIconUrl from '../assets/app-icon.png';
import {
  APP_VERSION,
  CHANGELOGS,
  DOWNLOAD_OPTIONS,
  FEATURES,
  HOME_FAQS,
  HOME_STATS,
  RELEASES_URL,
  REPO_URL,
  SELF_CONTAINED_URL,
  STORE_URL,
} from '../data/siteContent';
import type { NavLinkItem } from '../types/site';

const navLinks: NavLinkItem[] = [
  { id: 'home', label: '首页', href: './index.html', current: true },
  { id: 'preview', label: '界面预览', href: '#preview' },
  { id: 'features', label: '核心特性', href: '#features' },
  { id: 'download', label: '下载安装', href: '#download' },
  { id: 'privacy', label: '隐私政策', href: './privacy.html' },
  { id: 'github', label: 'GitHub', href: REPO_URL, external: true },
];
</script>

<template>
  <div class="page-shell">
    <SiteHeader
      brand-title="携程酒店价格监控"
      brand-subtitle="HotelPriceMonitor"
      home-href="./index.html"
      nav-aria-label="主导航"
      menu-label="菜单"
      theme-toggle-label="切换浅色 / 深色主题"
      :links="navLinks"
    />

    <main>
      <!-- Hero Section -->
      <section class="hero container" aria-labelledby="hero-title">
        <div class="hero-copy">
          <div class="hero-badges">
            <span class="version-pill">{{ APP_VERSION }} · Native AOT</span>
            <span class="platform-pill">Windows 10 / 11 (x64)</span>
            <span class="scope-pill">目前仅支持携程酒店监控</span>
          </div>

          <h1 id="hero-title">
            携程酒店价格监控
            <span class="title-accent">本地运行 · 静默守候低价</span>
          </h1>

          <p class="hero-desc">
            面向 Windows 的现代化 WinUI 3 桌面价格追踪工具。支持按酒店名称或 ID 查询房型方案、多携程账号一键切换比价、连续动画原生曲线记录历史波动，并在低于预期价格时通过系统通知或 Gotify 即时触达。
          </p>

          <div class="hero-actions">
            <a class="btn btn-primary" :href="SELF_CONTAINED_URL">
              <span>下载自包含便携版 ({{ APP_VERSION }})</span>
              <span class="btn-tag">最推荐</span>
            </a>
            <a class="btn btn-secondary" :href="STORE_URL" target="_blank" rel="noopener noreferrer">
              Microsoft Store 获取
            </a>
            <a class="btn btn-ghost" href="./privacy.html">
              隐私政策
            </a>
          </div>

          <p class="hero-footnote">
            第三方开源工具（MIT License），与携程集团无隶属关系 · 所有账号 Cookie 经 Windows DPAPI 本地加密保存。
          </p>
        </div>

        <div class="hero-aside" aria-hidden="true">
          <div class="aside-card">
            <div class="aside-head">
              <img :src="appIconUrl" width="52" height="52" alt="" class="aside-icon" />
              <div>
                <div class="aside-title">HotelPriceMonitor</div>
                <div class="aside-sub">示例：上海浦东丽思卡尔顿酒店 (346412)</div>
              </div>
            </div>

            <div class="mini-chart">
              <div class="mini-summary">
                <span>当前 <strong class="tabular">¥3688</strong></span>
                <span class="reached-pill tabular">已低于目标 ¥62</span>
              </div>
              <svg viewBox="0 0 320 96" class="mini-svg" role="img" aria-label="价格趋势示意图">
                <line x1="8" y1="68" x2="312" y2="68" class="target-dash" />
                <polyline
                  points="16,24 58,34 100,18 142,42 184,54 226,61 268,75 304,80"
                  fill="none"
                  class="curve-line"
                />
                <circle cx="16" cy="24" r="4.5" class="curve-dot" />
                <circle cx="58" cy="34" r="4.5" class="curve-dot" />
                <circle cx="100" cy="18" r="4.5" class="curve-dot" />
                <circle cx="142" cy="42" r="4.5" class="curve-dot" />
                <circle cx="184" cy="54" r="4.5" class="curve-dot" />
                <circle cx="226" cy="61" r="4.5" class="curve-dot" />
                <circle cx="268" cy="75" r="4.5" class="curve-dot" />
                <circle cx="304" cy="80" r="5" class="curve-dot-active" />
              </svg>
            </div>

            <dl class="stats-grid">
              <div v-for="stat in HOME_STATS" :key="stat.value" class="stat-item">
                <dt>{{ stat.label }}</dt>
                <dd>{{ stat.value }}</dd>
              </div>
            </dl>
          </div>
        </div>
      </section>

      <!-- Live Screenshots Showcase (Light & Dark synchronized + Lightbox) -->
      <ScreenshotShowcase />

      <!-- Features Grid -->
      <section id="features" class="section container" aria-labelledby="features-heading">
        <div class="section-intro">
          <p class="eyebrow">设计克制 · 功能聚焦</p>
          <h2 id="features-heading">专为酒店盯盘与多账号比价打磨</h2>
        </div>

        <div class="features-grid">
          <article v-for="feat in FEATURES" :key="feat.id" class="feature-card">
            <div class="feature-top">
              <span class="icon-box" aria-hidden="true">
                <svg viewBox="0 0 24 24" width="20" height="20" fill="currentColor">
                  <path :d="feat.iconPath" />
                </svg>
              </span>
              <span class="feature-badge">{{ feat.badge }}</span>
            </div>
            <h3>{{ feat.title }}</h3>
            <p>{{ feat.description }}</p>
          </article>
        </div>
      </section>

      <!-- Download & Release Notes -->
      <section id="download" class="section container" aria-labelledby="download-heading">
        <div class="section-intro">
          <p class="eyebrow">多种分发方式 · 开箱即用</p>
          <h2 id="download-heading">下载与版本动态</h2>
          <p class="section-sub">
            大多数用户最推荐直接下载 <strong>自包含便携版（selfcontained）</strong>，无需预先配置签名证书或额外安装运行库；若希望随 Windows 系统托管自动更新，也可选择 Microsoft Store。
          </p>
        </div>

        <div class="download-grid">
          <article
            v-for="opt in DOWNLOAD_OPTIONS"
            :key="opt.id"
            :class="['download-card', { recommended: opt.recommended }]"
          >
            <div class="download-header">
              <h3>{{ opt.title }}</h3>
              <span v-if="opt.badge" :class="['dl-badge', { star: opt.recommended }]">
                {{ opt.badge }}
              </span>
            </div>
            <p class="dl-sub">{{ opt.subtitle }}</p>
            <p class="dl-meta"><code>{{ opt.meta }}</code></p>
            <div class="dl-actions">
              <a
                :class="['btn', opt.recommended ? 'btn-primary' : 'btn-secondary']"
                :href="opt.href"
                target="_blank"
                rel="noopener noreferrer"
              >
                {{ opt.ctaLabel }}
              </a>
            </div>
          </article>
        </div>

        <div class="changelog-panel">
          <div class="changelog-head">
            <h3>近期更新日志</h3>
            <a :href="RELEASES_URL" target="_blank" rel="noopener noreferrer">查看全部 Releases →</a>
          </div>
          <div class="changelog-list">
            <article v-for="log in CHANGELOGS" :key="log.version" class="changelog-card">
              <div class="cl-meta">
                <a class="cl-ver" :href="log.tagUrl" target="_blank" rel="noopener noreferrer">{{ log.version }}</a>
                <time :datetime="log.date">{{ log.date }}</time>
              </div>
              <ul>
                <li v-for="item in log.highlights" :key="item">{{ item }}</li>
              </ul>
            </article>
          </div>
        </div>
      </section>

      <!-- Architecture & Data Path Summary -->
      <section class="section container" aria-labelledby="local-data-heading">
        <div class="privacy-callout">
          <div class="callout-copy">
            <p class="eyebrow">本地优先 · 透明可控</p>
            <h2 id="local-data-heading">所有数据留在你自己的 Windows 用户目录</h2>
            <p>
              应用没有开发者后端服务器，不会上传账号 Cookie、关注房型或历史价格；默认使用 Windows DPAPI 加密敏感会话凭据。随时可在应用内清除记录，或直接删除本地数据目录。
            </p>
            <div class="callout-actions">
              <a class="btn btn-primary" href="./privacy.html">阅读完整隐私政策（中文）</a>
              <a class="btn btn-secondary" href="./privacy-en.html">Privacy Policy (English)</a>
            </div>
          </div>
          <pre class="dir-tree" aria-label="本地存储目录结构"><code>%LOCALAPPDATA%\HotelPriceMonitor\
├─ ctrip-accounts.dat          (多账号 Cookie · DPAPI 加密)
├─ watched-rooms.json          (监控房型与价格采样历史)
├─ price-drops.json            (降价提醒归档记录)
├─ proxies.json                (代理节点池 · 密码 DPAPI 加密)
├─ recent-hotel-searches.json  (最近酒店检索缓存)
├─ settings.json               (主题/语言/间隔/通知配置)
└─ CtripWebView\               (WebView2 浏览器数据)</code></pre>
        </div>
      </section>

      <!-- Native <details> Accordion FAQ (modern-web-guidance `accordion`) -->
      <section id="faq" class="section container accordion" aria-labelledby="faq-heading">
        <div class="section-intro">
          <p class="eyebrow">常见问题</p>
          <h2 id="faq-heading">使用前可能会关心的问题</h2>
        </div>

        <div class="faq-list">
          <details v-for="faq in HOME_FAQS" :key="faq.id" class="faq-item">
            <summary>{{ faq.question }}</summary>
            <div class="faq-body">
              <p>{{ faq.answer }}</p>
            </div>
          </details>
        </div>
      </section>
    </main>

    <SiteFooter locale="zh" />
  </div>
</template>

<style scoped>
.hero {
  display: grid;
  grid-template-columns: minmax(0, 1.25fr) minmax(0, 0.95fr);
  gap: 2.5rem;
  align-items: center;
  padding-block: 3.5rem 2.25rem;
}

.hero-badges {
  display: flex;
  flex-wrap: wrap;
  gap: 0.5rem;
  margin-block-end: 1.15rem;
}

.version-pill,
.platform-pill,
.scope-pill {
  display: inline-flex;
  align-items: center;
  padding: 0.28rem 0.72rem;
  border-radius: var(--radius-pill);
  font-size: 0.8rem;
  font-weight: 600;
}

.version-pill {
  background: var(--accent-soft);
  color: var(--accent);
}

.platform-pill {
  background: var(--bg-subtle);
  color: var(--ink-secondary);
  border: 1px solid var(--border-subtle);
}

.scope-pill {
  background: var(--warn-bg);
  color: var(--warn-ink);
}

h1 {
  margin: 0;
  font-size: clamp(2rem, 4.2vw, 2.95rem);
  line-height: 1.15;
  letter-spacing: -0.025em;
}

.title-accent {
  display: block;
  margin-block-start: 0.35rem;
  font-size: clamp(1.3rem, 2.5vw, 1.8rem);
  font-weight: 600;
  color: var(--accent);
}

.hero-desc {
  margin: 1.25rem 0 1.65rem;
  font-size: 1.04rem;
  color: var(--ink-secondary);
  max-inline-size: 40rem;
}

.hero-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.75rem;
}

.btn {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 0.5rem;
  padding: 0.72rem 1.25rem;
  border-radius: var(--radius-sm);
  font-size: 0.94rem;
  font-weight: 600;
  border: 1px solid transparent;
  transition: transform 0.15s ease, background-color 0.15s ease, border-color 0.15s ease, box-shadow 0.15s ease;
}

@media (prefers-reduced-motion: no-preference) {
  .btn:hover {
    transform: translateY(-1px);
  }
}

.btn-primary {
  background: var(--accent);
  color: var(--accent-ink);
  box-shadow: var(--shadow-sm);
}

.btn-primary:hover {
  background: var(--accent-hover);
  color: var(--accent-ink);
}

.btn-tag {
  padding: 0.12rem 0.45rem;
  border-radius: var(--radius-pill);
  background: light-dark(rgba(255, 255, 255, 0.22), rgba(6, 20, 32, 0.18));
  font-size: 0.74rem;
}

.btn-secondary {
  background: var(--bg-surface-solid);
  color: var(--ink-primary);
  border-color: var(--border-strong);
}

.btn-secondary:hover {
  background: var(--bg-surface-hover);
  color: var(--ink-primary);
}

.btn-ghost {
  background: var(--accent-soft);
  color: var(--accent);
}

.btn-ghost:hover {
  color: var(--accent-hover);
}

.hero-footnote {
  margin: 1rem 0 0;
  color: var(--ink-tertiary);
  font-size: 0.84rem;
}

.aside-card {
  padding: 1.35rem;
  border-radius: var(--radius-lg);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface);
  box-shadow: var(--shadow-lg);
}

.aside-head {
  display: flex;
  align-items: center;
  gap: 0.85rem;
  margin-block-end: 1.1rem;
}

.aside-icon {
  border-radius: 12px;
  box-shadow: var(--shadow-sm);
}

.aside-title {
  font-size: 1rem;
  font-weight: 700;
}

.aside-sub {
  font-size: 0.8rem;
  color: var(--ink-tertiary);
}

.mini-chart {
  padding: 0.9rem 1rem 0.75rem;
  border-radius: var(--radius-md);
  background: var(--bg-subtle);
  border: 1px solid var(--border-subtle);
}

.mini-summary {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.5rem;
  font-size: 0.88rem;
  margin-block-end: 0.5rem;
}

.reached-pill {
  padding: 0.16rem 0.6rem;
  border-radius: var(--radius-pill);
  background: var(--success-bg);
  color: var(--success-ink);
  border: 1px solid var(--success-border);
  font-size: 0.76rem;
  font-weight: 600;
}

.mini-svg {
  inline-size: 100%;
  block-size: auto;
  display: block;
}

.target-dash {
  stroke: var(--accent);
  stroke-width: 1.5;
  stroke-dasharray: 5 5;
  opacity: 0.65;
}

.curve-line {
  stroke: var(--accent);
  stroke-width: 2.5;
  stroke-linecap: round;
  stroke-linejoin: round;
}

.curve-dot {
  fill: var(--accent);
}

.curve-dot-active {
  fill: var(--success-ink);
}

.stats-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 0.75rem;
  margin: 1rem 0 0;
}

.stat-item {
  padding: 0.7rem 0.85rem;
  border-radius: var(--radius-sm);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface-solid);
}

.stat-item dt {
  font-size: 0.75rem;
  color: var(--ink-tertiary);
}

.stat-item dd {
  margin: 0.18rem 0 0;
  font-size: 0.96rem;
  font-weight: 700;
}

.section {
  padding-block: 3rem;
}

.section-intro {
  margin-block-end: 1.65rem;
}

.eyebrow {
  margin: 0 0 0.3rem;
  color: var(--accent);
  font-size: 0.84rem;
  font-weight: 600;
}

.section-intro h2 {
  margin: 0;
  font-size: clamp(1.45rem, 2.5vw, 1.95rem);
  letter-spacing: -0.02em;
}

.section-sub {
  margin: 0.6rem 0 0;
  color: var(--ink-secondary);
  max-inline-size: 46rem;
}

.features-grid {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  gap: 1.15rem;
}

.feature-card {
  padding: 1.35rem;
  border-radius: var(--radius-md);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface);
  box-shadow: var(--shadow-sm);
  transition: border-color 0.16s ease, box-shadow 0.16s ease;
}

.feature-card:hover {
  border-color: var(--border-strong);
  box-shadow: var(--shadow-md);
}

.feature-top {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-block-end: 0.9rem;
}

.icon-box {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  inline-size: 2.35rem;
  block-size: 2.35rem;
  border-radius: 10px;
  background: var(--accent-soft);
  color: var(--accent);
}

.feature-badge {
  font-size: 0.76rem;
  font-weight: 600;
  color: var(--ink-tertiary);
}

.feature-card h3 {
  margin: 0 0 0.45rem;
  font-size: 1.05rem;
}

.feature-card p {
  margin: 0;
  color: var(--ink-secondary);
  font-size: 0.91rem;
}

.download-grid {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 1.1rem;
}

.download-card {
  display: flex;
  flex-direction: column;
  padding: 1.35rem;
  border-radius: var(--radius-md);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface);
  box-shadow: var(--shadow-sm);
}

.download-card.recommended {
  border-color: var(--accent);
  box-shadow: var(--shadow-md);
  background: linear-gradient(
    180deg,
    light-dark(rgba(0, 103, 192, 0.055), rgba(96, 205, 255, 0.08)) 0%,
    var(--bg-surface-solid) 60%
  );
}

.download-header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 0.75rem;
}

.download-header h3 {
  margin: 0;
  font-size: 1.08rem;
}

.dl-badge {
  padding: 0.2rem 0.65rem;
  border-radius: var(--radius-pill);
  background: var(--bg-subtle);
  color: var(--ink-secondary);
  font-size: 0.76rem;
  font-weight: 600;
  white-space: nowrap;
}

.dl-badge.star {
  background: var(--success-bg);
  color: var(--success-ink);
  border: 1px solid var(--success-border);
}

.dl-sub {
  margin: 0.45rem 0 0.75rem;
  color: var(--ink-secondary);
  font-size: 0.92rem;
}

.dl-meta {
  margin: 0 0 1.1rem;
  font-size: 0.8rem;
  color: var(--ink-tertiary);
}

.dl-meta code {
  font-family: var(--font-mono);
  word-break: break-all;
}

.dl-actions {
  margin-block-start: auto;
}

.changelog-panel {
  margin-block-start: 1.5rem;
  padding: 1.35rem;
  border-radius: var(--radius-md);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface);
}

.changelog-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 1rem;
  margin-block-end: 1rem;
}

.changelog-head h3 {
  margin: 0;
  font-size: 1.06rem;
}

.changelog-head a {
  font-size: 0.88rem;
  font-weight: 600;
}

.changelog-list {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 1rem;
}

.changelog-card {
  padding: 1rem 1.1rem;
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  border: 1px solid var(--border-subtle);
}

.cl-meta {
  display: flex;
  align-items: center;
  justify-content: space-between;
  margin-block-end: 0.65rem;
}

.cl-ver {
  font-weight: 700;
  font-size: 0.98rem;
}

.cl-meta time {
  font-size: 0.8rem;
  color: var(--ink-tertiary);
}

.changelog-card ul {
  margin: 0;
  padding-inline-start: 1.1rem;
  display: grid;
  gap: 0.4rem;
  font-size: 0.88rem;
  color: var(--ink-secondary);
}

.privacy-callout {
  display: grid;
  grid-template-columns: minmax(0, 1fr) minmax(0, 1fr);
  gap: 1.75rem;
  align-items: center;
  padding: 1.75rem;
  border-radius: var(--radius-lg);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface);
  box-shadow: var(--shadow-sm);
}

.callout-copy h2 {
  margin: 0 0 0.7rem;
  font-size: 1.4rem;
}

.callout-copy p {
  margin: 0 0 1.25rem;
  color: var(--ink-secondary);
}

.callout-actions {
  display: flex;
  flex-wrap: wrap;
  gap: 0.75rem;
}

.dir-tree {
  margin: 0;
  padding: 1.15rem 1.25rem;
  border-radius: var(--radius-md);
  background: var(--code-bg);
  border: 1px solid var(--border-subtle);
  font-family: var(--font-mono);
  font-size: 0.82rem;
  line-height: 1.65;
  overflow-x: auto;
}

.faq-list {
  display: grid;
  gap: 0.7rem;
}

.faq-item {
  border-radius: var(--radius-md);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface);
  padding: 0 1.2rem;
}

.faq-item summary {
  list-style: none;
  display: flex;
  align-items: center;
  gap: 0.7rem;
  padding-block: 1.05rem;
  font-weight: 600;
  font-size: 0.98rem;
  cursor: pointer;
}

.faq-item summary::-webkit-details-marker {
  display: none;
}

.faq-item summary::before {
  content: "";
  inline-size: 1.1em;
  block-size: 1.1em;
  flex-shrink: 0;
  background-color: var(--accent);
  mask: url("data:image/svg+xml,%3Csvg xmlns='http://www.w3.org/2000/svg' viewBox='0 0 24 24'%3E%3Cpath fill='black' d='M6 9l6 6 6-6z'/%3E%3C/svg%3E") no-repeat center / contain;
  rotate: -90deg;
}

.faq-item[open] > summary::before {
  rotate: 0deg;
}

@media (prefers-reduced-motion: no-preference) {
  .faq-item summary::before {
    transition: rotate 0.2s ease;
  }
}

.faq-body p {
  margin: 0 0 1.1rem;
  padding-inline-start: 1.8rem;
  color: var(--ink-secondary);
  font-size: 0.93rem;
}

@media (max-width: 960px) {
  .hero,
  .features-grid,
  .download-grid,
  .changelog-list,
  .privacy-callout {
    grid-template-columns: 1fr;
  }
}
</style>
