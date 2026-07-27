using System.Collections.Generic;
using ONI_Together.Networking.Components;

namespace ONI_Together.Networking
{
	public static partial class NetworkIdentityRegistry
	{
		internal sealed class BindingTransactionSnapshot
		{
			internal readonly Dictionary<NetworkIdentity, NetworkIdentity.BindingState>
				BindingStates = new();
			internal readonly Dictionary<int, NetworkIdentity> Registrations = new();
			internal readonly Dictionary<int, LifecycleRevisionState> LifecycleStates = new();
			internal readonly Dictionary<NetworkIdentity, float> TrackedIdentities = new();
			internal readonly HashSet<int> AffectedNetIds = new();
			internal readonly int NextNetId;
			internal readonly ulong NextLifecycleRevision;

			internal BindingTransactionSnapshot(
				IReadOnlyList<(NetworkIdentity Identity, int NetId)> bindings)
			{
				(NextNetId, NextLifecycleRevision) = CaptureDeterministicAllocatorState();
				foreach ((NetworkIdentity identity, int netId) in bindings)
				{
					BindingStates.TryAdd(identity, identity.CaptureBindingState());
					AffectedNetIds.Add(identity.NetId);
					AffectedNetIds.Add(netId);
					if (unassigned.TryGetValue(identity, out float trackedAt))
						TrackedIdentities.TryAdd(identity, trackedAt);
				}
				AffectedNetIds.Remove(0);
				foreach (int netId in AffectedNetIds)
				{
					if (identities.TryGetValue(netId, out NetworkIdentity owner))
						Registrations.Add(netId, owner);
					LifecycleStates.Add(netId, CaptureLifecycleRevisionState(netId));
				}
			}
		}

		internal static BindingTransactionSnapshot CaptureBindingTransaction(
			IReadOnlyList<(NetworkIdentity Identity, int NetId)> bindings)
			=> new(bindings);

		internal static bool TryGetBindingOwner(
			int netId, out NetworkIdentity identity)
			=> identities.TryGetValue(netId, out identity);

		internal static void RestoreBindingTransaction(BindingTransactionSnapshot snapshot)
		{
			foreach (int netId in snapshot.AffectedNetIds)
				identities.Remove(netId);
			foreach ((int netId, NetworkIdentity owner) in snapshot.Registrations)
				identities.Add(netId, owner);
			foreach ((int netId, LifecycleRevisionState state) in snapshot.LifecycleStates)
				RestoreLifecycleRevisionState(netId, state);
			foreach ((NetworkIdentity identity, NetworkIdentity.BindingState state)
			         in snapshot.BindingStates)
				identity.RestoreBindingState(state);
			foreach (NetworkIdentity identity in snapshot.BindingStates.Keys)
				unassigned.Remove(identity);
			foreach ((NetworkIdentity identity, float trackedAt) in snapshot.TrackedIdentities)
				unassigned.Add(identity, trackedAt);
			RestoreDeterministicAllocatorState(
				snapshot.NextNetId, snapshot.NextLifecycleRevision);
		}
	}
}
