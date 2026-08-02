#if DEBUG
using System;
using System.Linq;
using System.Threading;
using ONI_Together.Multiplayer.Integration.Bootstrap;

namespace ONI_Together.DebugTools
{
	public sealed class TypedEvidenceContextSnapshot
	{
		public string RunId { get; set; }
		public string DllHash { get; set; }
		public long SessionEpoch { get; set; }
		public long ConnectionGeneration { get; set; }
		public long SnapshotGeneration { get; set; }
	}

	public static class TypedEvidenceRuntimeContext
	{
		private static readonly object Sync = new object();
		private static TypedEvidenceContextSnapshot _current;
		private static long _sequence;

		public static void Configure(TypedEvidenceContextSnapshot context)
		{
			if (context == null || string.IsNullOrEmpty(context.RunId)
				|| context.SessionEpoch < 0 || context.ConnectionGeneration < 0
				|| context.SnapshotGeneration < 0)
			{
				throw new ArgumentException(
					"Typed evidence context is incomplete.", nameof(context));
			}
			if (!IsHash(context.DllHash))
			{
				throw new ArgumentException(
					"Typed evidence DLL hash is invalid.", nameof(context));
			}
			lock (Sync)
			{
				_current = Copy(context);
				Interlocked.Exchange(ref _sequence, 0);
			}
		}

		public static void Reset()
		{
			lock (Sync)
				_current = null;
			Interlocked.Exchange(ref _sequence, 0);
		}

		internal static TypedEvidenceEnvelope Create(
			string scenario,
			string phase,
			long revision,
			ITypedEvidenceTarget target,
			ITypedEvidenceState state,
			string entryId,
			string revisionDomain = null,
			long? connectionGeneration = null,
			long? snapshotGeneration = null,
			long actionGeneration = 0,
			string actionCorrelation = "",
			long actionSequence = 0)
		{
			TypedEvidenceContextSnapshot context = CurrentConfigured();
			if (!MultiplayerRuntimeBootstrap.TryReadRuntimeStatus(
					out RuntimeSessionStatus status))
			{
				throw new InvalidOperationException(
					"Typed evidence requires an installed P13 runtime status port.");
			}
			if (!status.IsLive)
			{
				throw new InvalidOperationException(
					"Typed evidence requires a live P13 runtime session.");
			}

			var envelope = new TypedEvidenceEnvelope
			{
				SchemaVersion = 1,
				RunId = context.RunId,
				DllHash = context.DllHash,
				Scenario = scenario,
				EntryId = entryId,
				Role = DescribeRole(status.Role),
				SessionEpoch = context.SessionEpoch,
				ConnectionGeneration = connectionGeneration
					?? context.ConnectionGeneration,
				SnapshotGeneration = snapshotGeneration ?? context.SnapshotGeneration,
				Phase = phase,
				RevisionDomain = revisionDomain ?? scenario,
				Revision = revision,
				Sequence = Interlocked.Increment(ref _sequence),
				ActionGeneration = actionGeneration,
				ActionCorrelation = actionCorrelation ?? string.Empty,
				ActionSequence = actionSequence,
				Target = target,
				State = state,
			};
			envelope.StateHash = TypedEvidenceContract.ComputeStateHash(state);
			return envelope;
		}

		internal static string CurrentRunId()
			=> CurrentConfigured().RunId;

		private static TypedEvidenceContextSnapshot CurrentConfigured()
		{
			lock (Sync)
			{
				if (_current == null)
				{
					throw new InvalidOperationException(
						"Typed evidence requires an explicit configured context.");
				}
				return Copy(_current);
			}
		}

		private static string DescribeRole(MultiplayerRuntimeRole? role)
			=> role switch
			{
				MultiplayerRuntimeRole.Host => "host",
				MultiplayerRuntimeRole.Client => "client",
				_ => throw new InvalidOperationException(
					"Typed evidence requires a bound P13 runtime role."),
			};

		private static TypedEvidenceContextSnapshot Copy(TypedEvidenceContextSnapshot value)
			=> new TypedEvidenceContextSnapshot
			{
				RunId = value.RunId,
				DllHash = value.DllHash,
				SessionEpoch = value.SessionEpoch,
				ConnectionGeneration = value.ConnectionGeneration,
				SnapshotGeneration = value.SnapshotGeneration,
			};

		private static bool IsHash(string value)
			=> value != null && value.Length == 71
				&& value.StartsWith("sha256:", StringComparison.Ordinal)
				&& value.Substring(7).All(character =>
					character is >= '0' and <= '9' or >= 'a' and <= 'f');
	}
}
#endif
