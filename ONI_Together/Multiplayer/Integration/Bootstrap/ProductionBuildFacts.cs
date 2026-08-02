using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.GameBridge.U59.Harmony;
using ONI_Together.Multiplayer.GameBridge.U59.Simulation;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed class U59AbiFacts
    {
        public string AssemblyIdentity { get; }
        public Guid ModuleVersionId { get; }
        public ImmutableDigest AssemblySha256 { get; }

        internal U59AbiFacts(
            string assemblyIdentity,
            Guid moduleVersionId,
            ImmutableDigest assemblySha256)
        {
            if (string.IsNullOrWhiteSpace(assemblyIdentity))
                throw new ArgumentException(
                    "U59 assembly identity is required.", nameof(assemblyIdentity));
            if (moduleVersionId == Guid.Empty)
                throw new ArgumentException(
                    "U59 module version id is required.", nameof(moduleVersionId));
            AssemblySha256 = assemblySha256
                ?? throw new ArgumentNullException(nameof(assemblySha256));
            if (!string.Equals(
                    AssemblySha256.ToHex(),
                    U59HarmonyTargetCatalog.U59AssemblySha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The loaded Assembly-CSharp binary does not match the exact U59 ABI.");
            }
            AssemblyIdentity = assemblyIdentity;
            ModuleVersionId = moduleVersionId;
        }
    }

    public sealed class U59FirstpassAbiFacts
    {
        public string AssemblyIdentity { get; }
        public Guid ModuleVersionId { get; }
        public ImmutableDigest AssemblySha256 { get; }

        internal U59FirstpassAbiFacts(
            string assemblyIdentity,
            Guid moduleVersionId,
            ImmutableDigest assemblySha256)
        {
            if (string.IsNullOrWhiteSpace(assemblyIdentity))
                throw new ArgumentException(
                    "U59 firstpass assembly identity is required.",
                    nameof(assemblyIdentity));
            if (moduleVersionId == Guid.Empty)
                throw new ArgumentException(
                    "U59 firstpass module version id is required.",
                    nameof(moduleVersionId));
            AssemblySha256 = assemblySha256
                ?? throw new ArgumentNullException(nameof(assemblySha256));
            if (!string.Equals(
                    AssemblySha256.ToHex(),
                    U59CanonicalSimulationStatePort.U59FirstpassAssemblySha256,
                    StringComparison.Ordinal))
            {
                throw new InvalidOperationException(
                    "The loaded Assembly-CSharp-firstpass binary does not match the exact U59 ABI.");
            }
            AssemblyIdentity = assemblyIdentity;
            ModuleVersionId = moduleVersionId;
        }
    }

    public sealed class ProductionBuildFacts
    {
        public long KleiBuild { get; }
        public string GameBuildId { get; }
        public ImmutableDigest GameAssemblySha256 { get; }
        public ImmutableDigest ModAssemblySha256 { get; }
        public string ModVersion { get; }
        public IReadOnlyList<string> ActiveDlcIds { get; }
        public U59AbiFacts U59Abi { get; }
        public U59FirstpassAbiFacts U59FirstpassAbi { get; }

        private ProductionBuildFacts(
            ProductionAssemblyFacts assemblies,
            ProductionContentFacts content,
            U59AbiFacts u59Abi,
            U59FirstpassAbiFacts u59FirstpassAbi)
        {
            if (assemblies == null)
                throw new ArgumentNullException(nameof(assemblies));
            if (content == null)
                throw new ArgumentNullException(nameof(content));
            GameAssemblySha256 = assemblies.GameSha256;
            ModAssemblySha256 = assemblies.ModSha256;
            if (GameAssemblySha256.Equals(ModAssemblySha256))
                throw new ArgumentException(
                    "Game and mod assembly identities must be distinct.",
                    nameof(assemblies));
            U59Abi = u59Abi ?? throw new ArgumentNullException(nameof(u59Abi));
            if (!ReferenceEquals(GameAssemblySha256, U59Abi.AssemblySha256))
                throw new ArgumentException(
                    "U59 ABI facts must retain the exact game assembly digest.",
                    nameof(u59Abi));
            U59FirstpassAbi = u59FirstpassAbi
                ?? throw new ArgumentNullException(nameof(u59FirstpassAbi));

            KleiBuild = content.KleiBuild;
            GameBuildId = KleiBuild.ToString(CultureInfo.InvariantCulture)
                + "/" + GameAssemblySha256.ToHex();
            ModVersion = content.ModVersion;
            ActiveDlcIds = Array.AsReadOnly((string[])content.ActiveDlcIds.Clone());
        }

        public static ProductionBuildFacts Capture()
            => Capture(ReadActiveDlcIds());

        public static ProductionBuildFacts Capture(
            IReadOnlyList<string> activeDlcIds)
        {
            string[] canonicalDlcIds = RequireCanonicalDlcIds(activeDlcIds);
            Assembly gameAssembly = typeof(Game).Assembly;
            Assembly firstpassAssembly = typeof(StateMachineUpdater).Assembly;
            Assembly modAssembly = typeof(MultiplayerMod).Assembly;
            if (ReferenceEquals(gameAssembly, firstpassAssembly)
                || ReferenceEquals(gameAssembly, modAssembly)
                || ReferenceEquals(firstpassAssembly, modAssembly))
                throw new InvalidOperationException(
                    "U59 game, firstpass and mod code must come from distinct assemblies.");

            ImmutableDigest gameHash = HashAssembly(gameAssembly, "game");
            ImmutableDigest firstpassHash = HashAssembly(
                firstpassAssembly, "game firstpass");
            ImmutableDigest modHash = HashAssembly(modAssembly, "mod");
            string modVersion = modAssembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;
            if (string.IsNullOrWhiteSpace(modVersion))
                throw new InvalidOperationException(
                    "The loaded mod assembly has no informational version.");

            U59HarmonyTargetCatalog.Create();
            var abi = new U59AbiFacts(
                gameAssembly.FullName,
                gameAssembly.ManifestModule.ModuleVersionId,
                gameHash);
            var firstpassAbi = new U59FirstpassAbiFacts(
                firstpassAssembly.FullName,
                firstpassAssembly.ManifestModule.ModuleVersionId,
                firstpassHash);
            return new ProductionBuildFacts(
                new ProductionAssemblyFacts(gameHash, modHash),
                new ProductionContentFacts(
                    checked((long)KleiVersion.ChangeList),
                    modVersion.Trim(),
                    canonicalDlcIds),
                abi,
                firstpassAbi);
        }

        private static string[] ReadActiveDlcIds()
            => (DlcManager.GetActiveDLCIds()
                    ?? throw new InvalidOperationException(
                        "Klei did not provide the active DLC identifier set."))
                .Select(id => id?.Trim())
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToArray();

        private static string[] RequireCanonicalDlcIds(
            IReadOnlyList<string> activeDlcIds)
        {
            if (activeDlcIds == null)
                throw new ArgumentNullException(nameof(activeDlcIds));
            string[] canonical = activeDlcIds.ToArray();
            if (canonical.Any(string.IsNullOrWhiteSpace)
                || canonical.Any(id => !string.Equals(
                    id, id.Trim(), StringComparison.Ordinal))
                || canonical.Distinct(StringComparer.Ordinal).Count()
                    != canonical.Length
                || !canonical.SequenceEqual(
                    canonical.OrderBy(id => id, StringComparer.Ordinal),
                    StringComparer.Ordinal))
            {
                throw new ArgumentException(
                    "Explicit active DLC identifiers must already be trimmed, sorted and unique.",
                    nameof(activeDlcIds));
            }
            return canonical;
        }

        private static ImmutableDigest HashAssembly(
            Assembly assembly,
            string assemblyRole)
        {
            string path = assembly?.Location;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                throw new InvalidOperationException(
                    "The loaded " + assemblyRole + " assembly file is unavailable.");
            using FileStream input = File.OpenRead(path);
            using SHA256 sha256 = SHA256.Create();
            return new ImmutableDigest(sha256.ComputeHash(input));
        }

        private sealed class ProductionAssemblyFacts
        {
            internal ImmutableDigest GameSha256 { get; }
            internal ImmutableDigest ModSha256 { get; }

            internal ProductionAssemblyFacts(
                ImmutableDigest gameSha256,
                ImmutableDigest modSha256)
            {
                GameSha256 = gameSha256
                    ?? throw new ArgumentNullException(nameof(gameSha256));
                ModSha256 = modSha256
                    ?? throw new ArgumentNullException(nameof(modSha256));
            }
        }

        private sealed class ProductionContentFacts
        {
            internal long KleiBuild { get; }
            internal string ModVersion { get; }
            internal string[] ActiveDlcIds { get; }

            internal ProductionContentFacts(
                long kleiBuild,
                string modVersion,
                string[] activeDlcIds)
            {
                if (kleiBuild <= 0)
                    throw new ArgumentOutOfRangeException(nameof(kleiBuild));
                if (string.IsNullOrWhiteSpace(modVersion))
                    throw new ArgumentException(
                        "Exact mod version is required.", nameof(modVersion));
                if (activeDlcIds == null)
                    throw new ArgumentNullException(nameof(activeDlcIds));
                if (activeDlcIds.Any(string.IsNullOrWhiteSpace)
                    || activeDlcIds.Distinct(StringComparer.Ordinal).Count()
                        != activeDlcIds.Length)
                {
                    throw new ArgumentException(
                        "Active DLC identifiers must be canonical and unique.",
                        nameof(activeDlcIds));
                }
                KleiBuild = kleiBuild;
                ModVersion = modVersion;
                ActiveDlcIds = (string[])activeDlcIds.Clone();
            }
        }
    }
}
