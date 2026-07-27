using System.IO;
using System.Text;

namespace ONI_Together.Networking.Packets.World
{
	internal static class ResearchSyncProtocol
	{
		internal const int MaxTechIdLength = 256;
		private static readonly UTF8Encoding StrictUtf8 = new(false, true);

		internal static void WriteId(BinaryWriter writer, string value, int maximum)
		{
			if (string.IsNullOrEmpty(value) || value.Length > maximum)
				throw new InvalidDataException("Invalid research identifier");
			byte[] bytes = StrictUtf8.GetBytes(value);
			if (bytes.Length > maximum * 4)
				throw new InvalidDataException("Research identifier exceeds byte limit");
			writer.Write(bytes.Length);
			writer.Write(bytes);
		}

		internal static string ReadId(BinaryReader reader, int maximum)
		{
			int byteCount = reader.ReadInt32();
			if (byteCount <= 0 || byteCount > maximum * 4)
				throw new InvalidDataException("Invalid research identifier byte length");
			byte[] bytes = reader.ReadBytes(byteCount);
			if (bytes.Length != byteCount)
				throw new EndOfStreamException("Truncated research identifier");
			string value = StrictUtf8.GetString(bytes);
			if (value.Length == 0 || value.Length > maximum)
				throw new InvalidDataException("Invalid research identifier");
			return value;
		}
	}
}
