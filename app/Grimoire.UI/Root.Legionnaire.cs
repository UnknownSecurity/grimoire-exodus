using Grimoire.Clients;
using Grimoire.Game;
using Grimoire.UI.Modern;
using Grimoire.Tools;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Windows.Forms;

namespace Grimoire.UI
{
    public partial class Root
    {
        private sealed class LegionnaireSlot
        {
            internal string AccountId;
            internal ClientSession Session;
            internal bool Enabled = true, Summoned, LoggedIn, Parked;
            internal string Status = "LOGGING IN";
            internal DateTime Started = DateTime.UtcNow, NextMove, NextConnect;
            internal int Skill;
        }

        private readonly LegionnaireSlot[] legionnaireSlots = new LegionnaireSlot[4];
        private ClientSession legionnaireMaster;
        private string legionnaireMasterServer;
        private Timer legionnaireTimer;
        private bool legionnaireEnabled;
        private string legionnaireSupportType = "requested";
        private int legionnaireRoom = new Random().Next(10000, 99999);

        private void InitializeLegionnaire()
        {
            var settings = LegionnaireSettings.Load(AppPaths.LegionnaireSettingsFile);
            legionnaireEnabled = settings.Enabled && GetDesktopPreferences().EnableMultiClient;
            legionnaireRoom = settings.RoomId; legionnaireSupportType = settings.SupportType;
            for (int i = 0; i < 4; i++)
                if (settings.AccountIds[i] != null) legionnaireSlots[i] = new LegionnaireSlot
                { AccountId = settings.AccountIds[i], Enabled = settings.SlotEnabled[i], Status = "WAITING FOR MASTER" };
            EnsureLegionnaireTimer();
        }

        private void SaveLegionnaire()
        {
            var settings = new LegionnaireSettings { Enabled = legionnaireEnabled, RoomId = legionnaireRoom, SupportType = legionnaireSupportType };
            for (int i = 0; i < 4; i++) { settings.AccountIds[i] = legionnaireSlots[i]?.AccountId; settings.SlotEnabled[i] = legionnaireSlots[i]?.Enabled ?? true; }
            try { settings.Save(AppPaths.LegionnaireSettingsFile); }
            catch { throw new ModernUiActionException("LEGIONNAIRE_SAVE_FAILED", "Account support settings could not be saved. Check access to application data and try again.", true); }
        }

        private void EnsureLegionnaireTimer()
        {
            if (legionnaireTimer == null)
            {
                legionnaireTimer = new Timer { Interval = 1000 };
                legionnaireTimer.Tick += delegate { TickLegionnaire(); };
            }
            if (legionnaireSlots.Any(slot => slot != null)) legionnaireTimer.Start();
        }

        private void StartLegionnaireSession(LegionnaireSlot slot)
        {
            var account = AccountVault.GetAccounts().FirstOrDefault(item => item.Id == slot.AccountId);
            if (account == null) { slot.Status = "ACCOUNT REMOVED"; return; }
            if (clientSessions.Sessions.Any(candidate => candidate.IsAssignedToAccount(account.Id, account.Username)))
            { slot.Status = "ACCOUNT IN USE"; return; }
            var credentials = AccountVault.GetCredentials(account.Id);
            int previousLimit = clientSessions.MaximumSessions;
            ClientSession session = null;
            try
            {
                clientSessions.SetMaximumSessions(Math.Max(previousLimit, DefaultMaximumDesktopClients));
                session = CreateClientSession(GetNextClientDisplayName(), false);
                slot.Session = session; slot.Started = DateTime.UtcNow; slot.LoggedIn = false;
                InitializeClientProxy(session); StartClientProxy(session);
                session.AssignAccount(credentials.Id, credentials.Username);
                var workspace = clientWorkspaces[session];
                workspace.TabButton.Visible = true; workspace.PendingCredentials = credentials;
                workspace.OpenRequested = true; workspace.ShowWhileLoading = false;
                if (session.IsReady) CompleteGameOpen(workspace);
                UpdateClientSurfaceVisibility();
                RefreshSupportTabAccess();
            }
            catch
            {
                slot.Session = null; slot.Status = "ERROR";
                if (session != null && clientSessions.Sessions.Contains(session)) clientSessions.Remove(session);
                throw new InvalidOperationException("Could not create the background character. Try again.");
            }
            finally { clientSessions.SetMaximumSessions(previousLimit); }
        }

        private void AssignLegionnaireAccount(int index, AccountSummary account)
        {
            if (index < 0 || index >= legionnaireSlots.Length)
                throw new ModernUiActionException("LEGIONNAIRE_INVALID_SLOT", "Choose one of the four slots.");
            if (legionnaireSlots[index] != null)
                throw new ModernUiActionException("LEGIONNAIRE_SLOT_OCCUPIED", "Remove this character before replacing it.");
            if (account == null)
                throw new ModernUiActionException("LEGIONNAIRE_ACCOUNT_MISSING", "Choose a saved account from Accounts.");
            if (clientSessions == null)
                throw new ModernUiActionException("LEGIONNAIRE_CLIENT_NOT_READY", "The master client is still starting. Try again shortly.", true);
            if (clientSessions.Sessions.Any(candidate => candidate.IsAssignedToAccount(account.Id, account.Username))
                || legionnaireSlots.Any(item => item?.AccountId == account.Id))
                throw new ModernUiActionException("LEGIONNAIRE_ACCOUNT_IN_USE", "The master and accounts already in use cannot join the Legionnaire.");
            // Assignment and persistence work from Home before login. Only the timer
            // starts clients, after a logged-in master is available.
            if (legionnaireMaster == null || legionnaireMaster.IsDisposed)
            {
                var active = CaptureActiveSession();
                if (active?.GameState.IsLoggedIn == true && !IsLegionnaire(active)) legionnaireMaster = active;
            }
            legionnaireSlots[index] = new LegionnaireSlot { AccountId = account.Id,
                Status = legionnaireEnabled ? "WAITING FOR MASTER" : "DISABLED" };
        }

        private bool IsLegionnaire(ClientSession session) => session != null
            && legionnaireSlots.Any(slot => ReferenceEquals(slot?.Session, session));

        private bool IsSupportControlled(ClientSession session) => session != null && legionnaireEnabled
            && legionnaireSlots.Any(slot => slot?.Enabled == true && ReferenceEquals(slot.Session, session));

        private const int SupportFramesPerSecond = 15;

        private bool IsSupportRenderingSuppressed(ClientSession session) => session != null
            && IsSupportControlled(session) && clientWorkspaces != null
            && clientWorkspaces.TryGetValue(session, out ClientWorkspaceState workspace)
            && workspace.SupportRenderingSuppressed;

        private static bool WriteSupportVisualOption(ClientSession session, string option, bool value)
        {
            try
            {
                string response = session.FlashBridge.Call<string>("ApplyHotOption", option, value);
                if (string.IsNullOrEmpty(response) || response.Length > 512) return false;
                var result = JObject.Parse(response);
                return result.Value<int?>("protocol") == 1 && result.Value<bool?>("applied") == true
                    && result.Value<string>("option") == option && result["value"]?.Type == JTokenType.Boolean
                    && result.Value<bool>("value") == value;
            }
            catch { return false; } // Retry without surfacing private game/bridge data.
        }

        private void UpdateSupportRenderingPolicy(ClientSession session)
        {
            if (session == null || session.IsDisposed || clientWorkspaces == null
                || !clientWorkspaces.TryGetValue(session, out ClientWorkspaceState workspace)) return;
            bool suppress = IsSupportControlled(session) && session.BotEngine?.IsRunning != true;
            if (!session.IsReady || !session.GameState.IsLoggedIn || IsAccountRestarting(session))
            {
                // Reapply once the next login/map is ready; retain restoration
                // state if Support was paused while the client was disconnected.
                workspace.SupportRenderingMap = null;
                workspace.SupportVisualsApplied = false;
                return;
            }
            if (!suppress && !workspace.SupportRenderingSuppressed) return;
            if (suppress && DateTime.UtcNow < workspace.NextSupportRenderingCheck) return;
            workspace.NextSupportRenderingCheck = DateTime.UtcNow.AddSeconds(1);
            using (ClientSessionContext.Push(session))
            {
                if (World.IsMapLoading) { workspace.SupportRenderingMap = null; workspace.SupportVisualsApplied = false; return; }
                if (suppress)
                {
                    if (!workspace.SupportRenderingSuppressed)
                    {
                        bool? worldVisible = Flash.Instance.GetGameObject<bool?>("world.visible");
                        bool? animations = Flash.Instance.GetGameObject<bool?>("world.showAnimations");
                        if (!worldVisible.HasValue || !animations.HasValue) return;
                        workspace.SupportRestoreWorldVisible = worldVisible.Value;
                        workspace.SupportRestoreAnimations = animations.Value;
                        double rate = session.OptionState.EffectiveFramesPerSecond ?? session.BootstrapStatus?.FrameRate ?? 30;
                        workspace.SupportRestoreFrameRate = rate >= 1 && rate <= 1000 && Math.Abs(rate - Math.Round(rate)) < .01
                            ? (int?)Math.Round(rate) : null;
                        workspace.SupportRestoreRateManaged = session.OptionState.FrameRateManagedByPerformancePolicy;
                        workspace.SupportRenderingSuppressed = true;
                    }
                    if (!workspace.SupportVisualsApplied || workspace.SupportRenderingMap != session.GameState.MapArea)
                    {
                        bool hidden = WriteSupportVisualOption(session, "worldVisible", false);
                        bool quiet = WriteSupportVisualOption(session, "animations", true);
                        workspace.SupportVisualsApplied = hidden && quiet;
                        if (workspace.SupportVisualsApplied) workspace.SupportRenderingMap = session.GameState.MapArea;
                    }
                    if (workspace.SupportRestoreFrameRate.HasValue
                        && session.OptionState.LastAppliedFramesPerSecond != Math.Min(SupportFramesPerSecond, workspace.SupportRestoreFrameRate.Value))
                        session.TrySetFrameRate(Math.Min(SupportFramesPerSecond, workspace.SupportRestoreFrameRate.Value), true);
                }
                else
                {
                    workspace.SupportVisualsApplied = false;
                    workspace.NextSupportRenderingCheck = DateTime.MinValue;
                    bool visible = WriteSupportVisualOption(session, "worldVisible", workspace.SupportRestoreWorldVisible);
                    bool animations = WriteSupportVisualOption(session, "animations", !workspace.SupportRestoreAnimations);
                    bool rate = !workspace.SupportRestoreFrameRate.HasValue
                        || session.TrySetFrameRate(workspace.SupportRestoreFrameRate.Value, workspace.SupportRestoreRateManaged);
                    if (visible && animations && rate)
                    {
                        workspace.SupportRenderingSuppressed = false;
                        workspace.SupportRenderingMap = null;
                        workspace.SupportRestoreFrameRate = null;
                    }
                }
            }
        }

        private void ValidateSupportResume(LegionnaireSlot slot)
        {
            if (slot?.Session?.BotEngine?.IsRunning == true)
                throw new ModernUiActionException("ACCOUNTS_BOT_RUNNING", "Stop this account's bot before enabling Support.");
            if (slot?.Session != null && ReferenceEquals(slot.Session, CaptureActiveSession())
                && (legionnaireMaster == null || legionnaireMaster.IsDisposed || ReferenceEquals(legionnaireMaster, slot.Session)))
                throw new ModernUiActionException("ACCOUNTS_MASTER_REQUIRED", "Select a master client before resuming Support.");
        }

        private void PauseSupportActions(LegionnaireSlot slot)
        {
            if (slot?.Session == null || slot.Session.IsDisposed) return;
            if (clientWorkspaces != null) StopCredentialFill(slot.Session);
            if (slot.Session.IsReady && slot.Session.GameState.IsLoggedIn)
                using (ClientSessionContext.Push(slot.Session)) { Player.CancelAutoAttack(); Player.CancelTarget(); }
        }

        private void SetSupportEnabled(LegionnaireSlot slot, bool enabled)
        {
            if (enabled && legionnaireEnabled) ValidateSupportResume(slot);
            if (!enabled && slot.Enabled && legionnaireEnabled) PauseSupportActions(slot);
            if (slot.Session?.IsDisposed == true) slot.Session = null;
            slot.Enabled = enabled; slot.Parked = false; slot.NextMove = DateTime.MinValue;
            slot.Status = enabled && legionnaireEnabled ? "WAITING FOR MASTER" : slot.Session == null ? "DISABLED" : "PAUSED";
            RefreshSupportTabAccess();
        }

        private void RefreshSupportTabAccess()
        {
            var active = CaptureActiveSession();
            if (IsSupportControlled(active) && legionnaireMaster?.IsDisposed == false)
                clientSessions.SetActive(legionnaireMaster);
            if (clientWorkspaces != null)
                foreach (var workspace in clientWorkspaces.Values)
                {
                    UpdateSupportRenderingPolicy(workspace.Session);
                    if (workspace.TabButton != null) { workspace.TabButton.Visible = true; workspace.TabButton.Enabled = !IsSupportControlled(workspace.Session); }
                }
            if (clientStripPanel != null && IsHandleCreated) { UpdateClientSurfaceVisibility(); RefreshHomeState(); }
        }

        private JObject BuildLegionnaireState()
        {
            var slots = new JArray();
            for (int i = 0; i < legionnaireSlots.Length; i++)
            {
                LegionnaireSlot slot = legionnaireSlots[i];
                slots.Add(new JObject { ["index"] = i, ["accountId"] = slot?.AccountId,
                    ["enabled"] = slot?.Enabled ?? false, ["status"] = slot?.Status ?? "EMPTY",
                    ["previewStatus"] = legionnairePreviews.FirstOrDefault(preview => preview != null && preview.AccountId == slot?.AccountId)?.Status ?? "NOT LOADED" });
            }
            return new JObject { ["enabled"] = legionnaireEnabled, ["supportType"] = legionnaireSupportType,
                ["roomId"] = legionnaireRoom, ["master"] = legionnaireMaster?.IsDisposed == false ? legionnaireMaster.DisplayName : null,
                ["canSummon"] = legionnaireMaster?.IsDisposed == false && legionnaireMaster.IsReady && legionnaireMaster.GameState.IsLoggedIn && !IsAccountRestarting(legionnaireMaster)
                    && legionnaireSlots.Any(slot => slot?.Enabled == true && slot.Session?.IsDisposed == false && slot.Session.IsReady
                        && slot.Session.GameState.IsLoggedIn && slot.Status != "DEAD" && slot.Session.BotEngine?.IsRunning != true && !IsAccountRestarting(slot.Session)),
                ["hasCharacters"] = legionnaireSlots.Any(slot => slot != null), ["slots"] = slots };
        }

        private void RequestLegionnaireSummon()
        {
            if (legionnaireMaster == null || legionnaireMaster.IsDisposed || !legionnaireMaster.GameState.IsLoggedIn || IsAccountRestarting(legionnaireMaster))
                throw new ModernUiActionException("LEGIONNAIRE_MASTER_REQUIRED", "Log in on the master character before summoning.");
            foreach (var slot in legionnaireSlots.Where(slot => slot?.Enabled == true))
            { slot.Summoned = true; slot.Parked = false; }
        }

        private JToken InvokeLegionnaire(string method, JObject parameters)
        {
            if (method == "legionnaire.configure")
            {
                string support = parameters.Value<string>("supportType");
                int room = parameters.Value<int?>("roomId") ?? 0;
                if ((support != "follow" && support != "requested") || room < 1 || room > 999999)
                    throw new ModernUiActionException("LEGIONNAIRE_INVALID_SETTINGS", "Choose a support type and a room ID from 1 to 999999.");
                bool enable = parameters.Value<bool?>("enabled") ?? false;
                if (enable) foreach (var selected in legionnaireSlots.Where(slot => slot?.Enabled == true)) ValidateSupportResume(selected);
                if (enable && !legionnaireEnabled)
                {
                    if (parameters.Value<bool?>("confirmedMultiClient") != true)
                        throw new ModernUiActionException("ACCOUNTS_CONFIRM_SUPPORT", "Enabling Support also enables multi-client mode. Confirm this change first.");
                    var preferences = AppPreferences.Load();
                    if (!preferences.EnableMultiClient)
                    {
                        preferences.EnableMultiClient = true;
                        AppPreferences.Save(preferences);
                        ApplyPreferences();
                    }
                }
                if (!enable && legionnaireEnabled) foreach (var selected in legionnaireSlots.Where(slot => slot?.Enabled == true)) PauseSupportActions(selected);
                legionnaireSupportType = support;
                legionnaireRoom = room;
                legionnaireEnabled = enable;
                foreach (var slot in legionnaireSlots.Where(slot => slot != null)) { slot.Summoned = false; slot.Parked = false; if (slot.Session == null) slot.Status = legionnaireEnabled && slot.Enabled ? "WAITING FOR MASTER" : "DISABLED"; }
            }
            else if (method == "legionnaire.summon" || method == "legionnaire.recall")
            {
                if (method == "legionnaire.summon") RequestLegionnaireSummon();
                else
                {
                    foreach (var slot in legionnaireSlots.Where(slot => slot != null))
                    { slot.Summoned = false; slot.Parked = false; }
                    // Recall also changes Auto Follow to When Requested so the squad stays in Yulgar.
                    legionnaireSupportType = "requested";
                }
            }
            else if (method != "legionnaire.state")
            {
                int index = parameters.Value<int?>("index") ?? -1;
                if (index < 0 || index >= legionnaireSlots.Length) throw new ModernUiActionException("LEGIONNAIRE_INVALID_SLOT", "Choose one of the four slots.");
                var slot = legionnaireSlots[index];
                if (method == "legionnaire.add")
                {
                    AccountSummary account;
                    try { account = AccountVault.GetAccounts().FirstOrDefault(item => item.Id == parameters.Value<string>("accountId")); }
                    catch { throw new ModernUiActionException("LEGIONNAIRE_LOCKER_UNAVAILABLE", "Saved accounts could not be read. Reopen Accounts and try again.", true); }
                    AssignLegionnaireAccount(index, account);
                    EnsureLegionnaireTimer();
                }
                else if (method == "legionnaire.remove")
                {
                    if (slot != null && IsSupportControlled(slot.Session)) PauseSupportActions(slot);
                    legionnaireSlots[index] = null;
                    if (legionnaireSlots.All(item => item == null)) { legionnaireMaster = null; legionnaireTimer?.Stop(); }
                }
                else if (method == "legionnaire.toggle")
                {
                    if (slot == null) throw new ModernUiActionException("LEGIONNAIRE_SLOT_EMPTY", "Choose an occupied slot.");
                    SetSupportEnabled(slot, parameters.Value<bool?>("enabled") ?? false);
                }
                else throw new ArgumentException("Unknown Legionnaire action.");
            }
            if (method != "legionnaire.state") SaveLegionnaire();
            RefreshSupportTabAccess();
            modernShellHost?.RequestStatePublication();
            return BuildLegionnaireState();
        }

        private void TickLegionnaire()
        {
            if (IsDisposed || Disposing || shutdownInProgress) return;
            string map = null, cell = null, pad = null, target = null;
            // Poll only the active/master clients and the four assigned supporters.
            // Each read stays on the UI thread and inside its owning session.
            foreach (var session in new[] { CaptureActiveSession(), legionnaireMaster }
                .Concat(legionnaireSlots.Where(slot => slot?.Session != null).Select(slot => slot.Session))
                .Where(session => session != null).Distinct())
                session.TrySynchronizeConnectionState();
            legionnaireMasterServer = null;
            if (legionnaireMaster == null || legionnaireMaster.IsDisposed)
            {
                var active = CaptureActiveSession();
                if (active?.GameState.IsLoggedIn == true && !IsLegionnaire(active)) legionnaireMaster = active;
            }
            var master = legionnaireMaster;
            if (master != null && !master.IsDisposed && master.IsReady && master.GameState.IsLoggedIn && !IsAccountRestarting(master))
            {
                try
                {
                    using (ClientSessionContext.Push(master))
                    {
                        legionnaireMasterServer = World.ServerName();
                        if (!World.IsMapLoading)
                        {
                            map = master.GameState.MapArea;
                            cell = Player.Cell;
                            pad = Player.Pad;
                            target = Flash.Call<string>("GetSupportTarget");
                        }
                    }
                }
                catch { map = null; }
            }
            foreach (var slot in legionnaireSlots.Where(item => item != null).ToArray())
            {
                try { TickLegionnaireSlot(slot, map, cell, pad, target); }
                catch { slot.Status = "ERROR"; } // Never publish bridge errors containing account or packet data.
            }
            modernShellHost?.RequestStatePublication();
        }

        private void TickLegionnaireSlot(LegionnaireSlot slot, string masterMap, string cell, string pad, string target)
        {
            var session = slot.Session;
            if (session == null)
            {
                if (!slot.Enabled || !legionnaireEnabled) { slot.Status = "DISABLED"; return; }
                if (legionnaireMaster?.GameState.IsLoggedIn != true || legionnaireMaster.IsDisposed || IsAccountRestarting(legionnaireMaster)) { slot.Status = "WAITING FOR MASTER"; return; }
                if (slot.Status == "ERROR") return;
                StartLegionnaireSession(slot);
                return;
            }
            if (session.IsDisposed) { slot.Status = "OFFLINE"; return; }
            UpdateSupportRenderingPolicy(session);
            if (!legionnaireEnabled || !slot.Enabled) { slot.Status = "PAUSED"; return; }
            if (session.State == ClientSessionState.Faulted) { slot.Status = "ERROR"; return; }
            if (!session.IsReady) { slot.Status = DateTime.UtcNow - slot.Started > TimeSpan.FromMinutes(3) ? "ERROR" : "LOADING"; return; }
            if (clientWorkspaces != null && clientWorkspaces.TryGetValue(session, out ClientWorkspaceState workspace))
            {
                if (workspace.AccountRestarting) { slot.Status = "RESTARTING"; return; }
                if (workspace.AccountRestartFailed) { slot.Status = "RESTART FAILED"; return; }
            }
            using (ClientSessionContext.Push(session))
            {
                if (!session.GameState.IsLoggedIn)
                {
                    slot.Parked = false;
                    if (slot.LoggedIn) { slot.Status = "OFFLINE"; return; }
                    if (DateTime.UtcNow - slot.Started > TimeSpan.FromMinutes(3)) { StopCredentialFill(session); slot.Status = "LOGIN FAILED"; return; }
                    slot.Status = "LOGGING IN";
                    if (AutoRelogin.ServerLabel && AutoRelogin.AreServersLoaded && DateTime.UtcNow >= slot.NextConnect)
                    {
                        var server = session.GameState.Servers?.FirstOrDefault(candidate => string.Equals(candidate.Name, legionnaireMasterServer, StringComparison.OrdinalIgnoreCase));
                        if (server == null) { slot.Status = "WAITING FOR MASTER"; return; }
                        // Exact server only: fallback would silently put supporters on a different server.
                        Flash.Call("Connect", server.Name);
                        slot.NextConnect = DateTime.UtcNow.AddSeconds(15);
                    }
                    return;
                }
                slot.LoggedIn = true;
                if (World.IsMapLoading) { slot.Status = "TRAVELLING"; return; }
                if (Player.CurrentState == Player.State.Dead) { slot.Status = "DEAD"; return; }
                if (session.BotEngine?.IsRunning == true) { slot.Status = "BOT RUNNING"; return; }
                bool support = legionnaireEnabled && slot.Enabled && (legionnaireSupportType == "follow" || slot.Summoned);
                if (support && (string.IsNullOrWhiteSpace(masterMap) || !string.Equals(World.ServerName(), legionnaireMasterServer, StringComparison.OrdinalIgnoreCase)))
                {
                    if (slot.Status != "WAITING FOR MASTER") { Player.CancelAutoAttack(); Player.CancelTarget(); }
                    slot.Status = "WAITING FOR MASTER"; return;
                }
                string destination = support ? masterMap : "yulgar-" + legionnaireRoom;
                string destinationCell = support ? cell : "Enter";
                string destinationPad = support ? pad : "Spawn";
                bool sameMap = string.Equals(session.GameState.MapArea, destination, StringComparison.OrdinalIgnoreCase);
                if (!sameMap || (support && !string.Equals(Player.Cell, destinationCell, StringComparison.Ordinal)))
                {
                    slot.Status = support ? "FOLLOWING" : "RETURNING";
                    if (DateTime.UtcNow >= slot.NextMove)
                    {
                        Player.CancelAutoAttack(); Player.CancelTarget();
                        if (!sameMap) Player.JoinMap(destination, destinationCell, destinationPad);
                        else Flash.Call("Jump", destinationCell, destinationPad);
                        slot.NextMove = DateTime.UtcNow.AddSeconds(5);
                    }
                    return;
                }
                if (!support)
                {
                    if (!slot.Parked) { Player.CancelAutoAttack(); Player.CancelTarget(); slot.Parked = true; }
                    slot.Status = legionnaireEnabled && slot.Enabled ? "IDLE" : "DISABLED";
                }
                else
                {
                    slot.Parked = false;
                    slot.Status = "SUPPORTING";
                    if (!string.IsNullOrWhiteSpace(target))
                    {
                        if (Flash.Call<bool>("AttackSupportTarget", target))
                        {
                            Flash.Call("UseSkill", "0");
                            Flash.Call("UseSkill", ((slot.Skill++ % 4) + 1).ToString());
                        }
                        else { Player.CancelAutoAttack(); Player.CancelTarget(); }
                    }
                    else { Player.CancelAutoAttack(); Player.CancelTarget(); }
                }
            }
        }
    }
}
