import { flushPromises, mount, type VueWrapper } from "@vue/test-utils";
import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import ActivityAdmin from "../src/components/admin/ActivityAdmin.vue";
import PeopleAdmin from "../src/components/admin/PeopleAdmin.vue";
import SystemsAdmin from "../src/components/admin/SystemsAdmin.vue";
import { adminTab } from "../src/components/admin/tabs";
import { details, isAdmin, isValidRole, type AccountDetails, type AdminSystem } from "../src/components/admin/types";
import SideMenu from "../src/components/SideMenu.vue";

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

/** The input, select or checkbox inside the <label> whose text starts with (or matches) `text`. */
function field(wrapper: VueWrapper, text: string | RegExp) {
  const label = wrapper.findAll("label").find((l) => (typeof text === "string" ? l.text().startsWith(text) : text.test(l.text())));
  if (!label) throw new Error(`No label "${text}"`);
  return label.get("input, select");
}

/** The button whose text is exactly `text`. */
function button(wrapper: VueWrapper, text: string) {
  const found = wrapper.findAll("button").find((b) => b.text() === text);
  if (!found) throw new Error(`No button "${text}"`);
  return found;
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
afterEach(() => vi.unstubAllGlobals());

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
  it("links to administration only for admins", async () => {
    const wrapper = mount(SideMenu, { props: { systems: [], activeId: null } });
    expect(wrapper.find("[data-testid=admin-link]").exists()).toBe(false);
    await wrapper.setProps({ activeId: "admin", showAdmin: true });
    expect(wrapper.get("[data-testid=admin-link]").attributes("aria-current")).toBe("page");
  });
});

describe("systems page", () => {
  it("saves a change with the CSRF header and tells the shell to reload the menu", async () => {
    fakeApi({
      "GET /api/admin/systems": () => [systemA],
      "GET /api/admin/roles": () => ["portal-admin", "system-a-user"],
      "PUT /api/admin/systems/system-a": (call) => ({ ...systemA, ...(call.body as object), customized: true }),
    });
    const wrapper = mount(SystemsAdmin);
    await flushPromises();

    await button(wrapper, "Edit").trigger("click");
    await field(wrapper, "Name").setValue("Orders");
    await field(wrapper, "Role needed to open it").setValue("");
    await field(wrapper, /Switched on/).setValue(false);
    await wrapper.get("form").trigger("submit");
    await flushPromises();

    expect(wrapper.emitted("changed")).toHaveLength(1);
    const put = calls.find((c) => c.method === "PUT")!;
    expect(put.headers["X-CSRF"]).toBe("1");
    expect(put.body).toEqual({ name: "Orders", description: "Orders", icon: "chart", requiredRole: null, enabled: false, sortOrder: null });
  });

  it("refuses a role name the host would reject before sending it", async () => {
    fakeApi({ "GET /api/admin/systems": () => [systemA], "GET /api/admin/roles": () => [] });
    const wrapper = mount(SystemsAdmin);
    await flushPromises();
    await button(wrapper, "Edit").trigger("click");
    await field(wrapper, "Role needed to open it").setValue("Not A Role");
    expect(button(wrapper, "Save").attributes("disabled")).toBeDefined();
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
    const wrapper = mount(PeopleAdmin, { props: { currentUserId: "acc-dave" } });
    await flushPromises();

    await button(wrapper, "Erin Engineer").trigger("click");
    await flushPromises();
    await field(wrapper, /system-b-user/).setValue(true);
    await field(wrapper, /May sign in/).setValue(false);
    await button(wrapper, "Save access").trigger("click");
    await flushPromises();

    expect(wrapper.get("[data-testid=account-panel]").text()).toContain("Saved");
    const put = calls.find((c) => c.method === "PUT")!;
    expect(put.url).toBe("/api/admin/accounts/acc-erin/access");
    expect(put.body).toEqual({ isActive: false, grantedRoles: ["system-b-user"] });
    // The only way to sign in cannot be removed.
    expect(button(wrapper, "Remove").attributes("disabled")).toBeDefined();
  });

  it("does not let admins switch themselves off", async () => {
    fakeApi(routes(dave));
    const wrapper = mount(PeopleAdmin, { props: { currentUserId: "acc-dave" } });
    await flushPromises();
    await button(wrapper, "Dave Director").trigger("click");
    await flushPromises();
    expect(field(wrapper, /May sign in/).attributes("disabled")).toBeDefined();
  });

  it("activity asks the store again each time Filter is pressed, even with the same filters", async () => {
    fakeApi({ "GET /api/audit": () => ({ items: [], page: 1, pageSize: 25, totalCount: 0, totalPages: 0, hasPrevious: false, hasNext: false }) });
    const wrapper = mount(ActivityAdmin);
    await flushPromises();
    expect(calls).toHaveLength(1);
    await wrapper.get("form").trigger("submit");
    await flushPromises();
    expect(calls).toHaveLength(2);
    await wrapper.get("form").trigger("submit");
    await flushPromises();
    expect(calls).toHaveLength(3);
  });
});
