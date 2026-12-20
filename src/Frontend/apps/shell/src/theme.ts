import { applyTheme, themes, type ThemeMode } from "@host-portal/portal-sdk";
import { computed, ref, watchEffect } from "vue";

const StorageKey = "host-portal.theme";

function initialMode(): ThemeMode {
  const saved = localStorage.getItem(StorageKey);
  if (saved === "light" || saved === "dark") return saved;
  return window.matchMedia?.("(prefers-color-scheme: dark)").matches ? "dark" : "light";
}

/** The portal's theme: applied to the shell's page and handed to every system. */
export function useTheme() {
  const mode = ref<ThemeMode>(initialMode());
  // themes[...] is a plain object, so it can be posted to an iframe as it is.
  const theme = computed(() => themes[mode.value]);

  // Runs now, and again whenever mode changes.
  watchEffect(() => {
    applyTheme(document.documentElement, theme.value);
    localStorage.setItem(StorageKey, mode.value);
  });

  const toggle = () => { mode.value = mode.value === "light" ? "dark" : "light"; };
  return { theme, toggle };
}
