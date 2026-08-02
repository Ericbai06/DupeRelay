#if DEBUG
using System;
using System.Linq;
using ONI_Together.Networking.Packets.Core;
using Shared.Interfaces.Networking;

namespace ONI_Together.DebugTools.AgentControl.Actions
{
	public static class AgentActionCatalogTests
	{
		[UnitTest(
			name: "AgentControl catalogs every user deterministic command",
			category: "AgentControl",
			liveSafe: true)]
		public static UnitTestResult CatalogCoversUserCommands()
		{
			Type[] infrastructure =
			{
				typeof(DeterministicCoroutineContinuePacket),
				typeof(DeterministicGameplayEventPacket),
			};
			Type[] expected = typeof(AgentActionCatalog).Assembly.GetTypes()
				.Where(type =>
					typeof(IDeterministicGameCommand).IsAssignableFrom(type)
					&& type.Namespace?.StartsWith(
						"ONI_Together.Networking.Packets.",
						StringComparison.Ordinal) == true
					&& !type.IsAbstract
					&& !type.IsInterface
					&& !infrastructure.Contains(type))
				.OrderBy(type => type.FullName, StringComparer.Ordinal)
				.ToArray();
			Type[] actual = AgentActionCatalog.PacketTypes
				.OrderBy(type => type.FullName, StringComparer.Ordinal)
				.ToArray();
			if (!expected.SequenceEqual(actual))
				return UnitTestResult.Fail(
					$"Catalog mismatch: expected={expected.Length}, actual={actual.Length}");
			bool reasonsAreExplicit = AgentActionCatalog.Descriptors.All(
				descriptor => descriptor.Available
				              || !string.IsNullOrWhiteSpace(descriptor.UnavailableReason));
			return actual.Length == 52 && reasonsAreExplicit
				? UnitTestResult.Pass("52 user commands have unique semantic entries")
				: UnitTestResult.Fail("Catalog count or unavailable reasons changed");
		}
	}
}
#endif
