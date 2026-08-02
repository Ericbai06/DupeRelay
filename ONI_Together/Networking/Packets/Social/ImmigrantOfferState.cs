using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Patches.Social;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ONI_Together.Networking.Packets.Social
{
	internal readonly struct ImmigrantOfferGenerationRequest
	{
		internal Telepad Telepad { get; }
		internal ImmigrantOfferIdentity Identity { get; }
		internal bool Present { get; }

		internal ImmigrantOfferGenerationRequest(
			Telepad telepad,
			ImmigrantOfferIdentity identity,
			bool present)
		{
			Telepad = telepad;
			Identity = identity;
			Present = present;
		}
	}

	internal readonly struct DeterministicImmigrantOfferState
	{
		internal const int MaxOfferCount = 64;
		internal static DeterministicImmigrantOfferState Inactive => default;
		internal bool HasActiveOffer { get; }
		internal ImmigrantOfferIdentity Identity { get; }
		internal string Commitment { get; }
		internal IReadOnlyList<ImmigrantOptionEntry> Offers { get; }

		internal DeterministicImmigrantOfferState(
			ImmigrantOfferIdentity identity,
			string commitment,
			IReadOnlyList<ImmigrantOptionEntry> offers)
		{
			HasActiveOffer = true;
			Identity = identity;
			Commitment = commitment;
			Offers = ImmigrantOfferState.CloneOffers(offers);
		}

		internal bool IsValid => ImmigrantOfferState.IsValidSnapshot(this);
	}

	internal static partial class ImmigrantOfferState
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

		internal static bool Generate(ImmigrantOfferGenerationRequest request)
		{
			if (IsSameCurrentOffer(
				    request.Telepad,
				    request.Identity.PrintingPodNetId,
				    request.Identity.Generation))
			{
				if (request.Present && _current.Screen != null)
					Present(_current.Screen);
				return true;
			}
			if (IsRestoredCurrentOffer(request))
				return TryRehydrateRestoredOffer(request);
			Clear();
			ImmigrantScreen screen = ImmigrantScreen.instance;
			if (screen == null
			    || request.Telepad == null
			    || !IsCurrentImmigration(request.Identity.Generation))
				return false;
			screen.Initialize(request.Telepad);
			if (!TryGenerateInactiveContainers(screen, out List<ImmigrantOptionEntry> offers))
			{
				CleanupScreen(screen);
				return false;
			}
			_current = new CommittedOffer
			{
				Immigration = Immigration.Instance,
				Screen = screen,
				Telepad = request.Telepad,
				TelepadNetId = request.Identity.PrintingPodNetId,
				Generation = request.Identity.Generation,
				Offers = offers,
				Commitment = ComputeCommitment(
					request.Identity.PrintingPodNetId,
					request.Identity.Generation,
					offers),
			};
			if (request.Present)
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
			    || !_current.Offers.Any(option => option.MatchesOfferIdentity(selected))
			    || !TryResolveCurrentTelepad(out _))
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
			    || !TryResolveCurrentTelepad(out _))
				return false;
			packet = ImmigrantSelectionPacket.CreateRejectAll(
				_current.TelepadNetId, _current.Generation);
			packet.OfferCommitment = _current.Commitment;
			return true;
		}

		internal static bool IsCurrentAdmissionValid(
			ImmigrantSelectionPacket packet)
		{
			if (_current == null
			    || !Capture().IsValid
			    || !string.Equals(
				    _current.Commitment, packet.OfferCommitment,
				    StringComparison.Ordinal))
				return false;
			var currentIdentity = new ImmigrantOfferIdentity(
				_current.TelepadNetId,
				_current.Generation);
			var requestedIdentity = new ImmigrantOfferIdentity(
				packet.PrintingPodNetId,
				packet.OfferGeneration);
			return ImmigrantSelectionPacket.IsCurrentOfferAdmissionValid(
				new CurrentImmigrantOfferAdmission(
					currentIdentity, _current.Offers),
				new ImmigrantSelectionAdmission(
					requestedIdentity, packet.RejectAll,
					packet.SelectedOption));
		}

		internal static bool TryConsume(
			ImmigrantSelectionPacket packet,
			out Telepad telepad)
		{
			telepad = null;
			if (!IsCurrentAdmissionValid(packet))
				return false;
			if (!TryResolveCurrentTelepad(out telepad))
				return false;
			CommittedOffer consumed = _current;
			_current = null;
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

		internal static bool TryHandleContainerEnable(
			CharacterContainer character)
		{
			if (character == null || !Preinitialized.Contains(character))
				return false;
			SetDeterministicAnimationOffsets(character);
			character.OnActivate();
			return true;
		}

		internal static bool TryHandleContainerEnable(
			CarePackageContainer carePackage)
		{
			if (carePackage == null || !Preinitialized.Contains(carePackage))
				return false;
			carePackage.OnActivate();
			return true;
		}

		internal static IEnumerator EmptyGeneration()
			=> Enumerable.Empty<object>().GetEnumerator();

		internal static void OnImmigrationEnded()
			=> Clear();

		internal static DeterministicImmigrantOfferState Capture()
		{
			if (_current == null)
				return default;
			return new DeterministicImmigrantOfferState(
				new ImmigrantOfferIdentity(
					_current.TelepadNetId,
					_current.Generation),
				_current.Commitment,
				_current.Offers);
		}

		internal static bool Restore(DeterministicImmigrantOfferState state)
		{
			if (!state.IsValid)
				return false;
			Clear();
			if (!state.HasActiveOffer)
				return true;
			_current = new CommittedOffer
			{
				Immigration = null,
				Screen = null,
				Telepad = null,
				TelepadNetId = state.Identity.PrintingPodNetId,
				Generation = state.Identity.Generation,
				Offers = CloneOffers(state.Offers),
				Commitment = state.Commitment,
			};
			return true;
		}

		internal static void ResetSessionState()
			=> Clear();

		internal static DeterministicImmigrantOfferState CreateSnapshot(
			ImmigrantOfferIdentity identity,
			IReadOnlyList<ImmigrantOptionEntry> offers)
			=> new(
				identity,
				ComputeCommitment(
					identity.PrintingPodNetId,
					identity.Generation,
					offers),
				offers);

		internal static int PreinitializedCount => Preinitialized.Count;

		internal static bool IsCanonicalCommitment(string value)
			=> value != null
			   && value.Length == 64
			   && value.All(character =>
				   character is >= '0' and <= '9'
				   or >= 'a' and <= 'f');

		internal static bool IsValidSnapshot(
			DeterministicImmigrantOfferState state)
		{
			if (!state.HasActiveOffer)
				return state.Identity.PrintingPodNetId == 0
				       && state.Identity.Generation == 0
				       && string.IsNullOrEmpty(state.Commitment)
				       && (state.Offers == null || state.Offers.Count == 0);
			if (state.Identity.PrintingPodNetId <= 0
			    || state.Identity.Generation < 0
			    || !IsCanonicalCommitment(state.Commitment)
			    || state.Offers == null
			    || state.Offers.Count == 0
			    || state.Offers.Count > DeterministicImmigrantOfferState.MaxOfferCount
			    || state.Offers.Any(option => !option.HasValidWireShape()))
				return false;
			return string.Equals(
				state.Commitment,
				ComputeCommitment(
					state.Identity.PrintingPodNetId,
					state.Identity.Generation,
					state.Offers),
				StringComparison.Ordinal);
		}

		internal static List<ImmigrantOptionEntry> CloneOffers(
			IReadOnlyList<ImmigrantOptionEntry> offers)
		{
			if (offers == null)
				return new List<ImmigrantOptionEntry>();
			var clones = new List<ImmigrantOptionEntry>(offers.Count);
			foreach (ImmigrantOptionEntry offer in offers)
				clones.Add(CloneOffer(offer));
			return clones;
		}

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
			   && TryResolveCurrentTelepad(out _);

		private static bool TryResolveCurrentTelepad(out Telepad telepad)
		{
			telepad = null;
			if (_current == null
			    || !IsCurrentImmigration(_current.Generation)
			    || _current.Telepad == null
			    || !SocialProposalSubmission.TryCapture(
				    _current.Telepad.gameObject,
				    CommandScope.Building,
				    out SyncTargetId target)
			    || target.NetId != _current.TelepadNetId
			    || _current.Immigration != null
			    && !ReferenceEquals(Immigration.Instance, _current.Immigration)
			    || _current.Telepad.IsNullOrDestroyed())
				return false;
			_current.Immigration = Immigration.Instance;
			telepad = _current.Telepad;
			return true;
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
			=> screen.Show(true);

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

		private static ImmigrantOptionEntry CloneOffer(
			ImmigrantOptionEntry offer)
		{
			using var stream = new MemoryStream(SerializeCanonical(offer));
			using var reader = new BinaryReader(stream, Encoding.UTF8, false);
			return ImmigrantOptionEntry.Deserialize(reader);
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
			ImmigrantScreen screen = _current?.Screen;
			_current = null;
			if (screen != null)
				CleanupScreen(screen);
			ClearPreinitialized();
		}

		private static void ClearPreinitialized()
		{
			if (Preinitialized.Count == 0)
				return;
			var containers = Preinitialized.ToArray();
			Preinitialized.Clear();
			foreach (ITelepadDeliverableContainer container in containers)
			{
				if (container != null)
					Util.KDestroyGameObject(container.GetGameObject());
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
