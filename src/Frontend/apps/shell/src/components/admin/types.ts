/** What the host's admin API returns. Mirrors the C# records in the host and the identity server. */

export interface AdminSystem {
  id: string;
  name: string;
  description: string;
  icon: string;
  requiredRole: string | null;
  enabled: boolean;
  sortOrder: number | null;
  configured: { name: string; description: string; icon: string; requiredRole: string | null };
  connection: {
    authMode: string;
    destination: string;
    entryPath: string;
    frontendType: string;
    requireCsrfHeader: boolean;
    audience: string | null;
    scope: string | null;
    secretConfigured: boolean;
  };
  customized: boolean;
  updatedAtUtc: string | null;
  updatedByName: string | null;
}

export interface SystemSettingsUpdate {
  name: string;
  description: string;
  icon: string;
  requiredRole: string | null;
  enabled: boolean;
  sortOrder: number | null;
}

export interface AccountSummary {
  id: string;
  userName: string;
  displayName: string;
  email: string | null;
  isActive: boolean;
  roles: string[];
  providers: string[];
  createdAtUtc: string;
  lastSignInAtUtc: string | null;
}

export interface AccountLogin {
  provider: string;
  providerKey: string;
  providerUserName: string | null;
  roles: string[];
  linkedAtUtc: string;
  lastUsedAtUtc: string | null;
}

export interface AccountDetails extends Omit<AccountSummary, "providers"> {
  grantedRoles: string[];
  logins: AccountLogin[];
}

export interface Page<T> {
  items: T[];
  page: number;
  pageSize: number;
  totalCount: number;
  totalPages: number;
  hasNext: boolean;
  hasPrevious: boolean;
}

export interface AuditRecord {
  id: string;
  occurredAtUtc: string;
  sourceSystem: string;
  action: string;
  resourceType: string;
  resourceId: string | null;
  outcome: string;
  actorId: string | null;
  actorName: string | null;
  correlationId: string | null;
  dataJson: string;
}

export const ADMIN_ROLE = "portal-admin";

export const isAdmin = (roles: readonly string[]) => roles.includes(ADMIN_ROLE);

/** Role names the host and the identity server accept (see PortalRoles.IsValidName). */
export const isValidRole = (role: string) => /^[a-z0-9][a-z0-9._-]{0,63}$/.test(role);

export const when = (value: string | null) => (value ? new Date(value).toLocaleString() : "never");

/** "key: value" pairs from an audit event's data, skipping empty values. */
export function details(dataJson: string): string {
  try {
    const data = JSON.parse(dataJson) as Record<string, string | null> | null;
    return Object.entries(data ?? {}).filter(([, v]) => v !== null && v !== "").map(([k, v]) => `${k}: ${v}`).join(", ");
  } catch {
    return "";
  }
}
