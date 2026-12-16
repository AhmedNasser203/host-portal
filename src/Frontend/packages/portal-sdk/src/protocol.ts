import { isSafeSubPath } from "./paths";
import { sanitizeTheme } from "./theme";
import type { NavigationTarget, NotificationSeverity, PortalTheme, PortalUser, ToastRequest } from "./types";

/**
 * The iframe bridge: messages between the shell and a system shown in an iframe (legacy systems such as System B).
 * Every message is { protocol, version, type, payload }. Both sides check the sender's window and origin, and
 * parse every message with the functions below, so a malformed or foreign message is ignored.
 */
export const BridgeProtocol = "host-portal.bridge";
export const BridgeVersion = 1;

/** Shell -> system. */
export interface ShellToSystem {
  /** Sent in answer to "ready": who is signed in, the theme and where the system lives. */
  context: { systemId: string; basePath: string; path: string; user: PortalUser; theme: PortalTheme };
  /** Sent when the user changes the theme. */
  theme: PortalTheme;
  /** Sent when the shell wants the system to show another of its own paths (for example the back button). */
  navigate: { path: string };
}

/** System -> shell. */
export interface SystemToShell {
  /** The page loaded and wants the context. */
  ready: Record<string, never>;
  /** The system moved to another path inside itself. */
  navigated: { path: string; title?: string };
  /** The system asks the shell to go somewhere, inside itself or to another system. */
  navigate: NavigationTarget;
  /** The page's content height, so the shell can size the frame. */
  resize: { height: number };
  /** A short message for the shell's toast area. */
  notify: ToastRequest;
}

export type Envelope<M, T extends keyof M = keyof M> = {
  protocol: typeof BridgeProtocol;
  version: typeof BridgeVersion;
  type: T;
  payload: M[T];
};

export type ShellMessage = { [T in keyof ShellToSystem]: Envelope<ShellToSystem, T> }[keyof ShellToSystem];
export type SystemMessage = { [T in keyof SystemToShell]: Envelope<SystemToShell, T> }[keyof SystemToShell];

export function envelope<M, T extends keyof M>(type: T, payload: M[T]): Envelope<M, T> {
  return { protocol: BridgeProtocol, version: BridgeVersion, type, payload };
}

const SystemId = /^[a-z0-9][a-z0-9-]{0,62}$/;
const Severities: NotificationSeverity[] = ["info", "success", "warning", "error"];
const MaxText = 500;

function isRecord(value: unknown): value is Record<string, unknown> {
  return !!value && typeof value === "object" && !Array.isArray(value);
}

function shortText(value: unknown, max = MaxText): value is string {
  return typeof value === "string" && value.length <= max;
}

function header(data: unknown): { type: string; payload: Record<string, unknown> } | null {
  if (!isRecord(data) || data.protocol !== BridgeProtocol || data.version !== BridgeVersion) return null;
  if (typeof data.type !== "string" || !isRecord(data.payload)) return null;
  return { type: data.type, payload: data.payload };
}

/** Parses a message a system sent to the shell. Returns null for anything that is not a valid message. */
export function parseSystemMessage(data: unknown): SystemMessage | null {
  const h = header(data);
  if (!h) return null;
  const p = h.payload;
  switch (h.type) {
    case "ready":
      return envelope<SystemToShell, "ready">("ready", {});
    case "navigated":
      if (!isSafeSubPath(p.path) || (p.title !== undefined && !shortText(p.title, 200))) return null;
      return envelope<SystemToShell, "navigated">("navigated", { path: p.path, ...(p.title ? { title: p.title as string } : {}) });
    case "navigate":
      if (!isSafeSubPath(p.path)) return null;
      if (p.systemId !== undefined && (typeof p.systemId !== "string" || !SystemId.test(p.systemId))) return null;
      return envelope<SystemToShell, "navigate">("navigate", { path: p.path, ...(p.systemId ? { systemId: p.systemId as string } : {}) });
    case "resize":
      if (typeof p.height !== "number" || !Number.isFinite(p.height) || p.height < 0 || p.height > 100_000) return null;
      return envelope<SystemToShell, "resize">("resize", { height: Math.ceil(p.height) });
    case "notify": {
      if (!shortText(p.title, 120) || !p.title || !shortText(p.message)) return null;
      const severity = Severities.includes(p.severity as NotificationSeverity) ? (p.severity as NotificationSeverity) : "info";
      return envelope<SystemToShell, "notify">("notify", { title: p.title, message: p.message as string, severity });
    }
    default:
      return null;
  }
}

/** Parses a message the shell sent to a system. Returns null for anything that is not a valid message. */
export function parseShellMessage(data: unknown): ShellMessage | null {
  const h = header(data);
  if (!h) return null;
  const p = h.payload;
  switch (h.type) {
    case "context": {
      const theme = sanitizeTheme(p.theme);
      const user = p.user;
      if (!theme || !isRecord(user) || typeof user.id !== "string" || typeof user.name !== "string") return null;
      if (typeof p.systemId !== "string" || !SystemId.test(p.systemId)) return null;
      if (!isSafeSubPath(p.basePath) || !isSafeSubPath(p.path)) return null;
      const roles = Array.isArray(user.roles) ? user.roles.filter((r): r is string => typeof r === "string") : [];
      return envelope<ShellToSystem, "context">("context", {
        systemId: p.systemId,
        basePath: p.basePath,
        path: p.path,
        theme,
        user: { id: user.id, name: user.name, email: typeof user.email === "string" ? user.email : null, roles },
      });
    }
    case "theme": {
      const theme = sanitizeTheme(p);
      return theme ? envelope<ShellToSystem, "theme">("theme", theme) : null;
    }
    case "navigate":
      return isSafeSubPath(p.path) ? envelope<ShellToSystem, "navigate">("navigate", { path: p.path }) : null;
    default:
      return null;
  }
}
