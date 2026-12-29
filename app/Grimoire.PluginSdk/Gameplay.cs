using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Grimoire.PluginSdk
{
    /// <summary>Optional SDK 1.2 capabilities. Earlier context and service interfaces are unchanged.</summary>
    public interface IPluginAutomationServices
    {
        IBotControlService BotControl { get; }
        IMapService Maps { get; }
        ICombatService Combat { get; }
        IItemService Items { get; }
        IBankService Bank { get; }
        IClientOptionsService Options { get; }
        IPluginUiService Ui { get; }
    }

    /// <summary>Cancellable bot controls; original IBotService methods remain available.</summary>
    public interface IBotControlService
    {
        Task StartAsync(CancellationToken token);
        Task StopAsync(CancellationToken token);
        Task PauseAsync(CancellationToken token);
        Task ResumeAsync(CancellationToken token);
    }

    public static class PluginCapabilities
    {
        public static IPluginAutomationServices GetAutomation(this IPluginContext context)
        {
            if (context == null) throw new ArgumentNullException(nameof(context));
            return context as IPluginAutomationServices
                ?? throw new NotSupportedException("This host does not provide SDK 1.2 automation services.");
        }
    }

    public interface IMapService
    {
        Task<LocationSnapshot> GetLocationAsync(CancellationToken token);
        Task JoinAsync(string map, string cell, string pad, CancellationToken token);
        Task JumpAsync(string cell, string pad, CancellationToken token);
        Task WalkAsync(int x, int y, CancellationToken token);
    }

    public sealed class LocationSnapshot
    {
        public string Map { get; set; }
        public string Cell { get; set; }
        public string Pad { get; set; }
        public string[] Cells { get; set; }
    }

    public interface ICombatService
    {
        Task<CombatSnapshot> GetStateAsync(CancellationToken token);
        /// <summary>Kills one target using skills 1–4, with a bounded timeout (1–600 seconds).</summary>
        Task KillAsync(string monster, int timeoutSeconds, CancellationToken token);
        Task UseSkillAsync(int index, CancellationToken token);
        Task CancelTargetAsync(CancellationToken token);
        Task RestAsync(CancellationToken token);
    }

    public sealed class CombatSnapshot
    {
        public bool IsAlive { get; set; }
        public bool HasTarget { get; set; }
        public int Health { get; set; }
        public int MaximumHealth { get; set; }
        public int Mana { get; set; }
        public int MaximumMana { get; set; }
    }

    public interface IItemService
    {
        Task<ItemSnapshot[]> GetInventoryAsync(CancellationToken token);
        Task<ItemSnapshot[]> GetTemporaryAsync(CancellationToken token);
        Task EquipAsync(string name, CancellationToken token);
        Task PickupAsync(string name, CancellationToken token);
        Task GetMapItemAsync(int id, CancellationToken token);
    }

    public sealed class ItemSnapshot
    {
        public int Id { get; set; }
        public string Name { get; set; }
        public int Quantity { get; set; }
        public bool IsEquipped { get; set; }
        public bool IsTemporary { get; set; }
        public string Category { get; set; }
    }

    public interface IBankService
    {
        Task LoadAsync(CancellationToken token);
        Task ShowAsync(CancellationToken token);
        Task<ItemSnapshot[]> GetItemsAsync(CancellationToken token);
        Task DepositAsync(string name, CancellationToken token);
        Task WithdrawAsync(string name, CancellationToken token);
        Task SwapAsync(string inventoryItem, string bankItem, CancellationToken token);
    }

    public enum ClientOption
    {
        FastWalk, UntargetSelf, InfiniteRange, HidePlayers, DisableAnimations,
        LagKiller, SkipCutscenes, EnemyMagnet, AntiAfk
    }

    public interface IClientOptionsService
    {
        Task<bool> GetAsync(ClientOption option, CancellationToken token);
        Task SetAsync(ClientOption option, bool enabled, CancellationToken token);
        Task<int> GetWalkSpeedAsync(CancellationToken token);
        /// <summary>Sets a speed from 1 to 100; FastWalk uses 30 when enabled and 8 when disabled.</summary>
        Task SetWalkSpeedAsync(int speed, CancellationToken token);
    }

    /// <summary>Factories and updates run on the UI thread. Windows close with their plugin lifetime.</summary>
    public interface IPluginUiService
    {
        Task<IPluginWindow> ShowAsync(string title, Func<Control> createContent, CancellationToken token);
    }

    public interface IPluginWindow
    {
        Task Closed { get; }
        Task UpdateAsync(Action<Control> update, CancellationToken token);
        Task CloseAsync();
    }
}
