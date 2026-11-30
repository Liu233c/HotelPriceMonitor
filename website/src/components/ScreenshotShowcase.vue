<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue';
import { SCREENSHOTS } from '../data/siteContent';

const activeId = ref<'find-rooms' | 'monitor' | 'push'>('monitor');
const dialogRef = ref<HTMLDialogElement | null>(null);
const previewSlideId = ref<'find-rooms' | 'monitor' | 'push'>('monitor');

const activeSlide = computed(
  () => SCREENSHOTS.find((s) => s.id === activeId.value) ?? SCREENSHOTS[0]
);

const previewSlide = computed(
  () => SCREENSHOTS.find((s) => s.id === previewSlideId.value) ?? SCREENSHOTS[0]
);

function openLightbox(id: 'find-rooms' | 'monitor' | 'push') {
  previewSlideId.value = id;
  dialogRef.value?.showModal();
}

function closeLightbox() {
  dialogRef.value?.close();
}

let pressedOutside = false;

function isPointerOutsideDialog(e: PointerEvent, dialog: HTMLDialogElement): boolean {
  const r = dialog.getBoundingClientRect();
  return e.clientX < r.left || e.clientX > r.right || e.clientY < r.top || e.clientY > r.bottom;
}

function onDialogPointerDown(e: PointerEvent) {
  const dialog = dialogRef.value;
  if (!dialog || 'closedBy' in HTMLDialogElement.prototype) return;
  pressedOutside = isPointerOutsideDialog(e, dialog);
}

function onDialogPointerUp(e: PointerEvent) {
  const dialog = dialogRef.value;
  if (!dialog || 'closedBy' in HTMLDialogElement.prototype) return;
  if (pressedOutside && isPointerOutsideDialog(e, dialog)) {
    dialog.close();
  }
  pressedOutside = false;
}

onMounted(() => {
  const dialog = dialogRef.value;
  if (dialog && !('closedBy' in HTMLDialogElement.prototype)) {
    dialog.addEventListener('pointerdown', onDialogPointerDown);
    dialog.addEventListener('pointerup', onDialogPointerUp);
  }
});

onUnmounted(() => {
  const dialog = dialogRef.value;
  if (dialog) {
    dialog.removeEventListener('pointerdown', onDialogPointerDown);
    dialog.removeEventListener('pointerup', onDialogPointerUp);
  }
});
</script>

<template>
  <section id="preview" class="showcase container" aria-labelledby="showcase-heading">
    <div class="section-head">
      <div>
        <p class="eyebrow">实机运行截图 · 浅/深色自动适配</p>
        <h2 id="showcase-heading">真实界面与交互体验</h2>
      </div>
      <div class="segmented" role="tablist" aria-label="切换应用界面预览">
        <button
          v-for="item in SCREENSHOTS"
          :key="item.id"
          type="button"
          role="tab"
          :aria-selected="activeId === item.id"
          :class="['seg-btn', { active: activeId === item.id }]"
          @click="activeId = item.id"
        >
          {{ item.tabLabel }}
        </button>
      </div>
    </div>

    <div class="showcase-card">
      <div class="showcase-media">
        <button
          type="button"
          class="zoom-trigger"
          :aria-label="`放大查看：${activeSlide.title}`"
          @click="openLightbox(activeSlide.id)"
        >
          <img
            class="shot-img shot-light"
            :src="activeSlide.lightSrc"
            :alt="activeSlide.alt"
            decoding="async"
          />
          <img
            class="shot-img shot-dark"
            :src="activeSlide.darkSrc"
            :alt="activeSlide.alt"
            decoding="async"
          />
          <span class="zoom-pill" aria-hidden="true">点击查看大图</span>
        </button>
      </div>

      <div class="showcase-info">
        <span class="tag-pill">{{ activeSlide.tabLabel }}</span>
        <h3>{{ activeSlide.title }}</h3>
        <p class="slide-caption">{{ activeSlide.caption }}</p>
        <ul class="slide-points">
          <li v-for="point in activeSlide.highlights" :key="point">{{ point }}</li>
        </ul>
        <p class="theme-hint">
          提示：点击右上角太阳/月亮图标切换网页浅色或深色主题，上方实机截图会同步切换对应模式。
        </p>
      </div>
    </div>

    <!-- Native Modal Lightbox (per modern-web-guidance `dialog`) -->
    <dialog
      ref="dialogRef"
      class="lightbox-dialog"
      aria-labelledby="lightbox-title"
      closedby="any"
    >
      <div class="lightbox-head">
        <h1 id="lightbox-title" class="lightbox-title">{{ previewSlide.title }}</h1>
        <button type="button" class="lightbox-close" autofocus @click="closeLightbox">
          关闭
        </button>
      </div>
      <div class="lightbox-body">
        <img class="shot-img shot-light" :src="previewSlide.lightSrc" :alt="previewSlide.alt" />
        <img class="shot-img shot-dark" :src="previewSlide.darkSrc" :alt="previewSlide.alt" />
      </div>
      <p class="lightbox-caption">{{ previewSlide.caption }}</p>
    </dialog>
  </section>
</template>

<style scoped>
.showcase {
  padding-block: 2rem 3.5rem;
}

.section-head {
  display: flex;
  flex-wrap: wrap;
  align-items: flex-end;
  justify-content: space-between;
  gap: 1.25rem;
  margin-block-end: 1.5rem;
}

.eyebrow {
  margin: 0 0 0.35rem;
  color: var(--accent);
  font-size: 0.84rem;
  font-weight: 600;
  letter-spacing: 0.03em;
}

h2 {
  margin: 0;
  font-size: clamp(1.45rem, 2.5vw, 1.95rem);
  letter-spacing: -0.02em;
}

.segmented {
  display: inline-flex;
  padding: 0.25rem;
  border-radius: var(--radius-md);
  border: 1px solid var(--border-subtle);
  background: var(--bg-subtle);
  gap: 0.25rem;
}

.seg-btn {
  border: 0;
  background: transparent;
  color: var(--ink-secondary);
  font: inherit;
  font-size: 0.9rem;
  font-weight: 500;
  padding: 0.48rem 1rem;
  border-radius: var(--radius-sm);
  cursor: pointer;
  transition: background-color 0.16s ease, color 0.16s ease, box-shadow 0.16s ease;
}

.seg-btn:hover {
  color: var(--ink-primary);
}

.seg-btn.active {
  background: var(--bg-surface-solid);
  color: var(--ink-primary);
  font-weight: 600;
  box-shadow: var(--shadow-sm);
}

.showcase-card {
  display: grid;
  grid-template-columns: minmax(0, 1.45fr) minmax(0, 1fr);
  gap: 1.75rem;
  align-items: center;
  padding: 1.35rem;
  border-radius: var(--radius-lg);
  border: 1px solid var(--border-subtle);
  background: var(--bg-surface);
  box-shadow: var(--shadow-md);
}

.showcase-media {
  position: relative;
}

.zoom-trigger {
  position: relative;
  display: block;
  inline-size: 100%;
  padding: 0;
  border: 1px solid var(--border-subtle);
  border-radius: var(--radius-md);
  overflow: hidden;
  background: var(--bg-subtle);
  cursor: zoom-in;
}

.shot-img {
  inline-size: 100%;
  block-size: auto;
}

.zoom-pill {
  position: absolute;
  inset-inline-end: 0.85rem;
  inset-block-end: 0.85rem;
  padding: 0.35rem 0.75rem;
  border-radius: var(--radius-pill);
  background: light-dark(rgba(15, 23, 42, 0.72), rgba(15, 23, 42, 0.85));
  color: #fff;
  font-size: 0.78rem;
  font-weight: 500;
  opacity: 0.88;
  transition: opacity 0.15s ease;
}

.zoom-trigger:hover .zoom-pill {
  opacity: 1;
}

.showcase-info {
  padding-inline: 0.5rem;
}

.tag-pill {
  display: inline-block;
  padding: 0.25rem 0.7rem;
  border-radius: var(--radius-pill);
  background: var(--accent-soft);
  color: var(--accent);
  font-size: 0.8rem;
  font-weight: 600;
}

.showcase-info h3 {
  margin: 0.75rem 0 0.5rem;
  font-size: 1.32rem;
  line-height: 1.35;
}

.slide-caption {
  margin: 0 0 1rem;
  color: var(--ink-secondary);
  font-size: 0.94rem;
}

.slide-points {
  margin: 0 0 1.1rem;
  padding-inline-start: 1.15rem;
  display: grid;
  gap: 0.55rem;
  color: var(--ink-primary);
  font-size: 0.93rem;
}

.theme-hint {
  margin: 0;
  padding: 0.65rem 0.85rem;
  border-radius: var(--radius-sm);
  background: var(--bg-subtle);
  color: var(--ink-secondary);
  font-size: 0.82rem;
}

/* Lightbox modal sizing */
.lightbox-dialog {
  inline-size: min(94dvw, 1180px);
  max-block-size: 92dvh;
  margin: auto;
  padding: 1.15rem 1.25rem;
  border-radius: var(--radius-lg);
  border: 1px solid var(--border-strong);
  background: var(--bg-surface-solid);
  color: var(--ink-primary);
  box-shadow: var(--shadow-lg);
}

.lightbox-head {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 1rem;
  margin-block-end: 0.85rem;
}

.lightbox-title {
  margin: 0;
  font-size: 1.05rem;
  font-weight: 600;
}

.lightbox-close {
  border: 1px solid var(--border-strong);
  background: var(--bg-subtle);
  color: var(--ink-primary);
  font: inherit;
  font-size: 0.86rem;
  font-weight: 500;
  padding: 0.4rem 0.9rem;
  border-radius: var(--radius-sm);
  cursor: pointer;
}

.lightbox-body {
  overflow: auto;
  border-radius: var(--radius-md);
  border: 1px solid var(--border-subtle);
}

.lightbox-caption {
  margin: 0.75rem 0 0;
  color: var(--ink-secondary);
  font-size: 0.86rem;
}

@media (max-width: 900px) {
  .showcase-card {
    grid-template-columns: 1fr;
  }
}
</style>

<style>
/* Unscoped theme-synchronized image visibility (following modern-web-guidance `dark-mode-toggle`) */
.shot-dark {
  display: none;
}

.shot-light {
  display: block;
}

@media (prefers-color-scheme: dark) {
  :root:not(:has(> head > meta[name="color-scheme"][content="light"])) .shot-light {
    display: none;
  }
  :root:not(:has(> head > meta[name="color-scheme"][content="light"])) .shot-dark {
    display: block;
  }
}

:root:has(> head > meta[name="color-scheme"][content="dark"]) .shot-light {
  display: none;
}

:root:has(> head > meta[name="color-scheme"][content="dark"]) .shot-dark {
  display: block;
}
</style>
