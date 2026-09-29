using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>
    /// Rewrites every read of `StateMachine.Instance.timeinstate` in the game
    /// assembly to the canonical dwell time, and stamps the entry the
    /// replacement measures from.
    /// </summary>
    /// <remarks>
    /// One `MethodInfo` covers the whole surface, and that is what makes this
    /// step small enough to be worth doing. All 23 reads in Assembly-CSharp
    /// call the *non-generic* `StateMachine.Instance::get_timeinstate` -- the
    /// abstract declaration on the outer class -- and none of them names the
    /// `StateMachine&lt;,,,&gt;.GenericInstance` override that implements it.
    /// Verified against the installed assembly with Cecil before this was
    /// written, and pinned by the regression suite so it cannot quietly stop
    /// being true.
    ///
    /// Rewriting the call sites is also the only shape available. The
    /// implementation is on a generic declaring type, which Mono refuses to let
    /// us patch safely, and the abstract declaration has no body for Harmony to
    /// rewrite. The 23 callers are all non-generic methods on non-generic
    /// declaring types -- six of them compiler-generated `InitializeStates`
    /// lambdas, which is precisely why they are found by scanning for the
    /// callee rather than named in source: `&lt;InitializeStates&gt;b__15_3` is
    /// not a name any human should be maintaining.
    ///
    /// The scan below is a deliberate copy of the one in
    /// <see cref="DeterministicNativeSpawnOrePatch"/>, not a shared helper.
    /// That patch hard-asserts its own call and target counts, and a shared
    /// edit made for this one would move those numbers silently -- the counts
    /// are the only thing standing between a game update and a substitution
    /// that rewrites the wrong instruction.
    /// </remarks>
    internal static class DeterministicStateDwellClockPatch
    {
        /// <summary>
        /// Reads of `timeinstate` in Assembly-CSharp, and the methods holding
        /// them.
        /// </summary>
        /// <remarks>
        /// Equal on purpose: every one of the 23 callers reads it exactly once.
        /// Keeping both numbers rather than one means a game update that merges
        /// two callers, or splits one, fails the install instead of passing a
        /// coincidence.
        /// </remarks>
        internal const int ExpectedTimeInStateCallCount = 23;
        internal const int ExpectedTimeInStateTargetMethodCount = 23;

        private static MethodInfo _timeInStateGetter;

        /// <summary>
        /// How many reads each target holds, keyed by its metadata token.
        /// </summary>
        /// <remarks>
        /// Filled by the scan and spent by the transpiler, so that each rewrite
        /// is checked against the number of reads that method actually had
        /// rather than against "at least one". Every target is in
        /// Assembly-CSharp, so a metadata token names it uniquely.
        /// </remarks>
        private static readonly Dictionary<int, int> ExpectedReadsPerTarget = new();

        internal static IEnumerable<MethodBase> TargetMethods()
        {
            MethodInfo getter = ResolveGetter();
            ExpectedReadsPerTarget.Clear();
            var targets = new List<MethodBase>();
            int calls = 0;
            foreach (MethodBase method in CandidateMethods(getter))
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
                int reads = instructions.Count(
                    instruction => instruction.Calls(getter));
                if (reads == 0) continue;
                RequireNonGenericShape(method);
                calls += reads;
                ExpectedReadsPerTarget[method.MetadataToken] = reads;
                targets.Add(method);
            }
            if (calls != ExpectedTimeInStateCallCount
                || targets.Count != ExpectedTimeInStateTargetMethodCount)
                throw new InvalidOperationException(
                    "Native timeinstate catalog drifted: calls="
                    + calls + "/" + ExpectedTimeInStateCallCount
                    + ", methods=" + targets.Count + "/"
                    + ExpectedTimeInStateTargetMethodCount + ".");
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

        /// <summary>
        /// The abstract declaration on the non-generic outer class.
        /// </summary>
        /// <remarks>
        /// Never patched -- it has no body -- and deliberately absent from
        /// <see cref="NativeHarmonyTargetCatalog"/> for that reason: every
        /// catalog target is swept for patchability, and an abstract one would
        /// fail that sweep. It is resolved here as a scan key only, the way the
        /// animation clock resolves the `UnityEngine.Time` getters it rewrites.
        /// </remarks>
        private static MethodInfo ResolveGetter()
        {
            MethodInfo getter = AccessTools.PropertyGetter(
                    typeof(StateMachine.Instance),
                    nameof(StateMachine.Instance.timeinstate))
                ?? throw new MissingMethodException(
                    "Native StateMachine.Instance.timeinstate is unavailable.");
            if (_timeInStateGetter != null && !Equals(_timeInStateGetter, getter))
                throw new InvalidOperationException(
                    "Native timeinstate target changed after bootstrap binding.");
            _timeInStateGetter = getter;
            return getter;
        }

        /// <summary>
        /// Refuses the two shapes Mono cannot give a private code body to.
        /// </summary>
        /// <remarks>
        /// Named here as well as counted, so that a game update introducing a
        /// generic reader stops the install with the reason rather than with a
        /// count that is one too high.
        /// </remarks>
        private static void RequireNonGenericShape(MethodBase method)
        {
            if (method.IsGenericMethod || method.ContainsGenericParameters
                || method.DeclaringType is { IsGenericType: true })
                throw new InvalidOperationException(
                    "Native timeinstate reader has an unpatchable generic shape: "
                    + method.DeclaringType?.FullName + "::" + method.Name + ".");
        }

        /// <summary>
        /// Every method in the game assembly whose IL mentions the getter's
        /// token.
        /// </summary>
        /// <remarks>
        /// A byte scan first because decoding 40,000 method bodies through
        /// Harmony costs seconds and this runs during mod install. The token
        /// test is exact rather than heuristic only because callee and callers
        /// share one assembly, so the operand in the caller's IL is the
        /// getter's own MethodDef token and not a MemberRef into another
        /// module.
        /// </remarks>
        private static IEnumerable<MethodBase> CandidateMethods(MethodInfo getter)
        {
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.Static
                | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            int token = getter.MetadataToken;
            foreach (Type type in typeof(StateMachine).Assembly.GetTypes())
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
            MethodInfo getter = _timeInStateGetter
                ?? throw new InvalidOperationException(
                    "Native timeinstate target was not bound by bootstrap.");
            MethodInfo replacement = AccessTools.Method(
                typeof(CanonicalStateDwell),
                nameof(CanonicalStateDwell.TimeInState),
                new[] { typeof(StateMachine.Instance) });
            int replacements = 0;
            foreach (CodeInstruction instruction in instructions)
            {
                if (!instruction.Calls(getter))
                {
                    yield return instruction;
                    continue;
                }
                replacements++;
                // The instance the original was about to ask is already the
                // receiver on the stack and the getter returns a float, so the
                // substitute is the same shape: one reference in, one float
                // out, nothing either side of it disturbed.
                var call = new CodeInstruction(OpCodes.Call, replacement);
                call.labels.AddRange(instruction.labels);
                call.blocks.AddRange(instruction.blocks);
                yield return call;
            }
            if (!ExpectedReadsPerTarget.TryGetValue(
                    __originalMethod?.MetadataToken ?? 0, out int expected)
                || replacements != expected)
                throw new InvalidOperationException(
                    "Expected " + expected + " native timeinstate read(s) in "
                    + __originalMethod?.DeclaringType?.FullName + "::"
                    + __originalMethod?.Name + ", rewrote " + replacements + ".");
        }

        /// <summary>
        /// Stamps the canonical instant a state was entered.
        /// </summary>
        /// <remarks>
        /// `GenericInstance.PushState` reaches this through `PushTransitions`
        /// once per transition of the state being entered, immediately before
        /// it writes `stateEnterTime`. Several transitions on one state stamp
        /// the same canonical instant, so the repetition is free; a state with
        /// no base-registering transition stamps nothing, which
        /// <see cref="CanonicalStateDwell.TimeInState"/> covers by comparing
        /// the adopted state against `GetCurrentState()` at the next read.
        ///
        /// That second case is not rare. Only tag and event transitions reach
        /// this body, and the `.Transition(...)` builder every state machine is
        /// written with registers no transition at all -- see the remarks on
        /// <see cref="CanonicalStateDwell"/>. Which states in a live colony are
        /// stamped here and which fall back is a measurement, and the census
        /// row carries the two counts per navigator so that it is one.
        ///
        /// The parameter is named to match the game's own, because Harmony
        /// binds a patch's arguments by name and the catalog pins that name for
        /// exactly this reason.
        /// </remarks>
        internal static void EntryStampPostfix(StateMachine.Instance smi)
            => CanonicalStateDwell.Enter(smi);
    }
}
