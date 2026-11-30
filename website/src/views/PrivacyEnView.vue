<script setup lang="ts">
import SiteHeader from '../components/SiteHeader.vue';
import SiteFooter from '../components/SiteFooter.vue';
import { ISSUES_URL, REPO_URL, STORAGE_ROWS_EN } from '../data/siteContent';
import type { NavLinkItem } from '../types/site';

const navLinks: NavLinkItem[] = [
  { id: 'home', label: 'Home', href: './index.html' },
  { id: 'privacy-zh', label: '中文', href: './privacy.html' },
  { id: 'privacy-en', label: 'Privacy Policy', href: './privacy-en.html', current: true },
  { id: 'github', label: 'GitHub', href: REPO_URL, external: true },
];
</script>

<template>
  <div class="page-shell">
    <SiteHeader
      brand-title="HotelPriceMonitor"
      brand-subtitle="Privacy Policy · EN"
      home-href="./index.html"
      nav-aria-label="Primary navigation"
      menu-label="Menu"
      theme-toggle-label="Toggle light / dark theme"
      :links="navLinks"
    />

    <main class="container doc-layout">
      <aside class="doc-toc" aria-label="On this page">
        <div class="toc-card">
          <div class="toc-title">Contents</div>
          <ul>
            <li><a href="#scope">1. Scope</a></li>
            <li><a href="#processed">2. Data Processed</a></li>
            <li><a href="#storage">3. Local Storage</a></li>
            <li><a href="#network">4. Network & Third Parties</a></li>
            <li><a href="#permissions">5. System Permissions</a></li>
            <li><a href="#security">6. Security</a></li>
            <li><a href="#deletion">7. Controls & Deletion</a></li>
            <li><a href="#contact">8. Updates & Contact</a></li>
          </ul>
          <a class="toc-lang" href="./privacy.html">阅读中文版 →</a>
        </div>
      </aside>

      <article class="doc-card">
        <header class="doc-header">
          <div class="doc-meta-bar">
            <span class="badge-pill">Local-First</span>
            <span class="meta-text">Updated: November 29, 2026 · Applies to v1.3.0+</span>
          </div>
          <h1>HotelPriceMonitor Privacy Policy</h1>
          <p class="lead">
            Thank you for using HotelPriceMonitor (the "App"). The App is a local Windows 10 / 11 desktop tool that checks Ctrip hotel room rates at a configurable interval, visualizes price trends, and alerts you when prices drop below your target.
          </p>
        </header>

        <div class="callout">
          <strong>Key commitment:</strong> The App operates without any developer-hosted backend. It never uploads your accounts, cookies, proxy credentials, watch list, or price history to the developer, and contains zero ads, analytics, or telemetry SDKs.
        </div>

        <section id="scope">
          <h2>1. Scope</h2>
          <p>This policy applies to all Windows desktop distributions of the App, including Microsoft Store, GitHub self-contained portable ZIP, framework-dependent ZIP, and MSIX sideload builds.</p>
          <p>The App currently supports Ctrip hotel price monitoring only. It is an independent third-party open-source utility and is not affiliated with or endorsed by Trip.com Group or any hotel brand.</p>
        </section>

        <section id="processed">
          <h2>2. Information Processed by the App</h2>
          <h3>2.1 Hotel platform accounts & sessions</h3>
          <ul>
            <li>You sign in to Ctrip using the embedded Microsoft Edge WebView2 view under <strong>Account management</strong>. <strong>The App never reads, stores, or transmits your password</strong>; authentication is handled directly by Ctrip's web page.</li>
            <li>Once signed in, the App stores session cookies for <code>m.ctrip.com</code> along with display metadata (nickname, avatar URL, membership tier) so you can compare member pricing across multiple saved accounts:
              <ul>
                <li>Encrypted by default with Windows DPAPI (current-user scope) into <code>ctrip-accounts.dat</code>;</li>
                <li>If you explicitly disable cookie encryption in Settings, session data is stored unencrypted on your disk.</li>
              </ul>
            </li>
            <li>WebView2 maintains its own browser cache and storage under <code>CtripWebView\</code>, managed by the Edge WebView2 runtime.</li>
          </ul>

          <h3>2.2 Monitoring preferences, history & optional proxies</h3>
          <ul>
            <li>Hotel names, IDs, room types, rate plan details, check-in/out dates, target prices, and up to 3 recent searches;</li>
            <li>Price sample timestamps, amounts, notification flags, and price-drop history records;</li>
            <li>Alert settings: Windows toast notifications, custom local sound path, and optional Gotify server URL, token, and priority;</li>
            <li>Optional HTTP/HTTPS proxy pool nodes and credentials (proxy passwords are also protected with Windows DPAPI);</li>
            <li>UI settings and local diagnostic logs written on disk only when errors occur (viewed or copied only if you choose to file a GitHub issue).</li>
          </ul>

          <h3>2.3 Information the App does not collect</h3>
          <p>The App never collects your legal name, phone number, email, contacts, location, camera, microphone, clipboard, or unrelated personal data, and never performs background telemetry or automatic crash uploads.</p>
        </section>

        <section id="storage">
          <h2>3. Storage Location & Retention</h2>
          <p>All application state lives strictly inside your current Windows user profile:</p>
          <p><code>%LOCALAPPDATA%\HotelPriceMonitor\</code></p>

          <div tabindex="0" role="region" aria-labelledby="storage-table-caption-en" class="table-wrapper">
            <table class="storage-table en-table">
              <caption id="storage-table-caption-en" class="sr-only">Local storage files and protection details</caption>
              <thead>
                <tr>
                  <th>File / Directory</th>
                  <th>Purpose</th>
                  <th>Protection</th>
                </tr>
              </thead>
              <tbody>
                <tr v-for="row in STORAGE_ROWS_EN" :key="row.path">
                  <th><code>{{ row.path }}</code></th>
                  <td>{{ row.purpose }}</td>
                  <td>{{ row.encryption }}</td>
                </tr>
              </tbody>
            </table>
          </div>

          <p>Data remains locally on your device until you clear or delete it. No cloud sync or remote backup is performed.</p>
        </section>

        <section id="network">
          <h2>4. Network Requests & Third Parties</h2>
          <ol>
            <li><strong>Ctrip API domains</strong> (e.g. <code>m.ctrip.com</code>): used solely for sign-in, hotel search, room price polling, and reading your display profile. If proxy pool is enabled, queries route through the nodes you configured.</li>
            <li><strong>Your Gotify server</strong> (optional): contacted only when you enable Gotify alerts and enter a server URL and application token.</li>
            <li><strong>Windows local notifications & audio</strong> (optional): displayed/played entirely on your local PC.</li>
            <li><strong>Microsoft Edge WebView2</strong>: embedded browser runtime operates under Microsoft's own privacy statement.</li>
          </ol>
        </section>

        <section id="permissions">
          <h2>5. System Permissions</h2>
          <ul>
            <li>Internet access (for Ctrip queries and optional Gotify alerts);</li>
            <li>Read/write access to <code>%LOCALAPPDATA%\HotelPriceMonitor\</code> and user-chosen export/sound files;</li>
            <li>Windows toast notifications, taskbar status badges, and system tray icon display.</li>
          </ul>
          <p>The App never requests camera, microphone, geolocation, or contacts permissions.</p>
        </section>

        <section id="security">
          <h2>6. Security Measures</h2>
          <ul>
            <li>Sign-in cookies and proxy passwords default to Windows DPAPI encryption scoped to your Windows account.</li>
            <li>Platform queries communicate over HTTPS.</li>
            <li>Crash dialogs include common credential redaction before saving or copying diagnostic logs.</li>
          </ul>
        </section>

        <section id="deletion">
          <h2>7. Your Controls & Data Deletion</h2>
          <ul>
            <li><strong>Sign out / Remove account</strong>: immediately clears stored cookies and WebView session state.</li>
            <li><strong>Clear history</strong>: delete price-drop records, room price histories, or recent searches directly inside the App.</li>
            <li><strong>Complete removal</strong>: exit the App and delete <code>%LOCALAPPDATA%\HotelPriceMonitor\</code> (along with removing the portable folder or uninstalling the Store/MSIX app).</li>
          </ul>
        </section>

        <section id="contact">
          <h2>8. Updates & Contact</h2>
          <p>Policy changes are published directly on this page with an updated effective date. Questions or feedback are always welcome via GitHub Issues:</p>
          <p><a :href="ISSUES_URL" target="_blank" rel="noopener noreferrer">{{ ISSUES_URL }}</a></p>
        </section>

        <footer class="doc-end">
          <a href="./index.html">← Back to Home</a>
          <a href="./privacy.html">查看中文隐私政策</a>
        </footer>
      </article>
    </main>

    <SiteFooter locale="en" />
  </div>
</template>

<style scoped>
.en-table {
  --label-2: "Purpose";
  --label-3: "Protection";
}
</style>
