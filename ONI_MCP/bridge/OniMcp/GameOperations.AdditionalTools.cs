using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace OniAgentMcp
{
    public static partial class GameOperations
    {
        private static JObject MoveObject(JObject args)
        {
            var target = Resolve(args);
            var cell = RequireCell(args);
            var origin = Grid.PosToCell(target);
            var prefab = target.GetComponent<KPrefabID>();
            if (prefab == null)
                throw new BridgeException("move_unavailable", "The selected object has no native identity.");
            var navigator = target.GetComponent<Navigator>();
            var monitor = target.GetComponent<MinionIdentity>() == null || navigator == null
                ? null : navigator.GetSMI<MoveToLocationMonitor.Instance>();
            if (monitor != null)
            {
                // The active monitor owns its Def. A dynamically created monitor need
                // not register that definition in the GameObject's definition lookup.
                var definition = monitor.def;
                if (definition == null)
                    throw new BridgeException("move_unavailable", "The duplicant's native move rules are unavailable.");
                if (prefab.HasAnyTags(definition.invalidTagsForMoveTo))
                    throw new BridgeException("move_unavailable", "The duplicant's current state does not permit the native Move To command.");
                if (!navigator.CanReach(cell))
                    throw new BridgeException("destination_unreachable", "The duplicant's native pathfinder cannot reach the requested cell.");
                if (origin == cell)
                    return new JObject { ["status"] = "already_at_destination", ["cell"] = cell, ["object"] = Describe(target) };
                NativeMoveToolDispatch.Dispatch(MoveToLocationTool.Instance, navigator, null, cell);
                return new JObject {
                    ["status"] = "move_order_dispatched", ["route"] = "duplicant_move_monitor",
                    ["dispatchEntry"] = "MoveToLocationTool.SetMoveToLocation", ["readbackRequired"] = true,
                    ["observedTargetMatchesRequest"] = monitor.targetCell == cell,
                    ["requestedCell"] = cell, ["recordedTargetCell"] = monitor.targetCell,
                    ["currentCell"] = Grid.PosToCell(target), ["object"] = Describe(target),
                    ["note"] = "The native move command boundary was dispatched. Multiplayer may execute it later; recordedTargetCell is the immediate observation. Read the target and position again to confirm acceptance and arrival."
                };
            }

            var movable = target.GetComponent<Movable>();
            if (movable == null || target.GetComponent<Pickupable>() == null)
                throw new BridgeException("move_unavailable", "This operation supports duplicants with a native move monitor and objects with the native Movable component.");
            if (prefab.HasTag(GameTags.Stored) ||
                movable.tagRequiredForMove != Tag.Invalid && !prefab.HasTag(movable.tagRequiredForMove))
                throw new BridgeException("move_unavailable", "The object's current storage or required-tag state does not permit the native Move command.");
            if (!movable.CanMoveTo(cell))
                throw new BridgeException("invalid_destination", "The native Movable rules reject this destination; it must be a valid non-solid cell in the object's parent world.");
            if (movable.IsMarkedForMove)
            {
                var existingProxy = movable.StorageProxy;
                if (existingProxy != null && Grid.PosToCell(existingProxy) == cell)
                    return new JObject {
                        ["status"] = "existing_hauling_order", ["cell"] = cell,
                        ["object"] = Describe(target), ["note"] = "An existing move order already targets this cell."
                    };
                throw new BridgeException("move_already_ordered", "This object already has a move order. Cancel it through the native UI before choosing a different destination.");
            }
            if (origin == cell)
                return new JObject { ["status"] = "already_at_destination", ["cell"] = cell, ["object"] = Describe(target) };
            if (MoveToLocationTool.Instance == null)
                throw new BridgeException("move_unavailable", "The native move tool is not initialized.");
            var prober = MinionGroupProber.Get();
            bool? reachable = prober == null ? (bool?)null :
                prober.IsReachable(origin, OffsetGroups.Standard) && prober.IsReachable(cell, OffsetGroups.Standard) &&
                !prefab.HasTag(GameTags.Creatures.Confined);
            NativeMoveToolDispatch.Dispatch(MoveToLocationTool.Instance, null, movable, cell);
            var proxy = movable.StorageProxy;
            var actualCell = proxy == null ? (int?)null : Grid.PosToCell(proxy);
            var queued = movable.IsMarkedForMove && actualCell == cell;
            return new JObject {
                ["status"] = "move_order_dispatched", ["queuedObserved"] = queued,
                ["dispatchEntry"] = "MoveToLocationTool.SetMoveToLocation", ["readbackRequired"] = true,
                ["route"] = "movable_hauling", ["requestedCell"] = cell,
                ["recordedTargetCell"] = actualCell.HasValue ? (JToken)actualCell.Value : JValue.CreateNull(),
                ["markedForMove"] = movable.IsMarkedForMove,
                ["haulingEndpointsReachable"] = reachable.HasValue ? (JToken)reachable.Value : JValue.CreateNull(),
                ["object"] = Describe(target),
                ["note"] = "The native hauling command boundary was dispatched. Multiplayer may execute it later. Read back the proxy and mark to confirm acceptance; normal duplicant pickup and delivery still require accessibility, skills and priorities."
            };
        }

        private static JObject CopySettings(JObject args)
        {
            var sourceRef = RequiredString(args, "sourceRef");
            var source = Resolve(new JObject { ["objectRef"] = sourceRef });
            var sourceId = source.GetComponent<KPrefabID>();
            var sourceSettings = source.GetComponent<CopyBuildingSettings>();
            if (sourceId == null || sourceSettings == null)
                throw new BridgeException("copy_unavailable", "The source does not support the native Copy Settings command.");
            if (!(args["targetRefs"] is JArray requested) || requested.Count == 0 || requested.Count > 100 ||
                requested.Any(value => value.Type != JTokenType.String))
                throw new BridgeException("invalid_argument", "targetRefs must contain 1..100 object-reference strings.");

            var targets = new List<KeyValuePair<string, KPrefabID>>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var value in requested)
            {
                var reference = value.Value<string>();
                if (!seen.Add(reference)) continue;
                var target = Resolve(new JObject { ["objectRef"] = reference });
                var targetId = target.GetComponent<KPrefabID>();
                var targetSettings = target.GetComponent<CopyBuildingSettings>();
                if (target == source)
                    throw new BridgeException("incompatible_copy_target", "Source and target must be different objects.");
                if (targetId == null || targetSettings == null)
                    throw new BridgeException("incompatible_copy_target", "Target " + reference + " does not support Copy Settings.");
                bool compatible = sourceSettings.copyGroupTag != Tag.Invalid
                    ? targetSettings.copyGroupTag == sourceSettings.copyGroupTag
                    : targetId.PrefabID() == sourceId.PrefabID();
                if (!compatible)
                    throw new BridgeException("incompatible_copy_target", "Target " + reference + " does not match the source's native copy group or prefab.");
                targets.Add(new KeyValuePair<string, KPrefabID>(reference, targetId));
            }

            var outcomes = new JArray();
            var copied = 0;
            foreach (var target in targets)
            {
                try
                {
                    if (source == null || target.Value == null || !source.activeInHierarchy || !target.Value.gameObject.activeInHierarchy)
                        throw new BridgeException("object_unavailable", "An object became unavailable during this batch.");
                    var applied = CopyBuildingSettings.ApplyCopy(target.Value, source, sourceId, sourceSettings);
                    outcomes.Add(new JObject { ["targetRef"] = target.Key, ["copyEventDispatched"] = applied });
                    if (applied) copied++;
                    else break;
                }
                catch (Exception error)
                {
                    outcomes.Add(new JObject {
                        ["targetRef"] = target.Key, ["copyEventDispatched"] = false,
                        ["error"] = error.Message, ["effectMayHaveOccurred"] = true
                    });
                    break;
                }
            }
            return new JObject {
                ["sourceRef"] = sourceRef, ["uniqueTargets"] = targets.Count,
                ["attemptedTargets"] = outcomes.Count, ["copiedTargets"] = copied,
                ["allDispatched"] = copied == targets.Count, ["outcomes"] = outcomes,
                ["note"] = "All targets were validated before applying. Successful results mean the native copy-settings event was dispatched; individual setting values may already have matched. A failure stops the remaining batch."
            };
        }
    }
}
