import { relativeTo } from "./paths";
import { envelope, parseShellMessage, type ShellToSystem, type SystemToShell } from "./protocol";
import { applyTheme } from "./theme";
import type { NavigationTarget, PortalTheme, ToastRequest } from "./types";

export type PortalContext = ShellToSystem["context"];

export interface ConnectOptions {
  /** The portal's origin. Defaults to this page's origin, because the gateway serves systems from the portal's origin. */
  portalOrigin?: string;
  /** Apply the portal's theme as CSS custom properties on <html>. Default true. */
  applyTheme?: boolean;
  /** Tell the shell about this page's path on load, so deep links and the address bar follow. Default true. */
  reportNavigation?: boolean;
  /** Keep the shell told about this page's height. Default true. */
  autoResize?: boolean;
  /** When the shell asks for another path: default is a normal page load. */
  onNavigateRequest?(path: string, context: PortalContext): void;
  /** Override the window (tests). */
  window?: Window;
}

export interface PortalConnection {
  /** True when this page runs inside the portal shell. */
  readonly embedded: boolean;
  /** Resolves with the context once the shell answers; never resolves when the page is not embedded. */
  readonly context: Promise<PortalContext>;
  onTheme(listener: (theme: PortalTheme) => void): () => void;
  navigate(target: NavigationTarget): void;
  reportPath(path: string, title?: string): void;
  notify(toast: ToastRequest): void;
  resize(height?: number): void;
  disconnect(): void;
}

/** A system's end of the iframe bridge. Safe to call on a page that is not in the portal: it then does nothing. */
export function connectToPortal(options: ConnectOptions = {}): PortalConnection {
  const win = options.window ?? window;
  const parent = win.parent;
  const embedded = parent !== win;
  const origin = options.portalOrigin ?? win.location.origin;
  const themeListeners = new Set<(theme: PortalTheme) => void>();
  let current: PortalContext | null = null;
  let resolveContext!: (context: PortalContext) => void;
  const context = new Promise<PortalContext>((resolve) => (resolveContext = resolve));
  let observer: ResizeObserver | null = null;
  let lastHeight = -1;

  const post = <T extends keyof SystemToShell>(type: T, payload: SystemToShell[T]) => {
    if (embedded) parent.postMessage(envelope<SystemToShell, T>(type, payload), origin);
  };

  const setTheme = (theme: PortalTheme) => {
    if (options.applyTheme !== false) applyTheme(win.document.documentElement, theme);
    themeListeners.forEach((listener) => listener(theme));
  };

  const pathOf = (ctx: PortalContext) =>
    (relativeTo(ctx.basePath, win.location.pathname) ?? "/") + win.location.search;

  const listener = (event: MessageEvent) => {
    // Only the window that framed this page, on the portal's origin, is the shell.
    if (event.source !== parent || event.origin !== origin) return;
    const message = parseShellMessage(event.data);
    if (!message) return;

    switch (message.type) {
      case "context": {
        current = message.payload as PortalContext;
        setTheme(current.theme);
        if (options.reportNavigation !== false) post("navigated", { path: pathOf(current), title: win.document.title });
        resolveContext(current);
        break;
      }
      case "theme":
        setTheme(message.payload as PortalTheme);
        break;
      case "navigate": {
        const path = (message.payload as ShellToSystem["navigate"]).path;
        if (!current || pathOf(current) === path) break;
        if (options.onNavigateRequest) options.onNavigateRequest(path, current);
        else win.location.assign(current.basePath.replace(/\/$/, "") + path);
        break;
      }
    }
  };

  const measure = () => {
    const height = win.document.documentElement.scrollHeight;
    if (height !== lastHeight) {
      lastHeight = height;
      post("resize", { height });
    }
  };

  if (embedded) {
    win.addEventListener("message", listener);
    post("ready", {});
    if (options.autoResize !== false && "ResizeObserver" in win) {
      observer = new (win as typeof globalThis & Window).ResizeObserver(measure);
      observer.observe(win.document.documentElement);
    }
  }

  return {
    embedded,
    context,
    onTheme(listener) {
      themeListeners.add(listener);
      return () => themeListeners.delete(listener);
    },
    navigate: (target) => post("navigate", target),
    reportPath: (path, title) => post("navigated", { path, ...(title ? { title } : {}) }),
    notify: (toast) => post("notify", toast),
    resize: (height) => (height === undefined ? measure() : post("resize", { height })),
    disconnect() {
      win.removeEventListener("message", listener);
      observer?.disconnect();
      themeListeners.clear();
    },
  };
}
