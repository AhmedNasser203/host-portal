/** Longest path the shell and the bridge accept from a system. */
export const MaxPathLength = 2048;

/**
 * A path inside a system: starts with one "/", is not protocol-relative ("//host") and has no backslash or
 * control character, so it can never point the browser at another origin.
 */
export function isSafeSubPath(path: unknown): path is string {
  return typeof path === "string"
    && path.length > 0
    && path.length <= MaxPathLength
    && path.startsWith("/")
    && !path.startsWith("//")
    && !path.includes("\\")
    && !/[\u0000-\u001f\u007f]/.test(path);
}

/** Joins a system's base path and a path inside it: ("/systems/a", "/orders") -> "/systems/a/orders". */
export function joinPath(basePath: string, path: string): string {
  const base = basePath.endsWith("/") ? basePath.slice(0, -1) : basePath;
  return base + (path.startsWith("/") ? path : "/" + path);
}

/** The part of `pathname` under `basePath`, or null when it is not under it. ("/systems/a/x", "/systems/a") -> "/x". */
export function relativeTo(basePath: string, pathname: string): string | null {
  const base = basePath.endsWith("/") ? basePath.slice(0, -1) : basePath;
  if (pathname === base) return "/";
  if (!pathname.startsWith(base + "/")) return null;
  return pathname.slice(base.length);
}

export interface ShellRoute {
  /** The system id, or null for the welcome page. */
  systemId: string | null;
  /** The path inside the system. */
  path: string;
}

/** The shell's routes live in the hash: "#/leave-requests/requests/42" -> { systemId: "leave-requests", path: "/requests/42" }. */
export function parseHashRoute(hash: string): ShellRoute {
  const raw = hash.replace(/^#\/?/, "");
  if (!raw) return { systemId: null, path: "/" };
  const slash = raw.indexOf("/");
  const id = decodeURIComponent(slash < 0 ? raw : raw.slice(0, slash));
  const rest = slash < 0 ? "/" : raw.slice(slash);
  return { systemId: id || null, path: isSafeSubPath(rest) ? rest : "/" };
}

export function formatHashRoute(systemId: string, path = "/"): string {
  return `#/${encodeURIComponent(systemId)}${path === "/" ? "" : path}`;
}
