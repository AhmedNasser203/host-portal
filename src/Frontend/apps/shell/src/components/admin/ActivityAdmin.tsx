import { useCallback, useEffect, useState } from "react";
import { api } from "../../api";
import type { AuditRecord, Page } from "./types";

interface Filters {
  system: string;
  action: string;
  actorId: string;
}

/** The central audit store: what every system recorded, newest first. */
export function ActivityAdmin() {
  const [draft, setDraft] = useState<Filters>({ system: "", action: "", actorId: "" });
  const [filters, setFilters] = useState<Filters>(draft);
  const [page, setPage] = useState(1);
  const [result, setResult] = useState<Page<AuditRecord> | null>(null);
  const [error, setError] = useState<string | null>(null);

  const load = useCallback(async () => {
    const params = new URLSearchParams({ page: String(page), pageSize: "25" });
    for (const [key, value] of Object.entries(filters)) if (value.trim()) params.set(key, value.trim());
    setResult(await api<Page<AuditRecord>>(`/api/audit?${params}`));
  }, [filters, page]);

  useEffect(() => { load().catch((e: Error) => setError(e.message)); }, [load]);

  const field = (key: keyof Filters, label: string, placeholder: string) => (
    <label>{label}<input value={draft[key]} placeholder={placeholder} onChange={(e) => setDraft((d) => ({ ...d, [key]: e.target.value }))} /></label>
  );

  return (
    <div>
      <form className="filters" onSubmit={(e) => { e.preventDefault(); setPage(1); setFilters({ ...draft }); }}>
        {field("system", "System", "host-portal")}
        {field("action", "Action", "system.settings_changed")}
        {field("actorId", "Person (account id)", "")}
        <button type="submit" className="button">Filter</button>
      </form>
      {error && <p className="banner error">{error}</p>}
      {result && (
        <>
          <table className="admin-table" data-testid="activity-table">
            <thead><tr><th>When</th><th>System</th><th>What</th><th>Who</th><th>Details</th></tr></thead>
            <tbody>
              {result.items.map((r) => (
                <tr key={r.id} className={r.outcome === "success" ? undefined : "failed"}>
                  <td className="small">{new Date(r.occurredAtUtc).toLocaleString()}</td>
                  <td className="small">{r.sourceSystem}</td>
                  <td><code>{r.action}</code>{r.outcome !== "success" && <span className="pill off">{r.outcome}</span>}
                    <div className="muted small">{r.resourceType}{r.resourceId ? ` ${r.resourceId}` : ""}</div></td>
                  <td className="small">{r.actorName ?? r.actorId ?? "system"}</td>
                  <td className="small">{details(r.dataJson)}</td>
                </tr>
              ))}
              {result.items.length === 0 && <tr><td colSpan={5} className="muted">Nothing matches.</td></tr>}
            </tbody>
          </table>
          <div className="pager">
            <button className="button" disabled={!result.hasPrevious} onClick={() => setPage((p) => p - 1)}>Newer</button>
            <span className="muted">Page {result.page} of {Math.max(1, result.totalPages)}</span>
            <button className="button" disabled={!result.hasNext} onClick={() => setPage((p) => p + 1)}>Older</button>
          </div>
        </>
      )}
    </div>
  );
}

/** "key: value" pairs from the event's data, skipping empty values. */
export function details(dataJson: string): string {
  try {
    const data = JSON.parse(dataJson) as Record<string, string | null> | null;
    return Object.entries(data ?? {}).filter(([, v]) => v !== null && v !== "").map(([k, v]) => `${k}: ${v}`).join(", ");
  } catch {
    return "";
  }
}
