import type { PortalRemoteContext } from "@host-portal/portal-sdk";
import { useCallback, useEffect, useMemo, useState, type FormEvent } from "react";
import { ApiError, createApi, type LeaveRequest, type Me, type Page } from "./api";

type Tab = "mine" | "approvals";
const tabPath: Record<Tab, string> = { mine: "/", approvals: "/approvals" };
const tabOf = (path: string): Tab => (path.startsWith("/approvals") ? "approvals" : "mine");

const fmt = new Intl.DateTimeFormat(undefined, { day: "numeric", month: "short", year: "numeric" });
const day = (iso: string) => fmt.format(new Date(iso + "T00:00:00"));
const dates = (r: LeaveRequest) => (r.from === r.to ? day(r.from) : `${day(r.from)} – ${day(r.to)}`);

/** The Leave requests UI. The same component runs inside the shell (mount.tsx) and as a page of its own (standalone.tsx). */
export function App({ context }: { context: PortalRemoteContext }) {
  const api = useMemo(() => createApi(context.basePath), [context.basePath]);
  const [tab, setTab] = useState<Tab>(tabOf(context.path));
  const [me, setMe] = useState<Me | null>(null);
  const [mine, setMine] = useState<LeaveRequest[]>([]);
  const [pending, setPending] = useState<Page<LeaveRequest> | null>(null);
  const [summary, setSummary] = useState<Record<string, number>>({});
  const [error, setError] = useState<string | null>(null);

  // The shell's back and forward buttons move between the tabs.
  useEffect(() => context.onPathChange((path) => setTab(tabOf(path))), [context]);

  const show = (next: Tab) => {
    setTab(next);
    context.reportPath(tabPath[next]);
  };

  const refresh = useCallback(async () => {
    try {
      const who = await api<Me>("api/me");
      setMe(who);
      const [page, waiting, counts] = await Promise.all([
        api<Page<LeaveRequest>>("api/requests/mine?pageSize=50"),
        who.isApprover ? api<Page<LeaveRequest>>("api/approvals/pending?pageSize=50") : Promise.resolve(null),
        who.isApprover ? api<Record<string, number>>("api/approvals/summary") : Promise.resolve({}),
      ]);
      setMine(page.items);
      setPending(waiting);
      setSummary(counts);
      setError(null);
    } catch (e) {
      setError((e as Error).message);
    }
  }, [api]);

  useEffect(() => { void refresh(); }, [refresh]);

  const act = async (work: () => Promise<unknown>, done?: { title: string; message: string }) => {
    try {
      await work();
      if (done) context.notify({ ...done, severity: "success" });
      await refresh();
    } catch (e) {
      setError((e as Error).message);
    }
  };

  return (
    <div className="lr">
      <header>
        <div>
          <h1>Leave requests</h1>
          <p className="muted">{me ? `Signed in as ${me.userName}${me.isApprover ? " · approver" : ""}` : "Loading…"}</p>
        </div>
        {me && (
          <div className="balance" data-testid="balance">
            <span className="big">{me.balance.remaining}</span>
            <span className="muted">annual days left<br />
              {me.balance.approved} taken · {me.balance.pending} pending · {me.balance.allowance} in {me.balance.year}</span>
          </div>
        )}
      </header>

      {error && <p className="banner error" role="alert">{error}</p>}

      <nav className="tabs">
        <button className={tab === "mine" ? "tab active" : "tab"} onClick={() => show("mine")}>My requests</button>
        {me?.isApprover && (
          <button className={tab === "approvals" ? "tab active" : "tab"} onClick={() => show("approvals")}>
            To approve {pending && pending.totalCount > 0 && <span className="count">{pending.totalCount}</span>}
          </button>
        )}
      </nav>

      {tab === "mine" || !me?.isApprover
        ? <MyRequests mine={mine} onSubmit={(body) => act(() => api("api/requests", { method: "POST", body }),
              { title: "Leave request sent", message: "It is waiting for approval." })}
            onCancel={(id) => act(() => api(`api/requests/${id}/cancel`, { method: "POST" }))} />
        : <Approvals me={me} pending={pending?.items ?? []} summary={summary}
            onApprove={(id) => act(() => api(`api/approvals/${id}/approve`, { method: "POST", body: {} }),
              { title: "Approved", message: "The employee has been told." })}
            onReject={(id, note) => act(() => api(`api/approvals/${id}/reject`, { method: "POST", body: { note } }),
              { title: "Rejected", message: "The employee has been told." })} />}
    </div>
  );
}

function MyRequests({ mine, onSubmit, onCancel }: {
  mine: LeaveRequest[];
  onSubmit(body: Record<string, string | null>): Promise<void>;
  onCancel(id: string): Promise<void>;
}) {
  const [fieldErrors, setFieldErrors] = useState<Record<string, string[]>>({});
  const [busy, setBusy] = useState(false);

  const submit = async (event: FormEvent<HTMLFormElement>) => {
    event.preventDefault();
    const form = event.currentTarget;
    const data = Object.fromEntries(new FormData(form)) as Record<string, string>;
    setBusy(true);
    setFieldErrors({});
    try {
      await onSubmit({ ...data, from: data.from || null, to: data.to || null });
      form.reset();
    } catch (e) {
      if (e instanceof ApiError && e.problem?.errors) setFieldErrors(e.problem.errors);
      else throw e;
    } finally {
      setBusy(false);
    }
  };

  const err = (name: string) => fieldErrors[name]?.join(" ") ?? "";

  return (
    <section>
      <form className="card" noValidate onSubmit={submit} data-testid="new-request">
        <h2>Ask for leave</h2>
        <div className="grid">
          <label>Type
            <select name="type" aria-invalid={!!err("type") || undefined}>
              <option value="Annual">Annual</option><option value="Sick">Sick</option><option value="Unpaid">Unpaid</option>
            </select><small className="field-error">{err("type")}</small>
          </label>
          <label>From <input type="date" name="from" aria-invalid={!!err("from") || undefined} /><small className="field-error">{err("from")}</small></label>
          <label>To <input type="date" name="to" aria-invalid={!!err("to") || undefined} /><small className="field-error">{err("to")}</small></label>
        </div>
        <label>Reason <input name="reason" maxLength={500} placeholder="Family trip, doctor's appointment…" aria-invalid={!!err("reason") || undefined} />
          <small className="field-error">{err("reason")}</small></label>
        <button type="submit" className="primary" disabled={busy}>Send request</button>
      </form>

      <div className="card">
        <h2>History</h2>
        <table>
          <thead><tr><th>Type</th><th>Dates</th><th>Days</th><th>Reason</th><th>Status</th><th></th></tr></thead>
          <tbody data-testid="mine-rows">
            {mine.map((r) => (
              <tr key={r.id}>
                <td>{r.type}</td><td>{dates(r)}</td><td>{r.days}</td><td>{r.reason}</td>
                <td><span className={`pill ${r.status}`}>{r.status}</span>
                  {r.decisionNote && <div className="note">{r.decidedBy}: {r.decisionNote}</div>}</td>
                <td className="actions">{r.status === "Pending" && <button className="danger" onClick={() => onCancel(r.id)}>Cancel</button>}</td>
              </tr>
            ))}
          </tbody>
        </table>
        {mine.length === 0 && <p className="muted empty">No requests yet.</p>}
      </div>
    </section>
  );
}

function Approvals({ me, pending, summary, onApprove, onReject }: {
  me: Me;
  pending: LeaveRequest[];
  summary: Record<string, number>;
  onApprove(id: string): Promise<void>;
  onReject(id: string, note: string): Promise<void>;
}) {
  const [rejecting, setRejecting] = useState<string | null>(null);
  const [note, setNote] = useState("");

  return (
    <section>
      <div className="stats">
        {Object.entries(summary).map(([status, count]) => (
          <div className="stat" key={status}><b>{count}</b><span className="muted">{status}</span></div>
        ))}
      </div>
      <div className="card">
        <h2>Waiting for a decision</h2>
        <table>
          <thead><tr><th>Employee</th><th>Type</th><th>Dates</th><th>Days</th><th>Reason</th><th></th></tr></thead>
          <tbody data-testid="pending-rows">
            {pending.map((r) => (
              <tr key={r.id}>
                <td>{r.employeeName}</td><td>{r.type}</td><td>{dates(r)}</td><td>{r.days}</td><td>{r.reason}</td>
                <td className="actions">
                  {r.employeeName === me.userName ? <span className="muted">Your own</span>
                    : rejecting === r.id ? (
                      <form onSubmit={(e) => { e.preventDefault(); void onReject(r.id, note).then(() => { setRejecting(null); setNote(""); }); }}>
                        <input autoFocus required placeholder="Why?" value={note} onChange={(e) => setNote(e.target.value)} />
                        <button type="submit" className="danger">Reject</button>
                        <button type="button" onClick={() => setRejecting(null)}>Back</button>
                      </form>
                    ) : (
                      <>
                        <button className="primary" onClick={() => onApprove(r.id)}>Approve</button>
                        <button className="danger" onClick={() => setRejecting(r.id)}>Reject</button>
                      </>
                    )}
                </td>
              </tr>
            ))}
          </tbody>
        </table>
        {pending.length === 0 && <p className="muted empty">Nothing waiting.</p>}
      </div>
    </section>
  );
}
