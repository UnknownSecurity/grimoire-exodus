using Grimoire.Clients;
using Grimoire.Tools;
using Grimoire.UI.Modern;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;
using System.Collections.Generic;
using Grimoire.Game;
using System.Windows.Forms;

namespace Grimoire.UI
{
    public partial class Root
    {
        private JObject BuildAccountsState() => new JObject
        {
            ["accounts"] = JArray.FromObject(HomeAccountSnapshots),
            ["support"] = BuildLegionnaireState()
        };

        private sealed class AccountLocation
        {
            internal DateTime Sampled;
            internal string Server;
        }
        private readonly Dictionary<ClientSession, AccountLocation> accountLocations = new Dictionary<ClientSession, AccountLocation>();

        private JObject BuildAccountRuntime(ClientSession session)
        {
            string server = null, map = null, room = null;
            if (session.IsReady)
            {
                AccountLocation location;
                if (!accountLocations.TryGetValue(session, out location)) accountLocations[session] = location = new AccountLocation();
                if (DateTime.UtcNow - location.Sampled >= TimeSpan.FromSeconds(1))
                {
                    location.Sampled = DateTime.UtcNow;
                    // Accounts must recover missed login notifications even when
                    // Support is off and its coordinator has no assigned slots.
                    session.TrySynchronizeConnectionState();
                    try { using (ClientSessionContext.Push(session)) location.Server = session.GameState.IsLoggedIn ? World.ServerName() : null; }
                    catch { location.Server = null; }
                }
                if (session.GameState.IsLoggedIn)
                {
                    server = location.Server;
                    string area = session.GameState.MapArea;
                    int split = area?.LastIndexOf('-') ?? -1;
                    int number;
                    if (split >= 0 && int.TryParse(area.Substring(split + 1), out number)) { map = area.Substring(0, split); room = area.Substring(split + 1); }
                    else map = area;
                }
            }
            else accountLocations.Remove(session);
            return new JObject { ["sessionId"] = session.Id.ToString("D"), ["accountId"] = session.AssignedAccountId,
                ["username"] = session.GameState.Username, ["loggedIn"] = session.GameState.IsLoggedIn,
                ["active"] = ReferenceEquals(session, clientSessions.ActiveSession), ["support"] = IsLegionnaire(session),
                ["master"] = ReferenceEquals(session, legionnaireMaster), ["state"] = session.State.ToString(),
                ["server"] = server, ["map"] = map, ["room"] = room,
                ["restarting"] = clientWorkspaces.TryGetValue(session, out ClientWorkspaceState workspace) && workspace.AccountRestarting,
                ["restartFailed"] = workspace?.AccountRestartFailed == true };
        }

        private JArray BuildAccountsRuntime()
        {
            var result = new JArray();
            if (clientSessions == null) return result;
            foreach (var stale in accountLocations.Keys.Where(item => item.IsDisposed || !clientSessions.Sessions.Contains(item)).ToArray()) accountLocations.Remove(stale);
            foreach (var session in clientSessions.Sessions.Where(item => !item.IsDisposed)) result.Add(BuildAccountRuntime(session));
            return result;
        }

        private JObject BuildAccountPreviewStatuses()
        {
            var result = new JObject();
            foreach (var preview in legionnairePreviews.Where(item => item != null)) result[preview.AccountId] = preview.Status;
            return result;
        }

        private ClientSession FindAccountSession(AccountSummary account) => clientSessions?.Sessions.FirstOrDefault(session =>
            !session.IsDisposed && session.IsAssignedToAccount(account.Id, account.Username))
            ?? legionnaireSlots.FirstOrDefault(slot => slot?.AccountId == account.Id && slot.Session?.IsDisposed == false)?.Session;

        // Release a support role without ending its game session. Used only by explicit Use account.
        private ClientSession ReleaseSupportForUse(string accountId)
        {
            for (int i = 0; i < 4; i++)
            {
                var slot = legionnaireSlots[i];
                if (slot?.AccountId != accountId) continue;
                legionnaireSlots[i] = null;
                return slot.Session;
            }
            return null;
        }

        private void SelectAccountsMaster(ClientSession session)
        {
            legionnaireMaster = session;
            foreach (var slot in legionnaireSlots.Where(item => item != null))
            { slot.Summoned = false; slot.Parked = false; slot.NextMove = DateTime.MinValue; }
        }

        private void UseSavedAccount(AccountSummary account)
        {
            if (clientSessions == null) throw new ModernUiActionException("ACCOUNTS_NOT_READY", "The game client is still starting. Try again shortly.", true);
            // A previous login reservation is not an online master. Recover missed
            // connection notifications before deciding whether it can be replaced.
            foreach (var candidate in clientSessions.Sessions.Where(item => !item.IsDisposed && item.IsReady))
                candidate.TrySynchronizeConnectionState();
            ClientSession session = FindAccountSession(account);
            if (IsSupportControlled(session))
                throw new ModernUiActionException("ACCOUNTS_SUPPORT_CONTROLLED", "Turn off Support for this account before using it.");
            if (!IsMultiClientEnabled && HasOtherAccountsMaster(account))
                throw new ModernUiActionException("ACCOUNTS_MASTER_IN_USE", "Enable multi-client mode or log out the account already in use before using another account.");
            if (session?.BotEngine?.IsRunning == true && !session.GameState.IsLoggedIn)
                throw new ModernUiActionException("ACCOUNTS_BOT_RUNNING", "Stop this account's bot before changing its login.");
            if (session == null || !session.GameState.IsLoggedIn)
            {
                // An unfinished login may be superseded by the user's new choice.
                session = session ?? clientSessions.Sessions.FirstOrDefault(candidate => !candidate.IsDisposed && !IsLegionnaire(candidate)
                    && !candidate.GameState.IsLoggedIn && candidate.BotEngine?.IsRunning != true
                    && (!IsMultiClientEnabled || candidate.AssignedAccountId == null));
                var credentials = AccountVault.GetCredentials(account.Id);
                bool created = false;
                int limit = clientSessions.MaximumSessions;
                try
                {
                    if (session == null)
                    {
                        if (clientSessions.Sessions.Count >= limit)
                            throw new ModernUiActionException("ACCOUNTS_CLIENT_LIMIT", "Close an unused client before opening another account.");
                        session = CreateClientSession(GetNextClientDisplayName(), false); created = true;
                        InitializeClientProxy(session); StartClientProxy(session);
                    }
                    ClearPendingAccountsLogins(IsMultiClientEnabled ? session : null);
                    session.AssignAccount(credentials.Id, credentials.Username);
                    RequestGameOpen(session, credentials, true);
                }
                catch
                {
                    if (created && session != null && clientSessions.Sessions.Contains(session)) clientSessions.Remove(session);
                    throw;
                }
            }
            var promoted = ReleaseSupportForUse(account.Id);
            if (promoted != null && !promoted.IsDisposed && promoted.GameState.IsLoggedIn && promoted.BotEngine?.IsRunning != true)
                using (ClientSessionContext.Push(promoted)) { Flash.Call("CancelAutoAttack"); Flash.Call("CancelTarget"); }
            if (clientWorkspaces.TryGetValue(session, out ClientWorkspaceState workspace)) workspace.TabButton.Visible = true;
            SelectAccountsMaster(session);
            SaveLegionnaire();
            modernWorkspace = null;
            ShowModernSession(session);
        }

        private bool HasOtherAccountsMaster(AccountSummary account) => clientSessions != null && clientSessions.Sessions.Any(session =>
            !session.IsDisposed && !IsLegionnaire(session) && (session.GameState.IsLoggedIn || session.BotEngine?.IsRunning == true)
            && !session.IsAssignedToAccount(account.Id, account.Username));

        private void ClearPendingAccountsLogins(ClientSession target)
        {
            foreach (var pending in clientSessions.Sessions.Where(candidate => !candidate.IsDisposed && !IsLegionnaire(candidate)
                && !candidate.GameState.IsLoggedIn && candidate.BotEngine?.IsRunning != true
                && (target == null || ReferenceEquals(candidate, target))))
            {
                StopCredentialFill(pending);
                if (pending.AssignedAccountId != null && pending.IsReady)
                    using (ClientSessionContext.Push(pending)) Player.Logout();
                pending.ReleaseAssignedAccount();
            }
        }

        private bool IsAccountRestarting(ClientSession session) => session != null && clientWorkspaces != null
            && clientWorkspaces.TryGetValue(session, out ClientWorkspaceState workspace) && workspace.AccountRestarting;

        private void RestartSavedAccount(AccountSummary account)
        {
            var session = FindAccountSession(account);
            var slot = legionnaireSlots.FirstOrDefault(item => item?.AccountId == account.Id);
            if (slot != null && legionnaireEnabled && slot.Enabled && session?.BotEngine?.IsRunning != true)
            {
                slot.RecoveryAttempts = 0; slot.RecoveryWindow = DateTime.UtcNow;
                RecoverLegionnaire(slot); return;
            }
            ValidateAccountRestart(session);
            RestartAccountSession(session, AccountVault.GetCredentials(account.Id));
        }

        private void ValidateAccountRestart(ClientSession session)
        {
            if (session == null || !session.IsReady || !clientWorkspaces.TryGetValue(session, out ClientWorkspaceState workspace))
                throw new ModernUiActionException("ACCOUNTS_RESTART_UNAVAILABLE", "Open this account before restarting it.");
            if (session.BotEngine?.IsRunning == true)
                throw new ModernUiActionException("ACCOUNTS_BOT_RUNNING", "Stop this account's bot before restarting it.");
            if (workspace.AccountRestarting) throw new ModernUiActionException("ACCOUNTS_RESTART_PENDING", "This account is already restarting.");
        }

        private void RestartAccountSession(ClientSession session, AccountCredentials credentials)
        {
            ValidateAccountRestart(session);
            var workspace = clientWorkspaces[session];
            string server;
            using (ClientSessionContext.Push(session)) { server = World.ServerName(); Player.Logout(); }
            session.GameState.IsLoggedIn = false;
            session.AssignAccount(credentials.Id, credentials.Username);
            StopCredentialFill(session);
            workspace.PendingCredentials = credentials;
            workspace.AccountRestarting = true; workspace.AccountRestartFailed = false;
            var slot = legionnaireSlots.FirstOrDefault(item => ReferenceEquals(item?.Session, session));
            if (slot != null) { slot.LoggedIn = false; slot.Started = DateTime.UtcNow; slot.Parked = false; slot.Status = "LOGGING IN"; }
            DateTime deadline = DateTime.UtcNow.AddMinutes(2), nextConnect = DateTime.MinValue;
            bool loginSubmitted = false;
            workspace.CredentialFillTimer = new Timer { Interval = 500 };
            workspace.CredentialFillTimer.Tick += delegate
            {
                try
                {
                    if (session.IsDisposed) { StopCredentialFill(session); return; }
                    session.TrySynchronizeConnectionState();
                    if (session.GameState.IsLoggedIn && loginSubmitted) { StopCredentialFill(session); return; }
                    if (DateTime.UtcNow >= deadline) throw new InvalidOperationException();
                    if (session.GameState.IsLoggedIn) return; // Wait for the old connection to finish logging out.
                    using (ClientSessionContext.Push(session))
                    {
                        if (workspace.PendingCredentials != null && AutoRelogin.LoginLabel)
                        {
                            session.AssignAccount(workspace.PendingCredentials.Id, workspace.PendingCredentials.Username);
                            Flash.Instance.SetGameObject("mcLogin.ni.text", workspace.PendingCredentials.Username);
                            Flash.Instance.SetGameObject("mcLogin.pi.text", workspace.PendingCredentials.Password);
                            AutoRelogin.LoginExecute(); workspace.PendingCredentials = null; loginSubmitted = true;
                        }
                        else if (workspace.PendingCredentials == null && AutoRelogin.ServerLabel && AutoRelogin.AreServersLoaded && DateTime.UtcNow >= nextConnect)
                        {
                            if (string.IsNullOrWhiteSpace(server)) { StopCredentialFill(session); return; }
                            if (session.GameState.Servers?.Any(item => string.Equals(item.Name, server, StringComparison.OrdinalIgnoreCase)) != true)
                                throw new InvalidOperationException();
                            Flash.Call("Connect", server); nextConnect = DateTime.UtcNow.AddSeconds(15);
                        }
                    }
                }
                catch { StopCredentialFill(session); workspace.AccountRestartFailed = true; if (slot != null) slot.Status = "RESTART FAILED"; }
                modernShellHost?.RequestStatePublication();
            };
            workspace.CredentialFillTimer.Start();
        }

        private JToken InvokeAccounts(string method, JObject parameters)
        {
            try
            {
                if (method == "accounts.getState") return BuildAccountsState();
                if (method == "accounts.save")
                {
                    AccountVault.SaveAccount(parameters.Value<string>("label"), parameters.Value<string>("username"), parameters.Value<string>("password"));
                    return BuildAccountsState();
                }
                if (method == "accounts.previews") return UpdateLegionnairePreviews(parameters);
                if (method == "accounts.summon" && parameters["id"] != null)
                {
                    SummonLegionnaireAccount(parameters.Value<string>("id"));
                    modernShellHost?.RequestStatePublication(); return BuildAccountsState();
                }
                if (method == "accounts.configure" || method == "accounts.summon" || method == "accounts.recall" || method == "accounts.toggle")
                {
                    InvokeLegionnaire("legionnaire." + method.Substring("accounts.".Length), parameters);
                    return BuildAccountsState();
                }
                var account = AccountVault.GetAccounts().FirstOrDefault(item => item.Id == parameters.Value<string>("id"));
                if (account == null) throw new ModernUiActionException("ACCOUNTS_NOT_FOUND", "That saved account is no longer available. Refresh Accounts and try again.");
                if (method == "accounts.use") UseSavedAccount(account);
                else if (method == "accounts.edit")
                {
                    string username = (parameters.Value<string>("username") ?? string.Empty).Trim();
                    if (AccountVault.GetAccounts().Any(item => item.Id != account.Id && string.Equals(item.Username, username, StringComparison.OrdinalIgnoreCase)))
                        throw new ModernUiActionException("ACCOUNTS_DUPLICATE_USERNAME", "That username is already saved to another account.");
                    if (FindAccountSession(account) != null && !string.Equals(username, account.Username, StringComparison.OrdinalIgnoreCase))
                        throw new ModernUiActionException("ACCOUNTS_USERNAME_IN_USE", "Close this account's client before correcting its username.");
                    AccountVault.UpdateAccount(account.Id, parameters.Value<string>("label"), username, parameters.Value<string>("password"));
                    for (int i = 0; i < 4; i++) if (legionnairePreviews[i]?.AccountId == account.Id) DisposeLegionnairePreview(i);
                }
                else if (method == "accounts.restart")
                {
                    if (parameters.Value<bool?>("confirmed") != true) throw new ModernUiActionException("ACCOUNTS_CONFIRM_RESTART", "Confirm logging out and restarting this account first.");
                    RestartSavedAccount(account);
                }
                else if (method == "accounts.remove")
                {
                    if (parameters.Value<bool?>("confirmed") != true) throw new ModernUiActionException("ACCOUNTS_CONFIRM_DELETE", "Confirm deleting this saved account first.");
                    if (FindAccountSession(account) != null || legionnaireSlots.Any(slot => slot?.AccountId == account.Id))
                        throw new ModernUiActionException("ACCOUNTS_IN_USE", "Remove this account from support and close its client before deleting it.");
                    AccountVault.RemoveAccount(account.Id);
                    for (int i = 0; i < legionnairePreviews.Length; i++)
                        if (legionnairePreviews[i]?.AccountId == account.Id) DisposeLegionnairePreview(i);
                }
                else if (method == "accounts.support")
                {
                    int current = Array.FindIndex(legionnaireSlots, slot => slot?.AccountId == account.Id);
                    if (parameters.Value<bool?>("selected") == true)
                    {
                        if (current < 0)
                        {
                            int available = Array.FindIndex(legionnaireSlots, slot => slot == null);
                            if (available < 0) throw new ModernUiActionException("ACCOUNTS_SUPPORT_FULL", "Up to four accounts can support the master. Remove one before selecting another.");
                            AssignLegionnaireAccount(available, account); EnsureLegionnaireTimer(); SaveLegionnaire();
                        }
                        else { SetSupportEnabled(legionnaireSlots[current], true); SaveLegionnaire(); }
                    }
                    else if (current >= 0)
                    {
                        if (parameters.Value<bool?>("remove") == true) InvokeLegionnaire("legionnaire.remove", new JObject { ["index"] = current });
                        else { SetSupportEnabled(legionnaireSlots[current], false); SaveLegionnaire(); }
                    }
                }
                else throw new ModernUiActionException("ACCOUNTS_UNKNOWN_ACTION", "That account action is not available.");
                modernShellHost?.RequestStatePublication();
                return BuildAccountsState();
            }
            catch (ModernUiActionException) { throw; }
            catch (ArgumentException) { throw new ModernUiActionException("ACCOUNTS_INVALID_INPUT", "Enter a username, password and display name within the field limits."); }
            catch { throw new ModernUiActionException("ACCOUNTS_ACTION_FAILED", "Accounts could not complete that action. Check that the saved account is available and try again.", true); }
        }
    }
}
