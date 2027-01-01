using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Skua.Core.Backends;
using Skua.Core.Interfaces.Services;
using Skua.Core.Models;
using Skua.Core.Models.Auras;
using Skua.Core.Models.Factions;
using Skua.Core.Models.Items;
using Skua.Core.Models.Monsters;
using Skua.Core.Models.Players;
using Skua.Core.Models.Quests;
using Skua.Core.Models.Servers;
using Skua.Core.Models.Shops;
using Skua.Core.Models.Skills;
using Skua.Core.Options;

namespace Skua.Core.Interfaces
{
    public class IScriptInterfaceManager
    {
        public virtual void Initialize() { }
        public virtual Task StopTimerAsync() { return Task.CompletedTask; }
    }

    public class IScriptInterface
    {
        public static IScriptInterface Instance { get; protected set; }

        // Temel sinif guvenli varsayilanlar doner; gercek servisleri ScriptInterface saglar.
        public virtual IFlashUtil Flash { get { return null; } }
        public virtual IScriptStatus Manager { get { return null; } }
        public virtual IScriptAuto Auto { get { return null; } }
        public virtual IScriptBoost Boosts { get { return null; } }
        public virtual IScriptBotStats Stats { get { return null; } }
        public virtual IScriptSelfAuras Self { get { return null; } }
        public virtual IScriptTargetAuras Target { get { return null; } }
        public virtual IAuraMonitorService AuraMonitor { get { return null; } }
        public virtual IUltraBossHelper UltraBossHelper { get { return null; } }
        public virtual IScriptCombat Combat { get { return null; } }
        public virtual IScriptKill Kill { get { return null; } }
        public virtual IScriptHunt Hunt { get { return null; } }
        public virtual IScriptDrop Drops { get { return null; } }
        public virtual IScriptEvent Events { get { return null; } }
        public virtual IScriptFaction Reputation { get { return null; } }
        public virtual IScriptHouseInv House { get { return null; } }
        public virtual IScriptInventory Inventory { get { return null; } }
        public virtual IScriptTempInv TempInv { get { return null; } }
        public virtual IScriptBank Bank { get { return null; } }
        public virtual IScriptInventoryHelper InvHelper { get { return null; } }
        public virtual IScriptLite Lite { get { return null; } }
        public virtual IScriptOption Options { get { return null; } }
        public virtual IScriptMap Map { get { return null; } }
        public virtual IScriptMonster Monsters { get { return null; } }
        public virtual IScriptPlayer Player { get { return null; } }
        public virtual IScriptQuest Quests { get { return null; } }
        public virtual IScriptSend Send { get { return null; } }
        public virtual IScriptShop Shops { get { return null; } }
        public virtual IScriptSkill Skills { get { return null; } }
        public virtual IScriptWait Wait { get { return null; } }
        public virtual IScriptServers Servers { get { return null; } }
        public virtual IScriptHandlers Handlers { get { return null; } }
        public virtual ICaptureProxy GameProxy { get { return null; } }
        public virtual IScriptAccounts Accounts { get { return null; } }
        public virtual IScriptOptionContainer Config { get { return null; } }

        public virtual bool ShouldExit { get { return _shouldExit; } }
        public virtual Version Version { get { return DefaultVersion; } }
        public virtual Random Random
        {
            get
            {
                if (_random == null)
                    _random = new Random();

                return _random;
            }
            set { _random = value; }
        }

        /// <summary>Harness/host tarafindan atanabilen varsayilan surum.</summary>
        public static Version DefaultVersion { get; set; } = new Version(1, 0, 0, 0);

        /// <summary>Log ciktisini disariya aktarmak icin host buraya abone olur.</summary>
        public static Action<string> LogSink { get; set; }

        /// <summary>Son 5000 log satiri (teshis amacli).</summary>
        public static IReadOnlyList<string> LogHistory
        {
            get
            {
                lock (LogSync)
                    return LogHistoryInternal.ToArray();
            }
        }

        public static void ClearLogHistory()
        {
            lock (LogSync)
                LogHistoryInternal.Clear();
        }

        private const int MaxLogHistory = 5000;
        private static readonly object LogSync = new object();
        private static readonly List<string> LogHistoryInternal = new List<string>();
        private bool _shouldExit;
        private Random _random;

        public virtual void SellJunk() { }
        public virtual void Sleep(int ms)
        {
            if (ms > 0)
                Thread.Sleep(ms);
        }

        public virtual Task SleepAsync(int ms)
        {
            return ms > 0 ? Task.Delay(ms) : Task.CompletedTask;
        }

        public virtual void Stop(bool runScriptStoppingEvent = true)
        {
            _shouldExit = true;
        }

        public virtual Task StopAsync(bool runScriptStoppingEvent = true)
        {
            Stop(runScriptStoppingEvent);
            return Task.CompletedTask;
        }

        public virtual void Log(string message)
        {
            message = message ?? string.Empty;

            lock (LogSync)
            {
                LogHistoryInternal.Add(message);
                if (LogHistoryInternal.Count > MaxLogHistory)
                    LogHistoryInternal.RemoveAt(0);
            }

            Action<string> sink = LogSink;
            if (sink == null)
                return;

            try
            {
                sink(message);
            }
            catch (Exception)
            {
                // Host log cikisi betigi durdurmamali.
            }
        }

        public virtual Task Schedule(int delay, Action<IScriptInterface> action)
        {
            if (action == null)
                throw new ArgumentNullException(nameof(action));

            return ScheduleCore(delay, () =>
            {
                action(this);
                return Task.CompletedTask;
            });
        }

        public virtual Task Schedule(int delay, Func<IScriptInterface, Task> function)
        {
            if (function == null)
                throw new ArgumentNullException(nameof(function));

            return ScheduleCore(delay, () => function(this) ?? Task.CompletedTask);
        }

        public virtual bool? ShowMessageBox(string message, string caption, bool yesAndNo = false)
        {
            // Headless varsayilan: kullanici yaniti yok. Host override eder.
            return null;
        }

        public virtual DialogResult ShowMessageBox(string message, string caption, params string[] buttons)
        {
            return DialogResult.Cancelled;
        }

        private async Task ScheduleCore(int delay, Func<Task> body)
        {
            if (delay > 0)
                await Task.Delay(delay).ConfigureAwait(false);

            await body().ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Flash/ActiveX koprusu. Bu uyeler gercek Flash/ActiveX gerektirir; Grimoire ortaminda
    /// Flash calistirmak yasak oldugu icin sahte basari dondurulmez, net
    /// <see cref="NotSupportedException"/> firlatilir.
    /// </summary>
    public class IFlashUtil
    {
        private const string FlashNotSupported = "Flash/ActiveX gerektiren islem desteklenmiyor.";

        public delegate void FlashCallHandler(string function, params object[] args);

        public virtual event FlashCallHandler FlashCall
        {
            add { throw new NotSupportedException(FlashNotSupported); }
            remove { throw new NotSupportedException(FlashNotSupported); }
        }

        public virtual string Call(string function, params object[] args) { throw new NotSupportedException(FlashNotSupported); }
        public virtual T Call<T>(string function, params object[] args) { throw new NotSupportedException(FlashNotSupported); }
        public virtual object Call(string function, Type type, params object[] args) { throw new NotSupportedException(FlashNotSupported); }
        public virtual string GetGameObject(string path) { throw new NotSupportedException(FlashNotSupported); }
        public virtual T GetGameObject<T>(string path, T def = default(T)) { throw new NotSupportedException(FlashNotSupported); }
        public virtual void SetGameObject(string path, object value) { throw new NotSupportedException(FlashNotSupported); }
        public virtual string CallGameFunction(string path, params object[] args) { throw new NotSupportedException(FlashNotSupported); }
        public virtual T CallGameFunction<T>(string path, params object[] args) { throw new NotSupportedException(FlashNotSupported); }
        public virtual string GetArrayObject(string path, int index) { throw new NotSupportedException(FlashNotSupported); }
        public virtual T GetArrayObject<T>(string path, int index, T def = default(T)) { throw new NotSupportedException(FlashNotSupported); }
    }
    public class IFlashObject { }
    public class IFlashArray { }
    public class IScriptStatus
    {
        internal ISkuaBackend Backend { get; set; }

        public virtual string LoadedScript
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null || backend.Host == null ? string.Empty : backend.Host.LoadedScript ?? string.Empty;
            }
        }

        public virtual string CompiledScript
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null || backend.Host == null ? string.Empty : backend.Host.CompiledScript ?? string.Empty;
            }
        }

        public virtual Task RestartScriptAsync()
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Host == null)
                return Task.CompletedTask;

            return backend.Host.RestartScriptAsync(CancellationToken.None);
        }
    }
    public class IScriptManager { }
    public class IScriptAuto { }
    public class IScriptBoost
    {
        internal ISkuaBackend Backend { get; set; }

        private bool _enabled;
        private bool _useClassBoost;
        private bool _useExperienceBoost;
        private bool _useGoldBoost;
        private bool _useReputationBoost;
        private int _classBoostId;
        private int _experienceBoostId;
        private int _goldBoostId;
        private int _reputationBoostId;

        public virtual bool Enabled { get { return _enabled; } }

        public virtual int GetBoostID(BoostType boostType, bool searchBank = true)
        {
            switch (boostType)
            {
                case BoostType.Class: return _classBoostId;
                case BoostType.Experience: return _experienceBoostId;
                case BoostType.Gold: return _goldBoostId;
                case BoostType.Reputation: return _reputationBoostId;
                default: return 0;
            }
        }

        public virtual bool UseClassBoost { get { return _useClassBoost; } set { _useClassBoost = value; } }
        public virtual bool UseExperienceBoost { get { return _useExperienceBoost; } set { _useExperienceBoost = value; } }
        public virtual bool UseGoldBoost { get { return _useGoldBoost; } set { _useGoldBoost = value; } }
        public virtual bool UseReputationBoost { get { return _useReputationBoost; } set { _useReputationBoost = value; } }

        public virtual void SetClassBoostID(bool searchBank = true) { _classBoostId = FindBoostItem("Class", searchBank); }
        public virtual void SetExperienceBoostID(bool searchBank = true) { _experienceBoostId = FindBoostItem("Experience", searchBank); }
        public virtual void SetGoldBoostID(bool searchBank = true) { _goldBoostId = FindBoostItem("Gold", searchBank); }
        public virtual void SetReputationBoostID(bool searchBank = true) { _reputationBoostId = FindBoostItem("Reputation", searchBank); }

        public virtual void Start() { _enabled = true; }
        public virtual void Stop() { _enabled = false; }

        private int FindBoostItem(string kind, bool searchBank)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Inventory == null)
                return 0;

            int id = FindBoostItem(backend.Inventory.GetItems(InventoryKind.Inventory), kind);
            if (id > 0)
                return id;

            if (searchBank)
                return FindBoostItem(backend.Inventory.GetItems(InventoryKind.Bank), kind);

            return 0;
        }

        private static int FindBoostItem(List<InventoryItem> items, string kind)
        {
            if (items == null)
                return 0;

            foreach (InventoryItem item in items)
            {
                if (item == null || string.IsNullOrEmpty(item.Name))
                    continue;

                if (item.Name.IndexOf(kind, StringComparison.OrdinalIgnoreCase) >= 0 &&
                    item.Name.IndexOf("Boost", StringComparison.OrdinalIgnoreCase) >= 0)
                    return item.ID;
            }

            return 0;
        }
    }
    public class IScriptBotStats { }
    public class IScriptAuras
    {
        internal ISkuaBackend Backend { get; set; }

        private bool IsSelfSubject
        {
            get { return !(this is IScriptTargetAuras); }
        }

        private List<Aura> CurrentAuras
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Auras == null)
                    return new List<Aura>();

                return backend.Auras.GetAuras(IsSelfSubject) ?? new List<Aura>();
            }
        }

        public virtual List<Aura> Auras { get { return CurrentAuras; } }

        public virtual bool HasActiveAura(string auraName)
        {
            return FindAura(auraName) != null;
        }

        public virtual Aura GetAura(string auraName)
        {
            return FindAura(auraName);
        }

        public virtual float GetAuraValue(string auraName)
        {
            Aura aura = FindAura(auraName);
            return aura == null ? 0f : aura.Value;
        }

        public virtual bool TryGetAura(string auraName, out Aura aura)
        {
            aura = FindAura(auraName);
            return aura != null;
        }

        public virtual string GetMonsterAura(string monsterName)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Auras == null)
                return string.Empty;

            return backend.Auras.GetMonsterAura(monsterName) ?? string.Empty;
        }

        public virtual string GetMonsterAura(int monID)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Auras == null)
                return string.Empty;

            return backend.Auras.GetMonsterAura(monID) ?? string.Empty;
        }

        private Aura FindAura(string auraName)
        {
            if (string.IsNullOrEmpty(auraName))
                return null;

            foreach (Aura aura in CurrentAuras)
            {
                if (aura != null && string.Equals(aura.Name, auraName, StringComparison.OrdinalIgnoreCase))
                    return aura;
            }

            return null;
        }
    }
    public class IScriptSelfAuras : IScriptAuras { }
    public class IScriptTargetAuras : IScriptAuras { }
    public class IUltraBossHelper
    {
        internal ISkuaBackend Backend { get; set; }

        private bool _counterAttackEnabled;

        public virtual void EnableCounterAttack()
        {
            _counterAttackEnabled = true;
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Combat != null)
                backend.Combat.SetCounterAttack(true);
        }

        public virtual void DisableCounterAttack()
        {
            _counterAttackEnabled = false;
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Combat != null)
                backend.Combat.SetCounterAttack(false);
        }

        internal bool CounterAttackEnabled { get { return _counterAttackEnabled; } }
    }
    public class IScriptCombat
    {
        internal ISkuaBackend Backend { get; set; }

        private bool _stopAttacking;

        private ICombatBackend Combat
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null ? null : backend.Combat;
            }
        }

        public virtual bool StopAttacking
        {
            get { ICombatBackend c = Combat; return c == null ? _stopAttacking : c.StopAttacking; }
            set
            {
                _stopAttacking = value;
                ICombatBackend c = Combat;
                if (c != null)
                    c.StopAttacking = value;
            }
        }

        public virtual bool Attack(int id)
        {
            ICombatBackend c = Combat;
            return c != null && c.Attack(id);
        }

        public virtual bool Attack(Monster monster)
        {
            return monster != null && Attack(monster.ID);
        }

        public virtual bool Attack(string name)
        {
            Monster monster = FindMonsterByName(name);
            return monster != null && Attack(monster.ID);
        }

        public virtual bool AttackPlayer(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            ICombatBackend c = Combat;
            return c != null && c.AttackPlayer(name);
        }

        public virtual void CancelAutoAttack()
        {
            ICombatBackend c = Combat;
            if (c != null)
                c.CancelAutoAttack();
        }

        public virtual void CancelTarget()
        {
            ICombatBackend c = Combat;
            if (c != null)
                c.CancelTarget();
        }

        public virtual void Exit()
        {
            ICombatBackend c = Combat;
            if (c != null)
                c.Exit();
        }

        private Monster FindMonsterByName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            ISkuaBackend backend = Backend;
            if (backend == null || backend.Monsters == null)
                return null;

            List<Monster> monsters = backend.Monsters.GetCurrentMonsters();
            Monster found = FindIn(monsters, name);
            if (found != null)
                return found;

            return FindIn(backend.Monsters.GetMapMonsters(), name);
        }

        private static Monster FindIn(List<Monster> monsters, string name)
        {
            if (monsters == null)
                return null;

            foreach (Monster monster in monsters)
            {
                if (monster != null && string.Equals(monster.Name, name, StringComparison.OrdinalIgnoreCase))
                    return monster;
            }

            return null;
        }
    }
    public class IScriptKill
    {
        internal ISkuaBackend Backend { get; set; }

        public virtual void Monster(Monster monster)
        {
            if (monster != null)
                Monster(monster.ID);
        }

        public virtual void Monster(Monster monster, CancellationToken? token)
        {
            if (IsCanceled(token))
                return;

            Monster(monster);
        }

        public virtual void Monster(string name)
        {
            int id = ResolveMonsterId(name);
            if (id > 0)
                Monster(id);
        }

        public virtual void Monster(string name, CancellationToken? token)
        {
            if (IsCanceled(token))
                return;

            Monster(name);
        }

        public virtual void Monster(int id)
        {
            if (id <= 0)
                return;

            ISkuaBackend backend = Backend;
            if (backend != null && backend.Combat != null)
                backend.Combat.Attack(id);
        }

        public virtual void Monster(int id, CancellationToken? token)
        {
            if (IsCanceled(token))
                return;

            Monster(id);
        }

        private static bool IsCanceled(CancellationToken? token)
        {
            return token.HasValue && token.Value.IsCancellationRequested;
        }

        private int ResolveMonsterId(string name)
        {
            if (string.IsNullOrEmpty(name))
                return 0;

            ISkuaBackend backend = Backend;
            if (backend == null || backend.Monsters == null)
                return 0;

            int id = FindMonsterId(backend.Monsters.GetCurrentMonsters(), name);
            if (id > 0)
                return id;

            return FindMonsterId(backend.Monsters.GetMapMonsters(), name);
        }

        private static int FindMonsterId(List<Monster> monsters, string name)
        {
            if (monsters == null)
                return 0;

            foreach (Monster monster in monsters)
            {
                if (monster != null && string.Equals(monster.Name, name, StringComparison.OrdinalIgnoreCase))
                    return monster.ID;
            }

            return 0;
        }
    }
    public class IScriptHunt
    {
        internal ISkuaBackend Backend { get; set; }

        public virtual void ForItem(string name, string item, int quantity, bool tempItem = false)
        {
            if (quantity <= 0 || string.IsNullOrEmpty(item))
                return;

            if (HasItem(item, quantity, tempItem))
                return;

            AttackMonster(name);
        }

        public virtual void ForItem(IEnumerable<string> names, string item, int quantity, bool tempItem = false)
        {
            if (names == null || quantity <= 0 || string.IsNullOrEmpty(item))
                return;

            foreach (string name in names)
            {
                if (HasItem(item, quantity, tempItem))
                    return;

                AttackMonster(name);
            }
        }

        public virtual void Monster(Monster monster)
        {
            if (monster != null)
                AttackMonster(monster.ID);
        }

        public virtual void Monster(Monster monster, CancellationToken? token)
        {
            if (IsCanceled(token))
                return;

            Monster(monster);
        }

        public virtual void Monster(string name)
        {
            int id = ResolveMonsterId(name);
            if (id > 0)
                AttackMonster(id);
        }

        public virtual void Monster(string name, CancellationToken? token)
        {
            if (IsCanceled(token))
                return;

            Monster(name);
        }

        public virtual void Monster(int id)
        {
            AttackMonster(id);
        }

        public virtual void Monster(int id, CancellationToken? token)
        {
            if (IsCanceled(token))
                return;

            AttackMonster(id);
        }

        private static bool IsCanceled(CancellationToken? token)
        {
            return token.HasValue && token.Value.IsCancellationRequested;
        }

        private bool HasItem(string item, int quantity, bool tempItem)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Inventory == null)
                return false;

            List<InventoryItem> items = backend.Inventory.GetItems(tempItem ? InventoryKind.Temp : InventoryKind.Inventory);
            ItemBase found = InventoryLogic.FindByName(items, item);
            return found != null && found.Quantity >= quantity;
        }

        private void AttackMonster(string name)
        {
            int id = ResolveMonsterId(name);
            if (id > 0)
                AttackMonster(id);
        }

        private void AttackMonster(int id)
        {
            if (id <= 0)
                return;

            ISkuaBackend backend = Backend;
            if (backend != null && backend.Combat != null)
                backend.Combat.Attack(id);
        }

        private int ResolveMonsterId(string name)
        {
            if (string.IsNullOrEmpty(name))
                return 0;

            ISkuaBackend backend = Backend;
            if (backend == null || backend.Monsters == null)
                return 0;

            int id = FindMonsterId(backend.Monsters.GetCurrentMonsters(), name);
            if (id > 0)
                return id;

            return FindMonsterId(backend.Monsters.GetMapMonsters(), name);
        }

        private static int FindMonsterId(List<Monster> monsters, string name)
        {
            if (monsters == null)
                return 0;

            foreach (Monster monster in monsters)
            {
                if (monster != null && string.Equals(monster.Name, name, StringComparison.OrdinalIgnoreCase))
                    return monster.ID;
            }

            return 0;
        }
    }

    public class IScriptDrop
    {
        internal ISkuaBackend Backend { get; set; }

        private readonly HashSet<string> _names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<int> _ids = new HashSet<int>();
        private bool _rejectElse;
        private bool _running;

        private List<ItemBase> CurrentDropItems
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Drops == null)
                    return new List<ItemBase>();

                return backend.Drops.GetCurrentDrops() ?? new List<ItemBase>();
            }
        }

        public virtual IEnumerable<string> CurrentDrops
        {
            get
            {
                var names = new List<string>();
                foreach (ItemBase item in CurrentDropItems)
                {
                    if (item != null && item.Name != null)
                        names.Add(item.Name);
                }

                return names;
            }
        }

        public virtual IEnumerable<ItemBase> CurrentDropInfos { get { return new List<ItemBase>(CurrentDropItems); } }
        public virtual bool RejectElse { get { return _rejectElse; } set { _rejectElse = value; } }
        public virtual IEnumerable<string> ToPickup { get { return new List<string>(_names); } }
        public virtual IEnumerable<int> ToPickupIDs { get { return new List<int>(_ids); } }

        public virtual void Add(params string[] names)
        {
            if (names == null)
                return;

            foreach (string name in names)
            {
                if (!string.IsNullOrEmpty(name))
                    _names.Add(name);
            }
        }

        public virtual void Add(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                _ids.Add(id);
        }

        public virtual void Remove(params string[] names)
        {
            if (names == null)
                return;

            foreach (string name in names)
            {
                if (name != null)
                    _names.Remove(name);
            }
        }

        public virtual void Remove(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                _ids.Remove(id);
        }

        public virtual void Start()
        {
            _running = true;
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Drops != null)
                backend.Drops.Start();
        }

        public virtual void Stop()
        {
            _running = false;
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Drops != null)
                backend.Drops.Stop();
        }

        public virtual Task StopAsync()
        {
            Stop();
            return Task.CompletedTask;
        }

        public virtual void Clear()
        {
            _names.Clear();
            _ids.Clear();
            _rejectElse = false;
        }

        public virtual bool Exists(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            foreach (ItemBase item in CurrentDropItems)
            {
                if (item != null && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        public virtual bool Exists(int id)
        {
            foreach (ItemBase item in CurrentDropItems)
            {
                if (item != null && item.ID == id)
                    return true;
            }

            return false;
        }

        public virtual void Pickup(string name)
        {
            if (string.IsNullOrEmpty(name))
                return;

            ISkuaBackend backend = Backend;
            if (backend != null && backend.Drops != null)
                backend.Drops.Pickup(name);
        }

        public virtual void Pickup(int id)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Drops != null)
                backend.Drops.Pickup(id);
        }

        public virtual void Pickup(params string[] names)
        {
            if (names == null)
                return;

            foreach (string name in names)
                Pickup(name);
        }

        public virtual void Pickup(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                Pickup(id);
        }

        public virtual void RejectExcept(params string[] names)
        {
            _names.Clear();
            _ids.Clear();
            _rejectElse = true;
            Add(names);
        }

        public virtual void RejectExcept(params int[] ids)
        {
            _names.Clear();
            _ids.Clear();
            _rejectElse = true;
            Add(ids);
        }

        internal bool IsRunning { get { return _running; } }
    }

    public delegate void MonsterKilledEventHandler(int mapId);
    public delegate void QuestTurnInEventHandler(int questId);
    public delegate void MapChangedEventHandler(string map);
    public delegate void CellChangedEventHandler(string map, string cell, string pad);
    public delegate void ExtensionPacketEventHandler(dynamic packet);
    public delegate void AFKEventHandler();
    public delegate void ItemDroppedHandler(ItemBase item, bool addedToInv, int quantityNow);
    public delegate void RunToAreaHandler(string zone);
    public delegate bool ScriptStoppingHandler(Exception exception);

    public class IScriptEvent
    {
        internal ISkuaBackend Backend { get; set; }

        private MonsterKilledEventHandler _monsterKilled;
        private QuestTurnInEventHandler _questTurnedIn;
        private MapChangedEventHandler _mapChanged;
        private CellChangedEventHandler _cellChanged;
        private ExtensionPacketEventHandler _extensionPacketReceived;
        private AFKEventHandler _playerAFK;
        private ItemDroppedHandler _itemDropped;
        private RunToAreaHandler _runToArea;
        private ScriptStoppingHandler _scriptStopping;

        public virtual event MonsterKilledEventHandler MonsterKilled
        {
            add { _monsterKilled += value; }
            remove { _monsterKilled -= value; }
        }
        public virtual event QuestTurnInEventHandler QuestTurnedIn
        {
            add { _questTurnedIn += value; }
            remove { _questTurnedIn -= value; }
        }
        public virtual event MapChangedEventHandler MapChanged
        {
            add { _mapChanged += value; }
            remove { _mapChanged -= value; }
        }
        public virtual event CellChangedEventHandler CellChanged
        {
            add { _cellChanged += value; }
            remove { _cellChanged -= value; }
        }
        public virtual event ExtensionPacketEventHandler ExtensionPacketReceived
        {
            add { _extensionPacketReceived += value; }
            remove { _extensionPacketReceived -= value; }
        }
        public virtual event AFKEventHandler PlayerAFK
        {
            add { _playerAFK += value; }
            remove { _playerAFK -= value; }
        }
        public virtual event ItemDroppedHandler ItemDropped
        {
            add { _itemDropped += value; }
            remove { _itemDropped -= value; }
        }
        public virtual event RunToAreaHandler RunToArea
        {
            add { _runToArea += value; }
            remove { _runToArea -= value; }
        }
        public virtual event ScriptStoppingHandler ScriptStopping
        {
            add { _scriptStopping += value; }
            remove { _scriptStopping -= value; }
        }

        // Host veya arka uc olaylari bu metotlarla tetikler.
        public virtual void RaiseMonsterKilled(int mapId) { InvokeSafely(_monsterKilled, mapId); }
        public virtual void RaiseQuestTurnedIn(int questId) { InvokeSafely(_questTurnedIn, questId); }
        public virtual void RaiseMapChanged(string map) { InvokeSafely(_mapChanged, map); }
        public virtual void RaiseCellChanged(string map, string cell, string pad) { InvokeSafely(_cellChanged, map, cell, pad); }
        public virtual void RaiseExtensionPacketReceived(object packet) { InvokeSafely(_extensionPacketReceived, packet); }
        public virtual void RaisePlayerAFK() { InvokeSafely(_playerAFK); }
        public virtual void RaiseItemDropped(ItemBase item, bool addedToInv, int quantityNow) { InvokeSafely(_itemDropped, item, addedToInv, quantityNow); }
        public virtual void RaiseRunToArea(string zone) { InvokeSafely(_runToArea, zone); }

        public virtual bool RaiseScriptStopping(Exception exception)
        {
            bool result = true;
            if (_scriptStopping == null)
                return result;

            foreach (Delegate single in _scriptStopping.GetInvocationList())
            {
                try
                {
                    object value = single.DynamicInvoke(exception);
                    if (value is bool && !(bool)value)
                        result = false;
                }
                catch (Exception)
                {
                    // Olay isleyicisi host/betik akisini durdurmamali.
                }
            }

            return result;
        }

        private static void InvokeSafely(Delegate handler, params object[] args)
        {
            if (handler == null)
                return;

            foreach (Delegate single in handler.GetInvocationList())
            {
                try
                {
                    single.DynamicInvoke(args);
                }
                catch (Exception)
                {
                    // Olay isleyicisi istisnasi diger isleyicileri engellememeli.
                }
            }
        }
    }
    public class IScriptFaction
    {
        internal ISkuaBackend Backend { get; set; }

        public virtual List<Faction> FactionList
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Factions == null)
                    return new List<Faction>();

                return backend.Factions.GetFactions() ?? new List<Faction>();
            }
        }

        public virtual int GetRank(string name)
        {
            if (string.IsNullOrEmpty(name))
                return 0;

            foreach (Faction faction in FactionList)
            {
                if (faction != null && string.Equals(faction.Name, name, StringComparison.OrdinalIgnoreCase))
                    return faction.Rank;
            }

            return 0;
        }

        public virtual int GetRank(int id)
        {
            foreach (Faction faction in FactionList)
            {
                if (faction != null && faction.ID == id)
                    return faction.Rank;
            }

            return 0;
        }

        public virtual bool HasRank(string name, int rank = 1)
        {
            return GetRank(name) >= rank;
        }

        public virtual bool HasRank(int id, int rank = 1)
        {
            return GetRank(id) >= rank;
        }
    }
    public class IScriptHouseInv
    {
        internal ISkuaBackend Backend { get; set; }

        private List<InventoryItem> CurrentItems { get { return InventoryLogic.Items(Backend, InventoryKind.House); } }

        public virtual List<InventoryItem> Items { get { return CurrentItems; } }
        public virtual int Slots { get { return InventoryLogic.Slots(Backend, InventoryKind.House); } }
        public virtual int UsedSlots { get { return CurrentItems.Count; } }
        public virtual int FreeSlots { get { return Math.Max(0, Slots - UsedSlots); } }

        public virtual bool Contains(string name, int quantity = 1) { return InventoryLogic.Contains(CurrentItems, name, quantity); }
        public virtual bool Contains(int id, int quantity = 1) { return InventoryLogic.Contains(CurrentItems, id, quantity); }
        public virtual bool TryGetItem(string name, out InventoryItem item)
        {
            item = InventoryLogic.FindByName(CurrentItems, name) as InventoryItem;
            return item != null;
        }
        public virtual bool TryGetItem(int id, out InventoryItem item)
        {
            item = InventoryLogic.FindById(CurrentItems, id) as InventoryItem;
            return item != null;
        }
        public virtual InventoryItem GetItem(string name) { return InventoryLogic.FindByName(CurrentItems, name) as InventoryItem; }
        public virtual InventoryItem GetItem(int id) { return InventoryLogic.FindById(CurrentItems, id) as InventoryItem; }
        public virtual int GetQuantity(string name) { return InventoryLogic.Quantity(CurrentItems, name); }
        public virtual int GetQuantity(int id) { return InventoryLogic.Quantity(CurrentItems, id); }
        public virtual bool IsMaxStack(string name) { return InventoryLogic.IsMaxStack(CurrentItems, name); }
        public virtual bool IsMaxStack(int id) { return InventoryLogic.IsMaxStack(CurrentItems, id); }
        public virtual bool IsEquipped(string name) { return InventoryLogic.IsEquipped(CurrentItems, name); }
        public virtual bool IsEquipped(int id) { return InventoryLogic.IsEquipped(CurrentItems, id); }

        public virtual bool EnsureToBank(string name)
        {
            if (InventoryLogic.FindByName(InventoryLogic.Items(Backend, InventoryKind.Bank), name) != null)
                return true;

            InventoryItem item = InventoryLogic.FindByName(CurrentItems, name) as InventoryItem;
            if (item == null)
                return false;

            return MoveToBank(item.ID);
        }

        public virtual bool EnsureToBank(int id)
        {
            if (InventoryLogic.FindById(InventoryLogic.Items(Backend, InventoryKind.Bank), id) != null)
                return true;

            InventoryItem item = InventoryLogic.FindById(CurrentItems, id) as InventoryItem;
            if (item == null)
                return false;

            return MoveToBank(item.ID);
        }

        public virtual void EnsureToBank(params string[] names)
        {
            if (names == null)
                return;

            foreach (string name in names)
                EnsureToBank(name);
        }

        public virtual void EnsureToBank(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                EnsureToBank(id);
        }

        private bool MoveToBank(int itemId)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Inventory == null)
                return false;

            backend.Inventory.MoveHouseToBank(itemId);
            return true;
        }
    }

    public class IScriptInventory
    {
        internal ISkuaBackend Backend { get; set; }

        private List<InventoryItem> CurrentItems
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Inventory == null)
                    return new List<InventoryItem>();

                return backend.Inventory.GetItems(InventoryKind.Inventory) ?? new List<InventoryItem>();
            }
        }

        private List<InventoryItem> BankItems
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Inventory == null)
                    return new List<InventoryItem>();

                return backend.Inventory.GetItems(InventoryKind.Bank) ?? new List<InventoryItem>();
            }
        }

        public virtual List<InventoryItem> Items { get { return CurrentItems; } }
        public virtual int Slots
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null || backend.Inventory == null ? 0 : backend.Inventory.GetSlots(InventoryKind.Inventory);
            }
        }
        public virtual int UsedSlots { get { return CurrentItems.Count; } }
        public virtual int FreeSlots { get { return Math.Max(0, Slots - UsedSlots); } }

        public virtual bool Contains(string name, int quantity = 1)
        {
            InventoryItem item = FindByName(CurrentItems, name);
            return item != null && item.Quantity >= quantity;
        }

        public virtual bool Contains(int id, int quantity = 1)
        {
            InventoryItem item = FindById(CurrentItems, id);
            return item != null && item.Quantity >= quantity;
        }

        public virtual bool TryGetItem(string name, out InventoryItem item)
        {
            item = FindByName(CurrentItems, name);
            return item != null;
        }

        public virtual bool TryGetItem(int id, out InventoryItem item)
        {
            item = FindById(CurrentItems, id);
            return item != null;
        }

        public virtual InventoryItem GetItem(string name)
        {
            return FindByName(CurrentItems, name);
        }

        public virtual InventoryItem GetItem(int id)
        {
            return FindById(CurrentItems, id);
        }

        public virtual int GetQuantity(string name)
        {
            InventoryItem item = FindByName(CurrentItems, name);
            return item == null ? 0 : item.Quantity;
        }

        public virtual int GetQuantity(int id)
        {
            InventoryItem item = FindById(CurrentItems, id);
            return item == null ? 0 : item.Quantity;
        }

        public virtual bool IsMaxStack(string name)
        {
            InventoryItem item = FindByName(CurrentItems, name);
            return item != null && item.MaxStack > 0 && item.Quantity >= item.MaxStack;
        }

        public virtual bool IsMaxStack(int id)
        {
            InventoryItem item = FindById(CurrentItems, id);
            return item != null && item.MaxStack > 0 && item.Quantity >= item.MaxStack;
        }

        public virtual bool IsEquipped(string name)
        {
            InventoryItem item = FindByName(CurrentItems, name);
            return item != null && item.Equipped;
        }

        public virtual bool IsEquipped(int id)
        {
            InventoryItem item = FindById(CurrentItems, id);
            return item != null && item.Equipped;
        }

        public virtual bool EnsureToBank(string name)
        {
            if (FindByName(BankItems, name) != null)
                return true;

            return ToBank(name);
        }

        public virtual bool EnsureToBank(int id)
        {
            if (FindById(BankItems, id) != null)
                return true;

            return ToBank(id);
        }

        public virtual void EnsureToBank(params string[] names)
        {
            if (names == null)
                return;

            foreach (string name in names)
                EnsureToBank(name);
        }

        public virtual void EnsureToBank(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                EnsureToBank(id);
        }

        public virtual void EquipItem(int id)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Inventory != null)
                backend.Inventory.EquipItem(id);
        }

        public virtual void EquipItem(string name)
        {
            InventoryItem item = FindByName(CurrentItems, name);
            if (item != null)
                EquipItem(item.ID);
        }

        public virtual bool ToBank(string name)
        {
            InventoryItem item = FindByName(CurrentItems, name);
            if (item == null)
                return false;

            return ToBank(item);
        }

        public virtual bool ToBank(int id)
        {
            InventoryItem item = FindById(CurrentItems, id);
            if (item == null)
                return false;

            return ToBank(item);
        }

        public virtual bool ToBank(InventoryItem item)
        {
            if (item == null)
                return false;

            ISkuaBackend backend = Backend;
            if (backend == null || backend.Inventory == null)
                return false;

            backend.Inventory.MoveToBank(item.ID);
            return true;
        }

        public virtual void ToBank(params string[] names)
        {
            if (names == null)
                return;

            foreach (string name in names)
                ToBank(name);
        }

        public virtual void ToBank(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                ToBank(id);
        }

        public virtual void EquipUsableItem(int id)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Inventory != null)
                backend.Inventory.EquipUsableItem(id);
        }

        public virtual void EquipUsableItem(string name)
        {
            InventoryItem item = FindByName(CurrentItems, name);
            if (item != null)
                EquipUsableItem(item.ID);
        }

        public virtual void EquipUsableItem(InventoryItem item)
        {
            if (item != null)
                EquipUsableItem(item.ID);
        }

        public virtual bool IsFavorited(int itemId)
        {
            ISkuaBackend backend = Backend;
            return backend != null && backend.Inventory != null && backend.Inventory.IsFavorited(itemId);
        }

        private static InventoryItem FindByName(List<InventoryItem> items, string name)
        {
            if (items == null || string.IsNullOrEmpty(name))
                return null;

            foreach (InventoryItem item in items)
            {
                if (item != null && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return null;
        }

        private static InventoryItem FindById(List<InventoryItem> items, int id)
        {
            if (items == null)
                return null;

            foreach (InventoryItem item in items)
            {
                if (item != null && item.ID == id)
                    return item;
            }

            return null;
        }
    }

    public class IScriptTempInv
    {
        internal ISkuaBackend Backend { get; set; }

        private List<ItemBase> CurrentItems { get { return InventoryLogic.BaseItems(Backend, InventoryKind.Temp); } }

        public virtual List<ItemBase> Items { get { return CurrentItems; } }

        public virtual bool Contains(string name, int quantity = 1) { return InventoryLogic.Contains(CurrentItems, name, quantity); }
        public virtual bool Contains(int id, int quantity = 1) { return InventoryLogic.Contains(CurrentItems, id, quantity); }
        public virtual bool TryGetItem(string name, out ItemBase item)
        {
            item = InventoryLogic.FindByName(CurrentItems, name);
            return item != null;
        }
        public virtual bool TryGetItem(int id, out ItemBase item)
        {
            item = InventoryLogic.FindById(CurrentItems, id);
            return item != null;
        }
        public virtual ItemBase GetItem(string name) { return InventoryLogic.FindByName(CurrentItems, name); }
        public virtual ItemBase GetItem(int id) { return InventoryLogic.FindById(CurrentItems, id); }
        public virtual int GetQuantity(string name) { return InventoryLogic.Quantity(CurrentItems, name); }
        public virtual int GetQuantity(int id) { return InventoryLogic.Quantity(CurrentItems, id); }
        public virtual bool IsMaxStack(string name) { return InventoryLogic.IsMaxStack(CurrentItems, name); }
        public virtual bool IsMaxStack(int id) { return InventoryLogic.IsMaxStack(CurrentItems, id); }
    }

    public class IScriptBank
    {
        internal ISkuaBackend Backend { get; set; }

        private bool _loaded;
        private List<InventoryItem> CurrentItems { get { return InventoryLogic.Items(Backend, InventoryKind.Bank); } }

        public virtual List<InventoryItem> Items { get { return CurrentItems; } }
        public virtual int Slots { get { return InventoryLogic.Slots(Backend, InventoryKind.Bank); } }
        public virtual int UsedSlots { get { return CurrentItems.Count; } }
        public virtual int FreeSlots { get { return Math.Max(0, Slots - UsedSlots); } }
        public virtual bool Loaded
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend != null && backend.Inventory != null)
                    return backend.Inventory.IsBankLoaded;

                return _loaded;
            }
            set { _loaded = value; }
        }

        public virtual bool Contains(string name, int quantity = 1) { return InventoryLogic.Contains(CurrentItems, name, quantity); }
        public virtual bool Contains(int id, int quantity = 1) { return InventoryLogic.Contains(CurrentItems, id, quantity); }
        public virtual bool TryGetItem(string name, out InventoryItem item)
        {
            item = InventoryLogic.FindByName(CurrentItems, name) as InventoryItem;
            return item != null;
        }
        public virtual bool TryGetItem(int id, out InventoryItem item)
        {
            item = InventoryLogic.FindById(CurrentItems, id) as InventoryItem;
            return item != null;
        }
        public virtual InventoryItem GetItem(string name) { return InventoryLogic.FindByName(CurrentItems, name) as InventoryItem; }
        public virtual InventoryItem GetItem(int id) { return InventoryLogic.FindById(CurrentItems, id) as InventoryItem; }
        public virtual int GetQuantity(string name) { return InventoryLogic.Quantity(CurrentItems, name); }
        public virtual int GetQuantity(int id) { return InventoryLogic.Quantity(CurrentItems, id); }
        public virtual bool IsMaxStack(string name) { return InventoryLogic.IsMaxStack(CurrentItems, name); }
        public virtual bool IsMaxStack(int id) { return InventoryLogic.IsMaxStack(CurrentItems, id); }

        public virtual void Open()
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Inventory != null)
                backend.Inventory.OpenBank();
        }

        public virtual void Load(bool waitForLoad = true)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Inventory != null)
                backend.Inventory.LoadBank(waitForLoad);
        }

        public virtual bool EnsureToInventory(string name, bool loadBank = true)
        {
            if (InventoryLogic.Contains(InventoryLogic.Items(Backend, InventoryKind.Inventory), name, 1))
                return true;

            if (loadBank)
            {
                Open();
                Load();
            }

            return ToInventory(name);
        }

        public virtual bool EnsureToInventory(int id, bool loadBank = true)
        {
            if (InventoryLogic.Contains(InventoryLogic.Items(Backend, InventoryKind.Inventory), id, 1))
                return true;

            if (loadBank)
            {
                Open();
                Load();
            }

            return ToInventory(id);
        }

        public virtual void EnsureToInventory(bool loadBank, params string[] names)
        {
            if (names == null)
                return;

            foreach (string name in names)
                EnsureToInventory(name, loadBank);
        }

        public virtual void EnsureToInventory(bool loadBank, params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                EnsureToInventory(id, loadBank);
        }

        public virtual bool ToInventory(string name)
        {
            InventoryItem item = InventoryLogic.FindByName(CurrentItems, name) as InventoryItem;
            return item != null && ToInventory(item);
        }

        public virtual bool ToInventory(int id)
        {
            InventoryItem item = InventoryLogic.FindById(CurrentItems, id) as InventoryItem;
            return item != null && ToInventory(item);
        }

        public virtual bool ToInventory(InventoryItem item)
        {
            if (item == null)
                return false;

            ISkuaBackend backend = Backend;
            if (backend == null || backend.Inventory == null)
                return false;

            backend.Inventory.MoveToInventory(item.ID);
            return true;
        }

        public virtual void ToInventory(params string[] names)
        {
            if (names == null)
                return;

            foreach (string name in names)
                ToInventory(name);
        }

        public virtual void ToInventory(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                ToInventory(id);
        }
    }
    public class IScriptInventoryHelper { }
    public class IScriptLite
    {
        private bool _characterSelectScreen;
        private bool _customDropsUI;
        private bool _questLogTurnIns;
        private bool _chatUI;
        private bool _aurasUI;
        private bool _disableSoundFx;
        private bool _visualSkillCooldowns;
        private bool _disableAuraAnimations;
        private bool _disableDamageStrobe;
        private bool _disableMonsterAnimation;
        private bool _disableRedWarning;
        private bool _disableSelfAnimation;
        private bool _disableSkillAnimation;
        private bool _disableWeaponAnimation;
        private bool _quantityWarnings;
        private bool _freezeMonsterPosition;
        private bool _reacceptQuest;
        private bool _showMonsterType;
        private bool _smoothBackground;
        private bool _untargetDead;
        private bool _untargetSelf;
        private bool _hidePlayers;

        public virtual bool CharacterSelectScreen { get { return _characterSelectScreen; } set { _characterSelectScreen = value; } }
        public virtual bool CustomDropsUI { get { return _customDropsUI; } set { _customDropsUI = value; } }
        public virtual bool QuestLogTurnIns { get { return _questLogTurnIns; } set { _questLogTurnIns = value; } }
        public virtual bool ChatUI { get { return _chatUI; } set { _chatUI = value; } }
        public virtual bool AurasUI { get { return _aurasUI; } set { _aurasUI = value; } }
        public virtual bool DisableSoundFx { get { return _disableSoundFx; } set { _disableSoundFx = value; } }
        public virtual bool VisualSkillCooldowns { get { return _visualSkillCooldowns; } set { _visualSkillCooldowns = value; } }
        public virtual bool DisableAuraAnimations { get { return _disableAuraAnimations; } set { _disableAuraAnimations = value; } }
        public virtual bool DisableDamageStrobe { get { return _disableDamageStrobe; } set { _disableDamageStrobe = value; } }
        public virtual bool DisableMonsterAnimation { get { return _disableMonsterAnimation; } set { _disableMonsterAnimation = value; } }
        public virtual bool DisableRedWarning { get { return _disableRedWarning; } set { _disableRedWarning = value; } }
        public virtual bool DisableSelfAnimation { get { return _disableSelfAnimation; } set { _disableSelfAnimation = value; } }
        public virtual bool DisableSkillAnimation { get { return _disableSkillAnimation; } set { _disableSkillAnimation = value; } }
        public virtual bool DisableWeaponAnimation { get { return _disableWeaponAnimation; } set { _disableWeaponAnimation = value; } }
        public virtual bool QuantityWarnings { get { return _quantityWarnings; } set { _quantityWarnings = value; } }
        public virtual bool FreezeMonsterPosition { get { return _freezeMonsterPosition; } set { _freezeMonsterPosition = value; } }
        public virtual bool ReacceptQuest { get { return _reacceptQuest; } set { _reacceptQuest = value; } }
        public virtual bool ShowMonsterType { get { return _showMonsterType; } set { _showMonsterType = value; } }
        public virtual bool SmoothBackground { get { return _smoothBackground; } set { _smoothBackground = value; } }
        public virtual bool UntargetDead { get { return _untargetDead; } set { _untargetDead = value; } }
        public virtual bool UntargetSelf { get { return _untargetSelf; } set { _untargetSelf = value; } }
        public virtual bool HidePlayers { get { return _hidePlayers; } set { _hidePlayers = value; } }
    }
    public class IScriptOption
    {
        private bool _rejectAllDrops;
        private bool _aggroAllMonsters;
        private bool _aggroMonsters;
        private bool _attackWithoutTarget;
        private bool _autoRelogin;
        private bool _autoReloginAny;
        private bool _retryRelogin;
        private string _customGuild = string.Empty;
        private string _customName = string.Empty;
        private bool _hidePlayers;
        private int _huntDelay;
        private bool _infiniteRange;
        private bool _lagKiller;
        private string _reloginServer = string.Empty;
        private bool _privateRooms;
        private bool _restPackets;
        private bool _safeRelogin;
        private bool _safeTimings;
        private int _setFPS;
        private bool _skipCutscenes;
        private int _joinMapTries;
        private int _questAcceptAndCompleteTries;
        private bool _acceptACDrops;
        private bool _disableCollisions;

        public virtual bool RejectAllDrops { get { return _rejectAllDrops; } set { _rejectAllDrops = value; } }
        public virtual bool AggroAllMonsters { get { return _aggroAllMonsters; } set { _aggroAllMonsters = value; } }
        public virtual bool AggroMonsters { get { return _aggroMonsters; } set { _aggroMonsters = value; } }
        public virtual bool AttackWithoutTarget { get { return _attackWithoutTarget; } set { _attackWithoutTarget = value; } }
        public virtual bool AutoRelogin { get { return _autoRelogin; } set { _autoRelogin = value; } }
        public virtual bool AutoReloginAny { get { return _autoReloginAny; } set { _autoReloginAny = value; } }
        public virtual bool RetryRelogin { get { return _retryRelogin; } set { _retryRelogin = value; } }
        public virtual string CustomGuild { get { return _customGuild; } set { _customGuild = value ?? string.Empty; } }
        public virtual string CustomName { get { return _customName; } set { _customName = value ?? string.Empty; } }
        public virtual bool HidePlayers { get { return _hidePlayers; } set { _hidePlayers = value; } }
        public virtual int HuntDelay { get { return _huntDelay; } set { _huntDelay = value; } }
        public virtual bool InfiniteRange { get { return _infiniteRange; } set { _infiniteRange = value; } }
        public virtual bool LagKiller { get { return _lagKiller; } set { _lagKiller = value; } }
        public virtual string ReloginServer { get { return _reloginServer; } set { _reloginServer = value ?? string.Empty; } }
        public virtual bool PrivateRooms { get { return _privateRooms; } set { _privateRooms = value; } }
        public virtual bool RestPackets { get { return _restPackets; } set { _restPackets = value; } }
        public virtual bool SafeRelogin { get { return _safeRelogin; } set { _safeRelogin = value; } }
        public virtual bool SafeTimings { get { return _safeTimings; } set { _safeTimings = value; } }
        public virtual int SetFPS { get { return _setFPS; } set { _setFPS = value; } }
        public virtual bool SkipCutscenes { get { return _skipCutscenes; } set { _skipCutscenes = value; } }
        public virtual int JoinMapTries { get { return _joinMapTries; } set { _joinMapTries = value; } }
        public virtual int QuestAcceptAndCompleteTries { get { return _questAcceptAndCompleteTries; } set { _questAcceptAndCompleteTries = value; } }
        public virtual bool AcceptACDrops { get { return _acceptACDrops; } set { _acceptACDrops = value; } }
        public virtual bool DisableCollisions { get { return _disableCollisions; } set { _disableCollisions = value; } }
    }
    public class IScriptMap
    {
        internal ISkuaBackend Backend { get; set; }

        private MapState CurrentState
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null || backend.Map == null ? null : backend.Map.State;
            }
        }

        public virtual string Name { get { MapState s = CurrentState; return s == null ? string.Empty : s.Name ?? string.Empty; } }
        public virtual string FullName { get { MapState s = CurrentState; return s == null ? string.Empty : s.FullName ?? string.Empty; } }
        public virtual string LastMap
        {
            get { MapState s = CurrentState; return s == null ? string.Empty : s.LastMap ?? string.Empty; }
            set
            {
                ISkuaBackend backend = Backend;
                if (backend != null && backend.Map != null && backend.Map.State != null)
                    backend.Map.State.LastMap = value ?? string.Empty;
            }
        }
        public virtual int RoomID { get { MapState s = CurrentState; return s == null ? 0 : s.RoomID; } }
        public virtual bool Loaded { get { MapState s = CurrentState; return s != null && s.Loaded; } }
        public virtual int PlayerCount { get { MapState s = CurrentState; return s == null || s.Players == null ? 0 : s.Players.Count; } }
        public virtual List<string> Cells { get { MapState s = CurrentState; return s == null || s.Cells == null ? new List<string>() : s.Cells; } }
        public virtual List<string> PlayerNames
        {
            get
            {
                var names = new List<string>();
                MapState s = CurrentState;
                if (s != null && s.Players != null)
                {
                    foreach (PlayerInfo player in s.Players)
                    {
                        if (player != null && player.Name != null)
                            names.Add(player.Name);
                    }
                }

                return names;
            }
        }
        public virtual string FilePath
        {
            get { MapState s = CurrentState; return s == null ? string.Empty : s.FilePath ?? string.Empty; }
            set
            {
                ISkuaBackend backend = Backend;
                if (backend != null && backend.Map != null && backend.Map.State != null)
                    backend.Map.State.FilePath = value ?? string.Empty;
            }
        }
        public virtual string FileName
        {
            get
            {
                string path = FilePath;
                return string.IsNullOrEmpty(path) ? string.Empty : Path.GetFileName(path);
            }
        }
        public virtual List<PlayerInfo> CellPlayers
        {
            get
            {
                var result = new List<PlayerInfo>();
                MapState s = CurrentState;
                ISkuaBackend backend = Backend;
                string cell = backend == null || backend.Player == null || backend.Player.State == null
                    ? null
                    : backend.Player.State.Cell;

                if (s != null && s.Players != null && !string.IsNullOrEmpty(cell))
                {
                    foreach (PlayerInfo player in s.Players)
                    {
                        if (player != null && string.Equals(player.Cell, cell, StringComparison.OrdinalIgnoreCase))
                            result.Add(player);
                    }
                }

                return result;
            }
        }

        public virtual bool PlayerExists(string name)
        {
            PlayerInfo ignored;
            return TryGetPlayer(name, out ignored);
        }

        public virtual bool TryGetPlayer(string username, out PlayerInfo player)
        {
            player = null;
            if (string.IsNullOrEmpty(username))
                return false;

            MapState s = CurrentState;
            if (s == null || s.Players == null)
                return false;

            foreach (PlayerInfo candidate in s.Players)
            {
                if (candidate != null && string.Equals(candidate.Name, username, StringComparison.OrdinalIgnoreCase))
                {
                    player = candidate;
                    return true;
                }
            }

            return false;
        }

        public virtual void Join(string map, string cell = "Enter", string pad = "Spawn", bool ignoreCheck = false, bool autoCorrect = true)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Map != null)
                backend.Map.Join(map, cell, pad, ignoreCheck, autoCorrect);
        }

        public virtual void JoinIgnore(string map)
        {
            Join(map, "Enter", "Spawn", true, false);
        }

        public virtual void JoinPacket(string map, string cell = "Enter", string pad = "Spawn")
        {
            Join(map, cell, pad, true, false);
        }

        public virtual void Jump(string cell, string pad, bool autoCorrect = true, bool clientOnly = false)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Map != null)
                backend.Map.Jump(cell, pad, autoCorrect, clientOnly);
        }

        public virtual void Reload()
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Map != null)
                backend.Map.Reload();
        }

        public virtual void GetMapItem(int id)
        {
            GetMapItem(id, 1);
        }

        public virtual void GetMapItem(int id, int quantity)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Map != null)
                backend.Map.GetMapItem(id, quantity);
        }
    }
    public class IScriptMonster
    {
        internal ISkuaBackend Backend { get; set; }

        public virtual List<Monster> CurrentMonsters
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Monsters == null)
                    return new List<Monster>();

                return backend.Monsters.GetCurrentMonsters() ?? new List<Monster>();
            }
        }

        public virtual List<Monster> MapMonsters
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Monsters == null)
                    return new List<Monster>();

                return backend.Monsters.GetMapMonsters() ?? new List<Monster>();
            }
        }

        public virtual List<Monster> CurrentAvailableMonsters
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Monsters == null)
                    return new List<Monster>();

                return backend.Monsters.GetAvailableMonsters() ?? new List<Monster>();
            }
        }

        public virtual List<Monster> GetMonstersByCell(string cell)
        {
            var result = new List<Monster>();
            if (string.IsNullOrEmpty(cell))
                return result;

            foreach (Monster monster in MapMonsters)
            {
                if (monster != null && string.Equals(monster.Cell, cell, StringComparison.OrdinalIgnoreCase))
                    result.Add(monster);
            }

            return result;
        }
    }

    public class IScriptPlayer
    {
        internal ISkuaBackend Backend { get; set; }

        private PlayerState CurrentState
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null || backend.Player == null ? null : backend.Player.State;
            }
        }

        public virtual int ID { get { PlayerState s = CurrentState; return s == null ? 0 : s.ID; } }
        public virtual string Cell { get { PlayerState s = CurrentState; return s == null ? string.Empty : s.Cell ?? string.Empty; } }
        public virtual string Pad { get { PlayerState s = CurrentState; return s == null ? string.Empty : s.Pad ?? string.Empty; } }
        public virtual string ServerIP { get { PlayerState s = CurrentState; return s == null ? string.Empty : s.ServerIP ?? string.Empty; } }
        public virtual bool InCombat { get { PlayerState s = CurrentState; return s != null && s.InCombat; } }
        public virtual bool Alive { get { PlayerState s = CurrentState; return s != null && s.Alive; } }
        public virtual bool LoggedIn { get { PlayerState s = CurrentState; return s != null && s.LoggedIn; } }
        public virtual string Username { get { PlayerState s = CurrentState; return s == null ? string.Empty : s.Username ?? string.Empty; } }
        public virtual string Password { get { PlayerState s = CurrentState; return s == null ? string.Empty : s.Password ?? string.Empty; } }
        public virtual bool IsMember { get { PlayerState s = CurrentState; return s != null && s.IsMember; } }
        public virtual int Health { get { PlayerState s = CurrentState; return s == null ? 0 : s.Health; } }
        public virtual int MaxHealth { get { PlayerState s = CurrentState; return s == null ? 0 : s.MaxHealth; } }
        public virtual int Level { get { PlayerState s = CurrentState; return s == null ? 0 : s.Level; } }
        public virtual int Gold { get { PlayerState s = CurrentState; return s == null ? 0 : s.Gold; } }
        public virtual InventoryItem CurrentClass { get { PlayerState s = CurrentState; return s == null ? null : s.CurrentClass; } }
        public virtual int CurrentClassRank { get { PlayerState s = CurrentState; return s == null ? 0 : s.CurrentClassRank; } }
        public virtual Monster Target { get { PlayerState s = CurrentState; return s == null ? null : s.Target; } }
        public virtual bool HasTarget { get { PlayerState s = CurrentState; return s != null && s.Target != null; } }
        public virtual bool Loaded { get { PlayerState s = CurrentState; return s != null && s.Loaded; } }
        public virtual bool AFK { get { PlayerState s = CurrentState; return s != null && s.AFK; } }
        public virtual int State { get { PlayerState s = CurrentState; return s == null ? 0 : s.State; } }
        public virtual int Mana { get { PlayerState s = CurrentState; return s == null ? 0 : s.Mana; } }
        public virtual int MaxMana { get { PlayerState s = CurrentState; return s == null ? 0 : s.MaxMana; } }
        public virtual PlayerStats Stats
        {
            get
            {
                PlayerState s = CurrentState;
                return s == null || s.Stats == null ? new PlayerStats() : s.Stats;
            }
        }
        public virtual int X { get { PlayerState s = CurrentState; return s == null ? 0 : s.X; } }
        public virtual int Y { get { PlayerState s = CurrentState; return s == null ? 0 : s.Y; } }
        public virtual Point Position { get { PlayerState s = CurrentState; return s == null ? default(Point) : s.Position; } }

        public virtual void SetSpawnPoint()
        {
            PlayerState s = CurrentState;
            if (s != null)
                SetSpawnPoint(s.Cell, s.Pad);
        }

        public virtual void SetSpawnPoint(string cell, string pad)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Player != null)
                backend.Player.SetSpawnPoint(cell, pad);
        }

        public virtual void Rest(bool full = false)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Player != null)
                backend.Player.Rest(full);
        }

        public virtual void WalkTo(int x, int y, int speed = 8)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Player != null)
                backend.Player.WalkTo(x, y, speed);
        }

        public virtual void Goto(string name)
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Player != null)
                backend.Player.Goto(name);
        }
    }

    public class IScriptQuest
    {
        internal ISkuaBackend Backend { get; set; }

        private readonly HashSet<int> _registered = new HashSet<int>();

        private IQuestBackend QuestBackend
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null ? null : backend.Quests;
            }
        }

        public virtual List<Quest> Active
        {
            get
            {
                IQuestBackend q = QuestBackend;
                return q == null ? new List<Quest>() : (q.GetActive() ?? new List<Quest>());
            }
        }

        public virtual List<Quest> Tree
        {
            get
            {
                IQuestBackend q = QuestBackend;
                return q == null ? new List<Quest>() : (q.GetTree() ?? new List<Quest>());
            }
        }

        public virtual IEnumerable<int> Registered { get { return new List<int>(_registered); } }

        public virtual void UnregisterQuests(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                _registered.Remove(id);
        }

        public virtual bool Accept(int id)
        {
            IQuestBackend q = QuestBackend;
            if (q == null)
                return false;

            q.Accept(id);
            return true;
        }

        public virtual void Accept(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                Accept(id);
        }

        public virtual bool EnsureAccept(int id)
        {
            if (IsInProgress(id))
                return true;

            if (!Accept(id))
                return false;

            return IsInProgress(id);
        }

        public virtual void EnsureAccept(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                EnsureAccept(id);
        }

        public virtual bool CanComplete(int id)
        {
            return CanCompleteCore(id, false);
        }

        public virtual bool CanCompleteFullCheck(int id)
        {
            return CanCompleteCore(id, true);
        }

        public virtual bool Complete(int id, int itemId = -1, bool special = false)
        {
            IQuestBackend q = QuestBackend;
            if (q == null)
                return false;

            q.Complete(id, itemId, special);
            return true;
        }

        public virtual void Complete(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                Complete(id);
        }

        public virtual bool EnsureComplete(int id, int itemId = -1, bool special = false)
        {
            if (!CanComplete(id))
                return false;

            return Complete(id, itemId, special);
        }

        public virtual void EnsureComplete(params int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
                EnsureComplete(id);
        }

        public virtual bool IsAvailable(int id)
        {
            IQuestBackend q = QuestBackend;
            if (q == null)
                return false;

            if (IsInProgress(id) || HasBeenCompleted(id))
                return false;

            return q.IsUnlocked(id);
        }

        public virtual bool IsDailyComplete(int id)
        {
            IQuestBackend q = QuestBackend;
            return q != null && q.IsDailyComplete(id);
        }

        public virtual bool IsDailyComplete(Quest quest)
        {
            return quest != null && IsDailyComplete(quest.ID);
        }

        public virtual bool IsInProgress(int id)
        {
            foreach (Quest quest in Active)
            {
                if (quest != null && quest.ID == id)
                    return true;
            }

            return false;
        }

        public virtual bool IsUnlocked(int id)
        {
            IQuestBackend q = QuestBackend;
            return q != null && q.IsUnlocked(id);
        }

        public virtual bool IsUnlocked(Quest quest)
        {
            return quest != null && IsUnlocked(quest.ID);
        }

        public virtual bool HasBeenCompleted(int id)
        {
            IQuestBackend q = QuestBackend;
            return q != null && q.HasBeenCompleted(id);
        }

        public virtual bool HasBeenCompleted(Quest quest)
        {
            return quest != null && HasBeenCompleted(quest.ID);
        }

        public virtual void Load(params int[] ids)
        {
            IQuestBackend q = QuestBackend;
            if (q == null)
                return;

            q.LoadQuests(ids);
            if (ids != null)
            {
                foreach (int id in ids)
                    _registered.Add(id);
            }
        }

        public virtual Quest EnsureLoad(int id)
        {
            IQuestBackend q = QuestBackend;
            if (q == null)
                return null;

            Quest quest = q.FindQuest(id);
            if (quest != null)
                return quest;

            q.LoadQuests(new[] { id });
            quest = q.FindQuest(id);
            if (quest != null)
                _registered.Add(id);
            return quest;
        }

        public virtual bool UpdateQuest(int id)
        {
            IQuestBackend q = QuestBackend;
            return q != null && q.UpdateQuest(id);
        }

        public virtual void UpdateQuest(int value, int slot)
        {
            IQuestBackend q = QuestBackend;
            if (q != null)
                q.UpdateQuestValue(value, slot);
        }

        public virtual bool TryGetQuest(int id, out Quest quest)
        {
            quest = EnsureLoad(id);
            return quest != null;
        }

        private bool CanCompleteCore(int id, bool fullCheck)
        {
            IQuestBackend q = QuestBackend;
            if (q == null)
                return false;

            Quest quest = q.FindQuest(id);
            if (quest == null)
                return false;

            if (quest.Requirements == null || quest.Requirements.Count == 0)
                return true;

            ISkuaBackend backend = Backend;
            List<InventoryItem> inventory = backend == null || backend.Inventory == null
                ? new List<InventoryItem>()
                : backend.Inventory.GetItems(InventoryKind.Inventory);
            List<InventoryItem> temp = backend == null || backend.Inventory == null
                ? new List<InventoryItem>()
                : backend.Inventory.GetItems(InventoryKind.Temp);
            List<InventoryItem> bank = fullCheck && backend != null && backend.Inventory != null
                ? backend.Inventory.GetItems(InventoryKind.Bank)
                : new List<InventoryItem>();

            foreach (ItemBase requirement in quest.Requirements)
            {
                if (requirement == null || requirement.Quantity <= 0)
                    continue;

                // ID <= 1: monster/bayrak gereksinimi; esya envanteriyle dogrulanamaz.
                if (requirement.ID <= 1)
                    continue;

                int have = InventoryLogic.Quantity(inventory, requirement.ID);
                if (have < requirement.Quantity)
                    have += InventoryLogic.Quantity(temp, requirement.ID);
                if (have < requirement.Quantity)
                    have += InventoryLogic.Quantity(bank, requirement.ID);
                if (have < requirement.Quantity)
                    return false;
            }

            return true;
        }
    }
    public class IScriptSend
    {
        internal ISkuaBackend Backend { get; set; }

        public virtual void Packet(string packet, string type = "String")
        {
            if (string.IsNullOrEmpty(packet))
                return;

            ISkuaBackend backend = Backend;
            if (backend != null && backend.Client != null)
                backend.Client.SendPacket(packet, type);
        }

        public virtual void ClientPacket(string packet, string type = "str")
        {
            if (string.IsNullOrEmpty(packet))
                return;

            ISkuaBackend backend = Backend;
            if (backend != null && backend.Client != null)
                backend.Client.SendClientPacket(packet, type);
        }

        public virtual void ClientModerator(string message, string sentBy = "Skua")
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Client != null)
                backend.Client.SendMessage(message, sentBy, true);
        }

        public virtual void ClientServer(string message, string sentBy = "Skua")
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Client != null)
                backend.Client.SendMessage(message, sentBy, false);
        }
    }
    public class IScriptShop
    {
        internal ISkuaBackend Backend { get; set; }

        private List<ShopInfo> _cache = new List<ShopInfo>();
        private bool _loaded;
        private int _id;
        private string _name;
        private List<ShopItem> _items = new List<ShopItem>();

        private IShopBackend Shop
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null ? null : backend.Shops;
            }
        }

        public virtual bool IsLoaded { get { IShopBackend s = Shop; return s == null ? _loaded : s.IsLoaded; } }
        public virtual int ID { get { IShopBackend s = Shop; return s == null ? _id : s.ID; } }
        public virtual List<ShopItem> Items { get { IShopBackend s = Shop; return s == null ? _items : (s.Items ?? new List<ShopItem>()); } }
        public virtual string Name { get { IShopBackend s = Shop; return s == null ? _name : s.Name; } }
        public virtual List<ShopInfo> LoadedCache
        {
            get { IShopBackend s = Shop; return s == null ? _cache : (s.LoadedCache ?? new List<ShopInfo>()); }
            set
            {
                IShopBackend s = Shop;
                if (s != null)
                    s.LoadedCache = value;
                else
                    _cache = value ?? new List<ShopInfo>();
            }
        }

        public virtual void Load(int id)
        {
            IShopBackend s = Shop;
            if (s != null)
            {
                s.Load(id);
            }
            else
            {
                _loaded = true;
                _id = id;
                _name = string.Empty;
                _items = new List<ShopItem>();
            }
        }

        public virtual void SellItem(string name, int quantity = -1)
        {
            InventoryItem item = InventoryLogic.FindByName(
                InventoryLogic.Items(Backend, InventoryKind.Inventory), name) as InventoryItem;
            if (item != null)
                SellItem(item.ID, quantity);
        }

        public virtual void SellItem(int id, int quantity = -1)
        {
            IShopBackend s = Shop;
            if (s != null)
                s.Sell(id, quantity);
        }

        public virtual void BuyItem(string name, int quantity = -1)
        {
            ShopItem item = FindShopItemByName(name);
            if (item != null)
                BuyItem(item.ID, item.ShopItemID, quantity);
        }

        public virtual void BuyItem(int id, int shopItemId = -1, int quantity = -1)
        {
            if (shopItemId < 0)
            {
                ShopItem item = FindShopItemById(id);
                if (item != null)
                    shopItemId = item.ShopItemID;
            }

            IShopBackend s = Shop;
            if (s != null)
                s.Buy(id, shopItemId, quantity);
        }

        public virtual void LoadAndBuyItem(int shopId, string name, int quantity = -1)
        {
            Load(shopId);
            BuyItem(name, quantity);
        }

        public virtual void LoadAndBuyItem(int shopId, int itemId, int shopItemId = -1, int quantity = -1)
        {
            Load(shopId);
            BuyItem(itemId, shopItemId, quantity);
        }

        public virtual void EnsureLoadAndBuyItem(int shopId, string itemName, int quantity = -1)
        {
            if (!IsLoaded || ID != shopId)
                Load(shopId);

            if (!InventoryLogic.Contains(InventoryLogic.Items(Backend, InventoryKind.Inventory), itemName, 1))
                BuyItem(itemName, quantity);
        }

        public virtual void EnsureLoadAndBuyItem(int shopId, int itemId, int shopItemId = -1, int quantity = -1)
        {
            if (!IsLoaded || ID != shopId)
                Load(shopId);

            if (!InventoryLogic.Contains(InventoryLogic.Items(Backend, InventoryKind.Inventory), itemId, 1))
                BuyItem(itemId, shopItemId, quantity);
        }

        private ShopItem FindShopItemByName(string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            foreach (ShopItem item in Items)
            {
                if (item != null && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return null;
        }

        private ShopItem FindShopItemById(int id)
        {
            foreach (ShopItem item in Items)
            {
                if (item != null && item.ID == id)
                    return item;
            }

            return null;
        }
    }
    public class IScriptSkill
    {
        internal ISkuaBackend Backend { get; set; }

        private readonly ISkillProvider _baseProvider = new ISkillProvider();
        private ISkillProvider _overrideProvider;
        private int _skillTimeoutMs = 500;
        private int _skillInterval = 100;
        private SkillUseMode _skillUseMode = SkillUseMode.UseIfAvailable;
        private bool _timerRunning;
        private bool _paused;

        private ISkillBackend SkillBackend
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null ? null : backend.Skills;
            }
        }

        public virtual ISkillProvider BaseProvider { get { return _baseProvider; } }
        public virtual ISkillProvider OverrideProvider { get { return _overrideProvider; } set { _overrideProvider = value; } }
        public virtual int SkillTimeoutMs { get { return _skillTimeoutMs; } set { _skillTimeoutMs = value < 0 ? 0 : value; } }
        public virtual int SkillTimeout
        {
            get { return _skillTimeoutMs / 1000; }
            set { _skillTimeoutMs = value < 0 ? 0 : value * 1000; }
        }
        public virtual int SkillInterval { get { return _skillInterval; } set { _skillInterval = value < 0 ? 0 : value; } }
        public virtual SkillUseMode SkillUseMode { get { return _skillUseMode; } set { _skillUseMode = value; } }
        public virtual bool TimerRunning { get { return _timerRunning; } }

        public virtual bool CanUseSkill(int index)
        {
            ISkillBackend skills = SkillBackend;
            if (skills == null)
                return false;

            return skills.GetSkillCooldownRemaining(index) <= 0 && skills.GetGlobalCooldownRemaining() <= 0;
        }

        public virtual bool UseSkill(int index)
        {
            ISkillBackend skills = SkillBackend;
            if (skills == null || !CanUseSkill(index))
                return false;

            return skills.UseSkill(index);
        }

        public virtual int SkillCooldownRemaining(int index)
        {
            ISkillBackend skills = SkillBackend;
            return skills == null ? 0 : skills.GetSkillCooldownRemaining(index);
        }

        public virtual int GlobalCooldownRemaining()
        {
            ISkillBackend skills = SkillBackend;
            return skills == null ? 0 : skills.GetGlobalCooldownRemaining();
        }

        public virtual void Stop()
        {
            _timerRunning = false;
            _paused = false;
        }

        public virtual void Pause()
        {
            _paused = true;
        }

        public virtual void Resume()
        {
            _paused = false;
        }

        public virtual void Start()
        {
            _timerRunning = true;
            _paused = false;
        }

        public virtual void SetProvider(ISkillProvider provider)
        {
            _overrideProvider = provider;
        }

        public virtual void UseBaseProvider()
        {
            _overrideProvider = null;
        }

        public virtual void LoadAdvanced(string skills, int skillTimeout = -1, SkillUseMode skillMode = SkillUseMode.UseIfAvailable)
        {
            _baseProvider.Skills = skills;
            _baseProvider.ClassName = null;
            _baseProvider.Mode = null;
            _baseProvider.SkillUseMode = skillMode;
            if (skillTimeout >= 0)
                SkillTimeout = skillTimeout;
            _skillUseMode = skillMode;
        }

        public virtual void LoadAdvanced(string className, bool autoEquip, ClassUseMode useMode = ClassUseMode.Base)
        {
            _baseProvider.ClassName = className;
            _baseProvider.ClassUseMode = useMode;
            _baseProvider.Skills = null;
            _baseProvider.Mode = null;
            if (autoEquip && !string.IsNullOrEmpty(className))
                EquipClass(className);
        }

        public virtual void LoadAdvanced(string className, string mode, bool autoEquip = true)
        {
            ClassUseMode useMode;
            if (!Enum.TryParse(mode, true, out useMode))
                useMode = ClassUseMode.Base;

            _baseProvider.Mode = mode;
            LoadAdvanced(className, autoEquip, useMode);
            _baseProvider.Mode = mode;
        }

        public virtual void StartAdvanced(string className, string mode, bool autoEquip = true)
        {
            LoadAdvanced(className, mode, autoEquip);
            Start();
        }

        public virtual void StartAdvanced(string skills, int skillTimeout = -1, SkillUseMode skillMode = SkillUseMode.UseIfAvailable)
        {
            LoadAdvanced(skills, skillTimeout, skillMode);
            Start();
        }

        public virtual void StartAdvanced(string className, bool autoEquip, ClassUseMode useMode = ClassUseMode.Base)
        {
            LoadAdvanced(className, autoEquip, useMode);
            Start();
        }

        private void EquipClass(string className)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Inventory == null)
                return;

            List<InventoryItem> items = backend.Inventory.GetItems(InventoryKind.Inventory);
            ItemBase item = InventoryLogic.FindByName(items, className);
            if (item != null)
                backend.Inventory.EquipItem(item.ID);
        }

        internal bool IsPaused { get { return _paused; } }
    }
    public class ISkillProvider
    {
        public virtual string Skills { get; set; }
        public virtual string ClassName { get; set; }
        public virtual string Mode { get; set; }
        public virtual ClassUseMode ClassUseMode { get; set; }
        public virtual SkillUseMode SkillUseMode { get; set; }
        public virtual int SkillTimeoutMs { get; set; }
    }
    public class IScriptWait
    {
        internal ISkuaBackend Backend { get; set; }

        public virtual bool ForActionCooldown(GameActions action, int timeout = 40)
        {
            return true;
        }

        public virtual bool ForActionCooldown(string action, int timeout = 40)
        {
            return true;
        }

        public virtual bool ForCellChange(string name)
        {
            return WaitFor(() => string.Equals(PlayerCell, name, StringComparison.OrdinalIgnoreCase), 10, 100, null, null);
        }

        public virtual bool ForCombatExit(int timeout = 10)
        {
            if (Backend == null)
                return false;

            return WaitFor(() => !PlayerInCombat, timeout, 100, null, null);
        }

        public virtual bool ForDrop(string name, int timeout = 10)
        {
            return WaitFor(() => HasDrop(name), timeout, 100, null, null);
        }

        public virtual bool ForDrop(int id, int timeout = 10)
        {
            return WaitFor(() => HasDrop(id), timeout, 100, null, null);
        }

        public virtual bool ForItemBuy(int timeout = 10)
        {
            return true;
        }

        public virtual bool ForItemEquip(string name, int timeout = 10)
        {
            return WaitFor(() => IsEquipped(name), timeout, 100, null, null);
        }

        public virtual bool ForItemEquip(int id, int timeout = 10)
        {
            return WaitFor(() => IsEquipped(id), timeout, 100, null, null);
        }

        public virtual bool ForItemSell(int timeout = 10)
        {
            return true;
        }

        public virtual bool ForMapLoad(string name, int timeout = 20)
        {
            return WaitFor(() => IsMapLoaded(name), timeout, 100, null, null);
        }

        public virtual bool ForMonsterSpawn(string name, int timeout = 10)
        {
            return WaitFor(() => HasMonster(name), timeout, 100, null, null);
        }

        public virtual bool ForMonsterSpawn(int id, int timeout = 10)
        {
            return WaitFor(() => HasMonster(id), timeout, 100, null, null);
        }

        public virtual bool ForPickup(string name, int timeout = 10)
        {
            return WaitFor(() => HasInventoryItem(name), timeout, 100, null, null);
        }

        public virtual bool ForPickup(int id, int timeout = 10)
        {
            return WaitFor(() => HasInventoryItem(id), timeout, 100, null, null);
        }

        public virtual bool ForQuestAccept(int id, int timeout = 14)
        {
            return WaitFor(() => IsQuestActive(id), timeout, 100, null, null);
        }

        public virtual bool ForQuestComplete(int id, int timeout = 10)
        {
            return WaitFor(() => IsQuestCompleted(id), timeout, 100, null, null);
        }

        public virtual bool ForTrue(Func<bool> predicate, Action loopFunction, int timeout, int sleepOverride = -1)
        {
            return WaitFor(predicate, timeout, sleepOverride > 0 ? sleepOverride : 100, null, loopFunction);
        }

        public virtual bool ForTrue(Func<bool> predicate, int timeout, int sleepOverride = -1)
        {
            return ForTrue(predicate, null, timeout, sleepOverride);
        }

        public virtual bool ForTrue(Func<bool> predicate, Action loopFunction, int sleepOverride, CancellationToken token)
        {
            return WaitFor(predicate, -1, sleepOverride > 0 ? sleepOverride : 100, token, loopFunction);
        }

        public virtual bool ForBankToInventory(string name, int timeout = 14)
        {
            return WaitFor(() => InventoryLogic.Contains(InventoryItems(InventoryKind.Inventory), name, 1), timeout, 100, null, null);
        }

        public virtual bool ForBankToInventory(int id, int timeout = 14)
        {
            return WaitFor(() => InventoryLogic.Contains(InventoryItems(InventoryKind.Inventory), id, 1), timeout, 100, null, null);
        }

        public virtual bool ForInventoryToBank(string name, int timeout = 14)
        {
            return WaitFor(() => InventoryLogic.Contains(InventoryItems(InventoryKind.Bank), name, 1), timeout, 100, null, null);
        }

        public virtual bool ForInventoryToBank(int id, int timeout = 14)
        {
            return WaitFor(() => InventoryLogic.Contains(InventoryItems(InventoryKind.Bank), id, 1), timeout, 100, null, null);
        }

        public virtual bool ForMonsterDeath(int timeout = -1)
        {
            if (Backend == null)
                return false;

            return WaitFor(() =>
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Player == null || backend.Player.State == null)
                    return true;

                Monster target = backend.Player.State.Target;
                return target == null || !target.Alive;
            }, timeout < 0 ? 10 : timeout, 100, null, null);
        }

        private bool WaitFor(Func<bool> predicate, int timeoutSeconds, int sleepMs, CancellationToken? token, Action loopFunction)
        {
            if (predicate == null)
                throw new ArgumentNullException(nameof(predicate));

            if (predicate())
                return true;

            if (timeoutSeconds == 0)
                return false;

            if (sleepMs <= 0)
                sleepMs = 100;

            ISkuaBackend backend = Backend;
            IClockBackend clock = backend == null ? null : backend.Clock;
            if (clock == null)
            {
                // Headless: bekleme dongusu yok; tek kontrol yapip don.
                if (loopFunction != null)
                    loopFunction();
                return predicate();
            }

            int timeoutMs = timeoutSeconds < 0 ? -1 : timeoutSeconds * 1000;
            int maxAttempts = timeoutMs < 0 ? 200 : Math.Max(1, timeoutMs / sleepMs);

            for (int attempt = 0; attempt < maxAttempts; attempt++)
            {
                if (token.HasValue && token.Value.IsCancellationRequested)
                    return false;

                if (loopFunction != null)
                    loopFunction();

                if (predicate())
                    return true;

                if (token.HasValue && token.Value.IsCancellationRequested)
                    return false;

                if (clock != null)
                {
                    Task delay = clock.DelayAsync(sleepMs, token ?? CancellationToken.None);
                    try
                    {
                        delay.Wait();
                    }
                    catch (AggregateException)
                    {
                        return false;
                    }
                }
                else
                {
                    Thread.Sleep(sleepMs);
                }
            }

            return predicate();
        }

        private string PlayerCell
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend == null || backend.Player == null || backend.Player.State == null
                    ? string.Empty
                    : backend.Player.State.Cell ?? string.Empty;
            }
        }

        private bool PlayerInCombat
        {
            get
            {
                ISkuaBackend backend = Backend;
                return backend != null && backend.Player != null && backend.Player.State != null && backend.Player.State.InCombat;
            }
        }

        private List<InventoryItem> InventoryItems(InventoryKind kind)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Inventory == null)
                return new List<InventoryItem>();

            return backend.Inventory.GetItems(kind) ?? new List<InventoryItem>();
        }

        private bool HasDrop(string name)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Drops == null)
                return false;

            List<ItemBase> drops = backend.Drops.GetCurrentDrops();
            return InventoryLogic.FindByName(drops, name) != null;
        }

        private bool HasDrop(int id)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Drops == null)
                return false;

            List<ItemBase> drops = backend.Drops.GetCurrentDrops();
            return InventoryLogic.FindById(drops, id) != null;
        }

        private bool IsEquipped(string name)
        {
            return InventoryLogic.IsEquipped(InventoryItems(InventoryKind.Inventory), name);
        }

        private bool IsEquipped(int id)
        {
            return InventoryLogic.IsEquipped(InventoryItems(InventoryKind.Inventory), id);
        }

        private bool IsMapLoaded(string name)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Map == null || backend.Map.State == null)
                return false;

            MapState state = backend.Map.State;
            return state.Loaded &&
                   (string.Equals(state.Name, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(state.FullName, name, StringComparison.OrdinalIgnoreCase));
        }

        private bool HasMonster(string name)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Monsters == null)
                return false;

            return FindMonster(backend.Monsters.GetMapMonsters(), name, 0);
        }

        private bool HasMonster(int id)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Monsters == null)
                return false;

            return FindMonster(backend.Monsters.GetMapMonsters(), null, id);
        }

        private static bool FindMonster(List<Monster> monsters, string name, int id)
        {
            if (monsters == null)
                return false;

            foreach (Monster monster in monsters)
            {
                if (monster == null)
                    continue;

                if (id > 0 && monster.ID == id)
                    return true;
                if (!string.IsNullOrEmpty(name) && string.Equals(monster.Name, name, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        private bool HasInventoryItem(string name)
        {
            return InventoryLogic.Contains(InventoryItems(InventoryKind.Inventory), name, 1);
        }

        private bool HasInventoryItem(int id)
        {
            return InventoryLogic.Contains(InventoryItems(InventoryKind.Inventory), id, 1);
        }

        private bool IsQuestActive(int id)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Quests == null)
                return false;

            List<Quest> active = backend.Quests.GetActive();
            if (active == null)
                return false;

            foreach (Quest quest in active)
            {
                if (quest != null && quest.ID == id)
                    return true;
            }

            return false;
        }

        private bool IsQuestCompleted(int id)
        {
            ISkuaBackend backend = Backend;
            return backend != null && backend.Quests != null && backend.Quests.HasBeenCompleted(id);
        }
    }
    public class IScriptServers
    {
        internal ISkuaBackend Backend { get; set; }

        private string _username = string.Empty;
        private string _password = string.Empty;

        public virtual string LastName { get; set; }
        public virtual List<Server> CachedServers
        {
            get
            {
                ISkuaBackend backend = Backend;
                if (backend == null || backend.Servers == null)
                    return new List<Server>();

                return backend.Servers.CachedServers ?? new List<Server>();
            }
        }

        public virtual void SetLoginInfo(string username, string password)
        {
            _username = username ?? string.Empty;
            _password = password ?? string.Empty;
        }

        public virtual Task<List<Server>> GetServers(bool forceUpdate = false)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Servers == null)
                return Task.FromResult(new List<Server>());

            Task<List<Server>> task = backend.Servers.GetServersAsync(forceUpdate, CancellationToken.None);
            return task ?? Task.FromResult(new List<Server>());
        }

        public virtual void Logout()
        {
            ISkuaBackend backend = Backend;
            if (backend != null && backend.Servers != null)
                backend.Servers.Logout();
        }

        public virtual bool Connect(Server server)
        {
            if (server == null)
                return false;

            ISkuaBackend backend = Backend;
            if (backend == null || backend.Servers == null)
                return false;

            backend.Servers.Connect(server);
            return true;
        }

        public virtual bool Connect(string serverName)
        {
            if (string.IsNullOrEmpty(serverName))
                return false;

            foreach (Server server in CachedServers)
            {
                if (server != null && string.Equals(server.Name, serverName, StringComparison.OrdinalIgnoreCase))
                    return Connect(server);
            }

            return false;
        }

        public virtual void Login(string username, string password)
        {
            if (!string.IsNullOrEmpty(username))
                _username = username;
            if (password != null)
                _password = password;

            ISkuaBackend backend = Backend;
            if (backend != null && backend.Servers != null)
                backend.Servers.Login(_username, _password);
        }

        public virtual bool Relogin(Server server = null)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Servers == null)
                return false;

            Server target = server;
            if (target == null && !string.IsNullOrEmpty(LastName))
            {
                foreach (Server cached in CachedServers)
                {
                    if (cached != null && string.Equals(cached.Name, LastName, StringComparison.OrdinalIgnoreCase))
                    {
                        target = cached;
                        break;
                    }
                }
            }

            backend.Servers.Relogin(target != null ? target.Name : LastName);
            return true;
        }

        public virtual bool Relogin(string serverName)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Servers == null)
                return false;

            backend.Servers.Relogin(serverName);
            return true;
        }

        public virtual bool EnsureRelogin(string serverName)
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Servers == null)
                return false;

            if (backend.Player != null && backend.Player.State != null && backend.Player.State.LoggedIn)
                return true;

            string target = string.IsNullOrEmpty(serverName) ? LastName : serverName;
            backend.Servers.Relogin(target);
            return true;
        }

        public virtual Task<bool> EnsureRelogin(CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return Task.FromCanceled<bool>(token);

            return Task.FromResult(EnsureRelogin(null));
        }

        public virtual Task<bool> EnsureRelogin(string serverName, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return Task.FromCanceled<bool>(token);

            return Task.FromResult(EnsureRelogin(serverName));
        }
    }
    public class IScriptHandlers
    {
        internal ISkuaBackend Backend { get; set; }

        private sealed class HandlerEntry
        {
            public IHandler Handler;
            public Func<IScriptInterface, bool> Function;
            public Action<IScriptInterface> Action;
            public bool IsOnce;
        }

        private readonly object _sync = new object();
        private readonly List<HandlerEntry> _entries = new List<HandlerEntry>();
        private int _counter;

        public virtual IHandler RegisterHandler(int ticks, Func<IScriptInterface, bool> function, string name = null)
        {
            if (function == null)
                throw new ArgumentNullException(nameof(function));

            return Add(ticks, name, function, null, false);
        }

        public virtual IHandler RegisterHandler(int ticks, Action<IScriptInterface> function, string name = null)
        {
            if (function == null)
                throw new ArgumentNullException(nameof(function));

            return Add(ticks, name, null, function, false);
        }

        public virtual IHandler RegisterOnce(int ticks, Action<IScriptInterface> function, string name = null)
        {
            if (function == null)
                throw new ArgumentNullException(nameof(function));

            return Add(ticks, name, null, function, true);
        }

        public virtual bool Remove(string name)
        {
            if (string.IsNullOrEmpty(name))
                return false;

            lock (_sync)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (string.Equals(_entries[i].Handler.Name, name, StringComparison.OrdinalIgnoreCase))
                    {
                        _entries[i].Handler.IsRemoved = true;
                        _entries.RemoveAt(i);
                        return true;
                    }
                }
            }

            return false;
        }

        public virtual bool Remove(IHandler handler)
        {
            if (handler == null)
                return false;

            lock (_sync)
            {
                for (int i = 0; i < _entries.Count; i++)
                {
                    if (ReferenceEquals(_entries[i].Handler, handler))
                    {
                        handler.IsRemoved = true;
                        _entries.RemoveAt(i);
                        return true;
                    }
                }
            }

            return false;
        }

        public virtual void Clear()
        {
            lock (_sync)
            {
                foreach (HandlerEntry entry in _entries)
                    entry.Handler.IsRemoved = true;
                _entries.Clear();
            }
        }

        private IHandler Add(int ticks, string name, Func<IScriptInterface, bool> function, Action<IScriptInterface> action, bool isOnce)
        {
            IHandler handler;
            lock (_sync)
            {
                _counter++;
                handler = new IHandler
                {
                    Name = string.IsNullOrEmpty(name) ? "handler-" + _counter : name,
                    Ticks = ticks,
                    IsOnce = isOnce,
                    IsRemoved = false
                };

                _entries.Add(new HandlerEntry
                {
                    Handler = handler,
                    Function = function,
                    Action = action,
                    IsOnce = isOnce
                });
            }

            return handler;
        }

        internal int HandlerCount
        {
            get
            {
                lock (_sync)
                    return _entries.Count;
            }
        }
    }
    public class IHandler
    {
        public virtual string Name { get; set; }
        public virtual int Ticks { get; set; }
        public virtual bool IsOnce { get; set; }
        public virtual bool IsRemoved { get; set; }
    }
    public class ICaptureProxy { }
    public class IScriptAccounts
    {
        internal ISkuaBackend Backend { get; set; }

        private readonly object _sync = new object();
        private readonly Dictionary<string, List<string>> _tags = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public virtual List<string> GetTags()
        {
            return GetTags(null);
        }

        public virtual List<string> GetTags(string username)
        {
            string key = ResolveUsername(username);
            lock (_sync)
            {
                List<string> tags;
                return _tags.TryGetValue(key, out tags) ? new List<string>(tags) : new List<string>();
            }
        }

        public virtual bool HasTag(string tag)
        {
            return HasTag(null, tag);
        }

        public virtual bool HasTag(string username, string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return false;

            foreach (string existing in GetTags(username))
            {
                if (string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        public virtual bool AddTag(string tag)
        {
            return AddTag(null, tag);
        }

        public virtual bool AddTag(string username, string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return false;

            string key = ResolveUsername(username);
            lock (_sync)
            {
                List<string> tags;
                if (!_tags.TryGetValue(key, out tags))
                {
                    tags = new List<string>();
                    _tags[key] = tags;
                }

                foreach (string existing in tags)
                {
                    if (string.Equals(existing, tag, StringComparison.OrdinalIgnoreCase))
                        return false;
                }

                tags.Add(tag);
                return true;
            }
        }

        public virtual bool RemoveTag(string tag)
        {
            return RemoveTag(null, tag);
        }

        public virtual bool RemoveTag(string username, string tag)
        {
            if (string.IsNullOrWhiteSpace(tag))
                return false;

            string key = ResolveUsername(username);
            lock (_sync)
            {
                List<string> tags;
                if (!_tags.TryGetValue(key, out tags))
                    return false;

                for (int i = 0; i < tags.Count; i++)
                {
                    if (string.Equals(tags[i], tag, StringComparison.OrdinalIgnoreCase))
                    {
                        tags.RemoveAt(i);
                        return true;
                    }
                }
            }

            return false;
        }

        public virtual void AddTags(params string[] tags)
        {
            AddTags(null, tags);
        }

        public virtual bool AddTags(string username, params string[] tags)
        {
            bool any = false;
            if (tags != null)
            {
                foreach (string tag in tags)
                {
                    if (AddTag(username, tag))
                        any = true;
                }
            }

            return any;
        }

        public virtual void RemoveTags(params string[] tags)
        {
            RemoveTags(null, tags);
        }

        public virtual bool RemoveTags(string username, params string[] tags)
        {
            bool any = false;
            if (tags != null)
            {
                foreach (string tag in tags)
                {
                    if (RemoveTag(username, tag))
                        any = true;
                }
            }

            return any;
        }

        public virtual void ClearTags()
        {
            ClearTags(null);
        }

        public virtual bool ClearTags(string username)
        {
            string key = ResolveUsername(username);
            lock (_sync)
                return _tags.Remove(key);
        }

        public virtual List<ManagedAccount> GetAllAccounts()
        {
            ISkuaBackend backend = Backend;
            if (backend == null || backend.Accounts == null)
                return new List<ManagedAccount>();

            List<ManagedAccount> accounts = backend.Accounts.GetAllAccounts();
            return accounts == null ? new List<ManagedAccount>() : new List<ManagedAccount>(accounts);
        }

        private string ResolveUsername(string username)
        {
            if (!string.IsNullOrWhiteSpace(username))
                return username;

            ISkuaBackend backend = Backend;
            if (backend != null && backend.Player != null && backend.Player.State != null &&
                !string.IsNullOrWhiteSpace(backend.Player.State.Username))
                return backend.Player.State.Username;

            return string.Empty;
        }
    }

    public class IOption
    {
        public virtual string Name { get { return string.Empty; } }
        public virtual string DisplayName { get { return string.Empty; } }
        public virtual string Description { get { return string.Empty; } }
        public virtual string Category { get; set; }
        public virtual Type Type { get { return typeof(object); } }
        public virtual object DefaultValue { get { return null; } }
        public virtual bool Transient { get { return false; } }
    }

    public class IOptionContainer
    {
        public virtual List<IOption> Options { get { return new List<IOption>(); } }
        public virtual Dictionary<string, List<IOption>> MultipleOptions
        {
            get
            {
                var result = new Dictionary<string, List<IOption>>(StringComparer.OrdinalIgnoreCase);
                foreach (IOption option in Options)
                {
                    string key = option == null || option.Category == null ? string.Empty : option.Category;
                    List<IOption> group;
                    if (!result.TryGetValue(key, out group))
                    {
                        group = new List<IOption>();
                        result[key] = group;
                    }

                    group.Add(option);
                }

                return result;
            }
        }
        public virtual string Storage { get; set; }
        public virtual void SetDefaults() { }
        public virtual void Load() { }
        public virtual void Save() { }
        public virtual T Get<T>(string name) { return default(T); }
        public virtual T Get<T>(IOption option) where T : IConvertible { return default(T); }
        public virtual T Get<T>(string category, string name) where T : IConvertible { return default(T); }
        public virtual void Set<T>(string name, T value) { }
    }

    public class IScriptOptionContainer : OptionContainer
    {
        public virtual void Configure()
        {
            Load();
            Save();
        }
    }
}
