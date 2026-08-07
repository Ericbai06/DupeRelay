using System;
using System.Linq;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace ONI_Together.HeadlessTests;

internal static partial class TmpConversionRegressionTests
{
    private static void RequireInputFieldRehookContract()
    {
        ClassDeclarationSyntax converter = ParseConverter();
        MethodDeclarationSyntax replaceAll = Method(converter, "ReplaceAllText");
        MethodDeclarationSyntax[] candidates = converter.Members
            .OfType<MethodDeclarationSyntax>()
            .Where(HasBothInputAssignments)
            .ToArray();
        if (candidates.Length != 1)
        {
            throw new InvalidOperationException(
                "TmpConverter must contain exactly one input-field rehook method; found "
                + candidates.Length + ".");
        }

        MethodDeclarationSyntax rehook = candidates[0];
        if (!Calls(replaceAll, rehook.Identifier.ValueText))
        {
            throw new InvalidOperationException(
                "TmpConverter.ReplaceAllText must call input-field rehook method '"
                + rehook.Identifier.ValueText + "'.");
        }

        RequireLocTextRehook(
            converter, rehook, "textComponent", "InputTextNodeName");
        RequireLocTextRehook(
            converter, rehook, "placeholder", "InputPlaceholderNodeName");
        Console.WriteLine("INFO input rehook proof: method="
            + rehook.Identifier.ValueText
            + "; textComponent=LocText; placeholder=LocText");
    }

    private static bool HasBothInputAssignments(MethodDeclarationSyntax method)
        => FindInputAssignment(method, "textComponent") != null
            && FindInputAssignment(method, "placeholder") != null;

    private static void RequireLocTextRehook(
        ClassDeclarationSyntax converter,
        MethodDeclarationSyntax rehook,
        string memberName,
        string nodeName)
    {
        AssignmentExpressionSyntax? assignment = FindInputAssignment(
            rehook, memberName);
        InvocationExpressionSyntax? invocation = assignment?.Right
            as InvocationExpressionSyntax;
        if (invocation == null
            || invocation.ArgumentList.Arguments.Count < 2
            || !invocation.ArgumentList.Arguments
                .Any(argument => argument.ToString() == nodeName))
        {
            throw new InvalidOperationException(
                "TMP input " + memberName + " must be rehooked from " + nodeName
                + " through a resolver call.");
        }

        string resolverName = InvocationName(invocation);
        MethodDeclarationSyntax resolver = Method(converter, resolverName);
        if (resolver.ReturnType.ToString() != LocTextTypeName
            || !CallsGeneric(resolver, "GetComponent", LocTextTypeName))
        {
            throw new InvalidOperationException(
                "TMP input " + memberName + " resolver '" + resolverName
                + "' must return and retrieve LocText.");
        }
    }

    private static AssignmentExpressionSyntax? FindInputAssignment(
        MethodDeclarationSyntax method,
        string memberName)
        => method.DescendantNodes()
            .OfType<AssignmentExpressionSyntax>()
            .FirstOrDefault(assignment => assignment.Left.ToString()
                == "inputField." + memberName);

    private static bool CallsGeneric(
        MethodDeclarationSyntax method,
        string methodName,
        string typeName)
        => method.DescendantNodes()
            .OfType<InvocationExpressionSyntax>()
            .Any(invocation => invocation.Expression
                    is MemberAccessExpressionSyntax access
                && access.Name is GenericNameSyntax generic
                && generic.Identifier.ValueText == methodName
                && generic.TypeArgumentList.Arguments.Count == 1
                && generic.TypeArgumentList.Arguments[0].ToString() == typeName);
}
