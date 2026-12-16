import { describe, expect, it } from "vitest";
import { formatHashRoute, isSafeSubPath, joinPath, parseHashRoute, relativeTo } from "../src/paths";

describe("paths", () => {
  it.each(["/", "/requests/42", "/a?b=c#d"])("accepts %s", (path) => expect(isSafeSubPath(path)).toBe(true));

  it.each(["", "requests", "//evil.example", "/\\evil", "/a\nb", "https://evil.example", 42, null, "/" + "a".repeat(3000)])(
    "refuses %s", (path) => expect(isSafeSubPath(path)).toBe(false));

  it("joins and splits paths under a base", () => {
    expect(joinPath("/systems/a", "/orders")).toBe("/systems/a/orders");
    expect(joinPath("/systems/a/", "orders")).toBe("/systems/a/orders");
    expect(relativeTo("/systems/a", "/systems/a/orders/1")).toBe("/orders/1");
    expect(relativeTo("/systems/a", "/systems/a")).toBe("/");
    expect(relativeTo("/systems/a", "/systems/ab/x")).toBeNull();
  });

  it("parses and formats the shell's hash routes", () => {
    expect(parseHashRoute("")).toEqual({ systemId: null, path: "/" });
    expect(parseHashRoute("#/")).toEqual({ systemId: null, path: "/" });
    expect(parseHashRoute("#/leave-requests")).toEqual({ systemId: "leave-requests", path: "/" });
    expect(parseHashRoute("#/system-b/records?x=1")).toEqual({ systemId: "system-b", path: "/records?x=1" });
    expect(parseHashRoute("#/system-b//evil.example")).toEqual({ systemId: "system-b", path: "/" });
    expect(formatHashRoute("system-b", "/records")).toBe("#/system-b/records");
    expect(formatHashRoute("system-b")).toBe("#/system-b");
  });
});
