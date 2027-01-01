using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using Skua.Core.Interfaces;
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

namespace Skua.Core.Backends
{
    /// <summary>
    /// Arka ucun tuttugu envanter turleri.
    /// </summary>
    public enum InventoryKind
    {
        Inventory,
        Bank,
        Temp,
        House
    }

    /// <summary>
    /// Oyuncu durumunun arka uc sinirindaki anlik goruntusu.
    /// Host kendi istemcisinden bu alanlari doldurur; servisler salt okur.
    /// </summary>
    public sealed class PlayerState
    {
        public int ID { get; set; }
        public string Username { get; set; }
        public string Password { get; set; }
        public string Cell { get; set; }
        public string Pad { get; set; }
        public string ServerIP { get; set; }
        public bool InCombat { get; set; }
        public bool Alive { get; set; }
        public bool LoggedIn { get; set; }
        public bool IsMember { get; set; }
        public int Health { get; set; }
        public int MaxHealth { get; set; }
        public int Level { get; set; }
        public int Gold { get; set; }
        public InventoryItem CurrentClass { get; set; }
        public int CurrentClassRank { get; set; }
        public Monster Target { get; set; }
        public bool Loaded { get; set; }
        public bool AFK { get; set; }
        public int State { get; set; }
        public int Mana { get; set; }
        public int MaxMana { get; set; }
        public PlayerStats Stats { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public Point Position { get; set; }

        public PlayerState Clone()
        {
            return new PlayerState
            {
                ID = ID,
                Username = Username,
                Password = Password,
                Cell = Cell,
                Pad = Pad,
                ServerIP = ServerIP,
                InCombat = InCombat,
                Alive = Alive,
                LoggedIn = LoggedIn,
                IsMember = IsMember,
                Health = Health,
                MaxHealth = MaxHealth,
                Level = Level,
                Gold = Gold,
                CurrentClass = CurrentClass == null ? null : new InventoryItem
                {
                    ID = CurrentClass.ID,
                    Name = CurrentClass.Name,
                    Quantity = CurrentClass.Quantity,
                    MaxStack = CurrentClass.MaxStack,
                    Equipped = CurrentClass.Equipped,
                    CategoryString = CurrentClass.CategoryString
                },
                CurrentClassRank = CurrentClassRank,
                Target = Target == null ? null : new Monster
                {
                    ID = Target.ID,
                    MapID = Target.MapID,
                    Name = Target.Name,
                    HP = Target.HP,
                    MaxHP = Target.MaxHP,
                    State = Target.State,
                    Cell = Target.Cell,
                    Race = Target.Race,
                    FileName = Target.FileName
                },
                Loaded = Loaded,
                AFK = AFK,
                State = State,
                Mana = Mana,
                MaxMana = MaxMana,
                Stats = Stats == null ? null : new PlayerStats
                {
                    Haste = Stats.Haste,
                    Strength = Stats.Strength,
                    Wisdom = Stats.Wisdom,
                    Dexterity = Stats.Dexterity,
                    Endurance = Stats.Endurance,
                    Intellect = Stats.Intellect,
                    Luck = Stats.Luck,
                    AttackPower = Stats.AttackPower,
                    SpellPower = Stats.SpellPower,
                    CriticalChance = Stats.CriticalChance,
                    CriticalMultiplier = Stats.CriticalMultiplier,
                    EvasionChance = Stats.EvasionChance
                },
                X = X,
                Y = Y,
                Position = Position
            };
        }
    }

    /// <summary>
    /// Haritanin anlik goruntusu.
    /// </summary>
    public sealed class MapState
    {
        public string Name { get; set; }
        public string FullName { get; set; }
        public string LastMap { get; set; }
        public int RoomID { get; set; }
        public bool Loaded { get; set; }
        public string FilePath { get; set; }
        public List<string> Cells { get; set; }
        public List<PlayerInfo> Players { get; set; }

        public MapState()
        {
            Name = string.Empty;
            FullName = string.Empty;
            LastMap = string.Empty;
            FilePath = string.Empty;
            Cells = new List<string>();
            Players = new List<PlayerInfo>();
        }
    }

    public sealed class SentPacket
    {
        public string Packet { get; set; }
        public string Type { get; set; }
        public bool ClientSide { get; set; }
        public DateTimeOffset SentAt { get; set; }
    }

    /// <summary>Oyun istemcisine paket/ileti gonderimi (ince tasima katmani).</summary>
    public interface IClientBackend
    {
        bool IsConnected { get; }
        void SendPacket(string packet, string type);
        void SendClientPacket(string packet, string type);
        void SendMessage(string message, string sentBy, bool moderator);
    }

    /// <summary>Zaman ve bekleme kaynagi. Host kendi saatini/iptal mekanizmasini baglayabilir.</summary>
    public interface IClockBackend
    {
        DateTimeOffset UtcNow { get; }
        Task DelayAsync(int milliseconds, CancellationToken token);
    }

    /// <summary>Oyuncu durumu ve oyuncu komutlari.</summary>
    public interface IPlayerBackend
    {
        PlayerState State { get; }
        void SetSpawnPoint(string cell, string pad);
        void Rest(bool full);
        void WalkTo(int x, int y, int speed);
        void Goto(string name);
        void Logout();
    }

    /// <summary>Harita durumu ve harita komutlari.</summary>
    public interface IMapBackend
    {
        MapState State { get; }
        void Join(string map, string cell, string pad, bool ignoreCheck, bool autoCorrect);
        void Jump(string cell, string pad, bool autoCorrect, bool clientOnly);
        void Reload();
        void GetMapItem(int id, int quantity);
    }

    /// <summary>Envanter/banka/gecici ev envanteri durumu ve tasima komutlari.</summary>
    public interface IInventoryBackend
    {
        List<InventoryItem> GetItems(InventoryKind kind);
        int GetSlots(InventoryKind kind);
        bool IsBankLoaded { get; }
        void EquipItem(int itemId);
        void EquipUsableItem(int itemId);
        void MoveToBank(int itemId);
        void MoveHouseToBank(int itemId);
        void MoveToInventory(int itemId);
        void OpenBank();
        void LoadBank(bool waitForLoad);
        bool IsFavorited(int itemId);
    }

    /// <summary>Gorev durumu ve gorev komutlari.</summary>
    public interface IQuestBackend
    {
        List<Quest> GetActive();
        List<Quest> GetTree();
        Quest FindQuest(int id);
        void LoadQuests(int[] ids);
        void Accept(int id);
        void Complete(int id, int itemId, bool special);
        bool UpdateQuest(int id);
        void UpdateQuestValue(int value, int slot);
        bool IsDailyComplete(int id);
        bool HasBeenCompleted(int id);
        bool IsUnlocked(int id);
    }

    /// <summary>Magaza durumu ve alim/satim komutlari.</summary>
    public interface IShopBackend
    {
        bool IsLoaded { get; }
        int ID { get; }
        string Name { get; }
        List<ShopItem> Items { get; }
        List<ShopInfo> LoadedCache { get; set; }
        void Load(int id);
        void Buy(int itemId, int shopItemId, int quantity);
        void Sell(int itemId, int quantity);
    }

    /// <summary>Savas komutlari ve durumu.</summary>
    public interface ICombatBackend
    {
        bool StopAttacking { get; set; }
        bool CounterAttackEnabled { get; }
        bool Attack(int id);
        bool AttackPlayer(string name);
        void CancelTarget();
        void Exit();
        void CancelAutoAttack();
        void SetCounterAttack(bool enabled);
    }

    /// <summary>Yere dusen esyalar ve toplama komutlari.</summary>
    public interface IDropBackend
    {
        List<ItemBase> GetCurrentDrops();
        void Pickup(string name);
        void Pickup(int id);
        void Start();
        void Stop();
    }

    /// <summary>Canavar listeleri.</summary>
    public interface IMonsterBackend
    {
        List<Monster> GetCurrentMonsters();
        List<Monster> GetMapMonsters();
        List<Monster> GetAvailableMonsters();
    }

    /// <summary>Aura durumu.</summary>
    public interface IAuraBackend
    {
        List<Aura> GetAuras(bool self);
        string GetMonsterAura(string monsterName);
        string GetMonsterAura(int monsterId);
    }

    /// <summary>Fraksiyon durumu.</summary>
    public interface IFactionBackend
    {
        List<Faction> GetFactions();
    }

    /// <summary>Sunucu listesi ve oturum komutlari.</summary>
    public interface IServerBackend
    {
        List<Server> CachedServers { get; }
        Task<List<Server>> GetServersAsync(bool forceUpdate, CancellationToken token);
        void Connect(Server server);
        void Logout();
        void Login(string username, string password);
        void Relogin(string serverName);
    }

    /// <summary>Hesap listesi.</summary>
    public interface IAccountBackend
    {
        List<ManagedAccount> GetAllAccounts();
    }

    /// <summary>Beceri bekleme suresi ve kullanim komutlari.</summary>
    public interface ISkillBackend
    {
        int GetSkillCooldownRemaining(int index);
        int GetGlobalCooldownRemaining();
        bool UseSkill(int index);
    }

    /// <summary>Betik yasam dongusu bilgisi (host tarafindan saglanir).</summary>
    public interface IScriptHostBackend
    {
        string LoadedScript { get; }
        string CompiledScript { get; }
        Task RestartScriptAsync(CancellationToken token);
    }

    /// <summary>
    /// Grimoire gibi bir host'un oyun istemcisine baglanmak icin uygulayacagi ince sozlesme.
    /// Alt sozlesmeler konu bazlidir; hepsi ayni arka uc orneginden erisilir.
    /// </summary>
    public interface ISkuaBackend
    {
        IClientBackend Client { get; }
        IClockBackend Clock { get; }
        IPlayerBackend Player { get; }
        IMapBackend Map { get; }
        IInventoryBackend Inventory { get; }
        IQuestBackend Quests { get; }
        IShopBackend Shops { get; }
        ICombatBackend Combat { get; }
        IDropBackend Drops { get; }
        IMonsterBackend Monsters { get; }
        IAuraBackend Auras { get; }
        IFactionBackend Factions { get; }
        IServerBackend Servers { get; }
        IAccountBackend Accounts { get; }
        ISkillBackend Skills { get; }
        IScriptHostBackend Host { get; }
    }

    // ---------------------------------------------------------------------
    // Bellek ici (fake) arka uc: test ve onizleme icin; fare/oyun gerektirmez.
    // ---------------------------------------------------------------------

    public sealed class InMemoryClientBackend : IClientBackend
    {
        public bool IsConnected { get; set; } = true;
        public List<SentPacket> SentPackets { get; } = new List<SentPacket>();
        public List<string> Messages { get; } = new List<string>();

        public void SendPacket(string packet, string type)
        {
            SentPackets.Add(new SentPacket { Packet = packet, Type = type, ClientSide = false, SentAt = DateTimeOffset.UtcNow });
        }

        public void SendClientPacket(string packet, string type)
        {
            SentPackets.Add(new SentPacket { Packet = packet, Type = type, ClientSide = true, SentAt = DateTimeOffset.UtcNow });
        }

        public void SendMessage(string message, string sentBy, bool moderator)
        {
            Messages.Add((moderator ? "[mod] " : string.Empty) + (sentBy ?? string.Empty) + ": " + (message ?? string.Empty));
        }
    }

    public sealed class InMemoryClockBackend : IClockBackend
    {
        public DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public bool UseRealDelay { get; set; } = true;
        public int DelayCount { get; private set; }
        public int LastDelayMilliseconds { get; private set; }

        public Task DelayAsync(int milliseconds, CancellationToken token)
        {
            DelayCount++;
            LastDelayMilliseconds = milliseconds;
            if (token.IsCancellationRequested)
                return Task.FromCanceled(token);

            if (!UseRealDelay || milliseconds <= 0)
                return Task.CompletedTask;

            return Task.Delay(milliseconds, token);
        }
    }

    public sealed class InMemoryPlayerBackend : IPlayerBackend
    {
        public PlayerState State { get; } = new PlayerState
        {
            ID = 1,
            Username = "tester",
            Password = string.Empty,
            Cell = "Enter",
            Pad = "Spawn",
            ServerIP = "127.0.0.1",
            Alive = true,
            LoggedIn = true,
            Health = 100,
            MaxHealth = 100,
            Level = 1,
            Mana = 100,
            MaxMana = 100,
            Loaded = true,
            Stats = new PlayerStats()
        };

        public string SpawnCell { get; private set; } = "Enter";
        public string SpawnPad { get; private set; } = "Spawn";
        public bool Rested { get; private set; }
        public List<string> WalkHistory { get; } = new List<string>();

        public void SetSpawnPoint(string cell, string pad)
        {
            SpawnCell = cell ?? SpawnCell;
            SpawnPad = pad ?? SpawnPad;
        }

        public void Rest(bool full)
        {
            Rested = true;
            State.InCombat = false;
            if (full)
            {
                State.Health = State.MaxHealth;
                State.Mana = State.MaxMana;
            }
        }

        public void WalkTo(int x, int y, int speed)
        {
            State.X = x;
            State.Y = y;
            State.Position = new Point(x, y);
            WalkHistory.Add("walk:" + x + "," + y + "," + speed);
        }

        public void Goto(string name)
        {
            WalkHistory.Add("goto:" + (name ?? string.Empty));
        }

        public void Logout()
        {
            State.LoggedIn = false;
        }
    }

    public sealed class InMemoryMapBackend : IMapBackend
    {
        public MapState State { get; } = new MapState { Name = "battleon", FullName = "battleon-1", Loaded = true, FilePath = "Maps/battleon.swf" };
        public List<string> JoinHistory { get; } = new List<string>();
        public List<string> JumpHistory { get; } = new List<string>();
        public List<string> MapItemHistory { get; } = new List<string>();
        public int ReloadCount { get; private set; }

        public void Join(string map, string cell, string pad, bool ignoreCheck, bool autoCorrect)
        {
            JoinHistory.Add((map ?? string.Empty) + "|" + (cell ?? string.Empty) + "|" + (pad ?? string.Empty));
            State.LastMap = State.Name;
            State.Name = map ?? string.Empty;
            State.FullName = State.Name;
            State.Loaded = true;
        }

        public void Jump(string cell, string pad, bool autoCorrect, bool clientOnly)
        {
            JumpHistory.Add((cell ?? string.Empty) + "|" + (pad ?? string.Empty));
        }

        public void Reload()
        {
            ReloadCount++;
        }

        public void GetMapItem(int id, int quantity)
        {
            MapItemHistory.Add(id + "x" + quantity);
        }
    }

    public sealed class InMemoryInventoryBackend : IInventoryBackend
    {
        private readonly Dictionary<InventoryKind, List<InventoryItem>> _items = new Dictionary<InventoryKind, List<InventoryItem>>();
        private readonly Dictionary<InventoryKind, int> _slots = new Dictionary<InventoryKind, int>();
        public HashSet<int> FavoritedItemIds { get; } = new HashSet<int>();
        public List<int> EquipHistory { get; } = new List<int>();
        public List<int> UsableHistory { get; } = new List<int>();
        public int OpenBankCount { get; private set; }
        public int LoadBankCount { get; private set; }

        public InMemoryInventoryBackend()
        {
            foreach (InventoryKind kind in Enum.GetValues(typeof(InventoryKind)))
            {
                _items[kind] = new List<InventoryItem>();
                _slots[kind] = kind == InventoryKind.Bank ? 100 : 50;
            }

            IsBankLoaded = true;
        }

        public bool IsBankLoaded { get; set; }

        public List<InventoryItem> Inventory { get { return _items[InventoryKind.Inventory]; } }
        public List<InventoryItem> Bank { get { return _items[InventoryKind.Bank]; } }
        public List<InventoryItem> Temp { get { return _items[InventoryKind.Temp]; } }
        public List<InventoryItem> House { get { return _items[InventoryKind.House]; } }

        public List<InventoryItem> GetItems(InventoryKind kind)
        {
            return _items[kind];
        }

        public int GetSlots(InventoryKind kind)
        {
            return _slots[kind];
        }

        public void SetSlots(InventoryKind kind, int slots)
        {
            _slots[kind] = slots;
        }

        public void EquipItem(int itemId)
        {
            EquipHistory.Add(itemId);
            InventoryItem item = Find(_items[InventoryKind.Inventory], itemId);
            if (item != null)
                item.Equipped = true;
        }

        public void EquipUsableItem(int itemId)
        {
            UsableHistory.Add(itemId);
            InventoryItem item = Find(_items[InventoryKind.Inventory], itemId);
            if (item != null)
                item.Equipped = true;
        }

        public void MoveToBank(int itemId)
        {
            InventoryItem item = Find(_items[InventoryKind.Inventory], itemId);
            if (item == null)
                return;

            _items[InventoryKind.Inventory].Remove(item);
            InventoryItem existing = Find(_items[InventoryKind.Bank], itemId);
            if (existing != null)
                existing.Quantity += item.Quantity;
            else
                _items[InventoryKind.Bank].Add(item);
        }

        public void MoveToInventory(int itemId)
        {
            InventoryItem item = Find(_items[InventoryKind.Bank], itemId);
            if (item == null)
                return;

            _items[InventoryKind.Bank].Remove(item);
            InventoryItem existing = Find(_items[InventoryKind.Inventory], itemId);
            if (existing != null)
                existing.Quantity += item.Quantity;
            else
                _items[InventoryKind.Inventory].Add(item);
        }

        public void MoveHouseToBank(int itemId)
        {
            InventoryItem item = Find(_items[InventoryKind.House], itemId);
            if (item == null)
                return;

            _items[InventoryKind.House].Remove(item);
            InventoryItem existing = Find(_items[InventoryKind.Bank], itemId);
            if (existing != null)
                existing.Quantity += item.Quantity;
            else
                _items[InventoryKind.Bank].Add(item);
        }

        public void OpenBank()
        {
            OpenBankCount++;
        }

        public void LoadBank(bool waitForLoad)
        {
            LoadBankCount++;
            IsBankLoaded = true;
        }

        public bool IsFavorited(int itemId)
        {
            return FavoritedItemIds.Contains(itemId);
        }

        private static InventoryItem Find(List<InventoryItem> items, int itemId)
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i].ID == itemId)
                    return items[i];
            }

            return null;
        }
    }

    public sealed class InMemoryQuestBackend : IQuestBackend
    {
        public Dictionary<int, Quest> Quests { get; } = new Dictionary<int, Quest>();
        public List<int> ActiveIds { get; } = new List<int>();
        public List<int> TreeIds { get; } = new List<int>();
        public HashSet<int> CompletedIds { get; } = new HashSet<int>();
        public HashSet<int> DailyCompletedIds { get; } = new HashSet<int>();
        public HashSet<int> UnlockedIds { get; } = new HashSet<int>();
        public List<int> LoadedIds { get; } = new List<int>();
        public List<int> AcceptHistory { get; } = new List<int>();
        public List<string> CompleteHistory { get; } = new List<string>();
        public List<string> UpdateValueHistory { get; } = new List<string>();

        public List<Quest> GetActive()
        {
            var result = new List<Quest>();
            foreach (int id in ActiveIds)
            {
                Quest quest;
                if (Quests.TryGetValue(id, out quest))
                    result.Add(quest);
            }

            return result;
        }

        public List<Quest> GetTree()
        {
            var result = new List<Quest>();
            foreach (int id in TreeIds)
            {
                Quest quest;
                if (Quests.TryGetValue(id, out quest))
                    result.Add(quest);
            }

            return result;
        }

        public Quest FindQuest(int id)
        {
            Quest quest;
            return Quests.TryGetValue(id, out quest) ? quest : null;
        }

        public void LoadQuests(int[] ids)
        {
            if (ids == null)
                return;

            foreach (int id in ids)
            {
                if (!LoadedIds.Contains(id))
                    LoadedIds.Add(id);
            }
        }

        public void Accept(int id)
        {
            AcceptHistory.Add(id);
            Quest quest = FindQuest(id);
            if (quest != null)
                quest.Status = "In Progress";
            if (!ActiveIds.Contains(id))
                ActiveIds.Add(id);
        }

        public void Complete(int id, int itemId, bool special)
        {
            CompleteHistory.Add(id + "|" + itemId + "|" + special);
            Quest quest = FindQuest(id);
            if (quest != null)
                quest.Status = "Completed";
            ActiveIds.Remove(id);
            CompletedIds.Add(id);
        }

        public bool UpdateQuest(int id)
        {
            return Quests.ContainsKey(id);
        }

        public void UpdateQuestValue(int value, int slot)
        {
            UpdateValueHistory.Add(value + "|" + slot);
        }

        public bool IsDailyComplete(int id)
        {
            return DailyCompletedIds.Contains(id);
        }

        public bool HasBeenCompleted(int id)
        {
            return CompletedIds.Contains(id);
        }

        public bool IsUnlocked(int id)
        {
            return UnlockedIds.Contains(id);
        }
    }

    public sealed class InMemoryShopBackend : IShopBackend
    {
        private List<ShopInfo> _cache = new List<ShopInfo>();
        private ShopInfo _current;

        public List<string> BuyHistory { get; } = new List<string>();
        public List<string> SellHistory { get; } = new List<string>();

        public bool IsLoaded { get { return _current != null; } }
        public int ID { get { return _current == null ? 0 : _current.ID; } }
        public string Name { get { return _current == null ? null : _current.Name; } }
        public List<ShopItem> Items
        {
            get { return _current == null ? new List<ShopItem>() : (_current.Items ?? new List<ShopItem>()); }
        }

        public List<ShopInfo> LoadedCache
        {
            get { return _cache; }
            set { _cache = value ?? new List<ShopInfo>(); }
        }

        public void Load(int id)
        {
            for (int i = 0; i < _cache.Count; i++)
            {
                if (_cache[i].ID == id)
                {
                    _current = _cache[i];
                    return;
                }
            }

            _current = new ShopInfo { ID = id, Name = string.Empty, Items = new List<ShopItem>() };
        }

        public void Buy(int itemId, int shopItemId, int quantity)
        {
            BuyHistory.Add(itemId + "|" + shopItemId + "|" + quantity);
        }

        public void Sell(int itemId, int quantity)
        {
            SellHistory.Add(itemId + "|" + quantity);
        }
    }

    public sealed class InMemoryCombatBackend : ICombatBackend
    {
        public bool StopAttacking { get; set; }
        public bool CounterAttackEnabled { get; private set; }
        public int? LastAttackId { get; private set; }
        public string LastAttackPlayer { get; private set; }
        public List<string> History { get; } = new List<string>();
        public int CancelTargetCount { get; private set; }
        public int ExitCount { get; private set; }
        public int CancelAutoAttackCount { get; private set; }

        public bool Attack(int id)
        {
            LastAttackId = id;
            History.Add("attack:" + id);
            return true;
        }

        public bool AttackPlayer(string name)
        {
            LastAttackPlayer = name;
            History.Add("attack-player:" + (name ?? string.Empty));
            return true;
        }

        public void CancelTarget()
        {
            CancelTargetCount++;
            History.Add("cancel-target");
        }

        public void Exit()
        {
            ExitCount++;
            History.Add("exit");
        }

        public void CancelAutoAttack()
        {
            CancelAutoAttackCount++;
            History.Add("cancel-auto-attack");
        }

        public void SetCounterAttack(bool enabled)
        {
            CounterAttackEnabled = enabled;
            History.Add("counter:" + enabled);
        }
    }

    public sealed class InMemoryDropBackend : IDropBackend
    {
        public List<ItemBase> CurrentDrops { get; } = new List<ItemBase>();
        public List<string> PickupHistory { get; } = new List<string>();
        public bool IsRunning { get; private set; }
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }

        public List<ItemBase> GetCurrentDrops() { return CurrentDrops; }

        public void Pickup(string name)
        {
            PickupHistory.Add("name:" + (name ?? string.Empty));
        }

        public void Pickup(int id)
        {
            PickupHistory.Add("id:" + id);
        }

        public void Start()
        {
            IsRunning = true;
            StartCount++;
        }

        public void Stop()
        {
            IsRunning = false;
            StopCount++;
        }
    }

    public sealed class InMemoryMonsterBackend : IMonsterBackend
    {
        public List<Monster> CurrentMonsters { get; } = new List<Monster>();
        public List<Monster> MapMonsters { get; } = new List<Monster>();
        public List<Monster> AvailableMonsters { get; } = new List<Monster>();

        public List<Monster> GetCurrentMonsters() { return CurrentMonsters; }
        public List<Monster> GetMapMonsters() { return MapMonsters; }
        public List<Monster> GetAvailableMonsters() { return AvailableMonsters; }
    }

    public sealed class InMemoryAuraBackend : IAuraBackend
    {
        public List<Aura> SelfAuras { get; } = new List<Aura>();
        public List<Aura> TargetAuras { get; } = new List<Aura>();
        public Dictionary<string, string> MonsterAurasByName { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, string> MonsterAurasById { get; } = new Dictionary<int, string>();

        public List<Aura> GetAuras(bool self)
        {
            return self ? SelfAuras : TargetAuras;
        }

        public string GetMonsterAura(string monsterName)
        {
            string value;
            return monsterName != null && MonsterAurasByName.TryGetValue(monsterName, out value) ? value : string.Empty;
        }

        public string GetMonsterAura(int monsterId)
        {
            string value;
            return MonsterAurasById.TryGetValue(monsterId, out value) ? value : string.Empty;
        }
    }

    public sealed class InMemoryFactionBackend : IFactionBackend
    {
        public List<Faction> Factions { get; } = new List<Faction>();

        public List<Faction> GetFactions() { return Factions; }
    }

    public sealed class InMemoryServerBackend : IServerBackend
    {
        private List<Server> _cached = new List<Server>();

        public List<Server> AvailableServers { get; } = new List<Server>();
        public string ConnectedServer { get; private set; }
        public string LastLoginUser { get; private set; }
        public int LogoutCount { get; private set; }
        public List<string> ReloginHistory { get; } = new List<string>();

        public List<Server> CachedServers { get { return _cached; } }

        public Task<List<Server>> GetServersAsync(bool forceUpdate, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return Task.FromCanceled<List<Server>>(token);

            if (forceUpdate || _cached.Count == 0)
                _cached = new List<Server>(AvailableServers);

            return Task.FromResult(new List<Server>(_cached));
        }

        public void Connect(Server server)
        {
            ConnectedServer = server == null ? null : server.Name;
        }

        public void Logout()
        {
            LogoutCount++;
            ConnectedServer = null;
        }

        public void Login(string username, string password)
        {
            LastLoginUser = username;
        }

        public void Relogin(string serverName)
        {
            ReloginHistory.Add(serverName ?? string.Empty);
            ConnectedServer = serverName;
        }
    }

    public sealed class InMemoryAccountBackend : IAccountBackend
    {
        public List<ManagedAccount> Accounts { get; } = new List<ManagedAccount>();

        public List<ManagedAccount> GetAllAccounts() { return Accounts; }
    }

    public sealed class InMemorySkillBackend : ISkillBackend
    {
        public Dictionary<int, int> Cooldowns { get; } = new Dictionary<int, int>();
        public int GlobalCooldown { get; set; }
        public List<int> UsedSkills { get; } = new List<int>();
        public bool AllowSkillUse { get; set; } = true;

        public int GetSkillCooldownRemaining(int index)
        {
            int value;
            return Cooldowns.TryGetValue(index, out value) ? value : 0;
        }

        public int GetGlobalCooldownRemaining()
        {
            return GlobalCooldown;
        }

        public bool UseSkill(int index)
        {
            if (!AllowSkillUse)
                return false;

            UsedSkills.Add(index);
            return true;
        }
    }

    public sealed class InMemoryScriptHostBackend : IScriptHostBackend
    {
        public string LoadedScript { get; set; }
        public string CompiledScript { get; set; }
        public int RestartCount { get; private set; }

        public Task RestartScriptAsync(CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return Task.FromCanceled(token);

            RestartCount++;
            return Task.CompletedTask;
        }
    }

    /// <summary>
    /// Tum alt sozlesmeleri bellek icinde saglayan sahte arka uc.
    /// Testlerde ve host onizlemelerinde gercek oyun istemcisi olmadan kullanilir.
    /// </summary>
    public sealed class InMemorySkuaBackend : ISkuaBackend
    {
        public InMemoryClientBackend ClientBackend { get; } = new InMemoryClientBackend();
        public InMemoryClockBackend ClockBackend { get; } = new InMemoryClockBackend();
        public InMemoryPlayerBackend PlayerBackend { get; } = new InMemoryPlayerBackend();
        public InMemoryMapBackend MapBackend { get; } = new InMemoryMapBackend();
        public InMemoryInventoryBackend InventoryBackend { get; } = new InMemoryInventoryBackend();
        public InMemoryQuestBackend QuestBackend { get; } = new InMemoryQuestBackend();
        public InMemoryShopBackend ShopBackend { get; } = new InMemoryShopBackend();
        public InMemoryCombatBackend CombatBackend { get; } = new InMemoryCombatBackend();
        public InMemoryDropBackend DropBackend { get; } = new InMemoryDropBackend();
        public InMemoryMonsterBackend MonsterBackend { get; } = new InMemoryMonsterBackend();
        public InMemoryAuraBackend AuraBackend { get; } = new InMemoryAuraBackend();
        public InMemoryFactionBackend FactionBackend { get; } = new InMemoryFactionBackend();
        public InMemoryServerBackend ServerBackend { get; } = new InMemoryServerBackend();
        public InMemoryAccountBackend AccountBackend { get; } = new InMemoryAccountBackend();
        public InMemorySkillBackend SkillBackend { get; } = new InMemorySkillBackend();
        public InMemoryScriptHostBackend HostBackend { get; } = new InMemoryScriptHostBackend();

        public IClientBackend Client { get { return ClientBackend; } }
        public IClockBackend Clock { get { return ClockBackend; } }
        public IPlayerBackend Player { get { return PlayerBackend; } }
        public IMapBackend Map { get { return MapBackend; } }
        public IInventoryBackend Inventory { get { return InventoryBackend; } }
        public IQuestBackend Quests { get { return QuestBackend; } }
        public IShopBackend Shops { get { return ShopBackend; } }
        public ICombatBackend Combat { get { return CombatBackend; } }
        public IDropBackend Drops { get { return DropBackend; } }
        public IMonsterBackend Monsters { get { return MonsterBackend; } }
        public IAuraBackend Auras { get { return AuraBackend; } }
        public IFactionBackend Factions { get { return FactionBackend; } }
        public IServerBackend Servers { get { return ServerBackend; } }
        public IAccountBackend Accounts { get { return AccountBackend; } }
        public ISkillBackend Skills { get { return SkillBackend; } }
        public IScriptHostBackend Host { get { return HostBackend; } }
    }
}
