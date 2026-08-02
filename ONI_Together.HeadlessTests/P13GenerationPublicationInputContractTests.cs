using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class P13GenerationPublicationInputContractTests
{
    internal static int RunCli()
    {
        try
        {
            GenerationPublicationInputContractsAreFailClosed();
            Console.WriteLine(
                "PASS P13 generation publication/input contract");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(
                "FAIL P13 generation publication/input contract: " + error);
            return 1;
        }
    }

    internal static void GenerationPublicationInputContractsAreFailClosed()
    {
        FreshHostInputsUseSeedPositionGeneration();
        ClientInputsUseSnapshotManifestGeneration();
        PublicationPortBindsOnlyExactGenerationArtifactsAndAuthority();
    }

    private static void FreshHostInputsUseSeedPositionGeneration()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationControlInputProviders.cs");
        string factory = Type(source, "P13FreshHostControlInputsFactory");
        string constructor = Constructor(
            factory, "P13GenerationDependencies");
        string create = Method(factory, "Create");

        Require(factory, "public sealed class P13FreshHostControlInputsFactory");
        Require(factory, ": IP13FreshHostControlInputsFactory");
        Require(constructor, "P13GenerationDependencies dependencies");
        Require(constructor, "_dependencies = dependencies");
        RequireOrdered(create,
            "result?.Seed?.Position == null",
            "result.PublishedArtifact?.Manifest?.PrefixAnchor == null",
            "result.Seed.Snapshot?.Manifest?.PrefixAnchor == null",
            "result.TickStart == null",
            "result.TickCompletion == null",
            "result.TickCompletion.RequiredJournalCommitment == null",
            "result.RetainedTail?.Anchor == null",
            "CanonicalEpochGeneration generation =",
            "result.Seed.Position.CanonicalGeneration",
            "if (generation.Value <= 0",
            "result.PublishedArtifact.Manifest.PrefixAnchor.CanonicalGeneration",
            "result.Seed.Snapshot.Manifest.PrefixAnchor.CanonicalGeneration",
            "result.TickStart.CanonicalGeneration",
            "result.TickCompletion.CanonicalGeneration",
            "result.TickCompletion.RequiredJournalCommitment.CanonicalGeneration",
            "result.RetainedTail.Anchor.CanonicalGeneration",
            "new P13CanonicalGenerationInputs(generation, _dependencies)");
        RequireAbsent(create, "result.CanonicalGeneration");
        RequireAbsent(create, "result.Generation");
        RequireAbsent(create, "result.Seed.CanonicalGeneration");
        RequireAbsent(create, "default(P13CanonicalGenerationInputs)");
        RequireAbsent(create, "return null");
    }

    private static void ClientInputsUseSnapshotManifestGeneration()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationControlInputProviders.cs");
        string provider = Type(source, "P13ClientControlInputsSource");
        string constructor = Constructor(provider, "P13GenerationDependencies");
        string create = Method(provider, "Create");

        Require(provider, "public sealed class P13ClientControlInputsSource");
        Require(provider, ": IP13ClientControlInputsSource");
        Require(constructor, "P13GenerationDependencies dependencies");
        Require(constructor, "_dependencies = dependencies");
        RequireOrdered(create,
            "preload?.Snapshot?.Manifest?.PrefixAnchor",
            "preload.Projection?.InitialCheckpoint == null",
            "preload.Projection.TailReplayTarget == null",
            "CanonicalEpochGeneration generation = preload.Snapshot.Manifest",
            ".PrefixAnchor.CanonicalGeneration",
            "if (generation.Value <= 0",
            "preload.Projection.InitialCheckpoint.AppliedReceipt\n                    .CanonicalGeneration",
            "preload.Projection.InitialCheckpoint.ReceivedCommitment\n                    .CanonicalGeneration",
            "preload.Projection.TailReplayTarget.CanonicalGeneration",
            "new P13CanonicalGenerationInputs(generation, _dependencies)");
        RequireAbsent(create, "preload.CanonicalGeneration");
        RequireAbsent(create, "preload.Snapshot.CanonicalGeneration");
        RequireAbsent(create, "preload.Projection.CanonicalGeneration");
        RequireAbsent(create, "default(P13CanonicalGenerationInputs)");
        RequireAbsent(create, "return null");
    }

    private static void
        PublicationPortBindsOnlyExactGenerationArtifactsAndAuthority()
    {
        string source = Source(
            "Multiplayer/Integration/Runtime/ProductionGenerationPublicationPort.cs");
        string port = Type(source, "ProductionP13GenerationPublicationPort");
        string constructor = Constructor(
            port, "P13SealedArtifactLifecycle");
        string fresh = Method(port, "PrepareFreshHost");
        string client = Method(port, "PrepareClient");
        string reserve = Method(port, "Reserve");
        string validate = Method(port, "Validate");
        string ownerCommit = Method(port, "Commit");
        string release = Method(port, "Release");
        string clear = Method(port, "ClearExact");

        Require(port,
            "internal sealed class ProductionP13GenerationPublicationPort");
        Require(port, ": IP13GenerationPublicationPort");
        Require(constructor,
            "P13SealedArtifactLifecycle artifacts");
        Require(constructor,
            "ProductionProcessTransportBindingSlot transport");
        Require(constructor,
            "P13LocalAuthorityIdentitySlot localAuthority");
        Require(constructor, "_artifacts = artifacts");
        Require(constructor, "_transport = transport");
        Require(constructor, "_localAuthority = localAuthority");

        RequireOrdered(fresh,
            "if (publication == null)",
            "FreshHostGenesisResult result = publication.Genesis.Result",
            "result?.Seed?.Position == null",
            "publication.Genesis.Origin == null",
            "result.PublishedArtifact == null",
            "CanonicalEpochGeneration generation =",
            "result.Seed.Position.CanonicalGeneration",
            "publication.Genesis.Origin.CanonicalGeneration != generation",
            "ReferenceEquals(result.PublishedArtifact.Snapshot",
            "return Reserve(new PublicationBinding(");
        RequireOrdered(client,
            "if (publication == null)",
            "P13VerifiedClientGenerationMaterial material = publication.Material",
            "material?.AuthenticatedStart?.Epoch?.Snapshot?.Manifest?.PrefixAnchor",
            "CanonicalEpochGeneration generation = material.AuthenticatedStart.Epoch",
            ".Snapshot.Manifest.PrefixAnchor.CanonicalGeneration",
            "material.CanonicalGeneration != generation",
            "_artifacts.TryReadPublished",
            "return Reserve(new PublicationBinding(");

        RequireAbsent(fresh, "return null");
        RequireAbsent(client, "return null");
        RequireAbsent(port, "Activator.CreateInstance");
        RequireAbsent(port, "Reflection");
        RequireAbsent(port, "default(IP13GenerationPublicationReservation)");

        RequireOrdered(reserve,
            "RequireLive();",
            "Validate(binding);",
            "if (_reservation != null || _active != null)",
            "_reservation = new PublicationReservation(this, binding)",
            "return _reservation");
        RequireOrdered(validate,
            "binding.Generation.Value <= 0",
            "binding.Artifact == null",
            "binding.LocalAuthority == null",
            "binding.Runtime?.Control == null",
            "binding.Runtime.Simulation == null",
            "binding.Runtime.NativeLayout == null",
            "binding.Runtime.NativeLayout.CanonicalGeneration != binding.Generation",
            "binding.Runtime.Control.CanonicalGeneration != binding.Generation",
            "binding.Runtime.Simulation.CanonicalGeneration != binding.Generation",
            "binding.Artifact.Manifest?.PrefixAnchor?.CanonicalGeneration",
            "binding.Artifact.IsCurrent()",
            "_artifacts.TryReadPublished",
            "ReferenceEquals(current.Snapshot, binding.Artifact.Snapshot)",
            "current.SnapshotGeneration != binding.Artifact.SnapshotGeneration");
        RequireOrdered(ownerCommit,
            "RequireLive();",
            "ReferenceEquals(_reservation, reservation)",
            "Validate(reservation.Binding)",
            "_transport.Bind(binding.Runtime.Control)",
            "_localAuthority.Bind(binding.LocalAuthority)",
            "binding.HostLifecycle = lifecycle",
            "CommitNativeTickFacts(binding)",
            "_active = binding",
            "_reservation = null");
        Require(ownerCommit,
            "_transport.ClearExact(\n                            binding.Generation,");
        RequireOrdered(release,
            "ReferenceEquals(_reservation, reservation)",
            "_reservation = null");

        RequireOrdered(clear,
            "RequireLive();",
            "_reservation != null || _active == null",
            "_active.Generation != generation",
            "_transport.ClearExact(generation, _active.Runtime.Control)",
            "_localAuthority.Reset()",
            "_active = null");
        Require(clear, "catch");
        Require(clear, "_terminal = true");

        string reservation = NestedType(source, "PublicationReservation");
        Require(reservation, "IP13GenerationPublicationReservation");
        string commit = Method(reservation, "Commit");
        string dispose = Method(reservation, "Dispose");
        RequireOrdered(commit,
            "if (_committed)",
            "_owner.Commit(this)",
            "_committed = true");
        RequireOrdered(dispose,
            "if (!_committed)",
            "_owner.Release(this)");
    }

    private static string Source(string relativePath)
    {
        string path = Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath);
        if (!File.Exists(path))
            throw new InvalidOperationException(
                "P13 publication/input source is missing: " + path);
        return File.ReadAllText(path);
    }

    private static string Type(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == typeName).ToFullString();
    }

    private static string NestedType(string source, string typeName)
    {
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes().OfType<TypeDeclarationSyntax>()
            .First(node => node.Identifier.ValueText == typeName).ToFullString();
    }

    private static string Method(string type, string methodName)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().First();
        return declaration.Members.OfType<MethodDeclarationSyntax>()
            .Single(node => node.Identifier.ValueText == methodName).ToFullString();
    }

    private static string Constructor(string type, string parameterType)
    {
        TypeDeclarationSyntax declaration = CSharpSyntaxTree.ParseText(type)
            .GetCompilationUnitRoot().DescendantNodes()
            .OfType<TypeDeclarationSyntax>().First();
        return declaration.Members.OfType<ConstructorDeclarationSyntax>()
            .Single(node => node.ParameterList.Parameters.Any(parameter =>
                parameter.Type?.ToString() == parameterType)).ToFullString();
    }

    private static string FindRepositoryRoot()
    {
        foreach (string start in new[]
                 { Directory.GetCurrentDirectory(), AppContext.BaseDirectory })
        {
            for (DirectoryInfo? current = new(start);
                 current != null;
                 current = current.Parent)
            {
                if (File.Exists(Path.Combine(current.FullName,
                        "ONI_Together/ONI_Together.csproj")))
                    return current.FullName;
            }
        }
        throw new DirectoryNotFoundException(
            "Could not locate ONI_Together repository root.");
    }

    private static void Require(string source, string token)
    {
        if (!source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "P13 publication/input contract is missing: " + token);
    }

    private static void RequireAbsent(string source, string token)
    {
        if (source.Contains(token, StringComparison.Ordinal))
            throw new InvalidOperationException(
                "P13 publication/input contract contains forbidden token: "
                + token);
    }

    private static void RequireOrdered(string source, params string[] tokens)
    {
        int previous = -1;
        foreach (string token in tokens)
        {
            int current = source.IndexOf(token, previous + 1,
                StringComparison.Ordinal);
            if (current < 0)
                throw new InvalidOperationException(
                    "P13 publication/input contract is missing or out of order: "
                    + token);
            previous = current;
        }
    }
}
