using System.Text;
using System.Text.Json;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class ReleaseAssemblyAuditFixtureTests
{
    private const string FixtureCommand = "release-audit-fixture";
    private const string GenericDebugToolsMarker = "DebugTools";
    private const string ResultKind =
        "oni-together-release-assembly-audit-result";
    private const string LegacyPacketInterface =
        "ONI_Together.Networking.Packets.Architecture.IPacket";

    private enum ManagedDirectoryMode
    {
        Complete,
        Missing,
        Incomplete,
    }

    private static readonly string[] ExpectedResultKeys =
    [
        "assemblyVersion",
        "dependencyAssemblies",
        "dependencySetDigest",
        "forbiddenMarkerSetSha256",
        "forbiddenReleaseSymbols",
        "forbiddenReleaseTypes",
        "forbiddenStringArtifacts",
        "kind",
        "legacyPacketTypes",
        "matchedManifestTypes",
        "mergedDependencyAssemblies",
        "mergedDependencyClosureDigest",
        "missingManifestTypes",
        "nonEmbeddedResources",
        "protocolVersion",
        "requiredManifestTypes",
        "requiredProtocolVersion",
        "resources",
        "schemaVersion",
        "success",
    ];

    internal static int Run(
        IReadOnlyList<string> args, TextWriter output, TextWriter error)
    {
        if (args.Count != 1 || !string.Equals(args[0], FixtureCommand,
                StringComparison.OrdinalIgnoreCase))
        {
            error.WriteLine($"usage: {FixtureCommand}");
            return 2;
        }

        (string Name, Action Test)[] tests =
        [
            ("canonical typed  manifest succeeds", CanonicalFixtureSucceeds),
            ("wrong release assembly version is rejected", WrongAssemblyVersionIsRejected),
            ("missing managed-dir argument is rejected", MissingManagedDirArgumentIsRejected),
            ("missing managed directory is rejected", MissingManagedDirectoryIsRejected),
            ("incomplete managed directory is rejected", IncompleteManagedDirectoryIsRejected),
            ("missing typed  manifest entry is rejected", MissingManifestTypeIsRejected),
            ("missing canonical breathing timer is rejected", MissingCanonicalBreathingTimerIsRejected),
            ("missing skill mastery ingress or planner is rejected", MissingSkillMasteryTypeIsRejected),
            ("missing planting order ingress is rejected", MissingPlantingOrderIngressIsRejected),
            ("missing fabricator ingress or queue policy is rejected", MissingFabricatorQueueTypeIsRejected),
            ("legacy packet type is rejected", LegacyPacketTypeIsRejected),
            ("forbidden string is rejected", ForbiddenStringIsRejected),
            ("forbidden resource bytes are rejected", ForbiddenResourceIsRejected),
            ("generic DebugTools type marker is rejected", GenericTypeMarkerIsRejected),
            ("generic DebugTools member marker is rejected", GenericMemberMarkerIsRejected),
            ("generic DebugTools string marker is rejected", GenericStringMarkerIsRejected),
            ("generic DebugTools resource marker is rejected", GenericResourceMarkerIsRejected),
            ("duplicate marker file is rejected", DuplicateMarkerFileIsRejected),
            ("missing required dependency is rejected", MissingRequiredDependencyIsRejected),
            ("unresolved dependency closure is rejected", UnresolvedDependencyClosureIsRejected),
            ("version drift requires a unique binding candidate", VersionDriftRequiresUniqueBindingCandidate),
            ("duplicate assembly identity is rejected", DuplicateAssemblyIdentityIsRejected),
            ("case-colliding resolver paths are rejected", CaseCollidingResolverPathsAreRejected),
            ("dependency-set digest mismatch is rejected", DependencyDigestMismatchIsRejected),
        ];

        int failures = 0;
        foreach ((string name, Action test) in tests)
        {
            try
            {
                test();
                output.WriteLine("PASS " + name);
            }
            catch (Exception exception)
            {
                failures++;
                error.WriteLine($"FAIL {name}: {exception.Message}");
            }
        }

        output.WriteLine($"{tests.Length - failures}/{tests.Length} passed");
        return failures == 0 ? 0 : 1;
    }

    private static void CanonicalFixtureSucceeds()
    {
        AuditExecution execution = Audit();
        Equal(0, execution.ExitCode, execution.Error);
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        JsonElement root = document.RootElement;
        True(root.GetProperty("success").GetBoolean(), "canonical fixture failed");
        Equal(4, root.GetProperty("schemaVersion").GetInt32(), "schemaVersion");
        Equal(ResultKind, root.GetProperty("kind").GetString() ?? string.Empty,
            "result kind");
        Equal("1.10.13.0", root.GetProperty("assemblyVersion").GetString() ?? string.Empty,
            "release assembly version");
        EqualSequence(ExpectedResultKeys, root.EnumerateObject()
            .Select(property => property.Name)
            .Order(StringComparer.Ordinal)
            .ToArray(), "result keys");
        EqualSequence(ReleaseAssemblyAudit.CopyRequiredManifestTypesForFixture(),
            StringArray(root, "requiredManifestTypes"), "required  manifest");
        EqualSequence(ReleaseAssemblyAudit.CopyRequiredManifestTypesForFixture(),
            StringArray(root, "matchedManifestTypes"), "manifest");
        True(StringArray(root, "dependencyAssemblies").Length == 4,
            "fixture dependency inventory is incomplete");
        True(StringArray(root, "mergedDependencyAssemblies").Length == 2,
            "fixture merged closure is incomplete");
        foreach (string property in new[]
                 {
                     "missingManifestTypes",
                     "legacyPacketTypes",
                     "nonEmbeddedResources",
                     "forbiddenReleaseSymbols",
                     "forbiddenReleaseTypes",
                     "forbiddenStringArtifacts",
                 })
        {
            Equal(0, root.GetProperty(property).GetArrayLength(), property);
        }
    }

    private static void WrongAssemblyVersionIsRejected()
    {
        foreach (int build in Enumerable.Range(0, 13))
        {
            Version version = new(1, 10, build, 0);
            AuditExecution execution = Audit(assembly => assembly.Name.Version = version);
            Equal(1, execution.ExitCode, "wrong release assembly version exit code");
            using JsonDocument document = JsonDocument.Parse(execution.Output);
            True(!document.RootElement.GetProperty("success").GetBoolean(),
                "old release assembly passed the current audit");
            Equal(version.ToString(), document.RootElement.GetProperty("assemblyVersion").GetString() ?? string.Empty,
                "rejected assembly version evidence");
        }
    }

    private static void MissingManagedDirArgumentIsRejected()
    {
        AuditExecution execution = Audit(includeManagedDirArgument: false);
        Equal(2, execution.ExitCode, "missing managed-dir argument exit code");
        Contains(execution.Error, "usage: release-audit", "missing managed-dir usage");
    }

    private static void MissingManagedDirectoryIsRejected()
    {
        AuditExecution execution = Audit(
            managedDirectoryMode: ManagedDirectoryMode.Missing);
        Equal(2, execution.ExitCode, "missing managed directory exit code");
        Contains(execution.Error, "managed", "missing managed directory failure");
    }

    private static void IncompleteManagedDirectoryIsRejected()
    {
        AuditExecution execution = Audit(
            managedDirectoryMode: ManagedDirectoryMode.Incomplete);
        Equal(2, execution.ExitCode, "incomplete managed directory exit code");
        Contains(execution.Error, "Assembly-CSharp-firstpass.dll",
            "incomplete managed directory failure");
    }

    private static void MissingManifestTypeIsRejected()
    {
        string missing = ReleaseAssemblyAudit.CopyRequiredManifestTypesForFixture()[0];
        AuditExecution execution = Audit(assembly => assembly.MainModule.Types.Remove(
            FindType(assembly.MainModule, missing)));
        Equal(1, execution.ExitCode, "missing  manifest exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        Contains(StringArray(document.RootElement, "missingManifestTypes"), missing,
            "missing  manifest evidence");
    }

    private static void MissingCanonicalBreathingTimerIsRejected()
    {
        const string missing =
            "ONI_Together.Multiplayer.GameBridge.Native.Simulation.CanonicalOxygenAirTimer";
        AuditExecution execution = Audit(assembly => assembly.MainModule.Types.Remove(
            FindType(assembly.MainModule, missing)));
        Equal(1, execution.ExitCode, "missing breathing timer exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        True(!document.RootElement.GetProperty("success").GetBoolean(),
            "release without canonical breathing timer passed the audit");
        Contains(StringArray(document.RootElement, "missingManifestTypes"), missing,
            "missing breathing timer evidence");
    }

    private static void MissingSkillMasteryTypeIsRejected()
    {
        foreach (string missing in new[]
                 {
                     "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSkillMasteryProposalIngress",
                     "ONI_Together.Multiplayer.GameBridge.Native.Social.NativeSkillMasteryPlanningPort",
                 })
        {
            AuditExecution execution = Audit(assembly => assembly.MainModule.Types.Remove(
                FindType(assembly.MainModule, missing)));
            Equal(1, execution.ExitCode, "missing skill mastery type exit code");
            using JsonDocument document = JsonDocument.Parse(execution.Output);
            True(!document.RootElement.GetProperty("success").GetBoolean(),
                "release without skill mastery ingress or planner passed the audit");
            Contains(StringArray(document.RootElement, "missingManifestTypes"), missing,
                "missing skill mastery type evidence");
        }
    }

    private static void MissingPlantingOrderIngressIsRejected()
    {
        foreach (string missing in new[]
                 {
                     "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeReceptacleProposalIngress",
                     "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeUprootProposalIngress",
                 })
        {
            AuditExecution execution = Audit(assembly => assembly.MainModule.Types.Remove(
                FindType(assembly.MainModule, missing)));
            Equal(1, execution.ExitCode, "missing planting order ingress exit code");
            using JsonDocument document = JsonDocument.Parse(execution.Output);
            True(!document.RootElement.GetProperty("success").GetBoolean(),
                "release without planting order ingress passed the audit");
            Contains(StringArray(document.RootElement, "missingManifestTypes"), missing,
                "missing planting order ingress evidence");
        }
    }

    private static void MissingFabricatorQueueTypeIsRejected()
    {
        foreach (string missing in new[]
                 {
                     "ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeFabricatorProposalIngress",
                     "ONI_Together.Multiplayer.GameBridge.Native.World.NativeFabricatorQueuePolicy",
                 })
        {
            AuditExecution execution = Audit(assembly => assembly.MainModule.Types.Remove(
                FindType(assembly.MainModule, missing)));
            Equal(1, execution.ExitCode, "missing fabricator queue type exit code");
            using JsonDocument document = JsonDocument.Parse(execution.Output);
            True(!document.RootElement.GetProperty("success").GetBoolean(),
                "release without fabricator ingress or queue policy passed the audit");
            Contains(StringArray(document.RootElement, "missingManifestTypes"), missing,
                "missing fabricator queue type evidence");
        }
    }

    private static void LegacyPacketTypeIsRejected()
    {
        AuditExecution execution = Audit(assembly => AddLegacyPacket(assembly.MainModule));
        Equal(1, execution.ExitCode, "legacy packet exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        Contains(StringArray(document.RootElement, "legacyPacketTypes"),
            "ONI_Together.LegacyPacket", "legacy packet evidence");
    }

    private static void ForbiddenStringIsRejected()
    {
        AuditExecution execution = Audit(assembly => AddStringArtifact(
            assembly.MainModule, "FixtureForbiddenMarker request"));
        Equal(1, execution.ExitCode, "forbidden string exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        True(StringArray(document.RootElement, "forbiddenStringArtifacts")
                .Any(value => value.Contains("FixtureForbiddenMarker", StringComparison.Ordinal)),
            "forbidden string evidence");
    }

    private static void ForbiddenResourceIsRejected()
    {
        AuditExecution execution = Audit(assembly => assembly.MainModule.Resources.Add(
            new EmbeddedResource("fixture.txt", ManifestResourceAttributes.Private,
                Encoding.UTF8.GetBytes("FixtureForbiddenMarker"))));
        Equal(1, execution.ExitCode, "forbidden resource exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        True(StringArray(document.RootElement, "forbiddenReleaseSymbols")
                .Any(value => value.Contains("FixtureForbiddenMarker", StringComparison.Ordinal)),
            "forbidden resource evidence");
    }

    private static void GenericTypeMarkerIsRejected()
    {
        AuditExecution execution = Audit(
            assembly => AddType(assembly.MainModule,
                "ONI_Together.DebugToolsFixtureType"),
            markerFileContents: GenericDebugToolsMarker + "\n");
        Equal(1, execution.ExitCode, "generic type marker exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        Contains(StringArray(document.RootElement, "forbiddenReleaseTypes"),
            "ONI_Together.DebugToolsFixtureType", "generic type marker evidence");
    }

    private static void GenericMemberMarkerIsRejected()
    {
        AuditExecution execution = Audit(
            assembly => AddMemberArtifact(assembly.MainModule),
            markerFileContents: GenericDebugToolsMarker + "\n");
        Equal(1, execution.ExitCode, "generic member marker exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        True(StringArray(document.RootElement, "forbiddenReleaseSymbols")
                .Any(value => value.Contains("DebugToolsMember", StringComparison.Ordinal)),
            "generic member marker evidence");
    }

    private static void GenericStringMarkerIsRejected()
    {
        AuditExecution execution = Audit(
            assembly => AddStringArtifact(assembly.MainModule, "DebugTools request"),
            markerFileContents: GenericDebugToolsMarker + "\n");
        Equal(1, execution.ExitCode, "generic string marker exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        True(StringArray(document.RootElement, "forbiddenStringArtifacts")
                .Any(value => value.Contains(GenericDebugToolsMarker,
                    StringComparison.Ordinal)),
            "generic string marker evidence");
    }

    private static void GenericResourceMarkerIsRejected()
    {
        AuditExecution execution = Audit(
            assembly => assembly.MainModule.Resources.Add(
                new EmbeddedResource("fixture.txt", ManifestResourceAttributes.Private,
                    Encoding.UTF8.GetBytes(GenericDebugToolsMarker))),
            markerFileContents: GenericDebugToolsMarker + "\n");
        Equal(1, execution.ExitCode, "generic resource marker exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        True(StringArray(document.RootElement, "forbiddenReleaseSymbols")
                .Any(value => value.Contains("resource bytes fixture.txt: " +
                    GenericDebugToolsMarker, StringComparison.Ordinal)),
            "generic resource marker evidence");
    }

    private static void DuplicateMarkerFileIsRejected()
    {
        AuditExecution execution = Audit(
            markerFileContents: "FixtureForbiddenMarker\nfixtureforbiddenmarker\n");
        Equal(2, execution.ExitCode, "duplicate marker file exit code");
        Contains(execution.Error, "duplicates", "duplicate marker failure");
    }

    private static void MissingRequiredDependencyIsRejected()
    {
        WithResolver(directory => ThrowsInvalidData(
            () => ReleaseDependencyClosure.Capture(
                directory, ["Required.dll"]),
            "required managed assembly is absent"));
    }

    private static void UnresolvedDependencyClosureIsRejected()
    {
        WithResolver(directory =>
        {
            string root = Path.Combine(directory, "Root.dll");
            using (AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(
                new AssemblyNameDefinition("Root", new Version(1, 0, 0, 0)),
                "Root", ModuleKind.Dll))
            {
                assembly.MainModule.AssemblyReferences.Add(
                    new AssemblyNameReference("Absent", new Version(1, 0, 0, 0)));
                assembly.Write(root);
            }
            ThrowsInvalidData(
                () => ReleaseDependencyClosure.Capture(directory, ["Root.dll"]),
                "no simple-name candidate");
        });
    }

    private static void DuplicateAssemblyIdentityIsRejected()
    {
        WithResolver(directory =>
        {
            WriteAssembly(directory, "First.dll", "DuplicateIdentity");
            WriteAssembly(directory, "Second.dll", "DuplicateIdentity");
            ThrowsInvalidData(
                () => ReleaseDependencyClosure.Capture(directory),
                "duplicate full assembly identity");
        });
    }

    private static void VersionDriftRequiresUniqueBindingCandidate()
    {
        WithResolver(directory =>
        {
            string root = Path.Combine(directory, "Root.dll");
            using (AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(
                new AssemblyNameDefinition("Root", new Version(1, 0, 0, 0)),
                "Root", ModuleKind.Dll))
            {
                assembly.MainModule.AssemblyReferences.Add(
                    new AssemblyNameReference("Shared", new Version(2, 0, 0, 0)));
                assembly.Write(root);
            }
            WriteAssembly(directory, "SharedV1.dll",
                new AssemblyNameDefinition("Shared", new Version(1, 0, 0, 0)));

            ReleaseDependencyClosure.Capture(directory, ["Root.dll"]);

            WriteAssembly(directory, "SharedV3.dll",
                new AssemblyNameDefinition("Shared", new Version(3, 0, 0, 0)));
            ThrowsInvalidData(
                () => ReleaseDependencyClosure.Capture(directory, ["Root.dll"]),
                "ambiguous");
        });
    }

    private static void CaseCollidingResolverPathsAreRejected()
    {
        WithResolver(directory =>
        {
            WriteAssembly(directory, "Collision.dll", "UpperCollision");
            string lowerPath = Path.Combine(directory, "collision.dll");
            if (File.Exists(lowerPath))
                return;
            WriteAssembly(directory, "collision.dll", "LowerCollision");
            ThrowsInvalidData(
                () => ReleaseDependencyClosure.Capture(directory),
                "duplicate case-insensitive relative path");
        });
    }

    private static void DependencyDigestMismatchIsRejected()
    {
        AuditExecution execution = Audit(
            dependencySetDigest: "sha256:" + new string('0', 64));
        Equal(1, execution.ExitCode, "dependency digest mismatch exit code");
        using JsonDocument document = JsonDocument.Parse(execution.Output);
        True(!document.RootElement.GetProperty("success").GetBoolean(),
            "dependency digest mismatch was accepted");
    }

    private static void WithResolver(Action<string> test)
    {
        string directory = Path.Combine(Path.GetTempPath(),
            "oni-release-closure-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            test(directory);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void WriteAssembly(
        string directory, string fileName, string identity)
        => WriteAssembly(directory, fileName,
            new AssemblyNameDefinition(identity, new Version(1, 0, 0, 0)));

    private static void WriteAssembly(
        string directory, string fileName, AssemblyNameDefinition identity)
    {
        Directory.CreateDirectory(directory);
        using AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(
            identity, identity.Name, ModuleKind.Dll);
        assembly.Write(Path.Combine(directory, fileName));
    }

    private static void ThrowsInvalidData(Action action, string expected)
    {
        try
        {
            action();
        }
        catch (InvalidDataException exception)
        {
            Contains(exception.Message, expected, "dependency closure failure");
            return;
        }
        throw new InvalidOperationException(
            "expected dependency closure rejection: " + expected);
    }

    private static AuditExecution Audit(
        Action<AssemblyDefinition>? mutate = null,
        string? markerFileContents = null,
        ManagedDirectoryMode managedDirectoryMode = ManagedDirectoryMode.Complete,
        bool includeManagedDirArgument = true,
        string? dependencySetDigest = null)
    {
        string directory = Path.Combine(Path.GetTempPath(),
            "oni-release-audit-fixture-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        string assemblyPath = Path.Combine(directory, "ONI_Together.dll");
        string markerPath = Path.Combine(directory, "markers.txt");
        string managedDirectory = Path.Combine(directory, "Managed");
        try
        {
            using (AssemblyDefinition assembly = CreateCanonicalAssembly())
            {
                mutate?.Invoke(assembly);
                assembly.Write(assemblyPath);
            }
            File.WriteAllText(markerPath, markerFileContents ??
                "FixtureForbiddenMarker\n", Encoding.UTF8);
            if (managedDirectoryMode != ManagedDirectoryMode.Missing)
            {
                Directory.CreateDirectory(managedDirectory);
                WriteManagedDependency(
                    managedDirectory, "mscorlib", new Version(4, 0, 0, 0));
                WriteManagedDependency(
                    managedDirectory, "netstandard", new Version(2, 0, 0, 0));
                WriteManagedDependency(managedDirectory, "Assembly-CSharp");
                if (managedDirectoryMode == ManagedDirectoryMode.Complete)
                    WriteManagedDependency(
                        managedDirectory, "Assembly-CSharp-firstpass");
            }
            var output = new StringWriter();
            var error = new StringWriter();
            var arguments = new List<string>
            {
                "release-audit", "--assembly", assemblyPath,
                "--marker-file", markerPath,
            };
            if (includeManagedDirArgument)
            {
                arguments.Add("--managed-dir");
                arguments.Add(managedDirectory);
            }
            arguments.Add("--dependency-set-digest");
            arguments.Add(dependencySetDigest ?? (
                managedDirectoryMode == ManagedDirectoryMode.Complete
                    ? ReleaseDependencyClosure.Capture(managedDirectory).Digest
                    : "sha256:" + new string('0', 64)));
            int exitCode = ReleaseAssemblyAudit.RunCli(arguments, output, error);
            return new AuditExecution(exitCode, output.ToString(), error.ToString());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    private static void WriteManagedDependency(
        string directory, string name, Version? version = null)
    {
        using AssemblyDefinition dependency = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition(name, version ?? new Version(1, 0, 0, 0)),
            name,
            ModuleKind.Dll);
        dependency.Write(Path.Combine(directory, name + ".dll"));
    }

    private static AssemblyDefinition CreateCanonicalAssembly()
    {
        AssemblyDefinition assembly = AssemblyDefinition.CreateAssembly(
            new AssemblyNameDefinition("ONI_Together", new Version(1, 10, 13, 0)),
            "ONI_Together", ModuleKind.Dll);
        ModuleDefinition module = assembly.MainModule;
        TypeDefinition compatibility = AddType(module,
            "ONI_Together.Multiplayer.Common.Protocol.ProtocolCompatibility");
        compatibility.Fields.Add(new FieldDefinition("Current",
            Mono.Cecil.FieldAttributes.Public |
            Mono.Cecil.FieldAttributes.Static |
            Mono.Cecil.FieldAttributes.Literal |
            Mono.Cecil.FieldAttributes.HasDefault,
            module.TypeSystem.Int32) { Constant = 14 });
        foreach (string fullName in ReleaseAssemblyAudit
                     .CopyRequiredManifestTypesForFixture())
        {
            AddType(module, fullName);
        }
        AssemblyNameReference coreLibrary = module.AssemblyReferences.Single(
            reference => string.Equals(
                reference.Name, "mscorlib", StringComparison.Ordinal));
        coreLibrary.PublicKeyToken = [];
        return assembly;
    }

    private static TypeDefinition AddType(ModuleDefinition module, string fullName)
    {
        int separator = fullName.LastIndexOf('.');
        var type = new TypeDefinition(fullName[..separator], fullName[(separator + 1)..],
            Mono.Cecil.TypeAttributes.Public | Mono.Cecil.TypeAttributes.Class,
            module.TypeSystem.Object);
        module.Types.Add(type);
        return type;
    }

    private static void AddLegacyPacket(ModuleDefinition module)
    {
        int separator = LegacyPacketInterface.LastIndexOf('.');
        var contract = new TypeDefinition(LegacyPacketInterface[..separator],
            LegacyPacketInterface[(separator + 1)..],
            Mono.Cecil.TypeAttributes.Public |
            Mono.Cecil.TypeAttributes.Interface |
            Mono.Cecil.TypeAttributes.Abstract,
            module.TypeSystem.Object);
        module.Types.Add(contract);
        var packet = AddType(module, "ONI_Together.LegacyPacket");
        packet.Interfaces.Add(new InterfaceImplementation(contract));
    }

    private static void AddStringArtifact(ModuleDefinition module, string value)
    {
        TypeDefinition carrier = AddType(module, "ONI_Together.ReleaseCarrier");
        var method = new MethodDefinition("Emit",
            Mono.Cecil.MethodAttributes.Public |
            Mono.Cecil.MethodAttributes.Static,
            module.TypeSystem.Void);
        method.Body.Instructions.Add(Instruction.Create(OpCodes.Ldstr, value));
        method.Body.Instructions.Add(Instruction.Create(OpCodes.Pop));
        method.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));
        carrier.Methods.Add(method);
    }

    private static void AddMemberArtifact(ModuleDefinition module)
    {
        TypeDefinition carrier = AddType(module, "ONI_Together.ReleaseCarrier");
        carrier.Fields.Add(new FieldDefinition("DebugToolsMember",
            Mono.Cecil.FieldAttributes.Public, module.TypeSystem.String));
    }

    private static TypeDefinition FindType(ModuleDefinition module, string fullName)
        => module.Types.Single(type => type.FullName == fullName);

    private static string[] StringArray(JsonElement root, string property)
        => root.GetProperty(property).EnumerateArray()
            .Select(value => value.GetString() ?? string.Empty)
            .ToArray();

    private static void Equal<T>(T expected, T actual, string name)
        where T : IEquatable<T>
    {
        if (!expected.Equals(actual))
            throw new InvalidOperationException(
                $"{name}: expected {expected}; actual {actual}");
    }

    private static void EqualSequence(
        IReadOnlyList<string> expected,
        IReadOnlyList<string> actual,
        string name)
    {
        if (!expected.SequenceEqual(actual, StringComparer.Ordinal))
            throw new InvalidOperationException(name + "differs");
    }

    private static void Contains(
        IReadOnlyList<string> values,
        string expected,
        string name)
    {
        if (!values.Contains(expected, StringComparer.Ordinal))
            throw new InvalidOperationException(name + "is missing " + expected);
    }

    private static void Contains(string value, string expected, string name)
    {
        if (!value.Contains(expected, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException(name + "is missing " + expected);
    }

    private static void True(bool value, string message)
    {
        if (!value)
            throw new InvalidOperationException(message);
    }

    private sealed record AuditExecution(int ExitCode, string Output, string Error);
}
