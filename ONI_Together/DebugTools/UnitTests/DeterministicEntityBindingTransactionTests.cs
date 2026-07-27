using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicEntityBindingTransactionTests
	{
		[UnitTest(
			name: "Deterministic entity NetId swap rolls back managed registry state after false binder",
			category: "Determinism")]
		public static UnitTestResult FailedSwapRestoresManagedState()
		{
			using TestFixture fixture = TestFixture.Create();
			Snapshot before = Snapshot.Capture(fixture);
			int attempts = 0;
			bool applied = DeterministicEntityRegistry.ApplyBindingsTransaction(
				fixture.SwappedBindings,
				(identity, netId) =>
				{
					MutateBinding(identity, netId, fixture);
					return ++attempts != 2;
				});
			bool restored = !applied && attempts == 2 && before.Matches(fixture);
			return restored
				? UnitTestResult.Pass(
					"False binder after an in-flight NetId swap restores identities, registrations, lifecycle tombstones, unassigned tracking, and allocator")
				: UnitTestResult.Fail(
					$"False-binder rollback drifted: applied={applied}, attempts={attempts}, " +
					$"restored={restored}");
		}

		[UnitTest(
			name: "Deterministic entity NetId swap rolls back managed registry state after binder exception",
			category: "Determinism")]
		public static UnitTestResult ThrowingSwapRestoresManagedState()
		{
			using TestFixture fixture = TestFixture.Create();
			Snapshot before = Snapshot.Capture(fixture);
			int attempts = 0;
			bool threw = false;
			try
			{
				DeterministicEntityRegistry.ApplyBindingsTransaction(
					fixture.SwappedBindings,
					(identity, netId) =>
					{
						MutateBinding(identity, netId, fixture);
						if (++attempts == 2)
							throw new InvalidOperationException("synthetic managed binder failure");
						return true;
					});
			}
			catch (InvalidOperationException)
			{
				threw = true;
			}
			bool restored = threw && attempts == 2 && before.Matches(fixture);
			return restored
				? UnitTestResult.Pass(
					"Thrown binder after an in-flight NetId swap restores identities, registrations, lifecycle tombstones, unassigned tracking, and allocator")
				: UnitTestResult.Fail(
					$"Exceptional rollback drifted: threw={threw}, attempts={attempts}, " +
					$"restored={restored}");
		}

		private static void MutateBinding(
			NetworkIdentity identity, int netId, TestFixture fixture)
		{
			if (!NetworkIdentityRegistry.RegisterOverride(identity, netId))
				throw new InvalidOperationException("Synthetic binder could not register swapped NetId");
			identity.NetId = netId;
			SetPrivateField(identity, "IsRegistered", true);
			identity.LifecycleRevision = NetworkIdentityRegistry.EndLifecycle(netId);
			identity.ExpectedDeterministicNetId = netId + 100;
			identity.RequiresExistingBinding = true;
			fixture.Unassigned.Remove(identity);
			fixture.Unassigned[identity] = netId;
			(int nextNetId, ulong nextLifecycleRevision) =
				NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
				nextNetId + 17, nextLifecycleRevision + 17);
		}

		private sealed class TestFixture : IDisposable
		{
			private const int FirstId = -1_921_001;
			private const int SecondId = -1_921_002;
			private readonly Dictionary<int, NetworkIdentity> _originalRegistrations;
			private readonly Dictionary<NetworkIdentity, float> _originalUnassigned;
			private readonly IReadOnlyList<NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry>
				_originalLifecycle;
			private readonly (int NextNetId, ulong NextLifecycleRevision) _originalAllocator;

			internal NetworkIdentity First { get; }
			internal NetworkIdentity Second { get; }
			internal IReadOnlyList<(NetworkIdentity Identity, int NetId)> SwappedBindings { get; }
			internal Dictionary<NetworkIdentity, float> Unassigned { get; }

			private TestFixture()
			{
				Dictionary<int, NetworkIdentity> registrations = Registrations();
				Unassigned = UnassignedIdentities();
				_originalRegistrations = new Dictionary<int, NetworkIdentity>(registrations);
				_originalUnassigned = new Dictionary<NetworkIdentity, float>(Unassigned);
				_originalLifecycle = NetworkIdentityRegistry.GetLifecycleRevisionSnapshot().ToArray();
				_originalAllocator = NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
				if (registrations.ContainsKey(FirstId) || registrations.ContainsKey(SecondId))
					throw new InvalidOperationException("Managed binding test NetIds are already allocated");

				First = CreateIdentity(FirstId, expectedNetId: 11, requiresExistingBinding: false);
				Second = CreateIdentity(SecondId, expectedNetId: 22, requiresExistingBinding: true);
				registrations.Add(FirstId, First);
				registrations.Add(SecondId, Second);
				First.LifecycleRevision = NetworkIdentityRegistry.BeginLifecycle(FirstId);
				Second.LifecycleRevision = NetworkIdentityRegistry.EndLifecycle(SecondId);
				Unassigned[First] = 123.25f;
				SwappedBindings = new[] { (First, SecondId), (Second, FirstId) };
			}

			internal static TestFixture Create() => new();

			public void Dispose()
			{
				Dictionary<int, NetworkIdentity> registrations = Registrations();
				registrations.Clear();
				foreach ((int netId, NetworkIdentity identity) in _originalRegistrations)
					registrations.Add(netId, identity);
				Unassigned.Clear();
				foreach ((NetworkIdentity identity, float trackedAt) in _originalUnassigned)
					Unassigned.Add(identity, trackedAt);
				NetworkIdentityRegistry.RestoreLifecycleRevisionStateForTests(
					_originalLifecycle, _originalAllocator.NextLifecycleRevision);
				NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
					_originalAllocator.NextNetId, _originalAllocator.NextLifecycleRevision);
			}
		}

		private readonly struct Snapshot
		{
			private readonly NetworkIdentity.BindingState _first;
			private readonly NetworkIdentity.BindingState _second;
			private readonly (int NetId, NetworkIdentity Owner)[] _owners;
			private readonly (int NetId, ulong Revision, bool Tombstoned)[] _lifecycle;
			private readonly (bool FirstTracked, float FirstTrackedAt, bool SecondTracked,
				float SecondTrackedAt) _unassigned;
			private readonly (int NextNetId, ulong NextLifecycleRevision) _allocator;

			private Snapshot(TestFixture fixture)
			{
				_first = fixture.First.CaptureBindingState();
				_second = fixture.Second.CaptureBindingState();
				_owners = new[]
				{
					Owner(_first.NetId),
					Owner(_second.NetId)
				};
				_lifecycle = _owners.Select(owner => (
					owner.NetId,
					NetworkIdentityRegistry.GetLastLifecycleRevision(owner.NetId),
					NetworkIdentityRegistry.IsLifecycleTombstoned(owner.NetId))).ToArray();
				_unassigned = (
					fixture.Unassigned.TryGetValue(fixture.First, out float firstTrackedAt),
					firstTrackedAt,
					fixture.Unassigned.TryGetValue(fixture.Second, out float secondTrackedAt),
					secondTrackedAt);
				_allocator = NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			}

			internal static Snapshot Capture(TestFixture fixture) => new(fixture);

			internal bool Matches(TestFixture fixture)
				=> Same(_first, fixture.First.CaptureBindingState())
				   && Same(_second, fixture.Second.CaptureBindingState())
				   && _owners.All(owner => NetworkIdentityRegistry.TryGetBindingOwner(
					   owner.NetId, out NetworkIdentity current) && ReferenceEquals(owner.Owner, current))
				   && _lifecycle.All(state =>
					   NetworkIdentityRegistry.GetLastLifecycleRevision(state.NetId) == state.Revision
					   && NetworkIdentityRegistry.IsLifecycleTombstoned(state.NetId) == state.Tombstoned)
				   && fixture.Unassigned.TryGetValue(fixture.First, out float firstTrackedAt)
					   == _unassigned.FirstTracked
				   && (!_unassigned.FirstTracked || firstTrackedAt == _unassigned.FirstTrackedAt)
				   && fixture.Unassigned.TryGetValue(fixture.Second, out float secondTrackedAt)
					   == _unassigned.SecondTracked
				   && (!_unassigned.SecondTracked || secondTrackedAt == _unassigned.SecondTrackedAt)
				   && _allocator == NetworkIdentityRegistry.CaptureDeterministicAllocatorState();

			private static (int NetId, NetworkIdentity Owner) Owner(int netId)
			{
				NetworkIdentityRegistry.TryGetBindingOwner(netId, out NetworkIdentity owner);
				return (netId, owner);
			}

			private static bool Same(
				NetworkIdentity.BindingState expected, NetworkIdentity.BindingState actual)
				=> expected.NetId == actual.NetId
				   && expected.IsRegistered == actual.IsRegistered
				   && expected.LifecycleRevision == actual.LifecycleRevision
				   && expected.ExpectedDeterministicNetId == actual.ExpectedDeterministicNetId
				   && expected.RequiresExistingBinding == actual.RequiresExistingBinding;
		}

		private static NetworkIdentity CreateIdentity(
			int netId, int expectedNetId, bool requiresExistingBinding)
		{
			var identity = (NetworkIdentity)FormatterServices.GetUninitializedObject(
				typeof(NetworkIdentity));
			identity.NetId = netId;
			identity.ExpectedDeterministicNetId = expectedNetId;
			identity.RequiresExistingBinding = requiresExistingBinding;
			SetPrivateField(identity, "IsRegistered", true);
			return identity;
		}

		private static Dictionary<int, NetworkIdentity> Registrations()
			=> (Dictionary<int, NetworkIdentity>)GetStaticField("identities");

		private static Dictionary<NetworkIdentity, float> UnassignedIdentities()
			=> (Dictionary<NetworkIdentity, float>)GetStaticField("unassigned");

		private static object GetStaticField(string name)
			=> typeof(NetworkIdentityRegistry).GetField(name,
				BindingFlags.Static | BindingFlags.NonPublic)?.GetValue(null)
				?? throw new InvalidOperationException($"Registry field {name} is missing");

		private static void SetPrivateField(NetworkIdentity identity, string name, object value)
		{
			FieldInfo field = typeof(NetworkIdentity).GetField(name,
				BindingFlags.Instance | BindingFlags.NonPublic)
				?? throw new InvalidOperationException($"NetworkIdentity field {name} is missing");
			field.SetValue(identity, value);
		}
	}
}
