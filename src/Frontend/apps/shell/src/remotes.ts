import { loadRemote, registerRemotes } from "@module-federation/runtime";
import type { PortalRemoteModule, SystemFrontend } from "@host-portal/portal-sdk";

const registered = new Map<string, string>();

/**
 * Loads a federated system's module at run time from the remote entry the manifest names. React and React DOM are
 * shared singletons, so a React system reuses the shell's copy instead of downloading its own.
 */
export async function loadSystemModule(frontend: SystemFrontend): Promise<PortalRemoteModule> {
  const { remoteName, remoteEntryUrl, exposedModule } = frontend;
  if (!remoteName || !remoteEntryUrl || !exposedModule)
    throw new Error("The system's manifest entry does not say where its module is.");

  if (registered.get(remoteName) !== remoteEntryUrl) {
    registerRemotes([{ name: remoteName, entry: remoteEntryUrl, type: "module" }], { force: registered.has(remoteName) });
    registered.set(remoteName, remoteEntryUrl);
  }

  const module = await loadRemote<PortalRemoteModule>(`${remoteName}/${exposedModule.replace(/^\.\//, "")}`);
  if (!module || typeof module.mount !== "function")
    throw new Error(`${remoteName} did not expose a mount function.`);
  return module;
}
