using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using ONI_Together.Multiplayer.Common.Persistence;
using ONI_Together.Multiplayer.Common.Protocol;
using ONI_Together.Multiplayer.Common.Session;
using ONI_Together.Multiplayer.GameBridge.Composition;
using ONI_Together.Multiplayer.GameBridge.Simulation;
using ONI_Together.Multiplayer.Client;
using ONI_Together.Multiplayer.Host.Joining;

namespace ONI_Together.Multiplayer.Integration.Bootstrap
{
    public sealed class ProductionCodecFacts
    {
        public int SchemaVersion { get; }
        public int MaximumAuthorityFrameBytes { get; }
        public int MaximumCommandBytes { get; }
        public int MaximumProposalBytes { get; }
        public int MaximumReadyBytes { get; }
        public ImmutableDigest Fingerprint { get; }

        internal ProductionCodecFacts(ProductionProtocolCodecs codecs)
        {
            if (codecs == null) throw new ArgumentNullException(nameof(codecs));
            SchemaVersion = codecs.AuthorityEnvelope.SchemaVersion;
            ValidateSharedSchema(codecs, SchemaVersion);
            MaximumAuthorityFrameBytes = codecs.AuthorityEnvelope.MaximumFrameBytes;
            MaximumCommandBytes = codecs.Command.MaximumCommandBytes;
            MaximumProposalBytes = codecs.ClientIntentEnvelope.MaximumProposalBytes;
            MaximumReadyBytes = codecs.ReadyCommitted.MaximumMessageBytes;
            ValidateCapacities(codecs);
            Fingerprint = StableFingerprint.FromOrderedValues(new[]
            {
                SchemaVersion.ToString(CultureInfo.InvariantCulture),
                MaximumAuthorityFrameBytes.ToString(CultureInfo.InvariantCulture),
                MaximumCommandBytes.ToString(CultureInfo.InvariantCulture),
                MaximumProposalBytes.ToString(CultureInfo.InvariantCulture),
                codecs.ClientIntentEnvelope.MaximumEnvelopeBytes.ToString(
                    CultureInfo.InvariantCulture),
                MaximumReadyBytes.ToString(CultureInfo.InvariantCulture)
            });
        }

        private static void ValidateSharedSchema(
            ProductionProtocolCodecs codecs,
            int schemaVersion)
        {
            if (codecs.Command.SchemaVersion != schemaVersion
                || codecs.TickStart.SchemaVersion != schemaVersion
                || codecs.TickCompletion.SchemaVersion != schemaVersion
                || codecs.ClientIntentEnvelope.SchemaVersion != schemaVersion
                || codecs.ReadyPrepared.SchemaVersion != schemaVersion
                || codecs.ReadyPreparedAck.SchemaVersion != schemaVersion
                || codecs.ReadyCommitted.SchemaVersion != schemaVersion)
            {
                throw new InvalidOperationException(
                    "Production codecs do not share one canonical schema.");
            }
        }

        private static void ValidateCapacities(ProductionProtocolCodecs codecs)
        {
            if (codecs.TickStart.MaximumFrameBytes
                    != codecs.AuthorityEnvelope.MaximumFrameBytes
                || codecs.TickCompletion.MaximumFrameBytes
                    != codecs.AuthorityEnvelope.MaximumFrameBytes
                || codecs.ClientIntentEnvelope.MaximumEnvelopeBytes
                    > codecs.AuthorityEnvelope.MaximumFrameBytes
                || codecs.ReadyPrepared.MaximumMessageBytes
                    != codecs.ReadyCommitted.MaximumMessageBytes
                || codecs.ReadyPreparedAck.MaximumMessageBytes
                    != codecs.ReadyCommitted.MaximumMessageBytes)
            {
                throw new InvalidOperationException(
                    "Production codec capacities are not canonically coherent.");
            }
        }
    }

    public sealed class ProductionNativeRuntimeFacts
    {
        public string RuntimeTypeIdentity { get; }
        public Guid AssemblyModuleVersionId { get; }
        public IReadOnlyList<string> RegistrationSourceIds { get; }
        public ImmutableDigest Fingerprint { get; }

        internal ProductionNativeRuntimeFacts(IProductionNativeRuntime runtime)
        {
            if (runtime == null) throw new ArgumentNullException(nameof(runtime));
            Type runtimeType = runtime.GetType();
            if (runtimeType.Assembly != typeof(MultiplayerMod).Assembly
                || runtimeType.Assembly.ManifestModule.ModuleVersionId == Guid.Empty)
            {
                throw new InvalidOperationException(
                    "Native runtime must come from the exact loaded mod assembly.");
            }
            RuntimeTypeIdentity = runtimeType.AssemblyQualifiedName;
            AssemblyModuleVersionId = runtimeType.Assembly.ManifestModule.ModuleVersionId;
            string[] sourceIds = runtime.RegistrationSources?.SourceIds?.ToArray();
            if (sourceIds == null || sourceIds.Length == 0
                || sourceIds.Any(string.IsNullOrWhiteSpace)
                || sourceIds.Distinct(StringComparer.Ordinal).Count()
                    != sourceIds.Length)
            {
                throw new InvalidOperationException(
                    "Native runtime registration sources are incomplete.");
            }
            RegistrationSourceIds = Array.AsReadOnly(sourceIds);
            Fingerprint = StableFingerprint.FromOrderedValues(
                new[]
                {
                    RuntimeTypeIdentity,
                    AssemblyModuleVersionId.ToString("D")
                }.Concat(sourceIds));
        }
    }

    public sealed class ProductionDeterminismFacts
    {
        public int RandomAlgorithmVersion { get; }
        public int RandomSchemaVersion { get; }

        internal ProductionDeterminismFacts()
        {
            RandomAlgorithmVersion = RandomStreamState.XorShift64StarVersion;
            RandomSchemaVersion = RandomStreamId.CurrentSchemaVersion;
        }
    }

    public sealed class ProductionClientSessionCapacityFacts
    {
        private const int CommandCapacity = 4096;
        private const int JournalFrameCapacity = 4096;
        private const int PendingTickCapacity = 512;

        public int Commands => CommandCapacity;
        public int JournalFrames => JournalFrameCapacity;
        public int PendingTicks => PendingTickCapacity;
        public ClientSessionCapacities Capacities { get; }

        internal ProductionClientSessionCapacityFacts()
            => Capacities = new ClientSessionCapacities(
                CommandCapacity,
                JournalFrameCapacity,
                PendingTickCapacity);
    }

    public sealed class FrozenBootstrapPolicy
    {
        public ProductionBuildFacts BuildFacts { get; }
        public ProposalRegistryFingerprint ProposalRegistryFingerprint { get; }
        public SyncRegistryFingerprint ExecutionRegistryFingerprint { get; }
        public SyncRegistryFingerprint PlannerRegistryFingerprint { get; }
        public SyncRegistryFingerprint PatchRegistryFingerprint { get; }
        public ProductionCodecFacts CodecFacts { get; }
        public ProductionNativeRuntimeFacts NativeRuntimeFacts { get; }
        public ProductionDeterminismFacts Determinism { get; }
        public ProductionClientSessionCapacityFacts ClientSessionCapacities
            { get; }
        public SessionCapacities SessionCapacities { get; }
        public FrozenManifest Manifest { get; }

        private FrozenBootstrapPolicy(
            ProductionBuildFacts buildFacts,
            FrozenProductionCommandCatalog registries,
            ProductionProtocolCodecs codecs,
            IProductionNativeRuntime nativeRuntime,
            CanonicalControlExecutionSlot controlExecution)
        {
            BuildFacts = buildFacts
                ?? throw new ArgumentNullException(nameof(buildFacts));
            if (registries == null)
                throw new ArgumentNullException(nameof(registries));
            ValidateCatalogProvenance(
                registries,
                nativeRuntime,
                controlExecution);
            ProposalRegistryFingerprint = registries.Proposals.Fingerprint;
            ExecutionRegistryFingerprint = registries.Executions.Fingerprint;
            PlannerRegistryFingerprint = registries.Planners.Fingerprint;
            if (nativeRuntime.PatchRegistry == null)
                throw new InvalidOperationException(
                    "Native runtime patch registry is unavailable.");
            PatchRegistryFingerprint = nativeRuntime.PatchRegistry.Fingerprint;
            CodecFacts = new ProductionCodecFacts(codecs);
            NativeRuntimeFacts = new ProductionNativeRuntimeFacts(nativeRuntime);
            Determinism = new ProductionDeterminismFacts();
            ClientSessionCapacities = new ProductionClientSessionCapacityFacts();
            SessionCapacities = new SessionCapacities(
                CodecFacts.MaximumAuthorityFrameBytes,
                CodecFacts.MaximumCommandBytes,
                CodecFacts.MaximumProposalBytes,
                CodecFacts.MaximumReadyBytes);
            Manifest = new FrozenManifest(EncodeManifest());
            ReportManifestIdentity();
        }

        /// <summary>
        /// Writes the manifest and every identity that goes into it, once,
        /// at freeze time.
        /// </summary>
        /// <remarks>
        /// The admission gate compares the whole manifest as one opaque
        /// payload, so a refusal can only ever say "these bytes differ". That
        /// is true and useless: two machines running byte-identical DLLs
        /// against the same game build still got refused, and nothing on
        /// either side said which of the fourteen contributing identities had
        /// moved. This line is the other half of that refusal -- diff it
        /// between the two Player.log files and the divergent field names
        /// itself.
        /// </remarks>
        private void ReportManifestIdentity()
        {
            Diagnostics.ProductionLog.Log(
                "[frozen-manifest] digest=" + Manifest.Digest.ToHex()
                + " bytes=" + Manifest.Bytes.Length
                + " kleiBuild=" + BuildFacts.KleiBuild
                + " gameBuildId=" + BuildFacts.GameBuildId
                + " modSha256=" + BuildFacts.ModAssemblySha256.ToHex()
                + " modVersion=" + BuildFacts.ModVersion
                + " activeDlc=[" + string.Join(",", BuildFacts.ActiveDlcIds.ToArray())
                + "] gameAbi=" + BuildFacts.GameAbi.AssemblyIdentity
                + "/" + BuildFacts.GameAbi.ModuleVersionId.ToString("D")
                + " firstpassAbi=" + BuildFacts.GameFirstpassAbi.AssemblyIdentity
                + "/" + BuildFacts.GameFirstpassAbi.ModuleVersionId.ToString("D")
                + " proposals=" + ProposalRegistryFingerprint.Digest.ToHex()
                + " executions=" + ExecutionRegistryFingerprint.Digest.ToHex()
                + " planners=" + PlannerRegistryFingerprint.Digest.ToHex()
                + " patches=" + PatchRegistryFingerprint.Digest.ToHex()
                + " codecs=" + CodecFacts.Fingerprint.ToHex()
                + " nativeRuntime=" + NativeRuntimeFacts.Fingerprint.ToHex()
                + " nativeRuntimeType=" + NativeRuntimeFacts.RuntimeTypeIdentity
                + " nativeRuntimeMvid="
                + NativeRuntimeFacts.AssemblyModuleVersionId.ToString("D")
                + " registrationSources=["
                + string.Join(",", NativeRuntimeFacts.RegistrationSourceIds.ToArray())
                + "] random=" + Determinism.RandomAlgorithmVersion
                + "/" + Determinism.RandomSchemaVersion
                + " capacities=" + ClientSessionCapacities.Commands
                + "/" + ClientSessionCapacities.JournalFrames
                + "/" + ClientSessionCapacities.PendingTicks + ".");
        }

        internal static FrozenBootstrapPolicy Freeze(
            ProductionBuildFacts buildFacts,
            FrozenProductionCommandCatalog registries,
            ProductionProtocolCodecs codecs,
            IProductionNativeRuntime nativeRuntime,
            CanonicalControlExecutionSlot controlExecution)
            => new FrozenBootstrapPolicy(
                buildFacts,
                registries,
                codecs,
                nativeRuntime,
                controlExecution);

        private static void ValidateCatalogProvenance(
            FrozenProductionCommandCatalog registries,
            IProductionNativeRuntime nativeRuntime,
            CanonicalControlExecutionSlot controlExecution)
        {
            if (nativeRuntime == null)
                throw new ArgumentNullException(nameof(nativeRuntime));
            if (controlExecution == null)
                throw new ArgumentNullException(nameof(controlExecution));
            FrozenProductionCommandCatalog reproduced =
                new ProductionCommandCatalog(
                    nativeRuntime.RegistrationSources,
                    controlExecution).Freeze();
            if (!registries.Executions.Fingerprint.Equals(
                    reproduced.Executions.Fingerprint)
                || !registries.Proposals.Fingerprint.Equals(
                    reproduced.Proposals.Fingerprint)
                || !registries.Planners.Fingerprint.Equals(
                    reproduced.Planners.Fingerprint))
            {
                throw new InvalidOperationException(
                    "Frozen registries do not match the native runtime sources.");
            }
        }

        private ImmutablePayload EncodeManifest()
        {
            using var stream = new MemoryStream();
            using var writer = new BinaryWriter(
                stream, new UTF8Encoding(false, true), true);
            writer.Write(BuildFacts.KleiBuild);
            WriteString(writer, BuildFacts.GameBuildId);
            writer.Write(BuildFacts.GameAssemblySha256.ToArray());
            writer.Write(BuildFacts.ModAssemblySha256.ToArray());
            WriteString(writer, BuildFacts.ModVersion);
            writer.Write(BuildFacts.ActiveDlcIds.Count);
            foreach (string activeDlcId in BuildFacts.ActiveDlcIds)
                WriteString(writer, activeDlcId);
            WriteString(writer, BuildFacts.GameAbi.AssemblyIdentity);
            writer.Write(BuildFacts.GameAbi.ModuleVersionId.ToByteArray());
            WriteString(writer, BuildFacts.GameFirstpassAbi.AssemblyIdentity);
            writer.Write(BuildFacts.GameFirstpassAbi.ModuleVersionId.ToByteArray());
            writer.Write(BuildFacts.GameFirstpassAbi.AssemblySha256.ToArray());
            writer.Write(ProposalRegistryFingerprint.Digest.ToArray());
            writer.Write(ExecutionRegistryFingerprint.Digest.ToArray());
            writer.Write(PlannerRegistryFingerprint.Digest.ToArray());
            writer.Write(PatchRegistryFingerprint.Digest.ToArray());
            writer.Write(CodecFacts.Fingerprint.ToArray());
            writer.Write(NativeRuntimeFacts.Fingerprint.ToArray());
            writer.Write(Determinism.RandomAlgorithmVersion);
            writer.Write(Determinism.RandomSchemaVersion);
            writer.Write(ClientSessionCapacities.Commands);
            writer.Write(ClientSessionCapacities.JournalFrames);
            writer.Write(ClientSessionCapacities.PendingTicks);
            writer.Flush();
            return new ImmutablePayload(stream.ToArray());
        }

        private static void WriteString(BinaryWriter writer, string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException(
                    "Canonical manifest identity is unavailable.");
            byte[] bytes = new UTF8Encoding(false, true).GetBytes(value);
            writer.Write(bytes.Length);
            writer.Write(bytes);
        }
    }
}
