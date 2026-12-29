using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Grimoire.PluginSdk;

[PluginEntry]
public sealed class OfficialControlCenter : PluginBase
{
    public override string Name => "Grimoire Control Center";
    public override string Author => "Grimoire Exodus";
    public override string Description => "Native controls for client options, travel, combat and bank loading using SDK 1.2.";

    public override async Task RunAsync(CancellationToken token)
    {
        var api = Context.GetAutomation();
        bool fast = await api.Options.GetAsync(ClientOption.FastWalk, token);
        bool untarget = await api.Options.GetAsync(ClientOption.UntargetSelf, token);
        Label status = null;
        bool busy = false;
        // Event handlers execute on the UI thread; SDK calls capture and retain their own client.
        var window = await api.Ui.ShowAsync(Name, () =>
        {
            status = PluginUi.Label("Ready. Gameplay controls require an idle bot.");
            Func<Func<Task>, Task> run = async action =>
            {
                if (busy) return;
                busy = true;
                try { await action(); status.Text = "Completed."; }
                catch (OperationCanceledException) { if (!status.IsDisposed) status.Text = "Cancelled."; }
                catch (Exception) { if (!status.IsDisposed) status.Text = "Action failed. Check client readiness and bot state."; }
                finally { busy = false; }
            };
            var map = new TextBox { Text = "battleon", Width = 300 };
            var monster = new TextBox { Text = "Training Golem", Width = 300 };
            return PluginUi.Panel(status,
                PluginUi.Toggle("Fast walk", fast, async (sender, args) =>
                    await run(() => api.Options.SetAsync(ClientOption.FastWalk, ((CheckBox)sender).Checked, token))),
                PluginUi.Toggle("Untarget self", untarget, async (sender, args) =>
                    await run(() => api.Options.SetAsync(ClientOption.UntargetSelf, ((CheckBox)sender).Checked, token))),
                PluginUi.Label("Map"), map,
                PluginUi.Button("Join map", async (sender, args) => await run(() => api.Maps.JoinAsync(map.Text, "Enter", "Spawn", token))),
                PluginUi.Label("Monster"), monster,
                PluginUi.Button("Kill one (60 second limit)", async (sender, args) => await run(() => api.Combat.KillAsync(monster.Text, 60, token))),
                PluginUi.Button("Load bank", async (sender, args) => await run(() => api.Bank.LoadAsync(token))));
        }, token);
        try { await window.Closed; }
        finally { await window.CloseAsync(); }
    }

    public override async Task TestAsync(CancellationToken token)
    {
        if (!Context.IsTestMode) throw new InvalidOperationException("Use Plugin Studio Test.");
        var api = Context.GetAutomation();
        await api.Options.SetAsync(ClientOption.FastWalk, true, token);
        if (await api.Options.GetWalkSpeedAsync(token) != 30) throw new Exception("Fast walk failed.");
        await api.Options.SetAsync(ClientOption.FastWalk, false, token);
        await api.Options.SetAsync(ClientOption.UntargetSelf, true, token);
        if (!await api.Options.GetAsync(ClientOption.UntargetSelf, token)) throw new Exception("Untarget failed.");
        await api.Maps.JoinAsync("battleon", "Enter", "Spawn", token);
        await api.Maps.JumpAsync("Training", "Spawn", token);
        if ((await api.Maps.GetLocationAsync(token)).Cell != "Training") throw new Exception("Travel failed.");
        await api.Combat.KillAsync("Training Golem", 2, token);
        await api.Items.EquipAsync("Training Sword", token);
        await api.Bank.LoadAsync(token);
        await api.Bank.SwapAsync("Training Sword", "Training Cape", token);
        await api.Bank.DepositAsync("Training Cape", token);
        await api.Bank.WithdrawAsync("Training Sword", token);
        if ((await api.Items.GetInventoryAsync(token)).Length != 1) throw new Exception("Bank transfer failed.");
        Context.Log("Control Center SDK self-test passed without opening UI or accessing a game.");
    }
}
