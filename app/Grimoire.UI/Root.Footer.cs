using Grimoire.Clients;
using Grimoire.Tools;
using Grimoire.UI.Modern;
using Grimoire.Utils;
using Newtonsoft.Json.Linq;
using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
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
        private ProcessPriorityClass? footerOriginalPriority;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr minimum, IntPtr maximum);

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
                foreach (var workspace in clientWorkspaces.Values) ApplyFooterClip(workspace.Host);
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
                await Task.Run(() =>
                {
                    GC.Collect(GC.MaxGeneration, GCCollectionMode.Optimized, false);
                    using (var process = Process.GetCurrentProcess())
                        SetProcessWorkingSetSize(process.Handle, new IntPtr(-1), new IntPtr(-1));
                });
            }
            catch { /* Memory reclamation is best effort and never closes a client. */ }
            finally { footerMemoryBusy = false; if (!IsDisposed && !Disposing && !shutdownInProgress) { UpdateMetrics(); RequestModernUiStateRefresh(); } }
        }

        private void SetFooterBoost(bool enabled)
        {
            if (enabled == footerOriginalPriority.HasValue) return;
            using (var process = Process.GetCurrentProcess())
            {
                if (!enabled)
                {
                    process.PriorityClass = footerOriginalPriority.Value;
                    footerOriginalPriority = null; footerBoostTimer?.Stop();
                }
                else
                {
                    var original = process.PriorityClass;
                    if (original == ProcessPriorityClass.AboveNormal || original == ProcessPriorityClass.High || original == ProcessPriorityClass.RealTime)
                        throw new ModernUiActionException("PRIORITY_ALREADY_ELEVATED", "Grimoire's CPU priority is already elevated.");
                    process.PriorityClass = ProcessPriorityClass.AboveNormal;
                    footerOriginalPriority = original;
                    if (footerBoostTimer == null)
                    {
                        footerBoostTimer = new Timer(components) { Interval = 30000 };
                        footerBoostTimer.Tick += delegate { try { SetFooterBoost(false); } catch { footerBoostTimer.Stop(); } };
                    }
                    footerBoostTimer.Start();
                }
            }
        }
    }
}
