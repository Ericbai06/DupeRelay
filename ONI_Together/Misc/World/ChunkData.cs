using System;
using System.IO;
using Shared.Profiling;

namespace ONI_Together.Misc.World
{
    public sealed class ChunkData
    {
        public int TileX;
        public int TileY;
        public int Width;
        public int Height;
        public ushort[] Tiles;
        public float[] Temperatures;
        public float[] Masses;
        public byte[] DiseaseIdx;
        public int[] DiseaseCount;

        public void Serialize(BinaryWriter writer)
        {
            using var _ = Profiler.Scope();
            if (writer == null)
                throw new ArgumentNullException(nameof(writer));
            int length = RequireCompleteCellData();
            writer.Write(TileX);
            writer.Write(TileY);
            writer.Write(Width);
            writer.Write(Height);
            writer.Write(length);
            for (int index = 0; index < length; index++)
            {
                writer.Write(Tiles[index]);
                writer.Write(Temperatures[index]);
                writer.Write(Masses[index]);
                writer.Write(DiseaseIdx[index]);
                writer.Write(DiseaseCount[index]);
            }
        }

        public void Deserialize(BinaryReader reader)
        {
            using var _ = Profiler.Scope();
            if (reader == null)
                throw new ArgumentNullException(nameof(reader));
            TileX = reader.ReadInt32();
            TileY = reader.ReadInt32();
            Width = reader.ReadInt32();
            Height = reader.ReadInt32();
            int length = reader.ReadInt32();
            if (Width < 0 || Height < 0 || length < 0
                || (long)Width * Height != length)
                throw new InvalidDataException(
                    "Snapshot chunk dimensions do not match its cell count.");
            Tiles = new ushort[length];
            Temperatures = new float[length];
            Masses = new float[length];
            DiseaseIdx = new byte[length];
            DiseaseCount = new int[length];
            for (int index = 0; index < length; index++)
            {
                Tiles[index] = reader.ReadUInt16();
                Temperatures[index] = reader.ReadSingle();
                Masses[index] = reader.ReadSingle();
                DiseaseIdx[index] = reader.ReadByte();
                DiseaseCount[index] = reader.ReadInt32();
            }
            RequireCompleteCellData();
        }

        public int RequireCompleteCellData()
        {
            long count = (long)Width * Height;
            if (Width < 0 || Height < 0 || count > int.MaxValue
                || Tiles?.Length != count || Temperatures?.Length != count
                || Masses?.Length != count || DiseaseIdx?.Length != count
                || DiseaseCount?.Length != count)
                throw new InvalidDataException(
                    "Snapshot chunk cell arrays are incomplete.");
            return (int)count;
        }
    }
}
