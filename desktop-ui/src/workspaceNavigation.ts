export function resolveWorkspaceRoute(snapshot: { workspace?: string | null; homeVisible: boolean }, currentRoute: string): string {
  if (snapshot.workspace === "plugins" || snapshot.workspace === "settings") return snapshot.workspace;
  if (snapshot.homeVisible) return "home";
  return ["home", "client", "plugins", "settings"].includes(currentRoute) ? "bots" : currentRoute;
}
