import { joinPath, type PortalRemoteContext, type PortalTheme } from "@host-portal/portal-sdk";
import { useEffect, useRef, useState } from "react";
import { loadSystemModule } from "../remotes";
import type { SystemViewProps } from "./SystemView";

/**
 * Mounts a system's federated module into the shell's own page. The module gets a context (who is signed in, the
 * theme, its base path) and callbacks to move, report its path and show toasts. It is mounted once per system;
 * later path and theme changes reach it through the listeners, so it keeps its state.
 */
export function FederatedSystem(props: SystemViewProps & { onUseFallback(): void }) {
  const { system } = props;
  const container = useRef<HTMLDivElement>(null);
  const latest = useRef(props);
  latest.current = props;
  const themeListeners = useRef(new Set<(theme: PortalTheme) => void>());
  const pathListeners = useRef(new Set<(path: string) => void>());
  const reportedPath = useRef(props.path);
  const [state, setState] = useState<"loading" | "ready" | Error>("loading");

  useEffect(() => {
    let unmount: (() => void) | undefined;
    let cancelled = false;
    const element = container.current!;
    const context: PortalRemoteContext = {
      systemId: system.id,
      basePath: system.basePath,
      path: latest.current.path,
      user: latest.current.user,
      theme: latest.current.theme,
      navigate: (target) => latest.current.onNavigate(target),
      reportPath: (path) => {
        if (path === reportedPath.current) return;
        reportedPath.current = path;
        latest.current.onPathChange(path, false);
      },
      notify: (toast) => latest.current.onToast(toast),
      onThemeChange: (listener) => { themeListeners.current.add(listener); return () => themeListeners.current.delete(listener); },
      onPathChange: (listener) => { pathListeners.current.add(listener); return () => pathListeners.current.delete(listener); },
    };

    loadSystemModule(system.frontend)
      .then((module) => module.mount(element, context))
      .then((dispose) => {
        if (cancelled) dispose();
        else { unmount = dispose; setState("ready"); }
      })
      .catch((error: Error) => {
        console.error(`Could not load ${system.id}`, error);
        if (!cancelled) setState(error);
      });

    return () => {
      cancelled = true;
      unmount?.();
      element.replaceChildren();
    };
  }, [system.id, system.basePath, system.frontend]);

  useEffect(() => themeListeners.current.forEach((l) => l(props.theme)), [props.theme]);

  useEffect(() => {
    if (props.path === reportedPath.current) return;
    reportedPath.current = props.path;
    pathListeners.current.forEach((l) => l(props.path));
  }, [props.path]);

  return (
    <div className="system federated" data-system-id={system.id}>
      {state === "loading" && <p className="muted loading">Loading {system.name}…</p>}
      {state instanceof Error && (
        <div className="banner error" role="alert">
          <strong>{system.name} could not be loaded.</strong> {state.message}{" "}
          <button className="link-button" onClick={props.onUseFallback}>Open its page instead</button>
          {" · "}<a href={joinPath(system.basePath, props.path)} target="_blank" rel="noopener">Open in a new tab</a>
        </div>
      )}
      <div ref={container} className="remote-root" />
    </div>
  );
}
