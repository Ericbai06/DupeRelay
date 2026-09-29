using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// The state UnityEngine.Random was left in at the close of each seeded
    /// window inside one canonical tick, as one seal entry per window.
    /// </summary>
    /// <remarks>
    /// The formal state hash includes the physical grid readback, native step
    /// and cursor state, and the other registered contributors. It does not
    /// capture every component or pending native input. These observations
    /// help locate random-consumption differences before they reach the grid;
    /// matching random states do not prove all simulation inputs agree.
    ///
    /// One entry per window rather than one per tick, because a whole-tick
    /// digest says only "some draw differed somewhere in 200ms". A canonical
    /// tick reseeds at 13 points -- once for the native frame, in
    /// SimEveryTickPrefix, and once per sub-step of
    /// StateMachineUpdater.AdvanceOneSimSubTick, of which Game.SimEveryTick
    /// runs 11 or 12 for a 0.2s step (`simDt -= 1f/60f` in a do-while, and
    /// 12 * (1f/60f) is a hair over 0.2f in float, so the twelfth iteration
    /// depends on residue carried between ticks). Thirteen slots is that
    /// maximum.
    ///
    /// Because every window begins with its own InitState, a window's closing
    /// state depends only on the draws made *inside* that window. Divergence
    /// therefore does not propagate down the column: the set of entries that
    /// disagree names precisely the windows whose draw sequences differed,
    /// rather than the first one plus everything after it.
    ///
    /// Windows are closed at the instant the next one is seeded, not at the
    /// postfix of the sub-step that opened them. That is deliberate:
    /// Game.SimEveryTick calls UnsafeSim200ms *between* two sub-steps -- in the
    /// loop iteration where `simSubTick % 12 == 0`, before that iteration's
    /// AdvanceOneSimSubTick -- and that call drains the Sim's dig, ore, FX and
    /// falling-water callbacks, which draw. Closing on the next seed keeps
    /// those draws inside an observed window instead of in the gap between two.
    /// Every draw made anywhere inside a canonical tick therefore belongs to
    /// exactly one entry.
    ///
    /// Report-only, in the seal's observation channel rather than in its
    /// combined digest. See <c>ObservationContributors</c> on
    /// <see cref="NativeCanonicalSimulationStatePort"/> for why that channel
    /// exists; the reason it is the right one here is that a client whose
    /// combined digest does not match the authority's fails the tick with
    /// ClientFailureCode.StateHashMismatch and the session ends. Known
    /// presentation draws, including Game's deferred FX spawner, are bracketed
    /// by the installed patches. These window states remain diagnostic until
    /// the complete stream has been validated for use as a synchronization
    /// verdict; adding a presentation patch alone does not establish that.
    /// </remarks>
    internal static class CanonicalRandomWindowObservation
    {
        /// <summary>
        /// Windows per canonical tick: one native frame plus at most twelve sim
        /// sub-steps.
        /// </summary>
        internal const int MaxWindowsPerTick = 13;

        private static readonly UnityEngine.Random.State[] Windows =
            new UnityEngine.Random.State[MaxWindowsPerTick];

        /// <summary>
        /// Countable draws taken inside each window, in the same slot order.
        /// </summary>
        /// <remarks>
        /// Sealed as one entry over the whole vector rather than as thirteen
        /// more entries beside `rng/NN`, and the reason is arithmetic rather
        /// than taste. A seal measured 548 bytes with one observation, the ring
        /// holds 1024 of them and the control CLI refuses a response above
        /// 1 MiB: the thirteen window states already spend 260 bytes per seal
        /// and leave 96 for everything after them, where thirteen more entries
        /// would cost 247. See
        /// CanonicalPresentationDrawBracketRegressionTests, which computes the
        /// projected full-ring response from the declared constants and fails
        /// before a two-machine capture would.
        ///
        /// The vector is still per-window, so nothing about the measurement is
        /// aggregated -- only its rendering is. A `rnc` digest that differs
        /// says some window's countable draw count differed; the `rng/NN`
        /// entries that differ alongside it say which windows are candidates.
        /// </remarks>
        private static readonly int[] Counts = new int[MaxWindowsPerTick];
        private static int _count;

        /// <summary>
        /// Drops the previous tick's windows. Called once per canonical native
        /// tick, from the same point that seeds the tick's own draws.
        /// </summary>
        internal static void BeginTick() => _count = 0;

        /// <summary>
        /// Records the state the window just ending was left in.
        /// </summary>
        /// <remarks>
        /// Silently drops anything past the thirteenth rather than growing.
        /// A fourteenth window would mean Game.SimEveryTick ran thirteen
        /// sub-steps for one 0.2s step, which the float arithmetic above cannot
        /// produce; if it ever did, a saturated count is visible as a tick
        /// whose entry list stops at 12 while its neighbours do not.
        /// </remarks>
        internal static void CloseWindow()
        {
            // Taken before the saturation test, never after it: the counter is
            // process-wide and a window dropped for being past the maximum must
            // not hand its draws to the next one.
            int drawn = CanonicalDrawCount.Take();
            if (_count >= MaxWindowsPerTick) return;
            Counts[_count] = drawn;
            Windows[_count++] = UnityEngine.Random.state;
        }

        /// <summary>
        /// Drops the buffer on a world spawn, beside the other canonical
        /// per-world resets.
        /// </summary>
        /// <remarks>
        /// Without it, a generation's pre-execution seal -- taken before that
        /// generation's first tick runs, and so before any BeginTick -- would
        /// carry whatever the previous world left behind. With it, that one
        /// seal per generation carries no windows at all, which is the true
        /// statement.
        /// </remarks>
        internal static void Reset() => _count = 0;

        /// <summary>
        /// One observation contributor per window slot, in slot order.
        /// </summary>
        /// <remarks>
        /// Built once and reused: the collector holds them for the life of a
        /// generation and calls each one per seal.
        /// </remarks>
        internal static IReadOnlyList<IReadOnlyStateHashContributor> Contributors
        {
            get;
        } = BuildContributors();

        private static IReadOnlyStateHashContributor[] BuildContributors()
        {
            var contributors =
                new IReadOnlyStateHashContributor[MaxWindowsPerTick + 1];
            for (int slot = 0; slot < MaxWindowsPerTick; slot++)
                contributors[slot] = new WindowContributor(slot);
            contributors[MaxWindowsPerTick] = new CountVectorContributor();
            return contributors;
        }

        /// <summary>
        /// The 16 bytes behind UnityEngine.Random.State.
        /// </summary>
        /// <remarks>
        /// Marshalled rather than reflected: State's four ints are private and
        /// carry [SerializeField], and it is a blittable struct, so
        /// StructureToPtr is the one read that does not depend on their names.
        /// Done here, at seal time, and not at CloseWindow: the struct copy on
        /// the sub-step path is free, and the interop and the 16-byte
        /// allocation land once per window per tick in the state-hash phase,
        /// which RuntimeTelemetry already attributes per contributor.
        /// </remarks>
        private static byte[] Encode(UnityEngine.Random.State state)
        {
            int size = Marshal.SizeOf<UnityEngine.Random.State>();
            var bytes = new byte[size];
            IntPtr buffer = Marshal.AllocHGlobal(size);
            try
            {
                Marshal.StructureToPtr(state, buffer, false);
                Marshal.Copy(buffer, bytes, 0, size);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
            return bytes;
        }

        private sealed class WindowContributor : IReadOnlyStateHashContributor
        {
            private readonly int _slot;

            /// <summary>
            /// Deliberately terse, and the reason is arithmetic rather than
            /// taste. The seal ring holds 1024 seals and the agent-control
            /// response is refused above 1 MiB; a captured host/client pair
            /// measured 548 bytes per seal, so the full ring already spends
            /// 0.54 MiB. Thirteen more entries per seal is the largest single
            /// addition this channel has taken, and every character of the id
            /// costs 13 KiB across the ring. See
            /// CanonicalPresentationDrawBracketRegressionTests, which computes
            /// the projected full-ring response from these counts and fails
            /// before a live capture would.
            /// </summary>
            public string ContributorId { get; }

            internal WindowContributor(int slot)
            {
                _slot = slot;
                ContributorId = "rng/"
                    + slot.ToString("00", CultureInfo.InvariantCulture);
            }

            /// <summary>
            /// Null for a window this tick did not reach, which the collector
            /// skips rather than sealing an empty entry.
            /// </summary>
            public ImmutablePayload CaptureCanonicalState()
                => _slot >= _count
                    ? null
                    : new ImmutablePayload(Encode(Windows[_slot]));
        }

        /// <summary>
        /// The whole tick's per-window countable draw counts, as one entry.
        /// </summary>
        /// <remarks>
        /// Three characters of id, because every character costs 1 KiB across
        /// the seal ring and this channel had 96 bytes per seal left in it.
        ///
        /// The window count leads the payload rather than being implied by its
        /// length, so a tick that ran a different *number* of sub-steps is a
        /// difference in this entry too and not only in which `rng/NN` slots
        /// are present.
        /// </remarks>
        private sealed class CountVectorContributor : IReadOnlyStateHashContributor
        {
            public string ContributorId => "rnc";

            /// <summary>
            /// Null before this generation's first tick has run, matching the
            /// window entries: a seal with no windows has no draw counts
            /// either, and an empty vector would be a different claim.
            /// </summary>
            public ImmutablePayload CaptureCanonicalState()
            {
                if (_count == 0) return null;
                var bytes = new byte[1 + _count * 4];
                bytes[0] = (byte)_count;
                for (int slot = 0; slot < _count; slot++)
                {
                    int drawn = Counts[slot];
                    bytes[1 + slot * 4] = (byte)drawn;
                    bytes[2 + slot * 4] = (byte)(drawn >> 8);
                    bytes[3 + slot * 4] = (byte)(drawn >> 16);
                    bytes[4 + slot * 4] = (byte)(drawn >> 24);
                }
                return new ImmutablePayload(bytes);
            }
        }
    }
}
