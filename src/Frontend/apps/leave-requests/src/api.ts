export interface Problem {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

export class ApiError extends Error {
  constructor(public problem: Problem | null, public status: number) {
    super(problem?.detail ?? problem?.title ?? `Request failed (${status})`);
  }
}

export type Api = <T>(path: string, init?: { method?: string; body?: unknown }) => Promise<T>;

/**
 * Calls the system's API under its base path (/systems/leave-requests behind the gateway). The gateway signs the user
 * in with a token for this system; the page only sends X-CSRF, which the gateway requires for changes.
 */
export function createApi(basePath: string): Api {
  const base = basePath.replace(/\/$/, "");
  return async <T,>(path: string, init: { method?: string; body?: unknown } = {}) => {
    const response = await fetch(`${base}/${path}`, {
      method: init.method ?? "GET",
      credentials: "same-origin",
      headers: { "X-CSRF": "1", Accept: "application/json", ...(init.body !== undefined ? { "Content-Type": "application/json" } : {}) },
      body: init.body === undefined ? undefined : JSON.stringify(init.body),
    });
    if (response.status === 401) throw new ApiError({ title: "Your session has ended. Reload the portal to sign in again." }, 401);
    const body = response.status === 204 ? null : await response.json().catch(() => null);
    if (!response.ok) throw new ApiError(body as Problem, response.status);
    return body as T;
  };
}

export interface Balance { year: number; allowance: number; approved: number; pending: number; remaining: number }
export interface Me { userId: string; userName: string; email?: string; isApprover: boolean; balance: Balance }
export type Status = "Pending" | "Approved" | "Rejected" | "Cancelled";
export interface LeaveRequest {
  id: string; employeeName: string; type: string; from: string; to: string; days: number; reason: string;
  status: Status; decidedBy?: string | null; decisionNote?: string | null;
}
export interface Page<T> { items: T[]; page: number; pageSize: number; totalCount: number }
