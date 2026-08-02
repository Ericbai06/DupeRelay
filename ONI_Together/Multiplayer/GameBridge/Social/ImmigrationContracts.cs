using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Social
{
    public sealed class ImmigrantScalarValue
    {
        public string Id { get; }
        public float Value { get; }

        public ImmigrantScalarValue(string id, float value)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("Id is required.", nameof(id));
            if (float.IsNaN(value) || float.IsInfinity(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            Id = id;
            Value = value;
        }
    }

    public sealed class ImmigrantIntegerValue
    {
        public string Id { get; }
        public int Value { get; }

        public ImmigrantIntegerValue(string id, int value)
        {
            if (string.IsNullOrWhiteSpace(id))
                throw new ArgumentException("Id is required.", nameof(id));
            Id = id;
            Value = value;
        }
    }

    public enum ImmigrantOptionKind
    {
        Duplicant = 1,
        CarePackage = 2
    }

    public sealed class ImmigrantOptionValue
    {
        private readonly string[] _traitIds;
        private readonly string[] _outfitItemIds;
        private readonly ImmigrantScalarValue[] _skillAptitudes;
        private readonly ImmigrantIntegerValue[] _startingLevels;

        public ImmigrantOptionKind Kind { get; }
        public string Name { get; }
        public string PersonalityId { get; }
        public IReadOnlyList<string> TraitIds => _traitIds;
        public string StressTraitId { get; }
        public string JoyTraitId { get; }
        public int VoiceIndex { get; }
        public string StickerType { get; }
        public string OutfitOverrideId { get; }
        public string OutfitType { get; }
        public IReadOnlyList<string> OutfitItemIds => _outfitItemIds;
        public IReadOnlyList<ImmigrantScalarValue> SkillAptitudes => _skillAptitudes;
        public IReadOnlyList<ImmigrantIntegerValue> StartingLevels => _startingLevels;
        public string CarePackageId { get; }
        public float CarePackageQuantity { get; }
        public string CarePackageFacadeId { get; }

        private ImmigrantOptionValue(
            ImmigrantOptionKind kind,
            string name,
            string personalityId,
            IEnumerable<string> traitIds,
            string stressTraitId,
            string joyTraitId,
            int voiceIndex,
            string stickerType,
            string outfitOverrideId,
            string outfitType,
            IEnumerable<string> outfitItemIds,
            IEnumerable<ImmigrantScalarValue> skillAptitudes,
            IEnumerable<ImmigrantIntegerValue> startingLevels,
            string carePackageId,
            float carePackageQuantity,
            string carePackageFacadeId)
        {
            Kind = kind;
            Name = name ?? string.Empty;
            PersonalityId = personalityId ?? string.Empty;
            _traitIds = CopyDistinct(traitIds, nameof(traitIds));
            StressTraitId = stressTraitId ?? string.Empty;
            JoyTraitId = joyTraitId ?? string.Empty;
            VoiceIndex = voiceIndex;
            StickerType = stickerType ?? string.Empty;
            OutfitOverrideId = outfitOverrideId ?? string.Empty;
            OutfitType = outfitType ?? string.Empty;
            _outfitItemIds = CopyDistinct(outfitItemIds, nameof(outfitItemIds));
            _skillAptitudes = CopyUnique(skillAptitudes, item => item.Id, nameof(skillAptitudes));
            _startingLevels = CopyUnique(startingLevels, item => item.Id, nameof(startingLevels));
            CarePackageId = carePackageId ?? string.Empty;
            CarePackageQuantity = carePackageQuantity;
            CarePackageFacadeId = carePackageFacadeId ?? string.Empty;
        }

        public static ImmigrantOptionValue Duplicant(
            string name,
            string personalityId,
            IEnumerable<string> traitIds,
            string stressTraitId,
            string joyTraitId,
            int voiceIndex,
            string stickerType,
            string outfitOverrideId,
            string outfitType,
            IEnumerable<string> outfitItemIds,
            IEnumerable<ImmigrantScalarValue> skillAptitudes,
            IEnumerable<ImmigrantIntegerValue> startingLevels)
        {
            if (string.IsNullOrWhiteSpace(name)
                || string.IsNullOrWhiteSpace(personalityId)
                || string.IsNullOrWhiteSpace(stressTraitId)
                || string.IsNullOrWhiteSpace(joyTraitId)
                || voiceIndex < 0)
                throw new ArgumentException("Duplicant option is incomplete.");
            return new ImmigrantOptionValue(
                ImmigrantOptionKind.Duplicant, name, personalityId, traitIds,
                stressTraitId, joyTraitId, voiceIndex, stickerType,
                outfitOverrideId, outfitType, outfitItemIds, skillAptitudes,
                startingLevels, string.Empty, 0f, string.Empty);
        }

        public static ImmigrantOptionValue CarePackage(
            string packageId,
            float quantity,
            string facadeId)
        {
            if (string.IsNullOrWhiteSpace(packageId) || quantity <= 0f
                || float.IsNaN(quantity) || float.IsInfinity(quantity))
                throw new ArgumentException("Care package option is invalid.");
            return new ImmigrantOptionValue(
                ImmigrantOptionKind.CarePackage, string.Empty, string.Empty,
                Array.Empty<string>(), string.Empty, string.Empty, 0,
                string.Empty, string.Empty, string.Empty, Array.Empty<string>(),
                Array.Empty<ImmigrantScalarValue>(),
                Array.Empty<ImmigrantIntegerValue>(), packageId, quantity, facadeId);
        }

        private static string[] CopyDistinct(IEnumerable<string> values, string parameterName)
        {
            string[] copy = values?.ToArray() ?? Array.Empty<string>();
            if (copy.Any(string.IsNullOrWhiteSpace)
                || copy.Distinct(StringComparer.Ordinal).Count() != copy.Length)
                throw new ArgumentException("Values must be non-empty and unique.", parameterName);
            return copy;
        }

        private static T[] CopyUnique<T>(
            IEnumerable<T> values,
            Func<T, string> key,
            string parameterName)
        {
            T[] copy = values?.ToArray() ?? Array.Empty<T>();
            if (copy.Any(item => item == null)
                || copy.Select(key).Distinct(StringComparer.Ordinal).Count() != copy.Length)
                throw new ArgumentException("Values must use unique ids.", parameterName);
            return copy;
        }
    }

    public sealed class ImmigrantOfferIdentity
    {
        public SyncTargetId PrintingPodTarget { get; }
        public int Generation { get; }
        public string Commitment { get; }

        public ImmigrantOfferIdentity(
            SyncTargetId printingPodTarget,
            int generation,
            string commitment)
        {
            if (printingPodTarget?.Scope != CommandScope.Building)
                throw new ArgumentException("Printing pod must be a lifecycle-bound building.", nameof(printingPodTarget));
            if (generation < 0)
                throw new ArgumentOutOfRangeException(nameof(generation));
            if (commitment == null || commitment.Length != 64
                || commitment.Any(character => !Uri.IsHexDigit(character)))
                throw new ArgumentException("Offer commitment must be canonical SHA-256 hex.", nameof(commitment));
            PrintingPodTarget = printingPodTarget;
            Generation = generation;
            Commitment = commitment.ToLowerInvariant();
        }
    }

    public sealed class ImmigrantSelectionCommit : ICommandPayload
    {
        public ImmigrantOfferIdentity Offer { get; }
        public bool RejectAll { get; }
        public ImmigrantOptionValue SelectedOption { get; }
        public EntityLifecycleIdentity PlannedIdentity { get; }
        public RandomStreamId RandomStream { get; }

        public ImmigrantSelectionCommit(
            ImmigrantOfferIdentity offer,
            bool rejectAll,
            ImmigrantOptionValue selectedOption,
            EntityLifecycleIdentity plannedIdentity,
            RandomStreamId randomStream)
        {
            if (rejectAll != (selectedOption == null))
                throw new ArgumentException("Reject-all must not carry a selected option.");
            if (!rejectAll && plannedIdentity == null)
                throw new ArgumentNullException(nameof(plannedIdentity));
            Offer = offer ?? throw new ArgumentNullException(nameof(offer));
            RejectAll = rejectAll;
            SelectedOption = selectedOption;
            PlannedIdentity = plannedIdentity;
            RandomStream = randomStream ?? throw new ArgumentNullException(nameof(randomStream));
        }
    }

    public sealed class ImmigrantOfferCommit : ICommandPayload
    {
        private readonly ImmigrantOptionValue[] _offers;
        public ImmigrantOfferIdentity Identity { get; }
        public IReadOnlyList<ImmigrantOptionValue> Offers => _offers;
        public RandomStreamId RandomStream { get; }

        public ImmigrantOfferCommit(
            ImmigrantOfferIdentity identity,
            IEnumerable<ImmigrantOptionValue> offers,
            RandomStreamId randomStream)
        {
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            _offers = offers?.ToArray() ?? throw new ArgumentNullException(nameof(offers));
            if (_offers.Length == 0 || _offers.Any(item => item == null))
                throw new ArgumentException("Host-fixed offers are required.", nameof(offers));
            RandomStream = randomStream ?? throw new ArgumentNullException(nameof(randomStream));
        }
    }

    public interface IImmigrationTargetPort
    {
        bool TryResolvePrintingPod(
            ImmigrantOfferIdentity offer,
            out ResolvedEntityTarget target,
            out TargetResolutionFailure failure);
    }

    public interface IImmigrationNativePort
    {
        void ApplySelection(
            ImmigrantSelectionCommit commit,
            ResolvedEntityTarget printingPod);
        void ApplyOffer(ImmigrantOfferCommit commit, ResolvedEntityTarget printingPod);
    }

    public interface IImmigrationSelectionMaterializerPort
    {
        void MaterializeSelection(
            ImmigrantSelectionCommit commit,
            ResolvedEntityTarget printingPod);
    }

    public interface IImmigrationHostPlanner
    {
        ImmigrantSelectionCommit PlanSelection(
            ImmigrantOfferIdentity currentOffer,
            bool rejectAll,
            ImmigrantOptionValue selectedOption,
            IAuthorityPlanReservationCollector reservations);
        ImmigrantOfferCommit PlanReshuffle(
            ImmigrantOfferIdentity currentOffer,
            IReadOnlyList<ImmigrantReshuffleTarget> orderedTargets,
            IAuthorityPlanReservationCollector reservations);
    }

    public enum ImmigrantReshuffleKind { Character = 1, CarePackage = 2 }

    public sealed class ImmigrantReshuffleTarget
    {
        private readonly string[] _permittedModelIds;
        public int OptionIndex { get; }
        public ImmigrantReshuffleKind Kind { get; }
        public bool IsStarter { get; }
        public string GuaranteedAptitudeId { get; }
        public IReadOnlyList<string> PermittedModelIds => _permittedModelIds;

        public ImmigrantReshuffleTarget(
            int optionIndex,
            ImmigrantReshuffleKind kind,
            bool isStarter,
            string guaranteedAptitudeId,
            IEnumerable<string> permittedModelIds)
        {
            if (optionIndex < 0)
                throw new ArgumentOutOfRangeException(nameof(optionIndex));
            if (!Enum.IsDefined(typeof(ImmigrantReshuffleKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            OptionIndex = optionIndex;
            Kind = kind;
            IsStarter = isStarter;
            GuaranteedAptitudeId = guaranteedAptitudeId ?? string.Empty;
            _permittedModelIds = permittedModelIds?.ToArray() ?? Array.Empty<string>();
            if (_permittedModelIds.Any(string.IsNullOrWhiteSpace)
                || _permittedModelIds.Distinct(StringComparer.Ordinal).Count()
                    != _permittedModelIds.Length)
                throw new ArgumentException("Permitted model ids must be unique.", nameof(permittedModelIds));
            if (kind == ImmigrantReshuffleKind.Character && _permittedModelIds.Length == 0)
                throw new ArgumentException("Character reshuffle requires model ids.", nameof(permittedModelIds));
            if (kind == ImmigrantReshuffleKind.CarePackage
                && (GuaranteedAptitudeId.Length != 0 || _permittedModelIds.Length != 0))
                throw new ArgumentException("Care package reshuffle cannot carry character selectors.");
        }
    }
}
