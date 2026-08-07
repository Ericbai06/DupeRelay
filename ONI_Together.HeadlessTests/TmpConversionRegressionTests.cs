using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

/// <summary>
/// 语义回归：真实游戏报错
/// "Multiplayer presentation assets failed closed at TMP text conversion:
/// Assets/UIs/mp_screen.prefab: Object reference not set to an instance of an object"
/// 的快速 CLI 路由。验收语义必须从实际转换方法的 AST 证明并执行：
/// 1) 在 DestroyImmediate(text) 之前将 text.gameObject 捕获到一个 GameObject owner；
/// 2) DestroyImmediate(text)；
/// 3) 销毁后用该 owner 调用 AddComponent&lt;LocText&gt;()；
/// 4) 销毁后不再访问 text.gameObject。
/// 删除 DestroyImmediate 或 AddComponent、缺少捕获、改用非 owner 接收者，
/// 或把 text.gameObject 访问移到销毁后都不能绿。
/// </summary>
internal static partial class TmpConversionRegressionTests
{
    private const string ProductionTmpConverterPath =
        "Multiplayer/Integration/Presentation/Lib/Tmp/TmpConverter.cs";
    private const string PrefabAssetPath = "Assets/UIs/mp_screen.prefab";
    private const string DestroyOperationName = "DestroyImmediate";
    private const string AddComponentOperationName = "AddComponent";
    private const string LocTextTypeName = "LocText";
    private const string ValidSettingsFixture = """
        {"Font":"NotoSans-Regular","Color":[1,1,1,1],"Content":"Multiplayer"}
        """;

    internal static int RunCli()
    {
        Console.WriteLine("INFO tmp conversion regression source: "
            + Path.Combine(FindRepositoryRoot(), "ONI_Together", ProductionTmpConverterPath));
        ProbeRealCoreAbiBlockage();

        try
        {
            RunDefault();
            Console.WriteLine("PASS tmp conversion regression");
            return 0;
        }
        catch (NullReferenceException error)
        {
            Console.Error.WriteLine("FAIL tmp conversion regression (red): "
                + error.GetBaseException().Message);
            Console.Error.WriteLine("FAIL semantic: " + error.Message);
            Console.Error.WriteLine("FAIL stack: " + error.ToString());
            return 1;
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine("FAIL tmp conversion regression (red): " + error.Message);
            return 1;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine("FAIL tmp conversion regression: " + error);
            return 1;
        }
    }

    internal static void RunDefault() => RunConversionCoreRegression();

    private static void RunConversionCoreRegression()
    {
        CorePattern pattern = ExtractCorePattern();
        PrintAstProof(pattern);
        RequireDestroyImmediate(pattern);
        ExecuteOwnerAfterDestroyNreIfRed(pattern);
        RequireOwnerCapture(pattern);
        RequirePostDestroyAddComponent(pattern);
        RequireCapturedOwnerReceiver(pattern);
        RequireInputFieldRehookContract();
        ExecuteFixedPatternSeam();
    }

    private static void PrintAstProof(CorePattern pattern)
    {
        Console.WriteLine("INFO AST proof: conversion method=" + pattern.MethodName
            + "; DestroyImmediate(text)=" + pattern.HasDestroy
            + "; capture before destroy="
            + (pattern.CaptureVariable == null ? "none" : "'" + pattern.CaptureVariable + "'")
            + "; post-destroy AddComponent<LocText> receiver="
            + (pattern.PostDestroyAddComponentReceiver == null
                ? "none"
                : "'" + pattern.PostDestroyAddComponentReceiver + "'")
            + "; post-destroy text.gameObject accesses="
            + (pattern.PostDestroyAccesses.Length == 0
                ? "none"
                : string.Join(",", pattern.PostDestroyAccesses)));
    }

    private static void RequireDestroyImmediate(CorePattern pattern)
    {
        if (!pattern.HasDestroy)
        {
            throw new InvalidOperationException(
                "TMP conversion core is missing DestroyImmediate(text): TmpConverter."
                + pattern.MethodName + "("
                + PrefabAssetPath + ") must destroy the legacy Text component; deleting the destroy "
                + "cannot satisfy the owner-after-destroy contract.");
        }
    }

    private static void ExecuteOwnerAfterDestroyNreIfRed(CorePattern pattern)
    {
        if (pattern.PostDestroyAccesses.Length == 0)
            return;

        Console.WriteLine("INFO production still accesses text.gameObject after destroy: "
            + string.Join(", ", pattern.PostDestroyAccesses)
            + "; executing the core sequence against Unity destroyed-object semantics.");
        ExecuteOwnerAfterDestroyNre(pattern);
    }

    private static void RequireOwnerCapture(CorePattern pattern)
    {
        if (pattern.CaptureVariable == null)
        {
            throw new InvalidOperationException(
                "TMP conversion core does not capture a GameObject owner before "
                + "DestroyImmediate(text): TmpConverter." + pattern.MethodName
                + "(" + PrefabAssetPath
                + ") must declare a local initialized from text.gameObject before the destroy.");
        }
    }

    private static void RequirePostDestroyAddComponent(CorePattern pattern)
    {
        if (pattern.PostDestroyAddComponentReceiver == null)
        {
            throw new InvalidOperationException(
                "TMP conversion core is missing the post-destroy AddComponent<LocText>() "
                + "call on the captured owner: TmpConverter." + pattern.MethodName
                + "(" + PrefabAssetPath
                + ") must still create the LocText through the captured owner; deleting the "
                + "component creation cannot satisfy the conversion contract.");
        }
    }

    private static void RequireCapturedOwnerReceiver(CorePattern pattern)
    {
        if (string.Equals(pattern.PostDestroyAddComponentReceiver, pattern.CaptureVariable,
                StringComparison.Ordinal))
            return;

        throw new InvalidOperationException(
            "TMP conversion core creates LocText through '"
            + pattern.PostDestroyAddComponentReceiver + "' instead of the captured owner '"
            + pattern.CaptureVariable + "': the AddComponent<LocText>() receiver after "
            + "DestroyImmediate(text) must be the owner captured before the destroy.");
    }

    private static void ExecuteOwnerAfterDestroyNre(CorePattern pattern)
    {
        FakeText text = new(new FakeGameObject("HeaderLabel"), ValidSettingsFixture);
        string objectName = text.GameObject!.Name;
        if (!HasValidSettings(text.Text))
        {
            throw new InvalidOperationException(
                "TMP conversion regression fixture must carry valid settings JSON.");
        }

        // 生产语句：UnityEngine.Object.DestroyImmediate(text);
        text.DestroyImmediate();

        // 生产下一语句：LocText locText = text.gameObject.AddComponent<LocText>();
        // Unity 语义：已销毁组件的 gameObject 读为 null，实例方法调用产生真实 NRE。
        try
        {
            FakeGameObject owner = text.GameObject!;
            _ = owner.AddComponent<FakeLocText>();
        }
        catch (NullReferenceException error)
        {
            throw new NullReferenceException(
                "TMP conversion core executes an owner-after-destroy access: "
                + "TmpConverter." + pattern.MethodName + "(" + PrefabAssetPath
                + ") for object '"
                + objectName + "' destroys the legacy Text and then accesses text.gameObject ("
                + string.Join(", ", pattern.PostDestroyAccesses)
                + "); under Unity semantics the destroyed Text's gameObject reads as null, "
                + "so the owner dereference throws: " + error.Message,
                error);
        }
    }

    private static void ExecuteFixedPatternSeam()
    {
        FakeText text = new(new FakeGameObject("HeaderLabel"), ValidSettingsFixture);
        if (!HasValidSettings(text.Text))
        {
            throw new InvalidOperationException(
                "TMP conversion regression fixture must carry valid settings JSON.");
        }

        // 修复模式（与 AST 证明一致）：销毁前捕获 owner，销毁后用 owner 创建 LocText。
        FakeGameObject owner = text.GameObject!;
        text.DestroyImmediate();
        _ = owner.AddComponent<FakeLocText>();
        Console.WriteLine("INFO fixed pattern executed without owner-after-destroy NRE.");
    }

    private static CorePattern ExtractCorePattern()
    {
        ClassDeclarationSyntax converter = ParseConverter();
        MethodDeclarationSyntax conversionMethod = FindConversionMethod(converter);
        RequireReplaceAllCalls(converter, conversionMethod);
        int destroyPosition = FindDestroyPosition(conversionMethod);
        return new CorePattern
        {
            MethodName = conversionMethod.Identifier.ValueText,
            HasDestroy = destroyPosition >= 0,
            CaptureVariable = FindCaptureVariable(conversionMethod, destroyPosition),
            PostDestroyAddComponentReceiver =
                FindPostDestroyAddComponentReceiver(conversionMethod, destroyPosition),
            PostDestroyAccesses = FindPostDestroyAccesses(
                conversionMethod, destroyPosition),
        };
    }

    private static ClassDeclarationSyntax ParseConverter()
    {
        string source = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(), "ONI_Together", ProductionTmpConverterPath));
        SyntaxTree tree = CSharpSyntaxTree.ParseText(source);
        CompilationUnitSyntax root = tree.GetCompilationUnitRoot();
        return root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "TmpConverter");
    }

    private static MethodDeclarationSyntax FindConversionMethod(
        ClassDeclarationSyntax converter)
    {
        MethodDeclarationSyntax[] candidates = converter.Members
            .OfType<MethodDeclarationSyntax>()
            .Where(method => FindDestroyPosition(method) >= 0)
            .ToArray();
        if (candidates.Length != 1)
        {
            throw new InvalidOperationException(
                "TmpConverter must contain exactly one conversion method with "
                + "DestroyImmediate(text); found " + candidates.Length + ".");
        }
        return candidates[0];
    }

    private static void RequireReplaceAllCalls(
        ClassDeclarationSyntax converter,
        MethodDeclarationSyntax conversionMethod)
    {
        MethodDeclarationSyntax replaceAll = Method(converter, "ReplaceAllText");
        if (!Calls(replaceAll, conversionMethod.Identifier.ValueText))
        {
            throw new InvalidOperationException(
                "TmpConverter.ReplaceAllText must call the unique conversion method '"
                + conversionMethod.Identifier.ValueText + "'.");
        }
    }

    private static int FindDestroyPosition(MethodDeclarationSyntax replaceAll)
    {
        foreach (InvocationExpressionSyntax invocation in replaceAll.DescendantNodes()
                     .OfType<InvocationExpressionSyntax>())
        {
            if (invocation.Expression is MemberAccessExpressionSyntax access
                && access.Name.Identifier.ValueText == DestroyOperationName
                && access.Expression.ToString() == "UnityEngine.Object"
                && invocation.ArgumentList.Arguments.Count > 0
                && invocation.ArgumentList.Arguments[0].ToString() == "text")
            {
                return invocation.SpanStart;
            }
        }
        return -1;
    }

    private static string? FindCaptureVariable(
        MethodDeclarationSyntax conversionMethod, int destroyPosition)
    {
        foreach (LocalDeclarationStatementSyntax declaration in conversionMethod.DescendantNodes()
                     .OfType<LocalDeclarationStatementSyntax>())
        {
            VariableDeclaratorSyntax? variable =
                declaration.Declaration.Variables.Count == 1
                    ? declaration.Declaration.Variables[0]
                    : null;
            if (variable != null
                && variable.Initializer?.Value is MemberAccessExpressionSyntax initializer
                && IsTextGameObjectAccess(initializer)
                && destroyPosition >= 0
                && declaration.SpanStart < destroyPosition)
            {
                return variable.Identifier.ValueText;
            }
        }
        return null;
    }

    private static string? FindPostDestroyAddComponentReceiver(
        MethodDeclarationSyntax conversionMethod, int destroyPosition)
    {
        foreach (InvocationExpressionSyntax invocation in conversionMethod.DescendantNodes()
                     .OfType<InvocationExpressionSyntax>())
        {
            if (invocation.Expression is not MemberAccessExpressionSyntax access
                || access.Name is not GenericNameSyntax generic
                || generic.Identifier.ValueText != AddComponentOperationName
                || !generic.TypeArgumentList.Arguments
                    .Any(argument => argument.ToString() == LocTextTypeName))
            {
                continue;
            }
            if (destroyPosition >= 0 && invocation.SpanStart <= destroyPosition)
                continue;
            return access.Expression.ToString();
        }
        return null;
    }

    private static string[] FindPostDestroyAccesses(
        MethodDeclarationSyntax conversionMethod, int destroyPosition)
        => conversionMethod.DescendantNodes()
            .OfType<MemberAccessExpressionSyntax>()
            .Where(IsTextGameObjectAccess)
            .Where(access => destroyPosition >= 0 && access.SpanStart > destroyPosition)
            .Select(access => access.ToString())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

    private static bool Calls(
        MethodDeclarationSyntax method,
        string methodName)
        => method.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(invocation => InvocationName(invocation) == methodName);

    private static string InvocationName(InvocationExpressionSyntax invocation)
        => invocation.Expression switch
        {
            MemberAccessExpressionSyntax access => access.Name.Identifier.ValueText,
            IdentifierNameSyntax identifier => identifier.Identifier.ValueText,
            _ => string.Empty,
        };

    private static MethodDeclarationSyntax Method(
        ClassDeclarationSyntax converter,
        string methodName)
        => converter.Members.OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName);

    private static bool IsTextGameObjectAccess(ExpressionSyntax expression)
        => expression is MemberAccessExpressionSyntax access
           && access.Expression.ToString() == "text"
           && access.Name.Identifier.ValueText == "gameObject";

    private static bool HasValidSettings(string serializedText)
        => !string.IsNullOrWhiteSpace(serializedText)
           && serializedText.StartsWith("{", StringComparison.Ordinal)
           && serializedText.EndsWith("}", StringComparison.Ordinal);

    private static void ProbeRealCoreAbiBlockage()
    {
        try
        {
            Assembly.Load(new AssemblyName("UnityEngine"));
            Console.WriteLine("INFO UnityEngine assembly is resolvable in the headless host");
        }
        catch (Exception error)
        {
            Console.WriteLine("INFO real core BLOCKED (Unity ABI): "
                + error.GetType().Name + ": " + error.Message);
            return;
        }

        try
        {
            Assembly mod = Assembly.Load(new AssemblyName("ONI_Together"));
            Type converterType = mod.GetType(
                "ONI_Together.Multiplayer.Integration.Presentation.Lib.Tmp.TmpConverter",
                throwOnError: true)!;
            Activator.CreateInstance(converterType, nonPublic: true);
            Console.WriteLine("INFO real TmpConverter constructed headless (unexpected)");
        }
        catch (Exception error)
        {
            Console.WriteLine("INFO real core BLOCKED (Unity ABI): "
                + error.GetType().Name + ": " + error.Message);
        }
    }

    private static string FindRepositoryRoot()
    {
        for (DirectoryInfo? current = new(AppContext.BaseDirectory);
             current != null;
             current = current.Parent)
        {
            if (File.Exists(Path.Combine(
                    current.FullName, "ONI_Together", "ONI_Together.csproj")))
                return current.FullName;
        }
        throw new InvalidOperationException("ONI_Together repository root was not found.");
    }

    private sealed class CorePattern
    {
        public string MethodName { get; init; } = string.Empty;
        public bool HasDestroy { get; init; }
        public string? CaptureVariable { get; init; }
        public string? PostDestroyAddComponentReceiver { get; init; }
        public string[] PostDestroyAccesses { get; init; } = Array.Empty<string>();
    }

    private sealed class FakeGameObject
    {
        public string Name { get; }

        public FakeGameObject(string name) => Name = name;

        public T AddComponent<T>() where T : class, new() => new T();
    }

    private sealed class FakeText
    {
        public FakeGameObject? GameObject { get; private set; }
        public string Text { get; }

        public FakeText(FakeGameObject gameObject, string text)
        {
            GameObject = gameObject;
            Text = text;
        }

        public void DestroyImmediate() => GameObject = null;
    }

    private sealed class FakeLocText
    {
    }
}
