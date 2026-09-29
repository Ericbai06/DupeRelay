using ONI_Together.Diagnostics;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>
    /// The per-entity number the three critter search-timer monitors offset
    /// their first deadline by, taken from the entity instead of from whatever
    /// state this process's UnityEngine.Random happened to be in.
    /// </summary>
    /// <remarks>
    /// `CallAdultMonitor.Instance`, `SeedPlantingMonitor.Instance` and
    /// `ClimbableTreeMonitor.Instance` each stamp a deadline from their own
    /// constructor body -- `RefreshCallTime` and `RefreshSearchTime` are called
    /// from the constructor, verified against the decompiled assembly -- and
    /// each takes one `UnityEngine.Random.value` to place that deadline inside
    /// an authored interval. Construction is reflective and happens at prefab
    /// init, not at spawn: `KPrefabID.OnPrefabInit` calls
    /// `GetComponent&lt;IStateMachineControllerHack&gt;()?.CreateSMIS()`, which
    /// reaches `StateMachine.BaseDef.CreateSMI` and
    /// `StateMachineManager.CreateSMIFromDef`.
    ///
    /// Only the number is replaced here, and only where the number was never
    /// canonical to begin with. The interval is the game's own: this is
    /// substituted by a transpiler at the single `Random.value` call site, so
    /// every operand around it -- `Mathf.Lerp(min, max, u)` for the two search
    /// monitors, `u * (max - min) + min` for the call-adult one -- is still the
    /// game's arithmetic on the game's own Def fields. The preserved ranges are
    /// therefore exactly the authored ones: [120 s, 240 s) for
    /// CallAdultMonitor, [60 s, 300 s) for SeedPlantingMonitor and
    /// [60 s, 120 s) for ClimbableTreeMonitor, each added to the canonical
    /// clock reading the wall-clock repair already substituted for `Time.time`.
    /// `Random.value` is uniform on [0, 1]; the replacement is uniform on
    /// [0, 1) at 2^-24 granularity, which moves the closed upper endpoint only.
    ///
    /// **Gated on <see cref="CanonicalSubStepWindow"/>, and the gate is the
    /// whole argument.** Inside a canonical sub-step the shared stream is
    /// already canonical -- it was reseeded from the tick's own coordinates at
    /// the top of that sub-step -- so a critter hatched during play draws a
    /// number both peers agree on, and taking that draw away in favour of an id
    /// hash would remove a draw from an already shared sequence. The loaded
    /// allocator is now restored by <see cref="CanonicalPrefabAllocator"/>;
    /// this method still keeps the game's normal draw during canonical work
    /// and uses the entity key only for initialization outside that work.
    ///
    /// Outside a canonical sub-step there is no such stream. The draw is then
    /// a function of this process's render history, which is what makes the
    /// two peers' deadlines differ permanently with nothing in the state hash
    /// to show it, and the entity's own serialized id is strictly better.
    ///
    /// The key is `KPrefabID.InstanceID`, the same one
    /// <see cref="CanonicalFallSpeedKey"/>, <see cref="CanonicalBrainOrder"/>
    /// and <see cref="CanonicalPathProbeScheduler"/> already use. Restored
    /// entities construct their monitors before this id is deserialized. In
    /// that window the offset is fixed per monitor, Fraction(0, salt), rather
    /// than borrowed from the process's random stream. Zero is a declared
    /// fallback input, not an entity identity. Animals initialized without an
    /// id share that monitor's initial offset; this gives up random staggering
    /// to make the initial timer canonical. The authored intervals remain.
    /// </remarks>
    internal static class CanonicalSearchTimerOffset
    {
        /// <summary>
        /// Per-monitor salts, so one entity's three timers are not the same
        /// number.
        /// </summary>
        /// <remarks>
        /// A critter can carry all three of these -- a pip has the seed and the
        /// tree monitors, and every baby has the call-adult one -- and an
        /// unsalted hash would put their first deadlines at the same fraction
        /// of three different intervals. Values are literals rather than an
        /// enum ordinal because the transpiler emits them as `ldc.i4` and a
        /// renumbering would silently move every critter's timers.
        /// </remarks>
        internal const int CallAdultSalt = 1;
        internal const int SeedPlantingSalt = 2;
        internal const int ClimbableTreeSalt = 3;

        private static int _unkeyedReports;

        internal static void Reset() => _unkeyedReports = 0;

        /// <summary>
        /// The unit interval the monitor scales its authored range by.
        /// </summary>
        /// <remarks>
        /// Public shape kept identical to `UnityEngine.Random.value`: a float
        /// with nothing else on the stack, so the transpiler adds only the two
        /// pushes it needs and leaves the surrounding expression alone.
        /// </remarks>
        internal static float UnitInterval(StateMachine.Instance smi, int salt)
        {
            // The seeded window's own number, deliberately. See the type
            // remark: inside a sub-step the shared stream is canonical and the
            // entity id is the less trustworthy of the two.
            if (CanonicalSubStepWindow.IsDriving) return Random.value;
            if (!TryReadInstanceId(smi, out int instanceId))
            {
                Report(smi, salt);
                return Fraction(0, salt);
            }
            return Fraction(instanceId, salt);
        }

        /// <summary>
        /// The stable key, or false when this entity has none yet.
        /// </summary>
        /// <remarks>
        /// The native invalid value is -1 and an unassigned field reads 0.
        /// Neither names an entity.
        ///
        /// Reading it costs a Unity object dereference that can throw rather
        /// than return null: the master is an `IStateMachineTarget`, so `==
        /// null` on it is a plain reference test and a destroyed
        /// KMonoBehaviour passes it, then throws MissingReferenceException from
        /// `.gameObject`. The GameObject that comes back is compared with
        /// Unity's own equality, which a destroyed object does answer.
        /// </remarks>
        private static bool TryReadInstanceId(
            StateMachine.Instance smi, out int instanceId)
        {
            instanceId = KPrefabID.InvalidInstanceID;
            if (smi == null) return false;
            GameObject master;
            try
            {
                master = smi.gameObject;
            }
            catch
            {
                return false;
            }
            if (master == null) return false;
            if (!master.TryGetComponent(out KPrefabID prefab)) return false;
            instanceId = prefab.InstanceID;
            return instanceId != KPrefabID.InvalidInstanceID && instanceId != 0;
        }

        /// <summary>
        /// A uniform value on [0, 1) from the entity id and the monitor salt.
        /// </summary>
        /// <remarks>
        /// FNV-1a over the salt and then the id, folded to 32 bits and taken 24
        /// bits wide. 24 bits because `1f / 16777216f` is exact in binary32 and
        /// every numerator below 2^24 is too, so the quotient is exact and both
        /// peers compute the same bits from the same id without depending on
        /// anything about the floating-point environment.
        ///
        /// The same mix as the canonical sub-step seed in
        /// NativeHarmonyBootstrap, written out again rather than shared: that
        /// one is a private detail of how a tick seeds itself and this one is a
        /// per-entity constant, and a shared helper would invite one of them to
        /// be "improved" on behalf of the other.
        /// </remarks>
        private static float Fraction(int instanceId, int salt)
        {
            unchecked
            {
                ulong hash = 14695981039346656037UL;
                hash = Mix(hash, (ulong)(uint)salt);
                hash = Mix(hash, (ulong)(uint)instanceId);
                uint folded = (uint)(hash ^ (hash >> 32));
                return (folded >> 8) * (1f / 16777216f);
            }
        }

        private static ulong Mix(ulong hash, ulong value)
        {
            unchecked
            {
                for (int shift = 0; shift < 64; shift += 8)
                {
                    hash ^= (value >> shift) & 0xFF;
                    hash *= 1099511628211UL;
                }
                return hash;
            }
        }

        /// <summary>
        /// Reports a monitor initialized before its entity identity is ready,
        /// bounded and reset per world.
        /// </summary>
        /// <remarks>
        /// Bounded because this is not a rare condition and was never expected
        /// to be. A world load materialises every critter through
        /// `SaveLoadRoot.Load`, which calls
        /// `Util.KInstantiate(..., initialize_id: false)` and activates the
        /// clone -- running `Awake`, `KPrefabID.OnPrefabInit` and so
        /// `CreateSMIS` -- *before* `LoadInternal` deserializes the
        /// `[Serialize]`d `InstanceID`. Every restored critter therefore
        /// reaches this with an id of 0 and uses the fixed monitor offset.
        /// The name alone cannot distinguish a restored clone from a prefab
        /// template. If the canonical clock is unavailable its negative
        /// infinity sentinel also absorbs the offset; the report is not a
        /// claim that the resulting deadline differed between peers.
        /// </remarks>
        private static void Report(StateMachine.Instance smi, int salt)
        {
            if (_unkeyedReports >= 8) return;
            _unkeyedReports++;
            string described;
            try
            {
                described = smi == null ? "(null)" : smi.gameObject.name;
            }
            catch
            {
                described = "(unreadable)";
            }
            ProductionLog.LogWarning(
                "[canonical-timer] '" + described + "' has no usable"
                + " KPrefabID.InstanceID ready at monitor " + salt
                + "; using the fixed monitor offset (not an entity key).");
        }
    }
}
