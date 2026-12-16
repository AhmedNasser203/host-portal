import type { NavigationTarget, PortalTheme, PortalUser, SystemManifestEntry, ToastRequest } from "@host-portal/portal-sdk";
import { useState } from "react";
import { FederatedSystem } from "./FederatedSystem";
import { FramedSystem } from "./FramedSystem";

export interface SystemViewProps {
  system: SystemManifestEntry;
  path: string;
  user: PortalUser;
  theme: PortalTheme;
  /** The system moved inside itself. `replace` keeps the browser history from growing twice for one step. */
  onPathChange(path: string, replace: boolean): void;
  onNavigate(target: NavigationTarget): void;
  onToast(toast: ToastRequest): void;
}

/** Shows one system: mounted as a federated module when it ships one, otherwise in an iframe with the bridge. */
export function SystemView(props: SystemViewProps) {
  const [fallback, setFallback] = useState(false);

  if (props.system.frontend.type === "Federated" && !fallback)
    return <FederatedSystem {...props} onUseFallback={() => setFallback(true)} />;
  return <FramedSystem {...props} />;
}
