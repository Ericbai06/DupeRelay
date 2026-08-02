using ONI_Together.Networking;
using ONI_Together.Networking.Components;
using ONI_Together.Networking.Determinism;
using ONI_Together.Networking.States;
using System.Linq;
using UnityEngine;

namespace ONI_Together.DebugTools.UnitTests;

public static class WorldLoadAuthorityTests
{
	[UnitTest(name: "Authority NetId overrides always enter the lifecycle journal", category: "Networking")]
	public static UnitTestResult AuthorityOverrideOwnsLifecycle()
	{
		if (!NetworkIdentity.ShouldBeginLifecycleForOverride(
			    inSession: false, isHost: false)
		    || !NetworkIdentity.ShouldBeginLifecycleForOverride(
			    inSession: true, isHost: true)
		    || NetworkIdentity.ShouldBeginLifecycleForOverride(
			    inSession: true, isHost: false))
		{
			return UnitTestResult.Fail(
				"Lifecycle ownership did not match standalone, host, and client authority");
		}

		return UnitTestResult.Pass(
			"Only standalone and host NetId overrides create lifecycle revisions");
	}

	[UnitTest(
		name: "Committed peers mirror deferred lifecycle registration",
		category: "Networking")]
	public static UnitTestResult CommittedPeersMirrorDeferredLifecycleRegistration()
	{
		bool ownership =
			NetworkIdentity.ShouldBeginLifecycleForRegistration(
				inSession: false, isHost: false, isSimulating: false,
				deterministicActive: false)
			&& NetworkIdentity.ShouldBeginLifecycleForRegistration(
				inSession: true, isHost: true, isSimulating: false,
				deterministicActive: false)
			&& NetworkIdentity.ShouldBeginLifecycleForRegistration(
				inSession: true, isHost: false, isSimulating: true,
				deterministicActive: true)
			&& NetworkIdentity.ShouldBeginLifecycleForRegistration(
				inSession: true, isHost: false, isSimulating: false,
				deterministicActive: true)
			&& !NetworkIdentity.ShouldBeginLifecycleForRegistration(
				inSession: true, isHost: false, isSimulating: false,
				deterministicActive: false);
		bool recoveryIsolation =
			DeterministicSimulation.CanMirrorDeferredLifecycleRegistrationForState(
				active: true,
				applyingBaseline: false,
				syncBarrierActive: false)
			&& !DeterministicSimulation.CanMirrorDeferredLifecycleRegistrationForState(
				active: true,
				applyingBaseline: true,
				syncBarrierActive: false)
			&& !DeterministicSimulation.CanMirrorDeferredLifecycleRegistrationForState(
				active: true,
				applyingBaseline: false,
				syncBarrierActive: true);
		bool registrationBoundary =
			NetworkIdentity.ResolveRegistrationDisposition(
				inSession: false,
				isHost: false,
				isClient: false,
				deterministicActive: false,
				isSimulating: false,
				applyingBaseline: false,
				syncBarrierActive: false)
			== NetworkIdentityRegistrationDisposition.Proceed
			&& NetworkIdentity.ResolveRegistrationDisposition(
				inSession: true,
				isHost: true,
				isClient: false,
				deterministicActive: true,
				isSimulating: true,
				applyingBaseline: false,
				syncBarrierActive: false)
			== NetworkIdentityRegistrationDisposition.Proceed
			&& NetworkIdentity.ResolveRegistrationDisposition(
				inSession: true,
				isHost: false,
				isClient: true,
				deterministicActive: false,
				isSimulating: false,
				applyingBaseline: false,
				syncBarrierActive: false)
			== NetworkIdentityRegistrationDisposition.DeferToAuthority
			&& NetworkIdentity.ResolveRegistrationDisposition(
				inSession: true,
				isHost: false,
				isClient: true,
				deterministicActive: true,
				isSimulating: false,
				applyingBaseline: false,
				syncBarrierActive: true)
			== NetworkIdentityRegistrationDisposition.DeferToAuthority
			&& NetworkIdentity.ResolveRegistrationDisposition(
				inSession: true,
				isHost: true,
				isClient: false,
				deterministicActive: true,
				isSimulating: false,
				applyingBaseline: false,
				syncBarrierActive: false)
			== NetworkIdentityRegistrationDisposition
				.RejectOutsideDeterministicTick
			&& NetworkIdentity.ResolveRegistrationDisposition(
				inSession: true,
				isHost: false,
				isClient: true,
				deterministicActive: true,
				isSimulating: false,
				applyingBaseline: false,
				syncBarrierActive: false)
			== NetworkIdentityRegistrationDisposition
				.RejectOutsideDeterministicTick;
		bool registrationUsesPolicy =
			ReflectionExecutionGraph.Reaches(
				HarmonyLib.AccessTools.Method(
					typeof(NetworkIdentityRegistry),
					nameof(NetworkIdentityRegistry.Register)),
				HarmonyLib.AccessTools.Method(
					typeof(NetworkIdentity),
					nameof(NetworkIdentity.ShouldBeginLifecycleForRegistration)))
			&& ReflectionExecutionGraph.Reaches(
				HarmonyLib.AccessTools.Method(
					typeof(NetworkIdentity),
					nameof(NetworkIdentity.RegisterIdentity)),
				HarmonyLib.AccessTools.Method(
					typeof(NetworkIdentity),
					nameof(NetworkIdentity.ShouldBeginLifecycleForRegistration)));
		return ownership && recoveryIsolation && registrationBoundary
		       && registrationUsesPolicy
			? UnitTestResult.Pass(
				"Standalone, host, deterministic-tick, and committed peer registration advance the lifecycle journal, while baseline and barrier recovery cannot")
			: UnitTestResult.Fail(
				$"Registration lifecycle ownership drifted: ownership={ownership}, "
				+ $"recoveryIsolation={recoveryIsolation}, "
				+ $"boundary={registrationBoundary}, wired={registrationUsesPolicy}");
	}

	[UnitTest(
		name: "Authoritative manifest binding accepts an unallocated local identity",
		category: "Networking")]
	public static UnitTestResult AuthoritativeManifestBindsZeroNetId()
	{
		const int authoritativeNetId = -1_912_345_699;
		bool originalSession = MultiplayerSession.InSession;
		bool originalHost = MultiplayerSession.IsTransportHost;
		var gameObject = new GameObject(
			"AuthoritativeManifestBindsZeroNetId");
		gameObject.AddComponent<KPrefabID>().PrefabTag =
			new Tag("AuthoritativeManifestBindsZeroNetId");
		NetworkIdentity identity = gameObject.AddComponent<NetworkIdentity>();
		try
		{
			MultiplayerSession.InSession = true;
			MultiplayerSession.SetTransportHost(false);
			bool bound = DeterministicEntityRegistry.ApplyBindingsTransaction(
				new[] { (identity, authoritativeNetId) },
				static (candidate, netId) => candidate.OverrideNetId(netId));
			return bound
			       && identity.NetId == authoritativeNetId
			       && NetworkIdentityRegistry.IsRegistered(
				       identity, authoritativeNetId)
				? UnitTestResult.Pass(
					"Runtime baseline binding assigns authority directly to a local identity whose NetId is still zero")
				: UnitTestResult.Fail(
					$"Unallocated authority binding failed: bound={bound}, "
					+ $"netId={identity.NetId}, registered="
					+ $"{NetworkIdentityRegistry.IsRegistered(identity, authoritativeNetId)}");
		}
		finally
		{
			NetworkIdentityRegistry.Unregister(identity, identity.NetId);
			UnityEngine.Object.DestroyImmediate(gameObject);
			MultiplayerSession.SetTransportHost(originalHost);
			MultiplayerSession.InSession = originalSession;
		}
	}

	[UnitTest(name: "Authority NetId remap journals new and tombstones old", category: "Networking")]
	public static UnitTestResult AuthorityOverrideRemapLifecycle()
	{
		const int oldId = -1_912_345_601;
		const int newId = -1_912_345_602;
		const int clientId = -1_912_345_603;
		var originalLifecycle = NetworkIdentityRegistry.GetLifecycleRevisionSnapshot().ToArray();
		ulong originalAuthorityRevision = NetworkIdentityRegistry.LifecycleRevisionForTests;
		bool previousTransport = MultiplayerSession.IsTransportConnected;
		bool previousHost = MultiplayerSession.IsTransportHost;
		var authorityObject = new GameObject("AuthorityOverrideLifecycleTest");
		var clientObject = new GameObject("ClientOverrideLifecycleTest");
		authorityObject.AddComponent<KPrefabID>().PrefabTag = new Tag("AuthorityOverrideLifecycleTest");
		clientObject.AddComponent<KPrefabID>().PrefabTag = new Tag("ClientOverrideLifecycleTest");
		NetworkIdentity authority = authorityObject.AddComponent<NetworkIdentity>();
		NetworkIdentity client = clientObject.AddComponent<NetworkIdentity>();
		try
		{
			MultiplayerSession.SetTransportHost(false);
			MultiplayerSession.InSession = false;
			if (!authority.OverrideNetId(oldId))
				return UnitTestResult.Fail("Standalone identity override failed");
			ulong oldRevision = NetworkIdentityRegistry.GetLastLifecycleRevision(oldId);
			if (oldRevision == 0 || !authority.OverrideNetId(newId))
				return UnitTestResult.Fail("Authority identity remap had no initial lifecycle");
			ulong newRevision = NetworkIdentityRegistry.GetLastLifecycleRevision(newId);
			if (!NetworkIdentityRegistry.IsLifecycleTombstoned(oldId)
			    || newRevision <= oldRevision || NetworkIdentityRegistry.Exists(oldId)
			    || !NetworkIdentityRegistry.Exists(newId))
				return UnitTestResult.Fail("Authority remap did not tombstone old and begin new lifecycle");

			MultiplayerSession.InSession = true;
			if (!client.OverrideNetId(clientId)
			    || NetworkIdentityRegistry.GetLastLifecycleRevision(clientId) != 0)
				return UnitTestResult.Fail("Active client override forged an authority revision");
			return UnitTestResult.Pass("Authority remap advances lifecycle while clients await host revisions");
		}
		finally
		{
			NetworkIdentityRegistry.Unregister(authority, oldId);
			NetworkIdentityRegistry.Unregister(authority, newId);
			NetworkIdentityRegistry.Unregister(client, clientId);
			Object.DestroyImmediate(authorityObject);
			Object.DestroyImmediate(clientObject);
			NetworkIdentityRegistry.RestoreLifecycleRevisionStateForTests(
				originalLifecycle, originalAuthorityRevision);
			MultiplayerSession.SetTransportHost(previousHost);
			MultiplayerSession.InSession = previousTransport;
		}
	}
}
