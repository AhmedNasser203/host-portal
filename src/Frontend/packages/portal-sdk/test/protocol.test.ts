import { describe, expect, it } from "vitest";
import { BridgeProtocol, BridgeVersion, parseShellMessage, parseSystemMessage } from "../src/protocol";
import { sanitizeTheme, themes } from "../src/theme";

const msg = (type: string, payload: unknown) => ({ protocol: BridgeProtocol, version: BridgeVersion, type, payload });

describe("system to shell messages", () => {
  it("accepts the documented messages", () => {
    expect(parseSystemMessage(msg("ready", {}))?.type).toBe("ready");
    expect(parseSystemMessage(msg("navigated", { path: "/records", title: "Records" }))?.payload).toEqual({ path: "/records", title: "Records" });
    expect(parseSystemMessage(msg("navigate", { systemId: "leave-requests", path: "/" }))?.payload).toEqual({ systemId: "leave-requests", path: "/" });
    expect(parseSystemMessage(msg("resize", { height: 640.2 }))?.payload).toEqual({ height: 641 });
    expect(parseSystemMessage(msg("notify", { title: "Saved", message: "Record 3 archived", severity: "bogus" }))?.payload)
      .toEqual({ title: "Saved", message: "Record 3 archived", severity: "info" });
  });

  it.each([
    ["not an object", "hello"],
    ["another protocol", { ...msg("ready", {}), protocol: "other" }],
    ["another version", { ...msg("ready", {}), version: 2 }],
    ["unknown type", msg("eval", { code: "alert(1)" })],
    ["navigation off the origin", msg("navigate", { path: "//evil.example/" })],
    ["a full URL", msg("navigated", { path: "https://evil.example/" })],
    ["a bad system id", msg("navigate", { systemId: "../admin", path: "/" })],
    ["a negative height", msg("resize", { height: -1 })],
    ["a huge height", msg("resize", { height: 1e9 })],
    ["an empty toast", msg("notify", { title: "", message: "x" })],
  ])("ignores %s", (_, data) => expect(parseSystemMessage(data)).toBeNull());
});

describe("shell to system messages", () => {
  const context = {
    systemId: "system-b", basePath: "/systems/system-b", path: "/", theme: themes.dark,
    user: { id: "u1", name: "Alice", email: "alice@host-portal.local", roles: ["system-b-user", 7] },
  };

  it("accepts the context and keeps only string roles", () => {
    const parsed = parseShellMessage(msg("context", context));
    expect(parsed?.type).toBe("context");
    expect((parsed?.payload as typeof context).user.roles).toEqual(["system-b-user"]);
  });

  it("refuses a context without a user or with an unsafe base path", () => {
    expect(parseShellMessage(msg("context", { ...context, user: null }))).toBeNull();
    expect(parseShellMessage(msg("context", { ...context, basePath: "//evil" }))).toBeNull();
  });

  it("strips theme tokens that could inject CSS", () => {
    const theme = sanitizeTheme({
      mode: "light",
      tokens: { "--portal-accent": "#123456", "--portal-bg": "url(https://evil.example/x.png)", "color": "red", "--portal-x": "red; } body { display:none" },
    });
    expect(theme).toEqual({ mode: "light", tokens: { "--portal-accent": "#123456" } });
    expect(sanitizeTheme({ mode: "neon", tokens: {} })).toBeNull();
  });

  it("refuses navigation off the origin", () => {
    expect(parseShellMessage(msg("navigate", { path: "//evil.example" }))).toBeNull();
    expect(parseShellMessage(msg("navigate", { path: "/records/3" }))?.payload).toEqual({ path: "/records/3" });
  });
});
