using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class DupeOperations
    {
        private static JObject Consumables(GameObject target, JObject args)
        {
            string action = args["action"] == null ? "list" : RequireText(args, "action");
            if (action != "list" && action != "set")
                throw new BridgeException("invalid_argument", "Consumables action must be list or set.");
            var consumer = target.GetComponent<ConsumableConsumer>();
            if (consumer == null || ConsumerManager.instance == null || consumer.forbiddenTagSet == null || consumer.dietaryRestrictionTagSet == null)
            {
                if (action == "list") return new JObject { ["available"] = false, ["reason"] = "Native consumable controls are not initialized for this duplicant." };
                throw new BridgeException("unavailable", "Native consumable controls are not initialized for this duplicant.");
            }

            var catalog = NativeConsumableItems();
            if (action == "list")
            {
                int offset = ReadInt(args, "offset", 0, 0, int.MaxValue);
                int limit = ReadInt(args, "limit", 50, 1, 100);
                var available = catalog.Where(item => item.Display && item.RevealTest() && !consumer.IsDietRestricted(item.ConsumableId))
                    .OrderBy(item => item.MajorOrder).ThenBy(item => item.MinorOrder).ThenBy(item => item.ConsumableId, StringComparer.Ordinal).ToArray();
                return new JObject
                {
                    ["available"] = true,
                    ["action"] = action,
                    ["consumables"] = new JArray(available.Skip(offset).Take(limit).Select(item => DescribeDupeConsumable(consumer, item))),
                    ["total"] = available.Length,
                    ["offset"] = offset,
                    ["limit"] = limit,
                    ["nextOffset"] = (long)offset + limit < available.Length ? new JValue(offset + limit) : null,
                    ["visibility"] = "Displayed and revealed native consumables compatible with this duplicant's dietary restrictions."
                };
            }

            string consumableId = RequireText(args, "consumableId");
            if (args["permitted"] == null)
                throw new BridgeException("invalid_argument", "permitted is required and must be boolean.");
            bool permitted = ReadBool(args, "permitted");
            IConsumableUIItem selected = catalog.FirstOrDefault(item => item.ConsumableId == consumableId);
            if (selected == null)
                throw new BridgeException("invalid_argument", "Unknown or unsupported consumableId. Read the duplicant's consumables list for valid IDs.");
            if (!selected.Display || !selected.RevealTest())
                throw new BridgeException("unavailable", "This consumable is not currently displayed and revealed in the native consumables screen.");
            if (consumer.IsDietRestricted(consumableId))
                throw new BridgeException("unavailable", "This consumable is incompatible with the duplicant's native dietary restrictions.");

            bool previous = consumer.IsPermitted(consumableId);
            bool dispatched = NativePolicyApi.DispatchConsumable(target, consumableId, permitted);
            if (!dispatched && previous != permitted) consumer.SetPermitted(consumableId, permitted);
            bool actual = consumer.IsPermitted(consumableId);
            return new JObject
            {
                ["available"] = true,
                ["action"] = action,
                ["consumable"] = DescribeDupeConsumable(consumer, selected),
                ["dispatchStatus"] = dispatched ? "canonical_boundary_dispatched" : "native_applied",
                ["requestedPermitted"] = permitted,
                ["previousPermitted"] = previous,
                ["requestSatisfied"] = actual == permitted
            };
        }

        // The allowlist mirrors ConsumablesTableScreen. Discovery alone is not an ID validity check.
        private static List<IConsumableUIItem> NativeConsumableItems()
        {
            var items = new List<IConsumableUIItem>();
            items.AddRange(EdiblesManager.GetAllFoodTypes());
            foreach (GameObject prefab in Assets.GetPrefabsWithTag(GameTags.Medicine))
            {
                var medicine = prefab.GetComponent<MedicinalPillWorkable>();
                if (medicine != null) items.Add(medicine);
            }
            if (Game.IsDlcActiveForCurrentSave("DLC3_ID"))
            {
                foreach (GameObject prefab in Assets.GetPrefabsWithTag(GameTags.ChargedPortableBattery))
                {
                    if (prefab.HasTag(GameTags.DeprecatedContent) || GameTags.BionicIncompatibleBatteries.Any(tag => prefab.HasTag(tag))) continue;
                    var battery = prefab.GetComponent<Electrobank>();
                    if (battery != null) items.Add(battery);
                }
                items.Add(new SymbolicConsumableItem(ConsumerManager.OXYGEN_TANK_ID, STRINGS.MISC.TAGS.OXYGENCANISTER,
                    1, 1, true, "ui_sprite_oxygen_canister", () => Components.LiveMinionIdentities.Any(minion => minion.HasTag(GameTags.Minions.Models.Bionic))));
            }
            return items.GroupBy(item => item.ConsumableId, StringComparer.Ordinal).Select(group => group.First()).ToList();
        }

        private static JObject DescribeDupeConsumable(ConsumableConsumer consumer, IConsumableUIItem item) => new JObject
        {
            ["consumableId"] = item.ConsumableId,
            ["name"] = item.ConsumableName,
            ["permitted"] = consumer.IsPermitted(item.ConsumableId),
            ["majorOrder"] = item.MajorOrder,
            ["minorOrder"] = item.MinorOrder
        };
    }
}
