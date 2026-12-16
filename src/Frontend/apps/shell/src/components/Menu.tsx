import { formatHashRoute, type SystemManifestEntry } from "@host-portal/portal-sdk";
import { iconFor } from "../icons";

export function Menu({ systems, activeId }: { systems: SystemManifestEntry[]; activeId: string | null }) {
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
    </nav>
  );
}
