using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace ONI_Together.HeadlessTests;

internal static partial class NativeBipedExperienceClockRegressionTests
{
    internal static int RunCli()
    {
        try
        {
            Verify();
            Console.WriteLine("PASS Biped Athletics experience uses safe simulation intervals from the native IL pair");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL Biped experience clock: " + error);
            return 1;
        }
    }

    internal static void Verify()
    {
        using AssemblyDefinition game = AssemblyDefinition.ReadAssembly(Path.Combine(
            ModAssemblyFixture.ResolveGameLibs(), "Assembly-CSharp.dll"));
        TypeDefinition biped = game.MainModule.Types.Single(t => t.FullName == "BipedTransitionLayer");
        MethodDefinition begin = biped.Methods.Single(m => m.Name == "BeginTransition");
        MethodDefinition end = biped.Methods.Single(m => m.Name == "EndTransition");
        Instruction[] clocks = biped.Methods.Where(m => m.HasBody).SelectMany(m => m.Body.Instructions)
            .Where(IsClock).ToArray();
        Require(clocks.Length == 2 && begin.Body.Instructions.Count(IsClock) == 1
            && end.Body.Instructions.Count(IsClock) == 1, "the complete native Biped type must contain exactly this clock pair");
        FieldDefinition stamp = biped.Fields.Single(f => f.Name == "startTime");
        TypeDefinition navigator = game.MainModule.Types.Single(t => t.FullName == "Navigator");
        Require(stamp.IsPrivate && !Serialized(stamp)
            && !Serialized(navigator.Fields.Single(f => f.Name == "transitionDriver")),
            "Biped runtime stamp/driver changed their loaded-state contract");
        int store = begin.Body.Instructions.ToList().FindIndex(i => i.OpCode.Code == Code.Stfld
            && i.Operand is FieldReference field && field.Name == "startTime");
        Require(store >= 2 && begin.Body.Instructions[store - 2].OpCode.Code == Code.Ldarg_0
            && IsClock(begin.Body.Instructions[store - 1]), "native Begin must write the stamp on each running transition");
        Instruction[] writer = begin.Body.Instructions.Skip(store - 2).Take(3).ToArray();
        int read = end.Body.Instructions.ToList().FindIndex(IsClock);
        Require(read >= 0 && end.Body.Instructions[read + 1].OpCode.Code == Code.Ldarg_0
            && end.Body.Instructions[read + 2].Operand is FieldReference start && start.Name == "startTime"
            && end.Body.Instructions[read + 3].OpCode.Code == Code.Sub,
            "native End must consume exactly the timestamp subtraction being repaired");
        Instruction[] reader = end.Body.Instructions.Skip(read).Take(4).ToArray();
        Require(end.Body.Instructions.Any(i => i.Operand is FieldReference field
                && field.Name == "ALL_DAY_EXPERIENCE")
            && end.Body.Instructions.Any(i => i.Operand is MethodReference call
                && call.Name == "AddExperience"), "native Athletics experience rate and credit call must remain present");

        string root = Path.Combine(ModAssemblyFixture.RepositoryRoot(), "ONI_Together/Multiplayer/GameBridge/Native");
        SyntaxNode patch = CSharpSyntaxTree.ParseText(File.ReadAllText(Path.Combine(root,
            "Harmony/NativeCritterWallClockPatches.cs"))).GetRoot();
        string Methods = string.Join("\n", patch.DescendantNodes().OfType<MethodDeclarationSyntax>()
            .Where(m => m.Identifier.ValueText is "Transpiler" or "ReadBipedExperienceDuration"));
        string fixture = Fixture.Replace("/* PRODUCTION_METHODS */", Methods, StringComparison.Ordinal);
        string clock = File.ReadAllText(Path.Combine(root, "Simulation/CanonicalWallClock.cs"));
        var compilation = CSharpCompilation.Create("BipedClock_" + Guid.NewGuid(),
            new[] { fixture, clock }.Select(s => CSharpSyntaxTree.ParseText(s)),
            ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
                .Select(path => MetadataReference.CreateFromFile(path)),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var bytes = new MemoryStream();
        var result = compilation.Emit(bytes);
        if (!result.Success)
            throw new InvalidOperationException("production Biped clock fixture failed to compile: "
                + string.Join("; ", result.Diagnostics));
        try
        {
            Assembly.Load(bytes.ToArray()).GetType("BipedClockProbe")!.GetMethod("Run")!.Invoke(null,
                [writer.Select(i => i.OpCode.Value).ToArray(), reader.Select(i => i.OpCode.Value).ToArray(),
                    end.Body.Instructions.Select(i => i.OpCode.Value).ToArray(),
                    end.Body.Instructions.Select(i => i.Operand is MethodReference call ? call.FullName
                        : i.Operand is FieldReference field ? field.FullName : i.Operand?.ToString() ?? "").ToArray()]);
        }
        catch (TargetInvocationException error) when (error.InnerException != null)
        {
            throw new InvalidOperationException(error.InnerException.Message, error.InnerException);
        }
    }

    private static bool IsClock(Instruction instruction) => instruction.Operand is MethodReference call
        && call.DeclaringType.FullName == "UnityEngine.Time" && call.Name == "get_time";
    private static bool Serialized(FieldDefinition field) => field.CustomAttributes.Any(a =>
        a.AttributeType.FullName == "KSerialization.Serialize" || a.AttributeType.FullName == "KSerialization.SerializeAttribute");
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
