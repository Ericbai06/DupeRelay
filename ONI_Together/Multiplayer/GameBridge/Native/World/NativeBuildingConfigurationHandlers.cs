using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.GameBridge.Harmony;
using ONI_Together.Multiplayer.GameBridge.World;
using Shared;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.World
{
    internal static class NativeBuildingConfigurationHandlers
    {
        private static readonly IReadOnlyDictionary<int, Action<GameObject, BuildingConfigurationCommit>> Handlers
            = CreateHandlers();
        private static readonly IReadOnlyDictionary<int, string> PatchedExecutionTargets
            = CreatePatchedExecutionTargets();

        internal static void Apply(
            GameObject target,
            BuildingConfigurationCommit commit,
            IHarmonyExecutionPermitIssuer permitIssuer,
            WorldHarmonyIngressBindings ingress)
        {
            if (target == null || commit == null)
                throw new ArgumentNullException(target == null ? nameof(target) : nameof(commit));
            if (Native.Harmony.NativeFilterDockProposalIngress.IsConfiguration(commit.ConfigurationId))
            {
                string executionId = Native.Harmony.NativeFilterDockProposalIngress.ExecutionTarget(target, commit);
                if (executionId != null)
                {
                    using IDisposable permit = permitIssuer.PermitExecution(ingress.Require(executionId));
                    Native.Harmony.NativeFilterDockProposalIngress.Apply(target, commit, executionId);
                }
                return;
            }
            if (Native.Harmony.NativeUprootProposalIngress.IsConfiguration(commit.ConfigurationId))
            {
                using IDisposable permit = permitIssuer.PermitExecution(
                    ingress.Require(Native.Harmony.NativeUprootProposalIngress.ExecutionTarget(commit.ConfigurationId)));
                Native.Harmony.NativeUprootProposalIngress.Apply(target, commit);
                return;
            }
            if (commit.Kind == BuildingConfigurationKind.RecipeQueue)
            {
                using IDisposable permit = permitIssuer.PermitExecution(
                    ingress.Require(NativeFabricatorQueuePolicy.ExecutionTarget(commit)));
                ApplyExactRecipe(target, commit);
                return;
            }
            if (Matches(commit.ConfigurationId, "QueueToggleable"))
            {
                if (Native.Harmony.NativeBuildingEnabledPolicyApi.ShouldInvokeMenu(target, commit))
                {
                    using IDisposable permit = permitIssuer.PermitExecution(ingress.Require("world.config.queue-toggle"));
                    Native.Harmony.NativeBuildingEnabledPolicyApi.Apply(target, commit);
                }
                return;
            }
            if (MatchesAny(commit.ConfigurationId, "ReceptacleOrder", "ReceptacleCancelRequest"))
            {
                ApplyConfirmedReceptacle(target, commit, permitIssuer, ingress);
                return;
            }
            if (Handlers.TryGetValue(commit.ConfigurationId, out Action<GameObject, BuildingConfigurationCommit> handler))
            {
                if (TryGetPatchedExecutionTarget(commit.ConfigurationId, out string targetId))
                {
                    using IDisposable permit = permitIssuer.PermitExecution(ingress.Require(targetId));
                    handler(target, commit);
                }
                else
                    handler(target, commit);
                return;
            }
            throw new InvalidOperationException(
                "Unsupported Native building configuration id: " + commit.ConfigurationId);
        }

        internal static void RequireSupportedExactTarget(
            GameObject target,
            BuildingConfigurationProposal proposal)
        {
            if (target == null || proposal == null)
                throw new ArgumentNullException(target == null ? nameof(target) : nameof(proposal));
            int id = proposal.ConfigurationId;
            if (Native.Harmony.NativeFilterDockProposalIngress.IsConfiguration(id))
            {
                Native.Harmony.NativeFilterDockProposalIngress.RequireSupported(target, proposal);
                return;
            }
            if (Native.Harmony.NativeUprootProposalIngress.IsConfiguration(id))
            {
                Native.Harmony.NativeUprootProposalIngress.RequireSupported(target, proposal);
                return;
            }
            if (proposal.Kind == BuildingConfigurationKind.RecipeQueue)
            {
                NativeFabricatorQueuePolicy.RequireSupported(target, proposal);
                return;
            }
            if (!Handlers.ContainsKey(id)) throw Unsupported(id);
            if (Matches(id, "Slider"))
            {
                ISingleSliderControl control = target.GetComponent<ISingleSliderControl>()
                    ?? target.GetSMI<ISingleSliderControl>() ?? throw Unsupported(id);
                RequireProposalKind(proposal, BuildingConfigurationKind.Float);
                if (proposal.SliderIndex != 0 || proposal.NumberValue < control.GetSliderMin(0)
                    || proposal.NumberValue > control.GetSliderMax(0)) throw Unsupported(id);
                return;
            }
            if (Matches(id, "SliderIndex"))
            {
                ISliderControl control = target.GetComponent<ISliderControl>()
                    ?? target.GetSMI<ISliderControl>() ?? throw Unsupported(id);
                RequireProposalKind(proposal, BuildingConfigurationKind.SliderIndex);
                if (proposal.NumberValue < control.GetSliderMin(proposal.SliderIndex)
                    || proposal.NumberValue > control.GetSliderMax(proposal.SliderIndex)) throw Unsupported(id);
                return;
            }
            if (Matches(id, "Capacity"))
            {
                IUserControlledCapacity control = target.GetComponent<IUserControlledCapacity>()
                    ?? target.GetSMI<IUserControlledCapacity>() ?? throw Unsupported(id);
                RequireProposalKind(proposal, BuildingConfigurationKind.Float);
                if (proposal.NumberValue < control.MinCapacity || proposal.NumberValue > control.MaxCapacity
                    || control.WholeValues && !IsIntegral(proposal.NumberValue)) throw Unsupported(id);
                return;
            }
            if (MatchesAny(id, "Threshold", "ThresholdDir"))
            {
                if (target.GetComponent<IThresholdSwitch>() == null
                    && target.GetSMI<IThresholdSwitch>() == null) throw Unsupported(id);
                if (Matches(id, "Threshold")) RequireProposalKind(proposal, BuildingConfigurationKind.Float);
                else RequireProposalBoolean(proposal);
                return;
            }
            if (MatchesAny(id, "Activate", "Deactivate", "SmartReservoirActivate",
                "SmartReservoirDeactivate", "MassageTableActivate", "MassageTableDeactivate"))
            {
                if (!HasExactActivationTarget(target, id)
                    || proposal.Kind != BuildingConfigurationKind.Float
                    || proposal.NumberValue < 0f || proposal.NumberValue > 100f) throw Unsupported(id);
                return;
            }
            if (MatchesAny(id, "TimerOnDuration", "TimerOffDuration"))
            {
                RequireFloatRange(target.GetComponent<LogicTimerSensor>() != null, proposal, 0f, 600f, id);
                return;
            }
            if (MatchesAny(id, "StartTime", "Duration"))
            {
                RequireFloatRange(target.GetComponent<LogicTimeOfDaySensor>() != null, proposal, 0f, 1f, id);
                return;
            }
            if (Matches(id, "StorageSweepOnly"))
            {
                if (target.GetComponent<Storage>() == null) throw Unsupported(id);
                RequireProposalBoolean(proposal);
                return;
            }
            if (Matches(id, "QueueToggleable"))
            {
                if (target.GetComponent<Toggleable>() == null) throw Unsupported(id);
                Native.Harmony.NativeBuildingEnabledPolicyApi.RequireSupported(target, proposal);
                return;
            }
            if (Matches(id, "DoorUnseal"))
            {
                if (target.GetComponent<Door>() == null) throw Unsupported(id);
                RequireProposalTrueAction(proposal);
                return;
            }
            if (MatchesAny(id, "ReceptacleOrder", "ReceptacleCancelRequest"))
            {
                SingleEntityReceptacle receptacle = target.GetComponent<SingleEntityReceptacle>()
                    ?? throw Unsupported(id);
                if (Matches(id, "ReceptacleCancelRequest"))
                    RequireProposalTrueAction(proposal);
                else
                {
                    RequireProposalKind(proposal, BuildingConfigurationKind.String);
                    Tag entity = new(proposal.TextValue);
                    Tag filter = string.IsNullOrEmpty(proposal.SecondaryTextValue) ? Tag.Invalid : new Tag(proposal.SecondaryTextValue);
                    if (!IsSupportedReceptacleOrder(receptacle, entity, filter)) throw Unsupported(id);
                }
                return;
            }
            if (!Matches(id, "UprootPlant") || target.GetComponent<Uprootable>() == null)
                throw Unsupported(id);
            RequireProposalTrueAction(proposal);
        }

        private static InvalidOperationException Unsupported(int id)
            => new("Native building configuration is unsupported for the exact target/value: " + id);

        private static void RequireFloatRange(
            bool targetSupported,
            BuildingConfigurationProposal proposal,
            float minimum,
            float maximum,
            int id)
        {
            if (!targetSupported || proposal.Kind != BuildingConfigurationKind.Float
                || proposal.NumberValue < minimum || proposal.NumberValue > maximum)
                throw Unsupported(id);
        }

        private static void RequireProposalKind(
            BuildingConfigurationProposal proposal,
            BuildingConfigurationKind kind)
        {
            if (proposal.Kind != kind) throw Unsupported(proposal.ConfigurationId);
        }

        private static void RequireProposalBoolean(BuildingConfigurationProposal proposal)
        {
            RequireProposalKind(proposal, BuildingConfigurationKind.Boolean);
            if (proposal.NumberValue != 0f && proposal.NumberValue != 1f)
                throw Unsupported(proposal.ConfigurationId);
        }

        private static void RequireProposalTrueAction(BuildingConfigurationProposal proposal)
        {
            RequireProposalBoolean(proposal);
            if (proposal.NumberValue != 1f) throw Unsupported(proposal.ConfigurationId);
        }

        private static bool Matches(int actual, string id)
            => actual == NetworkingHash.ForConfigKey(id);

        private static bool MatchesAny(int actual, params string[] ids)
            => ids.Any(id => Matches(actual, id));

        private static bool HasExactActivationTarget(GameObject target, int id)
        {
            if (MatchesAny(id, "Activate", "Deactivate"))
                return target.GetComponent<BatterySmart>() != null;
            if (MatchesAny(id, "SmartReservoirActivate", "SmartReservoirDeactivate"))
                return target.GetComponent<SmartReservoir>() != null;
            return target.GetComponent<MassageTable>() != null;
        }

        private static IReadOnlyDictionary<int, Action<GameObject, BuildingConfigurationCommit>> CreateHandlers()
        {
            var handlers = new Dictionary<int, Action<GameObject, BuildingConfigurationCommit>>();
            Add(handlers, "Slider", ApplySingleSlider);
            Add(handlers, "SliderIndex", ApplyIndexedSlider);
            Add(handlers, "Capacity", ApplyCapacity);
            Add(handlers, "Threshold", ApplyThreshold);
            Add(handlers, "ThresholdDir", ApplyThresholdDirection);
            Add(handlers, "Activate", ApplyActivate);
            Add(handlers, "SmartReservoirActivate", ApplyActivate);
            Add(handlers, "MassageTableActivate", ApplyActivate);
            Add(handlers, "Deactivate", ApplyDeactivate);
            Add(handlers, "SmartReservoirDeactivate", ApplyDeactivate);
            Add(handlers, "MassageTableDeactivate", ApplyDeactivate);
            Add(handlers, "TimerOnDuration", ApplyTimerOn);
            Add(handlers, "TimerOffDuration", ApplyTimerOff);
            Add(handlers, "StartTime", ApplyCycleStart);
            Add(handlers, "Duration", ApplyCycleDuration);
            Add(handlers, "StorageSweepOnly", ApplyStorageSweepOnly);
            Add(handlers, "QueueToggleable", ApplyQueueToggleable);
            Add(handlers, "ReceptacleOrder", ApplyReceptacleOrder);
            Add(handlers, "ReceptacleCancelRequest", ApplyReceptacleCancel);
            Add(handlers, "DoorUnseal", ApplyDoorUnseal);
            Add(handlers, "UprootPlant", ApplyUproot);
            return handlers;
        }

        private static void Add(Dictionary<int, Action<GameObject, BuildingConfigurationCommit>> handlers,
            string id, Action<GameObject, BuildingConfigurationCommit> handler)
            => handlers.Add(NetworkingHash.ForConfigKey(id), handler);

        private static void ApplySingleSlider(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireKind(commit, BuildingConfigurationKind.Float);
            ISingleSliderControl control = target.GetComponent<ISingleSliderControl>()
                ?? target.GetSMI<ISingleSliderControl>()
                ?? throw new InvalidOperationException("Native target has no single slider control.");
            if (commit.SliderIndex != 0 || commit.NumberValue < control.GetSliderMin(0)
                || commit.NumberValue > control.GetSliderMax(0))
                throw new InvalidOperationException("Single slider value is outside Native bounds.");
            control.SetSliderValue(commit.NumberValue, 0);
        }

        private static void ApplyIndexedSlider(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireKind(commit, BuildingConfigurationKind.SliderIndex);
            ISliderControl control = target.GetComponent<ISliderControl>()
                ?? target.GetSMI<ISliderControl>()
                ?? throw new InvalidOperationException("Native target has no indexed slider control.");
            if (commit.NumberValue < control.GetSliderMin(commit.SliderIndex)
                || commit.NumberValue > control.GetSliderMax(commit.SliderIndex))
                throw new InvalidOperationException("Indexed slider value is outside Native bounds.");
            control.SetSliderValue(commit.NumberValue, commit.SliderIndex);
        }

        private static void ApplyCapacity(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireKind(commit, BuildingConfigurationKind.Float);
            IUserControlledCapacity control = target.GetComponent<IUserControlledCapacity>()
                ?? target.GetSMI<IUserControlledCapacity>()
                ?? throw new InvalidOperationException("Native target has no capacity control.");
            if (commit.NumberValue < control.MinCapacity || commit.NumberValue > control.MaxCapacity
                || control.WholeValues && !IsIntegral(commit.NumberValue))
                throw new InvalidOperationException("Native capacity value is invalid.");
            control.UserMaxCapacity = commit.NumberValue;
        }

        private static IThresholdSwitch RequireThreshold(GameObject target)
            => target.GetComponent<IThresholdSwitch>() ?? target.GetSMI<IThresholdSwitch>()
                ?? throw new InvalidOperationException("Native target has no threshold control.");

        private static void ApplyThreshold(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireKind(commit, BuildingConfigurationKind.Float);
            RequireThreshold(target).Threshold = commit.NumberValue;
        }

        private static void ApplyThresholdDirection(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireBoolean(commit);
            RequireThreshold(target).ActivateAboveThreshold = commit.NumberValue > 0.5f;
        }

        private static void ApplyActivate(GameObject target, BuildingConfigurationCommit commit)
        {
            RequirePercent(commit);
            RequireActivation(target).ActivateValue = commit.NumberValue;
        }

        private static void ApplyDeactivate(GameObject target, BuildingConfigurationCommit commit)
        {
            RequirePercent(commit);
            RequireActivation(target).DeactivateValue = commit.NumberValue;
        }

        private static IActivationRangeTarget RequireActivation(GameObject target)
            => target.GetComponent<IActivationRangeTarget>()
                ?? throw new InvalidOperationException("Native target has no activation-range control.");

        private static void ApplyTimerOn(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireRange(commit, 0f, 600f);
            (target.GetComponent<LogicTimerSensor>()
                ?? throw new InvalidOperationException("Native timer sensor is unavailable.")).onDuration = commit.NumberValue;
        }

        private static void ApplyTimerOff(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireRange(commit, 0f, 600f);
            (target.GetComponent<LogicTimerSensor>()
                ?? throw new InvalidOperationException("Native timer sensor is unavailable.")).offDuration = commit.NumberValue;
        }

        private static void ApplyCycleStart(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireRange(commit, 0f, 1f);
            (target.GetComponent<LogicTimeOfDaySensor>()
                ?? throw new InvalidOperationException("Native cycle sensor is unavailable.")).startTime = commit.NumberValue;
        }

        private static void ApplyCycleDuration(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireRange(commit, 0f, 1f);
            (target.GetComponent<LogicTimeOfDaySensor>()
                ?? throw new InvalidOperationException("Native cycle sensor is unavailable.")).duration = commit.NumberValue;
        }

        private static void ApplyStorageSweepOnly(GameObject target, BuildingConfigurationCommit commit)
        {
            RequireBoolean(commit);
            (target.GetComponent<Storage>()
                ?? throw new InvalidOperationException("Native storage is unavailable."))
                .SetOnlyFetchMarkedItems(commit.NumberValue > 0.5f);
        }

        private static void ApplyQueueToggleable(GameObject target, BuildingConfigurationCommit commit)
        {
            Native.Harmony.NativeBuildingEnabledPolicyApi.Apply(target, commit);
        }

        internal static bool IsSupportedReceptacleOrder(SingleEntityReceptacle receptacle, Tag entity, Tag filter)
        {
            if (!entity.IsValid || entity == GameTags.Empty) return false;
            GameObject prefab = Assets.GetPrefab(entity);
            if (prefab == null || !receptacle.possibleDepositObjectTags.Any(prefab.HasTag)
                || !receptacle.IsValidEntity(prefab)) return false;
            if (receptacle is PlantablePlot)
            {
                if (prefab.GetComponent<PlantableSeed>() == null) return false;
                if (DlcManager.FeaturePlantMutationsEnabled())
                    return PlantSubSpeciesCatalog.Instance.IsValidPlantableSeed(entity, filter);
                if (filter.IsValid && filter != GameTags.Empty) return false;
            }
            return true;
        }

        private static void ApplyConfirmedReceptacle(GameObject target, BuildingConfigurationCommit commit,
            IHarmonyExecutionPermitIssuer permits, WorldHarmonyIngressBindings ingress)
        {
            SingleEntityReceptacle receptacle = target.GetComponent<SingleEntityReceptacle>()
                ?? throw new InvalidOperationException("Native receptacle is unavailable.");
            if (Matches(commit.ConfigurationId, "ReceptacleCancelRequest"))
            {
                RequireTrueAction(commit);
                if (receptacle.GetActiveRequest == null && !receptacle.requestedEntityTag.IsValid
                    && !receptacle.requestedEntityAdditionalFilterTag.IsValid) return;
                using IDisposable permit = permits.PermitExecution(ingress.Require("world.config.receptacle-cancel"));
                receptacle.CancelActiveRequest();
                return;
            }
            RequireKind(commit, BuildingConfigurationKind.String);
            Tag entity = new(commit.TextValue);
            Tag filter = string.IsNullOrEmpty(commit.SecondaryTextValue) ? Tag.Invalid : new Tag(commit.SecondaryTextValue);
            // Native CreateOrder does not replace an existing fetch chore. Two
            // queued orders for one empty slot must never rewrite its request
            // fields while leaving delivery for the first seed alive.
            if (receptacle.Occupant != null || receptacle.GetActiveRequest != null
                || !IsSupportedReceptacleOrder(receptacle, entity, filter)) return;
            string root = receptacle is PlantablePlot ? "world.config.plantable-order" : "world.config.receptacle-order";
            var nested = new List<HarmonyIngressBinding> { ingress.Require("world.config.receptacle-cancel") };
            if (receptacle is PlantablePlot) nested.Add(ingress.Require("world.config.receptacle-order"));
            using (IDisposable permit = permits.PermitExecution(ingress.Require(root), nested))
                receptacle.CreateOrder(entity, filter);
        }

        private static void ApplyReceptacleOrder(GameObject target, BuildingConfigurationCommit commit)
            => throw new InvalidOperationException("Receptacle order requires its exact canonical permit.");
        private static void ApplyReceptacleCancel(GameObject target, BuildingConfigurationCommit commit)
            => throw new InvalidOperationException("Receptacle cancellation requires its exact canonical permit.");

        private static void ApplyUproot(GameObject target, BuildingConfigurationCommit commit)
        {
            Native.Harmony.NativeUprootProposalIngress.Apply(target, commit);
        }

        private static void ApplyDoorUnseal(
            GameObject target,
            BuildingConfigurationCommit commit)
        {
            RequireTrueAction(commit);
            Door door = target.GetComponent<Door>()
                ?? throw new InvalidOperationException("Native door is unavailable.");
            if (!door.isSealed || door.controller == null
                || !door.controller.IsInsideState(door.controller.sm.Sealed.closed))
            {
                throw new InvalidOperationException(
                    "Native door is not in an unsealable sealed state.");
            }
            door.OrderUnseal();
        }

        private static void ApplyExactRecipe(GameObject target, BuildingConfigurationCommit commit)
            => NativeFabricatorQueuePolicy.Apply(target, commit);

        private static bool TryGetPatchedExecutionTarget(int id, out string targetId)
            => PatchedExecutionTargets.TryGetValue(id, out targetId);

        private static IReadOnlyDictionary<int, string> CreatePatchedExecutionTargets()
            => new Dictionary<int, string>
            {
                [NetworkingHash.ForConfigKey("Slider")] = "world.config.slider-set",
                [NetworkingHash.ForConfigKey("SliderIndex")] = "world.config.slider-set",
                [NetworkingHash.ForConfigKey("Capacity")] = "world.config.capacity",
                [NetworkingHash.ForConfigKey("Threshold")] = "world.config.threshold",
                [NetworkingHash.ForConfigKey("ThresholdDir")] = "world.config.threshold-direction",
                [NetworkingHash.ForConfigKey("MassageTableActivate")] = "world.config.massage-activate",
                [NetworkingHash.ForConfigKey("MassageTableDeactivate")] = "world.config.massage-deactivate",
                [NetworkingHash.ForConfigKey("Activate")] = "world.config.battery-activate",
                [NetworkingHash.ForConfigKey("Deactivate")] = "world.config.battery-deactivate",
                [NetworkingHash.ForConfigKey("SmartReservoirActivate")] = "world.config.reservoir-activate",
                [NetworkingHash.ForConfigKey("SmartReservoirDeactivate")] = "world.config.reservoir-deactivate",
                [NetworkingHash.ForConfigKey("TimerOnDuration")] = "world.config.timer",
                [NetworkingHash.ForConfigKey("TimerOffDuration")] = "world.config.timer",
                [NetworkingHash.ForConfigKey("StartTime")] = "world.config.time-range",
                [NetworkingHash.ForConfigKey("Duration")] = "world.config.time-range",
                [NetworkingHash.ForConfigKey("StorageSweepOnly")] = "world.config.storage-sweep",
                [NetworkingHash.ForConfigKey("QueueToggleable")] = "world.config.queue-toggle",
                [NetworkingHash.ForConfigKey("ReceptacleOrder")] = "world.config.receptacle-order",
                [NetworkingHash.ForConfigKey("ReceptacleCancelRequest")] = "world.config.receptacle-cancel",
                [NetworkingHash.ForConfigKey("DoorUnseal")] = "world.config.door-unseal",
                [NetworkingHash.ForConfigKey("UprootPlant")] = "world.config.uproot"
            };

        private static void RequireBoolean(BuildingConfigurationCommit commit)
        {
            RequireKind(commit, BuildingConfigurationKind.Boolean);
            if (commit.NumberValue != 0f && commit.NumberValue != 1f)
                throw new InvalidOperationException("Native boolean configuration must be zero or one.");
        }

        private static void RequireTrueAction(BuildingConfigurationCommit commit)
        {
            RequireBoolean(commit);
            if (commit.NumberValue != 1f)
                throw new InvalidOperationException("Native action configuration must be asserted.");
        }

        private static void RequirePercent(BuildingConfigurationCommit commit)
            => RequireRange(commit, 0f, 100f);

        private static void RequireRange(BuildingConfigurationCommit commit, float minimum, float maximum)
        {
            RequireKind(commit, BuildingConfigurationKind.Float);
            if (commit.NumberValue < minimum || commit.NumberValue > maximum)
                throw new InvalidOperationException("Native building configuration value is outside bounds.");
        }

        private static void RequireKind(BuildingConfigurationCommit commit, BuildingConfigurationKind kind)
        {
            if (commit.Kind != kind)
                throw new InvalidOperationException("Native configuration kind does not match its exact id.");
        }

        private static bool IsIntegral(float value) => value.Equals((float)(int)value);
    }
}
