using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static class ImmigrantRehydrationRngContractTests
{
    private static readonly HashSet<string> TraversableAssemblies =
        new(StringComparer.Ordinal) {
            "ONI_Together", "Assembly-CSharp", "Assembly-CSharp-firstpass"
        };

	private static readonly ReshuffleBarrier[] ReshuffleBarriers =
	{
		new("CharacterContainer", "Reshuffle",
			"ONI_Together.Patches.GamePatches.ImmigrantCharacterReshufflePatch"),
		new("CarePackageContainer", "Reshuffle",
			"ONI_Together.Patches.GamePatches.ImmigrantCarePackageReshufflePatch"),
		new("CharacterContainer", "OnArchetypeEntryClick",
			"ONI_Together.Patches.GamePatches.ImmigrantArchetypeReshufflePatch"),
		new("CharacterContainer", "OnModelEntryClick",
			"ONI_Together.Patches.GamePatches.ImmigrantModelReshufflePatch"),
		new("MinionSelectScreen", "ReshuffleAll",
			"ONI_Together.Patches.GamePatches.ImmigrantReshuffleAllPatch"),
	};

	private static readonly string[] DeferredControllerCallbacks =
		{ "CharacterContainer", "CarePackageContainer" };

    private static bool ShipsReshuffleBarriers(AssemblyDefinition mod)
        => ReshuffleBarriers.Any(barrier => Types(mod.MainModule)
            .Any(type => type.FullName == barrier.PatchType));

    private static void RequireReshuffleBarriersStayRetired(
        AssemblyDefinition mod)
    {
        string[] survivors = ReshuffleBarriers
            .Select(barrier => barrier.PatchType)
            .Where(name => Types(mod.MainModule)
                .Any(type => type.FullName == name))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        True(survivors.Length == 0,
            "HARMONY-BIND a retired reshuffle barrier is back without the"
            + " rest of its family: " + string.Join(", ", survivors));
        Console.WriteLine(
            "INFO retired immigrant rehydration: the reshuffle barriers are"
            + " absent, so there is no prefix binding to check.");
    }

    private static bool ShipsRetiredPacketPlane(AssemblyDefinition mod)
        => mod.MainModule.Types.Any(type =>
            type.FullName.StartsWith(
                RetiredPacketPlane + "Social.ImmigrantOfferState",
                StringComparison.Ordinal));

    private static void RequireRetiredPacketPlaneStaysRetired(
        AssemblyDefinition mod)
    {
        string[] survivors = mod.MainModule.Types
            .Select(type => type.FullName)
            .Where(name => name.StartsWith(
                RetiredPacketPlane, StringComparison.Ordinal))
            .OrderBy(name => name, StringComparer.Ordinal)
            .ToArray();
        True(survivors.Length == 0,
            "RNG-REHYDRATE-0 the retired packet plane is back in the shipped"
            + " assembly without its rehydration guards: "
            + string.Join(", ", survivors));
        Console.WriteLine(
            "INFO retired immigrant rehydration: the packet plane is absent,"
            + " so its RNG guards have nothing to hold.");
    }

    /// <summary>
    /// The namespace whose absence retires this whole contract.
    /// </summary>
    private const string RetiredPacketPlane = "ONI_Together.Networking.Packets.";

    internal static void RestoredOfferRehydrationCannotReachRandomGeneration()
    {
        ModAssemblyInput input = ModAssemblyFixture.Load();
        using var resolver = CreateResolver(input);
        using var stream = new MemoryStream(input.PeImage, writable: false);
        using AssemblyDefinition mod = AssemblyDefinition.ReadAssembly(stream,
            new ReaderParameters { AssemblyResolver = resolver });
        // The packet plane this contract guards was deleted, so the traversal
        // has nothing to walk and the whole suite threw "Sequence contains no
        // matching element" on its first lookup -- a permanently failing test
        // that said nothing about the shipped assembly. What is worth holding
        // is the deletion itself: if the plane ever comes back, so do the RNG
        // guards below.
        if (!ShipsRetiredPacketPlane(mod))
        {
            RequireRetiredPacketPlaneStaysRetired(mod);
            return;
        }
		RequireInstalledGameAssembly(input, "Assembly-CSharp.dll");
		RequireInstalledGameAssembly(input, "Assembly-CSharp-firstpass.dll");
		AnimationGuards guards = RequireAnimationGuards(mod, input, resolver);

		MethodDefinition root = Method(mod,
			"ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
			"TryRehydrateRestoredOffer");
		RequireReshuffleEventBarriers(mod);
		RequireDeferredControllerCallbacks(input, resolver);
		CallEdge[] edges = Traverse(root, guards).ToArray();
		CallEdge? forbidden = edges.FirstOrDefault(IsForbidden);
		True(forbidden is null,
			"RNG-REHYDRATE-1 forbidden rehydrate call path: " +
			(forbidden?.Path ?? "unknown"));
		RequireCarePackagePresentationBinding(mod, edges, guards);
		RequireInactiveGenerationRemainsForbidden(mod);
    }

	internal static void HarmonyReshufflePrefixesBindToInstalledTargetParameters()
	{
		ModAssemblyInput input = ModAssemblyFixture.Load();
		using var resolver = CreateResolver(input);
		using AssemblyDefinition mod = AssemblyDefinition.ReadAssembly(
			new MemoryStream(input.PeImage, writable: false),
			new ReaderParameters { AssemblyResolver = resolver });
		// The reshuffle patches went with the packet plane they served, so this
		// binding check has no prefixes left to bind. Their absence is the
		// contract now; if any comes back, every barrier is checked again.
		if (!ShipsReshuffleBarriers(mod))
		{
			RequireReshuffleBarriersStayRetired(mod);
			return;
		}
		string path = Path.Combine(input.GameLibsDirectory!, "Assembly-CSharp.dll");
		using AssemblyDefinition game = AssemblyDefinition.ReadAssembly(path,
			new ReaderParameters { AssemblyResolver = resolver });

		foreach (ReshuffleBarrier barrier in ReshuffleBarriers)
		{
			TypeDefinition patch = Types(mod.MainModule).Single(type =>
				type.FullName == barrier.PatchType);
			MethodDefinition prefix = patch.Methods.Single(method =>
				method.Name == "Prefix");
			TypeDefinition targetType = Types(game.MainModule).Single(type =>
				type.FullName == barrier.TargetType);
			MethodDefinition[] targets = targetType.Methods.Where(method =>
				method.Name == barrier.TargetMethod).ToArray();
			True(targets.Length > 0,
				$"HARMONY-BIND target missing: {barrier.TargetType}." +
				$"{barrier.TargetMethod}");
			foreach (MethodDefinition target in targets)
				RequirePrefixBindings(prefix, target, barrier);
		}
	}

	private static void RequirePrefixBindings(
		MethodDefinition prefix,
		MethodDefinition target,
		ReshuffleBarrier barrier)
	{
		foreach (ParameterDefinition parameter in prefix.Parameters)
		{
			if (parameter.Name == "__instance")
			{
				True(SameType(parameter.ParameterType, target.DeclaringType),
					$"HARMONY-BIND {barrier.PatchType}.Prefix parameter " +
					$"'__instance' type {parameter.ParameterType.FullName} does " +
					$"not match target {target.DeclaringType.FullName}");
				continue;
			}
			if (TryPositionalParameter(parameter.Name, out int position))
			{
				True(position < target.Parameters.Count,
					$"HARMONY-BIND {barrier.PatchType}.Prefix parameter " +
					$"'{parameter.Name}' has no target position in " +
					TargetSignature(target));
				True(SameType(parameter.ParameterType,
					target.Parameters[position].ParameterType),
					$"HARMONY-BIND {barrier.PatchType}.Prefix parameter " +
					$"'{parameter.Name}' type {parameter.ParameterType.FullName} does " +
					$"not match target position {position} type " +
					$"{target.Parameters[position].ParameterType.FullName}");
				continue;
			}
			if (parameter.Name.StartsWith("__", StringComparison.Ordinal))
			{
				True(parameter.Name is "__args"or "__originalMethod"or
					"__result"or "__resultRef"or "__state"or "__runOriginal",
					$"HARMONY-BIND unknown special Prefix parameter " +
					$"'{parameter.Name}' in {barrier.PatchType}");
				continue;
			}

			ParameterDefinition? targetParameter = target.Parameters.SingleOrDefault(
				candidate => candidate.Name == parameter.Name);
			True(targetParameter is not null,
				$"HARMONY-BIND {barrier.PatchType}.Prefix ordinary parameter " +
				$"'{parameter.Name}' does not bind to {TargetSignature(target)}; " +
				$"actual target parameters: {string.Join(", ", target.Parameters.Select(
					candidate => candidate.Name))}");
			True(SameType(parameter.ParameterType, targetParameter!.ParameterType),
				$"HARMONY-BIND {barrier.PatchType}.Prefix parameter " +
				$"'{parameter.Name}' type {parameter.ParameterType.FullName} does " +
				$"not match target type {targetParameter.ParameterType.FullName}");
		}
	}

	private static bool TryPositionalParameter(string name, out int position)
	{
		position = -1;
		if (!name.StartsWith("__", StringComparison.Ordinal) || name.Length < 3)
			return false;
		return int.TryParse(name.AsSpan(2), out position) && position >= 0;
	}

	private static bool SameType(TypeReference left, TypeReference right)
		=> left.FullName == right.FullName;

	private static string TargetSignature(MethodDefinition target)
		=> $"{target.DeclaringType.FullName}.{target.Name}(" +
			$"{string.Join(", ", target.Parameters.Select(parameter =>
				$"{parameter.Name}:{parameter.ParameterType.FullName}"))})";

    private static DefaultAssemblyResolver CreateResolver(
        ModAssemblyInput input)
    {
        var resolver = new DefaultAssemblyResolver();
        string root = ModAssemblyFixture.RepositoryRoot();
        resolver.AddSearchDirectory(Path.Combine(
            root, "ONI_Together", "bin", "Debug", "netstandard2.1"));
        resolver.AddSearchDirectory(Path.Combine(
            root, "Shared", "bin", "Debug", "netstandard2.1"));
        resolver.AddSearchDirectory(input.GameLibsDirectory
            ?? throw new InvalidOperationException("game libraries are missing"));
        return resolver;
    }

    private static void RequireInstalledGameAssembly(
        ModAssemblyInput input,
        string fileName)
    {
        string path = Path.Combine(input.GameLibsDirectory!, fileName);
        True(File.Exists(path), $"installed game assembly is missing: {fileName}");
        using AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path);
        True(TraversableAssemblies.Contains(assembly.Name.Name),
            $"unexpected game assembly identity: {assembly.Name.Name}");
    }

    private static IEnumerable<CallEdge> Traverse(
		MethodDefinition root, AnimationGuards? guards = null)
    {
        var pending = new Stack<CallEdge>();
		var visited = new HashSet<string>(StringComparer.Ordinal);
		pending.Push(new CallEdge(root, Signature(root), Signature(root), false));
        while (pending.Count > 0)
        {
			CallEdge current = pending.Pop();
			MethodDefinition target = current.Target
				?? throw new InvalidOperationException("call graph lost its method target");
			string identity = target.Module.Assembly.Name.Name + ":" +
				target.MetadataToken.ToInt32() + ":" + current.AnimationGuarded;
			if (!visited.Add(identity) || !target.HasBody)
				continue;
			bool animationGuarded = current.AnimationGuarded;
			foreach (CallReference call in Calls(target))
            {
				MethodReference reference = call.Method;
				animationGuarded |= IsOffsetHelper(reference);
                string path = current.Path + " -> " + Signature(reference);
				MethodDefinition? resolved = Resolve(reference);
				yield return new CallEdge(
					resolved, Signature(reference), path, call.IsDelegateBinding,
					animationGuarded);
				if (resolved is not null && TraversableAssemblies.Contains(
						resolved.Module.Assembly.Name.Name)
					&& !IsDelegateBindingBarrier(call)
					&& !(guards?.IsSafeAnimationCall(animationGuarded, resolved) ?? false))
					pending.Push(new CallEdge(
						resolved, Signature(resolved), path, false, animationGuarded));
            }
        }
    }

    private static IEnumerable<CallReference> Calls(MethodDefinition method)
        => method.Body.Instructions
            .Where(instruction => instruction.OpCode.Code is Code.Call
                or Code.Callvirt or Code.Newobj or Code.Ldftn)
			.Select(instruction => (
				Method: instruction.Operand as MethodReference,
				IsDelegateBinding: instruction.OpCode.Code == Code.Ldftn))
			.Where(call => call.Method is not null)
			.Select(call => new CallReference(
				call.Method!, call.IsDelegateBinding));

	private static bool IsForbidden(CallEdge edge)
	{
        string type = edge.Target?.DeclaringType.FullName
            ?? DeclaringType(edge.Signature);
        string name = edge.Target?.Name ?? MethodName(edge.Signature);
		return type == "ONI_Together.Networking.Packets.Social.ImmigrantOptionEntry"
		       && name is "ToGameDeliverable"or "MaterializeDuplicant"
		       || type == "MinionStartingStats"
		       && name is ".ctor"or "GenerateStats"or "GenerateCharacter"
		       || name is "GenerateStats"or "GenerateCharacter"
		       || type == "UnityEngine.Random"
		       || type.EndsWith("KRandom", StringComparison.Ordinal)
		       || type == "ImmigrantScreen" && name == "Initialize"
		       || type == "CharacterSelectionController"
		       && name == "InitializeContainers"
		       || type == "CharacterContainer"
		       && name is "SetMinion"or "GetIdleAnim";
	}

	private static bool IsDelegateBindingBarrier(CallReference call)
		=> call.IsDelegateBinding;

	private static void RequireDeferredControllerCallbacks(
		ModAssemblyInput input, IAssemblyResolver resolver)
	{
		foreach (string type in DeferredControllerCallbacks)
		{
			MethodDefinition? controller = InstalledMethod(input, resolver, type,
				"SetController");
			True(controller is not null && new[]
				{ "OnCharacterSelectionLimitReached", "OnCharacterSelectionLimitUnReached",
					"OnReplacedEvent", "Reshuffle" }.All(name => Calls(controller).Any(call =>
					call.IsDelegateBinding && call.Method.DeclaringType.Name == type
					&& call.Method.Name == name))
				&& Calls(controller).Any(call =>
					HasTarget(call.Method, "System.Delegate", "Combine")),
				"RNG-REHYDRATE-BARRIER SetController must defer callbacks: " + type);
		}
	}

	private static bool IsOffsetHelper(MethodReference reference)
		=> reference.DeclaringType.FullName
			== "ONI_Together.Networking.Packets.Social.ImmigrantOfferState"
			&& reference.Name == "SetDeterministicAnimationOffsets";

	private static void RequireReshuffleEventBarriers(AssemblyDefinition mod)
	{
		foreach (ReshuffleBarrier barrier in ReshuffleBarriers)
		{
			TypeDefinition patch = Types(mod.MainModule).Single(type =>
				type.FullName == barrier.PatchType);
			MethodDefinition prefix = patch.Methods.Single(method => method.Name == "Prefix");
			bool sessionGate = Calls(prefix).Any(call =>
				HasTarget(call.Method, "ONI_Together.Networking.MultiplayerSession",
					"get_InSession"));
			bool schedules = Calls(prefix).Any(call =>
				HasTarget(call.Method,
					"ONI_Together.Patches.GamePatches.ImmigrantScreenProceedPatch",
					"Submit"));
			True(HasHarmonyTarget(patch, barrier) && sessionGate && schedules,
				"RNG-REHYDRATE-BARRIER missing session scheduling Prefix: " +
				barrier.TargetType + "." + barrier.TargetMethod);
		}
	}

	private static bool HasHarmonyTarget(TypeDefinition patch, ReshuffleBarrier barrier)
		=> patch.CustomAttributes.Any(attribute =>
			attribute.AttributeType.FullName == "HarmonyLib.HarmonyPatch"
			&& attribute.ConstructorArguments.Any(argument =>
				argument.Value is TypeReference type && type.Name == barrier.TargetType)
			&& attribute.ConstructorArguments.Any(argument =>
				Equals(argument.Value, barrier.TargetMethod)));

	private static void RequireInactiveGenerationRemainsForbidden(
		AssemblyDefinition mod)
	{
		MethodDefinition inactive = Method(mod,
			"ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
			"TryGenerateInactiveContainers");
		CallEdge? generated = Traverse(inactive).FirstOrDefault(edge =>
			HasTarget(edge, "CharacterContainer", "GenerateCharacter")
			|| HasTarget(edge, "CarePackageContainer", "GenerateCharacter"));
		True(generated is not null,
			"RNG-REHYDRATE-BARRIER unprotected GenerateCharacter edge was hidden");
	}

	private static AnimationGuards RequireAnimationGuards(
		AssemblyDefinition mod,
		ModAssemblyInput input,
		IAssemblyResolver resolver)
	{
		MethodDefinition offsets = Method(mod,
			"ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
			"SetDeterministicAnimationOffsets");
		RequireAllControllerOffsets(offsets);
		MethodDefinition[] guarded = GuardedAnimationMethods(mod);
		foreach (MethodDefinition method in guarded.Take(3))
			RequireOffsetsBeforeAnimation(method, offsets);
		RequireLocalOffsetBeforeAnimation(guarded[3]);
		RequireQueuedRandomGuard(input, resolver);
		return new AnimationGuards(guarded);
	}

	private static MethodDefinition[] GuardedAnimationMethods(AssemblyDefinition mod)
		=> new[]
		{
			Method(mod, "ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
				"ConfigureRestoredAnimations"),
			Method(mod, "ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
				"PlayRestoredSelectionFeedback"),
			Method(mod, "ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
				"PlayRestoredDeselectionFeedback"),
			Method(mod, "ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
				"PlayBackground"),
		};

	private static void RequireAllControllerOffsets(MethodDefinition offsets)
	{
		foreach (string controller in new[]
		         { "animController", "bgAnimController", "fgAnimController", "fxAnim" })
			True(SetsControllerOffsetFalse(offsets, controller),
				"RNG-REHYDRATE-ANIM missing false loop offset for " + controller);
	}

	private static void RequireOffsetsBeforeAnimation(
		MethodDefinition method, MethodDefinition offsets)
	{
		int guard = CallIndex(method, offsets);
		int animation = AnimationCallIndex(method);
		True(guard >= 0 && animation >= 0 && guard < animation,
			"RNG-REHYDRATE-ANIM unguarded Queue/Play in " + method.Name);
	}

	private static void RequireLocalOffsetBeforeAnimation(MethodDefinition method)
	{
		int animation = AnimationCallIndex(method);
		True(animation >= 0 && WritesLoopOffsetFalseBefore(method, animation),
			"RNG-REHYDRATE-ANIM PlayBackground lacks false loop offset before Queue/Play");
	}

	private static bool SetsControllerOffsetFalse(
		MethodDefinition method, string controller)
	{
		Instruction[] instructions = method.Body.Instructions.ToArray();
		for (int index = 0; index < instructions.Length; index++)
			if (IsField(instructions[index], "CharacterContainer", controller)
				&& WritesLoopOffsetFalseAfter(
					instructions, index, Math.Min(index + 12, instructions.Length)))
				return true;
		return false;
	}

	private static bool WritesLoopOffsetFalseBefore(MethodDefinition method, int end)
		=> WritesLoopOffsetFalseAfter(method.Body.Instructions.ToArray(), -1, end);

	private static bool WritesLoopOffsetFalseAfter(
		IReadOnlyList<Instruction> instructions, int start, int end = int.MaxValue)
	{
		int limit = Math.Min(instructions.Count, end);
		for (int index = start + 1; index < limit; index++)
			if (IsField(instructions[index], "KAnimControllerBase", "randomiseLoopedOffset")
				&& PreviousCode(instructions, index) == Code.Ldc_I4_0)
				return true;
		return false;
	}

	private static int AnimationCallIndex(MethodDefinition method)
		=> method.Body.Instructions.Select((instruction, index) => (instruction, index))
			.Where(value => value.instruction.Operand is MethodReference reference
				&& IsAnimationCall(reference))
			.Select(value => value.index).DefaultIfEmpty(-1).First();

	private static int CallIndex(MethodDefinition method, MethodDefinition target)
		=> method.Body.Instructions.Select((instruction, index) => (instruction, index))
			.Where(value => value.instruction.Operand is MethodReference reference
				&& Same(Resolve(reference), target))
			.Select(value => value.index).DefaultIfEmpty(-1).First();

	private static bool IsAnimationCall(MethodReference reference)
		=> reference.DeclaringType.FullName == "KAnimControllerBase"
			&& reference.Name is "Queue"or "Play"or "AddAnimOverrides";

	private static bool IsField(Instruction instruction, string type, string name)
		=> instruction.Operand is FieldReference field
			&& field.DeclaringType.FullName == type && field.Name == name;

	private static Code PreviousCode(IReadOnlyList<Instruction> instructions, int index)
	{
		while (--index >= 0 && instructions[index].OpCode.Code == Code.Nop) { }
		return index < 0 ? Code.Nop : instructions[index].OpCode.Code;
	}

	private static void RequireQueuedRandomGuard(
		ModAssemblyInput input, IAssemblyResolver resolver)
	{
		MethodDefinition? method = InstalledMethod(
			input, resolver, "KAnimControllerBase", "StartQueuedAnim");
		True(method is not null,
			"RNG-REHYDRATE-ANIM missing installed KAnimControllerBase.StartQueuedAnim");
		Instruction[] instructions = method!.Body.Instructions.ToArray();
		int[] randomCalls = instructions.Select((instruction, index) => (instruction, index))
			.Where(value => value.instruction.Operand is MethodReference reference
				&& reference.DeclaringType.FullName == "UnityEngine.Random"
				&& reference.Name == "Range")
			.Select(value => value.index).ToArray();
		True(randomCalls.Length > 0 && randomCalls.All(index =>
			IsLoopOffsetTrueGuarded(instructions, index)),
			"RNG-REHYDRATE-ANIM StartQueuedAnim Random.Range is not guarded by randomiseLoopedOffset");
	}

	private static MethodDefinition? InstalledMethod(
		ModAssemblyInput input,
		IAssemblyResolver resolver,
		string typeName,
		string methodName)
	{
		foreach (string file in new[]
		         { "Assembly-CSharp.dll", "Assembly-CSharp-firstpass.dll" })
		{
			string path = Path.Combine(input.GameLibsDirectory!, file);
			AssemblyDefinition assembly = AssemblyDefinition.ReadAssembly(path,
				new ReaderParameters
				{
					AssemblyResolver = resolver,
					ReadingMode = ReadingMode.Immediate,
					InMemory = true,
				});
			MethodDefinition? method = Types(assembly.MainModule)
				.Where(type => type.FullName == typeName).SelectMany(type => type.Methods)
				.FirstOrDefault(candidate => candidate.Name == methodName);
			if (method is not null)
				return method;
		}
		return null;
	}

	private static bool IsLoopOffsetTrueGuarded(
		IReadOnlyList<Instruction> instructions, int randomIndex)
	{
		for (int index = 0; index + 2 < randomIndex; index++)
			if (IsField(instructions[index], "KAnimControllerBase", "randomiseLoopedOffset")
				&& instructions[index + 1].OpCode.Code is Code.Brfalse
					or Code.Brfalse_S
				&& instructions[index + 1].Operand is Instruction target
				&& target.Offset > instructions[randomIndex].Offset)
				return true;
		return false;
	}

	private static void RequireCarePackagePresentationBinding(
		AssemblyDefinition mod,
		IReadOnlyList<CallEdge> rehydrationEdges,
		AnimationGuards guards)
	{
		MethodDefinition carePackage = Method(mod,
			"ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
			"TryCreateRestoredCarePackage");
		MethodDefinition selection = Method(mod,
			"ONI_Together.Networking.Packets.Social.ImmigrantOfferState",
			"ConfigureRestoredSelection", "CarePackageContainer");
		CallEdge[] edges = Traverse(carePackage, guards).ToArray();
		True(rehydrationEdges.Any(edge => Same(edge.Target, carePackage)),
			"RNG-REHYDRATE-CARE-01 restored offer does not create a care package container");
		True(edges.Any(edge => HasTarget(edge, "CarePackageContainer", "SetInfoText")),
			"RNG-REHYDRATE-CARE-02 restored care package does not bind visible info/text");
		True(edges.Any(edge => Same(edge.Target, selection))
			&& DelegateTargets(selection).Any(callback => Traverse(callback, guards).Any(edge =>
				HasTarget(edge, "CharacterSelectionController", "AddDeliverable"))),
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

	private static bool HasTarget(MethodReference? reference, string type, string name)
		=> reference?.DeclaringType.FullName == type && reference.Name == name;

	private static IEnumerable<MethodDefinition> DelegateTargets(MethodDefinition method)
		=> Calls(method).Where(call => call.IsDelegateBinding)
			.Select(call => Resolve(call.Method)).OfType<MethodDefinition>();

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

    private sealed record CallReference(
		MethodReference Method,
		bool IsDelegateBinding);

	private sealed record ReshuffleBarrier(
		string TargetType,
		string TargetMethod,
		string PatchType);

	private sealed class AnimationGuards
	{
		internal AnimationGuards(IEnumerable<MethodDefinition> callers) { }

		internal bool IsSafeAnimationCall(bool guarded, MethodDefinition target)
			=> guarded && (target.DeclaringType.FullName is "KAnimControllerBase"
				or "KBatchedAnimController")
				&& target.Name is "Queue"or "Play"or "AddAnimOverrides"
					or "SwapAnims";
	}

    private sealed record CallEdge(
        MethodDefinition? Target,
        string Signature,
		string Path,
		bool IsDelegateBinding = false,
		bool AnimationGuarded = false);
}
