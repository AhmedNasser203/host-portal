import type { PortalUser } from "@host-portal/portal-sdk";
import { ActivityAdmin } from "./ActivityAdmin";
import { PeopleAdmin } from "./PeopleAdmin";
import { SystemsAdmin } from "./SystemsAdmin";

const tabs = [
  { id: "systems", label: "Systems" },
  { id: "people", label: "People" },
  { id: "activity", label: "Activity" },
] as const;

type TabId = (typeof tabs)[number]["id"];

/** The tab from the route's path: #/admin/people → "people". */
export function adminTab(path: string): TabId {
  const first = path.split("/").filter(Boolean)[0];
  return tabs.find((t) => t.id === first)?.id ?? "systems";
}

interface Props {
  user: PortalUser;
  path: string;
  onSystemsChanged(): void;
}

/** Administration: the systems in the menu, people's access, and what happened. Only portal admins get here. */
export function Admin({ user, path, onSystemsChanged }: Props) {
  const tab = adminTab(path);
  return (
    <section className="admin">
      <h1>Administration</h1>
      <nav className="tabs" aria-label="Administration">
        {tabs.map((t) => (
          <a key={t.id} href={`#/admin/${t.id}`} className={t.id === tab ? "active" : undefined}
            aria-current={t.id === tab ? "page" : undefined}>{t.label}</a>
        ))}
      </nav>
      {tab === "systems" && <SystemsAdmin onChanged={onSystemsChanged} />}
      {tab === "people" && <PeopleAdmin currentUserId={user.id} />}
      {tab === "activity" && <ActivityAdmin />}
    </section>
  );
}
