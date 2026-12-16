/** The signed-in user as the shell knows them. Display information only: systems authenticate through the gateway. */
export interface PortalUser {
  id: string;
  name: string;
  email?: string | null;
  roles: string[];
}

export type ThemeMode = "light" | "dark";

/**
 * The portal's look, shared with every system. Tokens are CSS custom properties whose names start with
 * `--portal-`, for example `--portal-accent`.
 */
export interface PortalTheme {
  mode: ThemeMode;
  tokens: Record<string, string>;
}

export type SystemAuthMode = "BearerToken" | "TrustedHeaders" | "ApiKey";

/** How the shell shows a system: in an iframe, or as a federated module mounted in the shell's own page. */
export type SystemFrontendType = "Iframe" | "Federated";

export interface SystemFrontend {
  type: SystemFrontendType;
  /** Federated only: where the remote entry is, on the portal's origin (through the gateway). */
  remoteEntryUrl?: string | null;
  /** Federated only: the remote's federation name, for example `leave_requests`. */
  remoteName?: string | null;
  /** Federated only: the exposed module that exports `mount`, for example `./mount`. */
  exposedModule?: string | null;
}

/** One entry of /api/manifest, as the host returns it. */
export interface SystemManifestEntry {
  id: string;
  name: string;
  description: string;
  icon: string;
  entryUrl: string;
  authMode: SystemAuthMode;
  /** Where the system lives on the portal's origin, for example `/systems/leave-requests`. */
  basePath: string;
  frontend: SystemFrontend;
}

export interface PortalManifest {
  user: PortalUser;
  systems: SystemManifestEntry[];
}

export type NotificationSeverity = "info" | "success" | "warning" | "error";

export interface ToastRequest {
  title: string;
  message: string;
  severity?: NotificationSeverity;
}

/** Where to go: a path inside the current system, or a path inside another system the user may open. */
export interface NavigationTarget {
  /** Another system's id. Leave it out to stay in the current system. */
  systemId?: string;
  /** A path relative to the system's base, starting with "/". */
  path: string;
}

/** What the shell hands a federated system when it mounts it. */
export interface PortalRemoteContext {
  systemId: string;
  /** The system's base path on the portal's origin; API calls go to `${basePath}/api/...`. */
  basePath: string;
  /** The path inside the system the user opened, for example "/" or "/requests/42". */
  path: string;
  user: PortalUser;
  theme: PortalTheme;
  /** Asks the shell to go somewhere. The shell checks the target is a system the user may open. */
  navigate(target: NavigationTarget): void;
  /** Tells the shell the system moved to another path inside itself, so the address bar and history follow. */
  reportPath(path: string): void;
  /** Shows a short message in the shell's toast area. */
  notify(toast: ToastRequest): void;
  /** Called when the user changes the portal's theme. Returns a function that stops listening. */
  onThemeChange(listener: (theme: PortalTheme) => void): () => void;
  /** Called when the shell changes the path, for example on the browser's back button. */
  onPathChange(listener: (path: string) => void): () => void;
}

export type UnmountFn = () => void;

/** The one function a federated system exposes. It renders into `element` and returns how to clean up. */
export type MountFn = (element: HTMLElement, context: PortalRemoteContext) => UnmountFn | Promise<UnmountFn>;

export interface PortalRemoteModule {
  mount: MountFn;
}
