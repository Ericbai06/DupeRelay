using System.Runtime.CompilerServices;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// How a dwell record's current stamp was taken.
    /// </summary>
    /// <remarks>
    /// The two are not equally trustworthy across a join point, which is the
    /// whole reason this is recorded rather than assumed.
    ///
    /// <see cref="Entry"/> is stamped from the Register postfix at the instant
    /// the state is entered, so two peers that entered the same state at the
    /// same canonical tick hold the same number by construction, and their
    /// dwell must agree exactly. <see cref="Lazy"/> is stamped whenever
    /// something first asked -- and nothing makes two peers ask at the same
    /// canonical instant, so those records can differ by up to one bucket
    /// period without anything being wrong with the clock substitution.
    ///
    /// The residual dwell difference after a join point is either concentrated
    /// in the lazy population or it is not, and that is a measurement rather
    /// than a deduction: a paired sample carrying both counts per navigator
    /// answers it, and answers it against the entities it names.
    /// </remarks>
    internal enum CanonicalDwellStamp
    {
        /// <summary>
        /// There is no record for this instance, or its recorded state is
        /// stale -- the two cases the game's own next read answers with 0.
        /// </summary>
        None,

        /// <summary>
        /// Written at state entry, by the postfix on
        /// `StateMachine.BaseTransition.Register`.
        /// </summary>
        Entry,

        /// <summary>
        /// Written by a read rather than by an entry: the record was created on
        /// first read, or the fallback noticed a state it had not seen entered
        /// and restamped, or a stamp taken while there was no clock was
        /// replaced.
        /// </summary>
        Lazy,
    }

    /// <summary>
    /// How long a state machine instance has been in its current state,
    /// measured on the canonical clock instead of on this process's uptime.
    /// </summary>
    /// <remarks>
    /// The game's own answer is
    /// `StateMachine&lt;,,,&gt;.GenericInstance.timeinstate => Time.time -
    /// stateEnterTime`, and `stateEnterTime = Time.time` is written by
    /// `PushState`. Both halves are this process's uptime since level load, so
    /// two peers that spent different amounts of real time getting to the same
    /// canonical tick -- a host that simulated into the colony and a joiner
    /// that loaded it thirteen seconds later -- read different dwell times for
    /// the same critter in the same state. Every `timeinstate` threshold in the
    /// game is therefore crossed on one peer before the other.
    ///
    /// Neither half can be rewritten where it lives. `timeinstate` is abstract
    /// on the non-generic `StateMachine.Instance` and implemented on
    /// `StateMachine&lt;,,,&gt;.GenericInstance`; `stateEnterTime` is a private
    /// field of that same generic type and `PushState` a private method on it.
    /// Mono shares one native code body across every reference-type
    /// instantiation of a generic type, so patching any of them patches all of
    /// them with the wrong argument types -- which was tried, and left the host
    /// in HostLoading for ever. So the value is recomputed here instead, from
    /// two seams that are both non-generic.
    ///
    /// The entry stamp comes from a postfix on
    /// `StateMachine.BaseTransition.Register(StateMachine.Instance)`, which
    /// `GenericInstance.PushState` calls through `PushTransitions` for every
    /// transition of the state being entered, immediately before it writes
    /// `stateEnterTime`. Two things about that seam are worth stating because
    /// they are not obvious:
    ///
    /// - `stateEnterTime` itself is useless as a change detector, and this was
    ///   the first design that had to be abandoned. `Time.time` is constant for
    ///   an entire Unity frame, and ONI runs several simulation sub-steps per
    ///   rendered frame, so an instance that enters two states inside one frame
    ///   stamps the identical raw value twice and "it changed" never fires.
    /// - `Register` is virtual, and `GameStateMachine.TagTransitionData` and
    ///   `GameStateMachine.EventTransitionData` call `base.Register(val)`, so
    ///   the postfix on the base body covers `.TagTransition` and
    ///   `.EventTransition`. It does not cover
    ///   `StateMachine&lt;,,,&gt;.Parameter&lt;T&gt;.Transition.Register`,
    ///   which does not call base and sits on a generic declaring type.
    ///
    /// Nor does it cover `.Transition`, and that one is worth stating plainly
    /// because the note here used to claim otherwise. Read out of the installed
    /// assembly: exactly three methods ever write into `BaseState.transitions`
    /// -- `GameStateMachine.State`'s `ParamTransition`, `TagTransition` and
    /// `EventTransition` -- and `StateMachine&lt;,,,&gt;.Transition` is
    /// constructed nowhere in the game at all. `GameStateMachine.State`'s
    /// `.Transition(...)` builder is not a transition registration: it adds an
    /// enter action and a per-update poll that calls `smi.GoTo(state)`. A state
    /// reached that way registers nothing on entry and takes no stamp.
    ///
    /// So <see cref="TimeInState"/> carries a lazy fallback, and it is reached
    /// by more than the design note assumed: a state takes an entry stamp only
    /// if it carries at least one tag or event transition. A state whose only
    /// transitions are parameter transitions takes none, a state built only
    /// with `.Transition(...)` conditions takes none, and a leaf state with no
    /// transitions takes none -- `PushTransitions` returns immediately on a
    /// null list.
    ///
    /// The fallback notices at the next read, by comparing the state the record
    /// was adopted against with `GetCurrentState()`, and restamps. What that
    /// costs is precision, not determinism *if* both peers read at the same
    /// canonical instant: dwell for such a state is measured from the first
    /// read after entry rather than from entry, so it runs up to one bucket
    /// period short -- at most a second for a SIM_1000ms updater. Where the
    /// reads are dispatched from the canonical bucket axis the two peers pay
    /// the identical amount and still agree with each other, on a slightly late
    /// number. Where they are not, they do not, and this is the population that
    /// can differ across a join point with nothing wrong with the clock.
    ///
    /// Which of those two it is, is measured rather than argued:
    /// <see cref="CanonicalDwellStamp"/> travels with every stamp and
    /// <see cref="Observe"/> hands it back, so a paired sample can say whether
    /// the entities whose dwell differs are exactly the lazily-stamped ones.
    /// The `Register` seam exists to keep that population small; the marker
    /// exists to say how small, and whether it is the one that matters.
    ///
    /// Records are held in a <see cref="ConditionalWeakTable{TKey,TValue}"/>
    /// keyed weakly on the instance, so there is nothing to reset between
    /// sessions and nothing to leak: a record dies with the state machine
    /// instance it describes. That is deliberate -- a process-wide table with a
    /// Reset nobody calls is the failure this codebase has already paid for
    /// more than once.
    /// </remarks>
    internal static class CanonicalStateDwell
    {
        private sealed class Record
        {
            /// <summary>
            /// The canonical instant the current state was entered, or
            /// <see cref="CanonicalWallClock.Unavailable"/>.
            /// </summary>
            internal float EnteredAt;

            /// <summary>
            /// The state <see cref="EnteredAt"/> belongs to.
            /// </summary>
            internal StateMachine.BaseState State;

            /// <summary>
            /// Set by the entry stamp, cleared by the next read.
            /// </summary>
            /// <remarks>
            /// `PushTransitions` runs before `stateStack[stackSize++] = state`,
            /// so at stamp time `GetCurrentState()` still answers with the
            /// state being left. The record therefore carries the instant
            /// immediately and adopts the state at the first read, which is the
            /// first moment the stack actually names it.
            /// </remarks>
            internal bool AwaitingState;

            /// <summary>
            /// How <see cref="EnteredAt"/> was taken.
            /// </summary>
            /// <remarks>
            /// Travels with the stamp and is rewritten every time the stamp is,
            /// so it describes the value actually held rather than how this
            /// record was first created. Adopting the state after an entry
            /// stamp is not a restamp and does not touch it.
            /// </remarks>
            internal CanonicalDwellStamp Stamp;
        }

        private static readonly ConditionalWeakTable<StateMachine.Instance, Record>
            Records = new();

        private static readonly ConditionalWeakTable<StateMachine.Instance, Record>
            .CreateValueCallback Create = Adopt;

        /// <summary>
        /// Records that this instance has just entered a state.
        /// </summary>
        internal static void Enter(StateMachine.Instance smi)
        {
            if (smi == null) return;
            Record record = Records.GetValue(smi, Create);
            record.EnteredAt = CanonicalWallClock.Now;
            record.AwaitingState = true;
            record.Stamp = CanonicalDwellStamp.Entry;
        }

        /// <summary>
        /// The canonical replacement for `StateMachine.Instance.timeinstate`.
        /// </summary>
        internal static float TimeInState(StateMachine.Instance smi)
        {
            if (smi == null) return 0f;
            float now = CanonicalWallClock.Now;
            Record record = Records.GetValue(smi, Create);
            StateMachine.BaseState current = smi.GetCurrentState();
            if (record.AwaitingState)
            {
                record.State = current;
                record.AwaitingState = false;
            }
            else if (!ReferenceEquals(record.State, current))
            {
                // The lazy fallback. Reached only for a state entered without
                // any base Register call -- see the remarks on the type.
                record.State = current;
                record.EnteredAt = now;
                record.Stamp = CanonicalDwellStamp.Lazy;
            }
            if (CanonicalWallClock.IsReading(record.EnteredAt)
                && CanonicalWallClock.IsReading(now))
                return now - record.EnteredAt;
            // One of the two ends was taken while there was no clock, so their
            // difference is not a duration. Restamp and start the state's dwell
            // from here rather than hand an authored threshold an infinity it
            // was never written to survive -- an entity stamped during a world
            // load would otherwise read as having been in its state for ever
            // and satisfy every gate at once.
            record.EnteredAt = now;
            record.Stamp = CanonicalDwellStamp.Lazy;
            return 0f;
        }

        /// <summary>
        /// The same number, read without changing it.
        /// </summary>
        /// <remarks>
        /// For diagnostics, and separate from <see cref="TimeInState"/> because
        /// that one is not a pure function: it creates the record on first
        /// read, adopts the state on the read after an entry stamp, and
        /// restamps when the lazy fallback notices a state it has not seen. A
        /// probe calling it would do those things *earlier than the game
        /// otherwise would*, so an instance in the fallback case would start its
        /// dwell at the sampling seal instead of at the game's next read -- and
        /// only on the peer that happened to have sampling armed. Measuring the
        /// colony would then change it, which is the one thing a divergence
        /// probe must not do.
        ///
        /// Zero is the honest answer for an instance with no record and for one
        /// whose recorded state is stale, because zero is what the game's own
        /// next read will produce for both.
        ///
        /// The stamp comes back with the value on the same lookup rather than
        /// through a second entry point. This is read from inside the canonical
        /// tick's critical path, once per state machine instance of every
        /// navigator, and a separate accessor would double the table lookups
        /// for a marker that is one field of the record already in hand.
        /// </remarks>
        internal static float Observe(
            StateMachine.Instance smi, out CanonicalDwellStamp stamp)
        {
            stamp = CanonicalDwellStamp.None;
            if (smi == null || !Records.TryGetValue(smi, out Record record))
                return 0f;
            if (!record.AwaitingState
                && !ReferenceEquals(record.State, smi.GetCurrentState()))
            {
                // Stale: the game's next read will restamp this one lazily and
                // read 0 from it. Reported as Lazy rather than as None because
                // that pending restamp is exactly the population this marker
                // exists to count, and reporting it as "no record" would hide
                // it inside the difference between the machine count and the
                // two stamp counts.
                stamp = CanonicalDwellStamp.Lazy;
                return 0f;
            }
            stamp = record.Stamp;
            float now = CanonicalWallClock.Now;
            return CanonicalWallClock.IsReading(record.EnteredAt)
                && CanonicalWallClock.IsReading(now)
                ? now - record.EnteredAt
                : 0f;
        }

        private static Record Adopt(StateMachine.Instance smi)
            => new()
            {
                EnteredAt = CanonicalWallClock.Now,
                State = smi.GetCurrentState(),
                AwaitingState = false,
                // Created by a read, not by an entry. This is the population
                // whose dwell two peers have no reason to agree on: a state
                // entered through a transition kind the Register postfix cannot
                // reach -- a `Parameter<T>.Transition`, on a generic declaring
                // type -- or a state with no transitions at all, is first
                // stamped whenever something first asked.
                Stamp = CanonicalDwellStamp.Lazy
            };
    }
}
