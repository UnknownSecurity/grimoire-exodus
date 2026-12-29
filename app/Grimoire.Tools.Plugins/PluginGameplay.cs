using Grimoire.Botting;
using Grimoire.Clients;
using Grimoire.Game;
using Grimoire.Game.Data;
using Grimoire.PluginSdk;
using Grimoire.Tools;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.Tools.Plugins
{
    internal sealed partial class PluginContext : IPluginAutomationServices, IBotControlService, IMapService, ICombatService,
        IItemService, IBankService, IClientOptionsService
    {
        // All SDK contexts for a client share ownership. No GBot document or run configuration is changed.
        private static readonly ConditionalWeakTable<ClientSession, SemaphoreSlim> ClientOperations =
            new ConditionalWeakTable<ClientSession, SemaphoreSlim>();
        private readonly SemaphoreSlim simulatedOperations = new SemaphoreSlim(1, 1);
        private readonly Dictionary<ClientOption, bool> simulatedOptions = new Dictionary<ClientOption, bool>();
        private readonly List<ItemSnapshot> simulatedInventory = new List<ItemSnapshot>
            { new ItemSnapshot { Id = 1, Name = "Training Sword", Quantity = 1, Category = "Sword" } };
        private readonly List<ItemSnapshot> simulatedBank = new List<ItemSnapshot>
            { new ItemSnapshot { Id = 2, Name = "Training Cape", Quantity = 1, Category = "Cape" } };
        private string simulatedMap = "battleon", simulatedCell = "Enter", simulatedPad = "Spawn";
        private int simulatedSpeed = 8;
        public IBotControlService BotControl => this;
        public IMapService Maps => this;
        public ICombatService Combat => this;
        public IItemService Items => this;
        public IBankService Bank => this;
        public IClientOptionsService Options => this;
        public IPluginUiService Ui { get; }

        private static string TextArgument(string value, string parameter)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128 || value.Any(char.IsControl))
                throw new ArgumentException("Provide 1–128 characters without control characters.", parameter);
            return value.Trim();
        }

        private static bool IsBotBusy(IBotEngine engine) => engine.IsRunning || (engine as Bot)?.HasActiveRun == true;

        private Task<T> ReadGame<T>(Func<T> live, Func<T> simulate, CancellationToken token, bool exclusive = false)
        {
            lifetime.ThrowIfCancellationRequested(); token.ThrowIfCancellationRequested();
            if (IsTestMode)
            {
                lock (simulationGate)
                {
                    lifetime.ThrowIfCancellationRequested(); token.ThrowIfCancellationRequested();
                    if (exclusive && simulated.IsRunning) throw new InvalidOperationException("Stop the bot before using gameplay automation.");
                    return Task.FromResult(simulate());
                }
            }
            return OnUi(() =>
            {
                if (!session.IsReady || !session.GameState.IsLoggedIn)
                    throw new InvalidOperationException("Log into the plugin's captured client first.");
                if (exclusive && IsBotBusy(session.BotEngine))
                    throw new InvalidOperationException("Stop the bot before using gameplay automation.");
                return live();
            }, token);
        }

        private async Task Operation(Func<CancellationToken, Task> action, CancellationToken token, int timeoutSeconds = 30)
        {
            lifetime.ThrowIfCancellationRequested(); token.ThrowIfCancellationRequested();
            if (!IsTestMode && (session == null || session.IsDisposed))
                throw new InvalidOperationException("The plugin's client was closed.");
            using (var cancel = CancellationTokenSource.CreateLinkedTokenSource(lifetime, token))
            {
                cancel.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));
                var mutex = IsTestMode ? simulatedOperations : ClientOperations.GetValue(session, _ => new SemaphoreSlim(1, 1));
                bool acquired = false;
                try
                {
                    await mutex.WaitAsync(cancel.Token).ConfigureAwait(false);
                    acquired = true;
                    await action(cancel.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (!lifetime.IsCancellationRequested && !token.IsCancellationRequested)
                { throw new TimeoutException("The game operation timed out; inspect the client before retrying."); }
                finally { if (acquired) mutex.Release(); }
            }
        }

        private Task ChangeGame(Action live, Action simulate, CancellationToken token) => ReadGame(() =>
            { live(); return true; }, () => { simulate(); return true; }, token, true);

        private async Task Until(Func<bool> condition, CancellationToken token)
        {
            while (!await ReadGame(condition, () => true, token, true).ConfigureAwait(false))
                await Task.Delay(200, token).ConfigureAwait(false);
        }

        public Task<LocationSnapshot> GetLocationAsync(CancellationToken token) => ReadGame(() => new LocationSnapshot
        { Map = Player.Map, Cell = Player.Cell, Pad = Player.Pad, Cells = (World.Cells ?? new string[0]).ToArray() },
            () => new LocationSnapshot { Map = simulatedMap, Cell = simulatedCell, Pad = simulatedPad,
                Cells = new[] { "Enter", "Training" } }, token);

        public Task JoinAsync(string map, string cell, string pad, CancellationToken token)
        {
            map = TextArgument(map, nameof(map)); cell = TextArgument(cell, nameof(cell)); pad = TextArgument(pad, nameof(pad));
            if (!System.Text.RegularExpressions.Regex.IsMatch(map, "^[A-Za-z0-9_]+(?:-[0-9]+)?$"))
                throw new ArgumentException("Use a map name with an optional numeric room suffix.", nameof(map));
            return Operation(async cancel =>
            {
                await Until(() => World.IsActionAvailable(LockActions.Transfer), cancel);
                await ChangeGame(() => Player.JoinMap(map, cell, pad), () =>
                    { simulatedMap = map.Split('-')[0]; simulatedCell = cell; simulatedPad = pad; }, cancel);
                await Until(() => string.Equals(Player.Map, map.Split('-')[0], StringComparison.OrdinalIgnoreCase)
                    && (!map.Contains("-") || string.Equals(Grimoire.Game.Data.Map.Area, map, StringComparison.OrdinalIgnoreCase))
                    && !World.IsMapLoading && string.Equals(Player.Cell, cell, StringComparison.OrdinalIgnoreCase), cancel);
            }, token);
        }

        public Task JumpAsync(string cell, string pad, CancellationToken token)
        {
            cell = TextArgument(cell, nameof(cell)); pad = TextArgument(pad, nameof(pad));
            // Match the existing Jump bridge aliases in both the action and its acknowledgement.
            if (cell == "Wait" || cell == "Blank") cell = "Enter";
            return Operation(async cancel =>
            {
                await ChangeGame(() => Player.MoveToCell(cell, pad), () => { simulatedCell = cell; simulatedPad = pad; }, cancel);
                await Until(() => string.Equals(Player.Cell, cell, StringComparison.OrdinalIgnoreCase), cancel);
            }, token);
        }

        public Task WalkAsync(int x, int y, CancellationToken token)
        {
            if (x < 0 || x > 10000 || y < 0 || y > 10000) throw new ArgumentOutOfRangeException(nameof(x));
            return Operation(cancel => ChangeGame(() => Player.WalkToPoint(x.ToString(CultureInfo.InvariantCulture),
                y.ToString(CultureInfo.InvariantCulture)), () => { }, cancel), token);
        }

        public Task<CombatSnapshot> GetStateAsync(CancellationToken token) => ReadGame(() => new CombatSnapshot
        { IsAlive = Player.IsAlive, HasTarget = Player.HasTarget, Health = Player.Health, MaximumHealth = Player.HealthMax,
            Mana = Player.Mana, MaximumMana = Player.ManaMax },
            () => new CombatSnapshot { IsAlive = true, Health = 100, MaximumHealth = 100, Mana = 100, MaximumMana = 100 }, token);

        public Task KillAsync(string monster, int timeoutSeconds, CancellationToken token)
        {
            monster = TextArgument(monster, nameof(monster));
            if (timeoutSeconds < 1 || timeoutSeconds > 600) throw new ArgumentOutOfRangeException(nameof(timeoutSeconds));
            return Operation(async cancel =>
            {
                bool attacked = false;
                try
                {
                    await Until(() => BotUtilities.ShouldUseSkill && World.IsMonsterAvailable(monster), cancel);
                    await ChangeGame(() =>
                    {
                        if (!Player.IsAlive) throw new InvalidOperationException("The player is defeated.");
                        Player.AttackMonster(monster); attacked = true;
                    }, () => { }, cancel);
                    if (IsTestMode) return;
                    // Do not interpret an unacquired target as a completed kill.
                    await Until(() => Player.HasTarget, cancel);
                    while (await ReadGame(() => Player.HasTarget, () => false, cancel, true))
                    {
                        await ChangeGame(() =>
                        {
                            if (!Player.IsAlive) throw new InvalidOperationException("The player is defeated.");
                            for (int skill = 1; skill <= 4; skill++)
                                if (Player.IsSkillAvailable(skill.ToString(CultureInfo.InvariantCulture)))
                                    Player.UseSkill(skill.ToString(CultureInfo.InvariantCulture));
                        }, () => { }, cancel);
                        await Task.Delay(250, cancel);
                    }
                }
                finally
                {
                    if (attacked && session != null && !session.IsDisposed)
                    {
                        try
                        {
                            using (var cleanupDeadline = new CancellationTokenSource(2000))
                            {
                                await OnUi(() =>
                                {
                                    if (!IsBotBusy(session.BotEngine)) { Player.CancelAutoAttack(); Player.CancelTarget(); }
                                    return true;
                                }, cleanupDeadline.Token, true);
                            }
                        }
                        catch (OperationCanceledException) { }
                        catch (InvalidOperationException) { }
                    }
                }
            }, token, timeoutSeconds);
        }

        public Task UseSkillAsync(int index, CancellationToken token)
        {
            if (index < 0 || index > 5) throw new ArgumentOutOfRangeException(nameof(index));
            return Operation(cancel => ChangeGame(() =>
            {
                if (!BotUtilities.ShouldUseSkill) throw new InvalidOperationException("Skills are currently suppressed by the game state.");
                Player.UseSkill(index.ToString(CultureInfo.InvariantCulture));
            }, () => { }, cancel), token);
        }
        public Task CancelTargetAsync(CancellationToken token) => Operation(cancel => ChangeGame(() =>
            { Player.CancelAutoAttack(); Player.CancelTarget(); }, () => { }, cancel), token);
        public Task RestAsync(CancellationToken token) => Operation(cancel => ChangeGame(Player.Rest, () => { }, cancel), token);
        public Task StartAsync(CancellationToken token) => Change("start", token);
        public Task StopAsync(CancellationToken token) => Change("stop", token);
        public Task PauseAsync(CancellationToken token) => Change("pause", token);
        public Task ResumeAsync(CancellationToken token) => Change("resume", token);

        private static ItemSnapshot Copy(ItemSnapshot item) => new ItemSnapshot { Id = item.Id, Name = item.Name,
            Quantity = item.Quantity, IsEquipped = item.IsEquipped, IsTemporary = item.IsTemporary, Category = item.Category };
        private static ItemSnapshot[] CopyItems(IEnumerable<InventoryItem> items) => (items ?? Enumerable.Empty<InventoryItem>())
            .Select(item => new ItemSnapshot { Id = item.Id, Name = item.Name, Quantity = item.Quantity,
                IsEquipped = item.IsEquipped, IsTemporary = item.IsTemporary, Category = item.Category }).ToArray();
        public Task<ItemSnapshot[]> GetInventoryAsync(CancellationToken token) => ReadGame(() => CopyItems(Player.Inventory.Items),
            () => simulatedInventory.Select(Copy).ToArray(), token);
        public Task<ItemSnapshot[]> GetTemporaryAsync(CancellationToken token) => ReadGame(() =>
            (Player.TempInventory.Items ?? new List<TempItem>()).Select(item => new ItemSnapshot { Id = item.Id,
                Name = item.Name, Quantity = item.Quantity, IsTemporary = true, Category = item.Type }).ToArray(),
            () => new ItemSnapshot[0], token);
        Task<ItemSnapshot[]> IBankService.GetItemsAsync(CancellationToken token) => ReadGame(() =>
        {
            if (!Player.Bank.IsBankLoaded) throw new InvalidOperationException("Load the bank before reading items.");
            return CopyItems(Player.Bank.Items);
        }, () => simulatedBank.Select(Copy).ToArray(), token);

        private static T Find<T>(IEnumerable<T> items, Func<T, string> name, string value) where T : class =>
            items?.FirstOrDefault(item => string.Equals(name(item), value, StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("The requested item is unavailable.");
        public Task EquipAsync(string name, CancellationToken token)
        {
            name = TextArgument(name, nameof(name));
            return Operation(async cancel =>
            {
                await Until(() => World.IsActionAvailable(LockActions.EquipItem), cancel);
                await ChangeGame(() =>
                {
                    var item = Find(Player.Inventory.Items, i => i.Name, name);
                    if (!item.IsEquippable) throw new InvalidOperationException("This item cannot be equipped.");
                    if (item.Category == "Item") Player.EquipPotion(item.Id, item.Description, item.File, item.Name);
                    else Player.Equip(item.Id);
                }, () => Find(simulatedInventory, i => i.Name, name).IsEquipped = true, cancel);
                await Until(() => Player.Inventory.Items.Any(i => i.IsEquipped && string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)), cancel);
            }, token);
        }
        public Task PickupAsync(string name, CancellationToken token)
        {
            name = TextArgument(name, nameof(name));
            return Operation(cancel => ChangeGame(() => Player.AcceptDrop(Find(World.DropStack, i => i.Name, name).Id),
                () => { simulatedInventory.Add(new ItemSnapshot { Id = 3, Name = name, Quantity = 1 }); }, cancel), token);
        }
        public Task GetMapItemAsync(int id, CancellationToken token)
        {
            if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
            return Operation(async cancel =>
            {
                await Until(() => World.IsActionAvailable(LockActions.GetMapItem), cancel);
                await ChangeGame(() => Player.GetMapItem(id), () => { }, cancel);
            }, token);
        }

        Task IBankService.LoadAsync(CancellationToken token) => Operation(async cancel =>
        {
            await ChangeGame(() => { Player.Bank.Load(); Player.Bank.LoadItems(); }, () => { }, cancel);
            await Until(() => Player.Bank.IsBankLoaded, cancel);
        }, token);
        public Task ShowAsync(CancellationToken token) => Operation(cancel => ChangeGame(() => Player.Bank.Show(), () => { }, cancel), token);
        private static void SimulateTransfer(List<ItemSnapshot> source, List<ItemSnapshot> destination, string name)
        {
            var item = Find(source, i => i.Name, name);
            source.Remove(item); item.IsEquipped = false; destination.Add(item);
        }
        public Task DepositAsync(string name, CancellationToken token) => Transfer(name, true, token);
        public Task WithdrawAsync(string name, CancellationToken token) => Transfer(name, false, token);
        private Task Transfer(string name, bool deposit, CancellationToken token)
        {
            name = TextArgument(name, nameof(name));
            return Operation(async cancel =>
            {
                await ChangeGame(() =>
                {
                    if (!Player.Bank.IsBankLoaded) throw new InvalidOperationException("Load the bank before transferring items.");
                    Find(deposit ? Player.Inventory.Items : Player.Bank.Items, i => i.Name, name);
                    if (Player.CurrentState == Player.State.InCombat) throw new InvalidOperationException("Leave combat before transferring items.");
                    Flash.Call("Transfer", deposit ? "Bank" : "Inventory", name);
                }, () => SimulateTransfer(deposit ? simulatedInventory : simulatedBank,
                    deposit ? simulatedBank : simulatedInventory, name), cancel);
                await Until(() => !(deposit ? Player.Inventory.Items : Player.Bank.Items)
                    .Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase))
                    && (deposit ? Player.Bank.Items : Player.Inventory.Items)
                    .Any(i => string.Equals(i.Name, name, StringComparison.OrdinalIgnoreCase)), cancel);
            }, token);
        }
        public Task SwapAsync(string inventoryItem, string bankItem, CancellationToken token)
        {
            inventoryItem = TextArgument(inventoryItem, nameof(inventoryItem)); bankItem = TextArgument(bankItem, nameof(bankItem));
            if (string.Equals(inventoryItem, bankItem, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Choose two different items for a bank swap.");
            return Operation(async cancel =>
            {
                await ChangeGame(() =>
                {
                    if (!Player.Bank.IsBankLoaded || Player.CurrentState == Player.State.InCombat)
                        throw new InvalidOperationException("Load the bank and leave combat before swapping items.");
                    Find(Player.Inventory.Items, i => i.Name, inventoryItem); Find(Player.Bank.Items, i => i.Name, bankItem);
                    Flash.Call("BankSwap", inventoryItem, bankItem);
                }, () =>
                {
                    Find(simulatedInventory, i => i.Name, inventoryItem); Find(simulatedBank, i => i.Name, bankItem);
                    SimulateTransfer(simulatedInventory, simulatedBank, inventoryItem);
                    SimulateTransfer(simulatedBank, simulatedInventory, bankItem);
                }, cancel);
                await Until(() => Player.Inventory.Items.Any(i => string.Equals(i.Name, bankItem, StringComparison.OrdinalIgnoreCase))
                    && Player.Bank.Items.Any(i => string.Equals(i.Name, inventoryItem, StringComparison.OrdinalIgnoreCase))
                    && !Player.Inventory.Items.Any(i => string.Equals(i.Name, inventoryItem, StringComparison.OrdinalIgnoreCase))
                    && !Player.Bank.Items.Any(i => string.Equals(i.Name, bankItem, StringComparison.OrdinalIgnoreCase)), cancel);
            }, token);
        }

        private static void CheckOption(ClientOption option)
        { if (!Enum.IsDefined(typeof(ClientOption), option)) throw new ArgumentOutOfRangeException(nameof(option)); }
        public Task<bool> GetAsync(ClientOption option, CancellationToken token)
        {
            CheckOption(option);
            return ReadGame(() =>
            {
                switch (option)
                {
                    case ClientOption.FastWalk: return OptionsManager.WalkSpeed != 8;
                    case ClientOption.UntargetSelf: return OptionsManager.Untarget;
                    case ClientOption.InfiniteRange: return OptionsManager.InfiniteRange;
                    case ClientOption.HidePlayers: return OptionsManager.HidePlayers;
                    case ClientOption.DisableAnimations: return OptionsManager.DisableAnimations;
                    case ClientOption.LagKiller: return OptionsManager.LagKiller;
                    case ClientOption.SkipCutscenes: return OptionsManager.SkipCutscenes;
                    case ClientOption.EnemyMagnet: return OptionsManager.EnemyMagnet;
                    default: return OptionsManager._antiAfk;
                }
            }, () => option == ClientOption.FastWalk ? simulatedSpeed != 8 : simulatedOptions.ContainsKey(option) && simulatedOptions[option], token);
        }
        public Task SetAsync(ClientOption option, bool enabled, CancellationToken token)
        {
            CheckOption(option);
            return ReadGame(() =>
            {
                switch (option)
                {
                    case ClientOption.FastWalk: OptionsManager.WalkSpeed = enabled ? 30 : 8; OptionsManager.SetWalkSpeed(); break;
                    case ClientOption.UntargetSelf: OptionsManager.Untarget = enabled; break;
                    case ClientOption.InfiniteRange: OptionsManager.InfiniteRange = enabled; break;
                    case ClientOption.HidePlayers: OptionsManager.HidePlayers = enabled; break;
                    case ClientOption.DisableAnimations: OptionsManager.DisableAnimations = enabled; break;
                    case ClientOption.LagKiller: OptionsManager.LagKiller = enabled; break;
                    case ClientOption.SkipCutscenes: OptionsManager.SkipCutscenes = enabled; break;
                    case ClientOption.EnemyMagnet: OptionsManager.EnemyMagnet = enabled; break;
                    case ClientOption.AntiAfk: OptionsManager._antiAfk = enabled; break;
                }
                OptionsManager.ReapplyAfterReload(session);
                return true;
            }, () => { simulatedOptions[option] = enabled; if (option == ClientOption.FastWalk) simulatedSpeed = enabled ? 30 : 8; return true; }, token);
        }
        public Task<int> GetWalkSpeedAsync(CancellationToken token) => ReadGame(() => OptionsManager.WalkSpeed, () => simulatedSpeed, token);
        public Task SetWalkSpeedAsync(int speed, CancellationToken token)
        {
            if (speed < 1 || speed > 100) throw new ArgumentOutOfRangeException(nameof(speed));
            return ReadGame(() => { OptionsManager.WalkSpeed = speed; OptionsManager.SetWalkSpeed();
                OptionsManager.ReapplyAfterReload(session); return true; }, () => { simulatedSpeed = speed; return true; }, token);
        }
    }
}
