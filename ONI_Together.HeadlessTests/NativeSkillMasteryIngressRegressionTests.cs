using System.Reflection;
using System.Reflection.Emit;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;
using ONI_Together.Multiplayer.GameBridge.Social;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeSkillMasteryIngressRegressionTests
{
    internal static int RunCli()
    {
        try { Verify(); Console.WriteLine("PASS skill mastery checks native eligibility and applies once through ordered exact permits"); return 0; }
        catch (Exception failure) { Console.Error.WriteLine("FAIL skill mastery ingress: " + failure); return 1; }
    }

    internal static void Verify()
    {
        using var resolver = GameAssemblyResolver.Install();
        VerifyNativeIl();
        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer");
        string Read(string path) => File.ReadAllText(Path.Combine(root, path));
        var ports = CSharpSyntaxTree.ParseText(Read("GameBridge/Native/Social/NativePolicyNativePorts.cs")).GetRoot();
        string apply = ports.DescendantNodes().OfType<MethodDeclarationSyntax>().Single(m => m.Identifier.ValueText == "SetSkillMastery").ToString();
        var planning = CSharpSyntaxTree.ParseText(Read("GameBridge/Social/PolicyPlanning.cs")).GetRoot();
        string planner = planning.DescendantNodes().OfType<ClassDeclarationSyntax>().Single(c => c.Identifier.ValueText == "MasteryPlanner").ToString();
        string[] sources = [Fixture.Replace("/* APPLY */", apply).Replace("/* PLANNER */", planner),
            Read("GameBridge/Native/Harmony/NativeProposalCausalKeys.cs"),
            Read("GameBridge/Native/Harmony/NativeSkillMasteryProposalIngress.cs"),
            Read("GameBridge/Native/Social/NativeSkillMasteryPlanningPort.cs")];
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(SkillMasteryProposal).Assembly.Location).Append(HarmonyReferencePath()).Distinct().Select(p => MetadataReference.CreateFromFile(p));
        var compilation = CSharpCompilation.Create("SkillMastery_" + Guid.NewGuid(),
            sources.Select(s => CSharpSyntaxTree.ParseText(s)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        Require(result.Success, "fixture compilation: " + string.Join("; ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        try { Assembly.Load(bytes.ToArray()).GetType("SkillMasteryProbe")!.GetMethod("Run")!.Invoke(null, null); }
        catch (TargetInvocationException failure) when (failure.InnerException != null)
        { throw new InvalidOperationException(failure.InnerException.Message, failure.InnerException); }
        // The game's MonoMod emitter references MarkSequencePoint removed
        // from .NET 8. Validate its compiled installation/recording and exact
        // ownership here; live Harmony installation remains a Mono-game check.
        VerifyCompiledInstallation();
        NativeIngressInstallationContractTests.VerifyAll();
    }

    private static string HarmonyReferencePath() => typeof(HarmonyLib.Harmony).Assembly.Location;

    private static void VerifyNativeIl()
    {
        using var game = AssemblyDefinition.ReadAssembly(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        var resume = game.MainModule.Types.Single(t => t.FullName == "MinionResume");
        var master = resume.Methods.Single(m => m.Name == "MasterSkill");
        Require(master.IsPublic && !master.IsStatic && master.ReturnType.FullName == "System.Void"
            && master.Parameters.Count == 1 && master.Parameters[0].ParameterType.FullName == "System.String",
            "actual native mastery signature changed");
        var calls = master.Body.Instructions.Select(i => i.Operand).OfType<MethodReference>().ToArray();
        Require(!calls.Any(m => m.Name is "CanMasterSkill" or "GetSkillMasteryConditions" or "HasMasteredSkill")
            && calls.Count(m => m.Name == "ApplySkillPerksForSkill") == 1, "negative native guardless mutation changed");
        var click = game.MainModule.Types.Single(t => t.FullName == "SkillWidget").Methods.Single(m => m.Name == "OnPointerClick");
        Require(click.Body.Instructions.Any(i => i.Offset == 0x169 && i.Operand is MethodReference m && m.Name == "MasterSkill"),
            "normal UI no longer calls this exact native target");
        // Execute the actual native condition predicate's small IL body, rather
        // than duplicating its exclusion list as the behavioral oracle.
        var predicate = resume.NestedTypes.SelectMany(t => t.Methods).Single(m => m.Name.StartsWith("<CanMasterSkill>b__", StringComparison.Ordinal));
        var dynamic = new DynamicMethod("NativeCanMasterCondition", typeof(bool), [typeof(int)]);
        var il = dynamic.GetILGenerator();
        var labels = predicate.Body.Instructions.ToDictionary(i => i, _ => il.DefineLabel());
        foreach (Instruction instruction in predicate.Body.Instructions)
        {
            il.MarkLabel(labels[instruction]);
            switch (instruction.OpCode.Code)
            {
                case Code.Ldarg_1: il.Emit(System.Reflection.Emit.OpCodes.Ldarg_0); break;
                case Code.Ldc_I4_1: il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4_1); break;
                case Code.Ldc_I4_2: il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4_2); break;
                case Code.Ldc_I4_3: il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4_3); break;
                case Code.Ldc_I4_4: il.Emit(System.Reflection.Emit.OpCodes.Ldc_I4_4); break;
                case Code.Beq_S: il.Emit(System.Reflection.Emit.OpCodes.Beq, labels[(Instruction)instruction.Operand]); break;
                case Code.Ceq: il.Emit(System.Reflection.Emit.OpCodes.Ceq); break;
                case Code.Ret: il.Emit(System.Reflection.Emit.OpCodes.Ret); break;
                default: throw new InvalidOperationException("unverified native condition opcode: " + instruction.OpCode);
            }
        }
        var blocked = dynamic.CreateDelegate<Func<int, bool>>();
        var conditions = resume.NestedTypes.Single(t => t.Name == "SkillMasteryConditions");
        foreach (var field in conditions.Fields.Where(f => f.HasConstant))
            Require(blocked(Convert.ToInt32(field.Constant)) == (field.Name is "UnableToLearn" or "NeedsSkillPoints" or "MissingPreviousSkill"),
                "actual native predicate changed eligibility: " + field.Name);
        Assembly production = typeof(SkillMasteryProposal).Assembly;
        Type patch = production.GetType("ONI_Together.Multiplayer.GameBridge.Native.Harmony.NativeSkillMasteryProposalIngress", true)!;
        MethodInfo validate = patch.GetMethod("Validate", BindingFlags.NonPublic | BindingFlags.Static)!;
        MethodInfo actual = Assembly.LoadFrom(Path.Combine(ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"))
            .GetType("MinionResume", true)!.GetMethod("MasterSkill", [typeof(string)])!;
        var original = HarmonyLib.PatchProcessor.GetOriginalInstructions(actual);
        validate.Invoke(null, [actual, original]);
        var tampered = original.Where(i => i.operand is not MethodInfo m || m.Name != "ApplySkillPerksForSkill").ToArray();
        try { validate.Invoke(null, [actual, tampered]); }
        catch (TargetInvocationException failure) when (failure.InnerException is InvalidOperationException) { return; }
        throw new InvalidOperationException("native effect ABI guard accepted a missing perk call");
    }

    private static void VerifyCompiledInstallation()
    {
        using var assembly = AssemblyDefinition.ReadAssembly(typeof(SkillMasteryProposal).Assembly.Location);
        const string harmony = "ONI_Together.Multiplayer.GameBridge.Native.Harmony.";
        var bootstrap = assembly.MainModule.GetType(harmony + "NativeHarmonyBootstrap");
        var installs = bootstrap.Methods.Single(m => m.Name == "PatchSocialProposalIngress").Body.Instructions;
        Require(installs.Any(i => Equals(i.Operand, "social.policy.skill-mastery"))
            && installs.Any(i => i.Operand is MethodReference m && m.DeclaringType.FullName == harmony + "NativeSkillMasteryProposalIngress" && m.Name == "Install"),
            "production bootstrap omitted mastery installation");
        var installer = assembly.MainModule.GetType(harmony + "NativeSkillMasteryProposalIngress").Methods.Single(m => m.Name == "Install").Body.Instructions;
        Require(installer.Any(i => i.Operand is MethodReference m && m.Name == "RecordProposalPrefix"), "direct installer did not record its prefix");
        var production = typeof(SkillMasteryProposal).Assembly;
        var validator = production.GetType(harmony + "NativeHarmonyIngressValidator", true)!;
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var prefix = production.GetType(harmony + "NativeSkillMasteryProposalIngress", true)!.GetMethod("MasterSkillPrefix", flags)!;
        Require((bool)validator.GetMethod("IsProposalPrefix", flags)!.Invoke(null, [prefix])!, "compiled prefix classifier excludes mastery");
        var match = validator.GetMethod("IsExpectedIngressType", flags)!;
        Require((bool)match.Invoke(null, ["social.policy.skill-mastery", prefix])!
            && !(bool)match.Invoke(null, ["social.policy.duplicant-priority", prefix])!, "compiled mastery route classification is not exact");
        var apply = assembly.MainModule.GetType("ONI_Together.Multiplayer.GameBridge.Native.Social.NativePolicyNativePorts")
            .Methods.Single(m => m.Name == "SetSkillMastery").Body.Instructions;
        Require(apply.Any(i => i.Operand is MethodReference m && m.Name == "PermitExecution")
            && apply.Any(i => i.Operand is MethodReference m && m.Name == "MasterSkill"), "compiled executor lacks its native permit path");
    }

    private static void Require(bool condition, string message)
    { if (!condition) throw new InvalidOperationException(message); }
}
