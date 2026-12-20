import type { NavigationTarget, NotificationSeverity, PortalTheme, PortalUser, SystemManifestEntry, ToastRequest } from "@host-portal/portal-sdk";

/** One message in the toast area. */
export interface Toast {
  id: string;
  title: string;
  message: string;
  severity: NotificationSeverity;
  source?: string;
}

/** What SystemView, FederatedSystem and FramedSystem are given (their props). */
export interface SystemViewProps {
  system: SystemManifestEntry;
  path: string;
  user: PortalUser;
  theme: PortalTheme;
}

/** What they tell the shell (their events). */
export interface SystemViewEmits {
  /** The system moved inside itself. `replace` keeps the browser history from growing twice for one step. */
  pathChange: [path: string, replace: boolean];
  navigate: [target: NavigationTarget];
  toast: [toast: ToastRequest];
}
