using System;
using UnityEngine;

namespace ONI_Together.Multiplayer.GameBridge.Native.Simulation
{
    /// <summary>Initializes loaded comets from shared physical inputs without consuming the process random stream.</summary>
    internal static class CanonicalCometInitialization
    {
        internal sealed class Scope
        {
            private readonly UnityEngine.Random.State _saved;
            private bool _restored;

            internal Scope(UnityEngine.Random.State saved) { _saved = saved; }

            internal void Restore()
            {
                if (_restored) return;
                UnityEngine.Random.state = _saved;
                _restored = true;
            }
        }

        internal static Scope Enter(Comet comet, bool isExecutingCanonicalTick)
            => Enter(comet, isExecutingCanonicalTick, false);

        internal static Scope EnterDisease(Comet comet, bool isExecutingCanonicalTick)
            => Enter(comet, isExecutingCanonicalTick, true);

        private static Scope Enter(Comet comet, bool isExecutingCanonicalTick, bool disease)
        {
            if (!CanonicalSessionWindow.IsOpen || isExecutingCanonicalTick) return null;
            if (comet == null)
                throw new InvalidOperationException("Canonical comet initialization requires a comet instance.");
            KPrefabID prefab = comet.GetComponent<KPrefabID>();
            PrimaryElement primary = comet.GetComponent<PrimaryElement>();
            if (prefab == null || primary == null)
                throw new InvalidOperationException("Canonical comet initialization requires its prefab and physical state.");
            int seed = ComputeSeed(prefab.PrefabTag.ToString(), comet.transform.GetPosition(),
                comet.Velocity, primary.Mass, primary.Temperature, comet.massRange, comet.temperatureRange);
            if (disease) seed = DiseaseSeed(seed);
            var scope = new Scope(UnityEngine.Random.state);
            try
            {
                UnityEngine.Random.InitState(seed);
                return scope;
            }
            catch
            {
                scope.Restore();
                throw;
            }
        }

        // Keep COM1 mass/temperature seeds byte-for-byte unchanged. Disease
        // initialization consumes an independent domain of the same saved inputs.
        internal static int DiseaseSeed(int physicalSeed)
        {
            uint hash = unchecked((uint)physicalSeed);
            Mix(ref hash, 0x534c4431u); // SLD1: slime disease initialization.
            return unchecked((int)hash);
        }

        // Comet.OnSpawn re-randomizes even a loaded PrimaryElement, while the
        // tile/explosion split is not serialized. Live pairs had identical
        // saved position/mass/temperature and different initialized masses.
        // Velocity is serialized too. InstanceID is deliberately absent: new
        // runtime comets already have different process counters on the peers.
        internal static int ComputeSeed(string prefab, Vector3 position, Vector2 velocity,
            float mass, float temperature, Vector2 massRange, Vector2 temperatureRange)
        {
            if (string.IsNullOrEmpty(prefab))
                throw new InvalidOperationException("Canonical comet initialization requires a prefab name.");
            unchecked
            {
                uint hash = 2166136261u;
                Mix(ref hash, 0x434f4d31u); // COM1: explicit initialization-key version.
                Mix(ref hash, (uint)prefab.Length);
                foreach (char character in prefab) Mix(ref hash, character);
                MixFloat(ref hash, position.x);
                MixFloat(ref hash, position.y);
                MixFloat(ref hash, velocity.x);
                MixFloat(ref hash, velocity.y);
                MixFloat(ref hash, mass);
                MixFloat(ref hash, temperature);
                MixFloat(ref hash, massRange.x);
                MixFloat(ref hash, massRange.y);
                MixFloat(ref hash, temperatureRange.x);
                MixFloat(ref hash, temperatureRange.y);
                return (int)hash;
            }
        }

        private static void MixFloat(ref uint hash, float value)
            => Mix(ref hash, unchecked((uint)BitConverter.SingleToInt32Bits(value)));

        private static void Mix(ref uint hash, uint value)
        {
            unchecked
            {
                for (int shift = 0; shift < 32; shift += 8)
                    hash = (hash ^ (byte)(value >> shift)) * 16777619u;
            }
        }
    }
}
