import { useCallback, useEffect, useState } from "react";
import { api } from "../../api";
import type { AccountDetails, AccountSummary, Page } from "./types";
import { ADMIN_ROLE, isValidRole, when } from "./types";

/** Everyone with a portal account: who they are, how they sign in, what they may open, and whether they may sign in. */
export function PeopleAdmin({ currentUserId }: { currentUserId: string }) {
  const [search, setSearch] = useState("");
  const [query, setQuery] = useState("");
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<Page<AccountSummary> | null>(null);
  const [selected, setSelected] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    const params = new URLSearchParams({ page: String(page), pageSize: "20" });
    if (query) params.set("q", query);
    setResult(await api<Page<AccountSummary>>(`/api/admin/accounts?${params}`));
  }, [page, query]);

  useEffect(() => { load().catch((e: Error) => setError(e.message)); }, [load]);

  return (
    <div className="people">
      <form className="search" role="search" onSubmit={(e) => { e.preventDefault(); setPage(1); setQuery(search.trim()); }}>
        <input type="search" placeholder="Name, user name or email" aria-label="Search people" value={search}
          onChange={(e) => setSearch(e.target.value)} />
        <button type="submit" className="button">Search</button>
      </form>
      {error && <p className="banner error">{error}</p>}
      {!result && !error && <p className="muted">Loading people…</p>}
      {result && (
        <>
          <table className="admin-table" data-testid="people-table">
            <thead><tr><th>Person</th><th>Signs in with</th><th>Roles</th><th>Status</th></tr></thead>
            <tbody>
              {result.items.map((a) => (
                <tr key={a.id} data-account-id={a.id} className={a.id === selected ? "selected" : undefined}>
                  <td>
                    <button className="link-button" onClick={() => setSelected(a.id)}>{a.displayName}</button>
                    <div className="muted small">{a.userName}{a.email ? ` · ${a.email}` : ""}</div>
                  </td>
                  <td className="small">{a.providers.join(", ")}</td>
                  <td className="small">{a.roles.map((r) => <code key={r} className="role">{r}</code>)}</td>
                  <td>{a.isActive ? <span className="pill on">Active</span> : <span className="pill off">Switched off</span>}</td>
                </tr>
              ))}
              {result.items.length === 0 && <tr><td colSpan={4} className="muted">Nobody matches.</td></tr>}
            </tbody>
          </table>
          <div className="pager">
            <button className="button" disabled={!result.hasPrevious} onClick={() => setPage((p) => p - 1)}>Previous</button>
            <span className="muted">Page {result.page} of {Math.max(1, result.totalPages)} · {result.totalCount} people</span>
            <button className="button" disabled={!result.hasNext} onClick={() => setPage((p) => p + 1)}>Next</button>
          </div>
        </>
      )}
      {selected && (
        <AccountPanel key={selected} accountId={selected} isSelf={selected === currentUserId}
          onClose={() => setSelected(null)} onChanged={() => void load().catch((e: Error) => setError(e.message))} />
      )}
    </div>
  );
}

interface PanelProps {
  accountId: string;
  isSelf: boolean;
  onClose(): void;
  onChanged(): void;
}

function AccountPanel({ accountId, isSelf, onClose, onChanged }: PanelProps) {
  const [account, setAccount] = useState<AccountDetails | null>(null);
  const [knownRoles, setKnownRoles] = useState<string[]>([]);
  const [active, setActive] = useState(true);
  const [granted, setGranted] = useState<string[]>([]);
  const [newRole, setNewRole] = useState("");
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const [notice, setNotice] = useState<string | null>(null);
  const path = `/api/admin/accounts/${encodeURIComponent(accountId)}`;

  const show = (details: AccountDetails) => {
    setAccount(details);
    setActive(details.isActive);
    setGranted(details.grantedRoles);
  };

  useEffect(() => {
    Promise.all([api<AccountDetails>(path), api<string[]>("/api/admin/roles")])
      .then(([details, roles]) => { show(details); setKnownRoles(roles); })
      .catch((e: Error) => setError(e.message));
  }, [path]);

  const run = async (call: () => Promise<AccountDetails>, done: string) => {
    setBusy(true);
    setError(null);
    setNotice(null);
    try {
      show(await call());
      setNotice(done);
      onChanged();
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  if (!account) return <aside className="account-panel">{error ? <p className="banner error">{error}</p> : <p className="muted">Loading…</p>}</aside>;

  const fromSignIns = new Set(account.logins.flatMap((l) => l.roles));
  const roleChoices = [...new Set([...knownRoles, ...granted])].sort();
  const toggle = (role: string) => setGranted((g) => (g.includes(role) ? g.filter((r) => r !== role) : [...g, role].sort()));
  const losesOwnAdmin = isSelf && !fromSignIns.has(ADMIN_ROLE) && !granted.includes(ADMIN_ROLE);
  const changed = active !== account.isActive || granted.join() !== account.grantedRoles.join();

  const save = () => run(() => api<AccountDetails>(`${path}/access`, {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ isActive: active, grantedRoles: granted }),
  }), "Saved. Role changes reach the person's portal the next time they sign in.");

  const unlink = (provider: string, key: string) => run(() => api<AccountDetails>(
    `${path}/logins?${new URLSearchParams({ provider, key })}`, { method: "DELETE" }), "The sign-in was removed.");

  return (
    <aside className="account-panel" aria-label={`Account of ${account.displayName}`} data-testid="account-panel">
      <div className="panel-title">
        <h2>{account.displayName}</h2>
        <button className="link-button" onClick={onClose}>Close</button>
      </div>
      <p className="muted small">
        {account.userName}{account.email ? ` · ${account.email}` : ""} · account id <code>{account.id}</code><br />
        Created {when(account.createdAtUtc)} · last signed in {when(account.lastSignInAtUtc)}
      </p>

      <h3>Ways to sign in</h3>
      <ul className="logins">
        {account.logins.map((l) => (
          <li key={`${l.provider}/${l.providerKey}`}>
            <strong>{l.provider}</strong> {l.providerUserName && <span>as {l.providerUserName}</span>}
            <div className="muted small">
              Linked {when(l.linkedAtUtc)} · last used {when(l.lastUsedAtUtc)}
              {l.roles.length > 0 && <> · gives {l.roles.map((r) => <code key={r} className="role">{r}</code>)}</>}
            </div>
            <button className="link-button danger" disabled={busy || account.logins.length < 2}
              title={account.logins.length < 2 ? "The only way to sign in cannot be removed" : undefined}
              onClick={() => { if (confirm(`Remove ${l.provider} sign-in for ${account.displayName}?`)) void unlink(l.provider, l.providerKey); }}>
              Remove
            </button>
          </li>
        ))}
      </ul>

      <h3>Access</h3>
      <label className="check">
        <input type="checkbox" checked={active} disabled={isSelf} onChange={(e) => setActive(e.target.checked)} />
        May sign in{isSelf && " (you cannot switch off your own account)"}
      </label>
      <p className="muted small">Roles from the ways they sign in come and go with the directory or provider. Roles ticked
        here are given by an admin and stay until taken away.</p>
      <ul className="role-choices">
        {roleChoices.map((role) => (
          <li key={role}>
            <label className="check">
              <input type="checkbox" checked={granted.includes(role)} onChange={() => toggle(role)} />
              <code>{role}</code>{fromSignIns.has(role) && <span className="muted small"> (also from a sign-in)</span>}
            </label>
          </li>
        ))}
      </ul>
      <form className="add-role" onSubmit={(e) => {
        e.preventDefault();
        const role = newRole.trim();
        if (isValidRole(role) && !granted.includes(role)) setGranted((g) => [...g, role].sort());
        setNewRole("");
      }}>
        <input placeholder="another-role" aria-label="Role to give" value={newRole} onChange={(e) => setNewRole(e.target.value)} />
        <button type="submit" className="button" disabled={!isValidRole(newRole.trim())}>Add role</button>
      </form>
      {losesOwnAdmin && <p className="banner warning">You cannot take away your own admin role.</p>}
      {error && <p className="banner error">{error}</p>}
      {notice && <p className="banner">{notice}</p>}
      <div className="actions">
        <button className="button primary" disabled={busy || !changed || losesOwnAdmin} onClick={() => void save()}>Save access</button>
      </div>
    </aside>
  );
}
