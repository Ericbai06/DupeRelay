using System;
using System.Collections.Generic;
using System.IO;
using ONI_Together.Networking.Packets.Architecture;
using Shared.Profiling;

namespace ONI_Together.Networking.Packets.Tools.Build
{
	public sealed class BuildRequestPacket : IPacket
	{
		public BuildRequestLifecyclePhase LifecyclePhase;
		public BuildOperationId OperationId;
		public int WorldID;
		public int CellStart;
		public int CellEnd;
		public string PrefabID = string.Empty;
		public int PrefabHash;
		public byte GeometryKind;
		public int Cell;
		public Orientation Orientation;
		public List<int> Cells = [];
		public List<string> MaterialTags = [];
		public string FacadeID = BuildRequestValidator.DefaultFacade;
		public int PriorityClass;
		public int PriorityValue;
		public int ObjectLayer;
		public ulong CommitRevision;
		public List<PlacementOutcome> Placements = [];
		public List<UtilityEdge> Connections = [];

		public BuildProposalTarget ProposalTarget
			=> new(WorldID, CellStart, CellEnd);

		public BuildRequestPacket() { }

		internal BuildRequestPacket(BuildRequest request)
		{
			LifecyclePhase = BuildRequestLifecyclePhase.Proposal;
			OperationId = request.OperationId;
			WorldID = request.Target.WorldId;
			CellStart = request.Target.CellStart;
			CellEnd = request.Target.CellEnd;
			PrefabID = request.PrefabId;
			PrefabHash = request.PrefabHash;
			MaterialTags = [.. request.MaterialTags];
			FacadeID = request.FacadeId;
			PriorityClass = request.PriorityClass;
			PriorityValue = request.PriorityValue;
			ObjectLayer = request.ObjectLayer;
			switch (request.Geometry)
			{
				case BuildGeometry.SinglePlacement single:
					GeometryKind = 1;
					Cell = single.Cell;
					Orientation = single.Orientation;
					break;
				case SinglePlacementGeometry singleGeometry:
					GeometryKind = 1;
					Cell = singleGeometry.Cell;
					Orientation = singleGeometry.Orientation;
					break;
				case BuildGeometry.UtilityPath utility:
					GeometryKind = 2;
					Cells = [.. utility.Cells];
					break;
				case UtilityPathGeometry utilityGeometry:
					GeometryKind = 2;
					Cells = [.. utilityGeometry.Cells];
					break;
			}
		}

		public void Serialize(BinaryWriter writer)
		{
			using var scope = Profiler.Scope();
			ValidateWire();
			writer.Write((byte)LifecyclePhase);
			WriteOperationId(writer, OperationId);
			writer.Write(WorldID);
			writer.Write(CellStart);
			writer.Write(CellEnd);
			writer.Write(PrefabID);
			writer.Write(PrefabHash);
			writer.Write(GeometryKind);
			writer.Write(Cell);
			writer.Write((int)Orientation);
			writer.Write(Cells.Count);
			foreach (int cell in Cells)
				writer.Write(cell);
			WriteMaterials(writer, MaterialTags);
			writer.Write(FacadeID);
			writer.Write(PriorityClass);
			writer.Write(PriorityValue);
			writer.Write(ObjectLayer);
			writer.Write(CommitRevision);
			writer.Write(Placements.Count);
			foreach (PlacementOutcome placement in Placements)
				WritePlacement(writer, placement);
			writer.Write(Connections.Count);
			foreach (UtilityEdge connection in Connections)
			{
				writer.Write(connection.FromCell);
				writer.Write(connection.ToCell);
			}
		}

		public void Deserialize(BinaryReader reader)
		{
			using var scope = Profiler.Scope();
			LifecyclePhase = (BuildRequestLifecyclePhase)reader.ReadByte();
			OperationId = ReadOperationId(reader);
			WorldID = reader.ReadInt32();
			CellStart = reader.ReadInt32();
			CellEnd = reader.ReadInt32();
			PrefabID = BuildWire.ReadBoundedString(reader, BuildRequestValidator.MaxIdLength);
			PrefabHash = reader.ReadInt32();
			GeometryKind = reader.ReadByte();
			Cell = reader.ReadInt32();
			Orientation = (Orientation)reader.ReadInt32();
			int count = reader.ReadInt32();
			if (count < 0 || count > BuildRequestValidator.MaxPathNodeCount)
				throw new InvalidDataException("Invalid build geometry count");
			Cells = new List<int>(count);
			for (int i = 0; i < count; i++)
				Cells.Add(reader.ReadInt32());
			MaterialTags = BuildWire.ReadMaterials(reader);
			FacadeID = BuildWire.ReadBoundedString(reader, BuildRequestValidator.MaxIdLength);
			PriorityClass = reader.ReadInt32();
			PriorityValue = reader.ReadInt32();
			ObjectLayer = reader.ReadInt32();
			CommitRevision = reader.ReadUInt64();
			int placementCount = ReadCount(reader, "placement");
			Placements = new List<PlacementOutcome>(placementCount);
			for (int i = 0; i < placementCount; i++)
				Placements.Add(ReadPlacement(reader));
			int connectionCount = ReadCount(reader, "connection");
			Connections = new List<UtilityEdge>(connectionCount);
			for (int i = 0; i < connectionCount; i++)
				Connections.Add(new UtilityEdge(reader.ReadInt32(), reader.ReadInt32()));
			ValidateWire();
		}

		public void OnDispatched()
			=> throw new InvalidOperationException(
				"BuildRequestPacket is a decoder-only legacy proposal packet.");

		internal BuildRequest ToDomain()
		{
			BuildGeometry geometry = GeometryKind == 1
				? new SinglePlacementGeometry(Cell, Orientation)
				: new UtilityPathGeometry(Cells);
			return new BuildRequest(
				OperationId, ProposalTarget, PrefabID, PrefabHash, geometry, MaterialTags, FacadeID,
				PriorityClass, PriorityValue, ObjectLayer);
		}

		private void ValidateWire()
		{
			if (!OperationId.IsValid || !BuildRequestValidator.IsBoundedId(PrefabID) ||
				PrefabHash == 0 || !BuildRequestValidator.IsTargetWireValid(
					WorldID, CellStart, CellEnd) ||
				(GeometryKind != 1 && GeometryKind != 2) ||
				!BuildRequestValidator.IsKnownOrientationValue(Orientation) ||
				!BuildRequestValidator.AreMaterialTagsWireValid(MaterialTags) ||
				!BuildRequestValidator.IsBoundedFacade(FacadeID) ||
				!BuildRequestValidator.IsPriorityAllowed(PriorityClass, PriorityValue) ||
				ObjectLayer < 0 || (GeometryKind == 1
					? !BuildRequestValidator.IsWireCell(Cell)
					: !BuildRequestValidator.IsPathShapeWireValid(Cells)) ||
				!BuildRequestValidator.TargetMatchesGeometry(
					WorldID, CellStart, CellEnd, GeometryKind, Cell, Cells) ||
				!IsLifecyclePhaseWireValid())
				throw new InvalidDataException("Invalid build request payload");
		}

		private bool IsLifecyclePhaseWireValid()
		{
			return LifecyclePhase == BuildRequestLifecyclePhase.Proposal
				&& CommitRevision == 0
				&& Placements.Count == 0
				&& Connections.Count == 0;
		}

		private static void WritePlacement(BinaryWriter writer, PlacementOutcome placement)
		{
			writer.Write(placement.Cell);
			writer.Write((byte)placement.Kind);
			writer.Write((int)placement.Lifecycle.Family);
			writer.Write(placement.Lifecycle.WorldId);
			writer.Write(placement.Lifecycle.NetId);
			writer.Write(placement.Lifecycle.LifecycleRevision);
			writer.Write(placement.Lifecycle.PrefabHash);
		}

		private static PlacementOutcome ReadPlacement(BinaryReader reader)
		{
			int cell = reader.ReadInt32();
			var kind = (BuildPlacementKind)reader.ReadByte();
			var lifecycle = new BuildLifecycleIdentity(
				(EntityFamily)reader.ReadInt32(), reader.ReadInt32(), reader.ReadInt64(),
				reader.ReadInt64(), reader.ReadInt32());
			return new PlacementOutcome(cell, kind, lifecycle);
		}

		private static int ReadCount(BinaryReader reader, string name)
		{
			int count = reader.ReadInt32();
			if (count < 0 || count > BuildRequestValidator.MaxPathNodeCount)
				throw new InvalidDataException($"Invalid build {name} count");
			return count;
		}

		internal static void WriteOperationId(BinaryWriter writer, BuildOperationId operationId)
		{
			writer.Write(operationId.SessionEpoch);
			writer.Write(operationId.SenderId);
			writer.Write(operationId.Sequence);
		}

		internal static BuildOperationId ReadOperationId(BinaryReader reader)
			=> new(reader.ReadInt64(), reader.ReadUInt64(), reader.ReadUInt64());

		internal static void WriteMaterials(BinaryWriter writer, IReadOnlyList<string> materials)
		{
			writer.Write(materials.Count);
			foreach (string material in materials)
				writer.Write(material);
		}
	}

	internal static class BuildWire
	{
		internal static string ReadBoundedString(BinaryReader reader, int maxLength)
		{
			string value = reader.ReadString();
			if (value.Length > maxLength)
				throw new InvalidDataException("Build string exceeds limit");
			return value;
		}

		internal static List<string> ReadMaterials(BinaryReader reader)
		{
			int count = reader.ReadInt32();
			if (count <= 0 || count > BuildRequestValidator.MaxMaterialTagCount)
				throw new InvalidDataException("Invalid build material count");
			var values = new List<string>(count);
			for (int i = 0; i < count; i++)
				values.Add(ReadBoundedString(reader, BuildRequestValidator.MaxMaterialTagLength));
			return values;
		}
	}
}
