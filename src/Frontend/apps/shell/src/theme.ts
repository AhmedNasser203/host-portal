import { applyTheme, themes, type PortalTheme, type ThemeMode } from "@host-portal/portal-sdk";
import { useCallback, useEffect, useState } from "react";

const StorageKey = "host-portal.theme";

function initialMode(): ThemeMode {
  const saved = localStorage.getItem(StorageKey);
  if (saved === "light" || saved === "dark") return saved;
  return window.matchMedia?.("(prefers-color-scheme: dark)").matches ? "dark" : "light";
}

/** The portal's theme: applied to the shell's page and handed to every system. */
export function useTheme(): [PortalTheme, () => void] {
  const [mode, setMode] = useState<ThemeMode>(initialMode);
  const theme = themes[mode];

  useEffect(() => {
    applyTheme(document.documentElement, theme);
    localStorage.setItem(StorageKey, mode);
  }, [mode, theme]);

  const toggle = useCallback(() => setMode((m) => (m === "light" ? "dark" : "light")), []);
  return [theme, toggle];
}
