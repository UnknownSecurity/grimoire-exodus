using Grimoire.UI;
using Grimoire.Tools;
using Grimoire.Botting;
using Grimoire.Clients;
using Newtonsoft.Json;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Grimoire.Game.Data
{
    public class InventoryItem
    {
        private string _name;

        public static readonly string[] EquippableCategories = new string[21]
        {
            "Sword",
            "Axe",
            "Dagger",
            "Gauntlet",
            "Gun",
            "HandGun",
            "Bow",
            "Mace",
            "Polearm",
            "Rifle",
            "Staff",
            "Wand",
            "Whip",
            "Class",
            "Armor",
            "Helm",
            "Cape",
            "Pet",
            "Necklace",
            "Misc",
            "Item"
        };

        public static readonly string[] Weapons = new string[13]
        {
            "Sword",
            "Axe",
            "Dagger",
            "Gauntlet",
            "Gun",
            "HandGun",
            "Bow",
            "Mace",
            "Polearm",
            "Rifle",
            "Staff",
            "Wand",
            "Whip",
        };

        public static readonly string[] EquippableNonWeapon = new string[8]
        {
            "Class",
            "Armor",
            "Helm",
            "Cape",
            "Pet",
            "Necklace",
            "Misc",
            "Item"
        };

        [JsonProperty("iQty")]
        public int Quantity
        {
            get;
            set;
        }

        [JsonProperty("sDesc")]
        public string Description
        {
            get;
            set;
        }

        [JsonProperty("iStk")]
        public int MaxStack
        {
            get;
            set;
        }

        [JsonProperty("iLvl")]
        public int Level
        {
            get;
            set;
        }

        [JsonConverter(typeof(BoolConverter))]
        [JsonProperty("bCoins")]
        public bool IsAcItem
        {
            get;
            set;
        }

        public int CharItemId
        {
            get;
            set;
        }

        [JsonProperty("sLink")]
        public string Link
        {
            get;
            set;
        }

        [JsonProperty("sFile")]
        public string File
        {
            get;
            set;
        }

        [JsonProperty("strES")]
        public string EquipmentSlot
        {
            get;
            set;
        }

        [JsonConverter(typeof(BoolConverter))]
        [JsonProperty("bEquip")]
        public bool IsEquipped
        {
            get;
            set;
        }

        [JsonConverter(typeof(BoolConverter))]
        [JsonProperty("bUpg")]
        public bool IsMemberOnly
        {
            get;
            set;
        }

        [JsonConverter(typeof(BoolConverter))]
        [JsonProperty("bBank")]
        public bool IsBankItem
        {
            get;
            set;
        }

        [JsonConverter(typeof(BoolConverter))]
        [JsonProperty("bHouse")]
        public bool IsHouseItem
        {
            get;
            set;
        }

        [JsonConverter(typeof(BoolConverter))]
        [JsonProperty("bTemp")]
        public bool IsTemporary
        {
            get;
            set;
        }

        [JsonProperty("iCost")]
        public int Cost
        {
            get;
            set;
        }

        [JsonProperty("sType")]
        public string Category
        {
            get;
            set;
        }

        [JsonProperty("ItemID")]
        public int Id
        {
            get;
            set;
        }

        [JsonProperty("sName")]
        public string Name
        {
            get
            {
                if (string.IsNullOrEmpty(_name))
                {
                    _name = World.ItemTree.FirstOrDefault((InventoryItem i) => i.Id == Id)?.Name;
                }
                return _name;
            }
            set
            {
                _name = value?.Trim();
            }
        }

        [JsonProperty("ShopItemID")]
        public int ShopItemId
        {
            get;
            set;
        }

        [JsonProperty("iRate")]
        public string DropChance
        {
            get;
            set;
        }

        public override string ToString()
        {
            return Name;
        }

        public async Task Equip()
        {
            if (IsEquipped || !IsEquippable)
            {
                return;
            }
            ClientSession session = ClientSessionContext.Resolve();
            if (session == null || session.IsDisposed)
                return;

            using (ClientSessionContext.Push(session))
            using (CancellationTokenSource cancellation = CancellationTokenSource.CreateLinkedTokenSource(
                session.LifetimeToken, GameBridgeOperationContext.ForSession(session)))
            using (GameBridgeOperationContext.Push(cancellation.Token, session))
            {
                IBotEngine engine = session.BotEngine;
                await engine.WaitUntil(
                    () => World.IsActionAvailable(LockActions.EquipItem),
                    () => Player.IsLoggedIn && Player.IsAlive, 10, 500);
                cancellation.Token.ThrowIfCancellationRequested();
                bool canEquip = Player.IsLoggedIn && Player.IsAlive && World.IsActionAvailable(LockActions.EquipItem);
                cancellation.Token.ThrowIfCancellationRequested();
                if (!canEquip)
                    return;

                if (Category == "Item")
                {
                    bool hasPotion = Player.Inventory.Items?.Any(i => i.Category == "Item" && i.IsEquipped) == true;
                    cancellation.Token.ThrowIfCancellationRequested();
                    if (hasPotion)
                        Player.UnequipPotion(Name);
                    cancellation.Token.ThrowIfCancellationRequested();
                    Player.EquipPotion(Id, Description, File, Name);
                }
                else
                {
                    Player.Equip(Id);
                }
                await engine.WaitUntil(
                    () => Player.Inventory.Items?.Any(i => i.Id == Id && i.IsEquipped) == true,
                    () => Player.IsLoggedIn && Player.IsAlive, 10, 500);
            }
        }

        #region bools
        public bool IsEquippable => EquippableCategories.Contains(Category);

        public bool IsWeapon => Weapons.Contains(Category);

        public bool IsEquippableNonItem => EquippableNonWeapon.Contains(Category);

        public bool ShouldSerializeDescription => false;

        public bool ShouldSerializeMaxStack => false;

        public bool ShouldSerializeLevel => false;

        public bool ShouldSerializeIsAcItem => false;

        public bool ShouldSerializeLink => false;

        public bool ShouldSerializeFile => false;

        public bool ShouldSerializeIsEquipped => false;

        public bool ShouldSerializeIsMemberOnly => false;

        public bool ShouldSerializeIsTemporary() => false;

        public bool ShouldSerializeCost() => false;

        public bool ShouldSerializeCategory() => false;

        public bool ShouldSerializeShopItemId() => false;

        public bool ShouldSerializeDropChance() => false;
        #endregion
    }
}
