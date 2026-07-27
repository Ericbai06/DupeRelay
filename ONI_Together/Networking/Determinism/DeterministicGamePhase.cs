using System;
using System.Reflection;
using HarmonyLib;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicGamePhase
	{
		internal float Accumulator { get; }
		internal int SubTick { get; }
		internal bool HasFirstTickRun { get; }

		internal DeterministicGamePhase(
			float accumulator,
			int subTick,
			bool hasFirstTickRun)
		{
			Accumulator = accumulator;
			SubTick = subTick;
			HasFirstTickRun = hasFirstTickRun;
		}

		internal bool IsValid
			=> Accumulator >= 0f && Accumulator < 0.2f
			   && !float.IsNaN(Accumulator) && !float.IsInfinity(Accumulator)
			   && SubTick is >= 0 and < 12;
	}

	internal static class DeterministicGamePhaseState
	{
		private static readonly FieldInfo AccumulatorField =
			AccessTools.Field(typeof(Game), "simDt");
		private static readonly FieldInfo SubTickField =
			AccessTools.Field(typeof(Game), "simSubTick");
		private static readonly FieldInfo FirstTickField =
			AccessTools.Field(typeof(Game), "hasFirstSimTickRun");

		internal static DeterministicGamePhase Capture()
		{
			Game game = Game.Instance;
			if (game == null)
				return new DeterministicGamePhase(0f, 0, false);
			return new DeterministicGamePhase(
				(float)AccumulatorField.GetValue(game),
				(int)SubTickField.GetValue(game),
				(bool)FirstTickField.GetValue(game));
		}

		internal static void Restore(DeterministicGamePhase phase)
		{
			if (!phase.IsValid)
				throw new InvalidOperationException("Invalid deterministic game phase");
			if (Game.Instance == null)
				return;
			AccumulatorField.SetValue(Game.Instance, phase.Accumulator);
			SubTickField.SetValue(Game.Instance, phase.SubTick);
			FirstTickField.SetValue(Game.Instance, phase.HasFirstTickRun);
		}
	}
}
