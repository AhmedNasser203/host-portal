import { connectToPortal, relativeTo, themes, type PortalRemoteContext } from "@host-portal/portal-sdk";
import { mount } from "./mount";

// The page of its own: index.html at the system's root. Used when the system is opened outside the shell, or when
// the shell falls back to an iframe. Inside an iframe it still talks to the shell through the bridge.
const basePath = new URL(".", location.href).pathname.replace(/\/$/, "");
const portal = connectToPortal({ reportNavigation: false });
const listeners = new Set<(theme: typeof themes.light) => void>();
portal.onTheme((theme) => listeners.forEach((l) => l(theme)));

const context: PortalRemoteContext = {
  systemId: "leave-requests",
  basePath,
  path: relativeTo(basePath, location.pathname) ?? "/",
  user: { id: "", name: "", roles: [] },
  theme: themes.light,
  navigate: (target) => portal.navigate(target),
  reportPath: (path) => portal.reportPath(path),
  notify: (toast) => portal.notify(toast),
  onThemeChange: (l) => { listeners.add(l); return () => listeners.delete(l); },
  onPathChange: () => () => {},
};

document.body.style.background = "var(--portal-bg, #f6f8fa)";
document.getElementById("root")!.style.padding = "1.25rem 1.5rem 2rem";
mount(document.getElementById("root")!, context);
