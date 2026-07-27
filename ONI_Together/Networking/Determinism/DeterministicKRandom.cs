using System;
using System.Reflection;
using HarmonyLib;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicKRandomState
	{
		internal int Inext { get; }
		internal int Inextp { get; }
		internal int[] SeedArray { get; }

		internal DeterministicKRandomState(int inext, int inextp, int[] seedArray)
		{
			Inext = inext;
			Inextp = inextp;
			SeedArray = seedArray == null ? Array.Empty<int>() : (int[])seedArray.Clone();
		}

		internal bool IsValid => Inext >= 0 && Inext < 56
		                         && Inextp >= 0 && Inextp < 56
		                         && SeedArray?.Length == 56;
	}

	internal static class DeterministicKRandom
	{
		private static readonly FieldInfo InextField =
			AccessTools.Field(typeof(KRandom), "inext");
		private static readonly FieldInfo InextpField =
			AccessTools.Field(typeof(KRandom), "inextp");
		private static readonly FieldInfo SeedArrayField =
			AccessTools.Field(typeof(KRandom), "SeedArray");
		private static readonly FieldInfo UtilRandomField =
			AccessTools.Field(typeof(Util), "random");

		internal static KRandom Current
			=> (KRandom)UtilRandomField.GetValue(null);

		internal static void SetCurrent(KRandom random)
			=> UtilRandomField.SetValue(
				null, random ?? throw new ArgumentNullException(nameof(random)));

		internal static DeterministicKRandomState Capture(KRandom random)
		{
			if (random == null)
				throw new ArgumentNullException(nameof(random));
			return new DeterministicKRandomState(
				(int)InextField.GetValue(random),
				(int)InextpField.GetValue(random),
				(int[])SeedArrayField.GetValue(random));
		}

		internal static KRandom Restore(DeterministicKRandomState state)
		{
			if (!state.IsValid)
				throw new ArgumentOutOfRangeException(nameof(state));
			var random = new KRandom(0);
			InextField.SetValue(random, state.Inext);
			InextpField.SetValue(random, state.Inextp);
			SeedArrayField.SetValue(random, (int[])state.SeedArray.Clone());
			return random;
		}

		internal static ulong Hash(DeterministicKRandomState state)
		{
			if (!state.IsValid)
				return 0;
			ulong hash = 1469598103934665603UL;
			hash = Mix(hash, unchecked((uint)state.Inext));
			hash = Mix(hash, unchecked((uint)state.Inextp));
			foreach (int value in state.SeedArray)
				hash = Mix(hash, unchecked((uint)value));
			return hash == 0 ? 1UL : hash;
		}

		private static ulong Mix(ulong hash, ulong value)
			=> (hash ^ value) * 1099511628211UL;
	}
}
