using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static class FInputFieldConvertedVisualContractTests
{
    private const string InputPath =
        "Multiplayer/Integration/Presentation/Lib/Fui/FInputField.cs";
    private const string ConverterPath =
        "Multiplayer/Integration/Presentation/Lib/Tmp/TmpConverter.cs";

    internal static int RunCli()
    {
        try
        {
            ConvertedInputUsesLocTextAndEditableLifecycle();
            Console.WriteLine(
                "PASS converted FInputField visual and editing contract");
            return 0;
        }
        catch (InvalidOperationException error)
        {
            Console.Error.WriteLine(
                "FAIL converted FInputField visual and editing contract (red): "
                + error.Message);
            return 1;
        }
    }

    internal static void ConvertedInputUsesLocTextAndEditableLifecycle()
    {
        ClassDeclarationSyntax inputClass = ParseClass(InputPath, "FInputField");
        ClassDeclarationSyntax converterClass = ParseClass(
            ConverterPath, "TmpConverter");
        List<string> failures = [];

        RequireLocTextRehook(inputClass, failures);
        RequireConvertedFontPath(converterClass, failures);
        RequirePlaceholderState(inputClass, failures);
        RequireEditableLifecycle(inputClass, failures);

        if (failures.Count > 0)
            throw new InvalidOperationException(string.Join("; ", failures));
    }

    private static void RequireLocTextRehook(
        ClassDeclarationSyntax inputClass,
        ICollection<string> failures)
    {
        RequireLocTextAssignment(
            inputClass, "textComponent", "TextNodeName", failures);
        RequireLocTextAssignment(
            inputClass, "placeholder", "PlaceholderNodeName", failures);
    }

    private static void RequireLocTextAssignment(
        ClassDeclarationSyntax inputClass,
        string memberName,
        string argumentName,
        ICollection<string> failures)
    {
        InvocationExpressionSyntax? resolverCall = inputClass.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Where(assignment => IsInputMember(assignment.Left, memberName))
            .Select(assignment => assignment.Right)
            .OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(invocation => HasSingleArgument(
                invocation, argumentName));
        if (resolverCall == null)
        {
            failures.Add(
                "inputField." + memberName
                + " is not rehooked from converted node " + argumentName);
            return;
        }

        string resolverName = InvocationName(resolverCall);
        MethodDeclarationSyntax? resolver = inputClass.Members
            .OfType<MethodDeclarationSyntax>()
            .FirstOrDefault(method => method.Identifier.ValueText == resolverName);
        if (resolver?.ReturnType.ToString() != "LocText")
        {
            failures.Add(
                "inputField." + memberName + " resolver '" + resolverName
                + "' must return LocText and reject default TMP_Text");
        }
    }

    private static bool IsInputMember(ExpressionSyntax expression, string memberName)
        => expression is MemberAccessExpressionSyntax left
            && left.Expression.ToString() == "inputField"
            && left.Name.Identifier.ValueText == memberName;

    private static bool HasSingleArgument(
        InvocationExpressionSyntax invocation,
        string argumentName)
        => invocation.ArgumentList.Arguments.Count == 1
            && invocation.ArgumentList.Arguments[0].ToString() == argumentName;

    private static void RequireConvertedFontPath(
        ClassDeclarationSyntax converterClass,
        ICollection<string> failures)
    {
        MethodDeclarationSyntax configure = Method(
            converterClass, "ConfigureLocText");
        AssignmentExpressionSyntax? fontAssignment = configure.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .FirstOrDefault(assignment => assignment.Left.ToString()
                == "locText.font");
        if (fontAssignment == null
            || !fontAssignment.Right.ToString().Contains(
                "_regularFont", StringComparison.Ordinal)
            || !fontAssignment.Right.ToString().Contains(
                "_grayStrokeFont", StringComparison.Ordinal))
        {
            failures.Add(
                "TmpConverter.ConfigureLocText must assign the converted "
                + "LocText font from the mod-loaded regular/gray-stroke font path");
        }
    }

    private static void RequirePlaceholderState(
        ClassDeclarationSyntax inputClass,
        ICollection<string> failures)
    {
        MethodDeclarationSyntax refresh = Method(
            inputClass, "RefreshVisualState");
        InvocationExpressionSyntax? setActive = refresh.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .FirstOrDefault(invocation => InvocationName(invocation) == "SetActive");
        bool exactState = setActive?.ArgumentList.Arguments.Count == 1
            && setActive.ArgumentList.Arguments[0].ToString()
                == "string.IsNullOrEmpty(inputField.text)";
        if (!exactState)
        {
            failures.Add(
                "placeholder visibility must be true for an empty value and "
                + "false for a non-empty value");
        }

        MethodDeclarationSyntax configure = Method(inputClass, "Configure");
        if (!Calls(configure, "SetDisplayValue"))
            failures.Add("Configure must apply the supplied default value");
    }

    private static void RequireEditableLifecycle(
        ClassDeclarationSyntax inputClass,
        ICollection<string> failures)
    {
        MethodDeclarationSyntax listeners = Method(inputClass, "RegisterListeners");
        if (!HasFocusSubscription(listeners))
            failures.Add("RegisterListeners must subscribe inputField.onFocus");

        MethodDeclarationSyntax editStart = Method(inputClass, "OnEditStart");
        if (!Calls(editStart, "Select") || !Calls(editStart, "ActivateInputField"))
        {
            failures.Add(
                "OnEditStart must select and activate the TMP_InputField");
        }

        if (!HasListener(listeners, "onValueChanged")
            || !HasListener(listeners, "onEndEdit"))
        {
            failures.Add(
                "RegisterListeners must wire value-change and edit-end events");
        }
    }

    private static bool HasFocusSubscription(MethodDeclarationSyntax method)
        => method.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .Any(assignment => assignment.IsKind(
                    SyntaxKind.AddAssignmentExpression)
                && assignment.Left.ToString() == "inputField.onFocus");

    private static bool HasListener(
        MethodDeclarationSyntax method,
        string eventName)
        => method.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(invocation => invocation.Expression.ToString()
                == "inputField." + eventName + ".AddListener");

    private static bool Calls(MethodDeclarationSyntax method, string methodName)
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
        ClassDeclarationSyntax type,
        string methodName)
        => type.Members.OfType<MethodDeclarationSyntax>()
            .Single(method => method.Identifier.ValueText == methodName);

    private static ClassDeclarationSyntax ParseClass(
        string relativePath,
        string className)
    {
        string source = File.ReadAllText(Path.Combine(
            FindRepositoryRoot(), "ONI_Together", relativePath));
        return CSharpSyntaxTree.ParseText(source).GetCompilationUnitRoot()
            .DescendantNodes().OfType<ClassDeclarationSyntax>()
            .Single(type => type.Identifier.ValueText == className);
    }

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
