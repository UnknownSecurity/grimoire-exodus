using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;
using Skua.Core.Backends;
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
using Grimoire.Networking;
using Grimoire.Tools;
using Grimoire.UI;
using GAura = Grimoire.Game.Data.Aura;
using GFlash = Grimoire.Tools.Flash;
using GFaction = Grimoire.Game.Data.Faction;
using GItem = Grimoire.Game.Data.InventoryItem;
using GItemBase = Grimoire.Game.Data.ItemBase;
using GMonster = Grimoire.Game.Data.Monster;
using GPlayer = Grimoire.Game.Player;
using GPlayerInfo = Grimoire.Game.PlayerInfo;
using GQuest = Grimoire.Game.Data.Quest;
using GServer = Grimoire.Game.Data.Server;
using GShop = Grimoire.Game.Data.Shop;
using GShopInfo = Grimoire.Game.Data.ShopInfo;
using GTempItem = Grimoire.Game.Data.TempItem;
using GWorld = Grimoire.Game.World;

namespace Grimoire.SkuaIntegration
{
    /// <summary>
    /// Grimoire Exodus istemci API'lerini (Player/World/Flash/Proxy) Skua uyumluluk
    /// katmaninin <see cref="ISkuaBackend"/> sozlesmesine baglayan adaptor.
    /// Tum alt sozlesmeler ayni oturumun statik Grimoire API'lerini kullanir;
    /// istemci hazir degilken (Flash koprusu yokken) okumalar guvenli varsayilan doner.
    /// </summary>
    public sealed class GrimoireSkuaBackend : ISkuaBackend
    {
        private readonly ClientAdapter _client = new ClientAdapter();
        private readonly ClockAdapter _clock = new ClockAdapter();
        private readonly PlayerAdapter _player = new PlayerAdapter();
        private readonly MapAdapter _map = new MapAdapter();
        private readonly InventoryAdapter _inventory = new InventoryAdapter();
        private readonly QuestAdapter _quests = new QuestAdapter();
        private readonly ShopAdapter _shops = new ShopAdapter();
        private readonly CombatAdapter _combat = new CombatAdapter();
        private readonly DropAdapter _drops = new DropAdapter();
        private readonly MonsterAdapter _monsters = new MonsterAdapter();
        private readonly AuraAdapter _auras = new AuraAdapter();
        private readonly FactionAdapter _factions = new FactionAdapter();
        private readonly ServerAdapter _servers = new ServerAdapter();
        private readonly AccountAdapter _accounts = new AccountAdapter();
        private readonly SkillAdapter _skills = new SkillAdapter();
        private readonly HostAdapter _host = new HostAdapter();

        public IClientBackend Client { get { return _client; } }
        public IClockBackend Clock { get { return _clock; } }
        public IPlayerBackend Player { get { return _player; } }
        public IMapBackend Map { get { return _map; } }
        public IInventoryBackend Inventory { get { return _inventory; } }
        public IQuestBackend Quests { get { return _quests; } }
        public IShopBackend Shops { get { return _shops; } }
        public ICombatBackend Combat { get { return _combat; } }
        public IDropBackend Drops { get { return _drops; } }
        public IMonsterBackend Monsters { get { return _monsters; } }
        public IAuraBackend Auras { get { return _auras; } }
        public IFactionBackend Factions { get { return _factions; } }
        public IServerBackend Servers { get { return _servers; } }
        public IAccountBackend Accounts { get { return _accounts; } }
        public ISkillBackend Skills { get { return _skills; } }
        public IScriptHostBackend Host { get { return _host; } }

        /// <summary>Host tarafindan atanan yuklu/derlenmis betik adi (IScriptStatus icin).</summary>
        public string LoadedScript
        {
            get { return _host.LoadedScript; }
            set { _host.LoadedScript = value; }
        }

        public string CompiledScript
        {
            get { return _host.CompiledScript; }
            set { _host.CompiledScript = value; }
        }

        /// <summary>Host'un "betigi yeniden baslat" islemi; atanmazsa bos gorev doner.</summary>
        public Func<CancellationToken, Task> RestartHandler
        {
            get { return _host.RestartHandler; }
            set { _host.RestartHandler = value; }
        }

        internal static T Safe<T>(Func<T> read, T fallback)
        {
            try
            {
                T value = read();
                return value == null ? fallback : value;
            }
            catch (Exception)
            {
                return fallback;
            }
        }

        // -----------------------------------------------------------------
        // Donusum yardimcilari (Grimoire modelleri -> Skua modelleri)
        // -----------------------------------------------------------------

        private static InventoryItem ToSkuaItem(GItem item)
        {
            if (item == null)
                return null;

            return new InventoryItem
            {
                ID = item.Id,
                Name = item.Name,
                Quantity = item.Quantity,
                MaxStack = item.MaxStack,
                Coins = item.IsAcItem,
                Upgrade = item.IsMemberOnly,
                Description = item.Description,
                Wearing = item.IsEquipped,
                CategoryString = item.Category,
                Equipped = item.IsEquipped,
                CharItemID = item.CharItemId,
                Level = item.Level,
                House = item.IsHouseItem,
                Temp = item.IsTemporary,
                FileName = item.File,
                FileLink = item.Link
            };
        }

        private static ItemBase ToSkuaItemBase(GItem item)
        {
            if (item == null)
                return null;

            return new ItemBase
            {
                ID = item.Id,
                Name = item.Name,
                Quantity = item.Quantity,
                MaxStack = item.MaxStack,
                Coins = item.IsAcItem,
                Upgrade = item.IsMemberOnly,
                Description = item.Description,
                Wearing = item.IsEquipped,
                CategoryString = item.Category,
                House = item.IsHouseItem,
                Temp = item.IsTemporary,
                FileName = item.File,
                FileLink = item.Link
            };
        }

        private static ItemBase ToSkuaItemBase(GItemBase item)
        {
            if (item == null)
                return null;

            return new ItemBase
            {
                ID = item.ID,
                Name = item.Name,
                Quantity = item.Quantity,
                MaxStack = item.MaxStack,
                Coins = item.Coins,
                Upgrade = item.Upgrade,
                Description = item.Description,
                CategoryString = item.Category,
                Temp = item.Temp,
                FileName = item.File,
                FileLink = item.Link
            };
        }

        private static ItemBase ToSkuaItemBase(GTempItem item)
        {
            if (item == null)
                return null;

            return new ItemBase
            {
                ID = item.Id,
                Name = item.Name,
                Quantity = item.Quantity,
                MaxStack = item.MaxStack,
                Coins = item.IsAcItem,
                Upgrade = item.IsMemberOnly,
                Description = item.Description,
                CategoryString = item.Type,
                Temp = true,
                FileLink = item.Link
            };
        }

        private static Monster ToSkuaMonster(GMonster monster)
        {
            if (monster == null)
                return null;

            return new Monster
            {
                ID = monster.Id,
                MapID = monster.MonMapID,
                Name = monster.Name,
                HP = monster.Health,
                MaxHP = monster.MaxHealth,
                State = monster.CurrentState,
                Cell = monster.Cell,
                Race = monster.Race
            };
        }

        private static Aura ToSkuaAura(GAura aura)
        {
            if (aura == null)
                return null;

            int remainingMs = Safe(() => aura.Duration, 0);
            return new Aura
            {
                Name = aura.Name,
                Value = aura.Value,
                Type = aura.disableType,
                Duration = Math.Max(0, remainingMs / 1000),
                UnixTimeStamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };
        }

        private static Faction ToSkuaFaction(GFaction faction)
        {
            if (faction == null)
                return null;

            return new Faction
            {
                ID = faction.ID,
                Name = faction.Name,
                Rank = faction.Rank,
                Rep = faction.Rep,
                RequiredRep = faction.RequiredRep
            };
        }

        private static Server ToSkuaServer(GServer server)
        {
            if (server == null)
                return null;

            return new Server
            {
                Name = server.Name,
                IP = server.Ip,
                Port = server.Port,
                PlayerCount = server.PlayerCount,
                Online = server.IsOnline,
                Upgrade = server.IsMemberOnly,
                MaxPlayers = server.MaxCount
            };
        }

        private static PlayerInfo ToSkuaPlayerInfo(GPlayerInfo player)
        {
            if (player == null)
                return null;

            return new PlayerInfo
            {
                Name = string.IsNullOrEmpty(player.Username) ? player.Name : player.Username,
                Level = player.Level,
                HP = player.HP,
                MaxHP = player.MaxHP,
                MP = player.MP,
                MaxMP = 0,
                Cell = player.Cell,
                Pad = player.Pad
            };
        }

        private static Quest ToSkuaQuest(GQuest quest)
        {
            if (quest == null)
                return null;

            return new Quest
            {
                ID = quest.Id,
                Slot = quest.Slot,
                Value = quest.Value,
                Name = quest.Name,
                Description = quest.Description,
                EndText = quest.EndText,
                Once = quest.IsNotRepeatable,
                Upgrade = quest.IsMemberOnly,
                Level = quest.Level,
                RequiredClassPoints = quest.RequiredClassPoints,
                RequiredFactionId = quest.FactionId,
                RequiredFactionRep = quest.RequiredReputation,
                Gold = quest.GoldReward,
                XP = quest.ExperienceReward,
                Requirements = quest.RequiredItems == null
                    ? new List<ItemBase>()
                    : quest.RequiredItems.Select(ToSkuaItemBase).ToList(),
                Rewards = quest.Rewards == null
                    ? new List<ItemBase>()
                    : quest.Rewards.Select(ToSkuaItemBase).ToList(),
                SimpleRewards = quest.oRewards == null
                    ? new List<SimpleReward>()
                    : quest.oRewards.Select(r => new SimpleReward
                    {
                        ID = r.ID,
                        Name = r.Name,
                        Quantity = r.Quantity,
                        MaxStack = r.MaxStack,
                        Coins = r.Coins,
                        Upgrade = r.Upgrade,
                        Description = r.Description,
                        CategoryString = r.Category
                    }).ToList()
            };
        }

        private static ShopItem ToSkuaShopItem(GItem item)
        {
            if (item == null)
                return null;

            return new ShopItem
            {
                ID = item.Id,
                Name = item.Name,
                Quantity = item.Quantity,
                MaxStack = item.MaxStack,
                Coins = item.IsAcItem,
                Upgrade = item.IsMemberOnly,
                Description = item.Description,
                CategoryString = item.Category,
                Cost = item.Cost,
                ShopItemID = item.ShopItemId,
                Level = item.Level,
                FileName = item.File,
                FileLink = item.Link
            };
        }

        private static ShopInfo ToSkuaShopInfo(GShopInfo shop)
        {
            if (shop == null)
                return null;

            return new ShopInfo
            {
                ID = shop.Id,
                Name = shop.Name,
                Items = shop.Items == null
                    ? new List<ShopItem>()
                    : shop.Items.Select(ToSkuaShopItem).ToList()
            };
        }

        private static GShopInfo ToGrimoireShopInfo(ShopInfo shop)
        {
            if (shop == null)
                return null;

            return new GShopInfo
            {
                Id = shop.ID,
                Name = shop.Name,
                Items = shop.Items == null
                    ? new List<GItem>()
                    : shop.Items.Select(s => new GItem
                    {
                        Id = s.ID,
                        Name = s.Name,
                        Quantity = s.Quantity,
                        MaxStack = s.MaxStack,
                        IsAcItem = s.Coins,
                        IsMemberOnly = s.Upgrade,
                        Description = s.Description,
                        Category = s.CategoryString,
                        Cost = s.Cost,
                        ShopItemId = s.ShopItemID,
                        Level = s.Level,
                        File = s.FileName,
                        Link = s.FileLink
                    }).ToList()
            };
        }

        // -----------------------------------------------------------------
        // Alt sozlesme uygulamalari
        // -----------------------------------------------------------------

        private sealed class ClientAdapter : IClientBackend
        {
            public bool IsConnected
            {
                get { return Safe(() => GPlayer.IsLoggedIn, false); }
            }

            public void SendPacket(string packet, string type)
            {
                if (string.IsNullOrEmpty(packet))
                    return;

                Safe(() => { GWorld.SendPacket(packet, string.IsNullOrEmpty(type) ? "String" : type); return true; }, false);
            }

            public void SendClientPacket(string packet, string type)
            {
                if (string.IsNullOrEmpty(packet))
                    return;

                Safe(() => { GWorld.SendClientPacket(packet, string.IsNullOrEmpty(type) ? "str" : type); return true; }, false);
            }

            public void SendMessage(string message, string sentBy, bool moderator)
            {
                if (message == null)
                    return;

                string prefix = moderator ? "%xt%warning%-1%" : "%xt%server%-1%";
                string payload = string.IsNullOrEmpty(sentBy) ? message : sentBy + ": " + message;
                Safe(() =>
                {
                    Proxy proxy = Proxy.Instance;
                    if (proxy != null)
                        proxy.SendToClient(prefix + payload + "%");
                    return true;
                }, false);
            }
        }

        private sealed class ClockAdapter : IClockBackend
        {
            public DateTimeOffset UtcNow
            {
                get { return DateTimeOffset.UtcNow; }
            }

            public Task DelayAsync(int milliseconds, CancellationToken token)
            {
                if (token.IsCancellationRequested)
                    return Task.FromCanceled(token);

                return milliseconds <= 0 ? Task.CompletedTask : Task.Delay(milliseconds, token);
            }
        }

        private sealed class PlayerAdapter : IPlayerBackend
        {
            public PlayerState State
            {
                get
                {
                    int x = Safe(() => (int)ReadPosition(0), 0);
                    int y = Safe(() => (int)ReadPosition(1), 0);
                    return new PlayerState
                    {
                        ID = Safe(() => GPlayer.UserID, 0),
                        Username = Safe(() => GPlayer.Username, string.Empty),
                        Password = string.Empty,
                        Cell = Safe(() => GPlayer.Cell, string.Empty),
                        Pad = Safe(() => GPlayer.Pad, "Spawn"),
                        ServerIP = Safe(() => GWorld.CurrentServer == null ? string.Empty : GWorld.CurrentServer.Ip, string.Empty),
                        InCombat = Safe(() => GPlayer.CurrentState == GPlayer.State.InCombat, false),
                        Alive = Safe(() => GPlayer.IsAlive, false),
                        LoggedIn = Safe(() => GPlayer.IsLoggedIn, false),
                        IsMember = Safe(() => GPlayer.IsMember, false),
                        Health = Safe(() => GPlayer.Health, 0),
                        MaxHealth = Safe(() => GPlayer.HealthMax, 0),
                        Level = Safe(() => GPlayer.Level, 0),
                        Gold = Safe(() => GPlayer.Gold, 0),
                        CurrentClass = Safe(ReadCurrentClass, null),
                        CurrentClassRank = 0,
                        Target = null,
                        Loaded = Safe(() => GPlayer.HasLoadedAvatar() || GWorld.IsGameLoaded(), false),
                        AFK = Safe(() => GPlayer.IsAfk, false),
                        State = Safe(() => (int)GPlayer.CurrentState, 0),
                        Mana = Safe(() => GPlayer.Mana, 0),
                        MaxMana = Safe(() => GPlayer.ManaMax, 0),
                        Stats = new PlayerStats(),
                        X = x,
                        Y = y,
                        Position = new Point(x, y)
                    };
                }
            }

            public void SetSpawnPoint(string cell, string pad)
            {
                Safe(() =>
                {
                    if (!string.IsNullOrEmpty(cell) && !string.IsNullOrEmpty(pad))
                    {
                        string currentCell = GPlayer.Cell;
                        string currentPad = GPlayer.Pad;
                        if (!string.Equals(currentCell, cell, StringComparison.OrdinalIgnoreCase) ||
                            !string.Equals(currentPad, pad, StringComparison.OrdinalIgnoreCase))
                        {
                            GPlayer.MoveToCell(cell, pad);
                        }
                    }
                    GPlayer.SetSpawnPoint();
                    return true;
                }, false);
            }

            public void Rest(bool full)
            {
                Safe(() => { GPlayer.Rest(); return true; }, false);
            }

            public void WalkTo(int x, int y, int speed)
            {
                Safe(() =>
                {
                    GPlayer.WalkToPoint(x.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        y.ToString(System.Globalization.CultureInfo.InvariantCulture));
                    return true;
                }, false);
            }

            public void Goto(string name)
            {
                if (string.IsNullOrEmpty(name))
                    return;

                Safe(() => { GPlayer.GoToPlayer(name); return true; }, false);
            }

            public void Logout()
            {
                Safe(() => { GPlayer.Logout(); return true; }, false);
            }

            private static float ReadPosition(int index)
            {
                float[] position = GPlayer.Position;
                return position != null && position.Length > index ? position[index] : 0f;
            }

            private static InventoryItem ReadCurrentClass()
            {
                string className = GPlayer.Class;
                List<GItem> items = GPlayer.Inventory.Items;
                if (items != null)
                {
                    GItem equipped = items.FirstOrDefault(i => i.IsEquipped &&
                        string.Equals(i.Category, "Class", StringComparison.OrdinalIgnoreCase));
                    if (equipped != null)
                        return ToSkuaItem(equipped);
                }

                if (string.IsNullOrEmpty(className))
                    return null;

                return new InventoryItem
                {
                    Name = className,
                    CategoryString = "Class",
                    Equipped = true
                };
            }
        }

        private sealed class MapAdapter : IMapBackend
        {
            private string _lastMap = string.Empty;

            public MapState State
            {
                get
                {
                    return new MapState
                    {
                        Name = Safe(() => GPlayer.Map, string.Empty),
                        FullName = Safe(() => Grimoire.Game.Data.Map.Area, string.Empty),
                        LastMap = _lastMap,
                        RoomID = Safe(() => GWorld.RoomId, 0),
                        Loaded = Safe(() => GWorld.IsGameLoaded() && !GWorld.IsMapLoading, false),
                        FilePath = Safe(() => GWorld.CurrentMap == null ? string.Empty : GWorld.CurrentMap.FilePath, string.Empty),
                        Cells = Safe(() => GWorld.Cells == null ? new List<string>() : GWorld.Cells.ToList(), new List<string>()),
                        Players = Safe(() => GWorld.Players.Select(ToSkuaPlayerInfo).ToList(), new List<PlayerInfo>())
                    };
                }
            }

            public void Join(string map, string cell, string pad, bool ignoreCheck, bool autoCorrect)
            {
                if (string.IsNullOrEmpty(map))
                    return;

                _lastMap = Safe(() => GPlayer.Map, string.Empty);
                Safe(() =>
                {
                    GPlayer.JoinMap(map, string.IsNullOrEmpty(cell) ? "Enter" : cell,
                        string.IsNullOrEmpty(pad) ? "Spawn" : pad);
                    return true;
                }, false);
            }

            public void Jump(string cell, string pad, bool autoCorrect, bool clientOnly)
            {
                if (string.IsNullOrEmpty(cell))
                    return;

                Safe(() =>
                {
                    GPlayer.MoveToCell(cell, string.IsNullOrEmpty(pad) ? "Spawn" : pad);
                    return true;
                }, false);
            }

            public void Reload()
            {
                Safe(() => { GWorld.ReloadCurrentMap(); return true; }, false);
            }

            public void GetMapItem(int id, int quantity)
            {
                Safe(() => { GPlayer.GetMapItem(id); return true; }, false);
            }
        }

        private sealed class InventoryAdapter : IInventoryBackend
        {
            public bool IsBankLoaded
            {
                get { return Safe(() => GPlayer.Bank.IsBankLoaded, false); }
            }

            public List<InventoryItem> GetItems(InventoryKind kind)
            {
                try
                {
                    switch (kind)
                    {
                        case InventoryKind.Inventory:
                            return Safe(() => GPlayer.Inventory.Items == null
                                ? new List<InventoryItem>()
                                : GPlayer.Inventory.Items.Select(ToSkuaItem).ToList(), new List<InventoryItem>());
                        case InventoryKind.Bank:
                            return Safe(() => GPlayer.Bank.Items == null
                                ? new List<InventoryItem>()
                                : GPlayer.Bank.Items.Select(ToSkuaItem).ToList(), new List<InventoryItem>());
                        case InventoryKind.Temp:
                            return Safe(() => GPlayer.TempInventory.Items == null
                                ? new List<InventoryItem>()
                                : GPlayer.TempInventory.Items.Select(t => new InventoryItem
                                {
                                    ID = t.Id,
                                    Name = t.Name,
                                    Quantity = t.Quantity,
                                    MaxStack = t.MaxStack,
                                    Coins = t.IsAcItem,
                                    Upgrade = t.IsMemberOnly,
                                    Description = t.Description,
                                    CategoryString = t.Type,
                                    Temp = true,
                                    FileLink = t.Link
                                }).ToList(), new List<InventoryItem>());
                        case InventoryKind.House:
                            return Safe(() => GPlayer.House.Items == null
                                ? new List<InventoryItem>()
                                : GPlayer.House.Items.Select(ToSkuaItem).ToList(), new List<InventoryItem>());
                        default:
                            return new List<InventoryItem>();
                    }
                }
                catch (Exception)
                {
                    return new List<InventoryItem>();
                }
            }

            public int GetSlots(InventoryKind kind)
            {
                switch (kind)
                {
                    case InventoryKind.Inventory:
                        return Safe(() => GPlayer.Inventory.MaxSlots, 0);
                    case InventoryKind.Bank:
                        return Safe(() => GPlayer.Bank.TotalSlots, 0);
                    case InventoryKind.House:
                        return Safe(() => GPlayer.House.TotalSlots, 0);
                    default:
                        return 0;
                }
            }

            public void EquipItem(int itemId)
            {
                Safe(() => { GPlayer.Equip(itemId); return true; }, false);
            }

            public void EquipUsableItem(int itemId)
            {
                Safe(() =>
                {
                    GItem item = GPlayer.Inventory.Items == null
                        ? null
                        : GPlayer.Inventory.Items.FirstOrDefault(i => i.Id == itemId);
                    if (item != null && string.Equals(item.Category, "Item", StringComparison.OrdinalIgnoreCase))
                        GPlayer.EquipPotion(item.Id, item.Description, item.File, item.Name);
                    else
                        GPlayer.Equip(itemId);
                    return true;
                }, false);
            }

            public void MoveToBank(int itemId)
            {
                string name = FindName(GPlayer.Inventory.Items, itemId);
                if (string.IsNullOrEmpty(name))
                    return;

                Safe(() => { GFlash.Call("Transfer", "Bank", name); return true; }, false);
            }

            public void MoveHouseToBank(int itemId)
            {
                string name = FindName(GPlayer.House.Items, itemId);
                if (string.IsNullOrEmpty(name))
                    return;

                Safe(() => { GFlash.Call("Transfer", "Bank", name); return true; }, false);
            }

            public void MoveToInventory(int itemId)
            {
                string name = FindName(GPlayer.Bank.Items, itemId);
                if (string.IsNullOrEmpty(name))
                    return;

                Safe(() => { GFlash.Call("Transfer", "Inventory", name); return true; }, false);
            }

            public void OpenBank()
            {
                Safe(() => { GPlayer.Bank.Show(); return true; }, false);
            }

            public void LoadBank(bool waitForLoad)
            {
                Safe(() =>
                {
                    GPlayer.Bank.Load();
                    if (waitForLoad)
                        GPlayer.Bank.LoadItems();
                    return true;
                }, false);
            }

            public bool IsFavorited(int itemId)
            {
                return false;
            }

            private static string FindName(List<GItem> items, int itemId)
            {
                if (items == null)
                    return null;

                GItem item = items.FirstOrDefault(i => i.Id == itemId);
                return item == null ? null : item.Name;
            }
        }

        private sealed class QuestAdapter : IQuestBackend
        {
            public List<Quest> GetActive()
            {
                return Safe(() => GPlayer.Quests.AcceptedQuests.Select(ToSkuaQuest).ToList(), new List<Quest>());
            }

            public List<Quest> GetTree()
            {
                return Safe(() => GPlayer.Quests.QuestTree == null
                    ? new List<Quest>()
                    : GPlayer.Quests.QuestTree.Select(ToSkuaQuest).ToList(), new List<Quest>());
            }

            public Quest FindQuest(int id)
            {
                return Safe(() =>
                {
                    List<GQuest> loaded = GPlayer.Quests.LoadedQuests;
                    GQuest quest = loaded == null ? null : loaded.FirstOrDefault(q => q.Id == id);
                    if (quest == null)
                    {
                        List<GQuest> tree = GPlayer.Quests.QuestTree;
                        quest = tree == null ? null : tree.FirstOrDefault(q => q.Id == id);
                    }
                    return ToSkuaQuest(quest);
                }, null);
            }

            public void LoadQuests(int[] ids)
            {
                if (ids == null || ids.Length == 0)
                    return;

                Safe(() => { GPlayer.Quests.Get(ids.ToList()); return true; }, false);
            }

            public void Accept(int id)
            {
                Safe(() => { GPlayer.Quests.Accept(id); return true; }, false);
            }

            public void Complete(int id, int itemId, bool special)
            {
                Safe(() =>
                {
                    if (itemId >= 0)
                        GPlayer.Quests.Complete(id.ToString(), itemId.ToString());
                    else
                        GPlayer.Quests.Complete(id);
                    return true;
                }, false);
            }

            public bool UpdateQuest(int id)
            {
                return Safe(() => GFlash.Call<bool>("UpdateQuest", id.ToString()), false);
            }

            public void UpdateQuestValue(int value, int slot)
            {
                Safe(() => { GFlash.Call("UpdateQuest", value, slot); return true; }, false);
            }

            public bool IsDailyComplete(int id)
            {
                return Safe(() => GFlash.Call<bool>("IsDailyComplete", id.ToString()), false);
            }

            public bool HasBeenCompleted(int id)
            {
                return Safe(() => GFlash.Call<bool>("HasBeenCompleted", id.ToString()), false);
            }

            public bool IsUnlocked(int id)
            {
                return Safe(() => GFlash.Call<bool>("IsUnlocked", id.ToString()), false);
            }
        }

        private sealed class ShopAdapter : IShopBackend
        {
            private List<ShopInfo> _cache = new List<ShopInfo>();

            public bool IsLoaded
            {
                get { return Safe(() => GShop.IsShopLoaded, false); }
            }

            public int ID
            {
                get { return Safe(() => GWorld.CurrentShop == null ? 0 : GWorld.CurrentShop.Id, 0); }
            }

            public string Name
            {
                get { return Safe(() => GWorld.CurrentShop == null ? string.Empty : GWorld.CurrentShop.Name, string.Empty); }
            }

            public List<ShopItem> Items
            {
                get
                {
                    return Safe(() =>
                    {
                        GShopInfo shop = GWorld.CurrentShop;
                        if (shop == null || shop.Items == null)
                            return new List<ShopItem>();
                        return shop.Items.Select(ToSkuaShopItem).ToList();
                    }, new List<ShopItem>());
                }
            }

            public List<ShopInfo> LoadedCache
            {
                get
                {
                    if (_cache == null || _cache.Count == 0)
                    {
                        _cache = Safe(() => GWorld.Shops == null
                            ? new List<ShopInfo>()
                            : GWorld.Shops.Select(ToSkuaShopInfo).ToList(), new List<ShopInfo>());
                    }
                    return _cache;
                }
                set
                {
                    _cache = value ?? new List<ShopInfo>();
                    Safe(() =>
                    {
                        GWorld.Shops = _cache.Select(ToGrimoireShopInfo).ToList();
                        return true;
                    }, false);
                }
            }

            public void Load(int id)
            {
                Safe(() => { GFlash.Call("LoadShop", id.ToString()); return true; }, false);
            }

            public void Buy(int itemId, int shopItemId, int quantity)
            {
                Safe(() =>
                {
                    if (shopItemId > 0)
                    {
                        GFlash.Call("BuyItemById", itemId, ID, shopItemId, false);
                        return true;
                    }

                    GShopInfo shop = GWorld.CurrentShop;
                    GItem item = shop == null || shop.Items == null
                        ? null
                        : shop.Items.FirstOrDefault(i => i.Id == itemId);
                    if (item != null)
                        GFlash.Call("BuyItem", item.Name, false);
                    return true;
                }, false);
            }

            public void Sell(int itemId, int quantity)
            {
                Safe(() =>
                {
                    GItem item = GPlayer.Inventory.Items == null
                        ? null
                        : GPlayer.Inventory.Items.FirstOrDefault(i => i.Id == itemId);
                    if (item != null)
                        GFlash.Call("SellItem", item.Name);
                    return true;
                }, false);
            }
        }

        private sealed class CombatAdapter : ICombatBackend
        {
            private bool _stopAttacking;

            public bool StopAttacking
            {
                get { return _stopAttacking; }
                set { _stopAttacking = value; }
            }

            public bool CounterAttackEnabled
            {
                get { return Safe(() => Grimoire.Botting.OptionsManager.ProvokeMonsters, false); }
            }

            public bool Attack(int id)
            {
                return Safe(() =>
                {
                    List<GMonster> monsters = GWorld.Monsters;
                    GMonster target = monsters == null
                        ? null
                        : monsters.FirstOrDefault(m => m.Id == id || m.MonMapID == id);
                    if (target == null || string.IsNullOrEmpty(target.Name))
                        return false;

                    GPlayer.AttackMonster(target.Name);
                    return true;
                }, false);
            }

            public bool AttackPlayer(string name)
            {
                if (string.IsNullOrEmpty(name))
                    return false;

                return Safe(() =>
                {
                    GFlash.Call("AttackPlayer", name);
                    return true;
                }, false);
            }

            public void CancelTarget()
            {
                Safe(() => { GPlayer.CancelTarget(); return true; }, false);
            }

            public void Exit()
            {
                Safe(() =>
                {
                    GPlayer.CancelTarget();
                    GPlayer.CancelAutoAttack();
                    return true;
                }, false);
            }

            public void CancelAutoAttack()
            {
                Safe(() => { GPlayer.CancelAutoAttack(); return true; }, false);
            }

            public void SetCounterAttack(bool enabled)
            {
                Safe(() => { Grimoire.Botting.OptionsManager.ProvokeMonsters = enabled; return true; }, false);
            }
        }

        private sealed class DropAdapter : IDropBackend
        {
            public bool IsRunning { get; private set; }

            public List<ItemBase> GetCurrentDrops()
            {
                return Safe(() => GWorld.Drops == null
                    ? new List<ItemBase>()
                    : GWorld.Drops.Select(ToSkuaItemBase).ToList(), new List<ItemBase>());
            }

            public void Pickup(string name)
            {
                if (string.IsNullOrEmpty(name))
                    return;

                Safe(() =>
                {
                    List<GItem> drops = GWorld.Drops;
                    GItem drop = drops == null
                        ? null
                        : drops.FirstOrDefault(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase));
                    if (drop != null)
                        GPlayer.AcceptDrop(drop.Id);
                    return true;
                }, false);
            }

            public void Pickup(int id)
            {
                Safe(() => { GPlayer.AcceptDrop(id); return true; }, false);
            }

            public void Start()
            {
                // Toplama dongusu host'a aittir; Skua betikleri Bot.Drops.Add/Pickup ile
                // kendi filtrelerini kurar. Burada yalnizca durum isaretlenir.
                IsRunning = true;
            }

            public void Stop()
            {
                IsRunning = false;
            }
        }

        private sealed class MonsterAdapter : IMonsterBackend
        {
            public List<Monster> GetCurrentMonsters()
            {
                return Safe(() => GWorld.VisibleMonsters == null
                    ? new List<Monster>()
                    : GWorld.VisibleMonsters.Select(ToSkuaMonster).ToList(), new List<Monster>());
            }

            public List<Monster> GetMapMonsters()
            {
                return Safe(() =>
                {
                    List<GMonster> monsters = GWorld.MonstersInMap;
                    if (monsters == null || monsters.Count == 0)
                        monsters = GWorld.Monsters;
                    return monsters == null
                        ? new List<Monster>()
                        : monsters.Select(ToSkuaMonster).ToList();
                }, new List<Monster>());
            }

            public List<Monster> GetAvailableMonsters()
            {
                return Safe(() => GWorld.AvailableMonsters == null
                    ? new List<Monster>()
                    : GWorld.AvailableMonsters.Select(ToSkuaMonster).ToList(), new List<Monster>());
            }
        }

        private sealed class AuraAdapter : IAuraBackend
        {
            public List<Aura> GetAuras(bool self)
            {
                return Safe(() =>
                {
                    List<GAura> auras = self ? GWorld.PlayerAuras : GWorld.EnemyAuras;
                    return auras == null
                        ? new List<Aura>()
                        : auras.Select(ToSkuaAura).ToList();
                }, new List<Aura>());
            }

            public string GetMonsterAura(string monsterName)
            {
                if (string.IsNullOrEmpty(monsterName))
                    return string.Empty;

                return Safe(() =>
                {
                    List<GMonster> monsters = GWorld.Monsters;
                    GMonster monster = monsters == null
                        ? null
                        : monsters.FirstOrDefault(m => string.Equals(m.Name, monsterName, StringComparison.OrdinalIgnoreCase));
                    return SerializeAuras(monster);
                }, string.Empty);
            }

            public string GetMonsterAura(int monsterId)
            {
                return Safe(() =>
                {
                    List<GMonster> monsters = GWorld.Monsters;
                    GMonster monster = monsters == null
                        ? null
                        : monsters.FirstOrDefault(m => m.Id == monsterId || m.MonMapID == monsterId);
                    return SerializeAuras(monster);
                }, string.Empty);
            }

            private static string SerializeAuras(GMonster monster)
            {
                if (monster == null || monster.Auras == null)
                    return string.Empty;

                List<Aura> auras = monster.Auras.Select(ToSkuaAura).Where(a => a != null).ToList();
                return JsonConvert.SerializeObject(auras);
            }
        }

        private sealed class FactionAdapter : IFactionBackend
        {
            public List<Faction> GetFactions()
            {
                return Safe(() => GPlayer.Factions == null
                    ? new List<Faction>()
                    : GPlayer.Factions.Select(ToSkuaFaction).ToList(), new List<Faction>());
            }
        }

        private sealed class ServerAdapter : IServerBackend
        {
            public List<Server> CachedServers
            {
                get
                {
                    return Safe(() => GServer.List == null
                        ? new List<Server>()
                        : GServer.List.Select(ToSkuaServer).ToList(), new List<Server>());
                }
            }

            public Task<List<Server>> GetServersAsync(bool forceUpdate, CancellationToken token)
            {
                if (token.IsCancellationRequested)
                    return Task.FromCanceled<List<Server>>(token);

                if (forceUpdate)
                    Safe(() => { GFlash.Call("ResetServers", new string[0]); return true; }, false);

                return Task.FromResult(CachedServers);
            }

            public void Connect(Server server)
            {
                if (server == null || string.IsNullOrEmpty(server.Name))
                    return;

                Safe(() => { GFlash.Call("Connect", server.Name); return true; }, false);
            }

            public void Logout()
            {
                Safe(() => { GPlayer.Logout(); return true; }, false);
            }

            public void Login(string username, string password)
            {
                Safe(() =>
                {
                    if (!string.IsNullOrEmpty(username))
                        GPlayer.Username = username;
                    GFlash.Call("Login", new string[0]);
                    return true;
                }, false);
            }

            public void Relogin(string serverName)
            {
                Safe(() =>
                {
                    GFlash.Call("Login", new string[0]);
                    if (!string.IsNullOrEmpty(serverName))
                        GFlash.Call("Connect", serverName);
                    return true;
                }, false);
            }
        }

        private sealed class AccountAdapter : IAccountBackend
        {
            public List<ManagedAccount> GetAllAccounts()
            {
                return Safe(() =>
                {
                    IReadOnlyList<AccountSummary> accounts = AccountVault.GetAccounts();
                    if (accounts == null)
                        return new List<ManagedAccount>();

                    return accounts.Select(a => new ManagedAccount(
                        a.Username ?? string.Empty,
                        string.Empty,
                        string.IsNullOrEmpty(a.Label) ? a.Username : a.Label,
                        new List<string>())).ToList();
                }, new List<ManagedAccount>());
            }
        }

        private sealed class SkillAdapter : ISkillBackend
        {
            public int GetSkillCooldownRemaining(int index)
            {
                return Safe(() => GPlayer.SkillAvailable(index.ToString()), 0);
            }

            public int GetGlobalCooldownRemaining()
            {
                return 0;
            }

            public bool UseSkill(int index)
            {
                return Safe(() =>
                {
                    GPlayer.UseSkill(index.ToString());
                    return true;
                }, false);
            }
        }

        private sealed class HostAdapter : IScriptHostBackend
        {
            public string LoadedScript { get; set; }
            public string CompiledScript { get; set; }
            public Func<CancellationToken, Task> RestartHandler { get; set; }

            public Task RestartScriptAsync(CancellationToken token)
            {
                if (token.IsCancellationRequested)
                    return Task.FromCanceled(token);

                Func<CancellationToken, Task> handler = RestartHandler;
                return handler == null ? Task.CompletedTask : handler(token);
            }
        }
    }
}
