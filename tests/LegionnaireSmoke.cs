using AxShockwaveFlashObjects;
using Grimoire.Clients;
using Grimoire.Game.Data;
using Grimoire.UI;
using Grimoire.Tools;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.IO;
using System.Runtime.Serialization;

internal static class LegionnaireSmoke
{
    private static void TestPersistence(string directory)
    {
        Directory.CreateDirectory(directory);
        string file = Path.Combine(directory, "synthetic-legionnaire.json");
        Type type = typeof(Root).Assembly.GetType("Grimoire.Utils.LegionnaireSettings");
        object settings = Activator.CreateInstance(type, true);
        Check(!(bool)type.GetField("Enabled", Hidden).GetValue(settings), "Support should default off.");
        Set(settings, "Enabled", false); Set(settings, "SupportType", "follow"); Set(settings, "RoomId", 54321);
        Set(settings, "FreshJoinRetries", false);
        var ids = (string[])type.GetField("AccountIds", Hidden).GetValue(settings);
        var enabled = (bool[])type.GetField("SlotEnabled", Hidden).GetValue(settings);
        for (int i = 0; i < 4; i++) { ids[i] = new Guid(i + 1, 0, 0, new byte[8]).ToString("N"); enabled[i] = i % 2 == 0; }
        type.GetMethod("Save", Hidden).Invoke(settings, new object[] { file });
        MethodInfo load = type.GetMethod("Load", BindingFlags.NonPublic | BindingFlags.Static);
        object restored = load.Invoke(null, new object[] { file });
        Check((int)type.GetField("RoomId", Hidden).GetValue(restored) == 54321, "Room setting was not restored.");
        Check(!(bool)type.GetField("FreshJoinRetries", Hidden).GetValue(restored), "Fresh-join retry preference was not restored.");
        Check(!(bool)type.GetField("Enabled", Hidden).GetValue(restored) && (string)type.GetField("SupportType", Hidden).GetValue(restored) == "follow", "Global settings were not restored.");
        Check(ids.SequenceEqual((string[])type.GetField("AccountIds", Hidden).GetValue(restored)), "Slot order was not restored.");
        Check(enabled.SequenceEqual((bool[])type.GetField("SlotEnabled", Hidden).GetValue(restored)), "Slot enable settings were not restored.");
        string json = File.ReadAllText(file);
        Check(json.IndexOf("password", StringComparison.OrdinalIgnoreCase) < 0 && !json.Contains("username") && !json.Contains("$type"), "Settings included more than account references.");
        foreach (string invalid in new[] { "{broken", "{\"version\":2}", "{\"version\":1,\"roomId\":-1,\"supportType\":\"follow\"}", new string('x', 17000) })
        {
            File.WriteAllText(file, invalid); restored = load.Invoke(null, new object[] { file });
            Check(((string[])type.GetField("AccountIds", Hidden).GetValue(restored)).All(id => id == null), "Malformed settings restored accounts.");
            Check(!(bool)type.GetField("Enabled", Hidden).GetValue(restored), "Malformed settings enabled Support.");
        }
        File.Delete(file);
    }
    private static void TestPreviewInputs()
    {
        Type type = typeof(Root).Assembly.GetType("Grimoire.UI.LegionnaireCharacterPreview");
        MethodInfo parse = type.GetMethod("ParseFlashVars", BindingFlags.Static | BindingFlags.NonPublic);
        string result = (string)parse.Invoke(null, new object[] { "<param name='FlashVars' value='strName=Synthetic&amp;strWeaponFile=items/swords/test.swf' />" });
        Check(result.Contains("&strWeaponFile=items/"), "Official Flash variables were not decoded.");
        foreach (string invalid in new[] { "https://example.invalid/payload.swf", "../payload.swf", "/payload.swf" })
        {
            try { parse.Invoke(null, new object[] { "<param name='FlashVars' value='strName=Synthetic&amp;strWeaponFile=" + invalid + "' />" }); }
            catch (TargetInvocationException exception) { if (exception.InnerException is InvalidDataException) continue; throw; }
            throw new Exception("Preview allowed an external or escaping asset path.");
        }
    }
    private static void TestAssignBeforeMasterLogin()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slotType = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Array slots = Array.CreateInstance(slotType, 4);
        Set(root, "legionnaireSlots", slots); Set(root, "legionnaireEnabled", true);
        MethodInfo assign = typeof(Root).GetMethod("AssignLegionnaireAccount", Hidden);
        using (var manager = new ClientSessionManager(5))
        {
            var master = new ClientSession("Synthetic master", new FakeBridge());
            master.AssignAccount("synthetic-master", "synthetic-master");
            manager.Add(master); Set(root, "clientSessions", manager);
            for (int index = 0; index < 4; index++)
            {
                var account = new AccountSummary { Id = new Guid(index + 1, 0, 0, new byte[8]).ToString("N"), Username = "synthetic-support-" + index };
                assign.Invoke(root, new object[] { index, account });
                object slot = slots.GetValue(index);
                Check((string)slotType.GetField("AccountId", Hidden).GetValue(slot) == account.Id, "Home assignment did not retain the selected account.");
                Check((string)slotType.GetField("Status", Hidden).GetValue(slot) == "WAITING FOR MASTER", "Home assignment did not explain why login was pending.");
                Check(slotType.GetField("Session", Hidden).GetValue(slot) == null, "Home assignment started a background client before master login.");
            }
            Check(manager.Sessions.Count == 1 && ReferenceEquals(manager.ActiveSession, master), "Home assignment changed the active client.");
            Check(typeof(Root).GetField("legionnaireMaster", Hidden).GetValue(root) == null, "Home assignment bound an unlogged master.");
            Action<int, AccountSummary, string> reject = (index, account, code) =>
            {
                try { assign.Invoke(root, new object[] { index, account }); }
                catch (TargetInvocationException exception)
                {
                    var failure = exception.InnerException;
                    Check(failure.GetType().Name == "ModernUiActionException" && (string)failure.GetType().GetProperty("Code").GetValue(failure, null) == code,
                        "Expected Legionnaire validation would become the generic action error.");
                    return;
                }
                throw new Exception("Invalid Legionnaire assignment was accepted.");
            };
            Set(root, "legionnaireEnabled", false);
            bool confirmationRejected = false;
            try { typeof(Root).GetMethod("InvokeLegionnaire", Hidden).Invoke(root, new object[] { "legionnaire.configure",
                Newtonsoft.Json.Linq.JObject.Parse("{\"enabled\":true,\"roomId\":12345,\"supportType\":\"requested\"}") }); }
            catch (TargetInvocationException exception) { confirmationRejected = exception.InnerException.GetType().Name == "ModernUiActionException"
                && (string)exception.InnerException.GetType().GetProperty("Code").GetValue(exception.InnerException, null) == "ACCOUNTS_CONFIRM_SUPPORT"; }
            Check(confirmationRejected, "Enabling Support skipped acknowledgement of multi-client mode.");
            reject(4, null, "LEGIONNAIRE_INVALID_SLOT");
            reject(0, null, "LEGIONNAIRE_SLOT_OCCUPIED");
            slots.SetValue(null, 0);
            reject(0, new AccountSummary { Id = "synthetic-master", Username = "synthetic-master" }, "LEGIONNAIRE_ACCOUNT_IN_USE");
            var duplicate = new AccountSummary { Id = (string)slotType.GetField("AccountId", Hidden).GetValue(slots.GetValue(1)), Username = "synthetic-duplicate" };
            reject(0, duplicate, "LEGIONNAIRE_ACCOUNT_IN_USE");
            reject(0, null, "LEGIONNAIRE_ACCOUNT_MISSING");
        }
    }
    private static void TestUnifiedAccountsRoles()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slotType = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Array slots = Array.CreateInstance(slotType, 4); Set(root, "legionnaireSlots", slots);
        using (var manager = new ClientSessionManager(6))
        {
            var master = new ClientSession("Synthetic master", new FakeBridge());
            var supporter = new ClientSession("Synthetic supporter", new FakeBridge());
            manager.Add(master); manager.Add(supporter); Set(root, "clientSessions", manager);
            master.AssignAccount("master-reference", "synthetic-master");
            supporter.AssignAccount("support-reference", "synthetic-supporter");
            master.GameState.IsLoggedIn = supporter.GameState.IsLoggedIn = true;
            Set(root, "legionnaireMaster", master);
            object slot = Activator.CreateInstance(slotType, true);
            Set(slot, "AccountId", "support-reference"); Set(slot, "Session", supporter); slots.SetValue(slot, 0);
            var account = new AccountSummary { Id = "support-reference", Username = "synthetic-supporter" };
            MethodInfo find = typeof(Root).GetMethod("FindAccountSession", Hidden);
            Check(ReferenceEquals(find.Invoke(root, new object[] { account }), supporter), "Accounts could not locate an existing supporter client.");
            supporter.GameState.IsLoggedIn = false;
            Check(ReferenceEquals(find.Invoke(root, new object[] { account }), supporter), "A disconnected support client lost its account association.");
            object promoted = typeof(Root).GetMethod("ReleaseSupportForUse", Hidden).Invoke(root, new object[] { "support-reference" });
            Check(ReferenceEquals(promoted, supporter) && slots.GetValue(0) == null, "Using a supporter did not release its support role.");
            Check(!supporter.IsDisposed && !supporter.LifetimeToken.IsCancellationRequested && manager.Sessions.Count == 2, "Promoting a supporter closed a client.");
            Check(ReferenceEquals(manager.ActiveSession, master), "Role release switched clients before explicit activation.");
            object other = Activator.CreateInstance(slotType, true); Set(other, "Summoned", true); Set(other, "Parked", true); slots.SetValue(other, 1);
            typeof(Root).GetMethod("SelectAccountsMaster", Hidden).Invoke(root, new object[] { supporter });
            Check(ReferenceEquals(typeof(Root).GetField("legionnaireMaster", Hidden).GetValue(root), supporter), "Use account did not select the new master.");
            Check(!(bool)slotType.GetField("Summoned", Hidden).GetValue(other) && !(bool)slotType.GetField("Parked", Hidden).GetValue(other), "A master change retained a stale support request.");
            Check(!master.IsDisposed && !supporter.IsDisposed, "Master selection disposed an existing client.");
        }
    }
    private static void TestMissedLoginNotification()
    {
        var firstBridge = new FakeBridge(); var secondBridge = new FakeBridge();
        using (var manager = new ClientSessionManager(2))
        {
            var master = new ClientSession("Synthetic master", firstBridge);
            var supporter = new ClientSession("Synthetic supporter", secondBridge);
            manager.Add(master); manager.Add(supporter);
            var synchronize = typeof(ClientSession).GetMethod("TrySynchronizeConnectionState", Hidden);
            firstBridge.ConnectionValue = "True";
            Check(!(bool)synchronize.Invoke(master, null) && !master.GameState.IsLoggedIn, "Connection was queried before the client became ready.");
            firstBridge.LoadMovie(null); secondBridge.LoadMovie(null);
            master.AssignAccount("master-reference", "synthetic-master");
            Check(!master.GameState.IsLoggedIn && !supporter.GameState.IsLoggedIn, "Fixture started logged in.");
            Check((bool)synchronize.Invoke(master, null) && master.GameState.IsLoggedIn, "A live master remained stuck logging in after a missed notification.");
            Check(!supporter.GameState.IsLoggedIn, "Master reconciliation changed another client.");
            secondBridge.ConnectionValue = "True";
            Check((bool)synchronize.Invoke(supporter, null) && supporter.GameState.IsLoggedIn, "A connected supporter could not become summonable after a missed notification.");
            Check(ReferenceEquals(manager.ActiveSession, master), "Reconciliation switched active clients.");
            Check(ClientSessionContext.Current == null, "Reconciliation leaked its session scope.");
            firstBridge.ConnectionValue = null;
            Check(!(bool)synchronize.Invoke(master, null) && master.GameState.IsLoggedIn, "A missing bridge response created a false logout.");
            Check(master.IsAssignedToAccount("master-reference", null), "A failed read released the master's reservation.");
            firstBridge.ConnectionValue = "unavailable";
            Check(!(bool)synchronize.Invoke(master, null) && master.GameState.IsLoggedIn, "An invalid bridge response created a false logout.");
            firstBridge.ConnectionValue = "False";
            Check((bool)synchronize.Invoke(master, null) && !master.GameState.IsLoggedIn, "A real disconnect was not reflected in native state.");
            Check(supporter.GameState.IsLoggedIn, "Master disconnect changed a supporter session.");
            Check(!firstBridge.Calls.Any(call => call.StartsWith("Connect:") || call.StartsWith("Join:")), "Connection reconciliation sent a game action.");
        }
    }
    private static void TestSummonAfterMissedLogin()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slotType = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Array slots = Array.CreateInstance(slotType, 4); Set(root, "legionnaireSlots", slots);
        Type previewType = typeof(Root).Assembly.GetType("Grimoire.UI.LegionnaireCharacterPreview");
        Set(root, "legionnairePreviews", Array.CreateInstance(previewType, 4));
        Set(root, "legionnaireEnabled", true); Set(root, "legionnaireSupportType", "requested"); Set(root, "legionnaireRoom", 12345);
        var masterBridge = new FakeBridge { ConnectionValue = "True" };
        var supportBridge = new FakeBridge { ConnectionValue = "True" };
        using (var manager = new ClientSessionManager(2, true))
        {
            var master = new ClientSession("Synthetic master", masterBridge);
            var supporter = new ClientSession("Synthetic supporter", supportBridge);
            manager.Add(master); manager.Add(supporter); Set(root, "clientSessions", manager);
            masterBridge.LoadMovie(null); supportBridge.LoadMovie(null);
            master.GameState.MapArea = "training-12345"; supporter.GameState.MapArea = "yulgar-12345";
            object slot = Activator.CreateInstance(slotType, true);
            Set(slot, "AccountId", "support-reference"); Set(slot, "Session", supporter); slots.SetValue(slot, 0);
            var state = typeof(Root).GetMethod("BuildLegionnaireState", Hidden);
            Check(state.Invoke(root, null).ToString().IndexOf("\"canSummon\": false", StringComparison.OrdinalIgnoreCase) >= 0,
                "Fixture should initially reproduce the disabled summon button.");
            var tick = typeof(Root).GetMethod("TickLegionnaire", Hidden);
            tick.Invoke(root, null);
            Check(master.GameState.IsLoggedIn && supporter.GameState.IsLoggedIn, "Coordinator did not reconcile live clients before its login guards.");
            Check(ReferenceEquals(typeof(Root).GetField("legionnaireMaster", Hidden).GetValue(root), master), "Coordinator could not discover an already connected active master.");
            Check(state.Invoke(root, null).ToString().IndexOf("\"canSummon\": true", StringComparison.OrdinalIgnoreCase) >= 0,
                "Connected master and supporter still left Summon disabled.");
            typeof(Root).GetMethod("RequestLegionnaireSummon", Hidden).Invoke(root, null);
            tick.Invoke(root, null);
            Check(supportBridge.Calls.Contains("Join:training-12345,Enter,Spawn"), "Summoning did not move the recovered supporter to the master.");
            Check(!masterBridge.Calls.Any(call => call.StartsWith("Join:") || call.StartsWith("Connect:")), "Summoning sent an action to the master client.");
            Check(ReferenceEquals(manager.ActiveSession, master), "Summoning switched away from the master.");
            var controlled = typeof(Root).GetMethod("IsSupportControlled", Hidden);
            Check((bool)controlled.Invoke(root, new object[] { supporter }), "An enabled supporter was controllable.");
            Check(!root.ShowClientById(supporter.Id.ToString("D")), "A locked supporter could be activated through the native tab adapter.");
            bool locked = false;
            try { typeof(Root).GetMethod("RequireModernSession", Hidden).Invoke(root, new object[] { Newtonsoft.Json.Linq.JObject.Parse("{\"sessionId\":\"" + supporter.Id.ToString("D") + "\"}") }); }
            catch (TargetInvocationException exception) { locked = exception.InnerException.GetType().Name == "ModernUiActionException"; }
            Check(locked, "The native action boundary accepted a support-controlled client.");
            locked = false;
            try { typeof(Root).GetMethod("UseSavedAccount", Hidden).Invoke(root, new object[] { new AccountSummary { Id = "support-reference", Username = "synthetic-supporter" } }); }
            catch (TargetInvocationException exception) { locked = exception.InnerException.GetType().Name == "ModernUiActionException"
                && (string)exception.InnerException.GetType().GetProperty("Code").GetValue(exception.InnerException, null) == "ACCOUNTS_SUPPORT_CONTROLLED"; }
            Check(locked, "Use account bypassed the support control lock.");
            var enable = typeof(Root).GetMethod("SetSupportEnabled", Hidden);
            enable.Invoke(root, new object[] { slot, false });
            Check(!(bool)controlled.Invoke(root, new object[] { supporter }) && !supporter.IsDisposed && supporter.GameState.IsLoggedIn, "Pausing Support ended or locked its client.");
            supportBridge.Calls.Clear(); tick.Invoke(root, null);
            Check(supportBridge.Calls.Count == 0 && (string)slotType.GetField("Status", Hidden).GetValue(slot) == "PAUSED", "Paused Support still sent game actions.");
            manager.SetActive(supporter);
            enable.Invoke(root, new object[] { slot, true });
            Check(ReferenceEquals(manager.ActiveSession, master) && (bool)controlled.Invoke(root, new object[] { supporter }), "Resuming did not return to the master and lock the supporter.");
            tick.Invoke(root, null);
            Check(supportBridge.Calls.Contains("Join:training-12345,Enter,Spawn"), "Support did not resume its outstanding summon after manual control.");
        }
    }
    private static void TestAccountLocationAndRestart()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slotType = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Array slots = Array.CreateInstance(slotType, 4); Set(root, "legionnaireSlots", slots);
        var workspaceField = typeof(Root).GetField("clientWorkspaces", Hidden);
        var workspaces = (System.Collections.IDictionary)Activator.CreateInstance(workspaceField.FieldType);
        workspaceField.SetValue(root, workspaces);
        Type workspaceType = typeof(Root).GetNestedType("ClientWorkspaceState", BindingFlags.NonPublic);
        var locationField = typeof(Root).GetField("accountLocations", Hidden);
        locationField.SetValue(root, Activator.CreateInstance(locationField.FieldType));
        var masterBridge = new FakeBridge { ConnectionValue = "True" };
        var supportBridge = new FakeBridge { ConnectionValue = "True", LoginReady = true };
        using (var manager = new ClientSessionManager(2))
        {
            var master = new ClientSession("Synthetic master", masterBridge);
            var supporter = new ClientSession("Synthetic supporter", supportBridge);
            manager.Add(master); manager.Add(supporter); Set(root, "clientSessions", manager);
            masterBridge.LoadMovie(null); supportBridge.LoadMovie(null);
            master.AssignAccount("master-reference", "synthetic-master"); supporter.AssignAccount("support-reference", "synthetic-supporter");
            master.GameState.IsLoggedIn = supporter.GameState.IsLoggedIn = true;
            master.GameState.MapArea = "training-12345"; supporter.GameState.MapArea = "yulgar-54321";
            supporter.GameState.Servers = new List<Server> { new Server { Name = "Synthetic" } };
            object slot = Activator.CreateInstance(slotType, true); Set(slot, "Session", supporter); slots.SetValue(slot, 0);
            object workspace = Activator.CreateInstance(workspaceType, true);
            workspaceType.GetField("Session").SetValue(workspace, supporter); workspaces.Add(supporter, workspace);
            var account = new AccountSummary { Id = "support-reference", Username = "synthetic-supporter" };
            Check((bool)typeof(Root).GetMethod("HasOtherAccountsMaster", Hidden).Invoke(root, new object[] { account }), "An existing master allowed another Use account.");
            master.GameState.IsLoggedIn = false;
            Check(!(bool)typeof(Root).GetMethod("HasOtherAccountsMaster", Hidden).Invoke(root, new object[] { account }), "A previous offline master reservation blocked a new account choice.");
            var runtime = (Newtonsoft.Json.Linq.JArray)typeof(Root).GetMethod("BuildAccountsRuntime", Hidden).Invoke(root, null);
            Check((bool)runtime[0]["loggedIn"], "Accounts did not recover a connected master while Support was off.");
            Check((string)runtime[0]["server"] == "Synthetic" && (string)runtime[0]["map"] == "training" && (string)runtime[0]["room"] == "12345", "Master location was not published.");
            Check((string)runtime[1]["map"] == "yulgar" && (string)runtime[1]["room"] == "54321", "Supporter location was read from the master.");
            typeof(Root).GetMethod("RestartAccountSession", Hidden).Invoke(root, new object[] { supporter,
                new AccountCredentials { Id = account.Id, Username = account.Username, Password = "synthetic-test-password" } });
            Check(supportBridge.Calls.Contains("Logout:") && !masterBridge.Calls.Contains("Logout:"), "Restart logged out the wrong session.");
            Check(ReferenceEquals(manager.ActiveSession, master), "Restart activated a background supporter.");
            var timer = (System.Windows.Forms.Timer)workspaceType.GetField("CredentialFillTimer").GetValue(workspace);
            var timerTick = typeof(System.Windows.Forms.Timer).GetMethod("OnTick", BindingFlags.NonPublic | BindingFlags.Instance);
            timerTick.Invoke(timer, new object[] { EventArgs.Empty });
            Check(supportBridge.Calls.Contains("OnLoginExecute:"), "Restart did not submit saved credentials through its own bridge.");
            Check(workspaceType.GetField("PendingCredentials").GetValue(workspace) == null, "Restart retained credentials after login submission.");
            supportBridge.LoginReady = false;
            timerTick.Invoke(timer, new object[] { EventArgs.Empty });
            Check(supportBridge.Calls.Contains("Connect:Synthetic"), "Restart did not reconnect to the previous server.");
            supportBridge.ConnectionValue = "True";
            timerTick.Invoke(timer, new object[] { EventArgs.Empty });
            Check(!(bool)workspaceType.GetField("AccountRestarting").GetValue(workspace) && workspaceType.GetField("CredentialFillTimer").GetValue(workspace) == null, "Restart did not stop its timer after reconnecting.");
            supportBridge.LoginReady = true;
            typeof(Root).GetMethod("RestartAccountSession", Hidden).Invoke(root, new object[] { supporter,
                new AccountCredentials { Id = account.Id, Username = account.Username, Password = "synthetic-test-password" } });
            timer = (System.Windows.Forms.Timer)workspaceType.GetField("CredentialFillTimer").GetValue(workspace);
            supportBridge.ConnectionValue = "True"; supportBridge.Calls.Clear();
            timerTick.Invoke(timer, new object[] { EventArgs.Empty });
            Check((bool)workspaceType.GetField("AccountRestarting").GetValue(workspace) && !supportBridge.Calls.Contains("OnLoginExecute:"), "Restart accepted the old connection before logout completed.");
            typeof(Root).GetMethod("StopCredentialFill", Hidden, null, new[] { typeof(ClientSession), typeof(bool) }, null).Invoke(root, new object[] { supporter, true });
            Check(master.GameState.IsLoggedIn && ClientSessionContext.Current == null, "Restart leaked its session scope or logged out the master.");
        }
    }
    private static void TestTravelRecoveryAndIndividualSummon()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slotType = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Array slots = Array.CreateInstance(slotType, 4); Set(root, "legionnaireSlots", slots);
        var masterBridge = new FakeBridge(); var supportBridge = new FakeBridge(); var secondBridge = new FakeBridge();
        using (var manager = new ClientSessionManager(5))
        {
            var master = new ClientSession("Synthetic master", masterBridge);
            var supporter = new ClientSession("Synthetic supporter", supportBridge);
            var second = new ClientSession("Synthetic second", secondBridge);
            manager.Add(master); manager.Add(supporter); manager.Add(second); Set(root, "clientSessions", manager);
            masterBridge.LoadMovie(null); supportBridge.LoadMovie(null); secondBridge.LoadMovie(null);
            master.GameState.IsLoggedIn = supporter.GameState.IsLoggedIn = second.GameState.IsLoggedIn = true;
            master.GameState.Username = "synthetic-master";
            Set(root, "legionnaireMaster", master); Set(root, "legionnaireMasterServer", "Synthetic");
            Set(root, "legionnaireMasterRoom", "expected-room"); Set(root, "legionnaireEnabled", true);
            Set(root, "legionnaireFreshJoinRetries", true); Set(root, "legionnaireRoom", 12345);
            object slot = Activator.CreateInstance(slotType, true), other = Activator.CreateInstance(slotType, true);
            Set(slot, "Session", supporter); Set(slot, "AccountId", "synthetic-one"); slots.SetValue(slot, 0);
            Set(other, "Session", second); Set(other, "AccountId", "synthetic-two"); slots.SetValue(other, 1);
            typeof(Root).GetMethod("SummonLegionnaireAccount", Hidden).Invoke(root, new object[] { "synthetic-one" });
            Check((bool)slotType.GetField("Summoned", Hidden).GetValue(slot) && !(bool)slotType.GetField("Summoned", Hidden).GetValue(other), "Individual summon selected other supporters.");
            var tick = typeof(Root).GetMethod("TickLegionnaireSlot", Hidden);
            Action step = () => tick.Invoke(root, new object[] { slot, "training-99999", "Arena", "Spawn", "17" });
            supporter.GameState.MapArea = "training-99999"; supportBridge.Cell = "Arena"; supportBridge.RoomId = "other-room";
            step(); Check(!supportBridge.Calls.Any(call => call.StartsWith("UseSupportSkills:")), "Support attacked in a different room with the same map name.");
            Set(slot, "NextMove", DateTime.MinValue); step();
            Check(supportBridge.Calls.Contains("Join:yulgar-12345,Enter,Spawn"), "Failed travel did not reset through Yulgar.");
            supporter.GameState.MapArea = "yulgar-12345"; step();
            Check(supportBridge.Calls.Contains("GoTo:synthetic-master"), "Confirmed Yulgar reset did not goto the master.");
            Set(slot, "NextMove", DateTime.MinValue); step();
            Check(supportBridge.Calls.Contains("Join:yulgar-12346,Enter,Spawn"), "A failed goto repeated the same Yulgar room without a fresh join.");
            supporter.GameState.MapArea = "yulgar-12346"; step();
            supporter.GameState.MapArea = "training-99999"; supportBridge.RoomId = "expected-room"; supportBridge.Cell = "Enter";
            supportBridge.Calls.Clear(); step();
            Check(supportBridge.Calls.Contains("Jump:Arena,Spawn") && !supportBridge.Calls.Any(call => call.StartsWith("Join:") || call.StartsWith("UseSupportSkills:")), "GoTo arrival at Enter restarted travel instead of jumping to the master cell.");
            supportBridge.Cell = "Arena"; step();
            supportBridge.Calls.Clear(); step();
            Check(!supportBridge.Calls.Any(call => call.StartsWith("Join:") || call.StartsWith("GoTo:")) && supportBridge.Calls.Any(call => call.StartsWith("UseSupportSkills:")), "Successful travel kept cycling instead of assisting.");
            supportBridge.MapReady = false; Set(slot, "LoadingSince", DateTime.UtcNow.AddSeconds(-46)); step();
            Check(slotType.GetField("Session", Hidden).GetValue(slot) == null && supporter.IsDisposed && !master.IsDisposed && !second.IsDisposed, "Loading recovery did not isolate the stuck supporter.");
            Check(ReferenceEquals(manager.ActiveSession, master), "Recovery changed the active master.");
            Set(slot, "Session", second); Set(slot, "RecoveryAttempts", 2); Set(slot, "RecoveryWindow", DateTime.UtcNow); Set(slot, "LoadingSince", DateTime.UtcNow.AddSeconds(-46));
            secondBridge.MapReady = false; step();
            Check((string)slotType.GetField("Status", Hidden).GetValue(slot) == "RECOVERY FAILED" && !second.IsDisposed, "Repeated loader failures bypassed the recovery limit.");
            Set(slot, "Enabled", false); secondBridge.Calls.Clear(); step();
            Check(!second.IsDisposed && secondBridge.Calls.Count == 0, "A paused supporter was polled or restarted by recovery.");
            Set(slot, "Enabled", true); Set(slot, "RecoveryAttempts", 0); Set(slot, "Status", "LOADING");
            var bootstrap = new ClientSession("Synthetic bootstrap", new FakeBridge()); manager.Add(bootstrap);
            Set(slot, "Session", bootstrap); Set(slot, "Started", DateTime.UtcNow.AddMinutes(-4)); step();
            Check(bootstrap.IsDisposed && (string)slotType.GetField("Status", Hidden).GetValue(slot) == "RECOVERING", "A stuck initial bootstrap was not recovered.");
            Set(root, "legionnaireEnabled", false); masterBridge.Calls.Clear(); secondBridge.Calls.Clear();
            typeof(Root).GetMethod("TickLegionnaire", Hidden).Invoke(root, null);
            Check(masterBridge.Calls.Count == 0 && secondBridge.Calls.Count == 0, "Disabled Support kept polling game connections.");
            Set(root, "legionnaireEnabled", true); Set(slot, "Enabled", true); Set(slot, "Status", "FOLLOWING");
            var blockedBridge = new FakeBridge { Cell = "Enter", RoomId = "expected-room" };
            var blocked = new ClientSession("Synthetic blocked cell", blockedBridge); manager.Add(blocked); blockedBridge.LoadMovie(null);
            blocked.GameState.IsLoggedIn = true; blocked.GameState.MapArea = "training-99999";
            Set(slot, "Session", blocked); Set(slot, "RecoveryAttempts", 0); Set(slot, "RecoveryWindow", DateTime.UtcNow);
            for (int i = 0; i < 20 && !blocked.IsDisposed; i++)
            {
                int phase = (int)slotType.GetField("TravelStage", Hidden).GetValue(slot);
                if (phase == 1) { blocked.GameState.MapArea = (string)slotType.GetField("ResetMap", Hidden).GetValue(slot); blockedBridge.RoomId = "reset-room"; }
                else if (phase == 2) { blocked.GameState.MapArea = "training-99999"; blockedBridge.RoomId = "expected-room"; }
                Set(slot, "NextMove", DateTime.MinValue); step();
            }
            Check(blocked.IsDisposed && (string)slotType.GetField("Status", Hidden).GetValue(slot) == "RECOVERING", "Repeated unreachable cells reset the retry budget forever.");
            Check(masterBridge.Calls.Count == 0 && ClientSessionContext.Current == null, "Support recovery leaked bridge/session actions to the master.");
        }
    }
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Instance;
    private static void TestPauseResumeAndLoadingPolicy()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slotType = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Type workspaceType = typeof(Root).GetNestedType("ClientWorkspaceState", BindingFlags.NonPublic);
        Array slots = Array.CreateInstance(slotType, 4); Set(root, "legionnaireSlots", slots);
        var field = typeof(Root).GetField("clientWorkspaces", Hidden);
        var workspaces = (System.Collections.IDictionary)Activator.CreateInstance(field.FieldType);
        field.SetValue(root, workspaces);
        Set(root, "desktopPreferences", new Grimoire.Utils.AppPreferenceSnapshot
        { ThrottleInactiveClients = true, InactiveClientFramesPerSecond = 1 });
        using (var manager = new ClientSessionManager(5))
        {
            var master = new ClientSession("Synthetic master", new FakeBridge());
            var bridge = new RenderingBridge();
            var supporter = new ClientSession("Synthetic pending supporter", bridge);
            manager.Add(master); manager.Add(supporter); Set(root, "clientSessions", manager);
            Set(root, "legionnaireMaster", master); Set(root, "legionnaireEnabled", true);
            object slot = Activator.CreateInstance(slotType, true); Set(slot, "Session", supporter); slots.SetValue(slot, 0);
            object workspace = Activator.CreateInstance(workspaceType, true);
            workspaceType.GetField("Session").SetValue(workspace, supporter);
            workspaceType.GetField("OpenRequested").SetValue(workspace, true); workspaces.Add(supporter, workspace);
            var toggle = typeof(Root).GetMethod("SetSupportEnabled", Hidden);
            toggle.Invoke(root, new object[] { slot, false });
            Check(!(bool)workspaceType.GetField("OpenRequested").GetValue(workspace), "Paused bootstrap could submit credentials after gameReady.");
            toggle.Invoke(root, new object[] { slot, true });
            Check(supporter.IsDisposed && slotType.GetField("Session", Hidden).GetValue(slot) == null,
                "Resuming a cancelled login did not schedule a fresh support login.");
            Check((int)slotType.GetField("RecoveryAttempts", Hidden).GetValue(slot) == 0,
                "Manual pause/resume exhausted the automatic failure budget.");

            var ready = new ClientSession("Synthetic login screen", bridge = new RenderingBridge()); manager.Add(ready);
            ready.MarkInitializing(); bridge.LoadMovie(null); Set(slot, "Session", ready);
            typeof(Root).GetMethod("ApplyClientFrameRatePolicy", Hidden).Invoke(root, new object[] { ready });
            Check(bridge.Rate > 1, "Support login inherited the inactive client's 1 FPS cap.");
            ready.GameState.IsLoggedIn = true;
            toggle.Invoke(root, new object[] { slot, false });
            Set(slot, "LoadingSince", DateTime.UtcNow.AddMinutes(-5));
            Set(slot, "NextConnect", DateTime.UtcNow.AddMinutes(5));
            toggle.Invoke(root, new object[] { slot, true });
            Check(!ready.IsDisposed && (DateTime)slotType.GetField("LoadingSince", Hidden).GetValue(slot) == DateTime.MinValue
                && (DateTime)slotType.GetField("NextConnect", Hidden).GetValue(slot) == DateTime.MinValue,
                "Resume reused a stale loader timeout or login cooldown.");

            var bot = new SyntheticBot { IsRunning = true };
            var botBridge = new FakeBridge { MapReady = false };
            var botSession = new ClientSession("Synthetic bot owner", botBridge, bot); manager.Add(botSession); botBridge.LoadMovie(null);
            botSession.GameState.IsLoggedIn = true; Set(slot, "Session", botSession);
            Set(slot, "LoadingSince", DateTime.UtcNow.AddMinutes(-5)); botBridge.Calls.Clear();
            typeof(Root).GetMethod("TickLegionnaireSlot", Hidden).Invoke(root, new object[] { slot, null, null, null, null });
            Check(!botSession.IsDisposed && (string)slotType.GetField("Status", Hidden).GetValue(slot) == "BOT RUNNING"
                && botBridge.Calls.Count == 0, "Support loading checks interfered with a running bot.");
            typeof(Root).GetMethod("PauseSupportActions", Hidden).Invoke(root, new object[] { slot });
            Check(botBridge.Calls.Count == 0, "Pausing Support cancelled actions owned by a running bot.");
            object paused = Activator.CreateInstance(slotType, true);
            Set(paused, "Session", ready); Set(paused, "Enabled", false); slots.SetValue(paused, 1);
            bridge.ConnectionReads = botBridge.ConnectionReads = 0;
            typeof(Root).GetMethod("TickLegionnaire", Hidden).Invoke(root, null);
            Check(bridge.ConnectionReads == 0 && botBridge.ConnectionReads == 0,
                "An enabled slot kept polling paused supporters or clients owned by a bot.");
        }
    }
    private static void TestSupportRenderingRestoration()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slotType = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Array slots = Array.CreateInstance(slotType, 4); Set(root, "legionnaireSlots", slots);
        var field = typeof(Root).GetField("clientWorkspaces", Hidden);
        var workspaces = (System.Collections.IDictionary)Activator.CreateInstance(field.FieldType);
        field.SetValue(root, workspaces);
        Type workspaceType = typeof(Root).GetNestedType("ClientWorkspaceState", BindingFlags.NonPublic);
        var policy = typeof(Root).GetMethod("UpdateSupportRenderingPolicy", Hidden);
        using (var manager = new ClientSessionManager(2))
        {
            var masterBridge = new FakeBridge();
            var supportBridge = new RenderingBridge();
            var master = new ClientSession("Synthetic master", masterBridge);
            var supporter = new ClientSession("Synthetic supporter", supportBridge);
            manager.Add(master); manager.Add(supporter); Set(root, "clientSessions", manager);
            supporter.MarkInitializing();
            masterBridge.LoadMovie(null); supportBridge.LoadMovie(null);
            master.GameState.IsLoggedIn = supporter.GameState.IsLoggedIn = true;
            supporter.GameState.MapArea = "training-12345";
            supporter.OptionState.UseCustomFrameRate = true;
            supporter.OptionState.DesiredFramesPerSecond = 60;
            Set(root, "legionnaireEnabled", true); Set(root, "legionnaireMaster", master);
            object slot = Activator.CreateInstance(slotType, true); Set(slot, "Session", supporter); slots.SetValue(slot, 0);
            object workspace = Activator.CreateInstance(workspaceType, true);
            workspaceType.GetField("Session").SetValue(workspace, supporter); workspaces.Add(supporter, workspace);
            policy.Invoke(root, new object[] { supporter });
            Check(!supportBridge.WorldVisible && !supportBridge.Animations && supportBridge.Rate == 15,
                "Support did not suppress world rendering, animations and FPS (ready=" + supporter.IsReady
                + ", loggedIn=" + supporter.GameState.IsLoggedIn + ", world=" + supportBridge.WorldVisible
                + ", animations=" + supportBridge.Animations + ", fps=" + supportBridge.Rate + ").");
            Check(!supporter.OptionState.LagKiller && !supporter.OptionState.DisableAnimations
                && supporter.OptionState.DesiredFramesPerSecond == 60, "Support overwrote saved rendering preferences.");
            Set(slot, "Status", "IDLE"); workspaceType.GetField("NextSupportRenderingCheck").SetValue(workspace, DateTime.MinValue);
            policy.Invoke(root, new object[] { supporter });
            Check(supportBridge.Rate == 5, "Idle supporter did not use the lighter frame cap.");
            supportBridge.MapReady = false; workspaceType.GetField("NextSupportRenderingCheck").SetValue(workspace, DateTime.MinValue);
            policy.Invoke(root, new object[] { supporter });
            Check(supportBridge.Rate == 15, "Map loading remained throttled at the idle frame cap.");
            supportBridge.MapReady = true;
            Set(slot, "Status", "SUPPORTING"); Set(slot, "CombatActive", true); workspaceType.GetField("NextSupportRenderingCheck").SetValue(workspace, DateTime.MinValue);
            policy.Invoke(root, new object[] { supporter });
            Check(supportBridge.Rate == 15, "Combat did not restore the responsive support frame cap.");
            int writes = supportBridge.VisualWrites;
            policy.Invoke(root, new object[] { supporter });
            Check(supportBridge.VisualWrites == writes, "Unchanged support state repeated visual writes.");
            supporter.GameState.MapArea = "training-54321";
            workspaceType.GetField("NextSupportRenderingCheck").SetValue(workspace, DateTime.MinValue);
            supportBridge.WorldVisible = supportBridge.Animations = true;
            policy.Invoke(root, new object[] { supporter });
            Check(!supportBridge.WorldVisible && !supportBridge.Animations, "Travel lost rendering suppression.");
            Set(slot, "Enabled", false);
            policy.Invoke(root, new object[] { supporter });
            Check(supportBridge.WorldVisible && supportBridge.Animations && supportBridge.Rate == 60,
                "Pausing Support did not restore the original visuals and custom FPS.");
            supportBridge.WorldVisible = false; // Respect a pre-existing manual lag-killer setting.
            Set(slot, "Enabled", true);
            policy.Invoke(root, new object[] { supporter });
            Set(root, "legionnaireEnabled", false);
            policy.Invoke(root, new object[] { supporter });
            Check(!supportBridge.WorldVisible && supportBridge.Animations && supportBridge.Rate == 60,
                "Global Support shutdown lost the account's original lag-killer setting.");
            Check(masterBridge.Calls.Count == 0 && ReferenceEquals(manager.ActiveSession, master)
                && ClientSessionContext.Current == null, "Support rendering affected the master or leaked session state.");
        }
    }
    private static void TestStablePreviewOrder()
    {
        using (var panel = new System.Windows.Forms.Panel())
        using (var shell = new System.Windows.Forms.Panel())
        using (var first = new System.Windows.Forms.Panel())
        using (var second = new System.Windows.Forms.Panel())
        {
            panel.Controls.Add(shell); panel.Controls.Add(first); panel.Controls.Add(second);
            var order = typeof(Root).GetMethod("ApplyModernSurfaceOrder", BindingFlags.NonPublic | BindingFlags.Static);
            var surfaces = new System.Windows.Forms.Control[] { first, second, shell };
            order.Invoke(null, new object[] { panel.Controls, surfaces });
            Check(panel.Controls.GetChildIndex(first) == 0 && panel.Controls.GetChildIndex(second) == 1,
                "Character previews were not layered above the shell.");
            int layouts = 0; panel.Layout += delegate { layouts++; };
            for (int i = 0; i < 100; i++) order.Invoke(null, new object[] { panel.Controls, surfaces });
            Check(layouts == 0, "Unchanged preview updates repeatedly reordered native windows.");
            order.Invoke(null, new object[] { panel.Controls, new System.Windows.Forms.Control[] { shell } });
            Check(panel.Controls.GetChildIndex(shell) == 0, "Leaving Accounts did not restore the shell.");
        }
    }
    private static void TestPendingLoginReplacement()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slots = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Set(root, "legionnaireSlots", Array.CreateInstance(slots, 4));
        var workspaces = typeof(Root).GetField("clientWorkspaces", Hidden);
        workspaces.SetValue(root, Activator.CreateInstance(workspaces.FieldType));
        using (var manager = new ClientSessionManager(2))
        {
            var bridge = new FakeBridge();
            var pending = new ClientSession("Synthetic pending login", bridge);
            var onlineBridge = new FakeBridge();
            var online = new ClientSession("Synthetic online client", onlineBridge);
            manager.Add(pending); manager.Add(online); Set(root, "clientSessions", manager);
            bridge.LoadMovie(null); onlineBridge.LoadMovie(null);
            pending.AssignAccount("pending-reference", "synthetic-pending");
            online.AssignAccount("online-reference", "synthetic-online"); online.GameState.IsLoggedIn = true;
            var clear = typeof(Root).GetMethod("ClearPendingAccountsLogins", Hidden);
            clear.Invoke(root, new object[] { online });
            Check(pending.IsAssignedToAccount("pending-reference", "synthetic-pending") && !bridge.Calls.Contains("Logout:"), "Opening another client cleared an unrelated pending login.");
            clear.Invoke(root, new object[] { null });
            Check(!pending.IsAssignedToAccount("pending-reference", "synthetic-pending") && bridge.Calls.Contains("Logout:"), "An unfinished login was not cleared for the new master choice.");
            Check(online.IsAssignedToAccount("online-reference", "synthetic-online") && !onlineBridge.Calls.Contains("Logout:"), "Clearing pending logins disturbed an online character.");
        }
    }
    private static void TestSingleClientAccountUseGuard()
    {
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        Type slots = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
        Set(root, "legionnaireSlots", Array.CreateInstance(slots, 4));
        Set(root, "desktopPreferences", new Grimoire.Utils.AppPreferenceSnapshot { EnableMultiClient = false });
        using (var manager = new ClientSessionManager(1))
        {
            var bridge = new FakeBridge { ConnectionValue = "True" };
            var current = new ClientSession("Synthetic current client", bridge);
            manager.Add(current); Set(root, "clientSessions", manager); bridge.LoadMovie(null);
            current.AssignAccount("current-reference", "synthetic-current"); current.GameState.IsLoggedIn = true;
            bool blocked = false;
            try { typeof(Root).GetMethod("UseSavedAccount", Hidden).Invoke(root, new object[] { new AccountSummary { Id = "other-reference", Username = "synthetic-other" } }); }
            catch (TargetInvocationException exception) { blocked = exception.InnerException.GetType().Name == "ModernUiActionException"
                && (string)exception.InnerException.GetType().GetProperty("Code").GetValue(exception.InnerException, null) == "ACCOUNTS_MASTER_IN_USE"; }
            Check(blocked && manager.Sessions.Count == 1 && !bridge.Calls.Contains("Logout:"), "Single-client mode changed an online account or allowed another client.");
        }
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try { TestPauseResumeAndLoadingPolicy(); TestTravelRecoveryAndIndividualSummon(); TestSupportRenderingRestoration(); TestStablePreviewOrder(); TestPersistence(args[0]); TestPreviewInputs(); TestAssignBeforeMasterLogin(); TestUnifiedAccountsRoles(); TestMissedLoginNotification(); TestSummonAfterMissedLogin(); TestAccountLocationAndRestart(); TestPendingLoginReplacement(); TestSingleClientAccountUseGuard(); Run(); Console.WriteLine("PASS: support pause/resume, loading policy, rendering restoration, stable previews, settings, account roles, travel, exact support targets and session isolation."); return 0; }
        catch (Exception exception) { Console.Error.WriteLine(exception); return 1; }
    }
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); }
    private static void Set(object target, string name, object value) { target.GetType().GetField(name, Hidden).SetValue(target, value); }
    private static void Run()
    {
        // No native controls, credentials, vault, network, or running application are used.
        var root = (Root)FormatterServices.GetUninitializedObject(typeof(Root));
        var masterBridge = new FakeBridge(); var supportBridge = new FakeBridge();
        using (var manager = new ClientSessionManager(5, true))
        {
            var master = new ClientSession("Synthetic master", masterBridge);
            var supporter = new ClientSession("Synthetic supporter", supportBridge);
            manager.Add(master); manager.Add(supporter);
            masterBridge.LoadMovie(null); supportBridge.LoadMovie(null);
            master.GameState.IsLoggedIn = supporter.GameState.IsLoggedIn = true;
            master.GameState.CurrentServer = supporter.GameState.CurrentServer = new Server { Name = "Synthetic" };
            Set(root, "legionnaireMaster", master); Set(root, "legionnaireMasterServer", "Synthetic"); Set(root, "legionnaireEnabled", true);
            Set(root, "legionnaireSupportType", "requested"); Set(root, "legionnaireRoom", 12345);
            Type slotType = typeof(Root).GetNestedType("LegionnaireSlot", BindingFlags.NonPublic);
            object slot = Activator.CreateInstance(slotType, true);
            object dormant = Activator.CreateInstance(slotType, true);
            Set(dormant, "Enabled", false);
            var tickDormant = typeof(Root).GetMethod("TickLegionnaireSlot", Hidden);
            tickDormant.Invoke(root, new object[] { dormant, null, null, null, null });
            Check((string)slotType.GetField("Status", Hidden).GetValue(dormant) == "DISABLED", "Disabled saved slot attempted startup.");
            Set(dormant, "Enabled", true); Set(root, "legionnaireMaster", null);
            tickDormant.Invoke(root, new object[] { dormant, null, null, null, null });
            Check((string)slotType.GetField("Status", Hidden).GetValue(dormant) == "WAITING FOR MASTER", "Saved slot started before master login.");
            Set(root, "legionnaireMaster", master);
            Set(slot, "Session", supporter);
            MethodInfo tick = typeof(Root).GetMethod("TickLegionnaireSlot", Hidden);
            Action step = () => tick.Invoke(root, new object[] { slot, "training-12345", "Arena", "Spawn", "17" });
            Func<string> status = () => (string)slotType.GetField("Status", Hidden).GetValue(slot);
            supporter.GameState.MapArea = "battleon-1";
            step(); Check(status() == "RETURNING", "Requested mode did not park at Yulgar.");
            Check(supportBridge.Calls.Contains("Join:yulgar-12345,Enter,Spawn"), "Yulgar destination was wrong.");
            int moves = supportBridge.Calls.Count(call => call.StartsWith("Join:"));
            step(); Check(supportBridge.Calls.Count(call => call.StartsWith("Join:")) == moves, "Repeated a join before the cooldown.");
            supporter.GameState.MapArea = "yulgar-12345"; step(); Check(status() == "IDLE", "Idle was not confirmed from live location.");
            Set(slot, "Summoned", true); Set(slot, "NextMove", DateTime.MinValue); step();
            Check(status() == "FOLLOWING", "Summon did not follow the master.");
            supporter.GameState.MapArea = "training-12345"; supportBridge.Cell = "Arena"; step();
            Check(status() == "SUPPORTING" && supportBridge.Calls.Contains("AttackSupportTarget:17") && supportBridge.Calls.Contains("UseSupportSkills:0"), "Support did not assist the master's exact target instance.");
            supportBridge.Calls.Clear();
            tick.Invoke(root, new object[] { slot, "training-12345", "Arena", "Spawn", "18" });
            Check(supportBridge.Calls.Contains("AttackSupportTarget:18"), "Support did not switch to the master's new target.");
            supportBridge.TargetAvailable = false; supportBridge.Calls.Clear(); step();
            Check(supportBridge.Calls.Contains("CancelTarget:") && !supportBridge.Calls.Any(call => call.StartsWith("UseSupportSkills:")), "Missing master target left support attacking another monster.");
            supportBridge.TargetAvailable = true; step(); supportBridge.Calls.Clear();
            Set(slot, "NextMove", DateTime.UtcNow.AddSeconds(10));
            tick.Invoke(root, new object[] { slot, "training-54321", "Arena", "Spawn", "18" });
            Check(supportBridge.Calls.Contains("Join:training-54321,Arena,Spawn"), "A new destination retained the previous room's travel cooldown.");
            supportBridge.Calls.Clear();
            tick.Invoke(root, new object[] { slot, "training-12345", "Arena", "Spawn", null });
            Check(supportBridge.Calls.Contains("CancelTarget:") && !supportBridge.Calls.Any(call => call.StartsWith("AttackSupportTarget:")), "Support kept attacking after the master stopped.");
            Check(!supporter.GameState.ShouldUseSkill, "Support changed the GBot skill configuration.");
            supportBridge.State = 0; supportBridge.Calls.Clear(); step();
            Check(status() == "DEAD" && !supportBridge.Calls.Any(call => call.StartsWith("Join:") || call.StartsWith("UseSupportSkills:")), "Dead character received actions.");
            supportBridge.State = 1; Set(slot, "Enabled", false); Set(slot, "NextMove", DateTime.MinValue); supportBridge.Calls.Clear(); step();
            Check(status() == "PAUSED" && supportBridge.Calls.Count == 0, "Disabled Support interfered with manual control.");
            supporter.GameState.MapArea = "yulgar-12345"; step(); Check(status() == "PAUSED", "Paused state was not reported.");
            Set(slot, "Enabled", true); Set(root, "legionnaireSupportType", "follow");
            tick.Invoke(root, new object[] { slot, null, null, null, null });
            Check(status() == "WAITING FOR MASTER", "Missing master did not pause support.");
            supporter.GameState.IsLoggedIn = false; step(); Check(status() == "OFFLINE", "Disconnected supporter was not offline.");
            object loginSlot = Activator.CreateInstance(slotType, true); Set(loginSlot, "Session", supporter);
            supporter.GameState.Servers = new List<Server> { new Server { Name = "Other" }, new Server { Name = "Synthetic" } };
            supportBridge.Calls.Clear();
            tick.Invoke(root, new object[] { loginSlot, null, null, null, null });
            Check(supportBridge.Calls.Contains("Connect:Synthetic") && !supportBridge.Calls.Contains("Connect:Other"), "Login did not choose the master's exact server.");
            supporter.GameState.Servers.Clear(); Set(loginSlot, "NextConnect", DateTime.MinValue); supportBridge.Calls.Clear();
            tick.Invoke(root, new object[] { loginSlot, null, null, null, null });
            Check(!supportBridge.Calls.Any(call => call.StartsWith("Connect:")), "Login fell back to a different server.");
            Check(ReferenceEquals(manager.ActiveSession, master), "Background work switched the active client.");
            Check(masterBridge.Calls.Count == 0, "A background action reached the master bridge.");
            Check(ClientSessionContext.Current == null, "Session context escaped a support tick.");
        }
    }
    private sealed class SyntheticBot : Grimoire.Botting.IBotEngine
    {
        public bool IsRunning { get; set; }
        public int Index { get; set; }
        public int CurrentConfiguration { get; set; }
        public Grimoire.Botting.Configuration Configuration { get; set; }
        public event Action<bool> IsRunningChanged;
        public event Action<int> IndexChanged;
        public event Action<Grimoire.Botting.Configuration> ConfigurationChanged;
        public bool IsVar(string value) { return false; }
        public string GetVar(string value) { return null; }
        public string Value(string value) { return value; }
        public void Start(Grimoire.Botting.Configuration configuration) { }
        public void Resume(Grimoire.Botting.Configuration configuration) { }
        public void Stop() { IsRunning = false; }
        public void Pause() { }
    }
    private class FakeBridge : IFlashBridge
    {
        internal readonly List<string> Calls = new List<string>();
        internal string Cell = "Enter"; internal int State = 1; internal string ConnectionValue;
        internal int ConnectionReads;
        internal bool LoginReady;
        internal bool TargetAvailable = true, MapReady = true;
        internal string RoomId = "synthetic-room";
        public GameEngineKind Engine { get { return GameEngineKind.FlashActiveX; } }
        public AxShockwaveFlash Control { get { return null; } }
        public System.Windows.Forms.Control HostControl { get { return null; } }
        public event Action<int> SwfLoadProgress;
        public event FlashBridgeCallHandler FlashCall;
        public event FlashBridgeErrorHandler FlashError;
        public virtual void LoadMovie(byte[] bytes) { if (SwfLoadProgress != null) SwfLoadProgress(100); }
        public virtual T Call<T>(string name, params object[] args)
        {
            if (name == "IsLoggedIn") ConnectionReads++;
            if (name == "UseSupportSkills") { Calls.Add(name + ":" + Convert.ToString(args[0])); return (T)(object)2; }
            if (name == "RoomId") return (T)(object)RoomId;
            if (name == "MapLoadComplete") return (T)(object)MapReady;
            if (name == "AttackSupportTarget") { Calls.Add(name + ":" + Convert.ToString(args[0])); return (T)(object)TargetAvailable; }
            if (name == "Logout") ConnectionValue = "False";
            object value = name == "IsLoggedIn" ? (object)ConnectionValue : name == "LoginLabel" ? (object)LoginReady : (name == "MapLoadComplete" || name == "ServerLabel" || name == "AreServersLoaded") ? (object)true : name == "State" ? State : name == "Cell" ? (object)Cell : name == "Pad" ? "Spawn" : name == "GetServerName" ? "Synthetic" : null;
            if (value == null) { Calls.Add(name + ":" + string.Join(",", args.Select(arg => Convert.ToString(arg)))); return default(T); }
            return (T)value;
        }
        public object Call(string name, Type type, params object[] args) { return Call<object>(name, args); }
        public T CallWithStringArguments<T>(string name, params string[] args) { return Call<T>(name, args); }
        public string CallString(string name, params object[] args) { return Call<string>(name, args); }
        public string CallGameFunction(string path, params object[] args) { return null; }
        public string GetGameObject(string path) { return null; }
        public string GetGameObjectStatic(string path) { return null; }
        public virtual T GetGameObject<T>(string path, T value = default(T)) { return value; }
        public void SetGameObject(string path, object value) { }
        public void Dispose() { FlashCall = null; FlashError = null; }
    }

    private sealed class RenderingBridge : FakeBridge, IGameReadyBridge
    {
        internal bool WorldVisible = true, Animations = true;
        internal int Rate = 60, VisualWrites;
        public bool IsGameReady { get; private set; }
        public event Action<GameBridgeStatus> GameReady;
        private string Status() { return "{\"protocol\":1,\"ready\":true,\"ruffle\":false,\"byteLoaded\":false,\"frameRate\":" + Rate + ",\"assetBase\":\"https://game.aq.com/game/gamefiles/\"}"; }
        public override void LoadMovie(byte[] bytes)
        {
            base.LoadMovie(bytes);
            object[] args = { Status(), null };
            typeof(GameBridgeStatus).GetMethod("TryParse", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, args);
            IsGameReady = true;
            if (GameReady != null) GameReady((GameBridgeStatus)args[1]);
        }
        public override T Call<T>(string name, params object[] args)
        {
            if (name == "SetFrameRate") { Rate = Convert.ToInt32(args[0]); return (T)(object)Status(); }
            if (name == "ApplyHotOption")
            {
                string option = (string)args[0]; bool value = (bool)args[1]; VisualWrites++;
                if (option == "worldVisible" || option == "supportWorldVisible") WorldVisible = value; else Animations = !value;
                return (T)(object)new Newtonsoft.Json.Linq.JObject(
                    new Newtonsoft.Json.Linq.JProperty("protocol", 1), new Newtonsoft.Json.Linq.JProperty("applied", true),
                    new Newtonsoft.Json.Linq.JProperty("option", option), new Newtonsoft.Json.Linq.JProperty("value", value),
                    new Newtonsoft.Json.Linq.JProperty("changed", true)).ToString();
            }
            return base.Call<T>(name, args);
        }
        public override T GetGameObject<T>(string path, T fallback = default(T))
        {
            if (path == "world.visible") return (T)(object)WorldVisible;
            if (path == "world.showAnimations") return (T)(object)Animations;
            return fallback;
        }
    }
}
