using System;
using System.Collections.Generic;
using Skua.Core.Backends;
using Skua.Core.Models.Items;

namespace Skua.Core.Interfaces
{
    /// <summary>
    /// Envanter benzeri servislerin (inventory/bank/temp/house) ortak salt-okur mantigi.
    /// Backend yoksa bos liste / sifir / false doner.
    /// </summary>
    internal static class InventoryLogic
    {
        public static List<InventoryItem> Items(ISkuaBackend backend, InventoryKind kind)
        {
            if (backend == null || backend.Inventory == null)
                return new List<InventoryItem>();

            return backend.Inventory.GetItems(kind) ?? new List<InventoryItem>();
        }

        public static List<ItemBase> BaseItems(ISkuaBackend backend, InventoryKind kind)
        {
            var result = new List<ItemBase>();
            foreach (InventoryItem item in Items(backend, kind))
            {
                if (item != null)
                    result.Add(item);
            }

            return result;
        }

        public static int Slots(ISkuaBackend backend, InventoryKind kind)
        {
            if (backend == null || backend.Inventory == null)
                return 0;

            return backend.Inventory.GetSlots(kind);
        }

        public static ItemBase FindByName(IEnumerable<ItemBase> items, string name)
        {
            if (items == null || string.IsNullOrEmpty(name))
                return null;

            foreach (ItemBase item in items)
            {
                if (item != null && string.Equals(item.Name, name, StringComparison.OrdinalIgnoreCase))
                    return item;
            }

            return null;
        }

        public static ItemBase FindById(IEnumerable<ItemBase> items, int id)
        {
            if (items == null)
                return null;

            foreach (ItemBase item in items)
            {
                if (item != null && item.ID == id)
                    return item;
            }

            return null;
        }

        public static bool Contains(IEnumerable<ItemBase> items, string name, int quantity)
        {
            ItemBase item = FindByName(items, name);
            return item != null && item.Quantity >= quantity;
        }

        public static bool Contains(IEnumerable<ItemBase> items, int id, int quantity)
        {
            ItemBase item = FindById(items, id);
            return item != null && item.Quantity >= quantity;
        }

        public static int Quantity(IEnumerable<ItemBase> items, string name)
        {
            ItemBase item = FindByName(items, name);
            return item == null ? 0 : item.Quantity;
        }

        public static int Quantity(IEnumerable<ItemBase> items, int id)
        {
            ItemBase item = FindById(items, id);
            return item == null ? 0 : item.Quantity;
        }

        public static bool IsMaxStack(IEnumerable<ItemBase> items, string name)
        {
            ItemBase item = FindByName(items, name);
            return item != null && item.MaxStack > 0 && item.Quantity >= item.MaxStack;
        }

        public static bool IsMaxStack(IEnumerable<ItemBase> items, int id)
        {
            ItemBase item = FindById(items, id);
            return item != null && item.MaxStack > 0 && item.Quantity >= item.MaxStack;
        }

        public static bool IsEquipped(IEnumerable<ItemBase> items, string name)
        {
            return IsEquipped(FindByName(items, name));
        }

        public static bool IsEquipped(IEnumerable<ItemBase> items, int id)
        {
            return IsEquipped(FindById(items, id));
        }

        private static bool IsEquipped(ItemBase item)
        {
            if (item == null)
                return false;

            InventoryItem inventoryItem = item as InventoryItem;
            return inventoryItem != null ? inventoryItem.Equipped : item.Wearing;
        }
    }
}
