import { formatHashRoute, type SystemManifestEntry } from "@host-portal/portal-sdk";
import { iconFor } from "../icons";

interface Props {
  systems: SystemManifestEntry[];
  activeId: string | null;

  /** Portal admins also get a link to the administration pages. */
  showAdmin?: boolean;
}

export function Menu({ systems, activeId, showAdmin = false }: Props) {
  return (
    <nav className="sidebar" aria-label="Systems">
      <ul>
        {systems.map((s) => (
          <li key={s.id}>
            <a href={formatHashRoute(s.id)} className={s.id === activeId ? "active" : undefined} data-system-id={s.id}
              aria-current={s.id === activeId ? "page" : undefined}>
              <span aria-hidden="true">{iconFor(s.icon)}</span>
              <span>{s.name}</span>
            </a>
          </li>
        ))}
      </ul>
      {showAdmin && (
        <ul className="sidebar-admin">
          <li>
            <a href="#/admin" className={activeId === "admin" ? "active" : undefined} data-testid="admin-link"
              aria-current={activeId === "admin" ? "page" : undefined}>
              <span aria-hidden="true">{iconFor("settings")}</span>
              <span>Administration</span>
            </a>
          </li>
        </ul>
      )}
    </nav>
  );
}
