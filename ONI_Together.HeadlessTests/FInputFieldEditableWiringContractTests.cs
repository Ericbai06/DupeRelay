using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class FInputFieldEditableWiringContractTests
{
    private const string RelativePath =
        "Multiplayer/Integration/Presentation/Lib/Fui/FInputField.cs";

    internal static int RunCli()
    {
        try
        {
            ConvertedTmpInputIsRehookedAndEditable();
            Console.WriteLine("PASS FInputField converted TMP wiring is editable");
            return 0;
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine(
                "FAIL FInputField editable TMP wiring contract (red): "
                + error.Message);
            return 1;
        }
    }

    internal static void ConvertedTmpInputIsRehookedAndEditable()
    {
        ClassDeclarationSyntax inputClass = ParseInputClass();
        List<string> missing = [];

        RequireAssignment(inputClass, "textComponent", missing);
        RequireAssignment(inputClass, "placeholder", missing);
        RequireFocusSubscription(inputClass, missing);
        RequireInvocation(inputClass, "Select", missing);
        RequireInvocation(inputClass, "ActivateInputField", missing);
        RequireListener(inputClass, "onValueChanged", missing);
        RequireListener(inputClass, "onEndEdit", missing);

        if (missing.Count == 0)
            return;

        throw new InvalidOperationException(
            "FInputField must rehook TMP_InputField.textComponent and placeholder "
            + "after legacy Text conversion, then wire focus, activation, value-change, "
            + "and edit-end behavior. Missing: " + string.Join("; ", missing));
    }

    private static ClassDeclarationSyntax ParseInputClass()
    {
        string source = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(), "ONI_Together", RelativePath));
        CompilationUnitSyntax root = CSharpSyntaxTree.ParseText(source)
            .GetCompilationUnitRoot();
        return root.DescendantNodes()
            .OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == "FInputField");
    }

    private static void RequireAssignment(
        ClassDeclarationSyntax inputClass,
        string memberName,
        ICollection<string> missing)
    {
        bool found = inputClass.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Any(assignment => assignment.Left is MemberAccessExpressionSyntax access
                && access.Expression.ToString() == "inputField"
                && access.Name.Identifier.ValueText == memberName);
        if (!found)
            missing.Add("assignment to inputField." + memberName);
    }

    private static void RequireFocusSubscription(
        ClassDeclarationSyntax inputClass,
        ICollection<string> missing)
    {
        bool found = inputClass.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Any(assignment => assignment.IsKind(SyntaxKind.AddAssignmentExpression)
                && assignment.Left is MemberAccessExpressionSyntax access
                && access.Expression.ToString() == "inputField"
                && access.Name.Identifier.ValueText == "onFocus");
        if (!found)
            missing.Add("inputField.onFocus subscription");
    }

    private static void RequireInvocation(
        ClassDeclarationSyntax inputClass,
        string methodName,
        ICollection<string> missing)
    {
        bool found = inputClass.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(invocation => invocation.Expression is MemberAccessExpressionSyntax access
                && access.Expression.ToString() == "inputField"
                && access.Name.Identifier.ValueText == methodName);
        if (!found)
            missing.Add("inputField." + methodName + "()");
    }

    private static void RequireListener(
        ClassDeclarationSyntax inputClass,
        string eventName,
        ICollection<string> missing)
    {
        bool found = inputClass.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(invocation => IsAddListenerFor(invocation, eventName));
        if (!found)
            missing.Add("inputField." + eventName + ".AddListener(...)");
    }

    private static bool IsAddListenerFor(
        InvocationExpressionSyntax invocation,
        string eventName)
        => invocation.Expression is MemberAccessExpressionSyntax addListener
            && addListener.Name.Identifier.ValueText == "AddListener"
            && addListener.Expression is MemberAccessExpressionSyntax eventAccess
            && eventAccess.Expression.ToString() == "inputField"
            && eventAccess.Name.Identifier.ValueText == eventName;

    private static string FindRepositoryRoot()
    {
        DirectoryInfo? directory = new(Directory.GetCurrentDirectory());
        while (directory != null)
        {
            if (File.Exists(Path.Combine(
                    directory.FullName, "ONI_Together/ONI_Together.csproj")))
                return directory.FullName;
            directory = directory.Parent;
        }
        throw new InvalidOperationException(
            "ONI_Together repository root was not found.");
    }
}
