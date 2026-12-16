/**
 * Calls the portal's own API. The session is an HTTP-only cookie, so no token ever reaches this code. Every call
 * sends X-CSRF, which the host requires for changes and which another site's page cannot add.
 */
export async function api<T>(path: string, init: RequestInit = {}): Promise<T> {
  const response = await fetch(path, {
    credentials: "same-origin",
    ...init,
    headers: { "X-CSRF": "1", Accept: "application/json", ...(init.headers ?? {}) },
  });
  if (response.status === 401) {
    signIn();
    throw new Error("Not signed in");
  }
  if (!response.ok) {
    const problem = (await response.json().catch(() => ({}))) as { title?: string };
    throw new Error(problem.title ?? `Request failed (${response.status})`);
  }
  return (response.status === 202 || response.status === 204 ? null : await response.json()) as T;
}

/** Sends the user to sign in and back to the same place, hash included (the server never sees the hash). */
export function signIn(): void {
  window.location.href = "/account/login?returnUrl=" + encodeURIComponent(location.pathname + location.hash);
}

/** True when the portal session cookie is valid. Anonymous, so it never fails with 401. */
export async function isSignedIn(): Promise<boolean> {
  return (await api<{ signedIn: boolean }>("/api/session")).signedIn;
}
