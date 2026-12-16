import type { PortalTheme, ThemeMode } from "./types";

const TokenName = /^--portal-[a-z0-9-]{1,40}$/;
// Colours, lengths and font lists only: no url(), no way to close the declaration or inject another rule.
const TokenValue = /^[a-zA-Z0-9 #%.,()'"\-+/]{1,200}$/;

/** The portal's two built-in themes. Systems read these as CSS custom properties. */
export const themes: Record<ThemeMode, PortalTheme> = {
  light: {
    mode: "light",
    tokens: {
      "--portal-font": "system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif",
      "--portal-bg": "#f5f7fa",
      "--portal-surface": "#ffffff",
      "--portal-text": "#1f2933",
      "--portal-muted": "#616e7c",
      "--portal-border": "#e4e7eb",
      "--portal-accent": "#2f5bea",
      "--portal-accent-text": "#ffffff",
      "--portal-success": "#0e7c4a",
      "--portal-warning": "#a15c07",
      "--portal-danger": "#c81e1e",
      "--portal-radius": "8px",
    },
  },
  dark: {
    mode: "dark",
    tokens: {
      "--portal-font": "system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif",
      "--portal-bg": "#12161c",
      "--portal-surface": "#1c222b",
      "--portal-text": "#e6e9ef",
      "--portal-muted": "#9aa5b1",
      "--portal-border": "#2e3744",
      "--portal-accent": "#7b9cff",
      "--portal-accent-text": "#0b1020",
      "--portal-success": "#4cc38a",
      "--portal-warning": "#f0b45b",
      "--portal-danger": "#ff7a7a",
      "--portal-radius": "8px",
    },
  },
};

/** Keeps only well-formed `--portal-*` tokens, so a theme received over postMessage cannot inject CSS. */
export function sanitizeTheme(theme: unknown): PortalTheme | null {
  if (!theme || typeof theme !== "object") return null;
  const { mode, tokens } = theme as { mode?: unknown; tokens?: unknown };
  if (mode !== "light" && mode !== "dark") return null;
  if (!tokens || typeof tokens !== "object") return null;
  const clean: Record<string, string> = {};
  for (const [name, value] of Object.entries(tokens as Record<string, unknown>)) {
    if (TokenName.test(name) && typeof value === "string" && TokenValue.test(value)) clean[name] = value;
  }
  return { mode, tokens: clean };
}

/** Sets the tokens as CSS custom properties on `element` and `data-portal-theme` to the mode. */
export function applyTheme(element: HTMLElement, theme: PortalTheme): void {
  const safe = sanitizeTheme(theme);
  if (!safe) return;
  for (const [name, value] of Object.entries(safe.tokens)) element.style.setProperty(name, value);
  element.dataset.portalTheme = safe.mode;
  element.style.colorScheme = safe.mode;
}
