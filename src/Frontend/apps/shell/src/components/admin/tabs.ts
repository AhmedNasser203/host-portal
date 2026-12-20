export const tabs = [
  { id: "systems", label: "Systems" },
  { id: "people", label: "People" },
  { id: "activity", label: "Activity" },
] as const;

export type TabId = (typeof tabs)[number]["id"];

/** The tab from the route's path: #/admin/people → "people". */
export function adminTab(path: string): TabId {
  const first = path.split("/").filter(Boolean)[0];
  return tabs.find((t) => t.id === first)?.id ?? "systems";
}
