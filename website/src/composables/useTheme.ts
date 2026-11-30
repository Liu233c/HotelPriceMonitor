import { onMounted, onUnmounted } from 'vue';

const STORAGE_KEY = 'color-scheme';
type ExplicitScheme = 'light' | 'dark';

function readStoredScheme(): ExplicitScheme | null {
  try {
    const val = localStorage.getItem(STORAGE_KEY);
    return val === 'light' || val === 'dark' ? val : null;
  } catch {
    return null;
  }
}

function getSystemScheme(): ExplicitScheme {
  return window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
}

function applyMetaScheme(stored: ExplicitScheme | null): void {
  const meta = document.querySelector<HTMLMetaElement>('meta[name="color-scheme"]');
  if (meta) {
    meta.content = stored ?? 'light dark';
  }
}

/**
 * Two-state color-scheme toggle conforming to modern-web-guidance `dark-mode-toggle`:
 * - Default follows OS (`light dark`, no localStorage entry).
 * - Toggling switches to the opposite of the currently rendered scheme.
 * - Switching back to match the current OS preference removes the stored override
 *   so future OS light/dark schedules continue to work automatically.
 * - Never clears stored overrides automatically on OS `matchMedia` change.
 */
export function useColorScheme() {
  const toggleColorScheme = () => {
    const currentStored = readStoredScheme();
    const system = getSystemScheme();
    const currentRendered: ExplicitScheme = currentStored ?? system;
    const target: ExplicitScheme = currentRendered === 'dark' ? 'light' : 'dark';

    if (target === system) {
      try {
        localStorage.removeItem(STORAGE_KEY);
      } catch {
        // Ignore storage errors (private mode / blocked site data)
      }
      applyMetaScheme(null);
    } else {
      try {
        localStorage.setItem(STORAGE_KEY, target);
      } catch {
        // Still apply visually even when storage cannot persist
      }
      applyMetaScheme(target);
    }
  };

  const handleStorage = (event: StorageEvent) => {
    if (event.key === STORAGE_KEY || event.key === null) {
      applyMetaScheme(readStoredScheme());
    }
  };

  onMounted(() => {
    applyMetaScheme(readStoredScheme());
    window.addEventListener('storage', handleStorage);
  });

  onUnmounted(() => {
    window.removeEventListener('storage', handleStorage);
  });

  return { toggleColorScheme };
}
