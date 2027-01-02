using Grimoire.Clients;
using Grimoire.Tools;
using Grimoire.UI.Modern;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.UI
{
    public partial class Root
    {
        private double footerCpuPercent;
        private long footerMemoryBytes;
        private Rectangle footerOverlayBounds;
        private bool footerMemoryBusy;
        private DateTime footerMemoryCooldown;
        private Timer footerBoostTimer;
        private ApplicationProcessTuner footerProcessTuner;
        private bool footerBoostActive, footerMetricsBusy;
        private int footerBoostTasks;
        private long footerBoostRevision;
        private DateTime footerBoostExpires, footerSampleTime;
        private Dictionary<string, double> footerCpuSamples = new Dictionary<string, double>();
        private ApplicationProcessTuner FooterProcessTuner => footerProcessTuner ?? (footerProcessTuner = new ApplicationProcessTuner());

        private int[] FooterProcessIds()
        {
            var ids = new HashSet<int>();
            using (var process = Process.GetCurrentProcess()) ids.Add(process.Id);
            if (modernShellHost != null)
                foreach (int id in modernShellHost.AssociatedBrowserProcessIds()) ids.Add(id);
            if (clientSessions != null)
                foreach (var session in clientSessions.Sessions)
                    if (session.FlashBridge is RuffleFlashBridge ruffle)
                        foreach (int id in ruffle.DiagnosticBrowserProcessIds()) ids.Add(id);
            return ids.Take(ApplicationProcessTuner.MaximumProcesses).ToArray();
        }

        private async Task UpdateFooterProcessMetricsAsync()
        {
            if (!modernShellActive || footerMetricsBusy || shutdownInProgress) return;
            footerMetricsBusy = true;
            try
            {
                var ids = FooterProcessIds();
                var tuner = FooterProcessTuner;
                var samples = await Task.Run(() => tuner.ReadSamples(ids));
                if (IsDisposed || Disposing || shutdownInProgress) return;
                DateTime now = DateTime.UtcNow;
                double milliseconds = Math.Max(1, (now - footerSampleTime).TotalMilliseconds);
                double cpu = 0;
                var next = new Dictionary<string, double>();
                foreach (var sample in samples)
                {
                    double previous;
                    if (footerCpuSamples.TryGetValue(sample.Key, out previous)) cpu += Math.Max(0, sample.CpuMilliseconds - previous);
                    next[sample.Key] = sample.CpuMilliseconds;
                }
                footerMemoryBytes = samples.Sum(sample => sample.WorkingSet);
                footerCpuPercent = Math.Max(0, Math.Min(100, cpu / milliseconds / Math.Max(1, Environment.ProcessorCount) * 100));
                footerCpuSamples = next; footerSampleTime = now;
                RequestModernUiStateRefresh();
            }
            catch { }
            finally { footerMetricsBusy = false; }
        }

        private JToken SetFooterOverlay(JObject parameters)
        {
            ModernGameViewport viewport;
            if (!ModernUiProtocol.TryParseFooterOverlay(parameters, out viewport))
                throw new ModernUiActionException("INVALID_FOOTER_OVERLAY", "The footer menu bounds are invalid.");
            Rectangle nextBounds = viewport == null || modernShellHost == null
                ? Rectangle.Empty : ModernUiProtocol.MapViewport(viewport, modernShellHost.ClientSize);
            if (nextBounds == footerOverlayBounds) return Accepted();
            footerOverlayBounds = nextBounds;
            if (clientWorkspaces != null)
                foreach (var workspace in clientWorkspaces.Values) ApplyClientSurfaceClip(workspace);
            return Accepted();
        }

        // Native child windows sit above WebView content. Cut out only the Vue
        // popover footprint, keeping the game's bounds, connection and FPS intact.
        private void ApplyFooterClip(Control host)
        {
            Rectangle overlap = Rectangle.Intersect(host.Bounds, footerOverlayBounds);
            Region previous = host.Region;
            if (overlap.IsEmpty)
            {
                if (previous != null) { host.Region = null; previous.Dispose(); }
                return;
            }
            overlap.Offset(-host.Left, -host.Top);
            var region = new Region(host.ClientRectangle);
            region.Exclude(overlap);
            host.Region = region;
            previous?.Dispose();
        }

        private JToken InvokeFooterAction(JObject parameters)
        {
            switch (parameters.Value<string>("action"))
            {
                case "optimize": ApplyClientFrameRatePolicies(); UpdateClientSurfaceVisibility(); break;
                case "reclaim": _ = ReclaimFooterMemoryAsync(); break;
                case "boost": SetFooterBoost(true); break;
                case "endBoost": SetFooterBoost(false); break;
                case "settings": modernWorkspace = "settings"; ShowHomeWorkspace(); break;
                case "create": return InvokeModernUiAction("sessions.create", new JObject());
                case "open": return InvokeModernUiAction("sessions.activate", parameters);
                case "close": return InvokeModernUiAction("sessions.close", parameters);
                case "rename":
                    var session = RequireModernSession(parameters);
                    if (IsSupportControlled(session)) throw new ModernUiActionException("SESSION_SUPPORT_CONTROLLED", "Pause Support before editing this client.");
                    try { session.Rename(parameters.Value<string>("name")); }
                    catch (ArgumentException) { throw new ModernUiActionException("INVALID_CLIENT_NAME", "Choose a client name of 1–60 printable characters."); }
                    UpdateClientTab(clientWorkspaces[session]);
                    break;
                case "support": ToggleFooterSupport(RequireModernSession(parameters)); break;
                default: throw new ModernUiActionException("UNKNOWN_FOOTER_ACTION", "That footer action is not available.");
            }
            RequestModernUiStateRefresh();
            return Accepted();
        }

        private void ToggleFooterSupport(ClientSession session)
        {
            if (session.IsDisposed) return;
            var slot = legionnaireSlots.FirstOrDefault(item => ReferenceEquals(item?.Session, session));
            if (slot != null && IsSupportControlled(session))
            {
                SetSupportEnabled(slot, false); SaveLegionnaire(); return;
            }
            var master = legionnaireMaster?.IsDisposed == false ? legionnaireMaster : CaptureActiveSession();
            if (master == null || master.IsDisposed || ReferenceEquals(master, session) || !master.GameState.IsLoggedIn)
                throw new ModernUiActionException("MASTER_REQUIRED", "Open and log in on another master client before assigning this supporter.");
            if (session.BotEngine?.IsRunning == true)
                throw new ModernUiActionException("BOT_RUNNING", "Stop this client's bot before assigning Support.");
            var account = AccountVault.GetAccounts().FirstOrDefault(item => session.IsAssignedToAccount(item.Id, item.Username));
            if (account == null) throw new ModernUiActionException("SAVED_ACCOUNT_REQUIRED", "Save and open this account from Account Manager before assigning it to Legionnaire.");
            if (slot == null && legionnaireSlots.Any(item => item?.AccountId == account.Id))
                throw new ModernUiActionException("ACCOUNT_IN_USE", "This account already has a Legionnaire slot. Manage it in Bots > Legionnaire.");
            int index = Array.FindIndex(legionnaireSlots, item => item == null);
            if (slot == null && index < 0) throw new ModernUiActionException("SUPPORT_FULL", "Four supporters are already assigned. Remove one in Legionnaire first.");
            if (!ConfirmWorkbench("Assign Legionnaire support", "Let this client support the master? This enables Legionnaire and multi-client mode. Support controls its actions and rendering. Pause Support to use it manually.")) return;
            if (!legionnaireEnabled)
                InvokeLegionnaire("legionnaire.configure", new JObject { ["enabled"] = true, ["roomId"] = legionnaireRoom,
                    ["supportType"] = legionnaireSupportType, ["confirmedMultiClient"] = true });
            legionnaireMaster = master;
            if (slot == null)
                legionnaireSlots[index] = new LegionnaireSlot { AccountId = account.Id, Session = session,
                    LoggedIn = session.GameState.IsLoggedIn, Status = "WAITING FOR MASTER" };
            else SetSupportEnabled(slot, true);
            EnsureLegionnaireTimer(); SaveLegionnaire(); RefreshSupportTabAccess();
        }

        private async Task ReclaimFooterMemoryAsync()
        {
            if (footerMemoryBusy || DateTime.UtcNow < footerMemoryCooldown) return;
            footerMemoryBusy = true;
            footerMemoryCooldown = DateTime.UtcNow.AddSeconds(30);
            try
            {
                var ids = FooterProcessIds();
                var tuner = FooterProcessTuner;
                var nativeRuntimes = ClientSessions.Sessions.Select(value => value.FlashBridge)
                    .OfType<Grimoire.Clients.NativeRuffleFlashBridge>().ToArray();
                await Task.Run(() =>
                {
                    foreach (var runtime in nativeRuntimes) runtime.RequestMemoryCleanup();
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                    tuner.Trim(ids);
                });
            }
            catch { /* Memory reclamation is best effort and never closes a client. */ }
            finally { footerMemoryBusy = false; if (!IsDisposed && !Disposing && !shutdownInProgress) { UpdateMetrics(); RequestModernUiStateRefresh(); } }
        }

        private void SetFooterBoost(bool enabled)
        {
            if (enabled == footerBoostActive) return;
            footerBoostActive = enabled;
            long revision = ++footerBoostRevision;
            if (enabled)
            {
                footerBoostExpires = DateTime.UtcNow.AddSeconds(30);
                if (footerBoostTimer == null)
                {
                    footerBoostTimer = new Timer(components) { Interval = 1000 };
                    footerBoostTimer.Tick += delegate
                    {
                        if (DateTime.UtcNow >= footerBoostExpires) SetFooterBoost(false);
                        else if (footerBoostTasks == 0) _ = ApplyFooterBoostAsync(FooterProcessIds(), footerBoostRevision, true);
                    };
                }
                footerBoostTimer.Start();
            }
            else footerBoostTimer?.Stop();
            _ = ApplyFooterBoostAsync(enabled ? FooterProcessIds() : Array.Empty<int>(), revision, enabled);
        }

        private async Task ApplyFooterBoostAsync(int[] ids, long revision, bool enabled)
        {
            footerBoostTasks++;
            var tuner = FooterProcessTuner;
            try { await Task.Run(() => tuner.UpdateBoost(ids, revision, enabled)); }
            catch { }
            finally
            {
                footerBoostTasks--;
                if (!IsDisposed && !Disposing && !shutdownInProgress) RequestModernUiStateRefresh();
            }
        }
    }
}
