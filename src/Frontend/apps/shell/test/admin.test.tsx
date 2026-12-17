import { cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { ActivityAdmin, details } from "../src/components/admin/ActivityAdmin";
import { adminTab } from "../src/components/admin/Admin";
import { PeopleAdmin } from "../src/components/admin/PeopleAdmin";
import { SystemsAdmin } from "../src/components/admin/SystemsAdmin";
import { isAdmin, isValidRole, type AccountDetails, type AdminSystem } from "../src/components/admin/types";
import { Menu } from "../src/components/Menu";

interface Call { url: string; method: string; headers: Record<string, string>; body: unknown }

let calls: Call[] = [];

/** A fake host API: each route answers with JSON, and every call is recorded. */
function fakeApi(routes: Record<string, (call: Call) => unknown>) {
  calls = [];
  vi.stubGlobal("fetch", vi.fn(async (url: string, init: RequestInit = {}) => {
    const call: Call = {
      url, method: init.method ?? "GET", headers: init.headers as Record<string, string>,
      body: init.body ? JSON.parse(init.body as string) : undefined,
    };
    calls.push(call);
    const key = Object.keys(routes).find((k) => `${call.method} ${url}`.startsWith(k));
    if (!key) return new Response(JSON.stringify({ title: "Not found" }), { status: 404 });
    return new Response(JSON.stringify(routes[key](call)), { status: 200, headers: { "Content-Type": "application/json" } });
  }));
}

const systemA: AdminSystem = {
  id: "system-a", name: "System A", description: "Orders", icon: "chart", requiredRole: "system-a-user", enabled: true, sortOrder: null,
  configured: { name: "System A", description: "Orders", icon: "chart", requiredRole: "system-a-user" },
  connection: { authMode: "BearerToken", destination: "https://system-a", entryPath: "/", frontendType: "Iframe", requireCsrfHeader: true,
    audience: "system-a", scope: "system-a.api", secretConfigured: false },
  customized: false, updatedAtUtc: null, updatedByName: null,
};

const dave: AccountDetails = {
  id: "acc-dave", userName: "dave", displayName: "Dave Director", email: "dave@example.org", isActive: true,
  roles: ["portal-admin", "system-a-user"], grantedRoles: [], createdAtUtc: "2026-12-01T10:00:00Z", lastSignInAtUtc: null,
  logins: [{ provider: "ldap", providerKey: "uuid-1", providerUserName: "dave", roles: ["portal-admin", "system-a-user"],
    linkedAtUtc: "2026-12-01T10:00:00Z", lastUsedAtUtc: null }],
};

beforeEach(() => vi.stubGlobal("confirm", () => true));
afterEach(() => { cleanup(); vi.unstubAllGlobals(); });

describe("admin helpers", () => {
  it("reads the tab from the route", () => {
    expect(adminTab("/")).toBe("systems");
    expect(adminTab("/people")).toBe("people");
    expect(adminTab("/activity/anything")).toBe("activity");
    expect(adminTab("/nonsense")).toBe("systems");
  });

  it("knows admins and role names", () => {
    expect(isAdmin(["system-a-user", "portal-admin"])).toBe(true);
    expect(isAdmin(["system-a-user"])).toBe(false);
    expect(isValidRole("leave-requests.approver_2")).toBe(true);
    expect(isValidRole("Admin")).toBe(false);
    expect(isValidRole("-x")).toBe(false);
    expect(isValidRole("a b")).toBe(false);
  });

  it("shows an audit event's data as text", () => {
    expect(details('{"name":"Orders","icon":null,"enabled":"false"}')).toBe("name: Orders, enabled: false");
    expect(details("not json")).toBe("");
  });
});

describe("menu", () => {
  it("links to administration only for admins", () => {
    const { rerender } = render(<Menu systems={[]} activeId={null} />);
    expect(screen.queryByTestId("admin-link")).toBeNull();
    rerender(<Menu systems={[]} activeId="admin" showAdmin />);
    expect(screen.getByTestId("admin-link").getAttribute("aria-current")).toBe("page");
  });
});

describe("systems page", () => {
  it("saves a change with the CSRF header and tells the shell to reload the menu", async () => {
    fakeApi({
      "GET /api/admin/systems": () => [systemA],
      "GET /api/admin/roles": () => ["portal-admin", "system-a-user"],
      "PUT /api/admin/systems/system-a": (call) => ({ ...systemA, ...(call.body as object), customized: true }),
    });
    const onChanged = vi.fn();
    render(<SystemsAdmin onChanged={onChanged} />);

    fireEvent.click(await screen.findByRole("button", { name: "Edit" }));
    fireEvent.change(screen.getByLabelText("Name"), { target: { value: "Orders" } });
    fireEvent.change(screen.getByLabelText("Role needed to open it"), { target: { value: "" } });
    fireEvent.click(screen.getByLabelText(/Switched on/));
    fireEvent.click(screen.getByRole("button", { name: "Save" }));

    await waitFor(() => expect(onChanged).toHaveBeenCalled());
    const put = calls.find((c) => c.method === "PUT")!;
    expect(put.headers["X-CSRF"]).toBe("1");
    expect(put.body).toEqual({ name: "Orders", description: "Orders", icon: "chart", requiredRole: null, enabled: false, sortOrder: null });
  });

  it("refuses a role name the host would reject before sending it", async () => {
    fakeApi({ "GET /api/admin/systems": () => [systemA], "GET /api/admin/roles": () => [] });
    render(<SystemsAdmin onChanged={() => {}} />);
    fireEvent.click(await screen.findByRole("button", { name: "Edit" }));
    fireEvent.change(screen.getByLabelText("Role needed to open it"), { target: { value: "Not A Role" } });
    expect(screen.getByRole("button", { name: "Save" }).hasAttribute("disabled")).toBe(true);
  });
});

describe("people page", () => {
  const routes = (account: AccountDetails) => ({
    "GET /api/admin/accounts?": () => ({ items: [{ ...account, providers: ["ldap"] }], page: 1, pageSize: 20, totalCount: 1,
      totalPages: 1, hasNext: false, hasPrevious: false }),
    [`GET /api/admin/accounts/${account.id}`]: () => account,
    "GET /api/admin/roles": () => ["portal-admin", "system-a-user", "system-b-user"],
    [`PUT /api/admin/accounts/${account.id}/access`]: (call: Call) => {
      const body = call.body as { isActive: boolean; grantedRoles: string[] };
      return { ...account, isActive: body.isActive, grantedRoles: body.grantedRoles };
    },
  });

  it("gives a role and switches an account off", async () => {
    const erin = { ...dave, id: "acc-erin", displayName: "Erin Engineer", roles: ["system-a-user"],
      logins: [{ ...dave.logins[0], roles: ["system-a-user"] }] };
    fakeApi(routes(erin));
    render(<PeopleAdmin currentUserId="acc-dave" />);

    fireEvent.click(await screen.findByRole("button", { name: "Erin Engineer" }));
    const panel = await screen.findByTestId("account-panel");
    fireEvent.click(within(panel).getByRole("checkbox", { name: /system-b-user/ }));
    fireEvent.click(within(panel).getByRole("checkbox", { name: /May sign in/ }));
    fireEvent.click(within(panel).getByRole("button", { name: "Save access" }));

    await within(panel).findByText(/Saved/);
    const put = calls.find((c) => c.method === "PUT")!;
    expect(put.url).toBe("/api/admin/accounts/acc-erin/access");
    expect(put.body).toEqual({ isActive: false, grantedRoles: ["system-b-user"] });
    // The only way to sign in cannot be removed.
    expect(within(panel).getByRole("button", { name: "Remove" }).hasAttribute("disabled")).toBe(true);
  });

  it("does not let admins switch themselves off", async () => {
    fakeApi(routes(dave));
    render(<PeopleAdmin currentUserId="acc-dave" />);
    fireEvent.click(await screen.findByRole("button", { name: "Dave Director" }));
    const panel = await screen.findByTestId("account-panel");
    expect(within(panel).getByRole("checkbox", { name: /May sign in/ }).hasAttribute("disabled")).toBe(true);
  });

  it("activity asks the store again each time Filter is pressed, even with the same filters", async () => {
    fakeApi({ "GET /api/audit": () => ({ items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0, hasPrevious: false, hasNext: false }) });
    render(<ActivityAdmin />);
    await waitFor(() => expect(calls).toHaveLength(1));
    fireEvent.click(screen.getByRole("button", { name: "Filter" }));
    await waitFor(() => expect(calls).toHaveLength(2));
    fireEvent.click(screen.getByRole("button", { name: "Filter" }));
    await waitFor(() => expect(calls).toHaveLength(3));
  });
});
