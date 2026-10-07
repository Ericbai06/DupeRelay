using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Build
{
    public sealed class BuildProposal : ICommandProposal
    {
        private readonly int[] _cells;
        private readonly string[] _selectedElementIds;

        public int WorldId { get; }
        public IReadOnlyList<int> Cells => Array.AsReadOnly(_cells);
        public BuildOrientation Orientation { get; }
        public string BuildingDefId { get; }
        public IReadOnlyList<string> SelectedElementIds
            => Array.AsReadOnly(_selectedElementIds);
        public string FacadeId { get; }
        public int PriorityClass { get; }
        public int PriorityValue { get; }
        public bool IsUtilityPath { get; }

        public BuildProposal(
            int worldId,
            IEnumerable<int> cells,
            BuildOrientation orientation,
            string buildingDefId,
            IEnumerable<string> selectedElementIds,
            string facadeId,
            int priorityClass,
            int priorityValue,
            bool isUtilityPath = false)
        {
            if (worldId < 0)
                throw new ArgumentOutOfRangeException(nameof(worldId));
            _cells = cells?.ToArray() ?? throw new ArgumentNullException(nameof(cells));
            if (_cells.Length == 0 || _cells.Any(cell => cell < 0)
                || _cells.Distinct().Count() != _cells.Length)
                throw new ArgumentException(
                    "Build proposal cells must be nonempty, valid and unique.", nameof(cells));
            if (string.IsNullOrWhiteSpace(buildingDefId))
                throw new ArgumentException("Build prefab identity is required.", nameof(buildingDefId));
            _selectedElementIds = selectedElementIds?.ToArray()
                ?? throw new ArgumentNullException(nameof(selectedElementIds));
            if (_selectedElementIds.Length == 0
                || _selectedElementIds.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException(
                    "Selected building element ids are required.", nameof(selectedElementIds));
            if (string.IsNullOrWhiteSpace(facadeId))
                throw new ArgumentException("Build facade is required.", nameof(facadeId));
            WorldId = worldId;
            Orientation = orientation;
            BuildingDefId = buildingDefId;
            FacadeId = facadeId;
            PriorityClass = priorityClass;
            PriorityValue = priorityValue;
            IsUtilityPath = isUtilityPath;
        }
    }

    public sealed class BuildPlacement
    {
        public int Cell { get; }
        public WorldPosition Position { get; }
        public BuildMaterializationKind Kind { get; }
        public int PrefabHash { get; }
        public float Temperature { get; }
        public int ObjectLayer { get; }
        public bool ReplacementAllowed { get; }
        public float TimeBuilt { get; }
        public int UtilityConnections { get; }
        public EntityLifecycleIdentity ExistingIdentity { get; }

        public BuildPlacement(
            int cell,
            WorldPosition position,
            BuildMaterializationKind kind,
            int prefabHash,
            float temperature,
            int objectLayer,
            bool replacementAllowed,
            float timeBuilt,
            int utilityConnections = -1,
            EntityLifecycleIdentity existingIdentity = null)
        {
            if (cell < 0)
                throw new ArgumentOutOfRangeException(nameof(cell));
            if (!Enum.IsDefined(typeof(BuildMaterializationKind), kind)
                || prefabHash == 0 || objectLayer < 0
                || float.IsNaN(temperature) || float.IsInfinity(temperature)
                || float.IsNaN(timeBuilt) || float.IsInfinity(timeBuilt) || timeBuilt < 0)
                throw new ArgumentException("Authoritative build placement is invalid.");
            Cell = cell;
            Position = position;
            Kind = kind;
            PrefabHash = prefabHash;
            Temperature = temperature;
            ObjectLayer = objectLayer;
            ReplacementAllowed = replacementAllowed;
            TimeBuilt = timeBuilt;
            if (utilityConnections < -1 || utilityConnections > 15
                || (existingIdentity != null && utilityConnections < 0))
                throw new ArgumentException("Utility placement connections are invalid.");
            UtilityConnections = utilityConnections;
            ExistingIdentity = existingIdentity;
        }
    }

    public sealed class BuildPlanningResult
    {
        private readonly BuildPlacement[] _placements;

        public IReadOnlyList<BuildPlacement> Placements
            => Array.AsReadOnly(_placements);

        public BuildPlanningResult(IEnumerable<BuildPlacement> placements)
        {
            _placements = placements?.ToArray()
                ?? throw new ArgumentNullException(nameof(placements));
            if (_placements.Length == 0 || _placements.Any(item => item == null))
                throw new ArgumentException(
                    "A build plan requires at least one placement.", nameof(placements));
        }
    }

    public interface IBuildPlanningReadPort
    {
        BuildPlanningResult Validate(BuildProposal proposal);
    }

    public interface IBuildingIdentityReservationPort
    {
        EntityIdentityReservationResult Reserve(
            BuildProposal proposal,
            BuildPlanningResult planning,
            IAuthorityPlanReservationCollector reservations);
    }

    public sealed class BuildingIdentityReservationPort
        : IBuildingIdentityReservationPort
    {
        private readonly IEntityIdentityReservationPort _reservations;

        public BuildingIdentityReservationPort(
            IEntityIdentityReservationPort reservations)
        {
            _reservations = reservations
                ?? throw new ArgumentNullException(nameof(reservations));
        }

        public EntityIdentityReservationResult Reserve(
            BuildProposal proposal,
            BuildPlanningResult planning,
            IAuthorityPlanReservationCollector reservations)
        {
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            if (planning == null)
                throw new ArgumentNullException(nameof(planning));
            if (reservations == null)
                throw new ArgumentNullException(nameof(reservations));
            BuildPlacement[] creations = planning.Placements
                .Where(placement => placement.ExistingIdentity == null).ToArray();
            // Reconnecting a wholly existing path allocates no new identities.
            if (creations.Length == 0)
                return null;
            var descriptors = new EntityAllocationDescriptor[creations.Length];
            for (int index = 0; index < descriptors.Length; index++)
            {
                descriptors[index] = new EntityAllocationDescriptor(
                    EntityFamily.Building,
                    creations[index].PrefabHash,
                    proposal.WorldId);
            }
            return _reservations.Reserve(descriptors, reservations);
        }
    }

    public sealed class BuildCommitPlanFactory
    {
        public IReadOnlyList<BuildCommit> Create(
            BuildProposal proposal,
            BuildPlanningResult planning,
            EntityIdentityReservationResult reservation)
        {
            if (proposal == null)
                throw new ArgumentNullException(nameof(proposal));
            if (planning == null)
                throw new ArgumentNullException(nameof(planning));
            int creationCount = planning.Placements.Count(
                placement => placement.ExistingIdentity == null);
            if (creationCount != (reservation?.Identities.Count ?? 0))
                throw new InvalidOperationException(
                    "Build placements and reserved identities must have equal counts.");
            var commits = new BuildCommit[planning.Placements.Count];
            int creationIndex = 0;
            for (int index = 0; index < commits.Length; index++)
            {
                BuildPlacement placement = planning.Placements[index];
                commits[index] = CreateCommit(
                    proposal, placement, placement.ExistingIdentity
                        ?? reservation.Identities[creationIndex++]);
            }
            return Array.AsReadOnly(commits);
        }

        private static BuildCommit CreateCommit(
            BuildProposal proposal,
            BuildPlacement placement,
            EntityLifecycleIdentity identity)
            => new BuildCommit(
                placement.Kind,
                placement.Cell,
                placement.Position,
                proposal.Orientation,
                proposal.BuildingDefId,
                placement.PrefabHash,
                proposal.SelectedElementIds,
                placement.Temperature,
                proposal.FacadeId,
                proposal.PriorityClass,
                proposal.PriorityValue,
                placement.ObjectLayer,
                placement.ReplacementAllowed,
                placement.TimeBuilt,
                identity,
                placement.UtilityConnections,
                placement.ExistingIdentity != null);
    }
}
