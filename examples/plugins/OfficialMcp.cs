using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Grimoire.PluginSdk;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

[PluginEntry]
public sealed class OfficialMcp : PluginBase
{
    public override string Name => "Grimoire MCP";
    public override string Author => "Grimoire Exodus";
    public override string Description => "Connect a local AI client to SDK tools with explicit control permissions.";
    private McpServer server;
    private IPluginWindow window;

    public override async Task RunAsync(CancellationToken token)
    {
        server = new McpServer(Context);
        try
        {
            window = await Context.GetAutomation().Ui.ShowAsync(Name, () =>
            {
                var status = PluginUi.Label("Stopped. Start to allow local AI connections.");
                var port = new NumericUpDown { Minimum = 1024, Maximum = 65535, Value = 48621, Width = 120 };
                var credential = new TextBox { ReadOnly = true, UseSystemPasswordChar = true, Width = 400 };
                var control = PluginUi.Toggle("Allow game and bot control", false,
                    (sender, args) => server.AllowControl = ((CheckBox)sender).Checked);
                var start = PluginUi.Button("Start server", (sender, args) =>
                {
                    try
                    {
                        server.Start((int)port.Value, token);
                        credential.Text = server.AccessToken;
                        status.Text = "Listening at " + server.Endpoint;
                        port.Enabled = false;
                    }
                    catch (Exception) { status.Text = "Cannot listen on that port. Choose another port or check local permissions."; }
                });
                var stop = PluginUi.Button("Stop server", (sender, args) =>
                { server.Stop(); credential.Clear(); control.Checked = false; port.Enabled = true; status.Text = "Stopped. Connections revoked."; });
                var copy = PluginUi.Button("Copy access token", (sender, args) =>
                {
                    try { if (credential.Text.Length > 0) Clipboard.SetText(credential.Text); }
                    catch (Exception) { status.Text = "Clipboard unavailable. Try copying again."; }
                });
                return PluginUi.Panel(status, PluginUi.Label("Port"), port, control, start, stop,
                    PluginUi.Label("Bearer token (new for every start)"), credential, copy,
                    PluginUi.Label("Only the captured client is exposed. Close this window to stop."));
            }, token);
            await window.Closed;
        }
        finally { server.Dispose(); if (window != null) await window.CloseAsync(); }
    }

    public override async Task TestAsync(CancellationToken token)
    {
        if (!Context.IsTestMode) throw new InvalidOperationException("Use Plugin Studio Test.");
        using (var test = new McpServer(Context))
        {
            var session = new McpServer.Session();
            var init = await test.DispatchAsync(JObject.Parse("{ 'jsonrpc':'2.0','id':1,'method':'initialize','params':{'protocolVersion':'2025-06-18','capabilities':{},'clientInfo':{'name':'test','version':'1'}} }"), session, token);
            Require((string)init["result"]["protocolVersion"] == McpServer.Protocol, "Protocol negotiation failed.");
            await test.DispatchAsync(JObject.Parse("{'jsonrpc':'2.0','method':'notifications/initialized'}"), session, token);
            var list = await test.DispatchAsync(JObject.Parse("{'jsonrpc':'2.0','id':2,'method':'tools/list'}"), session, token);
            Require(((JArray)list["result"]["tools"]).Count >= 25, "Tool catalog incomplete.");
            var denied = await test.DispatchAsync(Call(3, "options_set", new JObject { ["option"] = "FastWalk", ["enabled"] = true }), session, token);
            Require((bool)denied["result"]["isError"], "Control must default to disabled.");
            test.AllowControl = true;
            var enabled = await test.DispatchAsync(Call(4, "options_set", new JObject { ["option"] = "FastWalk", ["enabled"] = true }), session, token);
            Require(!(bool)enabled["result"]["isError"] && await Context.GetAutomation().Options.GetAsync(ClientOption.FastWalk, token), "SDK call failed.");
            var invalid = await test.DispatchAsync(Call(5, "options_set", new JObject { ["option"] = "FastWalk", ["enabled"] = "true" }), session, token);
            Require((int)invalid["error"]["code"] == -32602, "Strict argument validation failed.");
            var unknown = await test.DispatchAsync(Call(6, "execute_code", new JObject()), session, token);
            Require((int)unknown["error"]["code"] == -32602, "Unknown tool accepted.");
            await Context.GetAutomation().Options.SetAsync(ClientOption.FastWalk, false, token);
            Context.Log("MCP self-test passed: negotiation, catalog, read-only default, SDK dispatch and invalid arguments. No socket opened.");
        }
    }
    private static JObject Call(int id, string name, JObject args) => new JObject
    { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = "tools/call", ["params"] = new JObject { ["name"] = name, ["arguments"] = args } };
    private static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
    public override void Dispose() { server?.Dispose(); }

    // Uses only the public SDK and Newtonsoft.Json; no reference to the client executable.
    public sealed class McpServer : IDisposable
    {
        public const string Protocol = "2025-06-18";
        private readonly IPluginContext context;
        private readonly Dictionary<string, Tool> tools = new Dictionary<string, Tool>(StringComparer.Ordinal);
        private readonly Dictionary<string, Session> sessions = new Dictionary<string, Session>();
        private readonly object gate = new object();
        private HttpListener listener;
        private CancellationTokenSource shutdown;
        private CancellationTokenSource controlCancellation = new CancellationTokenSource();
        private bool allowControl;
        private int activeRequests;
        public string AccessToken { get; private set; }
        public string Endpoint { get; private set; }
        public bool AllowControl
        {
            get { lock (gate) return allowControl; }
            set
            {
                lock (gate)
                {
                    allowControl = value;
                    if (!value) { controlCancellation.Cancel(); controlCancellation.Dispose(); controlCancellation = new CancellationTokenSource(); }
                }
            }
        }
        public sealed class Session
        {
            public bool Negotiated, Initialized, Terminated;
            public readonly Dictionary<string, CancellationTokenSource> Requests = new Dictionary<string, CancellationTokenSource>();
            public DateTime LastUsedUtc = DateTime.UtcNow;
        }
        private sealed class Tool
        {
            public string Name, Description;
            public bool Mutates;
            public JObject Schema;
            public Func<JObject, CancellationToken, Task<object>> Invoke;
        }
        public McpServer(IPluginContext context)
        {
            this.context = context;
            var api = context.GetAutomation();
            Add("game_state", "Cached readiness and connection state.", false, async (a, t) => await context.GetServices().Game.GetSnapshotAsync(t));
            Add("bot_state", "Bot progress without document identity.", false, async (a, t) =>
            { var b = await context.Bot.GetSnapshotAsync(); return new { b.IsReady, b.IsRunning, b.CommandIndex, b.CommandCount, b.IsLoggedIn }; });
            Add("bot_start", "Start the loaded bot.", true, async (a, t) => { await api.BotControl.StartAsync(t); return Done(); });
            Add("bot_stop", "Stop the running bot.", true, async (a, t) => { await api.BotControl.StopAsync(t); return Done(); });
            Add("bot_pause", "Pause the running bot.", true, async (a, t) => { await api.BotControl.PauseAsync(t); return Done(); });
            Add("bot_resume", "Resume the loaded bot.", true, async (a, t) => { await api.BotControl.ResumeAsync(t); return Done(); });
            Add("map_location", "Read the current map, cell, pad and cells.", false, async (a, t) => await api.Maps.GetLocationAsync(t));
            Add("map_join", "Join a map, optionally with a numeric room suffix; waits for arrival.", true, async (a, t) =>
            { await api.Maps.JoinAsync((string)a["map"], (string)a["cell"], (string)a["pad"], t); return Done(); }, "map:string", "cell:string", "pad:string");
            Add("map_jump", "Move to a cell and pad.", true, async (a, t) =>
            { await api.Maps.JumpAsync((string)a["cell"], (string)a["pad"], t); return Done(); }, "cell:string", "pad:string");
            Add("map_walk", "Walk to coordinates (0–10000).", true, async (a, t) =>
            { await api.Maps.WalkAsync((int)a["x"], (int)a["y"], t); return Done(); }, "x:integer", "y:integer");
            Add("combat_state", "Read health, mana and target state.", false, async (a, t) => await api.Combat.GetStateAsync(t));
            Add("combat_kill", "Kill one target using skills 1–4; timeoutSeconds must be 1–600.", true, async (a, t) =>
            { await api.Combat.KillAsync((string)a["monster"], (int)a["timeoutSeconds"], t); return Done(); }, "monster:string", "timeoutSeconds:integer");
            Add("combat_skill", "Use skill index 0–5.", true, async (a, t) => { await api.Combat.UseSkillAsync((int)a["index"], t); return Done(); }, "index:integer");
            Add("combat_cancel_target", "Cancel the target and auto-attack.", true, async (a, t) => { await api.Combat.CancelTargetAsync(t); return Done(); });
            Add("combat_rest", "Request rest.", true, async (a, t) => { await api.Combat.RestAsync(t); return Done(); });
            Add("items_inventory", "Read inventory item summaries.", false, async (a, t) => await api.Items.GetInventoryAsync(t));
            Add("items_temporary", "Read temporary item summaries.", false, async (a, t) => await api.Items.GetTemporaryAsync(t));
            Add("items_equip", "Equip an inventory item by name.", true, async (a, t) => { await api.Items.EquipAsync((string)a["name"], t); return Done(); }, "name:string");
            Add("items_pickup", "Request pickup of an available drop by name.", true, async (a, t) => { await api.Items.PickupAsync((string)a["name"], t); return Done(); }, "name:string");
            Add("items_map_item", "Request a positive map item ID.", true, async (a, t) => { await api.Items.GetMapItemAsync((int)a["id"], t); return Done(); }, "id:integer");
            Add("bank_load", "Load bank items before reading or transferring.", true, async (a, t) => { await api.Bank.LoadAsync(t); return Done(); });
            Add("bank_show", "Open the bank UI.", true, async (a, t) => { await api.Bank.ShowAsync(t); return Done(); });
            Add("bank_items", "Read loaded bank item summaries.", false, async (a, t) => await api.Bank.GetItemsAsync(t));
            Add("bank_deposit", "Deposit an inventory item by name while out of combat.", true, async (a, t) => { await api.Bank.DepositAsync((string)a["name"], t); return Done(); }, "name:string");
            Add("bank_withdraw", "Withdraw a bank item by name while out of combat.", true, async (a, t) => { await api.Bank.WithdrawAsync((string)a["name"], t); return Done(); }, "name:string");
            Add("bank_swap", "Swap inventory and bank items while out of combat.", true, async (a, t) =>
            { await api.Bank.SwapAsync((string)a["inventoryItem"], (string)a["bankItem"], t); return Done(); }, "inventoryItem:string", "bankItem:string");
            Add("options_get", "Read a named client option.", false, async (a, t) => await api.Options.GetAsync(Option(a), t), "option:option");
            Add("options_set", "Enable or disable a named client option.", true, async (a, t) => { await api.Options.SetAsync(Option(a), (bool)a["enabled"], t); return Done(); }, "option:option", "enabled:boolean");
            Add("options_walk_speed", "Set walk speed (1–100). Normal is 8; FastWalk is 30.", true, async (a, t) => { await api.Options.SetWalkSpeedAsync((int)a["speed"], t); return Done(); }, "speed:integer");
            Add("options_get_walk_speed", "Read the configured walk speed.", false, async (a, t) => await api.Options.GetWalkSpeedAsync(t));
        }
        private static object Done() => new { accepted = true };
        private static ClientOption Option(JObject a) => (ClientOption)Enum.Parse(typeof(ClientOption), (string)a["option"], false);
        private void Add(string name, string description, bool mutates, Func<JObject, CancellationToken, Task<object>> invoke, params string[] arguments)
        {
            var properties = new JObject();
            foreach (string argument in arguments)
            {
                string[] pair = argument.Split(':');
                var schema = new JObject { ["type"] = pair[1] == "option" ? "string" : pair[1] };
                if (pair[1] == "option") schema["enum"] = JArray.FromObject(Enum.GetNames(typeof(ClientOption)));
                if ((string)schema["type"] == "string") { schema["minLength"] = 1; schema["maxLength"] = 128; }
                properties[pair[0]] = schema;
            }
            tools.Add(name, new Tool { Name = name, Description = description, Mutates = mutates, Invoke = invoke,
                Schema = new JObject { ["type"] = "object", ["properties"] = properties,
                    ["required"] = new JArray(properties.Properties().Select(p => p.Name)), ["additionalProperties"] = false } });
        }

        public void Start(int port, CancellationToken token)
        {
            if (port < 1024 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            if (listener != null) throw new InvalidOperationException("The server is already started.");
            var next = new HttpListener();
            Endpoint = "http://127.0.0.1:" + port + "/mcp";
            next.Prefixes.Add(Endpoint + "/");
            // HTTP.sys requires a trailing slash prefix; the endpoint is /mcp/.
            try { next.Start(); } catch { next.Close(); throw; }
            Endpoint += "/";
            byte[] bytes = new byte[32];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(bytes);
            AccessToken = Convert.ToBase64String(bytes);
            shutdown = CancellationTokenSource.CreateLinkedTokenSource(token, context.GetServices().LifetimeToken);
            listener = next;
            var owner = shutdown;
            var access = AccessToken;
            _ = Task.Run(() => ListenAsync(next, owner, access));
        }
        public void Stop()
        {
            AllowControl = false;
            var previous = listener; listener = null;
            var cancellation = shutdown; shutdown = null;
            try { cancellation?.Cancel(); } catch (ObjectDisposedException) { }
            previous?.Close();
            AccessToken = null;
            lock (gate)
            {
                foreach (var session in sessions.Values) Revoke(session);
                sessions.Clear();
            }
        }
        public void Dispose() { Stop(); }

        // Caller holds gate. A request may already have captured this session
        // before DELETE/expiry; it must not register a new SDK call afterward.
        private static void Revoke(Session session)
        {
            session.Terminated = true;
            // Cancellation may synchronously finish a call and remove it from
            // Requests on this same thread (gate is reentrant).
            foreach (var operation in session.Requests.Values.ToArray())
                try { operation.Cancel(); } catch (ObjectDisposedException) { }
        }

        private async Task ListenAsync(HttpListener source, CancellationTokenSource owner, string access)
        {
            using (owner)
            using (owner.Token.Register(source.Close))
            {
                try
                {
                    while (!owner.IsCancellationRequested)
                    {
                        var http = await source.GetContextAsync();
                        if (Interlocked.Increment(ref activeRequests) > 8)
                        { Interlocked.Decrement(ref activeRequests); http.Response.StatusCode = 503; http.Response.Close(); continue; }
                        _ = Task.Run(async () =>
                        {
                            try { await ServeAsync(http, access, owner.Token); }
                            catch (Exception) { try { http.Response.Abort(); } catch { } }
                            finally { Interlocked.Decrement(ref activeRequests); }
                        });
                    }
                }
                catch (HttpListenerException) { }
                catch (ObjectDisposedException) { }
            }
        }

        private static bool Authorized(string header, string access)
        {
            string expected = "Bearer " + access;
            if (header == null || header.Length != expected.Length) return false;
            int difference = 0;
            for (int i = 0; i < expected.Length; i++) difference |= expected[i] ^ header[i];
            return difference == 0;
        }
        private async Task ServeAsync(HttpListenerContext http, string access, CancellationToken token)
        {
            var request = http.Request; var response = http.Response;
            response.Headers["Cache-Control"] = "no-store";
            if (request.RemoteEndPoint == null || !IPAddress.IsLoopback(request.RemoteEndPoint.Address)
                || request.Headers["Origin"] != null || request.Url.Host != "127.0.0.1")
            { response.StatusCode = 403; response.Close(); return; }
            if (!Authorized(request.Headers["Authorization"], access))
            { response.StatusCode = 401; response.Close(); return; }
            if (request.Url.AbsolutePath != "/mcp/") { response.StatusCode = 404; response.Close(); return; }
            if (request.HttpMethod == "GET") { response.StatusCode = 405; response.Headers["Allow"] = "POST, DELETE"; response.Close(); return; }
            string sessionId = request.Headers["Mcp-Session-Id"];
            if (request.HttpMethod == "DELETE")
            {
                lock (gate)
                {
                    if (sessionId == null || !sessions.TryGetValue(sessionId, out var removed)) response.StatusCode = 404;
                    else { Revoke(removed); sessions.Remove(sessionId); response.StatusCode = 204; }
                }
                response.Close(); return;
            }
            if (request.HttpMethod != "POST") { response.StatusCode = 405; response.Close(); return; }
            string accept = request.Headers["Accept"] ?? "";
            if (!accept.Contains("application/json") || !accept.Contains("text/event-stream"))
            { response.StatusCode = 406; response.Close(); return; }
            if (!(request.ContentType ?? "").Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase))
            { response.StatusCode = 415; response.Close(); return; }
            if (request.ContentLength64 > 65536) { response.StatusCode = 413; response.Close(); return; }
            JObject message;
            try
            {
                using (var bodyTimeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                using (var body = new MemoryStream())
                {
                    bodyTimeout.CancelAfter(5000);
                    using (bodyTimeout.Token.Register(request.InputStream.Close))
                    {
                        byte[] buffer = new byte[4096]; int count;
                        while ((count = await request.InputStream.ReadAsync(buffer, 0, buffer.Length, bodyTimeout.Token)) > 0)
                        { if (body.Length + count > 65536) { response.StatusCode = 413; response.Close(); return; } body.Write(buffer, 0, count); }
                    }
                    using (var reader = new JsonTextReader(new StringReader(new UTF8Encoding(false, true).GetString(body.ToArray()))) { MaxDepth = 16, DateParseHandling = DateParseHandling.None })
                    {
                        message = JObject.Load(reader, new JsonLoadSettings { DuplicatePropertyNameHandling = DuplicatePropertyNameHandling.Error });
                        if (reader.Read()) throw new JsonReaderException();
                    }
                }
            }
            catch (Exception) { response.StatusCode = 400; await WriteAsync(response, Error(null, -32700, "Invalid JSON request.")); return; }
            Session session;
            lock (gate)
            {
                foreach (var expired in sessions.Where(p => p.Value.Requests.Count == 0 && DateTime.UtcNow - p.Value.LastUsedUtc > TimeSpan.FromMinutes(30)).Select(p => p.Key).ToArray())
                { Revoke(sessions[expired]); sessions.Remove(expired); }
                if (message["method"]?.Type == JTokenType.String && (string)message["method"] == "initialize" && sessionId == null)
                {
                    if (sessions.Count >= 8) { response.StatusCode = 503; response.Close(); return; }
                    sessionId = Guid.NewGuid().ToString("N"); session = new Session(); sessions.Add(sessionId, session);
                    response.Headers["Mcp-Session-Id"] = sessionId;
                }
                else if (sessionId == null || !sessions.TryGetValue(sessionId, out session))
                { response.StatusCode = 404; response.Close(); return; }
                else if (request.Headers["MCP-Protocol-Version"] != Protocol)
                { response.StatusCode = 400; response.Close(); return; }
                session.LastUsedUtc = DateTime.UtcNow;
            }
            var result = await DispatchAsync(message, session, token);
            if (result == null) { response.StatusCode = 202; response.Close(); }
            else await WriteAsync(response, result);
        }
        private static async Task WriteAsync(HttpListenerResponse response, JObject message)
        {
            byte[] bytes = Encoding.UTF8.GetBytes(message.ToString(Formatting.None));
            response.ContentType = "application/json"; response.ContentLength64 = bytes.Length;
            try { await response.OutputStream.WriteAsync(bytes, 0, bytes.Length); }
            finally { response.Close(); }
        }
        private static JObject Error(JToken id, int code, string text) => new JObject
        { ["jsonrpc"] = "2.0", ["id"] = id, ["error"] = new JObject { ["code"] = code, ["message"] = text } };
        private static JObject Result(JToken id, object result) => new JObject
        { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = JToken.FromObject(result) };

        public async Task<JObject> DispatchAsync(JObject message, Session session, CancellationToken token)
        {
            JToken id = message["id"];
            if (message["jsonrpc"]?.Type != JTokenType.String || (string)message["jsonrpc"] != "2.0" || message["method"]?.Type != JTokenType.String
                || (id != null && id.Type != JTokenType.Integer && id.Type != JTokenType.String))
                return Error(null, -32600, "Invalid JSON-RPC request.");
            string method = (string)message["method"];
            if (message["params"] != null && !(message["params"] is JObject)) return Error(id, -32602, "Parameters must be an object.");
            var parameters = message["params"] as JObject ?? new JObject();
            lock (gate)
            {
                if (session.Terminated) return id == null ? null : Error(id, -32600, "This MCP session has ended.");
                if (id == null)
                {
                    if (method == "notifications/initialized" && session.Negotiated) session.Initialized = true;
                    if (method == "notifications/cancelled" && parameters["requestId"] != null
                        && session.Requests.TryGetValue(parameters["requestId"].ToString(Formatting.None), out var pending)) pending.Cancel();
                    return null;
                }
                if (method == "initialize")
                {
                    if (session.Negotiated) return Error(id, -32600, "Already initialized.");
                    if (parameters["protocolVersion"]?.Type != JTokenType.String || !(parameters["capabilities"] is JObject)
                        || !(parameters["clientInfo"] is JObject)) return Error(id, -32602, "Initialization parameters are required.");
                    session.Negotiated = true;
                    return Result(id, new { protocolVersion = Protocol, capabilities = new { tools = new { listChanged = false } },
                        serverInfo = new { name = "grimoire-exodus", version = "1.2.0" },
                        instructions = "Tools operate on the plugin's captured client. Control is disabled until enabled in its native window." });
                }
                if (method == "ping") return Result(id, new JObject());
                if (!session.Initialized) return Error(id, -32600, "Initialize this MCP session first.");
            }
            if (method == "tools/list") return Result(id, new { tools = tools.Values.Select(t => new
                { name = t.Name, description = t.Description, inputSchema = t.Schema,
                    annotations = new { readOnlyHint = !t.Mutates, destructiveHint = t.Mutates, openWorldHint = true } }).ToArray() });
            if (method != "tools/call") return Error(id, -32601, "Method not found.");
            if (parameters["name"]?.Type != JTokenType.String || !tools.TryGetValue((string)parameters["name"], out var tool))
                return Error(id, -32602, "Unknown tool.");
            if (parameters["arguments"] != null && !(parameters["arguments"] is JObject)) return Error(id, -32602, "Arguments must be an object.");
            var args = parameters["arguments"] as JObject ?? new JObject();
            var properties = (JObject)tool.Schema["properties"];
            if (args.Properties().Any(p => properties[p.Name] == null) || properties.Properties().Any(p => !Valid(args[p.Name], (JObject)p.Value)))
                return Error(id, -32602, "Arguments do not match the tool schema.");
            CancellationTokenSource operation;
            string key = id.ToString(Formatting.None);
            lock (gate)
            {
                if (session.Terminated) return Error(id, -32600, "This MCP session has ended.");
                if (tool.Mutates && !allowControl) return ToolResult(id, null, "Game control is disabled in the plugin window.");
                if (session.Requests.Count >= 8 || session.Requests.ContainsKey(key)) return Error(id, -32600, "Too many pending requests or duplicate request ID.");
                operation = CancellationTokenSource.CreateLinkedTokenSource(token, context.GetServices().LifetimeToken,
                    tool.Mutates ? controlCancellation.Token : CancellationToken.None);
                operation.CancelAfter(TimeSpan.FromSeconds(610));
                session.Requests.Add(key, operation);
            }
            try
            {
                operation.Token.ThrowIfCancellationRequested();
                var value = await tool.Invoke(args, operation.Token);
                context.Log("MCP tool completed: " + tool.Name);
                return ToolResult(id, value, null);
            }
            catch (Exception)
            {
                context.Log("MCP tool failed: " + tool.Name);
                return ToolResult(id, null, "Tool failed or was cancelled. Check client readiness, bot state and arguments before retrying.");
            }
            finally { lock (gate) { session.Requests.Remove(key); operation.Dispose(); } }
        }
        private static bool Valid(JToken value, JObject schema)
        {
            if (value == null) return false;
            switch ((string)schema["type"])
            {
                case "string": return value.Type == JTokenType.String && !string.IsNullOrWhiteSpace((string)value)
                    && ((string)value).Length <= 128 && !((string)value).Any(char.IsControl)
                    && (schema["enum"] == null || ((JArray)schema["enum"]).Any(v => JToken.DeepEquals(v, value)));
                case "boolean": return value.Type == JTokenType.Boolean;
                case "integer": return value.Type == JTokenType.Integer && long.TryParse(value.ToString(), out var number)
                    && number >= int.MinValue && number <= int.MaxValue;
                default: return false;
            }
        }
        private static JObject ToolResult(JToken id, object value, string error)
        {
            var data = new JObject { ["value"] = value == null ? JValue.CreateNull() : JToken.FromObject(value) };
            return Result(id, new { content = new[] { new { type = "text", text = error ?? data.ToString(Formatting.None) } },
                structuredContent = data, isError = error != null });
        }
    }
}
