using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class ImmigrantRehydrationRngContractTests
{
    private static readonly HashSet<string> TraversableAssemblies =
        new(StringComparer.Ordinal) {
            "ONI_Together", "Assembly-CSharp", "Assembly-CSharp-firstpass"
        };

    internal static void RestoredOfferRehydrationCannotReachRandomGeneration()
    {
        ActualDebugUnitTestBatchInput input = ActualDebugUnitTestBatchFixture.Load();
        using var resolver = CreateResolver(input);
        using var stream = new MemoryStream(input.Assembly.PeImage, writable: false);
        using AssemblyDefinition mod = AssemblyDefinition.ReadAssembly(stream,
            new ReaderParameters { AssemblyResolver = resolver });
        RequireInstalledGameAssembly(input, "Assembly-CSharp.dll");
        RequireInstalledGameAssembly(input, "Assembly-CSharp-firstpass.dll");

		MethodDefinition root = Method(mod,
			"ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
			"TryRehydrateRestoredOffer");
		CallEdge[] edges = Traverse(root).ToArray();
		CallEdge? forbidden = edges.FirstOrDefault(IsForbidden);
		True(forbidden is null,
			"RNG-REHYDRATE-1 forbidden rehydrate call path: " +
			(forbidden?.Path ?? "unknown"));
		RequireCarePackagePresentationBinding(mod, edges);
    }

    private static DefaultAssemblyResolver CreateResolver(
        ActualDebugUnitTestBatchInput input)
    {
        var resolver = new DefaultAssemblyResolver();
        string root = ActualDebugUnitTestBatchFixture.RepositoryRoot();
        resolver.AddSearchDirectory(Path.Combine(
            root, "ONI_Together", "bin", "Debug", "netstandard2.1"));
        resolver.AddSearchDirectory(Path.Combine(
            root, "Shared", "bin", "Debug", "netstandard2.1"));
        resolver.AddSearchDirectory(input.GameLibsDirectory
            ?? throw new InvalidOperationException("game libraries are missing"));
        return resolver;
    }

    private static void RequireInstalledGameAssembly(
        ActualDebugUnitTestBatchInput input,
        string fileName)
    {
        string path = Path.Combine(input.GameLibsDirectory!, fileName);
        True(File.Exists(path), $"installed game assembly is missing: {fileName}");
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path);
        True(TraversableAssemblies.Contains(assembly.Name.Name),
            $"unexpected game assembly identity: {assembly.Name.Name}");
    }

    private static IEnumerable<CallEdge> Traverse(MethodDefinition root)
    {
        var pending = new Stack<CallEdge>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        pending.Push(new CallEdge(root, Signature(root), Signature(root)));
        while (pending.Count > 0)
        {
			CallEdge current = pending.Pop();
			MethodDefinition target = current.Target
				?? throw new InvalidOperationException("call graph lost its method target");
			string identity = target.Module.Assembly.Name.Name + ":" +
				target.MetadataToken.ToInt32();
			if (!visited.Add(identity) || !target.HasBody)
				continue;
			foreach (MethodReference reference in Calls(target))
            {
                string path = current.Path + " -> " + Signature(reference);
				MethodDefinition? resolved = Resolve(reference);
				yield return new CallEdge(resolved, Signature(reference), path);
				if (resolved is not null && TraversableAssemblies.Contains(
						resolved.Module.Assembly.Name.Name))
					pending.Push(new CallEdge(resolved, Signature(resolved), path));
            }
        }
    }

    private static IEnumerable<MethodReference> Calls(MethodDefinition method)
        => method.Body.Instructions
            .Where(instruction => instruction.OpCode.Code is Code.Call
                or Code.Callvirt or Code.Newobj or Code.Ldftn)
            .Select(instruction => instruction.Operand as MethodReference)
            .Where(reference => reference is not null)
            .Select(reference => reference!);

	private static bool IsForbidden(CallEdge edge)
	{
        string type = edge.Target?.DeclaringType.FullName
            ?? DeclaringType(edge.Signature);
        string name = edge.Target?.Name ?? MethodName(edge.Signature);
		return type == "ONI_Together.Networking.Packets.Social.ImmigrantOptionEntry"
		       && name is "ToGameDeliverable" or "MaterializeDuplicant"
		       || type == "MinionStartingStats"
		       && name is ".ctor" or "GenerateStats" or "GenerateCharacter"
		       || name is "GenerateStats" or "GenerateCharacter"
		       || type == "UnityEngine.Random"
		       || type.EndsWith("KRandom", StringComparison.Ordinal)
		       || type == "ImmigrantScreen" && name == "Initialize"
		       || type == "CharacterSelectionController"
		       && name == "InitializeContainers"
		       || type == "CharacterContainer"
		       && name is "SetMinion" or "GetIdleAnim";
	}

	private static void RequireCarePackagePresentationBinding(
		AssemblyDefinition mod,
		IReadOnlyList<CallEdge> rehydrationEdges)
	{
		MethodDefinition carePackage = Method(mod,
			"ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
			"TryCreateRestoredCarePackage");
		MethodDefinition selection = Method(mod,
			"ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
			"ConfigureRestoredSelection", "CarePackageContainer");
		CallEdge[] edges = Traverse(carePackage).ToArray();
		True(rehydrationEdges.Any(edge => Same(edge.Target, carePackage)),
			"RNG-REHYDRATE-CARE-01 restored offer does not create a care package container");
		True(edges.Any(edge => HasTarget(edge, "CarePackageContainer", "SetInfoText")),
			"RNG-REHYDRATE-CARE-02 restored care package does not bind visible info/text");
		True(edges.Any(edge => Same(edge.Target, selection))
			&& Traverse(selection).Any(edge =>
				HasTarget(edge, "CharacterSelectionController", "AddDeliverable")),
			"RNG-REHYDRATE-CARE-03 restored care package does not bind a selection handler");
		CallEdge? generated = edges.FirstOrDefault(edge =>
			HasTarget(edge, "CarePackageContainer", "GenerateCharacter")
			|| HasTarget(edge, "CarePackageContainer", "DelayedGeneration")
			|| HasTarget(edge, "Immigration", "RandomCarePackage"));
		True(generated is null,
			"RNG-REHYDRATE-CARE-04 restored care package reaches random/delayed generation: " +
			(generated?.Path ?? "unknown"));
	}

	private static bool HasTarget(CallEdge edge, string type, string name)
		=> (edge.Target?.DeclaringType.FullName ?? DeclaringType(edge.Signature)) == type
		   && (edge.Target?.Name ?? MethodName(edge.Signature)) == name;

	private static bool Same(MethodDefinition? left, MethodDefinition right)
		=> left != null
		   && left.Module.Assembly.Name.Name == right.Module.Assembly.Name.Name
		   && left.MetadataToken == right.MetadataToken;

    private static MethodDefinition? Resolve(MethodReference reference)
    {
        try { return reference.Resolve(); }
        catch (AssemblyResolutionException) { return null; }
    }

	private static MethodDefinition Method(
		AssemblyDefinition assembly,
		string typeName,
		string methodName) => Types(assembly.MainModule)
		.Single(type => type.FullName == typeName).Methods
		.Single(method => method.Name == methodName);

	private static MethodDefinition Method(
		AssemblyDefinition assembly,
		string typeName,
		string methodName,
		string firstParameterType) => Types(assembly.MainModule)
		.Single(type => type.FullName == typeName).Methods
		.Single(method => method.Name == methodName
			&& method.Parameters.Count > 0
			&& method.Parameters[0].ParameterType.FullName == firstParameterType);

    private static IEnumerable<TypeDefinition> Types(ModuleDefinition module)
        => module.Types.SelectMany(DescendantsAndSelf);

    private static IEnumerable<TypeDefinition> DescendantsAndSelf(TypeDefinition type)
    {
        yield return type;
        foreach (TypeDefinition nested in type.NestedTypes)
            foreach (TypeDefinition descendant in DescendantsAndSelf(nested))
                yield return descendant;
    }

    private static string Signature(MethodReference method) =>
        method.DeclaringType.FullName + "." + method.Name;

    private static string DeclaringType(string signature)
    {
		int split = signature.LastIndexOf('.');
        return split < 0 ? string.Empty : signature[..split];
    }

    private static string MethodName(string signature)
    {
		int split = signature.LastIndexOf('.');
        return split < 0 ? signature : signature[(split + 1)..];
    }

    private static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed record CallEdge(
        MethodDefinition? Target,
        string Signature,
        string Path);
}
