export function resolveWorkspaceRoute(snapshot: { workspace?: string | null; homeVisible: boolean }, currentRoute: string): string {
  if (snapshot.workspace === "legionnaire") return "accounts";
  if (snapshot.workspace === "plugins" || snapshot.workspace === "settings" || snapshot.workspace === "repository" || snapshot.workspace === "accounts") return snapshot.workspace;
  if (snapshot.homeVisible) return "home";
  return ["home", "client", "plugins", "settings", "repository", "accounts", "legionnaire"].includes(currentRoute) ? "bots" : currentRoute;
}
