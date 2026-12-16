// Leave requests UI. All URLs are relative so the page works at /systems/leave-requests/ behind the portal gateway,
// which signs the user in. Script calls send X-CSRF, which the gateway requires for changes.
"use strict";

const el = (id) => document.getElementById(id);
const fmt = new Intl.DateTimeFormat(undefined, { day: "numeric", month: "short", year: "numeric" });
const day = (iso) => fmt.format(new Date(iso + "T00:00:00"));
let me = null;

class ApiError extends Error {
    constructor(problem, status) {
        super(problem?.title ?? `Request failed (${status})`);
        this.problem = problem; this.status = status;
    }
}

async function api(path, options = {}) {
    const response = await fetch(path, {
        ...options,
        headers: { "X-CSRF": "1", ...(options.body ? { "Content-Type": "application/json" } : {}), ...(options.headers || {}) },
    });
    if (response.status === 401) throw new ApiError({ title: "Your session has ended. Reload the portal to sign in again." }, 401);
    const body = response.status === 204 ? null : await response.json().catch(() => null);
    if (!response.ok) throw new ApiError(body, response.status);
    return body;
}

function showError(error) {
    el("error").textContent = error.problem?.detail ?? error.message;
    el("error").hidden = false;
}
function clearError() { el("error").hidden = true; }

function td(row, text, className) {
    const cell = document.createElement("td");
    if (text instanceof Node) cell.append(text); else cell.textContent = text ?? "";
    if (className) cell.className = className;
    row.append(cell);
    return cell;
}
function pill(status) { const s = document.createElement("span"); s.className = `pill ${status}`; s.textContent = status; return s; }
function button(label, className, onClick) {
    const b = document.createElement("button"); b.type = "button"; b.textContent = label; if (className) b.className = className;
    b.onclick = async () => { b.disabled = true; clearError(); try { await onClick(); } catch (e) { showError(e); } finally { b.disabled = false; } };
    return b;
}
function dates(r) { return r.from === r.to ? day(r.from) : `${day(r.from)} – ${day(r.to)}`; }

async function loadMe() {
    me = await api("api/me");
    el("who").textContent = `Signed in as ${me.userName}${me.isApprover ? " · approver" : ""}`;
    const b = me.balance;
    el("remaining").textContent = b.remaining;
    el("balance-detail").textContent = `${b.approved} taken · ${b.pending} pending · ${b.allowance} in ${b.year}`;
    el("balance").hidden = false;
    el("approvals-tab").hidden = !me.isApprover;
}

async function loadMine() {
    const page = await api("api/requests/mine?pageSize=50");
    const rows = el("mine-rows"); rows.replaceChildren();
    for (const r of page.items) {
        const tr = document.createElement("tr");
        td(tr, r.type); td(tr, dates(r)); td(tr, r.days); td(tr, r.reason);
        const status = td(tr, pill(r.status));
        if (r.decisionNote) { const n = document.createElement("div"); n.className = "note"; n.textContent = `${r.decidedBy}: ${r.decisionNote}`; status.append(n); }
        const actions = td(tr, "", "actions");
        if (r.status === "Pending") actions.append(button("Cancel", "danger", async () => {
            await api(`api/requests/${r.id}/cancel`, { method: "POST" }); await refresh();
        }));
        rows.append(tr);
    }
    el("mine-empty").hidden = page.items.length > 0;
}

async function loadApprovals() {
    if (!me?.isApprover) return;
    const [page, summary] = await Promise.all([api("api/approvals/pending?pageSize=50"), api("api/approvals/summary")]);
    el("pending-count").textContent = page.totalCount || "";
    el("summary").replaceChildren(...Object.entries(summary).map(([status, count]) => {
        const box = document.createElement("div"); box.className = "stat";
        box.innerHTML = "<b></b><span class='muted'></span>";
        box.querySelector("b").textContent = count; box.querySelector("span").textContent = status;
        return box;
    }));
    const rows = el("pending-rows"); rows.replaceChildren();
    for (const r of page.items) {
        const tr = document.createElement("tr");
        td(tr, r.employeeName); td(tr, r.type); td(tr, dates(r)); td(tr, r.days); td(tr, r.reason);
        const actions = td(tr, "", "actions");
        if (r.employeeName === me.userName) { actions.textContent = "Your own"; actions.classList.add("muted"); }
        else {
            actions.append(
                button("Approve", "primary", async () => { await api(`api/approvals/${r.id}/approve`, { method: "POST", body: "{}" }); await refresh(); }),
                button("Reject", "danger", async () => {
                    const note = prompt("Why is this request rejected?");
                    if (note === null) return;
                    await api(`api/approvals/${r.id}/reject`, { method: "POST", body: JSON.stringify({ note }) }); await refresh();
                }));
        }
        rows.append(tr);
    }
    el("pending-empty").hidden = page.items.length > 0;
}

async function refresh() { await loadMe(); await Promise.all([loadMine(), loadApprovals()]); }

el("new-request").addEventListener("submit", async (event) => {
    event.preventDefault(); clearError();
    const form = event.target;
    form.querySelectorAll(".field-error").forEach((e) => (e.textContent = ""));
    form.querySelectorAll("[aria-invalid]").forEach((e) => e.removeAttribute("aria-invalid"));
    const data = Object.fromEntries(new FormData(form));
    const submit = form.querySelector("button[type=submit]");
    submit.disabled = true;
    try {
        await api("api/requests", { method: "POST", body: JSON.stringify({ ...data, from: data.from || null, to: data.to || null }) });
        form.reset();
        await refresh();
    } catch (error) {
        const fields = error.problem?.errors;
        if (fields) {
            for (const [name, messages] of Object.entries(fields)) {
                const slot = form.querySelector(`[data-for="${name}"]`);
                if (slot) slot.textContent = messages.join(" ");
                form.elements[name]?.setAttribute("aria-invalid", "true");
            }
        } else showError(error);
    } finally { submit.disabled = false; }
});

document.querySelectorAll(".tab").forEach((tab) => tab.addEventListener("click", () => {
    document.querySelectorAll(".tab").forEach((t) => t.classList.toggle("active", t === tab));
    el("mine").hidden = tab.dataset.tab !== "mine";
    el("approvals").hidden = tab.dataset.tab !== "approvals";
}));

refresh().catch(showError);
