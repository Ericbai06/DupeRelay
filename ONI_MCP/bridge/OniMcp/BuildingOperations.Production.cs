using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class BuildingOperations
    {
        private static TreeFilterable Filter(GameObject target)
        {
            TreeFilterable filter = target.GetComponent<TreeFilterable>();
            Storage storage = filter?.GetFilterStorage();
            if (filter == null || storage == null || !filter.showUserMenu || !storage.showInUI || target.GetComponent<FlatTagFilterable>() != null || target.GetSMI<StorageTile.Instance>() != null) return null;
            return filter;
        }

        private static HashSet<Tag> AllowedFilterTags(TreeFilterable filter)
        {
            var allowed = new HashSet<Tag>();
            if (DiscoveredResources.Instance == null) return allowed;
            foreach (Tag category in filter.GetFilterStorage().storageFilters)
                foreach (Tag item in DiscoveredResources.Instance.GetDiscoveredResourcesFromTag(category))
                    if (!filter.ForbiddenTags.Contains(item)) allowed.Add(item);
            return allowed;
        }

        private static void AddProductionControls(GameObject target, JArray controls)
        {
            TreeFilterable filter = Filter(target);
            if (filter != null)
            {
                controls.Add(new JObject { ["setting"] = "filter", ["acceptedTags"] = new JArray(filter.AcceptedTags.Select(t => t.Name).OrderBy(t => t)),
                    ["allowedTags"] = new JArray(AllowedFilterTags(filter).OrderBy(t => t.Name).Select(t => new JObject { ["id"] = t.Name, ["name"] = t.ProperName() })),
                    ["semantics"] = "Set one resource tag with tag and boolean value. Disallowed contents may be dropped by native behavior." });
                Storage storage = filter.GetFilterStorage();
                if (storage.allowSettingOnlyFetchMarkedItems)
                    controls.Add(new JObject { ["setting"] = "sweepOnly", ["value"] = storage.GetOnlyFetchMarkedItems() });
            }
            ComplexFabricator fabricator = target.GetComponent<ComplexFabricator>();
            if (fabricator != null && fabricator.enabled)
            {
                var recipes = new JArray();
                foreach (ComplexRecipe recipe in fabricator.GetRecipes())
                    recipes.Add(new JObject { ["id"] = recipe.id, ["name"] = recipe.GetUIName(false), ["queueCount"] = fabricator.GetRecipeQueueCount(recipe),
                        ["available"] = RecipeAvailable(recipe), ["requiredTech"] = recipe.requiredTech, ["researchUnlocked"] = recipe.IsRequiredTechOrPOIUnlocked(),
                        ["ingredients"] = new JArray(recipe.ingredients.Select(item => new JObject { ["id"] = item.material.Name, ["amount"] = item.amount })),
                        ["results"] = new JArray(recipe.results.Select(item => new JObject { ["id"] = item.material.Name, ["amount"] = item.amount })) });
                controls.Add(new JObject { ["setting"] = "recipe", ["recipes"] = recipes, ["min"] = 0, ["max"] = ComplexFabricator.MAX_QUEUE_SIZE,
                    ["infiniteValue"] = ComplexFabricator.QUEUE_INFINITE, ["semantics"] = "Set recipeId and integer value. Production still needs resources, power and duplicant work." });
            }
        }

        private static bool RecipeAvailable(ComplexRecipe recipe)
        {
            if (!recipe.IsRequiredTechOrPOIUnlocked() || recipe.IsAnyProductDeprecated() || DiscoveredResources.Instance == null) return false;
            return recipe.ingredients.All(item => DiscoveredResources.Instance.IsDiscovered(item.material));
        }

        private static JObject SetFilter(GameObject target, JObject args)
        {
            TreeFilterable filter = Filter(target);
            if (filter == null) throw Unsupported("filter");
            string name = Text(args, "tag");
            bool value = Boolean(args, "value");
            Tag tag = new Tag(name);
            if (!AllowedFilterTags(filter).Contains(tag)) throw new BridgeException("unavailable_resource", "tag must be a discovered resource from this building's allowedTags.");
            if (value) filter.AddTagToFilter(tag); else filter.RemoveTagFromFilter(tag);
            JObject result = ValueResult(value, filter.ContainsTag(tag), filter.ContainsTag(tag) == value);
            result["tag"] = name;
            return result;
        }

        private static JObject SetSweepOnly(GameObject target, JObject args)
        {
            Storage storage = Filter(target)?.GetFilterStorage();
            if (storage == null || !storage.allowSettingOnlyFetchMarkedItems) throw Unsupported("sweepOnly");
            bool value = Boolean(args, "value");
            storage.SetOnlyFetchMarkedItems(value);
            return ValueResult(value, storage.GetOnlyFetchMarkedItems(), value == storage.GetOnlyFetchMarkedItems());
        }

        private static JObject SetRecipe(GameObject target, JObject args)
        {
            ComplexFabricator fabricator = target.GetComponent<ComplexFabricator>();
            if (fabricator == null || !fabricator.enabled) throw Unsupported("recipe");
            string recipeId = Text(args, "recipeId");
            ComplexRecipe recipe = fabricator.GetRecipes().FirstOrDefault(item => item.id == recipeId);
            if (recipe == null) throw new BridgeException("invalid_recipe", "recipeId must belong to this building's advertised recipes.");
            int count = (int)Number(args, "value", ComplexFabricator.QUEUE_INFINITE, ComplexFabricator.MAX_QUEUE_SIZE, true);
            if (count != 0 && !RecipeAvailable(recipe)) throw new BridgeException("recipe_locked", "Recipe research or ingredient discovery is incomplete.");
            fabricator.SetRecipeQueueCount(recipe, count);
            int actual = fabricator.GetRecipeQueueCount(recipe);
            JObject result = ValueResult(count, actual, count == actual);
            result["recipeId"] = recipeId;
            result["execution"] = "normal production queue";
            return result;
        }
    }
}
