#if DEBUG
using System;
using System.IO;
using System.Linq;
using ONI_Together.Misc.World;

namespace ONI_Together.DebugTools.UnitTests
{
	public static class WorldSnapshotObservationTests
	{
		[UnitTest(
			name: "World grid seal is fixed-size immutable metadata",
			category: "Networking")]
		public static UnitTestResult GridSealIsFixedSizeImmutableMetadata()
		{
			byte[] sourceDigest = Digest(17);
			if (!SnapshotGridSeal.TryCreate(
				    SnapshotGridSeal.CurrentSchemaVersion,
				    width: 4,
				    height: 3,
				    cellCount: 12,
				    validCellCount: 10,
				    sourceDigest,
				    out SnapshotGridSeal seal))
				return UnitTestResult.Fail("Could not create a valid synthetic grid seal");

			string originalHex = seal.DigestHex;
			sourceDigest[0] ^= 0xff;
			byte[] copiedDigest = seal.CopyDigest();
			copiedDigest[1] ^= 0xff;
			if (seal.DigestHex != originalHex)
				return UnitTestResult.Fail(
					"The grid seal retained a mutable digest reference");

			using var stream = new MemoryStream();
			using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
				seal.Serialize(writer);
			const int expectedWireBytes =
				sizeof(byte) + sizeof(int) * 4 + SnapshotGridSeal.DigestLength;
			if (stream.Length != expectedWireBytes)
				return UnitTestResult.Fail(
					$"Grid seal wire size drifted: {stream.Length} != {expectedWireBytes}");
			stream.Position = 0;
			SnapshotGridSeal decoded;
			using (var reader = new BinaryReader(stream, System.Text.Encoding.UTF8, true))
				decoded = SnapshotGridSeal.Deserialize(reader);
			return seal.Matches(decoded)
				? UnitTestResult.Pass(
					"Grid seal is immutable, round-trips, and has a fixed metadata wire size")
				: UnitTestResult.Fail("Grid seal did not round-trip exactly");
		}

		[UnitTest(
			name: "World grid seal rejects malformed dimensions and digests",
			category: "Networking")]
		public static UnitTestResult GridSealRejectsMalformedMetadata()
		{
			bool badShape = SnapshotGridSeal.TryCreate(
				SnapshotGridSeal.CurrentSchemaVersion,
				width: 4,
				height: 3,
				cellCount: 11,
				validCellCount: 10,
				Digest(1),
				out _);
			bool badValidCount = SnapshotGridSeal.TryCreate(
				SnapshotGridSeal.CurrentSchemaVersion,
				width: 4,
				height: 3,
				cellCount: 12,
				validCellCount: 13,
				Digest(2),
				out _);
			bool badDigest = SnapshotGridSeal.TryCreate(
				SnapshotGridSeal.CurrentSchemaVersion,
				width: 4,
				height: 3,
				cellCount: 12,
				validCellCount: 10,
				new byte[SnapshotGridSeal.DigestLength - 1],
				out _);
			return !badShape && !badValidCount && !badDigest
				? UnitTestResult.Pass(
					"Grid seal fails closed on dimensions, valid-cell count, and digest length")
				: UnitTestResult.Fail("Malformed grid seal metadata was accepted");
		}

		[UnitTest(
			name: "World grid validation surface has no correction machinery",
			category: "Networking")]
		public static UnitTestResult GridSealSurfaceIsReadOnly()
		{
			string[] forbiddenFragments =
			{
				"Apply", "Correct", "Converge", "Modify", "Delete",
				"Queue", "Reconcile", "Repair", "Pump",
			};
			string[] methods = typeof(SnapshotGridSeal)
				.GetMethods(
					System.Reflection.BindingFlags.Static
					| System.Reflection.BindingFlags.Instance
					| System.Reflection.BindingFlags.Public
					| System.Reflection.BindingFlags.NonPublic)
				.Select(method => method.Name)
				.ToArray();
			string offender = methods.FirstOrDefault(name =>
				forbiddenFragments.Any(fragment =>
					name.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0));
			Type correctionSession =
				typeof(SnapshotGridSeal).Assembly.GetType(
					"ONI_Together.Misc.World.SnapshotGridObservationSession");
			Type correctionLimiter =
				typeof(SnapshotGridSeal).Assembly.GetType(
					"ONI_Together.Misc.World.SnapshotGridCorrectionLimiter");
			if (offender != null || correctionSession != null || correctionLimiter != null)
				return UnitTestResult.Fail(
					$"Grid correction surface remains: method={offender ?? "none"},"
					+ $"session={correctionSession != null},limiter={correctionLimiter != null}");
			return UnitTestResult.Pass(
				"Grid sidecar exposes capture, compare, and serialization only");
		}

		private static byte[] Digest(byte marker)
		{
			var digest = new byte[SnapshotGridSeal.DigestLength];
			for (int index = 0; index < digest.Length; index++)
				digest[index] = unchecked((byte)(marker + index));
			return digest;
		}
	}
}
#endif
