import type { MountFn } from "@host-portal/portal-sdk";
import { StrictMode } from "react";
import { createRoot } from "react-dom/client";
import { App } from "./App";
import styles from "./styles.css?inline";

/**
 * The federated module's one export. The UI renders inside a shadow root, so its styles cannot leak into the shell
 * and the shell's cannot leak in; the portal's --portal-* theme tokens still reach it, because custom properties
 * inherit through the shadow boundary.
 */
export const mount: MountFn = (element, context) => {
  const shadow = element.shadowRoot ?? element.attachShadow({ mode: "open" });
  const style = document.createElement("style");
  style.textContent = styles;
  const host = document.createElement("div");
  shadow.replaceChildren(style, host);

  const root = createRoot(host);
  root.render(<StrictMode><App context={context} /></StrictMode>);
  return () => {
    root.unmount();
    shadow.replaceChildren();
  };
};

export default { mount };
