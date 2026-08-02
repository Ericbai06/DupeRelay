using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ONI_Together.Networking
{
	internal static class ProtocolCompatibility
	{
		private static string _modVersion;
		private static string _modBuildFingerprint;

		public static int GameBuild => checked((int)KleiVersion.ChangeList);

		public static string ModVersion
			=> _modVersion ??= ONI_Together.ModUpdater.Updater.GetFullVersion();

		public static string ModBuildFingerprint
			=> _modBuildFingerprint ??= ComputeAssemblyFingerprint();

		public static HashSet<string> ActiveDlcIds
			=> new(DlcManager.GetActiveDLCIds(), StringComparer.Ordinal);

		internal static string FormatDlcIds(IEnumerable<string> dlcIds)
		{
			string[] ids = (dlcIds ?? Array.Empty<string>())
				.Where(id => !string.IsNullOrEmpty(id))
				.Distinct(StringComparer.Ordinal)
				.OrderBy(id => id, StringComparer.Ordinal)
				.ToArray();
			return ids.Length == 0 ? "Base Game" : string.Join(", ", ids);
		}

		internal static string ComposeModFingerprint(
			int loadOrder,
			string staticId,
			string platform,
			string id,
			string version,
			string contentHash,
			string configHash)
		{
			return EncodeFingerprintPart(loadOrder.ToString(CultureInfo.InvariantCulture))
			       + EncodeFingerprintPart(staticId)
			       + EncodeFingerprintPart(platform)
			       + EncodeFingerprintPart(id)
			       + EncodeFingerprintPart(version)
			       + EncodeFingerprintPart(contentHash)
			       + EncodeFingerprintPart(configHash);
		}

		internal static string ComputeCanonicalDirectoryHash(string directory)
		{
			if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
				return string.Empty;

			string root = Path.GetFullPath(directory);
			string[] files = Directory.EnumerateFiles(
					root, "*", SearchOption.AllDirectories)
				.Where(path => !IsTransientModFile(path))
				.OrderBy(path => NormalizeRelativePath(root, path), StringComparer.Ordinal)
				.ToArray();
			using SHA256 sha = SHA256.Create();
			using var sink = new CryptoStream(Stream.Null, sha, CryptoStreamMode.Write);
			WriteCanonicalFiles(root, files, sink);
			sink.FlushFinalBlock();
			return BitConverter.ToString(sha.Hash)
				.Replace("-", string.Empty)
				.ToLowerInvariant();
		}

		internal static string GetModConfigDirectory(string contentPath, string staticId)
		{
			if (string.IsNullOrEmpty(contentPath) || string.IsNullOrEmpty(staticId))
				return string.Empty;

			DirectoryInfo current = new DirectoryInfo(Path.GetFullPath(contentPath));
			while (current != null
			       && !File.Exists(Path.Combine(current.FullName, "mods.json")))
				current = current.Parent;
			if (current == null)
				return string.Empty;

			string configRoot = Path.GetFullPath(
				Path.Combine(current.FullName, "config"));
			string candidate = Path.GetFullPath(
				Path.Combine(configRoot, staticId));
			return candidate.StartsWith(
				configRoot + Path.DirectorySeparatorChar,
				StringComparison.Ordinal)
				? candidate
				: string.Empty;
		}

		private static string ComputeAssemblyFingerprint()
		{
			string location = typeof(ProtocolCompatibility).Assembly.Location;
			if (string.IsNullOrEmpty(location) || !File.Exists(location))
				return string.Empty;

			using FileStream stream = File.OpenRead(location);
			using SHA256 sha = SHA256.Create();
			byte[] hash = sha.ComputeHash(stream);
			var result = new StringBuilder(hash.Length * 2);
			foreach (byte value in hash)
				result.Append(value.ToString("x2"));
			return result.ToString();
		}

		private static string EncodeFingerprintPart(string value)
		{
			value ??= string.Empty;
			return value.Length.ToString(CultureInfo.InvariantCulture) + ":" + value;
		}

		private static void WriteCanonicalFiles(
			string root, string[] files, Stream output)
		{
			using var writer = new BinaryWriter(output, Encoding.UTF8, true);
			foreach (string file in files)
			{
				writer.Write(NormalizeRelativePath(root, file));
				writer.Write(new FileInfo(file).Length);
				writer.Flush();
				using FileStream input = File.OpenRead(file);
				input.CopyTo(output);
			}
		}

		private static string NormalizeRelativePath(string root, string file)
			=> Path.GetRelativePath(root, file)
				.Replace(Path.DirectorySeparatorChar, '/');

		private static bool IsTransientModFile(string path)
		{
			string name = Path.GetFileName(path);
			string extension = Path.GetExtension(path);
			return string.Equals(name, ".DS_Store", StringComparison.OrdinalIgnoreCase)
			       || string.Equals(extension, ".pdb", StringComparison.OrdinalIgnoreCase)
			       || string.Equals(extension, ".log", StringComparison.OrdinalIgnoreCase)
			       || string.Equals(extension, ".tmp", StringComparison.OrdinalIgnoreCase)
			       || string.Equals(extension, ".bak", StringComparison.OrdinalIgnoreCase);
		}
	}
}
