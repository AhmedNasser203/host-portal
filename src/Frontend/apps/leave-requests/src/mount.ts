import type { MountFn } from "@host-portal/portal-sdk";
import { createApp } from "vue";
import App from "./App.vue";
import styles from "./styles.css?inline";

/**
 * The federated module's one export. The UI renders inside a shadow root, so its styles cannot leak into the shell
 * and the shell's cannot leak in; the portal's --portal-* theme tokens still reach it, because custom properties
 * inherit through the shadow boundary. (That is why the components here have no <style> blocks: Vue would put those
 * in the page's <head>, outside the shadow root.)
 */
export const mount: MountFn = (element, context) => {
  const shadow = element.shadowRoot ?? element.attachShadow({ mode: "open" });
  const style = document.createElement("style");
  style.textContent = styles;
  const host = document.createElement("div");
  shadow.replaceChildren(style, host);

  // Each mount is its own Vue app, with the context as the root component's prop.
  const app = createApp(App, { context });
  app.mount(host);
  return () => {
    app.unmount();
    shadow.replaceChildren();
  };
};

export default { mount };
