# Official plugins — Grimoire Exodus 1.10.0 prerelease

This folder contains ready-to-load plugins built for Plugin SDK 1.2:

| DLL | Purpose |
| --- | --- |
| `Grimoire.Official.ControlCenter.dll` | Native controls for fast walk, untarget self, map travel, combat and bank loading. |
| `Grimoire.Official.Mcp.dll` | A local MCP server exposing 30 SDK tools to a compatible AI client. |

The same folder ships in the Windows installer and portable ZIP. The plugins
are optional and activate when you load them. The MCP endpoint starts when you
choose **Start server** in its window.

## Install and load

1. Install Grimoire Exodus with the MSI, or extract the entire portable ZIP to a
   writable folder. Keep the executable, runtime libraries and resource folders
   together. Both editions require Windows and .NET Framework 4.8.
2. Start Grimoire and select the game-client tab the plugin should control. Log
   into that client before using gameplay controls. Stop its GBot before using
   plugin travel, combat or bank actions.
3. In the Modern UI, open **Plugins → Plugin Manager**, or select the footer plug
   icon. A drawer opens from the left. Choose the intended **Client** in the drawer
   and select **Load** beside **Official MCP** or **Control Center**. Official
   plugins do not appear in the Plugin Editor's project menu.
4. In the Legacy UI, open **Plugins** from the tools menu. In **Load plugin**, choose
   the **...** file picker, open `OfficialPlugins` beside `Grimoire Exodus.exe`,
   select one of the DLLs above, then choose **Load**. Its native window opens and
   stays bound to the selected client, including after you switch tabs.
5. Use the Control Center immediately, or follow [MCP setup](MCP-SETUP.md).

For other trusted plugins, **Browse DLL** adds a library to the drawer; choose
**Load** to activate it. Browse and Load use the DLL in place; copying it into Program Files or replacing
host libraries is unnecessary. Plugin settings use Grimoire's writable application
data. Keep `Grimoire.PluginSdk.dll` and `Newtonsoft.Json.dll` beside the executable;
they are already supplied. Only the two `Grimoire.Official.*.dll` files in this
folder are plugin entry DLLs.

Browse/Load is a per-session choice. The bundled plugins remain inactive until
loaded. MCP requires **Start server** and a new token each time it is activated.

## Stop, change clients or update

- Close a plugin's window to finish its current run. In Plugin Manager, select it
  and choose **Unload**. If it reports that cancellation is in progress, wait for
  completion and choose **Unload** again.
- To reopen a closed plugin window or bind it to a different client, unload it,
  select the intended client in the drawer (or the client tab in Legacy UI), then load it again.
- Stop the MCP server before updating. Unload plugins and close Grimoire before
  replacing loaded DLLs; .NET Framework retains loaded assemblies until exit.
- Control Center option selections remain in their last state when its window
  closes. Turn them off explicitly when required. Stopping a plugin does not
  automatically stop a GBot that the plugin previously started.

Plugins run inside Grimoire with the current user's permissions. Load code you
trust. Gameplay automation rejects a running or draining GBot; existing GBot
files continue through the legacy serializer and command engine.

## Develop plugins

Read [SDK reference](SDK-REFERENCE.md), or open **Plugins → Plugin Studio** for
the embedded official sources, Compile, Test and Export DLL. No development SDK
or Node installation is needed to load the bundled plugins.

This is a prerelease build. Automated compatibility and MCP client checks use
synthetic or repository-controlled data; live-account gameplay and individual
model-provider applications still require qualification.
