using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace ONI_Together.Misc.World
{
	/// <summary>
	/// Fixed-size commitment to the native grid produced by the save loader.
	/// Capture and comparison are observation-only; no Sim message is emitted.
	/// </summary>
	internal readonly struct SnapshotGridSeal
	{
		internal const byte CurrentSchemaVersion = 1;
		internal const int DigestLength = 32;
		private const string HashDomain = "ONI_Together.grid.seal.v1";

		private readonly byte[] _digest;

		internal byte SchemaVersion { get; }
		internal int Width { get; }
		internal int Height { get; }
		internal int CellCount { get; }
		internal int ValidCellCount { get; }

		private SnapshotGridSeal(
			byte schemaVersion,
			int width,
			int height,
			int cellCount,
			int validCellCount,
			byte[] digest)
		{
			SchemaVersion = schemaVersion;
			Width = width;
			Height = height;
			CellCount = cellCount;
			ValidCellCount = validCellCount;
			_digest = digest == null ? null : (byte[])digest.Clone();
		}

		internal bool IsValid
			=> SchemaVersion == CurrentSchemaVersion
			   && Width > 0
			   && Height > 0
			   && CellCount > 0
			   && ValidCellCount > 0
			   && ValidCellCount <= CellCount
			   && (long)Width * Height == CellCount
			   && _digest?.Length == DigestLength;

		internal string DigestHex => FixedSealHash.ToLowerHex(_digest);

		internal byte[] CopyDigest()
			=> _digest?.Length == DigestLength
				? (byte[])_digest.Clone()
				: Array.Empty<byte>();

		internal bool Matches(SnapshotGridSeal other)
			=> IsValid
			   && other.IsValid
			   && SchemaVersion == other.SchemaVersion
			   && Width == other.Width
			   && Height == other.Height
			   && CellCount == other.CellCount
			   && ValidCellCount == other.ValidCellCount
			   && FixedSealHash.BytesEqual(_digest, other._digest);

		internal void Serialize(BinaryWriter writer)
		{
			if (writer == null)
				throw new ArgumentNullException(nameof(writer));
			if (!IsValid)
				throw new InvalidDataException("Invalid grid seal metadata");
			writer.Write(SchemaVersion);
			writer.Write(Width);
			writer.Write(Height);
			writer.Write(CellCount);
			writer.Write(ValidCellCount);
			writer.Write(_digest);
		}

		internal static SnapshotGridSeal Deserialize(BinaryReader reader)
		{
			if (reader == null)
				throw new ArgumentNullException(nameof(reader));
			var result = new SnapshotGridSeal(
				reader.ReadByte(),
				reader.ReadInt32(),
				reader.ReadInt32(),
				reader.ReadInt32(),
				reader.ReadInt32(),
				FixedSealHash.ReadDigest(reader));
			if (!result.IsValid)
				throw new InvalidDataException("Invalid grid seal metadata");
			return result;
		}

		internal static bool TryCreate(
			byte schemaVersion,
			int width,
			int height,
			int cellCount,
			int validCellCount,
			byte[] digest,
			out SnapshotGridSeal seal)
		{
			seal = new SnapshotGridSeal(
				schemaVersion,
				width,
				height,
				cellCount,
				validCellCount,
				digest);
			if (seal.IsValid)
				return true;
			seal = default;
			return false;
		}

		internal static bool TryCaptureCurrent(
			out SnapshotGridSeal seal, out string failure)
		{
			seal = default;
			failure = null;
			try
			{
				int width = Grid.WidthInCells;
				int height = Grid.HeightInCells;
				int cellCount = Grid.CellCount;
				if (width <= 0 || height <= 0 || cellCount <= 0
				    || (long)width * height != cellCount)
				{
					failure =
						"stage=grid_seal_capture,reason=invalid_dimensions,"
						+ $"width={width},height={height},cells={cellCount}";
					return false;
				}

				int validCellCount = 0;
				for (int cell = 0; cell < cellCount; cell++)
					if (Grid.IsValidCell(cell))
						validCellCount++;
				if (validCellCount <= 0)
				{
					failure =
						"stage=grid_seal_capture,reason=no_valid_cells";
					return false;
				}

				byte[] digest = FixedSealHash.Compute(writer =>
				{
					writer.Write(HashDomain);
					writer.Write(CurrentSchemaVersion);
					writer.Write(width);
					writer.Write(height);
					writer.Write(cellCount);
					writer.Write(validCellCount);
					for (int cell = 0; cell < cellCount; cell++)
					{
						bool valid = Grid.IsValidCell(cell);
						writer.Write(cell);
						writer.Write(valid);
						if (!valid)
							continue;
						float mass = Grid.Mass[cell];
						writer.Write(Grid.ElementIdx[cell]);
						writer.Write(FixedSealHash.NormalizeFloatBits(
							Grid.Damage[cell]));
						writer.Write(FixedSealHash.NormalizeFloatBits(mass));
						writer.Write(
							mass == 0f
								? 0
								: FixedSealHash.NormalizeFloatBits(
									Grid.Temperature[cell]));
						writer.Write(Grid.DiseaseIdx[cell]);
						writer.Write(Grid.DiseaseCount[cell]);
					}
				});
				return TryCreate(
					CurrentSchemaVersion,
					width,
					height,
					cellCount,
					validCellCount,
					digest,
					out seal);
			}
			catch (Exception exception)
			{
				failure =
					"stage=grid_seal_capture,reason=exception,"
					+ $"exceptionType={exception.GetType().FullName},"
					+ $"message={FixedSealHash.NormalizeDiagnostic(exception.Message)}";
				return false;
			}
		}

		internal bool TryMatchCurrent(out string failure)
		{
			failure = null;
			if (!IsValid)
			{
				failure =
					"stage=grid_seal_validation,reason=invalid_expected_seal";
				return false;
			}
			if (!TryCaptureCurrent(
				    out SnapshotGridSeal observed, out failure))
				return false;
			if (Matches(observed))
				return true;
			failure =
				"stage=grid_seal_validation,reason=commitment_mismatch,"
				+ $"expectedWidth={Width},actualWidth={observed.Width},"
				+ $"expectedHeight={Height},actualHeight={observed.Height},"
				+ $"expectedCells={CellCount},actualCells={observed.CellCount},"
				+ $"expectedValidCells={ValidCellCount},"
				+ $"actualValidCells={observed.ValidCellCount},"
				+ $"expectedSha256={DigestHex},"
				+ $"actualSha256={observed.DigestHex}";
			return false;
		}
	}

	internal static class FixedSealHash
	{
		internal static byte[] Compute(Action<BinaryWriter> write)
		{
			if (write == null)
				throw new ArgumentNullException(nameof(write));
			using SHA256 algorithm = SHA256.Create();
			using var crypto = new CryptoStream(
				Stream.Null, algorithm, CryptoStreamMode.Write);
			using (var writer = new BinaryWriter(
				       crypto, new UTF8Encoding(false, true), leaveOpen: true))
			{
				write(writer);
				writer.Flush();
			}
			crypto.FlushFinalBlock();
			return algorithm.Hash == null
				? throw new CryptographicException(
					"SHA-256 did not produce a digest")
				: (byte[])algorithm.Hash.Clone();
		}

		internal static byte[] ReadDigest(BinaryReader reader)
		{
			byte[] digest = reader.ReadBytes(SnapshotGridSeal.DigestLength);
			if (digest.Length != SnapshotGridSeal.DigestLength)
				throw new EndOfStreamException("Seal digest is truncated");
			return digest;
		}

		internal static bool BytesEqual(byte[] left, byte[] right)
		{
			if (left == null || right == null || left.Length != right.Length)
				return false;
			int difference = 0;
			for (int index = 0; index < left.Length; index++)
				difference |= left[index] ^ right[index];
			return difference == 0;
		}

		internal static string ToLowerHex(byte[] bytes)
		{
			if (bytes?.Length != SnapshotGridSeal.DigestLength)
				return string.Empty;
			var chars = new char[bytes.Length * 2];
			const string alphabet = "0123456789abcdef";
			for (int index = 0; index < bytes.Length; index++)
			{
				chars[index * 2] = alphabet[bytes[index] >> 4];
				chars[index * 2 + 1] = alphabet[bytes[index] & 0x0f];
			}
			return new string(chars);
		}

		internal static int NormalizeFloatBits(float value)
		{
			if (value == 0f)
				return 0;
			if (float.IsNaN(value))
				return unchecked((int)0x7fc00000);
			return BitConverter.ToInt32(BitConverter.GetBytes(value), 0);
		}

		internal static string NormalizeDiagnostic(string value)
			=> (value ?? string.Empty)
				.Replace('\r', ' ')
				.Replace('\n', ' ')
				.Replace(',', ';');
	}

	// Kept as a value-only compatibility helper for direct legacy tests.
	internal struct SnapshotGridCell : IEquatable<SnapshotGridCell>
	{
		internal int Cell;
		internal ushort ElementIdx;
		internal float Temperature;
		internal float Mass;
		internal byte DiseaseIdx;
		internal int DiseaseCount;

		internal SnapshotGridCell Normalized()
		{
			SnapshotGridCell normalized = this;
			if (normalized.Mass == 0f)
			{
				normalized.Mass = 0f;
				normalized.Temperature = 0f;
			}
			return normalized;
		}

		public bool Equals(SnapshotGridCell other)
			=> Cell == other.Cell
			   && ElementIdx == other.ElementIdx
			   && Temperature == other.Temperature
			   && Mass == other.Mass
			   && DiseaseIdx == other.DiseaseIdx
			   && DiseaseCount == other.DiseaseCount;

		public override bool Equals(object obj)
			=> obj is SnapshotGridCell other && Equals(other);

		public override int GetHashCode() => Cell;
	}

	internal static class SnapshotGridProviderBoundary
	{
		internal static bool TryInvoke<TInput, TResult>(
			string stage,
			Func<TInput, TResult> provider,
			TInput input,
			out TResult result,
			out string failure)
		{
			result = default;
			failure = null;
			if (provider == null)
			{
				failure = FormatFailure(
					stage,
					new ArgumentNullException(
						nameof(provider), "provider is unavailable"));
				return false;
			}
			try
			{
				result = provider(input);
				return true;
			}
			catch (Exception exception)
			{
				failure = FormatFailure(stage, exception);
				return false;
			}
		}

		internal static string FormatFailure(
			string stage, Exception exception)
		{
			string normalizedStage = FixedSealHash.NormalizeDiagnostic(
				string.IsNullOrWhiteSpace(stage) ? "unknown" : stage);
			string exceptionType = exception?.GetType().FullName
			                       ?? typeof(Exception).FullName;
			string message = FixedSealHash.NormalizeDiagnostic(
				exception?.Message ?? "provider threw without a message");
			return $"stage={normalizedStage},exceptionType={exceptionType},"
			       + $"message={message}";
		}
	}
}
