using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class ReleaseAssemblyAudit
{
    private const int ResultSchemaVersion = 4;
    private const string ResultKind =
        "oni-together-release-assembly-audit-result";
    private const int RequiredProtocolVersion = 14;
    private static readonly Version RequiredAssemblyVersion = new(1, 10, 13, 0);
    private const int MaxEmbeddedResourceScanBytes = 16 * 1024 * 1024;
    private const string ProtocolCompatibilityType =
        "ONI_Together.Multiplayer.Common.Protocol.ProtocolCompatibility";
    private const string ProtocolVersionField = "Current";
    private const string LegacyPacketInterface =
        "ONI_Together.Networking.Packets.Architecture.IPacket";
    private static readonly string[] RequiredManagedAssemblies =
    [
        "Assembly-CSharp.dll",
        "Assembly-CSharp-firstpass.dll",
    ];

    private static readonly string[] RequiredManifestTypes =
    [
        "ONI_Together.Multiplayer.Common.Session.FrozenManifest",
        "ONI_Together.Multiplayer.Common.Syncing.ProposalRegistry",
        "ONI_Together.Multiplayer.Common.Syncing.SyncRegistry",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeAssignmentProposalIngress",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeBreathRecoveryClockPatch",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeBuildingEnabledPolicyApi",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeCarriedTrackerClockPatch",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeCraftedPickupIdentityPatch",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeDuplicantPolicyApi",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeFabricatorProposalIngress",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeFilterDockProposalIngress",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeReceptacleProposalIngress",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSerializationTemperatureCachePatch",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSkillMasteryProposalIngress",
        "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeUprootProposalIngress",
        "ONI_Together.Multiplayer.GameBridge.Native.Simulation.CanonicalCarriedTrackerClock",
        "ONI_Together.Multiplayer.GameBridge.Native.Simulation.CanonicalOxygenAirTimer",
        "ONI_Together.Multiplayer.GameBridge.Native.Social.NativeSkillMasteryPlanningPort",
        "ONI_Together.Multiplayer.GameBridge.Native.World.NativeFabricatorQueuePolicy",
        "ONI_Together.Multiplayer.Integration.Bootstrap.FrozenProductionCommandCatalog",
        "ONI_Together.Multiplayer.Integration.Transport.WirePayload",
    ];

    internal static string[] CopyRequiredManifestTypesForFixture()
        => RequiredManifestTypes.ToArray();

    internal static int RunCli(
        IReadOnlyList<string> args,
        TextWriter output,
        TextWriter error)
    {
        if (args.Count != 9 || args[1] != "--assembly" ||
            args[3] != "--marker-file" || args[5] != "--managed-dir" ||
            args[7] != "--dependency-set-digest" ||
            string.IsNullOrWhiteSpace(args[2]) ||
            string.IsNullOrWhiteSpace(args[4]) ||
            string.IsNullOrWhiteSpace(args[6]) ||
            !IsSha256(args[8]))
        {
            error.WriteLine(
                "usage: release-audit --assembly <path> " +
                "--marker-file <path> --managed-dir <path> " +
                "--dependency-set-digest <sha256:digest>");
            return 2;
        }

        string path = Path.GetFullPath(args[2]);
        if (!File.Exists(path))
        {
            error.WriteLine($"release assembly does not exist: {path}");
            return 2;
        }

        string managedDirectory = Path.GetFullPath(args[6]);
        if (!Directory.Exists(managedDirectory))
        {
            error.WriteLine(
                $"ONI Managed directory does not exist: {managedDirectory}");
            return 2;
        }
        foreach (string assemblyName in RequiredManagedAssemblies)
        {
            string dependency = Path.Combine(managedDirectory, assemblyName);
            if (!File.Exists(dependency))
            {
                error.WriteLine(
                    $"required ONI Managed assembly does not exist: {dependency}");
                return 2;
            }
        }

        if (!TryReadMarkerSet(args[4], out MarkerSet markers, out string failure))
        {
            error.WriteLine(failure);
            return 2;
        }

        ReleaseDependencySet dependencySet;
        IReadOnlyList<ManagedAssemblyFile> mergedClosure;
        try
        {
            dependencySet = ReleaseDependencyClosure.Capture(managedDirectory);
            mergedClosure = ReleaseDependencyClosure.CaptureExternalClosure(
                path, managedDirectory);
        }
        catch (InvalidDataException exception)
        {
            error.WriteLine(
                $"release managed dependency closure failed: {exception.Message}");
            return 2;
        }
        string[] dependencyAssemblies = dependencySet.Files
            .Select(file => file.AssemblyIdentity.FullName)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] mergedDependencyAssemblies = mergedClosure
            .Select(file => file.AssemblyIdentity.FullName)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string mergedDependencyClosureDigest =
            ReleaseDependencyClosure.ComputeFileSetDigest(mergedClosure);

        using var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(managedDirectory);
        AssemblyDefinition assembly;
        try
        {
            assembly = AssemblyDefinition.ReadAssembly(
                path,
                new ReaderParameters { AssemblyResolver = resolver });
        }
        catch (AssemblyResolutionException exception)
        {
            error.WriteLine(
                $"release assembly dependency resolution failed: {exception.Message}");
            return 2;
        }
        using (assembly)
        {
        TypeDefinition[] types = AllTypes(assembly.MainModule.Types).ToArray();
        int? protocolVersion = ReadProtocolVersion(types);
        string[] matchedManifestTypes = RequiredManifestTypes
            .Where(required => types.Any(type => type.FullName == required))
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] missingManifestTypes = RequiredManifestTypes
            .Except(matchedManifestTypes, StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] legacyPacketTypes = types
            .Where(type => !type.IsInterface && !type.IsAbstract)
            .Where(type => Implements(type, LegacyPacketInterface))
            .Select(type => type.FullName)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Resource[] assemblyResources = assembly.MainModule.Resources.ToArray();
        string[] resources = assemblyResources
            .Select(resource => resource.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] nonEmbeddedResources = assemblyResources
            .Where(resource => resource is not EmbeddedResource)
            .Select(resource => resource.Name)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] forbiddenReleaseTypes = types
            .Select(type => type.FullName)
            .Where(markers.Contains)
            .Order(StringComparer.Ordinal)
            .ToArray();
        string[] forbiddenStringArtifacts = FindForbiddenStrings(types, markers);
        string[] forbiddenReleaseSymbols = FindForbiddenSymbols(
            assembly, path, types, assemblyResources, markers);

        bool success = dependencySet.Digest == args[8] &&
                       protocolVersion == RequiredProtocolVersion &&
                       assembly.Name.Version == RequiredAssemblyVersion &&
                       missingManifestTypes.Length == 0 &&
                       legacyPacketTypes.Length == 0 &&
                       nonEmbeddedResources.Length == 0 &&
                       forbiddenReleaseTypes.Length == 0 &&
                       forbiddenStringArtifacts.Length == 0 &&
                       forbiddenReleaseSymbols.Length == 0;
        output.WriteLine(JsonSerializer.Serialize(new
        {
            schemaVersion = ResultSchemaVersion,
            kind = ResultKind,
            success,
            protocolVersion,
            requiredProtocolVersion = RequiredProtocolVersion,
            assemblyVersion = assembly.Name.Version?.ToString() ?? string.Empty,
            forbiddenMarkerSetSha256 = markers.Sha256,
            requiredManifestTypes = RequiredManifestTypes,
            matchedManifestTypes,
            missingManifestTypes,
            legacyPacketTypes,
            resources,
            nonEmbeddedResources,
            forbiddenReleaseTypes,
            forbiddenStringArtifacts,
            forbiddenReleaseSymbols,
            dependencySetDigest = dependencySet.Digest,
            dependencyAssemblies,
            mergedDependencyClosureDigest,
            mergedDependencyAssemblies,
        }));
            return success ? 0 : 1;
        }
    }

    private static IEnumerable<TypeDefinition> AllTypes(
        IEnumerable<TypeDefinition> roots)
    {
        foreach (TypeDefinition type in roots)
        {
            yield return type;
            foreach (TypeDefinition nested in AllTypes(type.NestedTypes))
                yield return nested;
        }
    }

    private static bool Implements(TypeDefinition type, string interfaceName)
    {
        var visited = new HashSet<string>(StringComparer.Ordinal);
        TypeDefinition? current = type;
        while (current != null && visited.Add(current.FullName))
        {
            if (current.Interfaces.Any(candidate =>
                    candidate.InterfaceType.FullName == interfaceName))
                return true;
            try
            {
                current = current.BaseType?.Resolve();
            }
            catch (AssemblyResolutionException)
            {
                current = null;
            }
        }
        return false;
    }

    private static int? ReadProtocolVersion(IEnumerable<TypeDefinition> types)
    {
        TypeDefinition? compatibility = types.FirstOrDefault(type =>
            string.Equals(type.FullName, ProtocolCompatibilityType,
                StringComparison.Ordinal));
        FieldDefinition? field = compatibility?.Fields.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, ProtocolVersionField,
                StringComparison.Ordinal));
        return field?.HasConstant == true && field.Constant is int value
            ? value
            : null;
    }

    private static string[] FindForbiddenStrings(
        IEnumerable<TypeDefinition> types, MarkerSet markers)
    {
        return types
            .SelectMany(type => type.Methods)
            .Where(method => method.HasBody)
            .SelectMany(method => method.Body.Instructions
                .Where(instruction =>
                    instruction.OpCode.Code == Code.Ldstr &&
                    instruction.Operand is string value &&
                    markers.Contains(value))
                .Select(instruction =>
                    $"{method.FullName}: {instruction.Operand}"))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string[] FindForbiddenSymbols(
        AssemblyDefinition assembly,
        string assemblyPath,
        IReadOnlyList<TypeDefinition> types,
        IReadOnlyList<Resource> resources,
        MarkerSet markers)
    {
        var evidence = new SortedSet<string>(StringComparer.Ordinal);
        ScanText(evidence, "assembly", assembly.Name.Name, markers);
        ScanText(evidence, "module", assembly.MainModule.Name, markers);
        foreach (TypeDefinition type in types)
        {
            ScanText(evidence, "type", type.FullName, markers);
            ScanCustomAttributes(evidence, type.FullName, type.CustomAttributes,
                markers);
            foreach (FieldDefinition field in type.Fields)
            {
                ScanText(evidence, "field", field.FullName, markers);
                ScanText(evidence, "field type", field.FieldType.FullName, markers);
                ScanCustomAttributes(evidence, field.FullName,
                    field.CustomAttributes, markers);
            }
            foreach (PropertyDefinition property in type.Properties)
            {
                ScanText(evidence, "property", property.FullName, markers);
                ScanText(evidence, "property type", property.PropertyType.FullName,
                    markers);
                ScanCustomAttributes(evidence, property.FullName,
                    property.CustomAttributes, markers);
            }
            foreach (MethodDefinition method in type.Methods)
            {
                ScanText(evidence, "method", method.FullName, markers);
                ScanText(evidence, "return type", method.ReturnType.FullName, markers);
                foreach (ParameterDefinition parameter in method.Parameters)
                {
                    ScanText(evidence, "parameter", parameter.Name ?? string.Empty,
                        markers);
                    ScanText(evidence, "parameter type",
                        parameter.ParameterType.FullName, markers);
                }
                ScanCustomAttributes(evidence, method.FullName,
                    method.CustomAttributes, markers);
            }
        }
        foreach (TypeReference reference in assembly.MainModule.GetTypeReferences())
            ScanText(evidence, "type reference", reference.FullName, markers);
        foreach (MemberReference reference in assembly.MainModule.GetMemberReferences())
            ScanText(evidence, "member reference", reference.FullName, markers);
        foreach (Resource resource in resources)
        {
            ScanText(evidence, "resource", resource.Name, markers);
            if (resource is EmbeddedResource embedded)
                ScanEmbeddedResource(evidence, embedded, markers);
        }
        ScanAssemblyBytes(evidence, assemblyPath, markers);
        return evidence.ToArray();
    }

    private static void ScanAssemblyBytes(
        ISet<string> evidence,
        string path,
        MarkerSet markers)
    {
        byte[] payload = File.ReadAllBytes(path);
        foreach (string marker in markers.Values)
        {
            if (ContainsAsciiIgnoreCase(payload, marker) ||
                ContainsUtf16IgnoreCase(payload, marker))
                evidence.Add($"assembly bytes {Path.GetFileName(path)}: {marker}");
        }
    }

    private static void ScanCustomAttributes(
        ISet<string> evidence,
        string subject,
        IEnumerable<CustomAttribute> attributes,
        MarkerSet markers)
    {
        foreach (CustomAttribute attribute in attributes)
        {
            ScanText(evidence, $"attribute on {subject}",
                attribute.AttributeType.FullName, markers);
            foreach (CustomAttributeArgument argument in attribute.ConstructorArguments)
                if (argument.Value is string value)
                    ScanText(evidence, $"attribute value on {subject}", value,
                        markers);
        }
    }

    private static void ScanEmbeddedResource(
        ISet<string> evidence,
        EmbeddedResource resource,
        MarkerSet markers)
    {
        using Stream stream = resource.GetResourceStream();
        if (stream.Length > MaxEmbeddedResourceScanBytes)
        {
            evidence.Add($"resource too large to audit: {resource.Name}");
            return;
        }
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        byte[] payload = memory.ToArray();
        foreach (string marker in markers.Values)
        {
            if (ContainsAsciiIgnoreCase(payload, marker) ||
                ContainsUtf16IgnoreCase(payload, marker))
                evidence.Add($"resource bytes {resource.Name}: {marker}");
        }
    }

    private static bool ContainsAsciiIgnoreCase(
        ReadOnlySpan<byte> bytes,
        string marker)
    {
        byte[] expected = Encoding.UTF8.GetBytes(marker.ToLowerInvariant());
        for (int offset = 0; offset <= bytes.Length - expected.Length; offset++)
        {
            int index = 0;
            for (; index < expected.Length; index++)
                if (ToLowerAscii(bytes[offset + index]) != expected[index])
                    break;
            if (index == expected.Length)
                return true;
        }
        return false;
    }

    private static bool ContainsUtf16IgnoreCase(
        ReadOnlySpan<byte> bytes,
        string marker)
    {
        byte[] expected = Encoding.Unicode.GetBytes(marker.ToLowerInvariant());
        for (int offset = 0; offset <= bytes.Length - expected.Length; offset++)
        {
            int index = 0;
            for (; index < expected.Length; index += 2)
                if (ToLowerAscii(bytes[offset + index]) != expected[index] ||
                    bytes[offset + index + 1] != expected[index + 1])
                    break;
            if (index == expected.Length)
                return true;
        }
        return false;
    }

    private static byte ToLowerAscii(byte value)
        => value is >= (byte)'A' and <= (byte)'Z'
            ? (byte)(value + ('a' - 'A'))
            : value;

    private static void ScanText(
        ISet<string> evidence,
        string subject,
        string value,
        MarkerSet markers)
    {
        foreach (string marker in markers.Values)
            if (value.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                evidence.Add($"{subject}: {value} [{marker}]");
                return;
            }
    }

    private static bool TryReadMarkerSet(
        string path,
        out MarkerSet markers,
        out string failure)
    {
        markers = null!;
        failure = string.Empty;
        try
        {
            byte[] payload = File.ReadAllBytes(Path.GetFullPath(path));
            string[] values = Encoding.UTF8.GetString(payload)
                .TrimStart('\uFEFF')
                .Split(new[] { "\r\n", "\n" }, StringSplitOptions.None)
                .Select(value => value.Trim())
                .Where(value => value.Length > 0)
                .ToArray();
            if (values.Length == 0 || values.Distinct(
                    StringComparer.OrdinalIgnoreCase).Count() != values.Length)
            {
                failure = "release forbidden-marker file is empty or has duplicates";
                return false;
            }
            markers = new MarkerSet(values, "sha256:" +
                Convert.ToHexString(SHA256.HashData(payload)).ToLowerInvariant());
            return true;
        }
        catch (Exception exception) when (exception is IOException ||
            exception is UnauthorizedAccessException ||
            exception is ArgumentException)
        {
            failure = "release forbidden-marker file is unavailable";
            return false;
        }
    }

    private static bool IsSha256(string value)
        => value.StartsWith("sha256:", StringComparison.Ordinal) &&
           value.Length == 71 && value[7..].All(character =>
               character is >= '0' and <= '9' or >= 'a' and <= 'f');

    private sealed class MarkerSet
    {
        internal MarkerSet(string[] values, string sha256)
        {
            Values = values;
            Sha256 = sha256;
        }

        internal string[] Values { get; }
        internal string Sha256 { get; }

        internal bool Contains(string value)
            => Values.Any(marker => value.Contains(marker,
                StringComparison.OrdinalIgnoreCase));
    }
}
