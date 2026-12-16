import { afterEach, describe, expect, it, vi } from "vitest";
import { connectToPortal } from "../src/frame-client";
import { createFrameBridge } from "../src/frame-host";
import { BridgeProtocol, BridgeVersion } from "../src/protocol";
import { themes } from "../src/theme";

const Origin = "https://portal.test";
const user = { id: "u1", name: "Alice", email: null, roles: ["system-b-user"] };

/** Two fake windows wired together the way a page and its iframe are. */
function windows(pathname = "/systems/system-b/records") {
  const shell = Object.assign(new EventTarget(), { location: { origin: Origin } }) as unknown as Window;
  const child = Object.assign(new EventTarget(), {
    location: { origin: Origin, pathname, search: "", assign: vi.fn() },
    document,
  }) as unknown as Window & { location: { assign: ReturnType<typeof vi.fn> } };

  // child -> shell
  (child as unknown as { parent: unknown }).parent = {
    postMessage: (data: unknown, targetOrigin: string) =>
      shell.dispatchEvent(new MessageEvent("message", { data, origin: targetOrigin === Origin ? Origin : "x", source: child as unknown as MessageEventSource })),
  };
  // shell -> child
  const frame = {
    contentWindow: Object.assign(child, {
      postMessage: (data: unknown) => child.dispatchEvent(new MessageEvent("message", { data, origin: Origin, source: (child as unknown as { parent: MessageEventSource }).parent })),
    }),
  } as unknown as HTMLIFrameElement;
  return { shell, child, frame };
}

afterEach(() => {
  document.documentElement.removeAttribute("style");
  delete document.documentElement.dataset.portalTheme;
});

describe("iframe bridge", () => {
  it("hands the context to the system, applies the theme and reports where the page is", async () => {
    const { shell, child, frame } = windows();
    const navigated = vi.fn();
    const bridge = createFrameBridge({
      frame, systemId: "system-b", basePath: "/systems/system-b", host: shell,
      getContext: () => ({ path: "/records", user, theme: themes.dark }),
      onNavigated: navigated,
    });

    const connection = connectToPortal({ window: child, autoResize: false });
    const context = await connection.context;

    expect(connection.embedded).toBe(true);
    expect(context.user.name).toBe("Alice");
    expect(context.basePath).toBe("/systems/system-b");
    expect(document.documentElement.dataset.portalTheme).toBe("dark");
    expect(document.documentElement.style.getPropertyValue("--portal-accent")).toBe(themes.dark.tokens["--portal-accent"]);
    expect(navigated.mock.calls[0][0]).toBe("/records");

    const onTheme = vi.fn();
    connection.onTheme(onTheme);
    bridge.sendTheme(themes.light);
    expect(onTheme).toHaveBeenCalledWith(themes.light);
    expect(document.documentElement.dataset.portalTheme).toBe("light");

    bridge.navigate("/records/7");
    expect(child.location.assign).toHaveBeenCalledWith("/systems/system-b/records/7");
    bridge.dispose();
    connection.disconnect();
  });

  it("passes requests to navigate, resize and notify to the shell", async () => {
    const { shell, child, frame } = windows();
    const onNavigate = vi.fn(), onResize = vi.fn(), onNotify = vi.fn();
    createFrameBridge({
      frame, systemId: "system-b", basePath: "/systems/system-b", host: shell,
      getContext: () => ({ path: "/", user, theme: themes.light }), onNavigate, onResize, onNotify,
    });
    const connection = connectToPortal({ window: child, autoResize: false, reportNavigation: false });
    await connection.context;

    connection.navigate({ systemId: "leave-requests", path: "/" });
    connection.resize(812);
    connection.notify({ title: "Archived", message: "Record 3 archived", severity: "success" });

    expect(onNavigate).toHaveBeenCalledWith({ systemId: "leave-requests", path: "/" });
    expect(onResize).toHaveBeenCalledWith(812);
    expect(onNotify).toHaveBeenCalledWith({ title: "Archived", message: "Record 3 archived", severity: "success" });
  });

  it("ignores messages from other windows or origins", () => {
    const { shell, frame } = windows();
    const getContext = vi.fn(() => ({ path: "/", user, theme: themes.light }));
    createFrameBridge({ frame, systemId: "system-b", basePath: "/systems/system-b", host: shell, getContext });
    const ready = { protocol: BridgeProtocol, version: BridgeVersion, type: "ready", payload: {} };

    shell.dispatchEvent(new MessageEvent("message", { data: ready, origin: Origin, source: null }));
    shell.dispatchEvent(new MessageEvent("message", { data: ready, origin: "https://evil.example", source: frame.contentWindow as MessageEventSource }));
    expect(getContext).not.toHaveBeenCalled();

    shell.dispatchEvent(new MessageEvent("message", { data: ready, origin: Origin, source: frame.contentWindow as MessageEventSource }));
    expect(getContext).toHaveBeenCalledOnce();
  });

  it("does nothing on a page that is not framed", () => {
    const lonely = Object.assign(new EventTarget(), { location: { origin: Origin, pathname: "/", search: "" }, document }) as unknown as Window;
    (lonely as unknown as { parent: Window }).parent = lonely;
    const connection = connectToPortal({ window: lonely });
    expect(connection.embedded).toBe(false);
    connection.notify({ title: "x", message: "y" });
  });
});
