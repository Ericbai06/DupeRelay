#if DEBUG
using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Klei.AI;
using UnityEngine;

namespace ONI_Together.DebugTools.AgentControl
{
    // Observe the shared modifier write and its later physical-input read on
    // the existing bounded work trace's ordinal axis. Never obtain an SMI.
    internal static class AgentThermalRegulatorTrace
    {
        private const int MaxRecordedModifiers = 32;
        private static readonly FieldInfo ConsumerPrimaryElement =
            AccessTools.Field(typeof(CreatureSimTemperatureTransfer), "primaryElement");
        private static readonly FieldInfo CachedElement = AccessTools.Field(typeof(PrimaryElement), "_Element");
        private static bool _installed;

        internal static void Install(Harmony harmony)
        {
            if (_installed) return;
            _installed = true;
            try
            {
                if (harmony == null) throw new ArgumentNullException(nameof(harmony));
                if (ConsumerPrimaryElement == null)
                    throw new MissingFieldException(typeof(CreatureSimTemperatureTransfer).FullName, "primaryElement");
                if (CachedElement == null)
                    throw new MissingFieldException(typeof(PrimaryElement).FullName, "_Element");
                foreach (string name in new[] { nameof(WarmBlooded.WarmingRegulator), nameof(WarmBlooded.CoolingRegulator) })
                {
                    MethodInfo target = AccessTools.DeclaredMethod(typeof(WarmBlooded), name,
                        new[] { typeof(WarmBlooded.StatesInstance), typeof(float) })
                        ?? throw new MissingMethodException(typeof(WarmBlooded).FullName, name);
                    harmony.Patch(target,
                        prefix: new HarmonyMethod(typeof(AgentThermalRegulatorTrace), nameof(ProducerBefore)),
                        postfix: new HarmonyMethod(typeof(AgentThermalRegulatorTrace), nameof(ProducerAfter)));
                }
                MethodInfo consume = AccessTools.DeclaredMethod(typeof(CreatureSimTemperatureTransfer),
                    nameof(CreatureSimTemperatureTransfer.Sim200ms), new[] { typeof(float) })
                    ?? throw new MissingMethodException(typeof(CreatureSimTemperatureTransfer).FullName, "Sim200ms");
                harmony.Patch(consume,
                    prefix: new HarmonyMethod(typeof(AgentThermalRegulatorTrace), nameof(ConsumerBefore)),
                    postfix: new HarmonyMethod(typeof(AgentThermalRegulatorTrace), nameof(ConsumerAfter)));
                AgentWorkTransitionTrace.RecordObservation(new Dictionary<string, object> {
                    ["event"] = "thermal-regulator-trace-installed",
                    ["coverage"] = "regulator modifier before/after and physical consumer values; same trace ordinal; no Temperature, BodyTemperature, Element or SMI getter",
                    ["maxRecordedModifiers"] = MaxRecordedModifiers
                });
            }
            catch (Exception error) { ReportError("install", "install", error); }
        }

        private static void ProducerBefore(WarmBlooded.StatesInstance smi, float dt, MethodBase __originalMethod)
            => RecordProducer(smi, dt, __originalMethod, "before");

        private static void ProducerAfter(WarmBlooded.StatesInstance smi, float dt, MethodBase __originalMethod)
            => RecordProducer(smi, dt, __originalMethod, "after");

        private static void ConsumerBefore(CreatureSimTemperatureTransfer __instance, float dt)
            => RecordConsumer(__instance, dt, "before");

        private static void ConsumerAfter(CreatureSimTemperatureTransfer __instance, float dt)
            => RecordConsumer(__instance, dt, "after");

        private static void RecordProducer(WarmBlooded.StatesInstance smi, float dt, MethodBase method, string phase)
        {
            string eventName = "WarmBlooded." + (method?.Name ?? "unknown");
            try
            {
                if (method == null) throw new InvalidOperationException("Producer method identity is unavailable.");
                if (smi == null) throw new InvalidOperationException("Producer SMI argument is unavailable.");
                // master and AttributeModifier.Value are existing auto-property
                // reads. This does not access StateMachineComponent.smi.
                WarmBlooded owner = smi.master;
                if (owner == null) throw new InvalidOperationException("Producer master is unavailable.");
                CreatureSimTemperatureTransfer consumer = owner.GetComponent<CreatureSimTemperatureTransfer>();
                if (consumer == null) throw new InvalidOperationException("Producer has no physical temperature consumer.");
                if (smi.bodyRegulator == null || smi.baseTemperatureModification == null)
                    throw new InvalidOperationException("Producer modifier references are unavailable.");
                List<AttributeModifier> modifiers = consumer.NonSimTemperatureModifiers
                    ?? throw new InvalidOperationException("Consumer modifier list is unavailable.");
                var row = NewRow(owner, eventName, phase, dt);
                row["simHandleLocal"] = consumer.SimHandle;
                row["bodyRegulatorBits"] = Bits(smi.bodyRegulator.Value);
                row["baseModifierBits"] = Bits(smi.baseTemperatureModification.Value);
                row["bodyRegulatorIndices"] = ReferenceIndices(modifiers, smi.bodyRegulator);
                row["baseModifierIndices"] = ReferenceIndices(modifiers, smi.baseTemperatureModification);
                row["modifierCount"] = modifiers.Count;
                row["coolingKwBits"] = Bits(owner.CoolingKW);
                row["warmingKwBits"] = Bits(owner.WarmingKW);
                row["idealTemperatureBits"] = Bits(owner.IdealTemperature);
                AgentWorkTransitionTrace.RecordObservation(row);
            }
            catch (Exception error) { ReportError(eventName, phase, error); }
        }

        private static void RecordConsumer(CreatureSimTemperatureTransfer consumer, float dt, string phase)
        {
            const string eventName = "CreatureSimTemperatureTransfer.Sim200ms";
            try
            {
                if (consumer == null) throw new InvalidOperationException("Physical consumer is unavailable.");
                var primary = ConsumerPrimaryElement.GetValue(consumer) as PrimaryElement
                    ?? throw new InvalidOperationException("Consumer's cached PrimaryElement is unavailable.");
                var element = CachedElement.GetValue(primary) as Element
                    ?? throw new InvalidOperationException("PrimaryElement._Element cache is unavailable; lazy Element getter was not read.");
                List<AttributeModifier> modifiers = consumer.NonSimTemperatureModifiers
                    ?? throw new InvalidOperationException("Consumer modifier list is unavailable.");
                var row = NewRow(consumer, eventName, phase, dt);
                var values = new List<string>(Math.Min(modifiers.Count, MaxRecordedModifiers));
                float sum = 0f;
                for (int index = 0; index < modifiers.Count; index++)
                {
                    AttributeModifier modifier = modifiers[index]
                        ?? throw new InvalidOperationException("Null consumer modifier at index " + index + ".");
                    float value = modifier.Value;
                    sum += value;
                    if (index < MaxRecordedModifiers) values.Add(Bits(value));
                }
                // Mass reads Units * MassPerUnit; InternalTemperature returns
                // the cached field. Neither invokes temperature callbacks.
                float mass = primary.Mass;
                float specificHeatCapacity = element.specificHeatCapacity;
                row["simHandleLocal"] = consumer.SimHandle;
                row["modifierCount"] = modifiers.Count;
                row["modifierValueBits"] = values;
                row["modifierValuesComplete"] = modifiers.Count <= MaxRecordedModifiers;
                row["sumBits"] = Bits(sum);
                row["massBits"] = Bits(mass);
                row["specificHeatCapacityBits"] = Bits(specificHeatCapacity);
                row["heatCapacityBits"] = Bits(mass * specificHeatCapacity);
                row["internalTemperatureCachedBits"] = Bits(primary.InternalTemperature);
                row["temperatureCoverage"] = "InternalTemperature cache only; live native-backed Temperature was not read";
                AgentWorkTransitionTrace.RecordObservation(row);
                if (modifiers.Count > MaxRecordedModifiers)
                    ReportError(eventName, phase, new InvalidOperationException(
                        "Modifier detail limit exceeded; sum includes all " + modifiers.Count + " values."));
            }
            catch (Exception error) { ReportError(eventName, phase, error); }
        }

        private static Dictionary<string, object> NewRow(Component component, string eventName, string phase, float dt)
        {
            KPrefabID prefab = component.GetComponent<KPrefabID>();
            if (prefab == null || prefab.InstanceID < 0 || prefab.conflicted)
                throw new InvalidOperationException("Stable prefab identity is unavailable or conflicted.");
            return new Dictionary<string, object> {
                ["event"] = eventName, ["phase"] = phase,
                ["instanceId"] = prefab.InstanceID, ["dtBits"] = Bits(dt),
                ["identityCoverage"] = "KPrefabID.InstanceID; native handle remains process-local"
            };
        }

        private static List<int> ReferenceIndices(List<AttributeModifier> modifiers, AttributeModifier target)
        {
            var indices = new List<int>();
            for (int index = 0; index < modifiers.Count; index++)
                if (ReferenceEquals(modifiers[index], target)) indices.Add(index);
            return indices;
        }

        private static string Bits(float value)
            => BitConverter.ToInt32(BitConverter.GetBytes(value), 0).ToString("x8");

        private static void ReportError(string target, string phase, Exception error)
        {
            try
            {
                AgentWorkTransitionTrace.RecordObservation(new Dictionary<string, object> {
                    ["event"] = "eventerror", ["observer"] = nameof(AgentThermalRegulatorTrace),
                    ["target"] = target, ["phase"] = phase,
                    ["errorType"] = error.GetType().FullName, ["error"] = error.Message
                });
            }
            catch { /* Diagnostic failure must not alter the simulated call. */ }
        }
    }
}
#endif
