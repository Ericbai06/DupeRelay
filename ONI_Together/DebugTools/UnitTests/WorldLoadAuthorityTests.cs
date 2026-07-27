using ONI_Together.Networking;
using ONI_Together.Networking.Components;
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
