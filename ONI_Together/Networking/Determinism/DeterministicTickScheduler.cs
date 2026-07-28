using System;
using ONI_Together.Networking.Packets.World;

namespace ONI_Together.Networking.Determinism
{
	internal readonly struct DeterministicFrameInput
	{
		internal readonly struct FreezeState
		{
			internal bool Paused { get; }
			internal bool BarrierPaused { get; }
			internal bool HasControlCommand { get; }

			internal FreezeState(
				bool paused,
				bool barrierPaused,
				bool hasControlCommand)
			{
				Paused = paused;
				BarrierPaused = barrierPaused;
				HasControlCommand = hasControlCommand;
			}
		}

		internal readonly struct TimingState
		{
			internal SpeedChangePacket.SpeedState Speed { get; }
			internal double Accumulator { get; }
			internal float UnscaledDeltaTime { get; }

			internal TimingState(
				SpeedChangePacket.SpeedState speed,
				double accumulator,
				float unscaledDeltaTime)
			{
				Speed = speed;
				Accumulator = accumulator;
				UnscaledDeltaTime = unscaledDeltaTime;
			}
		}

		internal readonly struct PeerState
		{
			internal bool IsClient { get; }
			internal long CurrentTick { get; }
			internal long ConfirmedTick { get; }
			internal bool HostMayAdvance { get; }

			private PeerState(long currentTick, long confirmedTick)
			{
				IsClient = true;
				CurrentTick = currentTick;
				ConfirmedTick = confirmedTick;
				HostMayAdvance = true;
			}

			private PeerState(bool hostMayAdvance)
			{
				IsClient = false;
				CurrentTick = 0;
				ConfirmedTick = 0;
				HostMayAdvance = hostMayAdvance;
			}

			internal static PeerState Client(long currentTick, long confirmedTick)
			{
				return new PeerState(currentTick, confirmedTick);
			}

			internal static PeerState Host(bool hostMayAdvance)
			{
				return new PeerState(hostMayAdvance);
			}
		}

		internal FreezeState Freeze { get; }
		internal TimingState Timing { get; }
		internal PeerState Peer { get; }

		internal DeterministicFrameInput(
			FreezeState freeze,
			TimingState timing,
			PeerState peer)
		{
			Freeze = freeze;
			Timing = timing;
			Peer = peer;
		}
	}

	internal readonly struct DeterministicFramePlan
	{
		internal int GameplayTicks { get; }
		internal bool ProcessControlCommand { get; }
		internal double RemainingAccumulator { get; }

		internal DeterministicFramePlan(
			int gameplayTicks,
			bool processControlCommand,
			double remainingAccumulator)
		{
			GameplayTicks = gameplayTicks;
			ProcessControlCommand = processControlCommand;
			RemainingAccumulator = remainingAccumulator;
		}
	}

	internal static class DeterministicTickScheduler
	{
		internal const double SimulationSecondsPerTick =
			DeterministicSimulation.ProtocolSimulationDeltaTime;

		internal static DeterministicFramePlan PlanFrame(
			DeterministicFrameInput input)
		{
			bool frozen = input.Freeze.Paused || input.Freeze.BarrierPaused;
			if (frozen)
				return new DeterministicFramePlan(
					0, input.Freeze.HasControlCommand, 0d);

			if (input.Peer.IsClient)
				return new DeterministicFramePlan(
					DeterministicSimulation.CalculateClientCatchUpTicks(
						input.Peer.CurrentTick, input.Peer.ConfirmedTick),
					false,
					0d);

			if (!input.Peer.HostMayAdvance)
				return new DeterministicFramePlan(
					0,
					false,
					Math.Min(
						input.Timing.Accumulator,
						SimulationSecondsPerTick));

			double elapsed = Math.Max(0d, input.Timing.UnscaledDeltaTime)
				* SpeedMultiplier(input.Timing.Speed);
			double accumulated = Math.Min(
				input.Timing.Accumulator + elapsed,
				SimulationSecondsPerTick
					* DeterministicSimulation.MaxCatchUpTicksPerFrame);
			if (accumulated + double.Epsilon < SimulationSecondsPerTick)
				return new DeterministicFramePlan(0, false, accumulated);
			int ticks = Math.Min(
				(int)Math.Floor(
					(accumulated + double.Epsilon)
					/ SimulationSecondsPerTick),
				DeterministicSimulation.MaxCatchUpTicksPerFrame);
			return new DeterministicFramePlan(
				ticks,
				false,
				accumulated - ticks * SimulationSecondsPerTick);
		}

		private static int SpeedMultiplier(SpeedChangePacket.SpeedState speed)
		{
			return speed switch
			{
				SpeedChangePacket.SpeedState.Normal => 1,
				SpeedChangePacket.SpeedState.Double => 2,
				SpeedChangePacket.SpeedState.Triple => 3,
				SpeedChangePacket.SpeedState.Paused => 0,
				_ => throw new ArgumentOutOfRangeException(nameof(speed)),
			};
		}
	}
}
