using System;

namespace ONI_Together.Multiplayer.GameBridge.Native.Harmony
{
    /// <summary>
    /// Makes the sub-tick an entity is updated on a function of its updater's
    /// name, rather than of how many updaters this process happened to register
    /// before it.
    /// </summary>
    /// <remarks>
    /// Two counters decide that sub-tick, and both count registrations in this
    /// process. <c>SimAndRenderScheduler.Entry.nextBucketIdx</c> picks which of
    /// a name's buckets a new entity joins, and
    /// <c>StateMachine.UpdateAction.nextBucketIdx</c> -- spent in
    /// <c>StateMachine&lt;,,,&gt;.GenericInstance.PushState</c> -- does the same
    /// for every state-machine instance that enters a state carrying an update
    /// action. A host that reached a colony by simulating into it and a joiner
    /// that loaded the same colony directly register in different orders, so the
    /// same entity lands on a different sub-tick on each peer. Measured inside
    /// one canonical seal: a <c>Rot</c> instance in slot 8 on the host and slot 6
    /// on the joiner, three <c>UpdateReachability</c> monitors one slot apart,
    /// and a crop plant likewise -- surfacing downstream as every
    /// DivergentBeetle's calorie total differing by exactly one update's worth,
    /// +23.25, with the client one update ahead.
    ///
    /// Neither counter can be patched. <c>Schedule&lt;T&gt;</c> is a generic
    /// method and <c>PushState</c> sits on a generic declaring type, and Mono
    /// shares one native code body across every reference-type instantiation of
    /// both; patching the first was tried and took the host's world spawn down
    /// with an InvalidCastException out of <c>Game.OnSpawn</c>.
    /// <see cref="Abi.NativeAbiTargetFact"/> refuses both shapes now.
    ///
    /// So the two counters are left alone and the value they read is replaced.
    /// Both spend their cursor modulo <c>value.buckets.Length</c>, and both size
    /// that array from <c>StateMachineUpdater.GetFrameCount</c> -- its only two
    /// callers in either game assembly, at SimAndRenderScheduler.cs:377 and
    /// GameStateMachine.cs:381. With one bucket per name the cursor is
    /// <c>(n + 1) % 1 == 0</c> for ever, in both counters at once, and every
    /// entity of a name shares one bucket.
    ///
    /// That alone would leave the one bucket wherever
    /// <c>BucketGroup.nextBucketFrame</c> -- a third registration counter -- put
    /// it, so the slot is chosen here instead, from a hash of the bucket's name.
    /// The name is already canonical: <c>SimAndRenderScheduler.MakeBucketId</c>
    /// builds it as "{updater type} {rate}" and
    /// <c>GameStateMachine.State.Update</c> as "{state machine}.{state}", both
    /// pure functions of the game's own types. FNV-1a is written out below
    /// rather than taken from <c>string.GetHashCode</c>, which .NET randomises
    /// per process and would have reproduced the defect with extra steps.
    ///
    /// The cost is that a name's whole population now updates on one sub-tick
    /// instead of being spread over 12, 60 or 240 of them. That is not
    /// recoverable while the entity-to-bucket choice stays inside the generic
    /// bodies: spreading a name across sub-ticks *is* the per-process cursor.
    /// Total work per second is unchanged and only the peak moves, once every
    /// S sub-ticks per name, and the name hash keeps different names off each
    /// other's slots. Only 23 call sites in the whole game pass
    /// <c>load_balance: true</c>, on 21 source lines, and two of those already
    /// resolved to a single frame (SIM_EVERY_TICK and RENDER_1000ms both have
    /// one sub-tick); the rest are SIM_33ms, SIM_200ms, SIM_1000ms and
    /// SIM_4000ms. RuntimeTelemetry's per-window `frames`, `slow` and `worst`
    /// are where that shows up if it matters.
    /// </remarks>
    internal static class CanonicalBucketAxis
    {
        /// <summary>
        /// One bucket per name, which is what makes both registration cursors
        /// constant without either generic body being touched.
        /// </summary>
        internal const int CanonicalFrameCount = 1;

        /// <summary>
        /// Replaces the bucket-array size both cursors are taken modulo.
        /// </summary>
        /// <remarks>
        /// Skips the original rather than adjusting it: the original's answer
        /// is the sub-tick count of a bucket group, and nothing in it survives.
        /// The group keeps its real sub-tick count -- <c>AdvanceOneSimSubTick</c>
        /// reads <c>subTickCount</c> directly, not this -- so SIM_1000ms is
        /// still dispatched once per 60 sub-ticks with dt 1.0s.
        /// </remarks>
        internal static bool FrameCountPrefix(ref int __result)
        {
            __result = CanonicalFrameCount;
            return false;
        }

        /// <summary>
        /// Points the group's placement cursor at this bucket's canonical slot
        /// and lets the original do the placement.
        /// </summary>
        /// <remarks>
        /// Setting the cursor rather than replacing the method keeps this off
        /// the group's private bucket lists: the original still writes
        /// <c>bucketFrames[nextBucketFrame].Add(bucket)</c> and
        /// <c>bucket.frame = nextBucketFrame</c>, so the list and the field a
        /// dispatch reads cannot disagree. It advances the cursor afterwards
        /// and that is left alone, because the next call overwrites it.
        ///
        /// A null bucket is handed straight to the original. It faults there
        /// today, and faulting here instead would move a world-load failure
        /// into a mod frame for no gain.
        /// </remarks>
        internal static void BucketSlotPrefix(
            StateMachineUpdater.BucketGroup __instance,
            StateMachineUpdater.BaseUpdateBucket bucket,
            ref int ___nextBucketFrame)
        {
            if (__instance == null || bucket == null) return;
            ___nextBucketFrame = SlotFor(bucket.name, __instance.subTickCount);
        }

        /// <summary>
        /// FNV-1a over the bucket name, modulo the group's sub-tick count.
        /// </summary>
        /// <remarks>
        /// Written out here on purpose. <c>string.GetHashCode</c> is seeded per
        /// process on .NET Core and has been on Mono builds too, which would
        /// make the slot exactly the kind of process-local quantity this repair
        /// exists to remove -- and it would look correct on one machine.
        /// </remarks>
        internal static int SlotFor(string name, int subTickCount)
        {
            if (subTickCount <= 1) return 0;
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                foreach (char character in name ?? string.Empty)
                {
                    hash ^= character;
                    hash *= 1099511628211UL;
                }
                return (int)(hash % (ulong)subTickCount);
            }
        }
    }
}
