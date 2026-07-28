using System;
using System.IO;
using System.Text;

namespace ONI_Together.Networking.Packets.Architecture
{
	internal static class BoundedUtf8StringReader
	{
		private static readonly UTF8Encoding StrictUtf8 = new(false, true);

		internal static string Read(
			BinaryReader reader,
			int maxBytes,
			string fieldName)
		{
			if (reader == null)
				throw new ArgumentNullException(nameof(reader));
			if (maxBytes < 0)
				throw new ArgumentOutOfRangeException(nameof(maxBytes));
			int byteCount = ReadLength(reader, fieldName);
			if (byteCount > maxBytes)
				throw new InvalidDataException(
					$"{fieldName} exceeds {maxBytes} UTF-8 bytes");
			byte[] bytes = reader.ReadBytes(byteCount);
			if (bytes.Length != byteCount)
				throw new EndOfStreamException($"{fieldName} is truncated");
			try
			{
				return StrictUtf8.GetString(bytes);
			}
			catch (DecoderFallbackException exception)
			{
				throw new InvalidDataException(
					$"{fieldName} is not valid UTF-8", exception);
			}
		}

		private static int ReadLength(BinaryReader reader, string fieldName)
		{
			uint value = 0;
			for (int shift = 0; shift < 35; shift += 7)
			{
				byte current = reader.ReadByte();
				if (shift == 28 && (current & 0xf0) != 0)
					throw InvalidLength(fieldName);
				value |= (uint)(current & 0x7f) << shift;
				if ((current & 0x80) == 0)
				{
					if (value > int.MaxValue)
						throw InvalidLength(fieldName);
					return (int)value;
				}
			}
			throw InvalidLength(fieldName);
		}

		private static InvalidDataException InvalidLength(string fieldName)
			=> new($"Invalid {fieldName} UTF-8 byte length");
	}
}
