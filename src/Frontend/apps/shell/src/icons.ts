export const icons: Record<string, string> = {
  chart: "📊", archive: "🗄️", key: "🔑", calendar: "📅", people: "👥", document: "📄", box: "📦", orders: "🧾",
  reports: "📈", settings: "⚙️", app: "🧩",
};

export const authModes: Record<string, string> = {
  BearerToken: "OIDC token", TrustedHeaders: "Signed headers", ApiKey: "API key",
};

export const iconFor = (name: string) => icons[name] ?? icons.app;
