using ONI_Together.Networking.Components;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ONI_Together.Networking.Packets.Social
{
	internal static class ImmigrantOfferState
	{
		private sealed class CommittedOffer
		{
			internal Immigration Immigration;
			internal ImmigrantScreen Screen;
			internal Telepad Telepad;
			internal int TelepadNetId;
			internal int Generation;
			internal List<ImmigrantOptionEntry> Offers;
			internal string Commitment;
		}

		private static readonly HashSet<ITelepadDeliverableContainer> Preinitialized =
			new();
		private static CommittedOffer _current;

		internal static bool Generate(
			Telepad telepad,
			int telepadNetId,
			int generation,
			bool present)
		{
			if (IsSameCurrentOffer(telepad, telepadNetId, generation))
			{
				if (present)
					Present(_current.Screen);
				return true;
			}
			Clear();
			ImmigrantScreen screen = ImmigrantScreen.instance;
			if (screen == null || !IsCurrentImmigration(generation))
				return false;
			screen.Initialize(telepad);
			if (!TryGenerateInactiveContainers(screen, out List<ImmigrantOptionEntry> offers))
			{
				CleanupScreen(screen);
				return false;
			}
			_current = new CommittedOffer
			{
				Immigration = Immigration.Instance,
				Screen = screen,
				Telepad = telepad,
				TelepadNetId = telepadNetId,
				Generation = generation,
				Offers = offers,
				Commitment = ComputeCommitment(telepadNetId, generation, offers),
			};
			if (present)
				Present(screen);
			return true;
		}

		internal static bool TryCreateSelection(
			ImmigrantScreen screen,
			ImmigrantOptionEntry selected,
			out ImmigrantSelectionPacket packet)
		{
			packet = null;
			if (_current == null
			    || !ReferenceEquals(_current.Screen, screen)
			    || !_current.Offers.Any(option => option.ContentEquals(selected))
			    || !IsCurrentState())
				return false;
			packet = new ImmigrantSelectionPacket
			{
				PrintingPodNetId = _current.TelepadNetId,
				OfferGeneration = _current.Generation,
				OfferCommitment = _current.Commitment,
				SelectedOption = selected,
			};
			return true;
		}

		internal static bool TryCreateRejectAll(
			ImmigrantScreen screen,
			out ImmigrantSelectionPacket packet)
		{
			packet = null;
			if (_current == null
			    || !ReferenceEquals(_current.Screen, screen)
			    || !IsCurrentState())
				return false;
			packet = ImmigrantSelectionPacket.CreateRejectAll(
				_current.TelepadNetId, _current.Generation);
			packet.OfferCommitment = _current.Commitment;
			return true;
		}

		internal static bool IsCurrentAdmissionValid(
			ImmigrantSelectionPacket packet)
		{
			return _current != null
			       && IsCurrentState()
			       && string.Equals(
				       _current.Commitment, packet.OfferCommitment,
				       StringComparison.Ordinal)
			       && ImmigrantSelectionPacket.IsCurrentOfferAdmissionValid(
				       _current.TelepadNetId, _current.Generation,
				       _current.Offers, packet.PrintingPodNetId,
				       packet.OfferGeneration, packet.RejectAll,
				       packet.SelectedOption);
		}

		internal static bool TryConsume(
			ImmigrantSelectionPacket packet,
			out Telepad telepad)
		{
			telepad = null;
			if (!IsCurrentAdmissionValid(packet))
				return false;
			CommittedOffer consumed = _current;
			_current = null;
			telepad = consumed.Telepad;
			CleanupScreen(consumed.Screen);
			return true;
		}

		internal static bool ShouldSkipContainerInitialize(
			ITelepadDeliverableContainer container)
			=> container != null && Preinitialized.Contains(container);

		internal static bool ShouldSkipDelayedGeneration(
			ITelepadDeliverableContainer container)
			=> container != null
			   && Preinitialized.Contains(container)
			   && HasGeneratedDeliverable(container);

		internal static IEnumerator EmptyGeneration()
			=> Enumerable.Empty<object>().GetEnumerator();

		internal static void OnImmigrationEnded()
			=> Clear();

		internal static bool IsCanonicalCommitment(string value)
			=> value != null
			   && value.Length == 64
			   && value.All(character =>
				   character is >= '0' and <= '9'
				   or >= 'a' and <= 'f');

		private static bool TryGenerateInactiveContainers(
			ImmigrantScreen screen,
			out List<ImmigrantOptionEntry> offers)
		{
			offers = new List<ImmigrantOptionEntry>();
			if (screen.containers == null || screen.containers.Count == 0)
				return false;
			foreach (ITelepadDeliverableContainer container in screen.containers)
			{
				if (!TryGenerateContainer(container, out ImmigrantOptionEntry offer))
					return false;
				Preinitialized.Add(container);
				offers.Add(offer);
			}
			return offers.Count > 0;
		}

		private static bool TryGenerateContainer(
			ITelepadDeliverableContainer container,
			out ImmigrantOptionEntry offer)
		{
			offer = ImmigrantOptionEntry.INVALID;
			if (container is CharacterContainer character)
			{
				character.Initialize();
				character.GenerateCharacter(false, character.guaranteedAptitudeID);
				offer = ImmigrantOptionEntry.FromGameDeliverable(character.stats);
			}
			else if (container is CarePackageContainer carePackage)
			{
				carePackage.Initialize();
				carePackage.GenerateCharacter(false);
				offer = ImmigrantOptionEntry.FromGameDeliverable(
					carePackage.carePackageInstanceData);
			}
			return offer.HasValidWireShape();
		}

		private static bool IsSameCurrentOffer(
			Telepad telepad,
			int telepadNetId,
			int generation)
			=> _current != null
			   && ReferenceEquals(_current.Telepad, telepad)
			   && _current.TelepadNetId == telepadNetId
			   && _current.Generation == generation
			   && IsCurrentState();

		private static bool IsCurrentState()
		{
			if (_current == null
			    || !ReferenceEquals(Immigration.Instance, _current.Immigration)
			    || !ReferenceEquals(_current.Screen.Telepad, _current.Telepad)
			    || !IsCurrentImmigration(_current.Generation)
			    || !NetworkIdentityRegistry.TryGetComponent(
				    _current.TelepadNetId, out Telepad resolved))
				return false;
			return ReferenceEquals(resolved, _current.Telepad);
		}

		private static bool IsCurrentImmigration(int generation)
			=> Immigration.Instance != null
			   && Immigration.Instance.ImmigrantsAvailable
			   && Immigration.Instance.spawnIdx == generation;

		private static bool HasGeneratedDeliverable(
			ITelepadDeliverableContainer container)
			=> container is CharacterContainer character
			   && character.stats != null
			   || container is CarePackageContainer care
			   && care.carePackageInstanceData != null;

		private static void Present(ImmigrantScreen screen)
		{
			screen.Show(true);
			foreach (CharacterContainer character in
			         screen.containers.OfType<CharacterContainer>())
				character.SetMinion(character.stats);
		}

		private static string ComputeCommitment(
			int telepadNetId,
			int generation,
			IReadOnlyList<ImmigrantOptionEntry> offers)
		{
			List<byte[]> canonicalOffers = offers
				.Select(SerializeCanonical)
				.OrderBy(bytes => bytes, ByteArrayComparer.Instance)
				.ToList();
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
			{
				writer.Write(telepadNetId);
				writer.Write(generation);
				writer.Write(canonicalOffers.Count);
				foreach (byte[] offer in canonicalOffers)
				{
					writer.Write(offer.Length);
					writer.Write(offer);
				}
			}
			using SHA256 sha256 = SHA256.Create();
			return ToLowerHex(sha256.ComputeHash(stream.ToArray()));
		}

		private static byte[] SerializeCanonical(ImmigrantOptionEntry offer)
		{
			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, Encoding.UTF8, true))
				offer.Serialize(writer);
			return stream.ToArray();
		}

		private static string ToLowerHex(byte[] hash)
		{
			var text = new StringBuilder(hash.Length * 2);
			foreach (byte value in hash)
				text.Append(value.ToString("x2"));
			return text.ToString();
		}

		private static void Clear()
		{
			if (_current != null)
			{
				ImmigrantScreen screen = _current.Screen;
				_current = null;
				CleanupScreen(screen);
			}
		}

		private static void CleanupScreen(ImmigrantScreen screen)
		{
			if (screen == null || screen.containers == null)
				return;
			if (screen.gameObject.activeInHierarchy)
				screen.Show(false);
			foreach (ITelepadDeliverableContainer container in screen.containers)
			{
				Preinitialized.Remove(container);
				Util.KDestroyGameObject(container.GetGameObject());
			}
			screen.containers.Clear();
			screen.selectedDeliverables?.Clear();
		}

		private sealed class ByteArrayComparer : IComparer<byte[]>
		{
			internal static readonly ByteArrayComparer Instance = new();

			public int Compare(byte[] left, byte[] right)
			{
				int sharedLength = Math.Min(left.Length, right.Length);
				for (int index = 0; index < sharedLength; index++)
				{
					int comparison = left[index].CompareTo(right[index]);
					if (comparison != 0)
						return comparison;
				}
				return left.Length.CompareTo(right.Length);
			}
		}
	}
}
