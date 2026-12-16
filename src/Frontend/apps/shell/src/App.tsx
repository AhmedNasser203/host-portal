import type { NavigationTarget, PortalManifest, ToastRequest } from "@host-portal/portal-sdk";
import { useCallback, useEffect, useState } from "react";
import { api, isSignedIn, signIn } from "./api";
import { Admin } from "./components/admin/Admin";
import { isAdmin } from "./components/admin/types";
import { Menu } from "./components/Menu";
import { SystemView } from "./components/SystemView";
import { Toasts, type Toast } from "./components/Toasts";
import { Topbar } from "./components/Topbar";
import { Welcome } from "./components/Welcome";
import { useLiveNotifications, type PortalNotification } from "./notifications";
import { useHashRoute } from "./router";
import { useTheme } from "./theme";

/**
 * The fixed frame: the top bar (brand, theme, notifications, user), the menu of systems the user may open, and the
 * content area where a system is mounted as a federated module or shown in an iframe.
 */
/** The shell's own page at #/admin. No system may use this id (the host refuses it at start-up). */
const ADMIN_ROUTE = "admin";

export function App() {
  const [manifest, setManifest] = useState<PortalManifest | null>(null);
  const [error, setError] = useState<string | null>(null);
  const [theme, toggleTheme] = useTheme();
  const [route, go] = useHashRoute();
  const [notifications, setNotifications] = useState<PortalNotification[]>([]);
  const [unread, setUnread] = useState(0);
  const [toasts, setToasts] = useState<Toast[]>([]);

  useEffect(() => {
    (async () => {
      if (!(await isSignedIn())) return signIn();
      setManifest(await api<PortalManifest>("/api/manifest"));
    })().catch((e: Error) => setError(e.message));
  }, []);

  // After an admin changes a system, the menu is read again.
  const reloadManifest = useCallback(() => {
    api<PortalManifest>("/api/manifest").then(setManifest).catch((e: Error) => setError(e.message));
  }, []);

  const toast = useCallback((request: ToastRequest, source?: string) => {
    const id = crypto.randomUUID();
    setToasts((all) => [...all, { id, severity: "info", ...request, source }]);
    setTimeout(() => setToasts((all) => all.filter((t) => t.id !== id)), 6000);
  }, []);

  const onNotification = useCallback((n: PortalNotification) => {
    setNotifications((all) => [n, ...all].slice(0, 50));
    setUnread((u) => u + 1);
    toast({ title: n.title, message: n.message, severity: n.severity }, n.sourceSystem ?? undefined);
  }, [toast]);
  useLiveNotifications(onNotification, manifest !== null);

  const system = manifest?.systems.find((s) => s.id === route.systemId) ?? null;
  const admin = manifest ? isAdmin(manifest.user.roles) : false;
  const showAdmin = admin && route.systemId === ADMIN_ROUTE;

  const navigate = useCallback((from: string, target: NavigationTarget) => {
    const systemId = target.systemId ?? from;
    if (!manifest?.systems.some((s) => s.id === systemId)) {
      toast({ title: "Not available", message: "That system is not in your menu.", severity: "warning" });
      return;
    }
    go(systemId, target.path);
  }, [go, manifest, toast]);

  if (error) return <div className="fatal">The portal could not start: {error}</div>;
  if (!manifest) return <div className="fatal muted">Loading the portal…</div>;

  return (
    <>
      <Topbar
        user={manifest.user}
        theme={theme}
        onToggleTheme={toggleTheme}
        notifications={notifications}
        unread={unread}
        onOpenNotifications={() => setUnread(0)}
        onTestNotification={() => void api("/api/notifications/test", { method: "POST" }).catch((e: Error) => toast({ title: "Could not send", message: e.message, severity: "error" }))}
      />
      <div className="layout">
        <Menu systems={manifest.systems} activeId={showAdmin ? ADMIN_ROUTE : system?.id ?? null} showAdmin={admin} />
        <main className="content">
          {showAdmin
            ? <Admin user={manifest.user} path={route.path} onSystemsChanged={reloadManifest} />
            : system
            ? <SystemView key={system.id} system={system} path={route.path} user={manifest.user} theme={theme}
                onPathChange={(path, replace) => go(system.id, path, replace)}
                onNavigate={(target) => navigate(system.id, target)}
                onToast={(t) => toast(t, system.name)} />
            : <Welcome user={manifest.user} systems={manifest.systems} unknownId={route.systemId} />}
        </main>
      </div>
      <Toasts toasts={toasts} />
    </>
  );
}
