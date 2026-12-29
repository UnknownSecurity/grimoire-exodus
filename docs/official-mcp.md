# Official Grimoire MCP plugin

The official MCP plugin exposes 30 tools backed by Plugin SDK 1.2. It implements
MCP `2025-06-18` Streamable HTTP with JSON responses, initialization, initialized
notifications, ping, tools/list, tools/call, request cancellation and session deletion.
GET returns 405 because this server does not offer an SSE stream. Clients requesting
another protocol version receive `2025-06-18` during negotiation and must support
it to continue. See the [MCP transport specification](https://modelcontextprotocol.io/specification/2025-06-18/basic/transports),
[lifecycle](https://modelcontextprotocol.io/specification/2025-06-18/basic/lifecycle)
and [tools specification](https://modelcontextprotocol.io/specification/2025-06-18/server/tools).

## Connect

1. Open **Plugins → Plugin Manager**, or select the footer plug icon. In the
   Modern UI drawer, choose the intended client and select **Load** beside **Official MCP**.
   In Legacy UI, use the native **...** file picker to load
   `OfficialPlugins/Grimoire.Official.Mcp.dll` beside the executable. See
   [installation instructions](official-plugins/README.md). The plugin stays
   bound to its selected client when you switch tabs.
2. In the plugin's native window, choose a port (default 48621) and **Start server**.
   The endpoint is `http://127.0.0.1:48621/mcp/`. The trailing slash is required.
   Windows HTTP.sys must permit the selected URL for the current user. If access
   is denied, an administrator can reserve that exact loopback URL for the user;
   the plugin does not change URL reservations or elevate the client.
3. Use **Copy access token** and configure a compatible local MCP client with
   the endpoint and an `Authorization: Bearer <copied token>` header. The token is
   displayed masked in the window and never written to logs or plugin storage.
   Copying puts it on the Windows clipboard; replace clipboard contents after setup.
4. Initialize the MCP connection, retain the returned `Mcp-Session-Id`, send
   `notifications/initialized`, and include that session header and
   `MCP-Protocol-Version: 2025-06-18` on subsequent requests. Each POST must accept
   both `application/json` and `text/event-stream` and send `application/json`.
   MCP clients normally perform these protocol steps automatically.
5. Read-only calls work immediately. Select **Allow game and bot control** in the
   native window to permit mutations. Disabling it cancels pending mutations.
   **Stop server**, closing the plugin window, stopping/unloading the plugin, or
   closing its captured client revokes access. Every server start issues a new
   token; update the MCP client's configuration after restarting.

The relevant connection values are:

```json
{
  "url": "http://127.0.0.1:48621/mcp/",
  "headers": { "Authorization": "Bearer <copied token>" }
}
```

The surrounding configuration format depends on the MCP client. This plugin is a
local server for a compatible MCP host; it does not configure a model provider,
expose a public remote endpoint, or tunnel connections. Each installation exposes
only its captured client. Read-only mode can return map and item summaries to the
connected model; only connect a client you intend to share that game state with.

## Tools

| Group | Tools |
| --- | --- |
| State and bot | `game_state`, `bot_state`, `bot_start`, `bot_stop`, `bot_pause`, `bot_resume` |
| Maps | `map_location`, `map_join`, `map_jump`, `map_walk` |
| Combat | `combat_state`, `combat_kill`, `combat_skill`, `combat_cancel_target`, `combat_rest` |
| Items | `items_inventory`, `items_temporary`, `items_equip`, `items_pickup`, `items_map_item` |
| Bank | `bank_load`, `bank_show`, `bank_items`, `bank_deposit`, `bank_withdraw`, `bank_swap` |
| Options | `options_get`, `options_set`, `options_walk_speed`, `options_get_walk_speed` |

Discover required argument names and types with `tools/list`. All arguments are
required when listed, unknown fields and incorrect JSON types are rejected, and
client options use the SDK enum names. For example:

```json
{
  "jsonrpc": "2.0",
  "id": 4,
  "method": "tools/call",
  "params": {
    "name": "options_set",
    "arguments": { "option": "UntargetSelf", "enabled": true }
  }
}
```

Tool results provide text and `structuredContent.value`; gameplay failures use
`isError: true` with a bounded generic message. Read-only `bot_state` omits the
document name. The server does not expose accounts, credentials, bot loading,
filesystem access, arbitrary packets, process execution or C# evaluation. Request
logs contain tool names and completion/failure only, never arguments or results.

The server binds only IPv4 loopback, requires a random per-start bearer token,
rejects all browser Origin headers, and provides no CORS permissions. It accepts
at most eight concurrent HTTP requests and eight sessions, bounds JSON bodies to
64 KiB and depth 16, limits body reads to five seconds, and expires idle sessions
after 30 minutes. Game waits retain SDK deadlines and per-client ownership. Local
HTTP provides no encryption; do not forward this endpoint. Plugins remain trusted
in-process code and cooperative cancellation cannot undo an accepted game action.

The SDK smoke test compiles this exact source against the SDK, runs its simulated
self-test, then exercises HTTP with synthetic state. An additional
`tests/Test-OfficialMcpClient.ps1` test uses the official TypeScript MCP client
1.32.3 against the actual plugin lifecycle and native controls, invokes all 30
tools, verifies SDK state, and checks cancellation, deletion, reconnect and shutdown.
See [the independent-client review](validation/sdk-1.2-mcp-review.md) for commands,
bugs fixed and coverage boundaries. Live-account gameplay and individual
model-provider applications require separate qualification.
