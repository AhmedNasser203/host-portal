import { formatHashRoute, parseHashRoute, type ShellRoute } from "@host-portal/portal-sdk";
import { onBeforeUnmount, onMounted, readonly, shallowRef } from "vue";

/**
 * The shell's routes live in the hash (#/system-id/path), so the host needs no fallback route for deep links.
 * A composable: call it from a component's setup and it follows the address bar for as long as that component lives.
 */
export function useHashRoute() {
  const route = shallowRef<ShellRoute>(parseHashRoute(location.hash));
  const update = () => { route.value = parseHashRoute(location.hash); };

  onMounted(() => {
    window.addEventListener("hashchange", update);
    window.addEventListener("popstate", update);
  });
  onBeforeUnmount(() => {
    window.removeEventListener("hashchange", update);
    window.removeEventListener("popstate", update);
  });

  function go(systemId: string | null, path = "/", replace = false) {
    const hash = systemId ? formatHashRoute(systemId, path) : "#/";
    if (hash === location.hash) return;
    if (replace) history.replaceState(history.state, "", hash);
    else history.pushState(history.state, "", hash);
    route.value = parseHashRoute(hash);
  }

  return { route: readonly(route), go };
}
