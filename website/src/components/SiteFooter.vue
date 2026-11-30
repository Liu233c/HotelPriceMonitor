<script setup lang="ts">
import { ISSUES_URL, RELEASES_URL, REPO_URL, STORE_URL } from '../data/siteContent';

defineProps<{
  locale: 'zh' | 'en';
}>();
</script>

<template>
  <footer class="site-footer">
    <div class="container footer-inner">
      <div class="footer-brand">
        <strong>{{ locale === 'en' ? 'HotelPriceMonitor' : '携程酒店价格监控 · HotelPriceMonitor' }}</strong>
        <p class="footer-note">
          {{
            locale === 'en'
              ? 'Open-source Windows 10/11 desktop app (MIT License). Independent third-party tool, not affiliated with Trip.com Group.'
              : '面向 Windows 10 / 11 的第三方开源桌面工具（MIT 协议，目前仅支持携程酒店监控），与携程集团无任何隶属或合作关系。'
          }}
        </p>
      </div>

      <nav class="footer-links" :aria-label="locale === 'en' ? 'Footer navigation' : '页脚链接'">
        <a :href="locale === 'en' ? './index.html' : './index.html'">{{ locale === 'en' ? 'Home' : '项目主页' }}</a>
        <a :href="STORE_URL" target="_blank" rel="noopener noreferrer">Microsoft Store</a>
        <a :href="RELEASES_URL" target="_blank" rel="noopener noreferrer">Releases</a>
        <a :href="REPO_URL" target="_blank" rel="noopener noreferrer">GitHub</a>
        <a :href="locale === 'en' ? './privacy.html' : './privacy.html'">{{ locale === 'en' ? '中文隐私政策' : '隐私政策' }}</a>
        <a :href="locale === 'en' ? './privacy-en.html' : './privacy-en.html'">{{ locale === 'en' ? 'Privacy Policy' : 'English Privacy' }}</a>
        <a :href="ISSUES_URL" target="_blank" rel="noopener noreferrer">{{ locale === 'en' ? 'Issues' : '问题反馈' }}</a>
      </nav>
    </div>
  </footer>
</template>

<style scoped>
.site-footer {
  margin-block-start: 4.5rem;
  border-block-start: 1px solid var(--border-subtle);
  background: var(--bg-subtle);
  padding-block: 2.25rem;
}

.footer-inner {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-start;
  justify-content: space-between;
  gap: 1.5rem;
}

.footer-brand {
  max-inline-size: 34rem;
}

.footer-brand strong {
  font-size: 0.96rem;
}

.footer-note {
  margin: 0.35rem 0 0;
  color: var(--ink-tertiary);
  font-size: 0.85rem;
}

.footer-links {
  display: flex;
  flex-wrap: wrap;
  gap: 0.65rem 1.2rem;
  font-size: 0.88rem;
}

.footer-links a {
  color: var(--ink-secondary);
}

.footer-links a:hover {
  color: var(--accent);
}
</style>
