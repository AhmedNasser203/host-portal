import { formatHashRoute, type PortalUser, type SystemManifestEntry } from "@host-portal/portal-sdk";
import { authModes, iconFor } from "../icons";

export function Welcome({ user, systems, unknownId }: { user: PortalUser; systems: SystemManifestEntry[]; unknownId: string | null }) {
  return (
    <section className="welcome">
      <h1>Welcome, {user.name}</h1>
      {unknownId && <p className="banner warning">“{unknownId}” is not one of your systems.</p>}
      <p>Pick a system on the left. You are already signed in to each one you have access to.</p>
      <div className="cards">
        {systems.map((s) => (
          <a key={s.id} className="card" href={formatHashRoute(s.id)}>
            <span className="tag">{authModes[s.authMode] ?? s.authMode}{s.frontend.type === "Federated" ? " · module" : ""}</span>
            <h3>{iconFor(s.icon)} {s.name}</h3>
            <p>{s.description}</p>
          </a>
        ))}
        {systems.length === 0 && <p>You do not have access to any system yet. Ask an administrator for access.</p>}
      </div>
    </section>
  );
}
