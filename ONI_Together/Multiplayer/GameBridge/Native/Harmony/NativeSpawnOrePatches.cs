using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.World;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    internal static class DeterministicNativeSpawnOreBridge
    {
        internal static GameObject SpawnOrSchedule(
            Substance substance,
            Vector3 position,
            float mass,
            float temperature,
            byte diseaseIndex,
            int diseaseCount,
            bool preventMerge,
            bool forceTemperature,
            bool manualActivation)
        {
            return NativeObservationIngress.ResolveNativeSpawnDisposition() switch
            {
                ProductionNativeSpawnIngressDisposition.NoInstalledSessionRunOriginal
                    => substance.SpawnResource(position, mass, temperature, diseaseIndex,
                        diseaseCount, preventMerge, forceTemperature, manualActivation),
                ProductionNativeSpawnIngressDisposition.CommandExecutionRunOriginal
                    => substance.SpawnResource(position, mass, temperature, diseaseIndex,
                        diseaseCount, preventMerge, forceTemperature, manualActivation),
                ProductionNativeSpawnIngressDisposition.HostLiveCaptureAndSkipOriginal
                    => CaptureHostObservation(substance, position, mass, temperature,
                        diseaseIndex, diseaseCount, preventMerge, forceTemperature,
                        manualActivation),
                ProductionNativeSpawnIngressDisposition.SkipOriginal => null,
                _ => throw new InvalidOperationException(
                    "Unknown native spawn ingress disposition.")
            };
        }

        private static GameObject CaptureHostObservation(
            Substance substance,
            Vector3 position,
            float mass,
            float temperature,
            byte diseaseIndex,
            int diseaseCount,
            bool preventMerge,
            bool forceTemperature,
            bool manualActivation)
        {
            if (substance == null)
                throw new InvalidOperationException(
                    "Native spawn-ore observation has no substance");
            int cell = Grid.PosToCell(position);
            if (!Grid.IsValidCell(cell))
                throw new InvalidOperationException(
                    "Native spawn-ore observation is outside the world grid");
            int worldId = Grid.WorldIdx[cell];
            int elementHash = (int)substance.elementID;
            var parameters = new NativeSpawnCaptureParameters(
                NativeSpawnCaptureParameters.SchemaId,
                worldId,
                substance.elementID.ToString(),
                elementHash,
                position.x,
                position.y,
                position.z,
                mass,
                temperature,
                diseaseIndex,
                diseaseCount,
                preventMerge,
                forceTemperature,
                manualActivation);
            NativeObservationIngress.Capture(new HostNativeObservationCapture(
                NativeObservationIngress.RequireNativeSpawnDescriptor(),
                HostNativeReceiverClassification.ElementResourceSpawn,
                HostNativeCaptureCodecs.EncodeSpawn(parameters),
                new HostNativeWorldPrefabFacts(worldId, elementHash),
                new HostNativeLocalCorrelation(
                    "element-resource-spawn:"
                    + worldId.ToString(CultureInfo.InvariantCulture)
                    + ":" + elementHash.ToString(CultureInfo.InvariantCulture))));
            return null;
        }
    }

    internal readonly struct NativeSpawnOreCallsiteAudit
    {
        internal int TotalCalls { get; }
        internal int DiscardedResultCalls { get; }
        internal IReadOnlyList<MethodBase> TargetMethods { get; }

        internal NativeSpawnOreCallsiteAudit(
            int totalCalls,
            int discardedResultCalls,
            IReadOnlyList<MethodBase> targetMethods)
        {
            TotalCalls = totalCalls;
            DiscardedResultCalls = discardedResultCalls;
            TargetMethods = targetMethods;
        }
    }

    internal static class DeterministicNativeSpawnOrePatch
    {
        internal const int ExpectedSpawnResourceCallCount = 42;
        internal const int ExpectedSpawnResourceDiscardedResultCallCount = 20;
        internal const int ExpectedSpawnResourceTargetMethodCount = 20;
        private static MethodInfo _spawnResourceMethod;

        internal static IEnumerable<MethodBase> TargetMethods(
            MethodInfo spawnResourceMethod)
        {
            ConfigureSpawnResourceMethod(spawnResourceMethod);
            NativeSpawnOreCallsiteAudit audit = AuditCallsites(spawnResourceMethod);
            if (audit.TotalCalls != ExpectedSpawnResourceCallCount
                || audit.DiscardedResultCalls != ExpectedSpawnResourceDiscardedResultCallCount
                || audit.TargetMethods.Count != ExpectedSpawnResourceTargetMethodCount)
            {
                throw new InvalidOperationException(
                    $"Native SpawnResource catalog drifted: total="
                    + $"{audit.TotalCalls}/{ExpectedSpawnResourceCallCount}, discarded="
                    + $"{audit.DiscardedResultCalls}/{ExpectedSpawnResourceDiscardedResultCallCount}, methods="
                    + $"{audit.TargetMethods.Count}/{ExpectedSpawnResourceTargetMethodCount}");
            }
            return audit.TargetMethods;
        }

        private static void ConfigureSpawnResourceMethod(MethodInfo spawnResourceMethod)
        {
            if (spawnResourceMethod == null)
                throw new ArgumentNullException(nameof(spawnResourceMethod));
            if (_spawnResourceMethod != null
                && !Equals(_spawnResourceMethod, spawnResourceMethod))
            {
                throw new InvalidOperationException(
                    "Native SpawnResource target changed after bootstrap binding.");
            }
            _spawnResourceMethod = spawnResourceMethod;
        }

        private static NativeSpawnOreCallsiteAudit AuditCallsites(
            MethodInfo spawnResourceMethod)
        {
            if (spawnResourceMethod == null)
                throw new MissingMethodException(
                    "Native Substance.SpawnResource signature is unavailable");
            int totalCalls = 0;
            int discardedCalls = 0;
            var targets = new List<MethodBase>();
            foreach (MethodBase method in CandidateMethods(spawnResourceMethod))
            {
                IReadOnlyList<CodeInstruction> instructions;
                try
                {
                    instructions = PatchProcessor.GetOriginalInstructions(method);
                }
                catch
                {
                    continue;
                }
                bool target = false;
                for (int index = 0; index < instructions.Count; index++)
                {
                    if (!instructions[index].Calls(spawnResourceMethod))
                        continue;
                    totalCalls++;
                    if (index + 1 >= instructions.Count
                        || instructions[index + 1].opcode != OpCodes.Pop)
                        continue;
                    discardedCalls++;
                    target = true;
                }
                if (target)
                    targets.Add(method);
            }
            targets.Sort(static (left, right) =>
            {
                int typeOrder = string.Compare(
                    left.DeclaringType?.FullName,
                    right.DeclaringType?.FullName,
                    StringComparison.Ordinal);
                return typeOrder != 0
                    ? typeOrder
                    : left.MetadataToken.CompareTo(right.MetadataToken);
            });
            return new NativeSpawnOreCallsiteAudit(totalCalls, discardedCalls, targets);
        }

        private static IEnumerable<MethodBase> CandidateMethods(MethodInfo spawnResourceMethod)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            int token = spawnResourceMethod.MetadataToken;
            foreach (Type type in typeof(Substance).Assembly.GetTypes())
            foreach (MethodBase method in type.GetMethods(flags).Cast<MethodBase>()
                .Concat(type.GetConstructors(flags)))
            {
                if (method.IsAbstract || method.ContainsGenericParameters)
                    continue;
                byte[] il;
                try
                {
                    il = method.GetMethodBody()?.GetILAsByteArray();
                }
                catch
                {
                    continue;
                }
                if (ContainsCallToken(il, token))
                    yield return method;
            }
        }

        internal static bool ContainsCallToken(byte[] il, int metadataToken)
        {
            if (il == null || il.Length < 5)
                return false;
            for (int index = 0; index <= il.Length - 5; index++)
            {
                if (il[index] is not (0x28 or 0x6f))
                    continue;
                if (il[index + 1] == (byte)metadataToken
                    && il[index + 2] == (byte)(metadataToken >> 8)
                    && il[index + 3] == (byte)(metadataToken >> 16)
                    && il[index + 4] == (byte)(metadataToken >> 24))
                    return true;
            }
            return false;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            MethodInfo spawnResourceMethod = _spawnResourceMethod
                ?? throw new InvalidOperationException(
                    "Native SpawnResource target was not bound by bootstrap.");
            MethodInfo replacement = AccessTools.Method(
                typeof(DeterministicNativeSpawnOreBridge),
                nameof(DeterministicNativeSpawnOreBridge.SpawnOrSchedule));
            CodeInstruction[] source = instructions.ToArray();
            int replacements = 0;
            for (int index = 0; index < source.Length; index++)
            {
                CodeInstruction instruction = source[index];
                if (!instruction.Calls(spawnResourceMethod)
                    || index + 1 >= source.Length
                    || source[index + 1].opcode != OpCodes.Pop)
                {
                    yield return instruction;
                    continue;
                }
                replacements++;
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
            if (replacements == 0)
            {
                throw new InvalidOperationException(
                    $"Expected a discarded native SpawnResource result in "
                    + $"{__originalMethod?.DeclaringType?.FullName}::"
                    + $"{__originalMethod?.Name}");
            }
        }
    }
}
