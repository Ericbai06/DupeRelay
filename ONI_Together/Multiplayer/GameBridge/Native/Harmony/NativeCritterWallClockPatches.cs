using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>
    /// Puts the named critter monitors that gate behaviour on `Time.time` and
    /// `Time.timeSinceLevelLoad` onto the canonical clock -- both the readers
    /// and the writers whose values those readers subtract.
    /// </summary>
    /// <remarks>
    /// Every one of these is a stored instant compared against a live one, and
    /// both ends are this process's uptime since level load. A joiner's uptime
    /// starts thirteen seconds after the host reaches the same canonical tick,
    /// so the two peers cross the same authored threshold at different ticks:
    ///
    /// - `CreatureCalorieMonitor.ReadyToPoop` and its Beehive twin refuse while
    ///   `Time.time - lastMealOrPoopTime &lt; def.minimumTimeBeforePooping`, and
    ///   `lastMealOrPoopTime` is written by `OnCaloriesConsumed` and `Poop`.
    ///   The boolean is a `ToggleBehaviour` predicate, so it decides whether a
    ///   critter has a poop chore at all -- and pooping writes mass and disease
    ///   into a cell.
    /// - `PoopStates.IsInCooldown` is a chore precondition; it reads
    ///   `TimePassedSinceLastAttempt`, which is `Time.time -
    ///   lastTimeWeAttemptedToGo`, written by `ConsumeAttempt`.
    /// - `CritterEmoteMonitor` expires emotion cooldowns on
    ///   `Time.timeSinceLevelLoad &gt; cooldowns[e] + 30f`, against a map
    ///   `CritterEmoteStates` writes with the same clock.
    /// - `CallAdultMonitor`, `SeedPlantingMonitor` and `ClimbableTreeMonitor`
    ///   each hold a `Time.time`-based deadline compared against `Time.time`.
    ///
    /// Readers and writers are substituted together and installed
    /// unconditionally, never one without the other and never behind a session
    /// gate. A field written in one unit and subtracted in the other is wrong
    /// by minutes, silently, for the life of the entity -- which is the same
    /// failure the clock's own sentinel exists to prevent, arriving by a
    /// different road.
    ///
    /// State it plainly, because otherwise the measurement reads as a failure
    /// of this work: **the three search-timer monitors will still disagree
    /// after this.** `CallAdultMonitor.Instance`, `SeedPlantingMonitor.Instance`
    /// and `ClimbableTreeMonitor.Instance` each draw `Random.value` inside
    /// their constructor -- `RefreshCallTime` and `RefreshSearchTime` are called
    /// from the constructor body -- so their first deadline is a per-peer random
    /// draw taken outside any canonical seeding window. The clock swap makes
    /// their *comparison* canonical and leaves their *offset* random. Fixing
    /// that is a random-stream question, not a clock one, and belongs with the
    /// draws rather than here.
    ///
    /// `BurrowMonitor` is deliberately not in this list. It gates on
    /// `smi.timeinstate` rather than on a stored `Time.time`, so it is covered
    /// by <see cref="DeterministicStateDwellClockPatch"/> -- and its predicate
    /// is a `ChoreConsumer` behaviour precondition evaluated on the brain pass,
    /// so unlike a transition condition its first read is not at state entry.
    ///
    /// CreatureSimTemperatureTransfer and RunningWeightedAverage are paired
    /// with the thermal sampling driver: the render Update is refused during
    /// a session and Sim200ms records the current native heat exchange instead.
    /// These clock substitutions cover the sample timestamps, the two-second
    /// reliability test, and both four-second history reads. A clock swap alone
    /// would leave peers sampling different native frames. RunningWeightedAverage
    /// has only this thermal-history constructor call site in the audited game.
    ///
    /// Targets are found by scanning these sixteen types for calls to the two
    /// `UnityEngine.Time` getters rather than by naming methods, because three
    /// of the twenty live in compiler-generated `InitializeStates` closures.
    /// The scan cannot use the byte-level token prefilter that
    /// <see cref="DeterministicStateDwellClockPatch"/> uses: `UnityEngine.Time`
    /// lives in another assembly, so what appears in these bodies is a MemberRef
    /// token of the *calling* module and not the getter's own. Restricting the
    /// candidate set to sixteen named types is what makes full IL decoding cheap
    /// enough to do at install instead.
    /// </remarks>
    internal static class DeterministicCritterWallClockPatch
    {
        /// <summary>
        /// The sixteen game types whose wall-clock gates this rewrites.
        /// </summary>
        /// <remarks>
        /// Named rather than discovered. A sweep for "every `Time.time` in the
        /// assembly" would take the renderer, the audio system and the whole UI
        /// with it; these types were each read and confirmed to compare a stored
        /// instant against a live one on a path that reaches a chore or a cell.
        /// </remarks>
        private static readonly Type[] GatedStateMachines =
        {
            typeof(BeehiveCalorieMonitor),
            typeof(CallAdultMonitor),
            typeof(ClimbableTreeMonitor),
            typeof(CreatureCalorieMonitor),
            typeof(CritterEmoteMonitor),
            typeof(CritterEmoteStates),
            typeof(PoopStates),
            typeof(SeedPlantingMonitor),
            typeof(CreatureSimTemperatureTransfer),
            typeof(RunningWeightedAverage),
            typeof(SolidConduitFlow),
            typeof(MaskStation),
            typeof(SlipperyMonitor),
            typeof(ScaldingMonitor),
            typeof(Overheatable),
            typeof(MinimumOperatingTemperature)
        };

        /// <summary>
        /// Reads across those sixteen types, and the methods holding them.
        /// </summary>
        /// <remarks>
        /// Thirty-five reads in thirty methods: one method --
        /// `CritterEmoteStates`'s enter closure -- writes the cooldown map on
        /// both arms of an if/else and so reads the clock twice. Thirty-two are
        /// `Time.time`; three are `Time.timeSinceLevelLoad`, and both map to the
        /// same canonical source because the only thing either is ever used for
        /// here is a difference against a value stamped from the same call.
        /// </remarks>
        internal const int ExpectedClockReadCount = 35;
        internal const int ExpectedClockReadMethodCount = 30;

        private static MethodInfo _time;
        private static MethodInfo _timeSinceLevelLoad;

        /// <summary>
        /// How many reads each target holds, keyed by its metadata token.
        /// </summary>
        /// <remarks>
        /// Filled by the scan and spent by the transpiler, so that each rewrite
        /// is checked against the number of reads that method actually had
        /// rather than against "at least one" -- which matters here because some
        /// methods hold more than one. Every target is in Assembly-CSharp, so a
        /// metadata token names it uniquely.
        /// </remarks>
        private static readonly Dictionary<int, int> ExpectedReadsPerTarget = new();

        internal static IEnumerable<MethodBase> TargetMethods()
        {
            ResolveGetters();
            ExpectedReadsPerTarget.Clear();
            var targets = new List<MethodBase>();
            int reads = 0;
            foreach (MethodBase method in CandidateMethods())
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
                int found = instructions.Count(IsClockRead);
                if (found == 0) continue;
                RequireNonGenericShape(method);
                reads += found;
                ExpectedReadsPerTarget[method.MetadataToken] = found;
                targets.Add(method);
            }
            if (reads != ExpectedClockReadCount
                || targets.Count != ExpectedClockReadMethodCount)
                throw new InvalidOperationException(
                    "Native critter wall-clock catalog drifted: reads="
                    + reads + "/" + ExpectedClockReadCount
                    + ", methods=" + targets.Count + "/"
                    + ExpectedClockReadMethodCount + ".");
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
            return targets;
        }

        private static void ResolveGetters()
        {
            MethodInfo time = Getter(nameof(Time.time));
            MethodInfo sinceLevelLoad = Getter(nameof(Time.timeSinceLevelLoad));
            if ((_time != null && !Equals(_time, time))
                || (_timeSinceLevelLoad != null
                    && !Equals(_timeSinceLevelLoad, sinceLevelLoad)))
                throw new InvalidOperationException(
                    "Native Time clock targets changed after bootstrap binding.");
            _time = time;
            _timeSinceLevelLoad = sinceLevelLoad;
        }

        private static MethodInfo Getter(string propertyName)
            => AccessTools.PropertyGetter(typeof(Time), propertyName)
                ?? throw new MissingMethodException(
                    "Native UnityEngine.Time." + propertyName + " is unavailable.");

        private static bool IsClockRead(CodeInstruction instruction)
            => instruction.Calls(_time) || instruction.Calls(_timeSinceLevelLoad);

        private static void RequireNonGenericShape(MethodBase method)
        {
            if (method.IsGenericMethod || method.ContainsGenericParameters
                || method.DeclaringType is { IsGenericType: true })
                throw new InvalidOperationException(
                    "Native critter wall-clock gate has an unpatchable generic shape: "
                    + method.DeclaringType?.FullName + "::" + method.Name + ".");
        }

        /// <summary>
        /// Every method declared by the eight types or by anything nested in
        /// them, closures included.
        /// </summary>
        private static IEnumerable<MethodBase> CandidateMethods()
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            foreach (Type root in GatedStateMachines)
            foreach (Type type in WithNested(root))
            foreach (MethodBase method in type.GetMethods(flags).Cast<MethodBase>()
                .Concat(type.GetConstructors(flags)))
            {
                if (method.IsAbstract || method.ContainsGenericParameters)
                    continue;
                bool hasBody;
                try
                {
                    hasBody = method.GetMethodBody() != null;
                }
                catch
                {
                    continue;
                }
                if (hasBody) yield return method;
            }
        }

        private static IEnumerable<Type> WithNested(Type type)
        {
            yield return type;
            foreach (Type nested in type.GetNestedTypes(
                         BindingFlags.Public | BindingFlags.NonPublic))
            foreach (Type inner in WithNested(nested))
                yield return inner;
        }

        internal static IEnumerable<CodeInstruction> Transpiler(
            IEnumerable<CodeInstruction> instructions,
            MethodBase __originalMethod)
        {
            if (_time == null || _timeSinceLevelLoad == null)
                throw new InvalidOperationException(
                    "Native Time clock targets were not bound by bootstrap.");
            MethodInfo replacement = AccessTools.PropertyGetter(
                typeof(CanonicalWallClock),
                nameof(CanonicalWallClock.Now));
            int replacements = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (!IsClockRead(instruction))
                {
                    yield return instruction;
                    continue;
                }
                replacements++;
                // Both originals are static float properties taking nothing, so
                // the substitute is the same shape and the stack is untouched
                // either side of it.
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
            if (!ExpectedReadsPerTarget.TryGetValue(
                    __originalMethod?.MetadataToken ?? 0, out int expected)
                || replacements != expected)
                throw new InvalidOperationException(
                    "Expected " + expected + " native wall-clock read(s) in "
                    + __originalMethod?.DeclaringType?.FullName + "::"
                    + __originalMethod?.Name + ", rewrote " + replacements + ".");
        }
    }
}
