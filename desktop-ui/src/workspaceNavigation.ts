export function resolveWorkspaceRoute(snapshot: { workspace?: string | null; homeVisible: boolean }, currentRoute: string): string {
  if (["plugins", "settings", "repository", "accounts", "legionnaire"].includes(snapshot.workspace ?? "")) return snapshot.workspace!;
  if (snapshot.homeVisible) return "home";
  return ["home", "client", "plugins", "settings", "repository", "accounts", "legionnaire"].includes(currentRoute) ? "bots" : currentRoute;
}
