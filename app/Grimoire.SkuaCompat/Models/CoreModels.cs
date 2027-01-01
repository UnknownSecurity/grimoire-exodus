using System;
using System.Collections.Generic;
using Skua.Core.Models.Items;

namespace Skua.Core.Models
{
    public class DialogResult
    {
        public string Text { get; }
        public int Value { get; }
        public static DialogResult Cancelled { get; } = new DialogResult("Cancel", -1);

        public DialogResult(string text, int value)
        {
            Text = text;
            Value = value;
        }
    }

    public enum LogType
    {
        Debug,
        Script,
        Flash
    }

    public enum GameActions
    {
        LoadShop,
        LoadEnhShop,
        LoadHairShop,
        EquipItem,
        UnequipItem,
        BuyItem,
        SellItem,
        GetMapItem,
        TryQuestComplete,
        AcceptQuest,
        DoIA,
        Rest,
        Who,
        Transfer
    }

    [Flags]
    public enum HuntPriorities
    {
        None = 0,
        LowHP = 1,
        HighHP = 2,
        Close = 4
    }

    public static class ClientFileSources
    {
        private static string _rootDirectory;

        /// <summary>
        /// Kok dizin. Varsayilan: %APPDATA%\Skua. Host farkli bir dizin vermek icin set eder.
        /// </summary>
        public static string RootDirectory
        {
            get
            {
                if (_rootDirectory == null)
                    _rootDirectory = System.IO.Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Skua");

                return _rootDirectory;
            }
            set
            {
                _rootDirectory = string.IsNullOrWhiteSpace(value)
                    ? null
                    : System.IO.Path.GetFullPath(value);
            }
        }

        public static string SkuaDIR
        {
            get { return RootDirectory; }
        }

        public static string SkuaScriptsDIR
        {
            get { return System.IO.Path.Combine(RootDirectory, "Scripts"); }
        }

        public static string SkuaOptionsDIR
        {
            get { return System.IO.Path.Combine(RootDirectory, "Options"); }
        }

        public static string SkuaPluginsDIR
        {
            get { return System.IO.Path.Combine(RootDirectory, "Plugins"); }
        }

        public static string SkuaThemesDIR
        {
            get { return System.IO.Path.Combine(RootDirectory, "Themes"); }
        }

        public static string SkuaAdvancedSkillsFile
        {
            get { return System.IO.Path.Combine(RootDirectory, "AdvancedSkills.txt"); }
        }

        public static string SkuaQuestsFile
        {
            get { return System.IO.Path.Combine(RootDirectory, "Quests.txt"); }
        }
    }
}

namespace Skua.Core.Models.Exceptions
{
    public class ScriptCompileException : Exception
    {
        public string GeneratedClassCodeWithLineNumbers { get; }
        public ScriptCompileException(string message, string generatedCode = "") : base(message)
        {
            GeneratedClassCodeWithLineNumbers = generatedCode;
        }
    }

    public class ScriptVersionException : Exception
    {
        public ScriptVersionException(string required, string current)
            : base($"Required version {required}, current {current}.")
        {
        }
    }
}

namespace Skua.Core.Models.Items
{
    public enum BoostType
    {
        Gold,
        Class,
        Reputation,
        Experience
    }

    public enum ItemCategory
    {
        Unknown,
        Sword,
        Axe,
        Dagger,
        Gun,
        HandGun,
        Rifle,
        Bow,
        Mace,
        Gauntlet,
        Polearm,
        Staff,
        Wand,
        Whip,
        Class,
        Armor,
        Helm,
        Cape,
        Pet,
        Amulet,
        Necklace,
        Note,
        Resource,
        Item,
        Misc,
        QuestItem,
        ServerUse,
        House,
        WallItem,
        FloorItem,
        Enhancement
    }

    public class ItemBase
    {
        public virtual int ID { get; set; }
        public virtual string Name { get; set; }
        public virtual int Quantity { get; set; }
        public virtual int MaxStack { get; set; }
        public virtual bool Coins { get; set; }
        public virtual bool Upgrade { get; set; }
        public virtual string Description { get; set; }
        public virtual bool Wearing { get; set; }
        public virtual string CategoryString { get; set; }
        public virtual int EnhancementPatternID { get; set; }
        public virtual int ProcID { get; set; }
        public virtual bool House { get; set; }
        public virtual bool Temp { get; set; }
        public virtual string ItemGroup { get; set; }
        public virtual string FileName { get; set; }
        public virtual string FileLink { get; set; }
        public virtual string Meta { get; set; }

        public virtual ItemCategory Category
        {
            get
            {
                ItemCategory category;
                if (!string.IsNullOrEmpty(CategoryString) && Enum.TryParse(CategoryString.Replace(" ", string.Empty), true, out category))
                    return category;

                return ItemCategory.Unknown;
            }
        }
    }

    public class InventoryItem : ItemBase
    {
        public virtual bool Equipped { get; set; }
        public virtual int CharItemID { get; set; }
        public virtual int EnhancementLevel { get; set; }
        public virtual int Level { get; set; }
    }

    public class MapItem
    {
        public virtual int ID { get; set; }
        public virtual string Name { get; set; }
    }
}

namespace Skua.Core.Models.Monsters
{
    public class Monster
    {
        public virtual int ID { get; set; }
        public virtual int MapID { get; set; }
        public virtual string Name { get; set; }
        public virtual int HP { get; set; }
        public virtual int MaxHP { get; set; }
        public virtual int State { get; set; }
        public virtual bool Alive
        {
            get { return HP > 0 && State > 0; }
        }
        public virtual string Cell { get; set; }
        public virtual string Race { get; set; }
        public virtual string FileName { get; set; }
    }
}

namespace Skua.Core.Models.Players
{
    public class PlayerInfo
    {
        public virtual string Name { get; set; }
        public virtual int Level { get; set; }
        public virtual int HP { get; set; }
        public virtual int MaxHP { get; set; }
        public virtual int MP { get; set; }
        public virtual int MaxMP { get; set; }
        public virtual string Cell { get; set; }
        public virtual string Pad { get; set; }
    }

    public class PlayerStats
    {
        public virtual float Haste { get; set; }
        public virtual int Strength { get; set; }
        public virtual int Wisdom { get; set; }
        public virtual int Dexterity { get; set; }
        public virtual int Endurance { get; set; }
        public virtual int Intellect { get; set; }
        public virtual int Luck { get; set; }
        public virtual int AttackPower { get; set; }
        public virtual int SpellPower { get; set; }
        public virtual float CriticalChance { get; set; }
        public virtual float CriticalMultiplier { get; set; }
        public virtual float EvasionChance { get; set; }
    }
}

namespace Skua.Core.Models.Quests
{
    public class SimpleRequirement
    {
        public virtual int ID { get; set; }
        public virtual string Name { get; set; }
        public virtual int Quantity { get; set; }
    }

    public class SimpleReward : ItemBase
    {
        public virtual double Rate { get; set; }
        public virtual int Type { get; set; }
    }

    public class Quest
    {
        public virtual int ID { get; set; }
        public virtual int Slot { get; set; }
        public virtual int Value { get; set; }
        public virtual string Name { get; set; }
        public virtual string Description { get; set; }
        public virtual string EndText { get; set; }
        public virtual bool Once { get; set; }
        public virtual string Field { get; set; }
        public virtual int Index { get; set; }
        public virtual bool Upgrade { get; set; }
        public virtual int Level { get; set; }
        public virtual int RequiredClassID { get; set; }
        public virtual int RequiredClassPoints { get; set; }
        public virtual int RequiredFactionId { get; set; }
        public virtual int RequiredFactionRep { get; set; }
        public virtual int Gold { get; set; }
        public virtual int XP { get; set; }
        public virtual string Status { get; set; }
        public virtual bool Active
        {
            get { return Status != null; }
        }
        public virtual List<ItemBase> Requirements { get; set; }
        public virtual List<ItemBase> AcceptRequirements { get; set; }
        public virtual List<ItemBase> Rewards { get; set; }
        public virtual List<SimpleReward> SimpleRewards { get; set; }
    }

    public class QuestData
    {
        public virtual int ID { get; set; }
        public virtual int Slot { get; set; }
        public virtual int Value { get; set; }
        public virtual string Name { get; set; }
        public virtual bool Once { get; set; }
        public virtual string Field { get; set; }
        public virtual int Index { get; set; }
        public virtual bool Upgrade { get; set; }
        public virtual int Level { get; set; }
        public virtual int RequiredClassID { get; set; }
        public virtual int RequiredClassPoints { get; set; }
        public virtual int RequiredFactionId { get; set; }
        public virtual int RequiredFactionRep { get; set; }
        public virtual int Gold { get; set; }
        public virtual int XP { get; set; }
        public virtual List<ItemBase> Requirements { get; set; }
        public virtual List<ItemBase> AcceptRequirements { get; set; }
        public virtual List<ItemBase> Rewards { get; set; }
        public virtual List<SimpleReward> SimpleRewards { get; set; }
    }
}

namespace Skua.Core.Models.Servers
{
    public class Server
    {
        public virtual string Name { get; set; }
        public virtual string IP { get; set; }
        public virtual int Port { get; set; }
        public virtual int PlayerCount { get; set; }
        public virtual bool Online { get; set; }
        public virtual bool Upgrade { get; set; }
        public virtual int MaxPlayers { get; set; }
    }
}

namespace Skua.Core.Models.Shops
{
    public class ShopInfo
    {
        public virtual int ID { get; set; }
        public virtual string Name { get; set; }
        public virtual List<ShopItem> Items { get; set; }
    }

    public class ShopItem : ItemBase
    {
        public virtual int ShopItemID { get; set; }
        public virtual int Cost { get; set; }
        public virtual int Level { get; set; }
        public virtual string Faction { get; set; }
        public virtual int RequiredReputation { get; set; }
        public virtual int TokenID { get; set; }
        public virtual int TokenQuantity { get; set; }
        public virtual string TokenName { get; set; }
        public virtual List<ItemBase> Requirements { get; set; }
    }
}

namespace Skua.Core.Models.Skills
{
    public enum ClassUseMode
    {
        Base,
        Atk,
        Def,
        Farm,
        Solo,
        Supp,
        Dodge,
        Ultra
    }

    public enum SkillUseMode
    {
        UseIfAvailable,
        WaitForCooldown
    }

    public class SkillInfo
    {
        public virtual string Name { get; set; }
        public virtual int ID { get; set; }
    }

    public class AdvancedSkill
    {
        public virtual string ClassName { get; set; }
        public virtual string Skills { get; set; }
        public virtual ClassUseMode ClassUseMode { get; set; }
        public virtual SkillUseMode SkillUseMode { get; set; }
    }
}

namespace Skua.Core.Models.Auras
{
    public enum SubjectType
    {
        Self,
        Target
    }

    public class Aura
    {
        public virtual float Value { get; set; }
        public virtual string Icon { get; set; }
        public virtual string Name { get; set; }
        public virtual string Type { get; set; }
        public virtual int Duration { get; set; }
        public virtual long UnixTimeStamp { get; set; }

        public virtual int RemainingTime
        {
            get
            {
                if (UnixTimeStamp <= 0)
                    return 0;

                DateTimeOffset expires = DateTimeOffset.FromUnixTimeMilliseconds(UnixTimeStamp).AddSeconds(Duration);
                return Math.Max(0, (int)(expires - DateTimeOffset.Now).TotalSeconds);
            }
        }
    }

    public class AuraSnapshot { }
}

namespace Skua.Core.Models.Factions
{
    public class Faction
    {
        public virtual int ID { get; set; }
        public virtual string Name { get; set; }
        public virtual int Rank { get; set; }
        public virtual int Rep { get; set; }
        public virtual int RequiredRep { get; set; }
        public virtual int RemainingRep { get { return RequiredRep - Rep; } }
    }
}
