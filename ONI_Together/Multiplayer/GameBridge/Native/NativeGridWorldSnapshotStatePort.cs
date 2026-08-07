using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.Loading;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.GameBridge.Native.Simulation;

namespace ONI_Together.Multiplayer.GameBridge.Native
{
    public sealed class NativeGridWorldSnapshotStatePort :
        IReadOnlyWorldSnapshotStatePort
    {
        private const int SchemaVersion = 1;

        public string ContributorId => "native.world-grid/v1";
        public ImmutableDigest GridDigest => CaptureCanonicalState().Digest;

        public ImmutablePayload CaptureCanonicalState()
        {
            int width = Grid.WidthInCells;
            int height = Grid.HeightInCells;
            if (width <= 0 || height <= 0)
                throw new InvalidOperationException("Native grid dimensions are unavailable.");
            int cells = checked(width * height);
            IReadOnlyList<int> worlds = new NativeActiveSimulationWorldSource()
                .CaptureActiveWorldIds();
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(stream, Encoding.UTF8, true);
            writer.Write(SchemaVersion);
            writer.Write(width);
            writer.Write(height);
            WriteWorlds(writer, worlds);
            writer.Write(cells);
            for (int cell = 0; cell < cells; cell++)
                WriteCell(writer, cell);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        private static void WriteWorlds(
            BinaryWriter writer,
            IReadOnlyList<int> worlds)
        {
            if (worlds == null || worlds.Count == 0)
                throw new InvalidOperationException("Native has no active worlds to seal.");
            writer.Write(worlds.Count);
            foreach (int worldId in worlds)
                writer.Write(worldId);
        }

        private static void WriteCell(BinaryWriter writer, int cell)
        {
            bool valid = Grid.IsValidCell(cell);
            writer.Write(valid);
            if (!valid)
                return;
            writer.Write((int)Grid.WorldIdx[cell]);
            writer.Write((int)Grid.ElementIdx[cell]);
            writer.Write(Grid.Temperature[cell]);
            writer.Write(Grid.Mass[cell]);
            writer.Write((int)Grid.DiseaseIdx[cell]);
            writer.Write((int)Grid.DiseaseCount[cell]);
        }
    }
}
