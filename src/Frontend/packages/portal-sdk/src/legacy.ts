// The bridge client as a classic script for pages without a build step (served by the portal at /portal-bridge/v1.js):
//
//   <script src="/portal-bridge/v1.js" defer></script>
//
// It connects to the shell on load, applies the portal's theme as --portal-* CSS custom properties, keeps the shell's
// address bar and frame height in step, and exposes window.PortalBridge.getConnection() for the page's own scripts.
// Add data-manual to the script tag to call PortalBridge.connect(options) yourself instead.
import { connectToPortal, type PortalConnection } from "./frame-client";

export { connectToPortal as connect } from "./frame-client";
export { applyTheme } from "./theme";

let connection: PortalConnection | null = null;
const script = document.currentScript as HTMLScriptElement | null;
if (!script?.hasAttribute("data-manual")) connection = connectToPortal();

export function getConnection(): PortalConnection | null {
  return connection;
}
