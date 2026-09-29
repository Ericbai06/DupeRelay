using System;
using System.Collections.Generic;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// Gives entombed pickups a peer-stable processing order before their
    /// destruction callbacks enqueue native simulation messages.
    /// </summary>
    /// <remarks>
    /// The vanilla Sim33ms copies eligible pickups into a HashSet and then
    /// iterates that set. Its order follows process-local object hash and
    /// insertion history. Destroying each pickup invokes
    /// SimTemperatureTransfer.OnCmpDisable, which submits SetElementChunkData
    /// to the native simulation; different iteration orders therefore submit
    /// a different sequence of native writes at the same canonical tick.
    /// </remarks>
    internal static class CanonicalEntombedItemDispatch
    {
        private readonly struct OrderedPickupable
        {
            internal readonly int InstanceId;
            internal readonly Pickupable Pickupable;

            internal OrderedPickupable(int instanceId, Pickupable pickupable)
            {
                InstanceId = instanceId;
                Pickupable = pickupable;
            }
        }

        internal static bool Prefix(EntombedItemManager __instance, float dt)
        {
            if (!CanonicalSessionWindow.IsOpen || !CanonicalSubStepWindow.IsDriving)
                return true;

            SimulateInStableOrder(__instance);
            return false;
        }

        internal static void SimulateInStableOrder(EntombedItemManager manager)
        {
            if (manager == null) throw new ArgumentNullException(nameof(manager));

            var seen = new HashSet<Pickupable>();
            var ordered = new List<OrderedPickupable>(manager.pickupables.Count);
            foreach (Pickupable pickupable in manager.pickupables)
            {
                if (!EntombedItemManager.CanEntomb(pickupable) || !seen.Add(pickupable))
                    continue;

                KPrefabID prefab = pickupable.GetComponent<KPrefabID>();
                if (prefab == null || prefab.InstanceID == KPrefabID.InvalidInstanceID
                    || prefab.InstanceID == 0 || prefab.conflicted)
                    throw new InvalidOperationException(
                        "Entombed pickup has no stable prefab identity: "
                        + (pickupable == null ? "null" : pickupable.name));

                ordered.Add(new OrderedPickupable(prefab.InstanceID, pickupable));
            }

            ordered.Sort((left, right) => left.InstanceId.CompareTo(right.InstanceId));
            for (int index = 1; index < ordered.Count; index++)
                if (ordered[index - 1].InstanceId == ordered[index].InstanceId)
                    throw new InvalidOperationException(
                        "Entombed pickups have duplicate stable prefab identity: "
                        + ordered[index].InstanceId);

            // Match vanilla's clear-before-destroy boundary. An item added by
            // a destruction callback remains queued for the next Sim33ms pass.
            manager.pickupables.Clear();
            EntombedItemVisualizer visualizer = Game.Instance
                .GetComponent<EntombedItemVisualizer>();
            foreach (OrderedPickupable entry in ordered)
            {
                Pickupable pickupable = entry.Pickupable;
                int cell = Grid.PosToCell(pickupable);
                PrimaryElement primaryElement = pickupable.PrimaryElement;
                SimHashes elementId = primaryElement.ElementID;
                float mass = primaryElement.Mass;
                float temperature = primaryElement.Temperature;
                byte diseaseIndex = primaryElement.DiseaseIdx;
                int diseaseCount = primaryElement.DiseaseCount;
                Element element = Grid.Element[cell];

                if (elementId == element.id && mass > 0.010000001f
                    && Grid.Mass[cell] + mass < element.maxMass)
                {
                    SimMessages.AddRemoveSubstance(cell,
                        ElementLoader.FindElementByHash(elementId).idx,
                        CellEventLogger.Instance.ElementConsumerSimUpdate,
                        mass, temperature, diseaseIndex, diseaseCount);
                }
                else
                {
                    visualizer.AddItem(cell);
                    manager.cells.Add(cell);
                    manager.elementIds.Add((int)elementId);
                    manager.masses.Add(mass);
                    manager.temperatures.Add(temperature);
                    manager.diseaseIndices.Add(diseaseIndex);
                    manager.diseaseCounts.Add(diseaseCount);
                }

                Util.KDestroyGameObject(pickupable.gameObject);
            }
        }
    }
}
