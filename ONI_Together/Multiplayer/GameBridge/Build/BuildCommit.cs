using System;
using System.Collections.Generic;
using System.Linq;
using ONI_Together.Multiplayer.Common.Syncing;
using ONI_Together.Multiplayer.GameBridge.Entity;

namespace ONI_Together.Multiplayer.GameBridge.Build
{
    public enum BuildMaterializationKind
    {
        Completed = 1,
        Queued = 2,
        Replacement = 3
    }

    public sealed class BuildCommit : ICommandPayload
    {
        private readonly string[] _selectedElementIds;

        public BuildMaterializationKind Kind { get; }
        public int Cell { get; }
        public WorldPosition Position { get; }
        public BuildOrientation Orientation { get; }
        public string BuildingDefId { get; }
        public int PrefabHash { get; }
        public IReadOnlyList<string> SelectedElementIds
            => Array.AsReadOnly(_selectedElementIds);
        public float Temperature { get; }
        public string FacadeId { get; }
        public int PriorityClass { get; }
        public int PriorityValue { get; }
        public int ObjectLayer { get; }
        public bool ReplacementAllowed { get; }
        public float TimeBuilt { get; }
        public EntityLifecycleIdentity Identity { get; }
        public ExpectedBindingDescriptor ExpectedBinding { get; }
        public int UtilityConnections { get; }
        public bool ExistingUtility { get; }

        public BuildCommit(
            BuildMaterializationKind kind,
            int cell,
            WorldPosition position,
            BuildOrientation orientation,
            string buildingDefId,
            int prefabHash,
            IEnumerable<string> selectedElementIds,
            float temperature,
            string facadeId,
            int priorityClass,
            int priorityValue,
            int objectLayer,
            bool replacementAllowed,
            float timeBuilt,
            EntityLifecycleIdentity identity,
            int utilityConnections = -1,
            bool existingUtility = false)
        {
            if (!Enum.IsDefined(typeof(BuildMaterializationKind), kind))
                throw new ArgumentOutOfRangeException(nameof(kind));
            if (cell < 0)
                throw new ArgumentOutOfRangeException(nameof(cell));
            if (string.IsNullOrWhiteSpace(buildingDefId))
                throw new ArgumentException("Building definition id is required.", nameof(buildingDefId));
            if (prefabHash == 0)
                throw new ArgumentOutOfRangeException(
                    nameof(prefabHash), "Stable prefab hash must be nonzero.");
            if (selectedElementIds == null)
                throw new ArgumentNullException(nameof(selectedElementIds));
            _selectedElementIds = selectedElementIds.ToArray();
            if (_selectedElementIds.Length == 0
                || _selectedElementIds.Any(string.IsNullOrWhiteSpace))
                throw new ArgumentException(
                    "Selected building element ids are required.",
                    nameof(selectedElementIds));
            if (float.IsNaN(temperature) || float.IsInfinity(temperature))
                throw new ArgumentOutOfRangeException(nameof(temperature));
            if (string.IsNullOrWhiteSpace(facadeId))
                throw new ArgumentException("Facade id is required.", nameof(facadeId));
            if (objectLayer < 0)
                throw new ArgumentOutOfRangeException(nameof(objectLayer));
            if (float.IsNaN(timeBuilt) || float.IsInfinity(timeBuilt) || timeBuilt < 0)
                throw new ArgumentOutOfRangeException(nameof(timeBuilt));
            Identity = identity ?? throw new ArgumentNullException(nameof(identity));
            if (identity.Descriptor.Family != EntityFamily.Building
                || identity.Descriptor.PrefabHash != prefabHash)
                throw new ArgumentException(
                    "Build identity must belong to the building prefab.", nameof(identity));
            ExpectedBinding = new ExpectedBindingDescriptor(identity);
            if (utilityConnections < -1 || utilityConnections > 15
                || (existingUtility && utilityConnections < 0))
                throw new ArgumentException("Utility commit connections are invalid.");
            UtilityConnections = utilityConnections;
            ExistingUtility = existingUtility;
            Kind = kind;
            Cell = cell;
            Position = position;
            Orientation = orientation;
            BuildingDefId = buildingDefId;
            PrefabHash = prefabHash;
            Temperature = temperature;
            FacadeId = facadeId;
            PriorityClass = priorityClass;
            PriorityValue = priorityValue;
            ObjectLayer = objectLayer;
            ReplacementAllowed = replacementAllowed;
            TimeBuilt = timeBuilt;
        }

        internal IReadOnlyList<string> CopySelectedElementIds()
            => Array.AsReadOnly((string[])_selectedElementIds.Clone());
    }
}
