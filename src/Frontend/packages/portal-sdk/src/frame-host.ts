import { envelope, parseSystemMessage, type ShellToSystem, type SystemToShell } from "./protocol";
import type { NavigationTarget, PortalTheme, PortalUser, ToastRequest } from "./types";

export interface FrameBridgeOptions {
  /** The iframe the system is shown in. Only messages from its window are accepted. */
  frame: HTMLIFrameElement;
  systemId: string;
  basePath: string;
  /** Only messages from this origin are accepted, and messages are only sent to it. Defaults to the shell's origin. */
  origin?: string;
  /** What to send when the system says it is ready. Read each time, so it is always current. */
  getContext(): { path: string; user: PortalUser; theme: PortalTheme };
  /** The page loaded the bridge client and asked for the context. */
  onReady?(): void;
  onNavigated?(path: string, title?: string): void;
  onNavigate?(target: NavigationTarget): void;
  onResize?(height: number): void;
  onNotify?(toast: ToastRequest): void;
  /** The window to listen on; the shell's window by default. */
  host?: Window;
}

export interface FrameBridge {
  sendTheme(theme: PortalTheme): void;
  navigate(path: string): void;
  dispose(): void;
}

/** The shell's end of the iframe bridge. */
export function createFrameBridge(options: FrameBridgeOptions): FrameBridge {
  const host = options.host ?? window;
  const origin = options.origin ?? host.location.origin;

  const post = <T extends keyof ShellToSystem>(type: T, payload: ShellToSystem[T]) =>
    options.frame.contentWindow?.postMessage(envelope<ShellToSystem, T>(type, payload), origin);

  const listener = (event: MessageEvent) => {
    // Only the system's own frame, served from the expected origin, may talk to the shell.
    if (event.source !== options.frame.contentWindow || event.origin !== origin) return;
    const message = parseSystemMessage(event.data);
    if (!message) return;

    switch (message.type) {
      case "ready": {
        const context = options.getContext();
        post("context", { systemId: options.systemId, basePath: options.basePath, ...context });
        options.onReady?.();
        break;
      }
      case "navigated": {
        const payload = message.payload as SystemToShell["navigated"];
        options.onNavigated?.(payload.path, payload.title);
        break;
      }
      case "navigate":
        options.onNavigate?.(message.payload as SystemToShell["navigate"]);
        break;
      case "resize":
        options.onResize?.((message.payload as SystemToShell["resize"]).height);
        break;
      case "notify":
        options.onNotify?.(message.payload as SystemToShell["notify"]);
        break;
    }
  };

  host.addEventListener("message", listener);
  return {
    sendTheme: (theme) => post("theme", theme),
    navigate: (path) => post("navigate", { path }),
    dispose: () => host.removeEventListener("message", listener),
  };
}
