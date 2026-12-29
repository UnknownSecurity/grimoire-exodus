# Connect an AI client to Grimoire MCP

Load `Grimoire.Official.Mcp.dll` using the [installation guide](README.md). The
plugin captures the selected Grimoire client when loaded. It exposes 30 tools for
game/bot observations, maps, combat, items, bank and client options.

## Start and connect

1. In the **Grimoire MCP** window, leave **Allow game and bot control** unchecked
   initially. Choose a free port, or keep the default **48621**.
2. Choose **Start server**. The status must display a listening address:
   `http://127.0.0.1:48621/mcp/`. Include the final slash. Use the displayed port
   if you changed it.
3. Choose **Copy access token**. Configure your AI application's MCP connection
   as **Streamable HTTP**, with that URL and an `Authorization` header containing
   `Bearer ` followed by the copied token. A generic connection entry is:

   ```json
   {
     "url": "http://127.0.0.1:48621/mcp/",
     "headers": { "Authorization": "Bearer <paste the copied token here>" }
   }
   ```

   The surrounding configuration format depends on your AI application. It must
   support custom bearer headers and MCP version **2025-06-18**. Normal MCP
   clients perform initialization and session-header handling automatically.
4. Connect and refresh/discover tools in the AI application. Confirm that it
   lists the Grimoire tools. First try `game_state`, `bot_state` or
   `options_get_walk_speed`. Logged-out clients can report cached readiness;
   gameplay state and actions require logging into the captured client.
5. When ready to allow actions, select **Allow game and bot control** in the
   Grimoire MCP window. For example, ask the AI to call `options_set` with
   `{ "option": "UntargetSelf", "enabled": true }`. Keep a GBot stopped for
   plugin travel, combat and bank actions.

The plugin itself does not need a model API key. Your AI application's provider
configuration remains separate. The bearer token authorizes access to the local
game client; keep it private. Copying places it on the Windows clipboard, so
replace clipboard contents after configuring the AI application.

## Permissions and shutdown

- Read-only mode shares game-state summaries with the connected AI client.
- Clearing **Allow game and bot control** cancels pending mutations and rejects
  new ones. It cannot undo an action already accepted by the game.
- **Stop server**, closing the plugin window, unloading the plugin, or closing
  the captured Grimoire client stops access. Closing the window does not stop a
  GBot previously started through MCP.
- Each server start creates a new bearer token. Update the AI application's
  connection after a restart. Unload/reload the plugin to reopen its window or
  choose a different Grimoire client.
- The endpoint accepts only local IPv4 loopback connections and rejects browser
  Origin headers. Use a compatible desktop MCP client; keep the endpoint local.

## Troubleshooting

| Symptom | Action |
| --- | --- |
| Server cannot listen | Choose a free port. Windows HTTP.sys must permit that exact loopback URL for the current user. If access is denied, ask an administrator to reserve that URL for your account. The plugin does not modify system URL permissions. |
| Authentication/401 error | Copy the current token again, retain the `Bearer ` prefix, then reconnect. A token from an earlier start is invalid. |
| Session/404 error | Disconnect and reconnect the MCP client so it initializes a new session. |
| Browser/403 error | Browser Origin requests are rejected. Use a desktop MCP client that connects directly to the local endpoint. |
| No tools or protocol mismatch | Use Streamable HTTP, retain `/mcp/`, and use a client supporting MCP 2025-06-18 and custom headers. GET returning 405 is expected because this server uses JSON responses without an SSE stream. |
| Tool reports control disabled | Enable the native permission checkbox in Grimoire MCP. |
| Tool reports failure/cancellation | Check login, captured client, arguments and bot state. Load the bank and leave combat before transfers. Long actions have deadlines. Review the state before retrying an action. |

Do not start another server on the same port. For multiple Grimoire installations,
use different ports and keep each installation's client and token paired.

This prerelease's official TypeScript MCP client test covers discovery, all 30
tools, SDK state changes, cancellation, permission revocation, session deletion,
reconnection and shutdown with synthetic game state. Provider-specific apps and
live-account gameplay have not been qualified by that test.
