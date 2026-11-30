<script setup lang="ts">
import { onMounted, onUnmounted, ref, watch, nextTick } from 'vue';
import type { NavLinkItem } from '../types/site';
import { useColorScheme } from '../composables/useTheme';
import appIconUrl from '../assets/app-icon.png';

const props = defineProps<{
  brandTitle: string;
  brandSubtitle: string;
  homeHref: string;
  navAriaLabel: string;
  menuLabel: string;
  themeToggleLabel: string;
  links: NavLinkItem[];
}>();

const { toggleColorScheme } = useColorScheme();

const headerEl = ref<HTMLElement | null>(null);
const innerEl = ref<HTMLElement | null>(null);
const menuEl = ref<HTMLUListElement | null>(null);
const isWide = ref(false);
const isMeasuring = ref(false);

let resizeObserver: ResizeObserver | null = null;
let lastCollapsedHeaderWidth = 0;

function syncPopoverState(wide: boolean) {
  const menu = menuEl.value;
  if (!menu) return;

  const wasOpen = !wide && menu.matches(':popover-open');
  if (wide) {
    menu.removeAttribute('popover');
  } else {
    menu.setAttribute('popover', 'auto');
    if (wasOpen) {
      try {
        menu.showPopover();
      } catch {
        // Ignore if already open or top-layer unavailable
      }
    }
  }
}

function measureLayout(forceMeasure = false) {
  const header = headerEl.value;
  const inner = innerEl.value;
  const menu = menuEl.value;
  if (!header || !inner || !menu) return;

  const headerWidth = header.getBoundingClientRect().width;
  if (!isWide.value && !forceMeasure && headerWidth <= lastCollapsedHeaderWidth) {
    return;
  }

  const wasWide = isWide.value;
  const wasOpen = !wasWide && menu.matches(':popover-open');

  isMeasuring.value = true;
  if (!wasWide) {
    isWide.value = true;
    menu.removeAttribute('popover');
  }

  // Wait synchronously using DOM measurement class
  requestAnimationFrame(() => {
    const h = headerEl.value;
    const inn = innerEl.value;
    const m = menuEl.value;
    if (!h || !inn || !m) return;

    h.classList.add('is-wide', 'is-measuring');
    m.removeAttribute('popover');

    const fits = inn.scrollWidth <= inn.clientWidth + 1;
    isWide.value = fits;
    if (!fits) {
      lastCollapsedHeaderWidth = h.getBoundingClientRect().width;
      m.setAttribute('popover', 'auto');
      if (wasOpen) {
        try {
          m.showPopover();
        } catch {
          // Ignore
        }
      }
    } else {
      lastCollapsedHeaderWidth = 0;
    }

    requestAnimationFrame(() => {
      isMeasuring.value = false;
      h.classList.remove('is-measuring');
    });
  });
}

function closeMenuIfCollapsed() {
  const menu = menuEl.value;
  if (!isWide.value && menu && menu.matches(':popover-open')) {
    try {
      menu.hidePopover();
    } catch {
      // Ignore
    }
  }
}

watch(
  () => props.links,
  async () => {
    await nextTick();
    measureLayout(true);
  },
  { deep: true }
);

onMounted(() => {
  syncPopoverState(isWide.value);
  measureLayout(true);

  if (typeof ResizeObserver !== 'undefined') {
    resizeObserver = new ResizeObserver(() => {
      measureLayout(false);
    });
    if (headerEl.value) resizeObserver.observe(headerEl.value);
    if (menuEl.value) resizeObserver.observe(menuEl.value);
  }
});

onUnmounted(() => {
  resizeObserver?.disconnect();
});
</script>

<template>
  <header
    ref="headerEl"
    class="site-header"
    :class="{ 'is-wide': isWide, 'is-measuring': isMeasuring }"
  >
    <div ref="innerEl" class="container header-inner">
      <a class="site-logo" :href="homeHref">
        <img :src="appIconUrl" width="32" height="32" alt="" aria-hidden="true" class="logo-img" />
        <span class="logo-text">
          <strong class="logo-title">{{ brandTitle }}</strong>
          <span class="logo-sub">{{ brandSubtitle }}</span>
        </span>
      </a>

      <nav class="site-nav" :aria-label="navAriaLabel">
        <ul ref="menuEl" id="site-menu" class="site-menu" popover="auto">
          <li v-for="item in links" :key="item.id">
            <a
              class="nav-link"
              :href="item.href"
              :aria-current="item.current ? 'page' : undefined"
              :target="item.external ? '_blank' : undefined"
              :rel="item.external ? 'noopener noreferrer' : undefined"
              @click="closeMenuIfCollapsed"
            >
              <span>{{ item.label }}</span>
            </a>
          </li>
        </ul>
      </nav>

      <div class="header-actions">
        <button
          type="button"
          class="theme-toggle"
          :aria-label="themeToggleLabel"
          :title="themeToggleLabel"
          @click="toggleColorScheme"
        >
          <span class="icon-sun" aria-hidden="true">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
              <circle cx="12" cy="12" r="4" />
              <path d="M12 2v2M12 20v2M4.93 4.93l1.41 1.41M17.66 17.66l1.41 1.41M2 12h2M20 12h2M6.34 17.66l-1.41 1.41M19.07 4.93l-1.41 1.41" />
            </svg>
          </span>
          <span class="icon-moon" aria-hidden="true">
            <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round">
              <path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79z" />
            </svg>
          </span>
          <span class="sr-only">{{ themeToggleLabel }}</span>
        </button>

        <button
          class="menu-button"
          type="button"
          popovertarget="site-menu"
          popovertargetaction="toggle"
          aria-controls="site-menu"
        >
          <svg viewBox="0 0 24 24" width="18" height="18" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" aria-hidden="true">
            <line x1="4" y1="7" x2="20" y2="7" />
            <line x1="4" y1="12" x2="20" y2="12" />
            <line x1="4" y1="17" x2="20" y2="17" />
          </svg>
          <span>{{ menuLabel }}</span>
        </button>
      </div>
    </div>
  </header>
</template>

<style scoped>
.site-header {
  position: sticky;
  inset-block-start: 0;
  z-index: 40;
  background: var(--bg-glass);
  backdrop-filter: saturate(180%) blur(18px);
  border-block-end: 1px solid var(--border-subtle);
}

.header-inner {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 1rem;
  min-block-size: 4.25rem;
}

.header-inner > * {
  flex-shrink: 0;
  white-space: nowrap;
}

.site-logo {
  display: inline-flex;
  align-items: center;
  gap: 0.7rem;
  color: var(--ink-primary);
}

.logo-img {
  border-radius: 8px;
  box-shadow: var(--shadow-sm);
}

.logo-text {
  display: flex;
  flex-direction: column;
  line-height: 1.2;
}

.logo-title {
  font-size: 0.98rem;
  font-weight: 700;
  letter-spacing: -0.01em;
}

.logo-sub {
  font-size: 0.74rem;
  color: var(--ink-tertiary);
}

.header-actions {
  display: inline-flex;
  align-items: center;
  gap: 0.5rem;
}

.theme-toggle,
.menu-button {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  gap: 0.45rem;
  min-block-size: 2.35rem;
  padding-inline: 0.7rem;
  border-radius: var(--radius-sm);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface);
  color: var(--ink-primary);
  font: inherit;
  font-size: 0.88rem;
  font-weight: 500;
  cursor: pointer;
  transition: background-color 0.16s ease, border-color 0.16s ease;
}

.theme-toggle {
  inline-size: 2.35rem;
  padding-inline: 0;
}

.theme-toggle:hover,
.menu-button:hover {
  background: var(--bg-surface-hover);
  border-color: var(--border-strong);
}

.menu-button {
  anchor-name: --menu-button;
}

.site-menu {
  position: fixed;
  inset: auto;
  inset-block-start: 4.5rem;
  inset-block-start: anchor(--menu-button bottom);
  inset-inline-end: 1rem;
  inline-size: min(82dvw, 20rem);
  max-inline-size: calc(100dvw - 2rem);
  block-size: fit-content;
  max-block-size: calc(100dvh - 6rem);
  margin-block-start: 0.5rem;
  padding: 0.5rem;
  list-style: none;
  border-radius: var(--radius-md);
  border: 1px solid var(--border-strong);
  background: var(--bg-surface-solid);
  box-shadow: var(--shadow-lg);
  overflow: auto;
}

@media (prefers-reduced-motion: no-preference) {
  .site-menu {
    opacity: 0;
    translate: 0 -6px;
    transition: opacity 0.18s ease-out, translate 0.18s ease-out, display 0.18s, overlay 0.18s;
    transition-behavior: allow-discrete;
  }

  .site-menu:is(:popover-open, .\:popover-open) {
    opacity: 1;
    translate: 0 0;

    @starting-style {
      opacity: 0;
      translate: 0 -6px;
    }
  }
}

.nav-link {
  position: relative;
  display: flex;
  align-items: center;
  padding: 0.55rem 0.85rem;
  border-radius: var(--radius-sm);
  color: var(--ink-secondary);
  font-size: 0.92rem;
  font-weight: 500;
  transition: background-color 0.15s ease, color 0.15s ease;
}

.nav-link:hover {
  background: var(--accent-soft);
  color: var(--ink-primary);
}

.nav-link[aria-current="page"] {
  color: var(--accent);
  font-weight: 600;
  background: var(--accent-soft);
  box-shadow: inset 0 -2px 0 var(--accent);
}

.site-header.is-wide .menu-button {
  display: none;
}

.site-header.is-wide .site-nav {
  margin-inline-start: auto;
}

.site-header.is-wide .site-menu {
  position: static;
  display: flex;
  align-items: center;
  gap: 0.25rem;
  inline-size: auto;
  max-inline-size: none;
  block-size: auto;
  max-block-size: none;
  overflow: visible;
  margin: 0;
  padding: 0;
  border: 0;
  background: transparent;
  box-shadow: none;
  opacity: 1;
  translate: 0 0;
}

.site-header.is-wide .site-menu::backdrop {
  display: none;
}

.site-header.is-measuring *,
.site-header.is-measuring {
  transition: none !important;
}
</style>
