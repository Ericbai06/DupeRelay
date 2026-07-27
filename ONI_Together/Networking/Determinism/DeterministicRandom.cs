using System;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicRandomState
	{
		internal ulong S0 { get; }
		internal ulong S1 { get; }
		internal ulong S2 { get; }
		internal ulong S3 { get; }

		internal DeterministicRandomState(ulong s0, ulong s1, ulong s2, ulong s3)
		{
			S0 = s0;
			S1 = s1;
			S2 = s2;
			S3 = s3;
		}

		internal bool IsValid => (S0 | S1 | S2 | S3) != 0;
	}

	internal sealed class DeterministicRandom
	{
		private DeterministicRandomState _state;
		private long _tick;

		internal DeterministicRandomState State => _state;
		internal ulong StateHash => Hash(_state, _tick);

		internal DeterministicRandom(ulong seed) => Reset(seed);

		internal int BeginSimulationTick(long tick)
		{
			if (tick != _tick + 1)
				throw new InvalidOperationException(
					$"Deterministic RNG expected tick {_tick + 1}, received {tick}");
			_tick = tick;
			ulong value = NextUInt64();
			return unchecked((int)(value ^ value >> 32));
		}

		internal int NextSeed(ulong domain)
		{
			ulong value = NextUInt64() ^ domain;
			return unchecked((int)(value ^ value >> 32));
		}

		internal void Restore(DeterministicRandomState state, long tick)
		{
			if (!state.IsValid || tick < 0)
				throw new ArgumentOutOfRangeException(nameof(state));
			_state = state;
			_tick = tick;
		}

		internal void Reset(ulong seed)
		{
			ulong value = seed;
			_state = new DeterministicRandomState(
				SplitMix64(ref value),
				SplitMix64(ref value),
				SplitMix64(ref value),
				SplitMix64(ref value));
			_tick = 0;
		}

		private ulong NextUInt64()
		{
			ulong result = RotateLeft(_state.S1 * 5, 7) * 9;
			ulong temporary = _state.S1 << 17;
			ulong s2 = _state.S2 ^ _state.S0;
			ulong s3 = _state.S3 ^ _state.S1;
			ulong s1 = _state.S1 ^ s2;
			ulong s0 = _state.S0 ^ s3;
			s2 ^= temporary;
			s3 = RotateLeft(s3, 45);
			_state = new DeterministicRandomState(s0, s1, s2, s3);
			return result;
		}

		private static ulong SplitMix64(ref ulong value)
		{
			value += 0x9E3779B97F4A7C15UL;
			ulong mixed = value;
			mixed = (mixed ^ mixed >> 30) * 0xBF58476D1CE4E5B9UL;
			mixed = (mixed ^ mixed >> 27) * 0x94D049BB133111EBUL;
			return mixed ^ mixed >> 31;
		}

		private static ulong Hash(DeterministicRandomState state, long tick)
		{
			ulong hash = 1469598103934665603UL;
			hash = Mix(hash, state.S0);
			hash = Mix(hash, state.S1);
			hash = Mix(hash, state.S2);
			hash = Mix(hash, state.S3);
			return Mix(hash, unchecked((ulong)tick));
		}

		private static ulong Mix(ulong hash, ulong value)
			=> (hash ^ value) * 1099511628211UL;

		private static ulong RotateLeft(ulong value, int count)
			=> value << count | value >> (64 - count);
	}
}
