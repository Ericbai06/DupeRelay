using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class DeterministicEntityBindingTransactionTests
	{
		[UnitTest(
			name: "Deterministic entity rebind rolls back every affected registry state",
			category: "Determinism",
			headlessUnsupportedReason: "Requires Unity scene GameObject lifecycle")]
		public static UnitTestResult FailedRebindRestoresAllAffectedState()
		{
			const int firstId = -1_921_001;
			const int secondId = -1_921_002;
			TestFixture fixture = TestFixture.Create(firstId, secondId);
			try
			{
				Snapshot before = Snapshot.Capture(fixture.First, fixture.Second);
				int attempts = 0;
				bool applied = DeterministicEntityRegistry.ApplyBindingsTransaction(
					new[] { (fixture.First, firstId), (fixture.Second, secondId) },
					(identity, netId) => ++attempts != 2 && identity.OverrideNetId(netId));
				bool restored = !applied && attempts == 2 && before.Matches(
					fixture.First, fixture.Second);
				return restored
					? UnitTestResult.Pass(
						"Failed second rebind restores identities, registry ownership, lifecycle state, and allocator")
					: UnitTestResult.Fail(
						$"Binding rollback drifted: applied={applied}, attempts={attempts}, " +
						$"restored={restored}");
			}
			finally
			{
				fixture.Dispose();
			}
		}

		[UnitTest(
			name: "Deterministic entity rebind restores state after binder exception",
			category: "Determinism",
			headlessUnsupportedReason: "Requires Unity scene GameObject lifecycle")]
		public static UnitTestResult ThrowingRebindRestoresAllAffectedState()
		{
			const int firstId = -1_921_003;
			const int secondId = -1_921_004;
			TestFixture fixture = TestFixture.Create(firstId, secondId);
			try
			{
				Snapshot before = Snapshot.Capture(fixture.First, fixture.Second);
				int attempts = 0;
				bool threw = false;
				try
				{
					DeterministicEntityRegistry.ApplyBindingsTransaction(
						new[] { (fixture.First, firstId), (fixture.Second, secondId) },
						(identity, netId) =>
						{
							if (++attempts == 2)
								throw new InvalidOperationException("synthetic second rebind failure");
							return identity.OverrideNetId(netId);
						});
				}
				catch (InvalidOperationException)
				{
					threw = true;
				}
				bool restored = threw && attempts == 2 && before.Matches(
					fixture.First, fixture.Second);
				return restored
					? UnitTestResult.Pass(
						"Thrown rebind restores identities, registry ownership, lifecycle state, and allocator")
					: UnitTestResult.Fail(
						$"Exceptional binding rollback drifted: threw={threw}, attempts={attempts}, " +
						$"restored={restored}");
			}
			finally
			{
				fixture.Dispose();
			}
		}

		private sealed class TestFixture : IDisposable
		{
			private readonly IReadOnlyList<NetworkIdentityRegistry.LifecycleRevisionSnapshotEntry>
				_originalLifecycle;
			private readonly (int NextNetId, ulong NextLifecycleRevision) _originalAllocator;
			private readonly bool _originalInSession;
			private readonly bool _originalTransportHost;
			private readonly int _firstId;
			private readonly int _secondId;
			private readonly GameObject _firstObject;
			private readonly GameObject _secondObject;

			internal NetworkIdentity First { get; }
			internal NetworkIdentity Second { get; }

			private TestFixture(int firstId, int secondId)
			{
				_firstId = firstId;
				_secondId = secondId;
				_originalLifecycle = NetworkIdentityRegistry.GetLifecycleRevisionSnapshot().ToArray();
				_originalAllocator = NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
				_originalInSession = MultiplayerSession.InSession;
				_originalTransportHost = MultiplayerSession.IsTransportHost;
				MultiplayerSession.InSession = false;
				MultiplayerSession.SetTransportHost(false);
				_firstObject = CreateObject("DeterministicBindingFirst");
				_secondObject = CreateObject("DeterministicBindingSecond");
				First = _firstObject.AddComponent<NetworkIdentity>();
				Second = _secondObject.AddComponent<NetworkIdentity>();
				if (!First.OverrideNetId(firstId) || !Second.OverrideNetId(secondId))
					throw new InvalidOperationException("Could not establish binding transaction fixture");
			}

			internal static TestFixture Create(int firstId, int secondId)
				=> new(firstId, secondId);

			public void Dispose()
			{
				NetworkIdentityRegistry.Unregister(First, _firstId);
				NetworkIdentityRegistry.Unregister(Second, _secondId);
				UnityEngine.Object.DestroyImmediate(_firstObject);
				UnityEngine.Object.DestroyImmediate(_secondObject);
				NetworkIdentityRegistry.RestoreLifecycleRevisionStateForTests(
					_originalLifecycle, _originalAllocator.NextLifecycleRevision);
				NetworkIdentityRegistry.RestoreDeterministicAllocatorState(
					_originalAllocator.NextNetId, _originalAllocator.NextLifecycleRevision);
				MultiplayerSession.InSession = _originalInSession;
				MultiplayerSession.SetTransportHost(_originalTransportHost);
			}

			private static GameObject CreateObject(string name)
			{
				var gameObject = new GameObject(name);
				gameObject.AddComponent<KPrefabID>().PrefabTag = new Tag(name);
				return gameObject;
			}
		}

		private readonly struct Snapshot
		{
			private readonly NetworkIdentity.BindingState _first;
			private readonly NetworkIdentity.BindingState _second;
			private readonly (int NetId, NetworkIdentity Owner)[] _owners;
			private readonly (int NetId, ulong Revision, bool Tombstoned)[] _lifecycle;
			private readonly (int NextNetId, ulong NextLifecycleRevision) _allocator;

			private Snapshot(NetworkIdentity first, NetworkIdentity second)
			{
				_first = first.CaptureBindingState();
				_second = second.CaptureBindingState();
				int[] netIds = { _first.NetId, _second.NetId };
				_owners = netIds.Select(netId =>
				{
					NetworkIdentityRegistry.TryGetBindingOwner(netId, out NetworkIdentity owner);
					return (netId, owner);
				}).ToArray();
				_lifecycle = netIds.Select(netId => (
					netId,
					NetworkIdentityRegistry.GetLastLifecycleRevision(netId),
					NetworkIdentityRegistry.IsLifecycleTombstoned(netId))).ToArray();
				_allocator = NetworkIdentityRegistry.CaptureDeterministicAllocatorState();
			}

			internal static Snapshot Capture(NetworkIdentity first, NetworkIdentity second)
				=> new(first, second);

			internal bool Matches(NetworkIdentity first, NetworkIdentity second)
				=> Same(_first, first.CaptureBindingState())
				   && Same(_second, second.CaptureBindingState())
				   && _owners.All(owner =>
					   NetworkIdentityRegistry.TryGetBindingOwner(owner.NetId,
						   out NetworkIdentity current) && ReferenceEquals(owner.Owner, current))
				   && _lifecycle.All(state =>
					   NetworkIdentityRegistry.GetLastLifecycleRevision(state.NetId) == state.Revision
					   && NetworkIdentityRegistry.IsLifecycleTombstoned(state.NetId) == state.Tombstoned)
				   && _allocator == NetworkIdentityRegistry.CaptureDeterministicAllocatorState();

			private static bool Same(
				NetworkIdentity.BindingState expected, NetworkIdentity.BindingState actual)
				=> expected.NetId == actual.NetId
				   && expected.IsRegistered == actual.IsRegistered
				   && expected.LifecycleRevision == actual.LifecycleRevision
				   && expected.ExpectedDeterministicNetId == actual.ExpectedDeterministicNetId
				   && expected.RequiresExistingBinding == actual.RequiresExistingBinding;
		}
	}
}
