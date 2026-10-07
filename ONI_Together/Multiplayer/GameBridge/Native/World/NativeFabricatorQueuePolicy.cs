using System;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.World;
using Shared;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.World
{
    /// <summary>Recipe action meanings carried in the existing configuration v1 fields.</summary>
    internal static class NativeFabricatorQueuePolicy
    {
        internal const string Increment = "fabricator.increment.v1";
        internal const string Decrement = "fabricator.decrement.v1";

        internal static void RequireSupported(GameObject target, BuildingConfigurationProposal proposal)
        {
            if (proposal.Kind != BuildingConfigurationKind.RecipeQueue
                || proposal.SliderIndex != 0 || proposal.ReferenceTarget != null
                || proposal.SecondaryTextValue != string.Empty && string.IsNullOrWhiteSpace(proposal.TextValue)
                || Grid.PosToCell(target) != proposal.Cell)
                throw new InvalidOperationException("Recipe queue intent has incompatible target fields.");
            ComplexFabricator fabricator = target.GetComponent<ComplexFabricator>()
                ?? throw new InvalidOperationException("Recipe queue target has no fabricator.");
            ComplexRecipe recipe = ResolveRecipe(fabricator, proposal.ConfigurationId, proposal.TextValue);
            RequireAction(proposal.SecondaryTextValue, proposal.NumberValue);
            RequireCount(fabricator.GetRecipeQueueCount(recipe));
        }

        internal static string ExecutionTarget(BuildingConfigurationCommit commit)
        {
            RequireAction(commit.SecondaryTextValue, commit.NumberValue);
            return commit.SecondaryTextValue switch
            {
                Increment => "world.config.recipe-increment",
                Decrement => "world.config.recipe-decrement",
                _ => "world.config.recipe-queue"
            };
        }

        internal static void Apply(GameObject target, BuildingConfigurationCommit commit)
        {
            if (commit.Kind != BuildingConfigurationKind.RecipeQueue
                || commit.SliderIndex != 0 || commit.ReferenceTarget != null
                || commit.SecondaryTextValue != string.Empty && string.IsNullOrWhiteSpace(commit.TextValue)
                || Grid.PosToCell(target) != commit.Cell)
                throw new InvalidOperationException("Recipe queue command has incompatible target fields.");
            ComplexFabricator fabricator = target.GetComponent<ComplexFabricator>()
                ?? throw new InvalidOperationException("Recipe queue target has no fabricator.");
            ComplexRecipe recipe = ResolveRecipe(fabricator, commit.ConfigurationId, commit.TextValue);
            RequireAction(commit.SecondaryTextValue, commit.NumberValue);
            RequireCount(fabricator.GetRecipeQueueCount(recipe));
            // Delta intents remain distinct until their canonical execution.
            // Reading an absolute count at capture or planning loses a rapid
            // second click while the first command is still pending.
            switch (commit.SecondaryTextValue)
            {
                case Increment:
                    fabricator.IncrementRecipeQueueCount(recipe);
                    break;
                case Decrement:
                    fabricator.DecrementRecipeQueueCount(recipe, commit.NumberValue == 1f);
                    break;
                default:
                    fabricator.SetRecipeQueueCount(recipe, checked((int)commit.NumberValue));
                    break;
            }
        }

        internal static ComplexRecipe ResolveRecipe(ComplexFabricator fabricator, int configurationId, string recipeId)
        {
            if (fabricator == null || recipeId == null)
                throw new InvalidOperationException("Recipe queue intent has no exact fabricator or recipe identity.");
            ComplexRecipe[] matches = fabricator.GetRecipes().Where(recipe => recipe != null
                && NetworkingHash.ForConfigKey(recipe.id) == configurationId
                && (recipeId.Length == 0 || string.Equals(recipe.id, recipeId, StringComparison.Ordinal))).ToArray();
            // Legacy absolute v1 commands carried the hash alone; accept them
            // only when it identifies one target recipe without ambiguity.
            if (matches.Length != 1)
                throw new InvalidOperationException("Recipe queue id does not identify one exact target recipe.");
            return matches[0];
        }

        private static void RequireAction(string action, float value)
        {
            if (action == string.Empty)
            {
                RequireCount(value);
                return;
            }
            if (action == Increment && value == 1f
                || action == Decrement && (value == 0f || value == 1f))
                return;
            throw new InvalidOperationException("Recipe queue action or argument is invalid.");
        }

        private static void RequireCount(float count)
        {
            if (float.IsNaN(count) || float.IsInfinity(count)
                || count != (float)Math.Truncate(count)
                || count != ComplexFabricator.QUEUE_INFINITE
                    && (count < 0 || count > ComplexFabricator.MAX_QUEUE_SIZE))
                throw new InvalidOperationException("Recipe queue count is outside the native finite or infinite range.");
        }
    }
}
