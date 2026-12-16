import type { PortalTheme, PortalUser } from "@host-portal/portal-sdk";
import { useState } from "react";
import type { PortalNotification } from "../notifications";

interface Props {
  user: PortalUser;
  theme: PortalTheme;
  onToggleTheme(): void;
  notifications: PortalNotification[];
  unread: number;
  onOpenNotifications(): void;
  onTestNotification(): void;
}

export function Topbar({ user, theme, onToggleTheme, notifications, unread, onOpenNotifications, onTestNotification }: Props) {
  const [open, setOpen] = useState(false);

  return (
    <header className="topbar">
      <a className="brand" href="#/">Host portal</a>
      <div className="topbar-actions">
        <button className="icon-button" onClick={onToggleTheme} title={`Switch to ${theme.mode === "light" ? "dark" : "light"} theme`}
          aria-label="Switch theme">{theme.mode === "light" ? "🌙" : "☀️"}</button>
        <div className="bell">
          <button className="icon-button" aria-haspopup="true" aria-expanded={open} title="Notifications" data-testid="bell"
            onClick={() => { setOpen(!open); if (!open) onOpenNotifications(); }}>
            <span aria-hidden="true">🔔</span>
            {unread > 0 && <span className="badge" data-testid="bell-count">{unread}</span>}
          </button>
          {open && (
            <div className="panel">
              <div className="panel-header">
                <strong>Notifications</strong>
                <button className="link-button" onClick={onTestNotification}>Send a test</button>
              </div>
              <ul className="notification-list">
                {notifications.length === 0 && <li className="empty">Nothing yet.</li>}
                {notifications.map((n) => (
                  <li key={n.id}>
                    <strong>{n.title}</strong><br />
                    <span>{n.message}</span><br />
                    <span className="meta">{n.sourceSystem ?? "portal"} · {new Date(n.createdAt).toLocaleTimeString()}</span>
                    {n.link?.startsWith("/#/") && <> · <a href={n.link.slice(1)} onClick={() => setOpen(false)}>Open</a></>}
                  </li>
                ))}
              </ul>
            </div>
          )}
        </div>
        <div className="user">
          <span className="user-name" data-testid="user-name">{user.name}</span>
          <a className="link-button" href="/account/sign-ins" title="See and link the ways you sign in">Sign-in methods</a>
          <form method="post" action="/account/logout">
            <button type="submit" className="link-button">Sign out</button>
          </form>
        </div>
      </div>
    </header>
  );
}
