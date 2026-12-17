import { themes, type PortalRemoteContext } from "@host-portal/portal-sdk";
import { flushPromises } from "@vue/test-utils";
import { afterEach, describe, expect, it, vi } from "vitest";
import { mount } from "../src/mount";

const page = <T>(items: T[]) => ({ items, page: 1, pageSize: 50, totalCount: items.length });

const responses: Record<string, unknown> = {
  "/systems/leave-requests/api/me": { userId: "u1", userName: "alice", isApprover: true,
    balance: { year: 2026, allowance: 21, approved: 3, pending: 1, remaining: 17 } },
  "/systems/leave-requests/api/requests/mine?pageSize=50": page([{ id: "r1", employeeName: "alice", type: "Annual",
    from: "2026-12-20", to: "2026-12-21", days: 2, reason: "Trip", status: "Pending" }]),
  "/systems/leave-requests/api/approvals/pending?pageSize=50": page([{ id: "r2", employeeName: "bob", type: "Sick",
    from: "2026-12-22", to: "2026-12-22", days: 1, reason: "Flu", status: "Pending" }]),
  "/systems/leave-requests/api/approvals/summary": { Pending: 2, Approved: 5 },
};

/** A context like the shell's, with the shell's side recorded. */
function shellContext(path = "/") {
  const pathListeners = new Set<(path: string) => void>();
  const context: PortalRemoteContext = {
    systemId: "leave-requests", basePath: "/systems/leave-requests", path,
    user: { id: "u1", name: "Alice", roles: [] }, theme: themes.light,
    navigate: vi.fn(), reportPath: vi.fn(), notify: vi.fn(),
    onThemeChange: () => () => {},
    onPathChange: (l) => { pathListeners.add(l); return () => pathListeners.delete(l); },
  };
  return { context, changePath: (p: string) => pathListeners.forEach((l) => l(p)), pathListeners };
}

afterEach(() => vi.unstubAllGlobals());

describe("the Leave requests module", () => {
  it("renders in a shadow root, follows the shell's path and cleans up on unmount", async () => {
    vi.stubGlobal("fetch", vi.fn(async (url: string) => new Response(JSON.stringify(responses[url]), { status: 200 })));
    const element = document.createElement("div");
    document.body.append(element);
    const { context, changePath, pathListeners } = shellContext();

    const unmount = await mount(element, context);
    await flushPromises();
    const root = element.shadowRoot!;
    expect(root.firstElementChild?.tagName).toBe("STYLE"); // the module's own styles, scoped to the shadow root
    expect(root.querySelector("[data-testid=balance]")?.textContent).toContain("17");
    expect(root.querySelector("[data-testid=mine-rows]")?.textContent).toContain("Trip");

    // Pressing the tab tells the shell; the shell's back button brings the first tab back.
    const approvals = [...root.querySelectorAll("button")].find((b) => b.textContent?.trim().startsWith("To approve"))!;
    expect(approvals.textContent).toContain("1");
    approvals.click();
    await flushPromises();
    expect(context.reportPath).toHaveBeenCalledWith("/approvals");
    expect(root.querySelector("[data-testid=pending-rows]")?.textContent).toContain("bob");

    changePath("/");
    await flushPromises();
    expect(root.querySelector("[data-testid=new-request]")).not.toBeNull();

    unmount();
    expect(root.childNodes).toHaveLength(0);
    expect(pathListeners.size).toBe(0);
  });
});
