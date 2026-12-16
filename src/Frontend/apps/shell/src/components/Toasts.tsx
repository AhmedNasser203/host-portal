import type { NotificationSeverity } from "@host-portal/portal-sdk";

export interface Toast {
  id: string;
  title: string;
  message: string;
  severity: NotificationSeverity;
  source?: string;
}

export function Toasts({ toasts }: { toasts: Toast[] }) {
  return (
    <div className="toasts" aria-live="polite">
      {toasts.map((t) => (
        <div key={t.id} className={`toast ${t.severity}`} role="status">
          <strong>{t.title}</strong><br />
          <span>{t.message}</span>
          {t.source && <div className="meta">{t.source}</div>}
        </div>
      ))}
    </div>
  );
}
