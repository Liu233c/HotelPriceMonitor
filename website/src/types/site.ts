export type PageKey = 'home' | 'privacy-zh' | 'privacy-en';

export type Locale = 'zh-CN' | 'en-US';

export interface NavLinkItem {
  id: string;
  label: string;
  href: string;
  current?: boolean;
  external?: boolean;
}

export interface FeatureItem {
  id: string;
  badge: string;
  title: string;
  description: string;
  iconPath: string;
}

export interface ScreenshotSlide {
  id: 'find-rooms' | 'monitor' | 'push';
  tabLabel: string;
  title: string;
  caption: string;
  lightSrc: string;
  darkSrc: string;
  alt: string;
  highlights: string[];
}

export interface DownloadOption {
  id: 'store' | 'selfcontained' | 'frameworkdependent' | 'sideload';
  title: string;
  subtitle: string;
  badge?: string;
  recommended?: boolean;
  meta: string;
  href: string;
  ctaLabel: string;
}

export interface ChangelogItem {
  version: string;
  date: string;
  tagUrl: string;
  highlights: string[];
}

export interface FaqEntry {
  id: string;
  question: string;
  answer: string;
}

export interface StorageRow {
  path: string;
  purpose: string;
  encryption: string;
}
