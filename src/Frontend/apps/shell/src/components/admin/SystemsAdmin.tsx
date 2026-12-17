import { useCallback, useEffect, useState } from "react";
import { api } from "../../api";
import { authModes, iconFor, icons } from "../../icons";
import type { AdminSystem, SystemSettingsUpdate } from "./types";
import { isValidRole, when } from "./types";

/** Every configured system: what the menu shows, who may open it, and whether it is switched on. */
export function SystemsAdmin({ onChanged }: { onChanged(): void }) {
  const [systems, setSystems] = useState<AdminSystem[] | null>(null);
  const [roles, setRoles] = useState<string[]>([]);
  const [editing, setEditing] = useState<string | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    const [list, known] = await Promise.all([api<AdminSystem[]>("/api/admin/systems"), api<string[]>("/api/admin/roles")]);
    setSystems(list);
    setRoles(known);
  }, []);

  useEffect(() => { load().catch((e: Error) => setError(e.message)); }, [load]);

  const saved = (system: AdminSystem) => {
    setSystems((all) => all?.map((s) => (s.id === system.id ? system : s)) ?? null);
    setEditing(null);
    onChanged();
    // The order in the menu may have changed.
    load().catch((e: Error) => setError(e.message));
  };

  if (!systems) return error ? <p className="banner error">{error}</p> : <p className="muted">Loading systems…</p>;

  return (
    <div>
      <p className="muted">Change how each system appears in the menu and who may open it. Where a system lives and how
        the portal signs people in to it are set in configuration.</p>
      {error && <p className="banner error">{error}</p>}
      <table className="admin-table" data-testid="systems-table">
        <thead>
          <tr><th>System</th><th>Who may open it</th><th>Status</th><th>Sign-in</th><th /></tr>
        </thead>
        <tbody>
          {systems.map((s) => editing === s.id
            ? <SystemEditor key={s.id} system={s} roles={roles} onSaved={saved} onCancel={() => setEditing(null)} />
            : (
              <tr key={s.id} data-system-id={s.id}>
                <td>
                  <strong>{iconFor(s.icon)} {s.name}</strong> <span className="muted">({s.id})</span>
                  <div className="muted small">{s.description}</div>
                  {s.customized && <div className="muted small">Changed {when(s.updatedAtUtc)} by {s.updatedByName ?? "an admin"}</div>}
                </td>
                <td>{s.requiredRole ? <code>{s.requiredRole}</code> : <span>Anyone signed in</span>}</td>
                <td>{s.enabled ? <span className="pill on">On</span> : <span className="pill off">Off</span>}</td>
                <td className="small">
                  {authModes[s.connection.authMode] ?? s.connection.authMode}
                  {s.connection.authMode !== "BearerToken" && (s.connection.secretConfigured ? " · secret set" : " · no secret")}
                </td>
                <td><button className="button" onClick={() => setEditing(s.id)}>Edit</button></td>
              </tr>
            ))}
        </tbody>
      </table>
    </div>
  );
}

interface EditorProps {
  system: AdminSystem;
  roles: string[];
  onSaved(system: AdminSystem): void;
  onCancel(): void;
}

function SystemEditor({ system, roles, onSaved, onCancel }: EditorProps) {
  const [form, setForm] = useState<SystemSettingsUpdate>({
    name: system.name, description: system.description, icon: system.icon,
    requiredRole: system.requiredRole, enabled: system.enabled, sortOrder: system.sortOrder,
  });
  const [busy, setBusy] = useState(false);
  const [error, setError] = useState<string | null>(null);
  const set = (change: Partial<SystemSettingsUpdate>) => setForm((f) => ({ ...f, ...change }));
  const roleProblem = form.requiredRole && !isValidRole(form.requiredRole);

  const run = async (call: () => Promise<AdminSystem>) => {
    setBusy(true);
    setError(null);
    try {
      onSaved(await call());
    } catch (e) {
      setError((e as Error).message);
    } finally {
      setBusy(false);
    }
  };

  const save = () => run(() => api<AdminSystem>(`/api/admin/systems/${encodeURIComponent(system.id)}`, {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify({ ...form, requiredRole: form.requiredRole || null }),
  }));
  const reset = () => run(() => api<AdminSystem>(`/api/admin/systems/${encodeURIComponent(system.id)}/settings`, { method: "DELETE" }));

  return (
    <tr className="editing" data-system-id={system.id}>
      <td colSpan={5}>
        <form className="admin-form" onSubmit={(e) => { e.preventDefault(); void save(); }}>
          <label>Name<input value={form.name} maxLength={80} required onChange={(e) => set({ name: e.target.value })} /></label>
          <label>Description<input value={form.description} maxLength={300} onChange={(e) => set({ description: e.target.value })} /></label>
          <label>Icon
            <select value={form.icon} onChange={(e) => set({ icon: e.target.value })}>
              {Object.entries(icons).map(([name, glyph]) => <option key={name} value={name}>{glyph} {name}</option>)}
              {!(form.icon in icons) && <option value={form.icon}>{form.icon}</option>}
            </select>
          </label>
          <label>Role needed to open it
            <input list={`roles-${system.id}`} value={form.requiredRole ?? ""} placeholder="Anyone signed in"
              aria-invalid={roleProblem ? true : undefined} onChange={(e) => set({ requiredRole: e.target.value.trim() || null })} />
            <datalist id={`roles-${system.id}`}>{roles.map((r) => <option key={r} value={r} />)}</datalist>
          </label>
          <label>Position in the menu
            <input type="number" min={-1000} max={1000} value={form.sortOrder ?? ""} placeholder="By name"
              onChange={(e) => set({ sortOrder: e.target.value === "" ? null : Number(e.target.value) })} />
          </label>
          <label className="check">
            <input type="checkbox" checked={form.enabled} onChange={(e) => set({ enabled: e.target.checked })} />
            Switched on (shown in the menu and reachable)
          </label>
          <p className="muted small">
            Configured: {system.configured.name}, role {system.configured.requiredRole ?? "none"}. Reached at{" "}
            <code>{system.connection.destination || "(not set)"}</code>.
          </p>
          {roleProblem && <p className="banner warning">Role names use lower-case letters, digits, dots, dashes and underscores.</p>}
          {error && <p className="banner error">{error}</p>}
          <div className="actions">
            <button type="submit" className="button primary" disabled={busy || !!roleProblem}>Save</button>
            <button type="button" className="button" onClick={onCancel} disabled={busy}>Cancel</button>
            {system.customized && <button type="button" className="button" onClick={() => void reset()} disabled={busy}>Back to configured</button>}
          </div>
        </form>
      </td>
    </tr>
  );
}
