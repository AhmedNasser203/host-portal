import { formatHashRoute, parseHashRoute, type ShellRoute } from "@host-portal/portal-sdk";
import { useCallback, useEffect, useState } from "react";

/** The shell's routes live in the hash (#/system-id/path), so the host needs no fallback route for deep links. */
export function useHashRoute(): [ShellRoute, (systemId: string | null, path?: string, replace?: boolean) => void] {
  const [route, setRoute] = useState<ShellRoute>(() => parseHashRoute(location.hash));

  useEffect(() => {
    const update = () => setRoute(parseHashRoute(location.hash));
    window.addEventListener("hashchange", update);
    window.addEventListener("popstate", update);
    return () => {
      window.removeEventListener("hashchange", update);
      window.removeEventListener("popstate", update);
    };
  }, []);

  const go = useCallback((systemId: string | null, path = "/", replace = false) => {
    const hash = systemId ? formatHashRoute(systemId, path) : "#/";
    if (hash === location.hash) return;
    if (replace) history.replaceState(history.state, "", hash);
    else history.pushState(history.state, "", hash);
    setRoute(parseHashRoute(hash));
  }, []);

  return [route, go];
}
